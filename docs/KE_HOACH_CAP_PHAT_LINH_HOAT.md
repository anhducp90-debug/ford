# Giải pháp & kế hoạch: cấp phát NPL và nhập thành phẩm linh hoạt (chờ duyệt)

Ngày lập: 23/12/2026 · Trạng thái: **Đợt 1 đã làm (bản 2.22.0); Đợt 2: đã làm nhập TP vượt / nguồn khác, chưa làm chuyển việc giữa tổ; Đợt 3 chưa làm.** Xem mục 68 `QUYET_DINH_VA_THIET_KE.md`.

## 1. Vấn đề chủ dự án nêu (dùng thử trên Windows, đơn DH-0001 – JKTE)

1. Tổng hợp số lượng đơn chưa rõ: không thấy size 92 bao nhiêu sản phẩm, mã 1275 bao nhiêu sản phẩm.
2. Chi tiết đơn hàng chưa rõ ràng, minh bạch.
3. Cấp phát cho tổ: muốn cấp 500 SP size 128 thì không chọn được; muốn cấp 100 SP size 92 của 1275 và 166 SP size 128 của 1374 cũng không được.
4. Cấp cho tổ cắt cũng vậy.

Yêu cầu chung: cơ chế linh hoạt, đáp ứng mọi tình huống ở xưởng; rà soát toàn bộ cấp phát NPL và nhập thành phẩm.

## 2. Chẩn đoán (đã đọc mã nguồn)

| Điểm | Nguyên nhân |
|---|---|
| 1, 2 | Chi tiết đơn chỉ có bảng "mỗi size một dòng: số bộ + số chiếc từng chủng loại", **không có dòng tổng theo size, cột tổng theo chủng loại, tổng sản phẩm của đơn**, và **không có tiến độ** (đã cấp / đã nhập TP / đã xuất) theo chủng loại × size. Màn Điều chỉnh đơn có "Cộng" nhưng là **số bộ**, không phải số sản phẩm. |
| 3, 4 | Màn cấp phát chỉ cho nhập **một dãy "số bộ theo size"** rồi nhân đều cho mọi chủng loại được tích. Đơn đặt lệch theo chủng loại (166 / 167) → "cả bộ" bị chặn ở chủng loại còn ít nhất (166 bộ); size 128 cả đơn = 166 + 167 + 167 = **500 SP** nhưng màn hình chỉ cho 166 bộ = 498. Muốn cấp ô lẻ (1275 × 92, 1374 × 128) phải lập nhiều phiếu, bỏ tích chủng loại – không làm được trên một phiếu. |
| Gốc | **Phần lưu trữ đã đúng mức chi tiết**: `issue_qty(phiếu, loại BOM, chủng loại, size, số lượng)`, giới hạn đã kiểm **từng ô chủng loại × size** theo số chiếc đơn (kể cả 167). Nhu cầu NPL, chi tiết cắt, nguồn nhập thành phẩm đều đọc từ `issue_qty`. → **Chỉ cần đổi cách nhập và cách hiển thị**, không phải làm lại phần tính – rủi ro thấp. |

Nhập thành phẩm đã nhập theo **nơi giao × chủng loại × size** (đúng hướng). Hai quy tắc cũ (mục 43 tài liệu quyết định) có thể không còn phù hợp thực tế – xem mục 6.

## 3. Giải pháp A – Số lượng đơn rõ ràng, minh bạch (điểm 1, 2)

Một **bảng số lượng chuẩn** dùng chung cho Lập đơn, Điều chỉnh đơn, Chi tiết đơn, Kiểm tra đáp ứng (ảnh minh họa `chi_tiet_don.png`):

- **Dòng = chủng loại, cột = size, đơn vị = chiếc (sản phẩm)**; cột **Tổng** mỗi chủng loại; dòng **Tổng sản phẩm** mỗi size; ô tổng cả đơn.
- Dòng **Số bộ đồng bộ** (= min các chủng loại ÷ SL/bộ) tách riêng, màu khác – không lẫn "bộ" với "sản phẩm".
- Đầu đơn: "**4.000 sản phẩm** (3 chủng loại × 8 size) · 1.328 bộ đồng bộ".
- Chi tiết đơn thêm **Tiến độ theo chủng loại × size** – chọn góc nhìn: Đơn | Đã cấp Tổ cắt | Đã cấp Sản xuất | Đã cấp Đóng gói | Đã nhập TP | Đã xuất. Mỗi ô "đã / đơn" + thanh tiến độ; bấm ô xem đã cấp cho tổ nào, phiếu nào.
- Thêm bảng **Theo nơi nhận**: mỗi tổ đã nhận bao nhiêu chủng loại × size, đã nộp thành phẩm bao nhiêu, còn nợ bao nhiêu.
- Xuất Excel / PDF đúng bảng đang xem.

