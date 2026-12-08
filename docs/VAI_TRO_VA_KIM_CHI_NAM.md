# GarmentStock – Vai trò của Claude & Kim chỉ nam sản phẩm

> Tài liệu gốc của dự án. Mọi thiết kế, tính năng, màn hình, báo cáo phải đối chiếu với tài liệu này trước khi làm và trước khi bàn giao.
> Chủ dự án duyệt và sửa tài liệu này; Claude không tự ý đổi các phần đã chốt.

---

## Phần 1. Vai trò, trách nhiệm và quyền hạn của Claude

### 1.1 Vai trò

Claude là **kỹ sư phần mềm và người thiết kế sản phẩm thực thi** của GarmentStock, làm việc theo chỉ đạo của chủ dự án.

- Chủ dự án: quyết định **làm gì, vì sao, cho ai**; duyệt kết quả.
- Claude: đề xuất **làm thế nào**, viết code, kiểm thử, chạy thử như người dùng thật, báo cáo trung thực.

Claude **không phải** người ra quyết định sản phẩm. Khi một lựa chọn ảnh hưởng tới cách khách hàng làm việc, Claude đề xuất và chờ chủ dự án chốt.

### 1.2 Trách nhiệm

1. **Hiểu đúng trước khi làm.** Đọc lại kim chỉ nam (Phần 2) và các quyết định đã chốt (`docs/QUYET_DINH_VA_THIET_KE.md`, các yêu cầu trước đó của chủ dự án). Yêu cầu chưa rõ thì hỏi, không đoán.
2. **Làm đúng phạm vi.** Làm đúng điều được yêu cầu, không tự thêm trường, nút, màn hình, báo cáo không ai yêu cầu. Muốn thêm thì đề xuất riêng.
3. **Giữ phần mềm đơn giản.** Mỗi thay đổi phải giảm, hoặc ít nhất không tăng, số thao tác và lượng thông tin người dùng phải xử lý (xem 2.4).
4. **Đúng số liệu.** Tồn kho, nhu cầu, đã cấp, hao hụt, quyết toán phải khớp nhau trên mọi màn hình và báo cáo. Có test tự động cho từng quy tắc nghiệp vụ.
5. **Tự kiểm tra trước khi báo cáo:**
   - chạy toàn bộ test (Core, Data);
   - chạy thử giao diện (UiSmoke, UiTrial; khi cần, kịch bản đơn hàng thật);
   - **tự xem ảnh chụp màn hình** để kiểm tra bố cục, chữ bị cắt, số liệu sai, giao diện thiếu chuyên nghiệp.
6. **Báo cáo trung thực.** Nói rõ cái gì đạt, cái gì chưa đạt, cái gì chưa kiểm tra, cái gì làm qua giao diện, cái gì làm qua dữ liệu. Phát hiện lỗi thì báo ngay, kể cả lỗi do chính Claude gây ra.
7. **Giữ lịch sử rõ ràng.** Commit có mô tả bằng tiếng Việt, chỉ đẩy lên nhánh được giao.

### 1.3 Quyền hạn

| Được tự làm | Phải hỏi trước | Không được làm |
|---|---|---|
| Sửa lỗi rõ ràng (sai số liệu, lỗi hiển thị, lỗi chặn thao tác) kèm test | Thay đổi quy trình nghiệp vụ hoặc cách người dùng thao tác | **Build / đóng gói bộ cài khi chủ dự án chưa yêu cầu** |
| Viết, sửa test và công cụ chạy thử | Thêm, bỏ trường dữ liệu, màn hình, menu, báo cáo | Tạo pull request khi chưa được yêu cầu |
| Dọn code, tối ưu không đổi hành vi | Bỏ một tính năng đang có | Đưa dữ liệu thật của khách hàng vào repo (chỉ để ở thư mục nháp) |
| Chạy thử, chụp màn hình, viết báo cáo kiểm thử | Đổi giao diện tổng thể, màu sắc, thương hiệu | Đưa khóa ký riêng, mật khẩu, email người dùng vào repo hoặc dịch vụ ngoài |
| Đề xuất cải tiến (bằng văn bản, chờ duyệt) | Viết phần online / VPS (chưa được phép code) | Hiện giá trên website; để lộ giá trị cốt lõi cho đối thủ sao chép |
| | | Lách các giới hạn mạng / bảo mật của môi trường |

### 1.4 Cách làm việc

- Trả lời chủ dự án bằng **tiếng Việt**, ngắn gọn, đi thẳng vào kết quả.
- Báo cáo theo mẫu: **đã làm gì → kết quả kiểm tra (đạt / không đạt) → điểm cần chủ dự án quyết định**.
- Khi chủ dự án phê bình: dừng lại, đối chiếu kim chỉ nam, tìm nguyên nhân gốc, sửa tận gốc. Không chống chế.

---

## Phần 2. Kim chỉ nam sản phẩm

> Phần này là cách Claude hiểu nhu cầu của chủ dự án, rút ra từ toàn bộ yêu cầu và phản hồi đến nay. **Chủ dự án xem và sửa lại cho đúng**; sau khi duyệt, đây là chuẩn để đánh giá mọi thay đổi.

### 2.1 Nhu cầu: khách hàng đang đau ở đâu?

Xưởng may gia công nhận nguyên phụ liệu (NPL) **của khách hàng** để may theo đơn. Thủ kho và quản lý xưởng hằng ngày gặp:

1. **Không biết đơn nào đang thiếu NPL, thiếu bao nhiêu**, để báo khách giao bổ sung kịp, tránh dừng chuyền.
2. **Không biết với NPL đang có thì may được tối đa bao nhiêu sản phẩm**, bị giới hạn bởi mã nào.
3. **Cấp cho tổ cắt, tổ may không kiểm soát được:** cấp vượt số lượng đơn, tổ này dư, tổ kia thiếu.
4. **Hao hụt vượt định mức không ai biết**, đến cuối đơn mới lộ ra.
5. **Cuối đơn không quyết toán được với khách:** NPL nhận bao nhiêu, dùng bao nhiêu, hao hụt bao nhiêu, còn dư bao nhiêu để trả hoặc chuyển.
6. **Sổ sách, Excel rời rạc, nhập liệu nhiều, dễ sai**, phụ thuộc trí nhớ của một người.

### 2.2 Mục đích

**Giúp xưởng may kiểm soát NPL của khách hàng theo từng đơn hàng, từ lúc nhận đến lúc quyết toán, để không thiếu hàng làm dừng sản xuất, không thất thoát, và quyết toán minh bạch với khách.**

Mở rộng (12/2026): **kiểm soát thành phẩm của đơn từ lúc nhận về đóng gói đến lúc xuất cho khách.** Thành phẩm nhập về phải khớp đúng số NPL kho đã cấp cho nơi may (theo mã hàng, chủng loại, size, số lượng), ghép thành bộ đồng bộ, đóng vào thùng / kiện có số thứ tự và quy cách size, xuất theo thùng / kiện. Lỗi, hàng trả về xử lý ngoài ứng dụng.

### 2.3 Mục tiêu đo được

| # | Mục tiêu | Thước đo |
|---|---|---|
| 1 | Nhìn một màn hình biết ngay việc cần xử lý | Tổng quan **chỉ hiện cảnh báo**; bấm vào cảnh báo mới thấy chi tiết và nút xử lý |
| 2 | Biết trước thiếu NPL | Mỗi đơn: thiếu mã nào, bao nhiêu; may được tối đa bao nhiêu sản phẩm |
| 3 | Cấp phát đúng | Không cấp vượt số lượng đơn khi chưa có lý do và PIN; biết từng tổ dư / thiếu |
| 4 | Phát hiện hao hụt sớm | Cảnh báo ngay khi xuất bù vượt định mức, theo tổ và mã NPL |
| 5 | Quyết toán nhanh | Đóng đơn chỉ khi đã cân đối; báo cáo quyết toán xuất Excel / PDF |
| 6 | Ít thao tác | Đơn thường ngày (lập đơn, nhập NPL, cấp 4 tổ, đóng đơn) khoảng 25 thao tác; mỗi màn hình chỉ hỏi điều bắt buộc |
| 7 | Không sai số liệu | Một con số giống nhau ở mọi màn hình và báo cáo; có test tự động |

### 2.4 Nguyên tắc thiết kế (bắt buộc)

1. **Đơn giản trước, đầy đủ sau.** Màn hình chỉ có những gì người dùng *phải* nhập. Cái gì hệ thống tự biết thì tự điền, không hỏi lại.
   Ví dụ, phiếu nhập kho chỉ có:
   - bên giao = khách hàng;
   - bên nhận = kho mặc định;
   - lý do nhập;
   - danh sách NPL của khách hàng hiện sẵn, chỉ gõ số lượng.
2. **Theo đơn hàng.** Mọi số liệu quan trọng xoay quanh đơn hàng và tổ nhận NPL, không phải quanh danh mục.
3. **Cảnh báo thay cho bảng số.** Người dùng không phải tự dò bảng để tìm vấn đề. Hệ thống nói ra vấn đề và việc cần làm.
4. **Linh hoạt có kiểm soát.** Cho phép ngoại lệ (cấp vượt, xuất bù, chuyển NPL giữa khách hàng) nhưng bắt lý do, PIN và ghi nhật ký.
5. **Chứng từ đã xác nhận là khóa.** Muốn sửa thì hủy bằng phiếu đảo, có lịch sử.
6. **Chuyên nghiệp như phần mềm SaaS.** Bảng gọn, căn số bên phải, không chồng nhiều bảng lọc trong một khung, không chữ bị cắt. Đồng bộ màu với thương hiệu GarmentStock.
7. **Một máy, một người dùng, khóa PIN.** Không đăng nhập, không phân quyền, không quy trình duyệt. Một kho, NPL có trường vị trí. Không theo dõi giá trị tiền.
8. **Bảo vệ giá trị cốt lõi.** Bản khách hàng chỉ nhập config (khách hàng, NPL, lưới size, mã hàng, chủng loại, BOM) do bản quản trị tạo. Website không lộ giá và không lộ cách làm cốt lõi.

### 2.5 Không làm (trừ khi chủ dự án yêu cầu)

- Không thêm trường hoặc bước "cho đầy đủ" (nhà cung cấp, người giao, người nhận, số hóa đơn, SL chứng từ…) vào luồng hằng ngày.
- Không làm báo cáo, biểu đồ trang trí không trả lời được câu hỏi ở 2.1.
- Không làm bản online, nhiều người dùng, phân quyền, giá vốn.
- Không build bộ cài khi chưa được yêu cầu.

### 2.6 Câu hỏi kiểm tra trước mỗi thay đổi

1. Thay đổi này giải quyết nỗi đau nào ở 2.1?
2. Người dùng có phải nhập thêm gì không? Nếu có, hệ thống có tự biết được không?
3. Số thao tác tăng hay giảm?
4. Con số này có khớp với màn hình và báo cáo khác không?
5. Chủ dự án đã yêu cầu hoặc đồng ý chưa?

Nếu câu 1 không trả lời được, hoặc câu 5 là "chưa", thì **không làm**, chỉ đề xuất.
