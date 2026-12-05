#!/usr/bin/env python3
"""Tạo giọng đọc nữ HoaiMy (Microsoft Edge) cho 12 cảnh -> audio/scene_NN.mp3, rồi nén thành giong-doc.zip.

  pip install edge-tts
  python3 make_voice.py
"""
import json, os, subprocess, zipfile

HERE = os.path.dirname(os.path.abspath(__file__))
os.makedirs(os.path.join(HERE, "audio"), exist_ok=True)
files = []
for i, s in enumerate(json.load(open(os.path.join(HERE, "narration.json"), encoding="utf-8"))):
    rate = "+12%" if s["kind"] in ("hook", "pain") else "+5%"   # mở đầu đọc nhanh, dứt khoát
    out = os.path.join(HERE, "audio", f"scene_{i:02d}.mp3")
    subprocess.run(["edge-tts", "--voice", "vi-VN-HoaiMyNeural", "--rate", rate,
                    "--text", s["text"], "--write-media", out], check=True)
    files.append(out)
    print("xong", os.path.basename(out))
with zipfile.ZipFile(os.path.join(HERE, "giong-doc.zip"), "w") as z:
    for f in files:
        z.write(f, "audio/" + os.path.basename(f))
print("Đã tạo giong-doc.zip")
