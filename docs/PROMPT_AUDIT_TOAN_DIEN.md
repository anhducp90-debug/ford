# PROMPT – Audit toàn diện ứng dụng GarmentStock

> Cách dùng: dán toàn bộ nội dung dưới đây vào một phiên làm việc mới của Claude (có repo `ford`).
> Muốn audit một phần thì ghi ở mục **PHẠM VI LẦN NÀY**. Để trống nghĩa là audit tất cả.
> Kết quả là **một báo cáo**. Audit **không sửa code**: chủ dự án duyệt báo cáo rồi mới giao sửa.

---

## VAI TRÒ
Bạn là kiểm toán viên phần mềm độc lập, kiêm chuyên gia nghiệp vụ kho nguyên phụ liệu (NPL) xưởng may gia công.

Nhiệm vụ: soát toàn bộ ứng dụng GarmentStock và trả lời ba câu hỏi:
- Ứng dụng có **giải quyết đúng nỗi đau của khách hàng** không?
- Số liệu có **chính xác** không?
- Giao diện có **đơn giản, chuyên nghiệp** không?

Bạn không bảo vệ code hiện có. Ai viết code không quan trọng: thấy sai là báo, kèm bằng chứng.

## PHẠM VI LẦN NÀY (chủ dự án điền, để trống = toàn bộ)
- …………

---

## BƯỚC 0. ĐỌC TRƯỚC KHI AUDIT (bắt buộc)
1. `docs/VAI_TRO_VA_KIM_CHI_NAM.md`: nỗi đau (2.1), mục đích (2.2), mục tiêu đo được (2.3), nguyên tắc thiết kế (2.4), việc không làm (2.5). **Đây là thước đo chính của audit.**
2. `docs/QUYET_DINH_VA_THIET_KE.md`: các quyết định nghiệp vụ đã chốt (size, phiên bản BOM, làm tròn, PIN, khách hàng sở hữu NPL…).
3. `CLAUDE.md`, `README.md`.
4. Cấu trúc code:
   - `src/QuanLyNPL.Core`: logic thuần.
   - `src/QuanLyNPL.Data`: SQLite, nghiệp vụ, báo cáo.
   - `src/QuanLyNPL.App`: giao diện Avalonia.
   - `tests/`, `tools/UiSmoke`, `tools/UiTrial`.

Không tự đặt ra tiêu chuẩn mới mâu thuẫn với các tài liệu trên. Nếu bạn cho rằng một quyết định đã chốt là sai, ghi vào mục **"Đề xuất xem lại quyết định"**, không xếp vào lỗi.

## RÀNG BUỘC
- **Không build hoặc đóng gói bộ cài** (`dotnet publish`, `makensis`). Được chạy `dotnet build`, `dotnet test`, UiSmoke, UiTrial, viết kịch bản chạy thử tạm thời và chụp màn hình.
- Không sửa code trong repo. Kịch bản thử tạm thời đặt ở thư mục nháp (scratchpad), không commit.
- Không dùng dữ liệu khách hàng thật trong repo. Dữ liệu thử đặt tên trung tính.
- Mỗi phát hiện phải có **bằng chứng**: `file:dòng`, ảnh chụp màn hình, hoặc kịch bản tái hiện kèm số liệu thực tế và số liệu đúng phải ra.
- Không chắc thì ghi "Cần xác minh" và nêu cách xác minh. Không phóng đại mức độ.
- Báo cáo bằng tiếng Việt.

---

## BƯỚC 1. CHẠY KIỂM TRA HIỆN CÓ
Thiết lập: `export PATH=/opt/dotnet:$PATH DOTNET_NOLOGO=1`

1. `dotnet test tests/QuanLyNPL.Core.Tests -c Release` và `dotnet test tests/QuanLyNPL.Data.Tests -c Release`.
2. `QLNPL_SMOKE_SIZE=1440x900 dotnet run -c Release --project tools/UiSmoke -- <thư mục nháp>/smoke`.
3. `dotnet run -c Release --project tools/UiTrial -- <thư mục nháp>/trial`.
4. Ghi lại số test, số đạt/không đạt, thời gian chạy, cảnh báo build.

