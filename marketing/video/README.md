# Video giới thiệu GarmentStock

Hai bản, cùng một lời thuyết minh:
- `build/gioi-thieu.mp4`: khổ ngang 16:9, 1920×1080 (website, YouTube, Facebook)
- `build/gioi-thieu-doc.mp4`: khổ dọc 9:16, 1080×1920 (TikTok, Facebook Reels, Zalo Video, YouTube Shorts)

Dựng từ ảnh màn hình thật của phần mềm, có phụ đề luôn hiện (đa số người xem mạng xã hội tắt tiếng).

```
node render.js        # chụp khung hình ngang + dọc từ slides.html theo narration.json
python3 build.py      # dựng cả hai bản (+ .srt để tải lên làm phụ đề rời)
python3 build.py doc  # chỉ bản dọc (hoặc: ngang)
```

Cần cài: Node + Playwright (Chromium), Python 3, ffmpeg.

## Cấu trúc thu hút người xem

1. **0–3 giây: đánh thẳng vào nỗi đau.** Chữ lớn "Cuối đơn lại thiếu NPL?" hiện ngay khung đầu, không có logo, không chào hỏi.
2. **Khoét sâu:** ba chuyện xưởng nào cũng gặp: dừng chuyền chờ phụ liệu, tổ lĩnh dư, tính định mức tay.
3. **Giới thiệu giải pháp:** GarmentStock, làm riêng cho xưởng may.
4. **11 tính năng (7 kho NPL + 4 kho thành phẩm), mỗi tính năng là một lợi ích** ("Hết tính định mức bằng tay", không phải "Mô-đun BOM").
5. **Ưu điểm:** offline, dữ liệu của xưởng, không phí máy chủ.
6. **Kêu gọi:** dùng thử miễn phí với một mã hàng thật, vào garmentstock.net.

Gợi ý đăng: chọn ảnh bìa là khung câu hỏi ở giây đầu; chú thích bài đăng mở bằng câu hỏi nỗi đau; ghim bình luận có đường dẫn garmentstock.net.

## Thêm giọng thuyết minh

Mỗi cảnh một tệp: `audio/scene_00.mp3` … `audio/scene_15.mp3` (nhận cả .m4a, .wav). Mỗi cảnh tự dài theo lời đọc.
Muốn có nhạc nền: đặt tệp `audio/nhac.mp3`. Nhạc tự giảm nhỏ dưới lời đọc; chỉ dùng nhạc được phép dùng.

**Cách 1 – tự đọc (tự nhiên, khách tin hơn):** dùng điện thoại ghi âm từng cảnh theo kịch bản bên dưới. Câu mở đầu đọc nhanh, dứt khoát, như đang hỏi thẳng chủ xưởng; các cảnh sau đọc rõ, vừa phải. Đặt tên tệp `scene_00.m4a`, `scene_01.m4a`… rồi chép vào thư mục `audio/`.

**Cách 2 – giọng máy chạy ngay trên máy (đang dùng cho bản hiện tại):** `pip install piper-tts && python3 make_voice_offline.py && python3 build.py`. Giọng nữ Piper vi_VN-vais1000, mã nguồn mở, không gửi lời đọc đi đâu; chất giọng còn hơi máy.

**Cách 3 – giọng đọc máy (Microsoft Edge, tự nhiên hơn, miễn phí, cần Internet):** `pip install edge-tts && python3 make_voice.py`, rồi `python3 build.py`. Hoặc tự viết:
```
pip install edge-tts
python3 - <<'PY'
import json, subprocess
for i, s in enumerate(json.load(open("narration.json", encoding="utf-8"))):
    subprocess.run(["edge-tts", "--voice", "vi-VN-HoaiMyNeural", "--rate", "+5%",
                    "--text", s["text"], "--write-media", f"audio/scene_{i:02d}.mp3"], check=True)
PY
python3 build.py
```
Giọng có sẵn: `vi-VN-HoaiMyNeural` (nữ), `vi-VN-NamMinhNeural` (nam).

Sửa lời: sửa `narration.json` (trường `text` là lời đọc; trường `sub`, nếu có, là phụ đề khác lời đọc; chữ trên hình nằm ở `big`, `small`, `items`, `h`, `p`), rồi chạy lại `render.js` và `build.py`.

## Kịch bản thuyết minh

**Cảnh 00 – Móc câu – 3 giây đầu** (tệp `audio/scene_00`)

> Cuối đơn lại thiếu nguyên phụ liệu, bị khách trừ tiền?

**Cảnh 01 – Khoét sâu nỗi đau** (tệp `audio/scene_01`)

> Chuyền dừng máy chờ chỉ, chờ mác. Tổ lĩnh dư, không ai biết. Định mức theo từng size, tính tay là sai.

**Cảnh 02 – Giới thiệu GarmentStock** (tệp `audio/scene_02`)

> Đã đến lúc dùng GarmentStock: phần mềm quản lý kho nguyên phụ liệu, làm riêng cho xưởng may.

**Cảnh 03 – Tính năng: Hết tính định mức bằng tay** (tệp `audio/scene_03`)

> Định mức khai một lần theo size, vóc và chiều cao. Thiếu dữ liệu size nào, phần mềm báo ngay.

**Cảnh 04 – Tính năng: Nhập đơn trong một phút** (tệp `audio/scene_04`)

> Dán số lượng từ Excel, nhu cầu nguyên phụ liệu tự tính, gồm cả hao hụt.

**Cảnh 05 – Tính năng: Cấp đúng, cấp đủ cho từng tổ** (tệp `audio/scene_05`)

> Chọn tổ, chọn số bộ. Phần mềm tự đề xuất số cần cấp, trừ luôn phần dư của phiếu trước.

**Cảnh 06 – Tính năng: In phiếu là phát được ngay** (tệp `audio/scene_06`)

> Phiếu xuất kho in sẵn, có cột dư thiếu phiếu cũ, đề xuất, thực cấp và chữ ký.

**Cảnh 07 – Tính năng: Tổ cắt biết cắt gì, cho size nào** (tệp `audio/scene_07`)

> Phiếu cắt theo vị trí: cắt nguyên phụ liệu nào, dài bao nhiêu, bao nhiêu đoạn, cho size nào.

**Cảnh 08 – Tính năng: Biết ngay tổ nào dư, tổ nào thiếu** (tệp `audio/scene_08`)

> Từng tổ nhận bao nhiêu, dùng bao nhiêu, dư bao nhiêu, đều hiện rõ. Phần dư thu hồi hoặc chuyển sang đơn khác.

**Cảnh 09 – Tính năng: Quyết toán không còn bị trừ tiền** (tệp `audio/scene_09`)

> Đóng đơn với đủ số liệu cấp, dùng, hao hụt và trả. Đối chiếu với khách trong vài phút.

**Cảnh 10 – Ưu điểm** (tệp `audio/scene_10`)

> Chạy offline trên máy của xưởng. Dữ liệu là của bạn, tự sao lưu mỗi ngày. Không cần thuê máy chủ.

**Cảnh 11 – Kêu gọi đăng ký dùng thử** (tệp `audio/scene_11`)

> Dùng thử miễn phí với một mã hàng thật của xưởng. Vào garmentstock chấm nét để đăng ký.