## 4. Giải pháp B – Cấp phát theo ô chủng loại × size (điểm 3, 4)

Ảnh minh họa [`ke_hoach_cap_phat/lap_phieu_cap.png`](ke_hoach_cap_phat/lap_phieu_cap.png) (đúng ví dụ: 100 SP size 92 của 1275, 166 SP size 128 của 1374, 167 SP size 128 của 1495).

- Giữ: nơi nhận, tích loại BOM (Tổ cắt / Sản xuất / Đóng gói; cả ba = trọn gói A–Z).
- **Thay "chủng loại (checkbox) + số bộ theo size" bằng lưới chủng loại × size (chiếc)**: gõ thẳng số sản phẩm vào ô cần cấp, ô trống = không cấp. Mỗi ô hiện **"còn X"** = số đơn − đã cấp − đang nháp của chủng loại × size đó (tích nhiều loại BOM thì lấy số còn ít nhất).
- Dòng **Tổng sản phẩm** theo size, cột **Tổng** theo chủng loại, thanh dưới: "433 sản phẩm (size 92: 100 · size 128: 333)".
- Điền nhanh:
  - **Điền nhanh theo bộ**: gõ số bộ một size → điền mọi chủng loại (bộ × SL/bộ) – cách làm cũ vẫn dùng được.
  - **Điền tất cả phần còn lại** (điền đúng 167 / 166 từng ô → size 128 ra 500), **phần còn lại của một size**, **của một chủng loại**, **Xóa**.
- **Vượt đơn từng ô**: ô gõ vượt "còn" báo đỏ "vượt +n"; khi cấp hỏi **lý do + PIN quản lý** (giữ cơ chế hiện có, áp theo ô).
- **BOM khai theo bộ** (thường là Đóng gói): thêm dòng "Bộ (BOM theo bộ)" tự tính = số bộ đồng bộ của các ô đã nhập, sửa được trong phần còn lại; quy tắc "BOM theo bộ cần đủ chủng loại" giữ như cũ.
- **Phiếu nháp sửa được số lượng** (hiện chỉ sửa thực cấp) – sửa lưới rồi lưu lại, nhu cầu / đề xuất tính lại.
- **Phiếu in**: khung "Số bộ cấp theo size" đổi thành **khung chủng loại × size (chiếc) + tổng**; trang chi tiết cắt giữ như hiện tại (đã theo số SP).
- Dữ liệu: **không đổi cấu trúc** – ghi thẳng `issue_qty`; `issue_set` lưu số bộ đồng bộ của phiếu (để hiển thị); `issue_variants` = các chủng loại có số. Mọi tính toán nhu cầu, cân đối tổ, quyết toán, nguồn nhập TP giữ nguyên.

## 5. Rà soát tình huống xưởng – cấp phát NPL

| # | Tình huống | Hiện tại | Đề xuất |
|---|---|---|---|
| C1 | Cấp nhiều đợt, từng phần | Có | Giữ |
| C2 | Cấp lẻ một vài ô chủng loại × size | **Không** (phải nhiều phiếu, bỏ tích) | **B** |
| C3 | Đơn lệch số chiếc giữa chủng loại (166/167) | Kẹt ở số bộ nhỏ nhất | **B** (điền phần còn lại theo ô) |
| C4 | Cấp vượt đơn có kiểm soát | Có (lý do + PIN, theo cả phiếu) | Theo **từng ô** (B) |
| C5 | Khách cho làm dư % (hao hụt sản xuất) | Không | *Tùy chọn*: "tỉ lệ được làm dư" theo đơn (vd. 2%) – trong ngưỡng không cần PIN |
| C6 | **Tổ trả lại việc / chuyển việc cho tổ khác** (tổ A nhận NPL 300 SP, chỉ làm 200, 100 chuyển tổ B) | **Không** – số đã cấp nằm mãi ở tổ A; Trả NPL chỉ trả NPL, không trả "việc" | **Chuyển / trả việc**: chọn ô chủng loại × size × số SP từ tổ A → tổ B (hoặc trả về đơn); NPL tương ứng chuyển theo sổ cân đối; nguồn nhập thành phẩm đi theo. Có phiếu, in được, ghi nhật ký |
| C7 | Cấp bù hỏng / mất, cấp NPL thay thế, cấp thêm ngoài định mức | Có | Giữ |
| C8 | Đổi tỉ lệ size sau khi đã cấp | Có (Điều chỉnh đơn, cảnh báo vượt) | Giữ; bảng A hiện rõ ô đã cấp vượt đơn mới |
| C9 | Một tổ cần 2 phiếu nháp song song | Chặn (1 nháp / nơi nhận) | Giữ chặn (tránh trùng) – bù bằng **sửa được nháp** (B) |
| C10 | Gia công ngoài | Có (nơi nhận) | Giữ |

