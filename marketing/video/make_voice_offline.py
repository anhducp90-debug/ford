#!/usr/bin/env python3
"""Tạo giọng đọc nữ tiếng Việt chạy NGAY TRÊN MÁY (Piper, mã nguồn mở, không gửi lời đọc đi đâu).

  pip install piper-tts
  python3 make_voice_offline.py     # tự tải giọng vi_VN-vais1000 (~63 MB) lần đầu -> audio/scene_NN.wav

Từ tiếng Anh được đổi sang cách đọc Việt trong SAY (vd. GarmentStock -> "Ga mần xờ tốc");
trường "tts" trong narration.json (nếu có) thay hẳn lời cho máy đọc.
"""
import json, os, re, subprocess, sys, urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
VOICE = "vi_VN-vais1000-medium"
BASE = "https://huggingface.co/rhasspy/piper-voices/resolve/main/vi/vi_VN/vais1000/medium/"
vdir = os.path.join(HERE, "build", "voice")
os.makedirs(vdir, exist_ok=True)
model = os.path.join(vdir, VOICE + ".onnx")
for ext in (".onnx", ".onnx.json"):
    if not os.path.exists(model.replace(".onnx", ext)):
        print("tải", VOICE + ext)
        urllib.request.urlretrieve(BASE + VOICE + ext, model.replace(".onnx", ext))
SAY = [("GarmentStock:", "Ga mần xờ tốc,"), ("GarmentStock", "Ga mần xờ tốc"), ("garmentstock", "ga mần xờ tốc"),
       ("Excel", "ếch xeo"), ("offline", "ốp lai"), ("size", "sai")]


def say(t):
    for a, b in SAY:
        t = re.sub(r"\b" + re.escape(a) + r"(?=\W|$)", b, t)
    return t


os.makedirs(os.path.join(HERE, "audio"), exist_ok=True)
for i, s in enumerate(json.load(open(os.path.join(HERE, "narration.json"), encoding="utf-8"))):
    speed = "1.0" if s["kind"] in ("hook", "pain") else "1.05"   # mở đầu nhanh hơn một chút
    raw = os.path.join(vdir, f"raw_{i:02d}.wav")
    out = os.path.join(HERE, "audio", f"scene_{i:02d}.wav")
    subprocess.run([sys.executable, "-m", "piper", "-m", model, "-f", raw, "--length-scale", speed,
                    "--sentence-silence", "0.25"], input=s.get("tts", say(s["text"])).encode(), check=True,
                   stderr=subprocess.DEVNULL)
    # cắt lặng đầu/cuối, chuẩn âm lượng, ấm giọng nhẹ
    subprocess.run(["ffmpeg", "-v", "error", "-y", "-i", raw, "-af",
                    "silenceremove=start_periods=1:start_threshold=-45dB,areverse,"
                    "silenceremove=start_periods=1:start_threshold=-45dB,areverse,"
                    "equalizer=f=180:t=q:w=1:g=2,loudnorm=I=-16:TP=-1.5:LRA=11,aresample=48000",
                    out], check=True)
    print("xong", os.path.basename(out))
