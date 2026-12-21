# Báo cáo audit mã nguồn và đồng bộ mẫu bảng biểu – 12/2026

Phạm vi theo yêu cầu: "Audit toàn diện code, loại bỏ code dư thừa và các hàm chức năng ko dùng đến, sau đó kiểm tra toàn bộ mẫu bảng biểu, báo cáo để đồng bộ form mẫu." Chưa đóng gói bản 2.20 – chờ duyệt.

## 1. Tóm tắt

| Hạng mục | Kết quả |
|---|---|
| Mã nguồn ứng dụng | 81 tệp, ~17.800 dòng; sau dọn: bớt 175 dòng, thêm 109 dòng (chủ yếu lớp mẫu PDF dùng chung) |
| Hàm / thuộc tính không dùng | 13 mục đã xóa (chi tiết mục 2) |
| Cảnh báo mã thừa (IDE0005/0051/0052/0059/0060) | 15 → 0 |
| Gói thư viện (NuGet) | 10 gói, đều đang dùng – không bỏ gói nào |
| Công cụ kiểm tra phụ (`tools/`) | 1 công cụ hỏng (BomScreenCheck) – đã sửa; 4/4 build được |
| Mẫu xuất Excel / PDF | Trước: 3 kiểu (báo cáo đầy đủ, danh sách trơn tên "Danh sách", phiếu mỗi loại một kiểu đầu / chân trang). Sau: một mẫu báo cáo + một khung phiếu dùng chung |
| Kiểm thử | Core 23/23, Data 327/327, UiSmoke không lỗi, UiTrial 0 lỗi, Audit nghiệp vụ 122/0, build bản Lite và Quản trị đạt |

## 2. Mã dư thừa đã loại bỏ

Cách dò: bật tạm các cảnh báo "using / thành viên / tham số không dùng" khi build, và dò mọi hàm public trong `src` xem có nơi nào gọi (ứng dụng, test, công cụ).

**Không nơi nào dùng – xóa:**

| Vị trí | Mục | Ghi chú |
|---|---|---|
| DeliveryService | `LeftOf`, `Scheduled`, `DocDeliveries`, `DocDeliveryLabel` | còn lại từ lúc làm lịch giao; giao diện dùng `DocMap`, `NextOpen` |
| FinishedGoods | `FgProgress.InStock` | |
| WarehouseInfo | `ReceiptParties` | đọc dữ liệu giao nhận cũ, không màn nào gọi |
| ReportService | `Materials` (private) | |
| FgReportService | `CustomerName` (private) | thừa sau khi thêm khung thông tin đơn |
| ConfigScreen | trường `_prod` | thừa sau khi làm gói nhiều mã |
| MainWindow | tham số `admin` của `Build`, bộ menu Quản trị / Khách hàng trùng nhau | gộp một bộ |
| BomScreen | tham số `mats` của `ResolvedView` | |
| 10 tệp | `using` thừa | |

**Chỉ test gọi, ứng dụng không dùng – xóa, test chuyển sang đường thật:**

| Mục | Lý do |
|---|---|
| `FinishedGoodsService.DeclarePacks` | trùng logic với `DeclareRows` (màn Đóng thùng dùng); test cũ đang kiểm bản sao không chạy thật |
| `StockService.IssuedNet` | chỉ để test; test tính trực tiếp từ sổ cân đối |
| `MaxSetsSummary.Bottleneck` | chỉ để test; test tự tính |
| Đường xuất "trơn" trong `ReportExporter` | sau khi đồng bộ mẫu, mọi tệp xuất dùng mẫu đầy đủ |

**Giữ lại có chủ đích:**
- Các móc kiểm thử giao diện (FilterGrid, MainWindow, `Ui.NextPath`, `Dialog.AutoAnswer`) – cần cho UiSmoke / UiTrial; chỉ bật khi chạy kiểm thử.
- `StockService.SetInvoice` – xem mục 4.1.

## 3. Đồng bộ mẫu bảng biểu, báo cáo

### 3.1 Tệp xuất từ bảng (Excel / PDF)

| | Trước | Sau |
|---|---|---|
| Bảng báo cáo (Kho NPL, Kho TP) | mẫu đầy đủ | mẫu đầy đủ (không đổi) |
| Bảng danh sách (đơn hàng, phiếu, danh mục, nhật ký…) | tên chung "Danh sách", không đơn vị, không ngày lập, không chữ ký; cột số xuất thành chữ | cùng mẫu đầy đủ; tên = tiêu đề khung chứa bảng; cột số là số thật (Excel cộng được) |
| Bộ phận in trên báo cáo | "Kho NPL" hoặc "Kho thành phẩm" (gắn cứng) | theo phân hệ đang mở: Kho NPL, Kho thành phẩm, Kế hoạch (đơn hàng, danh mục), Quản trị hệ thống; bản Lite: Kho thành phẩm |
| Ma trận BOM đầy đủ, kết quả đối chiếu tổng vật tư | xuất trơn | cùng mẫu đầy đủ |

