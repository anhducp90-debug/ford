#!/usr/bin/env python3
"""
Dựng video giới thiệu GarmentStock: khung hình (build/fNN.png) + thuyết minh (audio/scene_NN.*) + phụ đề.

  node render.js          # chụp khung hình từ slides.html
  python3 build.py        # dựng build/gioi-thieu.mp4 (+ build/gioi-thieu.srt)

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
FADE = 0.6
LEAD = 0.45          # lời đọc bắt đầu sau khi cảnh hiện
TAIL = 0.9           # nghỉ sau lời đọc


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


def cues(text, start, length):
    """Chia lời thành từng câu / vế ngắn (≤ 70 ký tự), chia thời gian theo độ dài."""
    parts = []
    for sent in re.split(r"(?<=[.!?])\s+", text.strip()):
        while len(sent) > 70:
            cut = sent.rfind(", ", 0, 70)
            if cut < 20:
                cut = sent.rfind(" ", 0, 70)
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


def main():
    os.makedirs(BUILD, exist_ok=True)
    nar = json.load(open(os.path.join(HERE, "narration.json"), encoding="utf-8"))
    frames = sorted(glob.glob(os.path.join(BUILD, "f*.png")))
    if len(frames) != len(nar):
        raise SystemExit(f"Cần {len(nar)} khung hình trong build/ (chạy: node render.js), đang có {len(frames)}.")

    speech, dur = [], []
    for i, n in enumerate(nar):
        a = audio_for(i)
        if a:
            sd = probe(a)
        else:   # ước lượng: ~4,2 âm tiết / giây
            sd = len(n["text"].split()) / 4.2
        speech.append((a, sd))
        dur.append(max(4.5, LEAD + sd + TAIL + FADE))

    starts, t = [], 0.0
    for i, d in enumerate(dur):
        starts.append(t)
        t += d - FADE
    total = starts[-1] + dur[-1]

    # Phụ đề
    srt, k = [], 1
    for i, n in enumerate(nar):
        for a, b, line in cues(n.get("sub", n["text"]), starts[i] + LEAD, speech[i][1]):
            srt.append(f"{k}\n{ts(a)} --> {ts(b)}\n{line}\n")
            k += 1
    srt_path = os.path.join(BUILD, "gioi-thieu.srt")
    open(srt_path, "w", encoding="utf-8").write("\n".join(srt))

    # Hình: các khung + chuyển cảnh mờ dần + phụ đề
    cmd = ["ffmpeg", "-y", "-loglevel", "error"]
    flt = []
    for i, (f, d) in enumerate(zip(frames, dur)):
        cmd += ["-loop", "1", "-t", f"{d:.3f}", "-i", f]
        flt.append(f"[{i}:v]fps=30,format=yuv420p,setsar=1[v{i}]")
    cur = "v0"
    for i in range(1, len(frames)):
        flt.append(f"[{cur}][v{i}]xfade=transition=fade:duration={FADE}:offset={starts[i]:.3f}[x{i}]")
        cur = f"x{i}"
    style = ("FontName=Inter,FontSize=14,Bold=1,PrimaryColour=&H00FFFFFF,BackColour=&H99000000,"
             "BorderStyle=3,Outline=6,Shadow=0,MarginV=22,MarginL=40,MarginR=40")
    srt_esc = srt_path.replace("\\", "/").replace(":", "\\:")
    flt.append(f"[{cur}]subtitles='{srt_esc}':force_style='{style}'[vout]")

    # Tiếng: lời đọc từng cảnh đặt đúng lúc + nhạc nền (nếu có)
    nin = len(frames)
    amix = []
    for i, (a, _) in enumerate(speech):
        if a:
            cmd += ["-i", a]
            ms = int((starts[i] + LEAD) * 1000)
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
    cmd += ["-t", f"{total:.3f}", "-c:v", "libx264", "-preset", "slow", "-crf", "24", "-pix_fmt", "yuv420p",
            "-movflags", "+faststart", os.path.join(BUILD, "gioi-thieu.mp4")]
    subprocess.run(cmd, check=True)
    voiced = sum(1 for a, _ in speech if a)
    print(f"Xong: build/gioi-thieu.mp4 · {total:.1f} giây · thuyết minh {voiced}/{len(nar)} cảnh · {k - 1} dòng phụ đề")


if __name__ == "__main__":
    main()