## 6. Rà soát tình huống xưởng – nhập thành phẩm

| # | Tình huống | Hiện tại | Đề xuất |
|---|---|---|---|
| T1 | Nhập theo tổ × chủng loại × size, nhiều lần | Có | Giữ; lưới dùng cùng kiểu bảng A (tổng theo size / chủng loại) |
| T2 | **Tổ nộp nhiều hơn số NPL đã cấp** (dùng NPL dư, NPL tiết kiệm) | **Chặn cứng** (quyết định mục 43) | ⚠ *Cần anh quyết*: cho vượt bằng **lý do + PIN**, vẫn không vượt số đơn (vượt đơn thêm một lần PIN) |
| T3 | Thành phẩm do tổ chưa nhận NPL của đơn làm (làm hộ, khách cấp NPL thẳng cho gia công) | Không nhập được | *Đề xuất*: "Nguồn khác" + lý do + PIN |
| T4 | Chuyển việc giữa tổ | Không | Đi theo **C6**: số được nộp chuyển theo |
| T5 | **Hàng lỗi / chờ sửa / loại B** | Xử lý ngoài ứng dụng (quyết định mục 43) | ⚠ *Cần anh quyết*: khi nhập chọn **Đạt / Lỗi chờ sửa**; hàng lỗi không vào tồn đồng bộ; "Sửa xong" chuyển sang Đạt; "Hủy" ghi hao hụt kèm lý do |
| T6 | **Khách trả hàng** | Xử lý ngoài ứng dụng | *Tùy chọn*: phiếu nhập trả hàng gắn phiếu xuất cũ (về Đạt hoặc Lỗi) |
| T7 | Thành phẩm dư đơn A dùng cho đơn B cùng mã hàng | Không | *Tùy chọn*: chuyển thành phẩm giữa đơn (lý do + PIN) |
| T8 | Nhập nhầm | Hủy phiếu (lý do + PIN) | Giữ |

## 7. Kế hoạch triển khai (mỗi đợt: test trước → code → cổng phát hành 16/16 → đóng gói)

**Đợt 1 – cốt lõi, giải quyết đủ 4 điểm anh nêu** (không đổi cấu trúc dữ liệu)
1. Thành phần bảng số lượng chuẩn (A): Lập đơn, Điều chỉnh đơn, Chi tiết đơn (+ tiến độ 6 góc nhìn, bảng theo nơi nhận), Kiểm tra đáp ứng.
2. Lưới cấp phát chủng loại × size (B): điền nhanh theo bộ / phần còn lại / theo size / theo chủng loại; vượt đơn theo ô; dòng bộ cho BOM theo bộ; sửa số lượng phiếu nháp.
3. Phiếu in: khung chủng loại × size.
4. Lưới nhập thành phẩm cùng kiểu bảng (tổng theo size / chủng loại).
5. Test: tái hiện đúng đơn DH-0001 (166/167) – cấp đủ 500 SP size 128; cấp 100 SP (1275 × 92) + 166 SP (1374 × 128) trên một phiếu, cả BOM Tổ cắt và Sản xuất; nhu cầu NPL, cân đối tổ, quyết toán, nguồn nhập TP đúng; dữ liệu cũ (20 tệp mẫu) mở và hiển thị đúng.

**Đợt 2 – chuyển việc & ngoại lệ có kiểm soát** (thêm bảng `work_transfer`)
- C6 / T4 chuyển / trả việc giữa tổ (kèm NPL, kèm nguồn nhập TP).
- T2 nhập vượt NPL đã cấp, T3 nguồn khác – nếu anh duyệt.

**Đợt 3 – tùy chọn, làm khi anh chọn**
- T5 hàng lỗi / chờ sửa / hủy; T6 khách trả hàng; T7 chuyển thành phẩm giữa đơn; C5 tỉ lệ được làm dư theo đơn.

## 8. Cần anh quyết

1. Duyệt **Đợt 1** như mô tả (lưới chủng loại × size thay cho checkbox chủng loại + số bộ; vẫn giữ "điền nhanh theo bộ")?
2. **T2**: tổ nộp thành phẩm vượt số NPL đã cấp – giữ chặn cứng hay cho vượt bằng lý do + PIN?
3. **T5**: quản lý hàng lỗi / chờ sửa trong phần mềm hay vẫn xử lý ngoài?
4. Đợt 2, Đợt 3: làm mục nào, thứ tự nào?
