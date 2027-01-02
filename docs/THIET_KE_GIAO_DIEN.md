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
| Kho NPL | Phiếu nhập, Cấp phát cho tổ, Dư – thiếu của tổ (Cân đối tổ, Trả NPL về kho, Cấp bổ sung, Thu hồi việc, Điều chuyển NPL dư), Kiểm kê & điều chỉnh tồn, Xuất khác, Chuyển NPL giữa khách hàng |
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

## 3. Đợt hoàn thiện theo giai đoạn (12/2026)

### Giai đoạn 1 – Khảo sát: danh sách vấn đề
| # | Mức | Phạm vi | Vấn đề | Xử lý |
|---|---|---|---|---|
| 1 | Cao | Mọi nút nguy hiểm | Rê chuột vào nút "Xóa…" thì chữ đỏ thành xanh mực, mất dấu hiệu nguy hiểm | GĐ2 – đã sửa |
| 2 | Cao | Mọi bảng | Dòng cao ~33 px, đệm ô 6 × 3: ít dòng trên một màn | GĐ2 – dòng 30 px, đệm 8 × 2 |
| 3 | TB | Nút phụ bị tắt | Dùng màu mặc định của Fluent, lệch tông Denim & Chalk | GĐ2 – nền phấn, chữ xám |
| 4 | TB | Bộ lọc (báo cáo, Tổng quan, Hệ thống) | Nhãn lọc 13,5 – khác nhãn biểu mẫu 12,5 | GĐ2 – dùng chung `Ui.Field` |
| 5 | TB | Nút chạy lâu (xuất file, lưu) | Không có dấu hiệu "đang xử lý" | GĐ2 – con trỏ chờ + mờ nhẹ, hành vi giữ nguyên |
| 6 | TB | Hộp thoại xác nhận / thông báo | Phông, màu tiêu đề, lề chưa theo hệ thống | GĐ2 – phông Inter, tiêu đề mực denim, lề 24 |
| 7 | TB | Báo cáo nhiều bộ lọc | Bộ lọc xuống dòng lẻ (vd. "Nhóm NPL" một mình dòng 2) | GĐ3 |
| 8 | Thấp | Nhiều màn | Mô tả đầu trang dài 2 dòng | GĐ3 – rút gọn chữ hiển thị (đủ ở chú thích) |
| 9 | Thấp | Bảng nhiều cột số | Tiêu đề cột xuống 3 dòng ("Khả dụng hiện tại") | GĐ3 – xem lại độ rộng cột số |
| 10 | Thấp | Màn trống (Chi tiết đơn khi chưa chọn, Cân đối tổ ít dữ liệu) | Khoảng trống lớn, chỉ một thông báo | GĐ3 |

**Ghi nhận thuộc nghiệp vụ (không tự sửa)**: nút chạy lâu vẫn bấm được lần nữa trong lúc đang xử lý (có thể tạo hai lần cùng thao tác nếu bấm liên tiếp nhanh). Đổi thành "khóa nút khi đang xử lý" là thay đổi hành vi – chờ chủ dự án quyết.

### Giai đoạn 2 – Thành phần dùng chung đã cải tiến
`Ui.Btn` (lớp `danger`), `Ui.BtnAsync` (lớp `busy`), `Ui.Field` (mới, thay 3 hàm nhãn lọc riêng), `FilterGrid` (chiều cao dòng, đệm ô, nhãn trạng thái), `Dialog` (hộp thoại), `App.Theme` (nút phụ bị tắt, nút nguy hiểm rê chuột / nhấn, trạng thái đang xử lý).

### Giai đoạn 3 – Visual Order – Data Precision (đợt 1)
Nguyên tắc: thẳng hàng, cân đối, nhất quán, nhóm rõ, số liệu chính xác, tối giản, dự đoán được.