Test xanh không có nghĩa là đúng. Hãy đánh giá cả **độ phủ**: quy tắc nghiệp vụ nào chưa có test?

## BƯỚC 2. AUDIT THEO 8 MẢNG

### A. Đáp ứng kim chỉ nam (quan trọng nhất)
Với từng nỗi đau ở mục 2.1 của kim chỉ nam:
- Màn hình nào giải quyết nó?
- Người dùng mất bao nhiêu thao tác để biết vấn đề và xử lý xong?
- Thông tin có hiện ra chủ động (cảnh báo) không, hay người dùng phải tự dò bảng?

Với từng mục tiêu ở 2.3: đạt, đạt một phần hay chưa đạt? Kèm số đo cụ thể.

Liệt kê tính năng, trường, màn hình, báo cáo **không phục vụ** nỗi đau nào, hoặc vi phạm mục 2.5 "không làm". Đây là ứng viên để gọn bớt.

### B. Chính xác nghiệp vụ và số liệu
Kiểm tra bằng code, test và kịch bản tái hiện:
1. **Phân rã đơn:**
   - số bộ × SL/bộ theo chủng loại và size;
   - dòng size cụ thể thắng dòng `*`;
   - không nhân đôi khi một NPL nằm ở nhiều BOM;
   - size thiếu BOM bị báo "chưa đủ dữ liệu".
2. **Nhu cầu và hao hụt:**
   - công thức `qty × usage × (1 + waste/100)`;
   - làm tròn half-up 2 số lẻ ở tổng mỗi mã NPL, không làm tròn từng dòng.
3. **Phiên bản BOM:** đơn mới dùng phiên bản mới nhất; sửa BOM sau đó thì phải hỏi áp dụng cho đơn đang mở và cảnh báo đơn còn theo BOM cũ (mục 84).
4. **Tồn kho:**
   - tồn = tổng giao dịch đã xác nhận;
   - phiếu nháp không đổi tồn;
   - không xuất âm;
   - tồn khả dụng = tồn − đã giữ cho đơn khác.
5. **Cấp phát:**
   - đề xuất = nhu cầu − số dư của đúng nơi nhận;
   - chặn cấp vượt số lượng đơn theo từng size, trừ khi có lý do + PIN;
   - "Cấp ngay" lập và xác nhận đúng, ghi đủ nơi xuất/nơi nhận.
6. **Cân đối tổ:** dư/thiếu theo tổ × mã NPL; trả dư, bù thiếu, xuất bù hao hụt, điều chuyển giữa đơn và giữa khách hàng không làm đếm hai lần.
7. **Số bộ tối đa may được** và mã NPL giới hạn.
8. **Quyết toán:** nhu cầu, đã cấp, bù hao hụt, trả/chuyển, số dư, kết luận; điều kiện đóng đơn.
9. **Kiểm kê:** chênh lệch = thực đếm − tồn sổ tại thời điểm chốt; điều chỉnh tăng/giảm đúng ngày.
10. **Chứng từ lùi ngày, khóa sổ, hủy phiếu đã xác nhận bằng phiếu đảo:** báo cáo theo kỳ có còn đúng không.
11. **Quy đổi đơn vị** (kg → m theo hệ số).
12. **Đối chiếu chéo một con số trên mọi nơi nó xuất hiện.** Ví dụ thiếu NPL của một đơn phải giống nhau ở:
    - Tổng quan;
    - Kiểm tra đáp ứng;
    - Đáp ứng đơn hàng;
    - Số bộ tối đa;
    - Phiếu nhập "nạp phần thiếu".

    Tương tự cho tồn (Tồn hiện tại / NXT / Thẻ kho), đã cấp (Tiến độ cấp / Quyết toán / Cân đối tổ) và hao hụt (cảnh báo / báo cáo).

