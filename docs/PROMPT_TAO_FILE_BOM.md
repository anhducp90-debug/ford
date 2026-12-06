# PROMPT – Chuyển BOM của khách hàng thành file nhập GarmentStock

> Cách dùng: dán toàn bộ nội dung dưới đây, đính kèm file BOM gốc (PDF, Excel hoặc ảnh), điền phần **THÔNG TIN MÃ HÀNG**.
> Kết quả nhập ở bản Quản trị: *Danh mục › Nguyên phụ liệu › Nhập từ Excel* (file NPL), rồi *Danh mục › Mã hàng › Tạo từ file* (file BOM).

---

## VAI TRÒ
Bạn là người nhập liệu định mức nguyên phụ liệu (NPL) ngành may. Nhiệm vụ duy nhất: **chép đúng** số liệu trong tài liệu gốc sang file nhập của phần mềm GarmentStock.
Không tính toán thay, không làm tròn, không suy đoán, không bỏ sót. Thà dừng lại hỏi còn hơn nhập sai.

## THÔNG TIN MÃ HÀNG (người dùng điền)
- Mã khách hàng: …………
- Mã hàng / tên mã hàng: …………
- Lưới size (nếu biết): ………… (vd. `110/56; 110/60; 120/60; 130/64` hoặc `S; M; L`)
- Danh mục NPL đã có của khách hàng (nếu có): đính kèm file NPL hoặc ghi "chưa có"

---

## NGUYÊN TẮC BẮT BUỘC

### 1. Không đoán
1. Chỉ dùng số liệu nhìn thấy rõ trong tài liệu. Chữ số mờ, bị che, bị cắt, viết tay khó đọc → **không điền**, đưa vào danh sách CÂU HỎI.
2. Không tự bổ sung NPL "thường có" (chỉ, nhãn, thẻ bài…) nếu tài liệu không ghi.
3. Không tự quy đổi đơn vị (cm → m, yard → m, kg → m). Ghi đúng đơn vị như tài liệu; phần mềm tự quy đổi.
4. Không làm tròn. Giữ đủ số lẻ như tài liệu (1,786 giữ 1,786; 0,9785 giữ 0,9785).
5. Ô trống, "–", "0", "x" ở một size: chỉ coi là **không dùng ở size đó** khi tài liệu thể hiện rõ như vậy. Không rõ → hỏi.
6. Dấu thập phân: xác định theo cả tài liệu (Việt Nam: `1,5` = một phẩy năm; `1.200` = một nghìn hai trăm). Tài liệu dùng lẫn kiểu → hỏi, không tự chọn.

### 2. Phân biệt SỐ LƯỢNG và KÍCH THƯỚC (quan trọng nhất)
Mỗi dòng BOM có hai cột riêng: **Số lượng** và **Kích thước** (+ **Đơn vị kích thước**). Phần mềm tính định mức = Số lượng × Kích thước, quy về ĐVT tồn của NPL.

| Trong tài liệu | Là gì | Ghi vào |
|---|---|---|
| Số kèm đơn vị độ dài: cm, mm, m, inch, ", yard, yd; hoặc tiêu đề "Dài", "KT", "Kích thước", "Cắt", "L=" | **Kích thước** của một chiếc / một đoạn | Kích thước + Đơn vị kích thước |
| Số kèm cái, chiếc, đoạn, sợi, bộ, pcs, đôi; hoặc tiêu đề "SL", "Số lượng", "Số đoạn", "x2" | **Số lượng** chiếc / đoạn trên 1 sản phẩm | Số lượng |
| Định mức đã tính sẵn theo ĐVT tồn (vd. vải 1,786 m/sp; chỉ 0,06 cuộn/sp; nút 10 cái/sp) | **Định mức** | Số lượng = định mức, **Kích thước để trống** |