- **Phép đo căn hàng tự động** (`AlignAudit` trong UiSmoke): mọi hàng ô nhập (`Ui.Row`, lớp `ui-row`) – ô nhập, ô chọn, ô ngày, ô đánh dấu, nút cùng dòng phải cao bằng nhau và thẳng đáy (lệch ≤ 1,5 px). Kết quả ghi `can_hang.txt`, in "CĂN HÀNG".
  - Lần đo đầu: 22 chỗ lệch ở 21 màn – ô ngày cao 36 px (khác 34), ô đánh dấu 32 px.
  - Đã sửa trong kiểu dáng chung: mọi điều khiển một dòng cao đúng **34 px** (ô ngày: ô chữ bên trong 32 + viền; ô đánh dấu / nút chọn trong hàng ô nhập 34) → **0 chỗ lệch**.
- **Cột số**: số liệu căn phải và **tiêu đề cột số cũng căn phải** thẳng mép số (nút lọc ▾ chuyển sang trái tiêu đề); cột chữ căn trái. Bảng nhập thực cấp (phiếu nháp cấp phát): 4 cột số căn phải cả tiêu đề lẫn số.
- **Nhãn trạng thái một kích thước** cho bảng, đầu khung, danh sách việc: cỡ 12 đậm vừa, đệm 8 × 2, bo 10, cao tối thiểu 20.
- **Ô ngày 156 px** (đủ dd/mm/yyyy + biểu tượng): bộ lọc báo cáo (Từ ngày, Đến ngày, Khách hàng, Mã NPL, Nhóm NPL) nằm trên một dòng ở 1366 px, không còn ô lẻ xuống dòng.

### Giai đoạn 3 – đợt 2
- **Khóa nút khi đang xử lý** (chủ dự án duyệt): nút chạy lâu (`Ui.BtnAsync`: xuất file, lưu, xác nhận, nhập Excel…) tắt từ lúc bấm đến khi xong, con trỏ chờ, mờ nhẹ; xong thì mở lại. Bấm hai lần liên tiếp chỉ chạy một lần (UiSmoke kiểm).
- **Tiêu đề cột số tối đa 2 dòng**: độ rộng cột số tính theo cách ngắt tiêu đề thành 2 dòng cân nhất (vd. "Khả dụng / hiện tại", "Cân đối (+ thừa / / − thiếu)"), không còn tiêu đề 3 dòng. Sửa lỗi tính độ rộng cũ luôn ra mức tối thiểu 76 px.
- **Trạng thái trống** (`Ui.Empty`): khung nhạt, biểu tượng, câu hướng dẫn, nút đi tiếp căn giữa – thay cho một dòng thông báo trơ (Chi tiết đơn hàng khi chưa chọn đơn, Tiến độ đóng gói khi chưa có đơn, Nhập thành phẩm khi đơn chưa cấp NPL, Tồn thành phẩm khi chưa nhập kho). Chữ và nút giữ nguyên.

### Giai đoạn 3 – đợt 3
- **Mô tả đầu trang ngắn** (chủ dự án duyệt): chỉ hiện câu đầu, một dòng (`Screen.ShortSubtitle`, không cắt ở "vd." hay số); câu dài hơn một dòng có "…". Giải thích đầy đủ giữ nguyên, hiện khi rê chuột (con trỏ dấu hỏi). Mỗi màn lấy lại ~20 px chiều cao cho nội dung.
- Đóng gói bản **2.21.0** (Khách hàng, Quản trị, Lite).

### Khung số lượng theo size trên phiếu (12/2026)
Chủ dự án: "danh sách size và số lượng trong các phiếu phải được tách riêng … có khung riêng, bố trí rõ ràng, cân đối và khoa học".
- **Phiếu cấp phát NPL (PDF)**: bỏ dòng chữ "Số bộ: 110/56=40, 110/60=30…"; thay bằng dòng "Phạm vi cấp" + **khung "Số bộ cấp theo size"** (`PdfForm.SizeTable`): hàng size / hàng số bộ / ô Tổng ngay sau size cuối, cột rộng đều, bảng nằm gọn bên trái. Quá 12 size thì xuống hàng (size thẳng cột giữa các hàng), tổng ghi ở góc phải tiêu đề khung. Trang 2 (chi tiết cắt) chỉ ghi phạm vi + tổng bộ.
- **Phiếu xuất thành phẩm (PDF)**: "Bộ xuất lẻ" và "Tổng theo size" dùng cùng khung.
- **Màn hình** (phiếu nháp và phiếu đã xác nhận ở Cấp phát cho tổ): khu riêng "Số bộ cấp theo size" (`Ui.SizeGrid`) – mỗi size một ô (size trên, số dưới, cùng bề rộng), ô Tổng nền teal nhạt; dòng "Phạm vi cấp" tách riêng.
- Số liệu, thứ tự size, cách tính giữ nguyên (`IssueService.ScopeAndSets` tách phần đã có của `Describe`).
- **Trang chi tiết cắt (trang 2 phiếu cấp)**: phiếu có **≤ 8 size** (`VoucherPdf.CutSizeColumnsMax`) thì mỗi size một cột (theo thứ tự size của phiếu), ô ghi số SP, ô trống = không dùng ở size đó; **> 8 size** giữ cột chữ "Dùng cho size (số SP)" (chủ dự án chọn sau khi xem ví dụ 3, 8 và 10 size).