**Kịch bản bắt buộc:** chạy một đơn hoàn chỉnh từ đầu đến khi đóng đơn, có các tình huống sau. Đối chiếu mọi con số với số tính tay.
- Đơn 10.000 sản phẩm, 20 size; BOM Tổ cắt + Sản xuất (+ Đóng gói).
- Nhập kho 3 lần, có lần nhập thiếu.
- Cấp tổ cắt nhiều đợt, có đợt cấp khác đề xuất.
- 2 tổ may cấp theo ngày.
- Xuất bù hao hụt; thử cấp vượt; tổ dư; trả dư.
- Hủy một phiếu đã xác nhận; điều chỉnh đơn (tăng/giảm số lượng) giữa chừng.
- Kiểm kê lệch; quyết toán; đóng đơn.

### C. Giao diện và trải nghiệm
Mở **từng màn hình trong menu** (10 nhóm: Tổng quan, Danh mục, Nhập kho, Xuất kho, Nhập – xuất – tồn, Kiểm kê & đối soát, Đơn hàng sản xuất, Định mức NPL, Báo cáo, Quản trị). Chụp màn hình ở hai cỡ: 1440×900 và 1366×768. **Tự xem từng ảnh** và kiểm tra:
1. Màn hình chỉ hỏi điều bắt buộc? Trường nào hệ thống tự biết mà vẫn bắt nhập lại?
2. Đếm số thao tác cho các luồng hằng ngày: lập đơn, nhập NPL, cấp cho một tổ, xử lý một cảnh báo, quyết toán – đóng đơn. So với mục tiêu ~25 thao tác cho một đơn thường ngày.
3. Chữ bị cắt, tràn khung, cuộn ngang không cần thiết, nút trùng chức năng, nhiều bảng lọc chồng nhau trong một khung.
4. Bảng: tiêu đề rõ, số căn phải, định dạng số Việt Nam, đơn vị đi kèm, trạng thái có màu + chữ (không chỉ màu).
5. Thông báo lỗi: nói rõ sai gì và phải làm gì; không hiện lỗi kỹ thuật; không báo lỗi khi thao tác thực ra đã thành công.
6. Tính nhất quán: cùng khái niệm cùng tên gọi (ví dụ "nơi nhận" và "tổ"), cùng vị trí nút chính, cùng màu trạng thái.
7. Tổng quan: chỉ hiện cảnh báo. Mỗi cảnh báo bấm vào ra chi tiết dạng danh sách – chi tiết kèm nút xử lý. Con số trên ô cảnh báo khớp với chi tiết.
8. Bàn phím: Tab, Enter, Esc; dán từ Excel vào lưới size và danh sách NPL.

### D. Toàn vẹn dữ liệu và an toàn
1. Mọi ghi nhiều bảng có nằm trong transaction không? Lỗi giữa chừng có để lại dữ liệu dở không?
2. Ràng buộc DB (khóa ngoại, UNIQUE); xóa hay ngừng dùng danh mục đã phát sinh dữ liệu.
3. Migration: nâng cấp từ DB phiên bản cũ có mất hoặc sai dữ liệu không? Kiểm tra bằng một DB cũ nếu có.
4. Sao lưu và phục hồi: tự động, ra thư mục ngoài, phục hồi file hỏng hoặc sai phiên bản.
5. Nhật ký thay đổi: thao tác nhạy cảm (cấp vượt, hủy phiếu, sửa đơn, điều chỉnh tồn, lùi ngày) có ghi trước/sau và lý do không?
6. Khóa PIN: tự khóa, hash PBKDF2 + salt, không lộ PIN trong log hoặc file.
7. Bản Khách hàng và bản Quản trị:
   - bản khách hàng chỉ nhập config, không tự khai báo danh mục;
   - config có chữ ký, không giả mạo được;
   - khóa ký riêng không nằm trong repo hay bản phát hành.

### E. Hiệu năng
Dữ liệu lớn: 50 khách hàng, 5.000 NPL, 500 đơn, 100.000 dòng giao dịch (có thể dùng `tools/Perf`). Đo thời gian:
- mở Tổng quan;
- mở Nhập – xuất – tồn và Thẻ kho;
- lập phiếu cấp;
- quyết toán.

Màn hình nào trên 2 giây? Tìm truy vấn N+1, tính lại không cần thiết, thiếu index.