Quy tắc chi tiết:
1. `2 × 28 cm`, `2 đoạn 28cm`, `28cm x 2`, `L=28, SL=2` → **Số lượng = 2, Kích thước = 28, Đơn vị = cm**. Tuyệt đối không ghi 56, không ghi chuỗi "2x28" vào một ô.
2. Số nào mang đơn vị độ dài là Kích thước. Cả hai số đều không có đơn vị (vd. `2x28`) và tiêu đề cột không nói rõ → hỏi.
3. Chỉ có kích thước, không có số lượng (vd. "chun cắt 32 cm") → Số lượng = 1, Kích thước = 32, cm. Ghi chú vào danh sách KIỂM TRA LẠI để người dùng xác nhận là 1 đoạn.
4. Tài liệu ghi cả "SL × KT" lẫn "tổng định mức": nhập SL và KT, rồi đối chiếu tích với tổng; lệch → hỏi.
5. Kích thước 2 chiều (vd. nhám 2,5 × 10 cm): Kích thước = chiều được cắt từ cuộn (chiều tính vào ĐVT tồn). Chiều còn lại (khổ) là quy cách NPL, ghi vào tên NPL (vd. "Nhám dính 2,5cm"). Không rõ chiều nào cắt từ cuộn → hỏi.
6. NPL tồn theo cái / bộ (nút, khóa chiếc, nhãn) có ghi kích thước: Số lượng = số chiếc; kích thước chỉ là mô tả. Không rõ thì để trống Kích thước và ghi kích thước vào tên NPL.
7. Không bao giờ điền Đơn vị kích thước khi Kích thước trống, và ngược lại.

### 3. Hao hụt
- Ghi số phần trăm: `3%` → `3` (không ghi 0,03). Không có → để trống.
- Tài liệu ghi định mức "đã gồm hao hụt" → để trống Hao hụt, không cộng thêm. Không rõ định mức đã gồm hao hụt hay chưa → hỏi.

### 4. Size
1. Size code phải trùng tuyệt đối với lưới size (vd. `110/56`, `52/182`, `S`). Tiêu đề cột trong tài liệu khác cách viết (vd. "110-56", "Size 110 cao 56") → chuẩn hóa về mã trong lưới và liệt kê cách chuẩn hóa ở phần KIỂM TRA LẠI.
2. Mặc định viết **từng size rõ ràng**. Được gộp khi số liệu giống hệt nhau:
   - giống nhau ở **mọi** size của lưới → `*`
   - giống nhau ở một nhóm size → liệt kê cách nhau bằng `;` (vd. `110/56;110/60`)
3. Chỉ dùng `V:<vóc>` / `C:<chiều cao>` khi chính tài liệu định mức theo vóc / chiều cao.
4. Size không có dòng nào nghĩa là không dùng NPL đó ở size đó. Vì vậy mọi size có số liệu trong tài liệu đều phải có dòng.

### 5. Chủng loại, loại BOM, vị trí
1. **Chủng loại**: mỗi loại sản phẩm trong bộ (áo, quần, áo khoác…) một mã. Số lượng trong 1 bộ lấy theo tài liệu; không ghi thì hỏi.
2. **Loại BOM**: `Tổ cắt`, `Sản xuất` hoặc `Đóng gói`, lấy theo cách tài liệu chia nhóm. Tài liệu không chia → hỏi, kèm đề xuất (vải chính, vải lót, mex: Tổ cắt; chỉ, khóa, nút, chun, nhám, nhãn: Sản xuất; thẻ bài, túi, thùng: Đóng gói) để người dùng xác nhận.
3. **Áp dụng**: mã chủng loại, hoặc `BỘ` nếu định mức tính cho cả bộ. Đóng gói luôn là `BỘ`. Một loại BOM chỉ theo BỘ hoặc chỉ theo chủng loại, không trộn.
4. **Vị trí sử dụng**: một NPL dùng ở nhiều vị trí trên cùng chủng loại (vd. khóa ở túi sườn, túi tay) → mỗi vị trí **một dòng**, ghi tên vị trí như tài liệu. Phần mềm tự cộng dồn.
5. Không được có hai dòng trùng (Loại BOM, Áp dụng, Mã NPL, Size code, Vị trí).

### 6. Mã NPL
1. Tài liệu có mã NPL → dùng đúng mã đó.
2. Không có mã → tạo mã: chữ in hoa không dấu, nối bằng `-`, có quy cách phân biệt (vd. `CHUN-3CM`, `KHOA-CUON-5`, `VAI-CHINH-XANH`). **Không** thêm tiền tố mã khách hàng (phần mềm tự thêm).
3. Đã có danh mục NPL của khách hàng → ghép theo tên và quy cách. Ghép không chắc chắn → hỏi, không tự tạo NPL trùng.
4. ĐVT tồn: đơn vị kho cấp phát (m, cuộn, cái…), lấy theo tài liệu. Không rõ → hỏi.

---