Mẫu đầy đủ gồm: tên đơn vị (in hoa), Địa chỉ, Điện thoại, Bộ phận, Ngày lập, số dòng, tên báo cáo, phạm vi lọc, khung thông tin đơn (khi báo cáo cho một đơn), STT, dòng Cộng (chỉ cộng khi cùng ĐVT), "……, ngày .. tháng .. năm ..", chữ ký Người lập – Thủ kho – Kế hoạch – P. TGĐ; chân trang dấu máy + số trang. Excel: in A4 ngang vừa 1 trang ngang, lặp tiêu đề cột.

### 3.2 Phiếu PDF

| Điểm | Trước | Sau |
|---|---|---|
| Đầu phiếu | phiếu NPL "ĐT: …", không nhãn địa chỉ; phiếu TP / báo cáo "Điện thoại:" | mọi phiếu: TÊN ĐƠN VỊ / "Địa chỉ:" / "Điện thoại:" (tiếng Nga Адрес / Телефон) |
| Ngày phiếu | phiếu NPL "Ngày 21 tháng 12 năm 2026"; phiếu xuất TP, packing list tiếng Việt "21.12.2026" (kiểu Nga) | tiếng Việt "Ngày 21 tháng 12 năm 2026", ngày trong thân phiếu dd/MM/yyyy; tiếng Nga "Дата: 21.12.2026" |
| Chân trang | packing list chỉ có "1 / 1", không dấu máy; phiếu xuất TP không có chân trang | mọi phiếu: dấu máy + "[số phiếu ·] Trang x / y" (tiếng Nga "Стр.") |
| Tên đơn vị chưa khai báo | 3 cách ghi khác nhau | một câu chung: "(Chưa khai báo tên đơn vị – Quản trị › Thông tin đơn vị)" |
| Chữ ký | đã đồng bộ ở lần trước (Người lập / Thủ kho / Kế hoạch / P. TGĐ / Bên nhận theo loại phiếu) | giữ |

Đã tự xem ảnh 6 mẫu sau khi sửa: phiếu nhập NPL, phiếu cấp phát + phiếu cắt, phiếu xuất TP tiếng Việt và tiếng Nga, packing list, báo cáo quyết toán NPL.

### 3.3 Không đổi
Các tệp mẫu để nhập (tải mẫu đơn hàng, NPL, BOM, mã hàng, phiếu nhập, tổng vật tư) giữ dạng bảng trơn, vì là tệp để điền rồi nhập lại vào phần mềm.

## 4. Điểm cần anh quyết

1. **Số hóa đơn phiếu nhập:** dữ liệu có cột số hóa đơn (in trên phiếu nhập PDF, tra cứu nhanh tìm được) nhưng màn Phiếu nhập **không có ô để nhập** – chức năng dở dang. Chọn: (a) thêm ô "Số hóa đơn" ở màn Phiếu nhập, hoặc (b) bỏ hẳn (giữ dữ liệu cũ nếu có). Tạm giữ hàm ghi số hóa đơn cho đến khi anh quyết.
2. **Bộ phận "Kế hoạch"** cho danh sách đơn hàng / danh mục khi xuất file – nếu xưởng gọi tên khác (vd. "Phòng Kế hoạch – Điều độ") thì báo để đổi.
3. **Gói khách hàng mới cần 2 tệp** (gói tính năng + gói cấu hình) – có gộp thành một tệp khi xuất cho khách mới không (đã hỏi ở lần trước, chưa có ý kiến).
4. **Đóng gói 2.20.0:** gồm gói tính năng, gói nhiều mã / theo khách hàng, đánh số thùng nối chuỗi, mẫu báo cáo Kho TP / NPL, chân chữ ký mới, và đợt audit này.

## 5. Ghi nhận khác
- Một lần UiSmoke dừng giữa chừng không báo lỗi (trước đợt này); chạy lại hơn 10 lần sau đó đều đạt trọn vẹn – chưa tái hiện được, tiếp tục theo dõi.
- Bản sửa chữ tiếng Nga trong ô nhập vẫn cần anh thử trên Windows.
