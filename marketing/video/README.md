# Video giới thiệu GarmentStock

Video được dựng từ ảnh màn hình thật của phần mềm, có phụ đề luôn hiện. Khi có tệp giọng đọc, `build.py` tự ghép giọng vào đúng lúc từng cảnh hiện.

```
node render.js       # chụp 12 khung hình từ slides.html → build/
python3 build.py     # dựng build/gioi-thieu.mp4 và build/gioi-thieu.srt
```

Cần cài: Node + Playwright (Chromium), Python 3, ffmpeg.

## Thêm giọng thuyết minh

Mỗi cảnh một tệp: `audio/scene_00.mp3` … `audio/scene_11.mp3` (nhận cả .m4a, .wav). Mỗi cảnh tự dài theo lời đọc.
Muốn có nhạc nền: đặt tệp `audio/nhac.mp3`. Nhạc tự giảm nhỏ dưới lời đọc; chỉ dùng nhạc được phép dùng.

**Cách 1 – tự đọc (tự nhiên, khách tin hơn):** dùng điện thoại ghi âm từng cảnh theo kịch bản bên dưới, đọc chậm, rõ, ở phòng yên tĩnh. Đặt tên tệp `scene_00.m4a`, `scene_01.m4a`… rồi chép vào thư mục `audio/`.

**Cách 2 – giọng đọc máy (Microsoft Edge, miễn phí, cần Internet):**
```
pip install edge-tts
python3 - <<'PY'
import json, subprocess
for i, s in enumerate(json.load(open("narration.json", encoding="utf-8"))):
    subprocess.run(["edge-tts", "--voice", "vi-VN-HoaiMyNeural", "--rate", "-5%",
                    "--text", s["text"], "--write-media", f"audio/scene_{i:02d}.mp3"], check=True)
PY
python3 build.py
```
Giọng có sẵn: `vi-VN-HoaiMyNeural` (nữ), `vi-VN-NamMinhNeural` (nam).

Sửa lời: sửa `narration.json` (trường `text` là lời đọc; trường `sub`, nếu có, là phụ đề hiển thị khác lời đọc), rồi tạo lại giọng đọc và chạy `build.py`.

## Kịch bản thuyết minh

**Cảnh 00 – Mở đầu** (tệp `audio/scene_00`)

> GarmentStock: phần mềm quản lý kho nguyên phụ liệu, dành cho xưởng may từ ba mươi đến một trăm công nhân.

**Cảnh 01 – Vấn đề của xưởng** (tệp `audio/scene_01`)

> Ở nhiều xưởng, chuyền phải dừng chờ chỉ, chờ mác, vì nguyên phụ liệu được cấp theo ước lượng. Tổ lĩnh dư không ai theo dõi. Định mức lại khác nhau theo từng size, vóc và chiều cao. Đến cuối đơn, xưởng bị khách trừ tiền vì thiếu số liệu quyết toán.

**Cảnh 02 – BOM theo size, vóc, chiều cao** (tệp `audio/scene_02`)

> Với GarmentStock, định mức được khai một lần cho từng chủng loại, theo size, vóc và chiều cao. Size nào thiếu dữ liệu, phần mềm cảnh báo ngay khi lập đơn và khi cấp.

**Cảnh 03 – Đơn hàng theo ma trận size** (tệp `audio/scene_03`)

> Đơn hàng nhập theo ma trận size, gõ tay hoặc dán thẳng từ Excel. Nhu cầu nguyên phụ liệu được tính tự động, gồm cả hao hụt.

**Cảnh 04 – Cấp phát cho tổ, chuyền** (tệp `audio/scene_04`)

> Khi cấp cho tổ cắt, chuyền may hay tổ đóng gói, chỉ cần chọn nơi nhận và số bộ. Phần mềm đề xuất số lượng cần cấp, đã trừ phần còn dư của phiếu trước.

**Cảnh 05 – Phiếu xuất kho** (tệp `audio/scene_05`)

> Phiếu xuất kho in sẵn, có cột dư hoặc thiếu của phiếu cũ, số đề xuất, số thực cấp và chỗ ký.

**Cảnh 06 – Phiếu cắt theo vị trí** (tệp `audio/scene_06`)

> Kèm theo là phiếu cắt theo vị trí: tổ biết cắt nguyên phụ liệu nào, dài bao nhiêu, bao nhiêu đoạn, cho size nào.

**Cảnh 07 – Cân đối từng nơi nhận** (tệp `audio/scene_07`)

> Mỗi tổ đã nhận bao nhiêu, dùng theo định mức bao nhiêu, đang dư hay đang thiếu, đều hiện rõ. Phần dư được trả về kho hoặc điều chuyển sang đơn khác.

**Cảnh 08 – Quyết toán & đóng đơn** (tệp `audio/scene_08`)

> Trước khi đóng đơn, bảng quyết toán cho thấy nhu cầu, số đã cấp, hao hụt và số dư của từng loại, sẵn sàng đối chiếu với khách hàng.

**Cảnh 09 – Tồn kho, lọc như Excel** (tệp `audio/scene_09`)

> Mọi bảng đều lọc và sắp xếp như Excel, xuất ra Excel hoặc PDF chỉ với một nút bấm.

**Cảnh 10 – Việc cần làm** (tệp `audio/scene_10`)

> Mỗi sáng, trang Việc cần làm nhắc phiếu đang chờ duyệt, đơn thiếu nguyên phụ liệu, tổ đang dư, và việc sao lưu dữ liệu.

**Cảnh 11 – Kết: dùng thử miễn phí** (tệp `audio/scene_11`)

> Phần mềm chạy offline trên máy tính của xưởng, dữ liệu là của bạn. Đăng ký dùng thử miễn phí với một mã hàng thật tại garmentstock chấm nét.
