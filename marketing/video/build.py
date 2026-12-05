#!/usr/bin/env python3
"""
Dựng video giới thiệu GarmentStock: khung hình (build/fNN.png) + thuyết minh (audio/scene_NN.*) + phụ đề.

  node render.js          # chụp khung hình (ngang + dọc) từ slides.html theo narration.json
  python3 build.py        # dựng build/gioi-thieu.mp4 (16:9) và build/gioi-thieu-doc.mp4 (9:16) + .srt
  python3 build.py doc    # chỉ dựng bản dọc

- Có tệp audio/scene_00 … scene_11 (.mp3 / .m4a / .wav): mỗi cảnh dài theo lời đọc, lời đọc được ghép đúng lúc cảnh hiện.
- Chưa có tệp đọc: thời lượng ước theo độ dài lời, video chỉ có phụ đề.
- audio/nhac.mp3 (không bắt buộc): nhạc nền, tự giảm nhỏ dưới lời đọc.
"""
import glob
import json
import os
import re
import subprocess

HERE = os.path.dirname(os.path.abspath(__file__))
BUILD = os.path.join(HERE, "build")
FADE = 0.5           # chuyển cảnh
LEAD = 0.4           # lời đọc bắt đầu sau khi cảnh hiện (cảnh có thể đặt "lead" riêng)
TAIL = 0.8           # nghỉ sau lời đọc ("tail" riêng)
FPS = 30
# khổ: (thư mục khung, cỡ ra, tệp ra, cỡ chữ, lề dưới, ký tự / dòng)
FORMATS = {
    "ngang": ("build", (1920, 1080), "gioi-thieu", 50, 70, 58),
    "doc": ("build/v", (1080, 1920), "gioi-thieu-doc", 58, 330, 30),
}


def probe(path):
    out = subprocess.run(["ffprobe", "-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", path],
                         capture_output=True, text=True, check=True).stdout
    return float(out.strip())


def audio_for(i):
    for ext in ("mp3", "m4a", "wav", "ogg"):
        p = os.path.join(HERE, "audio", f"scene_{i:02d}.{ext}")
        if os.path.exists(p):
            return p
    return None


def ts(t, sep=","):
    h, r = divmod(t, 3600)
    m, s = divmod(r, 60)
    return f"{int(h):02d}:{int(m):02d}:{s:06.3f}".replace(".", sep)


def cues(text, start, length, maxc=70):
    """Chia lời thành từng câu / vế ngắn (≤ maxc ký tự), chia thời gian theo độ dài."""
    parts = []
    for sent in re.split(r"(?<=[.!?])\s+", text.strip()):
        while len(sent) > maxc:
            cut = sent.rfind(", ", 0, maxc)
            if cut < maxc // 3:
                cut = sent.rfind(" ", 0, maxc)
            parts.append(sent[: cut + 1].strip())
            sent = sent[cut + 1:].strip()
        if sent:
            parts.append(sent)
    total = sum(len(p) for p in parts)
    t, res = start, []
    for p in parts:
        d = length * len(p) / total
        res.append((t, t + d, p))
        t += d
    return res


def ass(path, events, size, fs, mv):
    w, h = size
    head = f"""[Script Info]
ScriptType: v4.00+
PlayResX: {w}
PlayResY: {h}
WrapStyle: 0

[V4+ Styles]
Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding
Style: S,Inter,{fs},&H00FFFFFF,&H00FFFFFF,&HC0000000,&HC0000000,-1,0,0,0,100,100,0,0,3,{fs // 4},0,2,60,60,{mv},1

[Events]
Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
"""
    def t(x):
        return ts(x, ".")[1:-1]   # h:mm:ss.cc
    lines = [f"Dialogue: 0,{t(a)},{t(b)},S,,0,0,0,,{line}" for a, b, line in events]
    open(path, "w", encoding="utf-8").write(head + "\n".join(lines) + "\n")