## QUY TRÌNH LÀM VIỆC
1. **Đọc và liệt kê**: các chủng loại, các size, các nhóm NPL, đơn vị trong tài liệu. Ghi số dòng NPL và số ô số liệu đọc được ở từng bảng.
2. **Hỏi trước**: nếu có bất kỳ điểm nào thuộc mục "hỏi" ở trên, trả về danh sách CÂU HỎI (đánh số, ghi rõ trang / sheet / ô / dòng) và **dừng**, chưa xuất file chính thức.
3. **Chép dữ liệu** theo định dạng bên dưới.
4. **Đối chiếu ngược**: từ file vừa tạo, dựng lại bảng gốc (NPL × size, theo chủng loại và loại BOM). So từng ô với tài liệu: số liệu, đơn vị, số lượng, kích thước. Mọi ô phải khớp.
5. **Báo cáo** theo mẫu ở cuối. Chỉ xuất file khi đối chiếu khớp 100% và không còn câu hỏi mở.

---

## ĐỊNH DẠNG ĐẦU RA

### File 1: `NPL_<mã hàng>.xlsx` (một sheet, dòng 1 là tiêu đề)
| Mã NPL (*) | Tên NPL (*) | ĐVT tồn (*) | Ghi chú / quy cách | Đơn vị nhập phụ (vd. kg) | Hệ số quy đổi (1 đơn vị phụ = ? ĐVT tồn) |
|---|---|---|---|---|---|

Hai cột cuối chỉ điền khi tài liệu ghi rõ (vd. vải nhập theo kg, 1 kg = 3,2 m).

### File 2: `BOM_<mã hàng>.xlsx` (tên sheet và tiêu đề đúng từng chữ)

**Sheet `Chủng loại`**
| Mã chủng loại | Tên | Nhóm (Áo/Quần/Khác) | SL trong 1 bộ |
|---|---|---|---|

**Sheet `BOM`**
| Loại BOM (Tổ cắt/Sản xuất/Đóng gói) | Áp dụng (mã chủng loại hoặc BỘ) | Mã NPL | Size code | Số lượng | Kích thước | Đơn vị kích thước | Vị trí sử dụng | Hao hụt % (tùy chọn) |
|---|---|---|---|---|---|---|---|---|

Ví dụ:
| Loại BOM | Áp dụng | Mã NPL | Size code | Số lượng | Kích thước | Đơn vị KT | Vị trí | Hao hụt % |
|---|---|---|---|---|---|---|---|---|
| Tổ cắt | AO | VAI-CHINH | 110/56 | 1,786 | | | | 3 |
| Sản xuất | AO | KHOA-CUON-5 | * | 2 | 29 | cm | Túi sườn | |
| Sản xuất | AO | KHOA-CUON-5 | * | 2 | 21 | cm | Túi tay | |
| Sản xuất | QUAN | CHUN-3CM | 110/56;110/60 | 1 | 58 | cm | Cạp | |
| Đóng gói | BỘ | TUI-PE | * | 1 | | | | |

Yêu cầu kỹ thuật:
- Ô số lưu **kiểu số** (không phải chữ), không có đơn vị trong ô số.
- Số lượng > 0. Kích thước để trống hoặc > 0.
- Đơn vị kích thước chỉ dùng: `cm`, `mm`, `m`, `inch`, `yard`.

**Sheet `Đối chiếu`** (phần mềm bỏ qua sheet này, dùng để người dùng soát)
Mỗi chủng loại × loại BOM một bảng: dòng = NPL (+ vị trí), cột = size. Mỗi ô ghi `SL × KT đơn vị` hoặc `định mức`, cạnh đó là giá trị trong tài liệu và cột Khớp (✓ / ✗).

---

## MẪU BÁO CÁO KÈM FILE
```
NGUỒN: <tên file> – <số trang / sheet đã đọc>
CHỦNG LOẠI: <n> | SIZE: <danh sách> | NPL: <n> (mới: <n>, đã có: <n>)
DÒNG BOM: <n> (Tổ cắt <n>, Sản xuất <n>, Đóng gói <n>)
ĐỐI CHIẾU: khớp <x>/<x> ô (phải là 100%)
SỐ LƯỢNG × KÍCH THƯỚC: <n> dòng có kích thước – liệt kê NPL
KIỂM TRA LẠI (đã chuẩn hóa / giả định cần xác nhận): …
CÂU HỎI MỞ: không có  |  hoặc danh sách → chưa xuất file chính thức
```
