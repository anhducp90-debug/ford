# Kịch bản video GarmentStock – bản Khách hàng (nháp 2)

Mạch kể: **gốc rễ** (không tính được theo size, không có lịch sử, không có dư phiếu cũ, không cân đối, không đáp ứng)
→ **hậu quả** (thừa, thiếu NPL → sản xuất bị ảnh hưởng → tiền, chi phí, hiệu quả)
→ **giải pháp**: mỗi tính năng trả lời đúng một nỗi đau → **kết quả** → **kêu gọi**.

Thời lượng dự kiến khoảng 80 giây · 13 cảnh. Mỗi cảnh có **Hình**, **Chữ trên hình**, **Thuyết minh**. Phụ đề giống lời đọc, trừ khi ghi khác.
Sửa thẳng vào tệp này, hoặc trả lời theo số cảnh.

---

## Cảnh 0 · Móc câu (0–3 giây)
- **Hình:** màn hình ma trận size làm mờ tối, chữ cực lớn.
- **Chữ trên hình:** Mỗi size một định mức. / Cấp cho tổ bao nhiêu là đúng?
- **Thuyết minh:** Mỗi size một định mức. Cấp cho tổ bao nhiêu mới đúng?

## Cảnh 1 · Gốc rễ
- **Chữ trên hình:** Xưởng bạn đang:
  ✕ Không tính được NPL cho từng size
  ✕ Không có lịch sử cấp phát
  ✕ Không biết dư phiếu cũ
  ✕ Không cân đối được từng tổ
  ✕ Không biết kho có đáp ứng đủ đơn
- **Thuyết minh:** Không tính được nguyên phụ liệu cho từng size. Không có lịch sử cấp phát. Không biết phiếu cũ còn dư bao nhiêu. Không cân đối được từng tổ. Không biết kho có đáp ứng đủ đơn hay không.

## Cảnh 2 · Hậu quả
- **Chữ trên hình (hiện lần lượt như chuỗi):** Chỗ thừa, chỗ thiếu → Chuyền dừng chờ NPL → Mất tiền · Tăng chi phí · Giảm hiệu quả
- **Thuyết minh:** Kết quả là chỗ thừa, chỗ thiếu. Chuyền phải dừng chờ nguyên phụ liệu. Mà sản xuất bị ảnh hưởng là mất tiền, là chi phí, là hiệu quả.

## Cảnh 3 · Giới thiệu
- **Chữ trên hình:** GarmentStock – Quản Lý Nguyên Phụ Liệu · Tính đúng đến từng size
- **Thuyết minh:** GarmentStock giải quyết tận gốc: tính đúng nguyên phụ liệu đến từng size, cho từng tổ, từng phiếu.

## Cảnh 4 · Định mức theo size được cài sẵn
- **Hình:** Gói cấu hình mã hàng (Mã máy) + BOM & định mức (chỉ xem)
- **Chữ trên hình:** Định mức từng size – cài sẵn cho xưởng
- **Thuyết minh:** Định mức theo từng size, vóc, chiều cao của mỗi mã hàng được chúng tôi cài sẵn qua gói cấu hình, cấp riêng cho máy của xưởng.

## Cảnh 5 · Tính cho từng size  ← trả lời gốc rễ 1
- **Hình:** Đơn hàng (ma trận size) → Cấp phát cho tổ (số bộ theo size)
- **Chữ trên hình:** Cấp theo từng size – phần mềm tự tính
- **Thuyết minh:** Nhập số bộ theo từng size, phần mềm tự tính từng mã nguyên phụ liệu cần cấp, gồm cả hao hụt. Cấp cho tổ size nào, bao nhiêu bộ, là ra ngay số lượng.

## Cảnh 6 · Dư phiếu cũ  ← gốc rễ 3
- **Hình:** Phiếu xuất kho (cột Dư/thiếu phiếu cũ, Đề xuất, Thực cấp)
- **Chữ trên hình:** Tự trừ phần dư phiếu cũ
- **Thuyết minh:** Phiếu mới tự trừ phần còn dư của phiếu cũ. Tổ còn bao nhiêu, cấp thêm bao nhiêu, in rõ trên phiếu xuất kho.

## Cảnh 7 · Lịch sử cấp phát  ← gốc rễ 2
- **Hình:** Báo cáo › Tiến độ cấp phát theo size / Thẻ kho
- **Chữ trên hình:** Lịch sử cấp phát đầy đủ
- **Thuyết minh:** Mọi lần cấp đều được lưu: ngày nào, tổ nào, size nào, bao nhiêu. Tiến độ cấp theo size và thẻ kho xem được bất cứ lúc nào.

## Cảnh 8 · Cân đối tổ  ← gốc rễ 4
- **Hình:** Kho › Cân đối tổ
- **Chữ trên hình:** Tổ nào dư, tổ nào thiếu – thấy ngay
- **Thuyết minh:** Cân đối từng tổ: nhận bao nhiêu, dùng bao nhiêu, dư hay thiếu. Phần dư thu hồi hoặc chuyển sang đơn khác, phần thiếu xuất bù.

## Cảnh 9 · Đáp ứng  ← gốc rễ 5
- **Hình:** Đơn hàng › Kiểm tra đáp ứng *(cần chụp mới)* + Số bộ tối đa sản xuất được
- **Chữ trên hình:** Biết thiếu gì trước khi lên chuyền
- **Thuyết minh:** Trước khi lên chuyền, biết ngay kho có đủ cho đơn không, thiếu mã nào, thiếu bao nhiêu, may được tối đa bao nhiêu bộ.

## Cảnh 10 · Kết quả
- **Hình:** Quyết toán & đóng đơn
- **Chữ trên hình:** ✓ Hết thừa, hết thiếu · ✓ Chuyền chạy đều · ✓ Quyết toán rõ ràng
- **Thuyết minh:** Hết thừa, hết thiếu. Chuyền chạy đều, chi phí giảm. Cuối đơn quyết toán rõ ràng với khách hàng.

## Cảnh 11 · Yên tâm sử dụng
- **Chữ trên hình:** ✓ Chạy offline trên máy của xưởng · ✓ Tự sao lưu · ✓ Khóa mã PIN
- **Thuyết minh:** Chạy offline trên máy của xưởng, tự sao lưu, khóa bằng mã PIN.

## Cảnh 12 · Kêu gọi
- **Chữ trên hình:** Dùng thử miễn phí · garmentstock.net · Zalo/WhatsApp +7 977 615 6789
- **Thuyết minh:** Dùng thử miễn phí với một mã hàng thật của xưởng bạn. Vào garmentstock chấm nét để đăng ký.
- **Phụ đề:** Dùng thử miễn phí với một mã hàng thật của xưởng bạn. Vào garmentstock.net để đăng ký.