## Website garmentstock.net (thư mục `website/`)
- Dùng cùng hệ **Denim & Chalk** với ứng dụng: nền phấn `#F5F4F0`/`#FBFAF7`, thẻ trắng viền `#E7E4DC`, tiêu đề navy `#14213D`, chữ `#1A2233`, phụ `#667085`, điểm nhấn teal `#0FB5A3`/`#0B8C7F`; font Inter; bo góc 12; nút chính navy chữ trắng (trên nền navy và chế độ tối: nút teal).
- Mô-típ: đường chỉ may nét đứt teal, nhãn chữ hoa nhỏ (overline) đầu mỗi khu như trong ứng dụng; khung ảnh chụp có thanh tiêu đề navy.
- Ảnh giao diện lấy từ UiSmoke (thư mục `web/`, bản Khách hàng, khổ 1440×900) và phiếu in thật từ IssueDemo; khi thay ảnh tăng `?v=` trong `index.html`.
- Nội dung, bố cục các khu, form đăng ký giữ nguyên; video giới thiệu chưa quay lại theo giao diện mới.
- Khu **Kho thành phẩm** (`#kho-tp`, menu "Kho TP"): 4 bước nhập – đóng thùng – xuất – packing list, ảnh Tiến độ đóng gói, 4 thẻ ảnh, khối giới thiệu bản Lite; thêm tab "Kho thành phẩm" ở Tính năng, 5 ảnh TP ở thư viện ảnh, 1 câu hỏi thường gặp. Ảnh TP lấy từ UiSmoke `web/tp-*` (bản Khách hàng, đơn DH-0412) và packing list PDF thật.
- Video giới thiệu (`marketing/video`, 16 cảnh, ~2 phút): khung hình theo Denim & Chalk, thêm 4 cảnh kho thành phẩm; bản web nén 1280×720 ở `website/video/gioi-thieu.mp4`.

## Thẻ con (màn gom) – sửa lỗi và làm nổi bật (23/12/2026)
- **Lỗi:** quay lại thẻ đã mở (vd. Mã hàng → Chủng loại → Mã hàng) hoặc dựng lại thẻ đang mở báo "Không hiển thị được màn hình: The control … already has a visual parent StackPanel". Nguyên nhân: `TabsScreen` giữ lại màn con giữa các lần dựng nhưng gắn vào khung mới khi màn đó vẫn còn trong khung cũ. Gặp ở cả 4 màn gom.
- **Sửa:** `Ui.Detach` gỡ điều khiển khỏi cha cũ; `TabsScreen` gỡ màn con trước khi gắn; `Ui.Col` / `Ui.Row` luôn gỡ trước khi thêm (chặn loại lỗi này ở mọi màn).
- **Kiểm thử:** UiSmoke đi tới – đi lùi – đi tới qua mọi thẻ của mọi màn gom, dựng lại sau mỗi thẻ, mở hai lần và dựng lại mọi mục menu; mã cũ báo lỗi ở cả 4 màn gom, mã mới đạt.
- **Thẻ nổi bật:** thẻ đang mở nền navy chữ trắng (lớp `primary`, đổ bóng nhẹ); thẻ khác nền trắng viền `#D6D1C4` chữ navy đậm; rê chuột nền teal nhạt `#E4F6F3`, viền teal.