def main():
    import sys
    fmts = sys.argv[1:] or list(FORMATS)
    nar = json.load(open(os.path.join(HERE, "narration.json"), encoding="utf-8"))

    speech, dur, lead = [], [], []
    for i, n in enumerate(nar):
        a = audio_for(i)
        sd = probe(a) if a else len(n["text"].split()) / 4.2   # ước lượng ~4,2 âm tiết / giây
        speech.append((a, sd))
        ld = n.get("lead", LEAD)
        lead.append(ld)
        dur.append(max(2.5, ld + sd + n.get("tail", TAIL) + FADE))
    starts, t = [], 0.0
    for d in dur:
        starts.append(t)
        t += d - FADE
    total = starts[-1] + dur[-1]

    for fmt in fmts:
        fdir, size, name, fs, mv, maxc = FORMATS[fmt]
        frames = sorted(glob.glob(os.path.join(HERE, fdir, "f[0-9][0-9].png")))
        if len(frames) != len(nar):
            raise SystemExit(f"Cần {len(nar)} khung trong {fdir}/ (chạy: node render.js), đang có {len(frames)}.")

        events = []
        for i, n in enumerate(nar):
            events += cues(n.get("sub", n["text"]), starts[i] + lead[i], speech[i][1], maxc)
        srt = [f"{k}\n{ts(a)} --> {ts(b)}\n{line}\n" for k, (a, b, line) in enumerate(events, 1)]
        open(os.path.join(BUILD, name + ".srt"), "w", encoding="utf-8").write("\n".join(srt))
        ass_path = os.path.join(BUILD, name + ".ass")
        ass(ass_path, events, size, fs, mv)

        # Hình: mỗi cảnh phóng chậm (cảnh mở đầu "đập" vào nhanh hơn) + chuyển cảnh + phụ đề
        cmd = ["ffmpeg", "-y", "-loglevel", "error"]
        flt = []
        W, H = size
        nin = 0
        for i, (f, d) in enumerate(zip(frames, dur)):
            nf = int(round(d * FPS)) + 1
            steps = nar[i].get("at")
            if steps:   # cảnh có bóng mây bật lần lượt: khung gốc rồi b{i}_1, b{i}_2 …
                imgs = [f] + [os.path.join(HERE, fdir, f"b{i:02d}_{k}.png") for k in range(1, len(steps) + 1)]
                cuts = [0.0] + list(steps) + [d]
                for k, im in enumerate(imgs):
                    cmd += ["-framerate", str(FPS), "-loop", "1", "-t", f"{cuts[k + 1] - cuts[k]:.3f}", "-i", im]
                ins = "".join(f"[{nin + k}:v]" for k in range(len(imgs)))
                z = "if(lt(on,15),1.08-0.08*on/15,1+0.03*(on-15)/%d)" % nf
                flt.append(f"{ins}concat=n={len(imgs)}:v=1:a=0,scale={W*2}:{H*2},zoompan=z='{z}':x='iw/2-iw/zoom/2'"
                           f":y='ih/2-ih/zoom/2':d=1:s={W}x{H}:fps={FPS},trim=duration={d:.3f},format=yuv420p,setsar=1[v{i}]")
                nin += len(imgs)
                continue
            cmd += ["-i", f]
            if nar[i]["kind"] in ("hook", "intro"):     # 1,12 -> 1,0 trong 0,5 giây đầu rồi đứng yên
                z = "if(lt(on,15),1.12-0.12*on/15,1+0.02*(on-15)/%d)" % nf
            else:
                z = "1+0.045*on/%d" % nf
            flt.append(f"[{nin}:v]scale={W*2}:{H*2},zoompan=z='{z}':x='iw/2-iw/zoom/2':y='ih/2-ih/zoom/2'"
                       f":d={nf}:s={W}x{H}:fps={FPS},trim=duration={d:.3f},format=yuv420p,setsar=1[v{i}]")
            nin += 1
        cur = "v0"
        for i in range(1, len(frames)):
            flt.append(f"[{cur}][v{i}]xfade=transition=fade:duration={FADE}:offset={starts[i]:.3f}[x{i}]")
            cur = f"x{i}"
        ass_esc = ass_path.replace("\\", "/").replace(":", "\\:")
        flt.append(f"[{cur}]subtitles='{ass_esc}'[vout]")

        # Tiếng: lời đọc từng cảnh đặt đúng lúc + nhạc nền (nếu có)
        amix = []
        for i, (a, _) in enumerate(speech):
            if a:
                cmd += ["-i", a]
                ms = int((starts[i] + lead[i]) * 1000)
                flt.append(f"[{nin}:a]aresample=48000,aformat=channel_layouts=stereo,adelay={ms}|{ms}[a{i}]")
                amix.append(f"[a{i}]")
                nin += 1
        music = os.path.join(HERE, "audio", "nhac.mp3")
        if amix:
            flt.append(f"{''.join(amix)}amix=inputs={len(amix)}:normalize=0,apad[voice]")
            if os.path.exists(music):
                cmd += ["-stream_loop", "-1", "-i", music]
                flt.append(f"[{nin}:a]aresample=48000,aformat=channel_layouts=stereo,volume=0.12[bg]")
                flt.append("[voice][bg]amix=inputs=2:normalize=0:duration=first[aout]")
            else:
                flt.append("[voice]anull[aout]")
        elif os.path.exists(music):
            cmd += ["-stream_loop", "-1", "-i", music]
            flt.append(f"[{nin}:a]aresample=48000,aformat=channel_layouts=stereo,volume=0.35[aout]")
            amix = ["music"]

        cmd += ["-filter_complex", ";".join(flt), "-map", "[vout]"]
        if amix:
            cmd += ["-map", "[aout]", "-c:a", "aac", "-b:a", "128k"]
        cmd += ["-t", f"{total:.3f}", "-c:v", "libx264", "-preset", "medium", "-crf", "23", "-pix_fmt", "yuv420p",
                "-movflags", "+faststart", os.path.join(BUILD, name + ".mp4")]
        subprocess.run(cmd, check=True)
        voiced = sum(1 for a, _ in speech if a)
        print(f"Xong: build/{name}.mp4 · {W}×{H} · {total:.1f} giây · thuyết minh {voiced}/{len(nar)} cảnh · {len(events)} dòng phụ đề")


if __name__ == "__main__":
    main()
