# Thiết kế giao diện GarmentStock – khảo sát & hệ thống thiết kế

Nguồn sự thật là phần mềm hiện tại: mọi màn, trường, nút, bảng dưới đây lấy từ mã nguồn `src/QuanLyNPL.App`. Không thêm chức năng, trường, nút hay báo cáo nào trong đợt redesign; chỉ chỉnh cách trình bày.

## 1. Khảo sát giao diện hiện có (12/2026)

**Công nghệ**: Avalonia 11 (Fluent theme), dựng giao diện bằng C# (không XAML); thành phần dùng chung ở `Ui.cs`, `FilterGrid.cs`, `Screen.cs`, `MainWindow.cs`, `Flow.cs`, `Screens/HubScreens.cs`.

**Khung ứng dụng**: menu trái (7 phân hệ, bản Lite 5), thanh trên (đường dẫn, tra cứu, chuông phiếu nháp, phím tắt, khóa), vùng nội dung, thanh trạng thái (thông báo + nút Mở tệp / In phiếu vừa lập), lớp cửa sổ nổi (modal), màn khóa PIN.

**41 màn hình** (mỗi màn kế thừa `Screen`: tiêu đề + mô tả + thân):

| Phân hệ | Màn |
|---|---|
| Tổng quan | Việc cần làm, Tổng quan đơn hàng & NPL, Báo cáo ngày, Tra cứu nhanh |
| Đơn hàng | Đơn hàng, Chi tiết đơn hàng, Kiểm tra đáp ứng, Điều chỉnh đơn, Quyết toán & đóng đơn |
| Kho NPL | Phiếu nhập, Cấp phát cho tổ, Trả NPL & cấp bổ sung, Cân đối tổ, Kiểm kê & điều chỉnh tồn, Xuất khác, Chuyển NPL giữa khách hàng, Điều chuyển NPL dư |
| Kho thành phẩm | Tiến độ đóng gói, Nhập thành phẩm, Đóng thùng / kiện, Xuất thành phẩm, Tồn thành phẩm, Báo cáo thành phẩm |
| Báo cáo | 19 báo cáo dạng bảng (Tồn hiện tại, Nhập – xuất – tồn, Thẻ kho, …), Cân đối cấp phát, Thư viện báo cáo |
| Thiết lập | Khách hàng, Nơi xuất / Nơi nhận, Nhà cung cấp, Mã hàng, Chủng loại, Lưới size, Nguyên phụ liệu, BOM & định mức, Định mức một bộ, Gói cấu hình mã hàng |
| Hệ thống | Sao lưu / Phục hồi, Bảo mật & khóa PIN, Khóa sổ & kiểm tra dữ liệu, Nhật ký thay đổi, Dọn dữ liệu |

**Thành phần đang dùng**: khung (card), khung phiếu (đầu khung + khu + thanh thao tác), hàng ô nhập có nhãn, ô nhập, ô chọn, ô ngày, ô đánh dấu, nút chọn một, nút (chính / phụ / nguy hiểm / trong suốt), thông báo (banner), nhãn trạng thái (chip), bảng lọc kiểu Excel (FilterGrid), bảng nhập theo dòng (LinesEditor), lưới size ma trận (SizeMatrix), khung thu gọn (Expander), thẻ con (TabsScreen), ô số liệu (Stat), thanh tiến độ, dải quy trình, cửa sổ nổi, hộp thoại xác nhận / PIN.

**Điểm chưa hợp lý tìm thấy và đã xử lý**:
- Màn Thiết lập: bảng danh sách và hàng nút "… đang chọn" (ngừng sử dụng, xóa) nằm trơ ngoài khung → gom vào khung "Danh sách …" (Khách hàng, Mã hàng, Nơi xuất / Nơi nhận, Nguyên phụ liệu, Lưới size, Nhà cung cấp).
- Nhãn đơn vị sau ô nhập ("phút không thao tác", "% nhu cầu") bị ghép với nút phía sau thành nhãn của nút → đổi thành chữ thường cạnh ô nhập.
- Nút lưu chung hàng với ô "Lý do" (Kiểm kê, Chuyển NPL) → tách xuống thanh thao tác.
- Ô ngày vẽ thiếu biểu tượng lịch; bộ lọc báo cáo dính nhau; số âm cùng màu số dương; chữ gợi ý bị cắt (các đợt trước).