## Audit giao diện & thao tác (24/12/2026)
Kiểm thử mới trong UiSmoke (chạy ở mọi cỡ màn hình):
- **Bấm mọi nút** của mọi màn (bản Quản trị và Lite, sau phần kịch bản, trên dữ liệu thử): không văng lỗi, nhật ký lỗi trống, lời báo cho người dùng không lộ chữ kỹ thuật (Exception, SQLite, null…); nút nào bấm cũng phải có kết quả hoặc lời báo (trừ nút "…" mở hộp chọn tệp đã hủy, Lọc / Hôm nay khi không đổi điều kiện). Danh sách nút không phản hồi ghi `bam_nut.txt`. Phím tắt F5, Ctrl+E, Ctrl+P trên mọi màn.
- **Thanh trên**: đường dẫn màn hình không được chồng lên ô tra cứu.

Lỗi tìm ra và đã sửa:
- *Thu hồi việc về kho*: đổi sang phiếu thu hồi nháp khác, ô "Thực trả" vẫn giữ số đang sửa của phiếu trước và **Xác nhận ghi số đó vào phiếu sau** → mỗi phiếu giữ số riêng (đổi phiếu / đổi đơn / hủy nháp xóa số sửa dở). Bảng NPL thực trả thẳng cột, có ĐVT, số căn phải; nút "Tạo phiếu thu hồi nháp" về thanh thao tác như các khung phiếu khác; phiếu đã xác nhận ghi "Sản phẩm thu hồi".
- *Phiếu in thu hồi việc*: tên phiếu "PHIẾU NHẬP KHO (THU HỒI VIỆC)" (trước: "TRẢ NPL") + khung "Sản phẩm thu hồi – chủng loại × size" (trước: thiếu số sản phẩm thu hồi).
- *Ctrl+S ở phiếu cấp nháp* bấm nhầm "Lưu nơi xuất/nhận" (nút Lưu đứng trước trong khung) thay vì "Lưu thực cấp" → nút "Lưu nơi xuất/nhận" không nhận Ctrl+S khi khung còn nút Lưu khác (`Ui.NoShortcut`).
- *Cửa sổ 1024 px*: đường dẫn trên thanh trên nằm dưới ô tra cứu (mọi màn); dải quy trình ở Việc cần làm mất bước 5; bảng thực cấp phiếu nháp tràn khung → ô tra cứu ngắn lại, đường dẫn rút gọn "…"; dải quy trình dùng bản gọn khi vùng nội dung < 880 px; bảng thực cấp cuộn ngang.
- *Nút không phản hồi*: "Điền tất cả phần còn lại" (cấp phát), "Điền đủ phần còn lại" (nhập TP), "Điền tất cả theo tồn", "Bỏ trống" (đóng thùng), "Nạp lại từ phiên bản đang xem" (BOM) không báo gì khi không còn gì để điền → báo kết quả / lý do ở thanh trạng thái.
- *Nhập thành phẩm*: cột "Cộng" → "Cộng (chiếc)"; thêm dòng "Tổng sản phẩm" theo size (như lưới cấp phát).

## Màn nhập liệu (01/2027 – quyết định mục 86)

- Dùng `WorkPage(tên, số phiếu, nhãn, …, góc phải, hàng ô, thanh nút, nội dung…)` với `Wider => true`. Không dùng `Ui.Form` cho phiếu chính của màn nhập liệu.
- Khung nội dung bên trong dùng `WorkPage.Panel` (không phải `card` riêng, để phím tắt tính theo cả phiếu). Danh sách phiếu bên dưới vẫn dùng `Ui.Card`.
- Bảng nhập dài: bọc bằng `WorkPage.Sticky(tiêu đề, các dòng)`. Hai khung cạnh nhau: `SplitPanel`, tự xếp dọc khi hẹp.
- Thứ tự cột: số phải gõ trước, số đối chiếu cạnh bên, số để kiểm tra sau cùng. Mỗi cột một con số.
- Enter = ô kế tiếp (không bấm nút chính) – xem quyết định mục 85.