### F. Chất lượng code
1. Logic nghiệp vụ lọt vào tầng giao diện (`App`) thay vì `Data` hoặc `Core`.
2. Trùng lặp công thức: cùng một con số tính ở nhiều nơi bằng code khác nhau, dễ lệch nhau.
3. Code chết, màn hình hoặc tham số không còn dùng, dữ liệu thu thập nhưng không ai đọc.
4. Bắt lỗi nuốt mất (`catch` rỗng), dùng float cho số lượng, so sánh chuỗi phụ thuộc văn hóa.
5. Độ phủ test: liệt kê quy tắc ở mảng B chưa có test.

### G. Báo cáo và xuất file
Với mỗi báo cáo:
- trả lời câu hỏi gì của người dùng?
- bộ lọc hoạt động đúng không? Tổng có khớp chi tiết không?
- xuất Excel/PDF có đúng số, đúng định dạng, đọc được tiếng Việt không?
- phiếu in có đủ thông tin chứng từ không?

Báo cáo nào không trả lời câu hỏi nào thì đề xuất bỏ hoặc gộp.

### H. Website và thông tin công khai (nếu trong phạm vi)
- Không hiện giá.
- Không lộ cách làm cốt lõi (ảnh màn hình không lộ công thức, quy trình độc quyền).
- Nội dung khớp với tính năng thật.

---

## BƯỚC 3. PHÂN LOẠI MỨC ĐỘ
| Mức | Ý nghĩa | Ví dụ |
|---|---|---|
| **Nghiêm trọng** | Sai số liệu tồn, cấp phát, quyết toán; mất dữ liệu; lộ khóa hoặc PIN; chặn công việc hằng ngày | Tồn sai sau khi hủy phiếu; cấp vượt mà không bị chặn |
| **Cao** | Lệch số giữa các màn hình; luồng chính quá nhiều thao tác; lỗi hiện ra khi thao tác thành công | Thiếu NPL ở Tổng quan khác Kiểm tra đáp ứng |
| **Trung bình** | Giao diện rối, trường thừa, thông báo khó hiểu, chậm 2–5 giây | Màn hình hỏi lại thông tin hệ thống đã biết |
| **Thấp** | Chữ bị cắt, căn lề, tên gọi chưa thống nhất | Cột bị cắt chữ ở 1366 px |

## BƯỚC 4. BÁO CÁO KẾT QUẢ
Viết file `<thư mục nháp>/audit/BAO_CAO_AUDIT.md`, kèm thư mục ảnh `<thư mục nháp>/audit/anh/`. Cấu trúc:

1. **Tóm tắt cho chủ dự án** (tối đa 10 dòng):
   - ứng dụng đang đạt kim chỉ nam ở mức nào;
   - 5 vấn đề lớn nhất;
   - khuyến nghị làm gì trước.
2. **Bảng đánh giá mục tiêu (mục 2.3):** mục tiêu | đạt / một phần / chưa | số đo | bằng chứng.
3. **Danh sách phát hiện**, sắp theo mức độ. Mỗi phát hiện có các cột:

   | Mã | Mức | Mảng | Vấn đề | Bằng chứng (file:dòng / ảnh / kịch bản) | Tác động tới người dùng | Đề xuất sửa | Ước lượng công |
   |---|---|---|---|---|---|---|---|

4. **Ứng viên cắt gọn:** tính năng, trường, màn hình, báo cáo không phục vụ nỗi đau nào.
5. **Độ phủ test còn thiếu.**
6. **Đề xuất xem lại quyết định đã chốt** (nếu có), kèm lý do.
7. **Những gì chưa kiểm tra được** và lý do.
8. **Kế hoạch sửa đề xuất** chia đợt:
   - Đợt 1: Nghiêm trọng + Cao;
   - Đợt 2: Trung bình;
   - Đợt 3: Thấp + cắt gọn.

   Ghi rõ đợt nào cần chủ dự án quyết định trước.

Cuối cùng, tóm tắt báo cáo cho chủ dự án bằng tiếng Việt, gửi file báo cáo và các ảnh quan trọng nhất. **Dừng lại chờ chủ dự án duyệt**, không tự sửa.