## 2. Hệ thống thiết kế ("Denim & Chalk")

### Màu (`Ui.cs`)
| Token | Giá trị | Dùng cho |
|---|---|---|
| `Navy` (mực denim) | `#14213D` | tiêu đề, nút chính (nền), chữ đậm |
| `Ink` | `#1A2233` | chữ nội dung |
| `Muted` | `#667085` | chữ phụ, nhãn ô nhập, tiêu đề cột |
| `Bg` (phấn) | `#F5F4F0` | nền vùng làm việc |
| `Surface` / `Surface2` | `#FFFFFF` / `#F8F7F3` | nền khung, bảng / thanh thao tác, tiêu đề cột |
| `Line` / `LineStrong` | `#E7E4DC` / `#D6D1C4` | viền khung, kẻ bảng / viền ô nhập, đường chỉ may |
| `Teal` (sợi chỉ) | `#0FB5A3` (đậm `#0B8C7F`, nhạt `#E4F6F3`) | điểm nhấn duy nhất: mục menu đang mở, bước quy trình, viền ô đang nhập, phiếu đang làm dở |
| `Ok` / `Warn` / `Bad` | `#127A57` / `#A65A06` / `#BE3228` (+ nền nhạt) | trạng thái – luôn kèm chữ, không dùng màu đơn thuần |

### Chữ
Một phông Inter (đủ Việt, Nga). Tiêu đề trang 22 đậm; tiêu đề khung 14,5 đậm vừa; nội dung 13,5; chữ phụ 12,5; nhãn nhóm (`Ui.Overline`) 11 in hoa giãn chữ; tiêu đề cột bảng 12 đậm vừa màu `Muted`.

### Khoảng cách, bo góc, bóng
- Vùng làm việc lề 28; khung cách nhau 14; trong khung lề 22 × 18; hàng ô nhập cách 12 (ngang) × 8 (dọc).
- Bo góc: khung, bảng, ô số liệu 12; nút, ô nhập, thẻ con 8–10; nhãn trạng thái 20.
- Bóng một mức rất nhẹ (`Ui.CardShadow`); không gradient (trừ màn khóa PIN).

### Thành phần
- **Nút**: cao 34, bo 8. Chính = nền mực denim chữ trắng (một nút chính mỗi khung, nằm ngoài cùng bên phải); phụ = nền trắng viền `LineStrong`; nguy hiểm = chữ đỏ; trong suốt (thanh trên). Trạng thái rê chuột / nhấn / tắt có màu riêng.
- **Ô nhập / ô chọn / ô ngày**: cao 34, bo 8, viền `LineStrong`, viền teal khi đang nhập, nhãn phía trên (`Ui.Label`, * cam = bắt buộc).
- **Khung phiếu** (`Ui.Form` / `Ui.Sheet`): đầu khung (tên phiếu + số phiếu + nhãn trạng thái) → các khu (`Ui.Section`, nhãn in hoa, kẻ mảnh) → thanh thao tác (`Ui.ActionBar`: tóm tắt trái, nút phải).
- **Khung danh sách**: tiêu đề "Danh sách …", hàng nút tác động dòng đang chọn, bảng.
- **Bảng** (`FilterGrid`): nền trắng, tiêu đề cột nền phấn, kẻ ngang `Line`, kẻ dọc rất nhạt, cột số căn phải, số âm đỏ, cột trạng thái là nhãn màu; thanh công cụ: tìm, số dòng, Xuất Excel / PDF, Cột.
- **Thông báo** (`Ui.Banner`): nền nhạt theo mức + biểu tượng tròn (i / ! / ✓).
- **Cửa sổ nổi**: nền trắng bo 14, lớp phủ tối, đóng bằng ✕ / Esc / bấm ra ngoài.
