# QuanLyNPL – Quyết định nghiệp vụ & thiết kế dữ liệu (bổ sung cho tài liệu v2.0)

## 1. Quyết định đã chốt (mục 19 của tài liệu v2.0)

| # | Vấn đề | Quyết định |
|---|--------|-----------|
| 1 | Quy đổi size | **Không quy đổi size trong hệ thống.** Mỗi mã hàng có một lưới size; mọi chủng loại và BOM dùng lưới đó. Định mức theo quy ước size khác (ví dụ áo S M L) phải được người dùng quy đổi sang size của mã hàng ngoài hệ thống trước khi khai báo BOM. |
| 2 | Phiên bản BOM | Mỗi lần sửa BOM tạo phiên bản mới với `created_at`. Khi lập đơn, lấy phiên bản **mới nhất** (không theo ngày đặt – sửa 01/2027, mục 84), ghi vào snapshot của đơn. Sửa BOM sau đó thì hỏi áp dụng cho đơn đang mở. |
| 3 | Làm tròn | Tính bằng `decimal` đủ độ chính xác, làm tròn half-up 2 chữ số thập phân ở **tổng nhu cầu mỗi mã NPL** (không làm tròn từng dòng trung gian). Các dòng chi tiết hiển thị 2 số lẻ, có ghi chú "tổng có thể lệch do làm tròn hiển thị". |
| 4 | Bảo mật | Không đăng nhập. Khóa PIN (lưu hash PBKDF2 + salt), tự khóa sau N phút không thao tác (mặc định 5, cấu hình được). Thao tác nhạy cảm (xác nhận xuất, phục hồi DB) không đòi PIN lại, trừ khi ứng dụng đang khóa. |

Điểm còn mở (đề xuất mặc định, đổi được):
- Giữ kho: chỉ giữ khi người dùng bấm "Duyệt kế hoạch cấp"; nhả khi hủy/xác nhận xuất.
- Trả NPL vật lý: tăng tồn **và** giảm lượng đã cấp của đơn (một nghiệp vụ, hai bút toán cùng transaction, đánh dấu liên kết để không đếm hai lần).
- Xuất âm kho: không cho phép.

## 2. Kiến trúc

- .NET 8, Avalonia 11 (giao diện), SQLite (Microsoft.Data.Sqlite, truy vấn ADO thuần), ClosedXML, QuestPDF, xUnit.
- Giải pháp 3 dự án:
  - `QuanLyNPL.Core` – thuần logic (phân rã, BOM, nhu cầu, tồn, carry). Không phụ thuộc UI/DB. Unit test chính ở đây.
  - `QuanLyNPL.Data` – schema, migration, repository, transaction.
  - `QuanLyNPL.App` – Avalonia, màn hình khóa PIN, các màn hình nghiệp vụ.
- DB: `%LOCALAPPDATA%\QuanLyNPL\data.db`, `PRAGMA foreign_keys=ON`, `journal_mode=WAL`, `busy_timeout`.
- Số lượng: lưu `TEXT` decimal hoặc `INTEGER` đơn vị nhỏ nhất (đề xuất nhân 10^4) để tránh sai số float của SQLite.

## 3. Lược đồ dữ liệu (rút gọn)

Danh mục
- `customer(id, code UNIQUE, name, active)`
- `material(id, code UNIQUE, name, unit, customer_id → customer, active, note)` — mỗi NPL thuộc đúng một khách hàng
- `size_grid(id, code UNIQUE, name, active, used_flag)`; `size_grid_item(id, grid_id, size_code, voc, chieu_cao, UNIQUE(grid_id,size_code))`
- `product(id, customer_id, code, name, default_grid_id, active, UNIQUE(customer_id,code))`
- `variant(id, product_id, code, name, group_name, qty_per_set, grid_id)`
- `size_map(...)` – **không dùng nữa** (migration 6 đưa mọi chủng loại về lưới của mã hàng); giữ bảng để tra cứu dữ liệu cũ.

BOM
- `bom(id, product_id, name, type, scope_variant_id NULL)`
- `bom_version(id, bom_id, version_no, created_at, status)`
- `bom_line(id, bom_version_id, material_id, size_code /* '*' = nền */, usage, waste_percent, variant_id NULL)`

Đơn hàng
- `order(id, customer_id, product_id, order_no UNIQUE, order_date, due_date, status)`
- `order_line(id, order_id, default_size_code, sets_qty)`
- `order_snapshot(id, order_id, created_at, config_json)` – cấu hình bộ, lưới, quy đổi, các `bom_version_id` được chọn.
- `order_breakdown(id, order_id, variant_id, variant_size_code, qty)`
- `order_change_log(...)`

Kho
- `stock_doc(id, type /* IN,OUT,RETURN,ADJUST,COUNT */, doc_no UNIQUE, status /* DRAFT,CONFIRMED */, order_id NULL, scope, ref_doc_id NULL, created_at, confirmed_at)`
- `stock_doc_line(id, doc_id, material_id, qty_suggested, qty_actual)`
- `stock_txn(id, doc_id, material_id, qty_signed, created_at)` – chỉ ghi khi xác nhận; tồn = SUM.
- `reservation(id, order_id, material_id, qty, status)`
- `carry_ledger(id, order_id, material_id, scope, variant_id NULL, opening, issued, demand, closing, doc_id, created_at)` – đọc dòng mới nhất theo (order, material, scope, variant), **không SUM**.
- `audit_log(id, entity, entity_id, before_json, after_json, reason, created_at)`
- `app_setting(key, value)` – PIN hash, thời gian tự khóa.

## 4. Thuật toán nhu cầu (Core)

1. Với mỗi `order_line` (size S, Q bộ) và mỗi `variant` V: `qty = Q × K(V)`, size của chủng loại = S (không quy đổi).
2. Cộng gộp theo (V, size đích).
3. Với mỗi (V, size đích) lấy các dòng của mọi BOM áp dụng (bản đã snapshot): dòng size cụ thể thắng dòng `*` **trong cùng (bom, material, variant)**; không có dòng nào → CHƯA ĐỦ DỮ LIỆU.
4. Lượng = qty × usage × (1 + waste/100). Cộng theo (material) giữ nguyên nguồn (bom, V, size) để drill-down. Dùng GROUP BY trên bảng đã khử trùng, không join nhân dòng.
5. Làm tròn 2 số lẻ half-up ở tổng mỗi mã NPL.
6. Thiếu = max(0, nhu cầu − (tồn thực tế − đã giữ cho đơn khác)).

## 5. Lộ trình & test

Theo mục 20 của tài liệu v2.0. Bộ test ưu tiên: phân rã (100 bộ size M), n→1 quy đổi, ghi đè `*`, không nhân đôi khi một NPL ở nhiều BOM, làm tròn half-up, tồn khả dụng, carry âm/dương, xác nhận trùng, rollback transaction.

## 6. Quy tắc khai báo và khách hàng (đồng bộ toàn hệ thống)

Nguyên tắc: mỗi màn khai báo chỉ chọn **đối tượng cấp trên**; khách hàng được kế thừa, người dùng không phải gán lại.

| Khai báo | Người dùng chọn | Khách hàng | Ràng buộc chính |
|---|---|---|---|
| Khách hàng | – | (gốc) | Mã không trùng; đã phát sinh dữ liệu thì chỉ ngừng sử dụng |
| Lưới size | – | dùng chung mọi khách hàng | Đã dùng: chỉ thêm size mới (mục 51); không xóa / đổi size đã có |
| Mã hàng | Khách hàng, lưới size | trực tiếp | Khách hàng phải đang sử dụng; lưới size dùng cho đơn hàng, mọi chủng loại và BOM |
| Chủng loại | Mã hàng | theo mã hàng | Dùng lưới size của mã hàng; không có quy đổi size |
| NPL | Khách hàng | trực tiếp | **Mã NPL duy nhất toàn hệ thống**; đã dùng thì không đổi khách hàng |
| BOM | Mã hàng, loại (**Tổ cắt / Sản xuất / Đóng gói**), phạm vi (**theo bộ** hoặc **theo chủng loại** → chọn chủng loại) | theo mã hàng | Tổ cắt, Sản xuất: theo bộ hoặc theo chủng loại; **Đóng gói: bắt buộc theo bộ**. Một mã hàng + một loại chỉ chọn MỘT cách (theo bộ hoặc theo chủng loại) để không tính trùng. Theo bộ: số lượng = số bộ, size = lưới mặc định của mã hàng; theo chủng loại: số lượng = số sản phẩm, size = lưới chủng loại. Mỗi phạm vi tối đa 1 BOM mỗi loại (đổi định mức = phiên bản mới); tên tự đặt "<chủng loại> – <loại>" hoặc "<mã hàng> – <loại> (theo bộ)"; NPL của đúng khách hàng |
| Đơn hàng | Mã hàng | theo mã hàng | Mã hàng và khách hàng đang sử dụng |
| Phiếu nhập / kiểm kê | Khách hàng (hoặc suy ra từ NPL) | trực tiếp | Một phiếu chỉ gồm NPL của một khách hàng |
| Phiếu cấp / trả / xuất bù / giữ kho | Đơn hàng | theo đơn | Chỉ NPL của khách hàng của đơn |
| Chuyển NPL A → B | Khách hàng A, khách hàng B, cặp (mã NPL của A → mã NPL của B) | A và B | A ≠ B; cùng đơn vị tính; A đủ tồn khả dụng. Sinh phiếu A xuất (mã của A) và B nhập (mã của B), xác nhận cùng một transaction; hủy/xác nhận chỉ qua chức năng Chuyển NPL |

Tồn kho vẫn tính theo mã NPL; vì mã NPL thuộc một khách hàng nên tồn được kiểm soát theo khách hàng. Dùng NPL của khách hàng khác bắt buộc qua phiếu chuyển, có lịch sử ("Chuyển sang khách hàng khác" / "Nhận từ khách hàng khác").

Dữ liệu cũ: migration 3 để `customer_id` của NPL rỗng (phải gán trước khi dùng trong BOM mới); migration 4 tự điền khách hàng cho phiếu kho cũ (theo đơn, hoặc theo NPL nếu phiếu chỉ có một khách hàng). BOM cũ không gắn chủng loại vẫn tính được nhu cầu; BOM mới luôn tạo theo chủng loại + loại.

### Tính nhu cầu với BOM theo bộ

- BOM theo bộ: nhu cầu = số bộ (theo size mặc định) × định mức size đó (hoặc '*') × (1 + hao hụt). Nguồn nhu cầu ghi chủng loại là "(Bộ)".
- BOM theo chủng loại: nhu cầu = số sản phẩm (số bộ × SL/bộ, cùng size của đơn) × định mức × (1 + hao hụt).
- Đơn hàng đủ dữ liệu khi: mọi BOM đã khai báo đều có định mức cho các size của đơn, và mỗi chủng loại/size có ít nhất một nguồn định mức (BOM riêng của chủng loại hoặc BOM theo bộ).
- Cấp phát theo phạm vi: "ALL" (cả đơn), mã chủng loại, hoặc "(Bộ)" (chỉ NPL từ BOM theo bộ, ví dụ cấp riêng cho tổ đóng gói).
- Migration 5 đổi loại cũ "Chủng loại" thành "Sản xuất". BOM Đóng gói theo chủng loại tạo trước đó vẫn tính được, nhưng không tạo mới được.

## 7. Số bộ tối đa sản xuất được (mục 6.4)

- Theo cơ cấu size của đơn: k = min( (đã cấp cho đơn + tồn khả dụng) / nhu cầu cả đơn ) trên mọi mã NPL; số bộ tối đa = ⌊k × tổng số bộ⌋, không vượt số bộ đặt; báo mã NPL giới hạn.
- Riêng từng size: ⌊min((đã cấp + tồn khả dụng) / định mức 1 bộ của size)⌋ – mỗi size độc lập, không cộng các size.
- Tồn khả dụng = tồn thực tế − lượng giữ cho đơn khác. Thiếu dữ liệu (BOM/định mức) thì không kết luận.
- Kiểm tra đáp ứng: thiếu = max(0, nhu cầu − đã cấp cho đơn − tồn khả dụng).

## 8. Nơi xuất / Nơi nhận và chứng từ

- Danh mục `place` (Quản trị): mã, tên, địa chỉ, loại (chỉ nơi xuất / chỉ nơi nhận / cả hai), ngừng sử dụng.
- Phiếu kho có `from_place_id`, `to_place_id`; chỉ sửa khi phiếu còn nháp; kiểm tra loại và trạng thái; nơi xuất ≠ nơi nhận.
- Mặc định: nơi nhận của phiếu nhập/trả, nơi xuất của phiếu xuất/cấp phát (thường là kho NPL). Xuất bù lấy theo phiếu gốc.
- In chứng từ PDF A4: thông tin đơn vị, số/ngày, khách hàng, đơn hàng, nơi xuất, nơi nhận, phạm vi cấp, bảng NPL (đề xuất/thực cấp), chữ ký (người lập, thủ kho, người giao/nhận, phụ trách). Bản nháp in kèm dòng "BẢN NHÁP – CHƯA XÁC NHẬN".

## 9. Lịch sử, thẻ kho và nhật ký thay đổi

- **Lịch sử giao dịch**: từ `stock_txn` (chỉ phát sinh khi xác nhận) + phiếu: thời gian, số phiếu, loại, khách hàng, mã NPL, số lượng ±, đơn, phạm vi, nơi xuất, nơi nhận, ghi chú.
- **Thẻ kho** (một mã NPL, theo kỳ): tồn đầu kỳ = tổng giao dịch trước ngày bắt đầu; mỗi giao dịch trong kỳ có cột Nhập / Xuất / Tồn sau giao dịch; dòng cuối "Cộng phát sinh / tồn cuối kỳ" khớp Nhập – xuất – tồn và tồn thực tế.
- **Nhật ký thay đổi** (`audit_log`, migration 8 thêm `action`, `ref_text`): mỗi thao tác ghi dữ liệu ghi 1 dòng – thời điểm, nhóm, thao tác, đối tượng (số phiếu, mã…), trước, sau, lý do. Phạm vi: khách hàng, NPL (thêm/sửa/gán khách hàng/ngừng/dùng lại), lưới size, mã hàng, chủng loại, BOM (thêm, tạo phiên bản kèm định mức), đơn (lập, điều chỉnh, đóng/mở), phiếu kho (lập/sửa nháp, nơi xuất/nhận, xác nhận kèm số lượng ±, hủy nháp), giữ/nhả kho, kiểm kê (lập, chốt từng mã, hủy), chuyển NPL, nơi xuất/nhận, cài đặt (nơi mặc định, thông tin đơn vị), bảo mật (tạo/đổi PIN – không ghi giá trị, thời gian tự khóa), sao lưu, phục hồi (ghi vào dữ liệu đã phục hồi, kèm đường dẫn bản an toàn).
- Lọc nhật ký theo khoảng ngày, nhóm, từ khóa; không giới hạn 500 dòng; xuất Excel/PDF.
- Không có người thực hiện (ứng dụng một người dùng, khóa PIN).
- Lịch sử cấu hình đơn chỉ lấy các lần "Điều chỉnh" (không lẫn đóng/mở đơn).

## 10. Cấp phát theo nơi nhận – chọn loại BOM và chủng loại bằng checkbox (bản 1.5.0)

Quy trình thực tế: một đơn hàng do nhiều tổ cùng làm, mỗi tổ làm một hoặc nhiều chủng loại. **Đơn hàng là tổng số lượng cần sản xuất.**

- **Phiếu cấp** = đơn + **nơi nhận** + các **loại BOM được tích** (Tổ cắt / Sản xuất / Đóng gói) + các **chủng loại được tích** + **số bộ theo size**.
  - Tổ cắt: mặc định tích "Cả bộ" → chỉ nhập size và số bộ; bỏ tích để cấp lẻ chủng loại khi cần.
  - Sản xuất: tích 1 chủng loại = cấp lẻ; tích nhiều = cấp gộp; tích tất cả = cả bộ.
  - Tích cả ba loại BOM = **trọn gói A–Z** cho một đơn vị sản xuất.
  - Đóng gói (và mọi BOM khai báo theo bộ) chỉ áp dụng khi tích đủ tất cả chủng loại.
- **Chủng loại thiếu BOM không bao giờ bị bỏ qua âm thầm**: màn hình luôn hiện đủ chủng loại của đơn; chủng loại chưa có BOM (theo chủng loại) của loại đã tích được đánh dấu ⚠. Nếu tích chủng loại đó (kể cả qua "Cả bộ"), hệ thống báo "Không lập được phiếu" và chặn ở cả giao diện lẫn nghiệp vụ; phải khai báo BOM (rồi cập nhật cấu hình đơn) hoặc bỏ tích. Loại khai báo theo bộ (Đóng gói) không cần BOM chủng loại và khóa ở "Cả bộ".
- Số lượng mỗi chủng loại = số bộ × SL chủng loại/bộ; chủng loại được tích nhưng không có BOM của loại đó thì bỏ qua cho loại đó.
- **Kiểm soát số lượng**: với mỗi loại BOM / chủng loại (hoặc bộ) / size, lũy kế số lượng trên phiếu cấp (đã xác nhận + nháp) ≤ số lượng đơn. Màn hình hiện "còn x/y bộ" = số bộ tối đa còn cấp được cho đúng lựa chọn. Hủy phiếu nháp trả lại số lượng. Phiếu bù/trả không cộng số lượng sản phẩm.
- Lưu trữ: `issue_qty(doc, bom_type, object, size, qty)`, `issue_set(doc, size, qty)`, `stock_doc.issue_variants`, `stock_doc.scope` = danh sách loại BOM (vd. `TO_CAT,SAN_XUAT,DONG_GOI`).
- **Nhu cầu phiếu** = Σ định mức các BOM của loại được tích × số lượng (làm tròn 2 số lẻ mỗi mã). Đề xuất = max(0, nhu cầu − số dư của nơi nhận). NPL nơi nhận đang thiếu từ lần trước được thêm vào phiếu kế tiếp.
- **Sổ cân đối** = đơn + **nơi nhận** + mã NPL (phạm vi sổ `NOI_NHAN`, không tách theo loại BOM). Số dư của nơi nhận này **không bao giờ** tự bù cho nơi nhận khác. Migration 11 gộp sổ cũ (bản 1.3/1.4) theo nơi nhận và tính lại số dư.
- Tối đa một phiếu cấp nháp cho mỗi nơi nhận của đơn; các nơi nhận khác nhau lập song song.
- **Xuất bù**: Bù thiếu / Bù hao hụt (hao hụt không làm số dư dương). **Trả NPL** theo nơi nhận, không vượt lượng nơi đó đã nhận.
- **Điều chuyển NPL dư**: từ (đơn, nơi nhận) sang (đơn cùng khách hàng, nơi nhận khác); NPL phải có trong BOM của đơn nhận; chỉ trong số dư dương; không đổi tồn kho.
- **Quyết toán & đóng đơn**: theo nơi nhận / mã NPL, kèm **Tiến độ cấp phát theo size**. Còn dư → không cho đóng; còn thiếu NPL hoặc chưa cấp hết số lượng đơn → phải xác nhận.
- Điều chỉnh đơn: giảm dưới phần đã đưa vào phiếu cấp chỉ cảnh báo ("Cấp vượt đơn"). Đổi BOM chỉ ảnh hưởng phiếu cấp sau.

## 11. Vận hành khép kín và tối ưu thao tác (bản 1.6.0, sau đợt dùng thử)

- **Trang chủ "Việc cần làm"** (mở đầu tiên): bước thiết lập ban đầu khi chưa có dữ liệu; phiếu nháp chờ xác nhận (kể cả kiểm kê, chuyển KH), đơn thiếu dữ liệu BOM / thiếu NPL, nơi nhận đang dư / thiếu, đơn sẵn sàng đóng, lần sao lưu gần nhất. Mỗi việc có nút mở đúng màn hình với dữ liệu điền sẵn (`WorkflowService.Todos`).
- **7 chặng của đơn hàng** trên màn Đơn hàng: Đơn hàng (BOM đủ) → Đáp ứng → Nhập kho → Cấp phát (% số lượng) → Cân đối → Quyết toán → Đóng đơn; mỗi chặng có trạng thái và nút việc tiếp theo (`WorkflowService.Stages`).
- **Điền sẵn từ sổ cân đối**: Trả NPL "Nạp phần đang dư của nơi nhận", Xuất bù "Nạp phần đang thiếu"; màn Quyết toán có nút Trả phần dư / Bù phần thiếu / Điều chuyển theo từng nơi nhận.
- **Phiếu cấp**: phiếu nháp hiện ngay đầu màn, nút "Thực cấp = đề xuất", dòng khác đề xuất được đánh dấu.
- **Lỗi chặn** luôn hiện hộp thoại. **Lưu đơn** kiểm tra BOM trước, thiếu thì hỏi lại.
- **Phiếu nhập**: số hóa đơn riêng (`stock_doc.invoice_no`), "Nạp phần đang thiếu của đơn", mẫu và nhập dòng từ Excel (cột Mã NPL, Số lượng, Đơn vị nhập, Hệ số).
- **Danh mục**: sửa tên khách hàng / mã hàng; sửa chủng loại (SL/bộ chỉ khi mã hàng chưa có đơn); chép toàn bộ BOM từ mã hàng cùng khách hàng (ghép theo mã chủng loại, bỏ size không có ở lưới đích).
- **Nhập liệu nhanh**: ô tìm kiếm trên các danh sách chính; ô lọc NPL trong bảng dòng; Enter trong ô nhập = nút chính của khung; Enter ở số lượng dòng cuối = thêm dòng.
- **Quy đổi kg → m** (migration 12): NPL có đơn vị nhập phụ (`material.alt_unit`) và hệ số mặc định (`alt_factor`, m/kg; tính từ định lượng g/m² và khổ: m/kg = 1000 / (GSM × khổ m)). Dòng phiếu nhập chọn kg, sửa hệ số theo lô; tồn = kg × hệ số (làm tròn 2 số lẻ, nửa lên); lưu `entry_qty / entry_unit / entry_factor` để đối chiếu, in trên phiếu.
- **Sửa lỗi phát hiện khi dùng thử (1.5.3)**: BOM tạo trong ngày áp dụng cho đơn cùng ngày (so theo ngày); size hiển thị theo thứ tự lưới; thông báo không lưu sang màn khác.
- Công cụ `tools/UiTrial`: dùng thử từ dữ liệu trống theo luồng thủ kho, đếm thao tác, chụp màn hình.

## 12. Nhập NPL từ Excel, lưới size ma trận, nhập số lượng theo ma trận (bản 1.7.0)

- **Nhập NPL từ Excel** (Khai báo > Nguyên phụ liệu): file mẫu kèm NPL hiện có của khách hàng; cột Mã, Tên, ĐVT tồn, Ghi chú, Đơn vị nhập phụ, Hệ số. Mã mới thêm, mã đã có (cùng khách hàng) cập nhật. Kiểm tra toàn bộ trước (trùng mã trong file, trùng khác hoa/thường, mã thuộc khách hàng khác, đổi ĐVT khi đã giao dịch, thiếu tên/ĐVT, quy đổi thiếu hệ số); có lỗi thì báo theo số dòng và không ghi dòng nào (`CatalogRepository.ImportMaterials`, `MaterialExcel`).
- **Quy tắc size** (`SizeRules`): size ma trận có mã đúng dạng `Vóc/Chiều cao` và lưu hai trục; size chữ không có dấu `/`; không trộn hai kiểu trong một lưới; không trùng (kể cả khác hoa/thường), không khoảng trắng, không dùng `*`. Áp dụng cho tạo lưới, sao chép, thêm size.
- **Khai báo lưới ma trận**: nhập dải vóc và dải chiều cao (`110-150/10` = từ–đến/bước, hoặc liệt kê `110; 120`), tạo ma trận, bỏ tích ô không sản xuất (bấm tiêu đề hàng/cột để đảo cả hàng/cột); xem trước danh sách size sẽ lưu. Lưới đã có xem dưới dạng ma trận.
- **Nhập số lượng theo ma trận** (`SizeMatrix`): đơn hàng, điều chỉnh đơn, phiếu cấp – hàng = vóc, cột = chiều cao, ô "—" là size không có; tổng theo hàng, cột và tổng chung cập nhật khi gõ; phiếu cấp hiện "còn x/y" ở từng ô. Lưới size chữ hiện một hàng.

## 13. Bố cục co giãn theo màn hình (bản 1.7.1)

- Mọi hàng nhập: nhãn nằm **trên** ô nhập và đi liền với ô (không bị tách khi xuống dòng); ô và nút căn đáy thẳng hàng (`Ui.Row`).
- Vùng làm việc giãn theo bề rộng cửa sổ, mọi khung cùng bề rộng, tối đa 1500 điểm ảnh, căn trái.
- **Tỉ lệ hiển thị tự động**: cửa sổ < 1450 → 100%; < 1750 → 110%; < 2300 → 120%; lớn hơn → 140%. Chỉnh tay ở Quản trị > Bảo mật & khóa PIN > Tỉ lệ hiển thị (90–150%).
- Menu trái 190 / 230 / 250 theo bề rộng hiệu dụng, tên mục tự xuống dòng.
- Bảng dòng NPL: cột NPL co giãn (200–360), không đẩy màn hình rộng ra.
- Kiểm thử `tools/UiSmoke` có biến `QLNPL_SMOKE_SIZE` (vd. 1024x700) và tự dò điều khiển tràn khung (`bo_cuc.txt`); đã đạt 0 lỗi ở 1024×700, 1366×768, 1920×1040.

- **Phiếu nhập (1.7.2)**: chọn khách hàng → điền sẵn mọi NPL đang dùng của khách hàng; chỉ dòng có số lượng ≠ 0 được ghi vào phiếu; phiếu nháp mở lại hiện đủ danh sách; ô lọc lọc cả dòng; đếm số dòng có số lượng.

## 14. Định mức theo Vóc / Chiều cao / Size / Nền (bản 1.8.0)

- Dòng BOM có phạm vi: `*` nền (mọi size), `V:<vóc>`, `C:<chiều cao>`, hoặc mã size `Vóc/Cao`. Khi tính cho một size: **Size cụ thể → Vóc → Chiều cao → Nền** (`BomScope.Rank`); vóc/chiều cao tách từ mã size theo quy tắc lưới.
- **Không âm thầm tính 0, nhưng không bắt khai đủ cả lưới (1.8.1)**: lưu BOM chỉ kiểm tra phạm vi hợp lệ; thiếu định mức chỉ xét ở các size thật sự được tính:
  - Kiểm tra đáp ứng / nhu cầu đơn: các size có trong đơn. NPL thiếu định mức ở size đó → **riêng dòng NPL đó** "CHƯA ĐỦ DỮ LIỆU" (nhu cầu tạm tính phần size đã có); NPL khác vẫn kết luận ĐỦ / THIẾU; đơn không được kết luận ĐỦ khi còn dòng chưa đủ dữ liệu (`Issue.Material`, `DemandResult.IncompleteMaterials`, `AvailabilityLine.Incomplete`).
  - Lập phiếu cấp: chỉ các size trên phiếu; NPL thiếu định mức ở size đó → không lập được phiếu, báo đúng NPL / size (không cấp khi chưa biết nhu cầu).
  - Lỗi cấp đơn (chủng loại không có BOM…) vẫn làm cả đơn CHƯA ĐỦ DỮ LIỆU.
- Màn BOM: mỗi NPL một dòng, chọn cách khai Chung / Theo vóc / Theo chiều cao / Theo size (lưới size chữ: Chung / Theo size); phiên bản đang xem hiện ma trận NPL × size đã tra, ô thiếu ghi THIẾU. File Excel nhận `V:` / `C:` ở cột size_code.
- Phiên bản BOM cũ có NPL thiếu size: đơn dùng phiên bản đó sẽ báo CHƯA ĐỦ DỮ LIỆU – tạo phiên bản mới để bổ sung (hoặc điều chỉnh đơn, áp dụng BOM mới).

## 15. Thiết kế lại theo luồng công việc – ít thao tác, ngoại lệ có kiểm soát (bản 1.9.0)

Mục tiêu: việc hằng ngày ≤ 3 thao tác; ngoại lệ được phép nhưng phải có lý do + PIN quản lý và để lại dấu vết.

- **Menu theo công việc**: Trang chủ (Việc cần làm, Tra cứu nhanh) · Đơn hàng (Đơn, Kiểm tra đáp ứng, Điều chỉnh, Quyết toán & đóng đơn) · Kho (Phiếu nhập, Cấp phát cho tổ, Cân đối tổ, Kiểm kê, Chuyển NPL giữa KH) · Báo cáo · Danh mục · Quản trị (gồm các màn chi tiết Trả NPL & xuất bù, Điều chuyển NPL dư, Cân đối cấp phát).
- **Cấp phát cho tổ**: hồ sơ nơi nhận (`app_setting place_profile:{id}` = loại BOM | chủng loại, lưu khi lập phiếu) tự tích lại lựa chọn; số bộ tự điền = phần còn lại; **Cấp ngay** = lập + thực cấp = đề xuất + xác nhận (`IssueService.IssueNow`); không xác nhận được (thiếu tồn) thì giữ phiếu nháp, mở ra để sửa. **Lập phiếu nháp** để trống thực cấp (mục 74; trước điền sẵn = đề xuất).
- **Cân đối tổ** (`BalanceScreen`): mọi nơi nhận dư/thiếu trên mọi đơn đang mở; `ReturnSurplus` / `SupplementShortage` lập + xác nhận một bước (bù gắn phiếu cấp gần nhất còn hiệu lực của nơi đó).
- **Tra cứu nhanh** (`Queries.Search`, ô tìm trên đầu + Ctrl+K): đơn, NPL, phiếu/số hóa đơn, mã hàng, nơi nhận, khách hàng → mở đúng màn hình.
- **Khai báo mã hàng từ một file Excel** (`ProductExcel`): sheet Chủng loại + BOM (phạm vi size `*`, `V:`, `C:`, mã size), kiểm tra toàn bộ trước khi ghi.
- **Ngoại lệ có kiểm soát** (migration 13: `stock_doc.cancelled_by`, `reversal_of`, `over_reason`):
  - Cấp vượt số lượng đơn: tích ô → lý do + PIN quản lý → `over_reason`, nhật ký "Cấp vượt đơn".
  - Hủy phiếu đã xác nhận: `StockService.Reverse` lập phiếu đảo (kind `HUY`, số âm ở `stock_txn` và `carry_ledger`), phiếu gốc `cancelled_by`; chặn khi đơn đã đóng, phiếu đã có phiếu bù xác nhận gắn vào, hoặc tồn không đủ để đảo; lượng đã cấp theo size bỏ qua phiếu đã hủy.
  - PIN quản lý riêng (`PinService.SetManagerPin`), chưa đặt thì dùng PIN đăng nhập.
- **Đo bằng bộ dùng thử UiTrial** (đếm mỗi lần bấm / chọn / gõ một ô):
  - Đơn đầu tiên nhiều ngoại lệ (cấp tròn cây vải, thiếu nút, cắt hỏng, trả dư, kiểm kê), bước 4–13: **84 → 71 thao tác**.
  - Đơn thường ngày (lập đơn 4 size, nhập 6 NPL, cấp 4 tổ, đóng đơn) khi đã có hồ sơ tổ: **26 thao tác**; mỗi tổ 2 thao tác (chọn tổ → Cấp ngay).

## 16. Một NPL nhiều hạng mục cộng dồn (bản 1.9.1)

- Vấn đề người dùng gặp: cùng một mã NPL có phần thay đổi theo vóc, phần theo chiều cao, phần dùng chung (vd. vải chính: thân / tay / túi). Trước đây một (BOM, NPL) chỉ chọn MỘT dòng theo ưu tiên Size → Vóc → Chiều cao → Nền, nên: khai hai dòng `*` bị báo trùng; khai `V:` và `C:` cùng lúc thì dòng vóc **thay thế** dòng chiều cao (tính thiếu, không báo).
- Giải pháp: cột `bom_line.part` (hạng mục, migration 14, mặc định ''). Ưu tiên Size → Vóc → Chiều cao → Nền áp dụng **trong từng (NPL, hạng mục)**; nhu cầu NPL = **tổng các hạng mục**. Hạng mục thiếu định mức ở size được tính → NPL đó CHƯA ĐỦ DỮ LIỆU.
- Trùng chỉ khi cùng NPL + hạng mục + phạm vi size; thông báo lỗi hướng dẫn ghi hạng mục. Màn BOM chặn hai dòng cùng NPL cùng hạng mục (tránh lặng lẽ ghi đè).
- Excel: BOM một BOM thêm cột 5 `part` (tùy chọn, file cũ 4 cột vẫn nhập được); file mã hàng thêm cột 7 "Hạng mục". Snapshot đơn mang `Part`; đơn cũ (không có Part) tính như trước.

## 17. Ô trống = không dùng; nhập BOM thẳng từ bảng định mức kỹ thuật (bản 1.9.2)

- **Đổi quy tắc 1.8.1** theo xác nhận của người dùng (bảng NPL áo 307): NPL / hạng mục không có dòng nào áp dụng cho một size = **không dùng ở size đó (0)**, không chặn cấp phát. Ví dụ khóa 2 chiều 61 cm chỉ dùng chiều cao 158; cấp size 52/182 trước đây bị báo "chưa đủ dữ liệu". Chỉ khi **cả BOM** không có dòng nào cho size mới báo thiếu định mức. Áp dụng ngay cho BOM và đơn đã có (không cần khai lại). Màn BOM hiện ô "–" = không dùng để rà soát.
- **TechSheet**: đọc bảng kỹ thuật dạng ma trận (Tên NPL | Vị trí SD | ĐVT | Рост | cột vóc), ô gộp, dòng nhóm / dòng lặp tiêu đề vóc, chiều cao trống / đơn / khoảng, biểu thức `2x28`, ĐVT (cm → m tự 0,01; khác loại phải nhập hệ số), NPL theo chiều dài (mẫu mã `K2C5-{L}`, tạo mã còn thiếu), ghép tên → mã nhớ theo khách hàng (`app_setting techmap:{kh}:{tên}`), tự rút gọn mỗi (NPL, vị trí) thành Chung / Vóc / Chiều cao / Size; ô trống không sinh dòng (= không dùng).

## 18. Nhập BOM từ Excel với bố cục bất kỳ – ghép cột (bản 1.9.3)

- Phản hồi: bảng áo 307 chỉ là một trong nhiều kiểu BOM; không cố định bố cục được.
- `TechSheet.Analyze` tìm trang + dòng tiêu đề (chấm điểm theo từ khóa và số cột khớp lưới size), nhận dòng tiêu đề size thứ 2 (vóc trên / chiều cao dưới hoặc ngược lại), đoán vai trò cột: Mã / Tên NPL, Vị trí, ĐVT, Hao hụt, Định mức (một cột), Chiều cao / Vóc / Size của dòng, Cột vóc / chiều cao / size, Bỏ qua.
- `TechSheet.Read(data, grid, Layout)`: mỗi ô giá trị áp cho tập size = giao của ràng buộc dòng (chiều cao, vóc, size/phạm vi: `158`, `164-170`, `S;M`, `S-L`, `V:110`, `C:56`, `*`) và ràng buộc cột (vóc / chiều cao / mã size; cột Định mức = mọi size). Lưới size chữ dùng được (không có vai trò vóc / chiều cao).
- Người dùng sửa trang / dòng tiêu đề / vai trò từng cột trên màn BOM; vai trò được nhớ theo tiêu đề cột cho từng khách hàng (`app_setting colrole:{kh}:{tiêu đề}`). Mã NPL trên bảng khớp trực tiếp danh mục; tên thì ghép một lần và nhớ (`techmap`).
- Hao hụt đọc theo dòng; rút gọn cách khai so sánh cả định mức lẫn hao hụt.

## 19. BOM chỉ dùng bảng phẳng; gói cấu hình mã hàng (bản 2.0.0)

- **Bảng phẳng** theo yêu cầu người dùng: bỏ phần đọc bảng ma trận / ghép cột (1.9.2–1.9.3). Nhập BOM qua bảng phẳng (BomExcel cho một BOM, ProductExcel cho cả mã hàng): mỗi dòng một định mức; phạm vi size nhận `*`, `V:`, `C:`, mã size và danh sách `a;b`; định mức nhận `2x28` (`Num.TryQty`). Bảng ma trận phải chuyển thành bảng phẳng trước khi nhập.
- **Gói cấu hình mã hàng** (mô hình kinh doanh: ứng dụng tải tự do, bán gói cấu hình cho từng mã hàng):
  - Nội dung (`ConfigData`, JSON): định danh `{KH}/{mã hàng}`, phiên bản, tên, ghi chú, khách hàng, NPL dùng trong BOM (kèm quy đổi ĐVT), lưới size, mã hàng, chủng loại, phiên bản mới nhất của mọi BOM + ngày hiệu lực.
  - Ký số ECDSA P-256/SHA-256 (`SignedConfig`): khóa riêng do nhà cung cấp giữ (không nằm trong mã nguồn); ứng dụng chứa khóa công khai (`ConfigKeys.Trusted`, có thể thêm khóa mới mà vẫn giữ khóa cũ). Gói bị sửa / ký bằng khóa khác → từ chối.
  - Cài (`ConfigService.Preview` → `Apply`): ghi đè mục đã có nhưng khác thông số, ghi thêm mục mới; BOM khác → thêm phiên bản mới (ngày hiệu lực = ngày của nhà cung cấp, không sớm hơn phiên bản đang có); mục ngoài gói giữ nguyên. Xung đột được kiểm tra trước và chặn cài (NPL thuộc khách hàng khác, lưới đang dùng thiếu size, mã hàng đổi lưới, đổi ĐVT NPL đã giao dịch, đổi SL/bộ khi đã có đơn, BOM trộn theo bộ / theo chủng loại). Tự sao lưu trước khi cài; ghi `config_install` (migration 15) và nhật ký.
  - Xuất (nhà cung cấp): màn Gói cấu hình, chọn mã hàng, phiên bản tự tăng (`app_setting cfg_out:{id}`), chọn tệp khóa riêng.
  - Chưa làm (cần quyết định kinh doanh): khóa chức năng khai báo tay ở bản miễn phí; gắn gói với máy / khách hàng mua (bản quyền theo máy).

## 20. Một NPL nhiều vị trí, mỗi vị trí số lượng × kích thước (bản 2.1.0)

- Yêu cầu: trên một chủng loại, một NPL có thể dùng ở nhiều vị trí; mỗi vị trí kích thước và số lượng khác nhau (vd. khóa cuộn #5: túi sườn 2 × 29 cm, túi tay 2 × 21 cm, nách 2 × 43 cm).
- `bom_line.part` = **vị trí sử dụng** (đổi tên từ "hạng mục"); thêm `qty`, `dim`, `dim_unit` (migration 16). Có số lượng / kích thước thì định mức tự tính = SL × kích thước quy về ĐVT tồn (`BomQty.Usage`: cm, mm, m, inch, yard ↔ m / cm / mm); NPL tồn theo cái / bộ → định mức = SL (kích thước để mô tả). Vẫn lưu SL và kích thước để hiển thị "2 × 29 cm = 0,58" và xuất gói cấu hình.
- Ưu tiên Size → Vóc → Chiều cao → Nền áp dụng trong từng (NPL, vị trí); các vị trí cộng dồn; bảng phiên bản có dòng "= Tổng".
- Bảng phẳng: BomExcel thêm cột tùy chọn `part`, `qty`, `dim`, `dim_unit` (nhận theo tiêu đề); file mã hàng thêm cột Vị trí sử dụng, Số lượng, Kích thước, ĐV kích thước; có SL / kích thước thì bỏ trống Định mức. File mẫu không còn dòng ví dụ trong sheet nhập (ví dụ nằm ở sheet hướng dẫn) để tránh dữ liệu ví dụ bị nhập nhầm.
- Màn BOM: ô "Vị trí", ô "Nhập" (định mức hoặc SL × kích thước cm / mm / m / inch); ô size nhận `2x29` (2 chiếc × 29) hoặc `29` (1 chiếc). Hai dòng cùng NPL cùng vị trí bị chặn.

## 21. Sửa lỗi đọc số hàng nghìn (bản 2.1.1)

- Phát hiện khi thử cấp phát Tổ sản xuất 1 (áo, 3 size, 13 mã NPL – `tools/IssueDemo`): mắt mèo đề xuất 1.000 cái nhưng thực cấp lưu thành **1**. Nguyên nhân: phần mềm hiển thị số kiểu Việt Nam ("1.000") nhưng hàm đọc coi dấu chấm duy nhất là thập phân.
- Ảnh hưởng mọi ô điền sẵn số ≥ 1.000 (thực cấp, phiếu nhập, kiểm kê, trả / bù, số bộ…). Sửa tập trung: `Num.TryDec` – có cả "." và "," thì "." là hàng nghìn; chỉ ","→ thập phân; chỉ "." mà đúng dạng nhóm 3 chữ số (1.000, 12.500, 1.234.567) → hàng nghìn, còn lại (1.5, 13.34, 0.125) → thập phân. `Ui.Dec`, Excel NPL / phiếu nhập / BOM dùng chung. Có test đọc lại đúng mọi số phần mềm hiển thị.

## 22. Phiếu cấp kèm chi tiết cắt theo vị trí; dòng xếp theo BOM (bản 2.2.0)

- Nhu cầu: phiếu để cấp phát, nhưng tổ cần biết NPL nào cắt bao nhiêu đoạn, dài bao nhiêu, cho vị trí nào, size nào.
- `IssueService.CutList(docId)`: từ số lượng sản phẩm theo size của phiếu (`issue_qty`) và phiên bản BOM đơn đã chụp (số lượng / kích thước đọc từ `bom_line` của phiên bản đó – phiên bản bất biến, nên đơn cũ cũng in được), mỗi (NPL, vị trí, chủng loại, quy cách) một dòng: số SP, số đoạn / chiếc = SL mỗi SP × số SP, tổng theo ĐVT tồn (định mức, chưa hao hụt), phân theo size. Ưu tiên Size → Vóc → Chiều cao → Nền như khi tính nhu cầu.
- PDF phiếu cấp: thêm trang "CHI TIẾT CẮT / CẤP THEO VỊ TRÍ" (lặp tiêu đề bảng khi sang trang, dòng "Cộng" mỗi NPL nhiều vị trí kèm số thực cấp, chỗ ký thủ kho / tổ trưởng). Màn Cấp phát cho tổ có mục xem trước cùng nội dung.
- Dòng NPL trên phiếu cấp (PDF và màn hình) xếp theo thứ tự khai báo trong BOM (`MaterialOrder`), NPL ngoài BOM xếp cuối theo mã.

## 23. Xóa dữ liệu khai báo (bản 2.3.0)

- `DeleteService`: xóa hẳn NPL, lưới size, mã hàng (kèm chủng loại, quy đổi size, BOM, phiên bản, dòng định mức), chủng loại (kèm BOM của chủng loại), BOM, phiên bản BOM, khách hàng, nơi xuất / nhận; mỗi lần trong một giao dịch, ghi nhật ký.
- Chỉ xóa khi chưa phát sinh dữ liệu; nếu đã dùng thì báo danh sách nơi dùng + gợi ý "Ngừng sử dụng":
  - NPL: dòng BOM, phiếu kho, giao dịch, kiểm kê, giữ kho, sổ cân đối, chuyển NPL, điều chuyển dư.
  - Lưới size: mã hàng / chủng loại dùng lưới. Mã hàng, chủng loại: mã hàng đã có đơn (đơn chụp cấu hình).
  - BOM / phiên bản: phiên bản được đơn hàng chụp (`"VersionId":id` trong `order_snapshot`) – đơn tính nhu cầu và in chi tiết cắt theo phiên bản đó.
  - Khách hàng: còn mã hàng, NPL, đơn, phiếu kho, kiểm kê, chuyển NPL. Nơi: phiếu kho, sổ cân đối, phân công, điều chuyển dư.
- "Xóa mọi NPL chưa dùng của khách hàng" để dọn danh mục nhập nhầm; NPL đang dùng được giữ lại và liệt kê.

## 24. Hoàn thiện luồng xóa: đơn hàng, phiếu, dọn dữ liệu (bản 2.4.0)

- Lỗi 2.3.0: không có chức năng xóa đơn hàng / phiếu đã xác nhận, nên mã hàng, BOM, NPL, khách hàng đã dùng bởi đơn / phiếu chạy thử không bao giờ xóa được.
- `DeleteService.DeleteOrder`: chưa có phiếu xác nhận → xóa kèm phiếu nháp, dòng đơn, chụp cấu hình, giữ kho, phân công; có phiếu cấp / bù / trả / hủy đã xác nhận → `ConfirmedDocsException`, giao diện hỏi lý do + PIN quản lý, tự sao lưu, rồi xóa kèm phiếu (giao dịch kho, sổ cân đối, số lượng cấp). Phiếu nhập gắn đơn được giữ (bỏ `order_id`). Chặn: điều chuyển dư với đơn khác; tồn kho âm sau khi bỏ phiếu.
- `DeleteDoc`: xóa hẳn phiếu không thuộc luồng đơn (nhập, điều chỉnh, cặp phiếu chuyển NPL giữa khách hàng), chặn khi làm tồn âm hoặc có phiếu khác gắn vào. `DeleteCount`: xóa phiếu kiểm kê.
- `PurgeProduct` / `PurgeCustomer` (màn Quản trị > Dọn dữ liệu): xóa một lần toàn bộ; xem trước số lượng và lý do chặn (chuyển NPL với khách hàng khác, điều chuyển dư với đơn ngoài phạm vi).
- Thông báo "không xóa được" chỉ rõ cách xử lý (xóa đơn / phiếu trước hoặc Dọn dữ liệu). Bộ dùng thử (bước 17) xóa một đơn có phiếu rồi dọn sạch toàn bộ dữ liệu chạy thử.

## 25. Sửa màn BOM & định mức với mã hàng lớn (bản 2.4.1)

- Lỗi 2.4.0 (thử bằng mã 307: 106 size, ~40 NPL / vị trí mỗi chủng loại, nhập từ bảng phẳng): chọn loại BOM Sản xuất dựng ~125.700 điều khiển, ~11 giây trên máy chủ thử (máy văn phòng chậm hơn) và mỗi thao tác dựng lại toàn bộ → coi như không dùng được. Dữ liệu thử trước đây nhỏ nên không lộ.
- Khung "Tạo phiên bản mới": tổng số ô nhập > 300 thì mỗi NPL / vị trí một dòng tóm tắt, bấm "Sửa" mở ô nhập của một dòng ("✓ Thu gọn" để đóng). BOM nhỏ giữ như cũ.
- Bảng phiên bản: lưới > 20 size thì xem theo từng size (ẩn dòng không dùng ở size đó) + "Xuất Excel ma trận đầy đủ" (chỉ dựng khi bấm). Tra cứu bằng bảng băm thay cho tìm lặp.
- Lưu lại phiên bản từ bộ nhập giữ đúng mọi định mức (4.982 ô của áo 307) và giữ số lượng cho NPL tính theo cái (trước đây chỉ còn định mức).
- Nút chọn (RadioButton) mất dấu chọn sau khi dựng lại màn (nút cũ chưa gỡ cùng tên nhóm): mỗi lần dựng dùng tên nhóm riêng (`Ui.Group`) – sửa ở BOM, Lưới size, Trả NPL & xuất bù. Chip size gọn "106 size: 40/158 … 64/200".
- `tools/BomScreenCheck`: dựng dữ liệu lớn từ bộ file nhập, đo thời gian / số điều khiển các màn BOM, đơn hàng, cấp phát, báo cáo; kiểm tra lưu lại phiên bản không mất dữ liệu.


## 26. Khai báo BOM theo nguyên tắc mới: một bảng cho màn hình và file (bản 2.5.0)

- Yêu cầu: file mẫu và màn khai báo cùng các cột Mã NPL / Size code / Số lượng / Kích thước / Đơn vị kích thước / Vị trí sử dụng; chuyển loại BOM, phạm vi không được treo.
- Lưu trữ không đổi (bom_line: qty, dim, dim_unit, part, usage). `BomFlat` là lớp chung: `FromVersion` gộp các dòng cùng (NPL, vị trí, SL, KT, ĐV, hao hụt) thành một dòng nhiều size (`;`), `ToLines` kiểm tra và tách ra dòng định mức. Định mức tính = SL × KT quy về ĐVT tồn; NPL tồn theo cái: định mức = SL.
- File một BOM (7 cột) và sheet BOM của file cả mã hàng (2 cột đầu Loại BOM, Áp dụng) dùng đúng các cột trên. Nhận diện file cũ (material_code / cột "Định mức") và vẫn nhập được.
- File mẫu xuất kèm định mức hiện có, xuất rồi nhập lại cho kết quả giống hệt (có kiểm thử).
- Màn hình: bỏ bộ soạn ma trận, thay bằng bảng các dòng giống file, phân trang 20 dòng, ô lọc. Bảng tra theo size chỉ dựng khi mở. Đo với dữ liệu 307 (185 dòng BOM áo): chuyển loại BOM / phạm vi 40–450 ms (trước đây vài giây), lưu lại giữ nguyên 4.982 ô định mức đã tra.

## 27. Cảnh báo thiếu BOM theo size; BOM Tổ cắt / Đóng gói không bắt buộc (bản 2.6.0)

- Quy tắc: thiếu dữ liệu BOM chỉ được cảnh báo / chặn ở size thực sự đặt hoặc cấp. Size thiếu BOM mà không đặt / không cấp thì không cảnh báo, không chặn.
- `OrderService.MissingBySize(snapshot, sizes)` và `IssueService.MissingBySize(order, types, variants)` tính riêng từng size (1 bộ) → danh sách size thiếu kèm thông báo. Giao diện (`SizeMatrix.BomWarning`) chỉ hiện cảnh báo cho size có số lượng khác 0, cập nhật ngay khi gõ, đặt phía trên lưới size (lập đơn, điều chỉnh đơn, cấp phát).
- Cấp phát: size thiếu BOM không tự điền số bộ còn lại, ô ghi "chưa có BOM". Lập phiếu có số bộ ở size đó vẫn bị chặn (không tính được NPL).
- `DemandCalculator`: dòng phân rã số lượng 0 không tính, không cảnh báo.
- `IssueScopes.Optional`: Tổ cắt, Đóng gói. BOM loại này chưa có phiên bản hiệu lực = không có; thiếu BOM loại này cho chủng loại/đơn thì bỏ qua (không lỗi "chưa có BOM", không "BOM chưa có phiên bản hiệu lực"). Chỉ tích loại không bắt buộc mà đơn không có BOM nào → báo rõ "tích thêm BOM Sản xuất".
- Dữ liệu 307 (theo xác nhận của khách): mác size áo / quần là 2 mã riêng (khổ 25 mm, cắt 80 mm/chiếc, tồn theo mét → 0,08 m); long đen áo và long đen 5 mm quần chung một mã (áo 10, quần 4 chiếc); thêm chỉ 80, chỉ 100 vào danh mục, chưa có định mức.

## 28. Sửa lỗi phát hiện khi mô phỏng toàn quy trình một đơn hàng (bản 2.6.1)

Mô phỏng đơn áo jacket trẻ em 2.000 SP (khai báo → nhập kho → cấp Cắt / Sản xuất / Đóng gói → điều chỉnh đơn → kiểm kê → quyết toán → đóng đơn, 83 tình huống). Đã sửa:
- Trùng mã (khách hàng, NPL, nơi xuất/nhận, lưới size, mã hàng, chủng loại), trùng số đơn / số phiếu: trước đây báo lỗi kỹ thuật SQLite tiếng Anh; nay `Db.Exec` đổi lỗi UNIQUE thành thông báo nghiệp vụ "… đã tồn tại – dùng mã / số khác".
- Phiếu có mã NPL không có trong danh mục: báo "Mã NPL không tồn tại" (trước đây báo nhầm "chưa gán khách hàng").
- Số trong thông báo không đủ tồn / điều chỉnh đơn và trong báo cáo PDF dùng định dạng Việt Nam (8,2; 1.560) thay vì 8.2 / 1,681.00.
- Phiếu trả NPL: nơi nhận = kho nhập mặc định; phiếu in không hiện dòng "Loại BOM: Theo nơi nhận".
- File khai báo mã hàng: báo cùng lúc lỗi định dạng và lỗi dữ liệu (mã NPL không có…), không dừng ở lỗi đầu.

## 29. NPL đếm được: làm tròn đề xuất, bỏ qua dư lẻ (bản 2.7.0)

- Khách hàng xác nhận: kho cấp nguyên chiếc / bộ / cuộn. `NplUnits.IsCount(ĐVT)` nhận các ĐVT đếm được (cái, bộ, cuộn, pcs…).
- Đề xuất cấp (`NplUnits.Suggest`): ĐVT đếm được → `Ceiling` số nguyên; ĐVT khác → 2 số lẻ như cũ. Nhu cầu (định mức × số lượng × hao hụt) vẫn giữ số chính xác; sổ cân đối ghi số dư thật (vd. +0,5 khóa) nên lần cấp sau tự trừ phần lẻ.
- `SettlementLine.Due` = số dư cần xử lý: ĐVT đếm được → dư lấy phần nguyên (dư lẻ < 1 bỏ qua), thiếu làm tròn lên; ĐVT khác → làm tròn 2 số lẻ. Trả dư, bù thiếu, đóng đơn, việc cần làm và màn quyết toán đều dùng `Due`. Kết luận "Đủ (dư lẻ do cấp nguyên …)" khi chỉ còn dư lẻ.

## 30. Chuẩn bị vận hành (bản 2.8.0)

Theo báo cáo kiểm duyệt cuối (mục 4.1, 4.2 trừ ký số bộ cài, mục 5):
- **Xuất khác** (`StockService.CreateOtherOut`, màn Kho > Xuất khác): phiếu OUT không theo đơn, `sub_kind` = TRA_KH / TRA_NCC / THANH_LY / XUAT_MAU / KHAC (thanh lý, khác bắt buộc lý do). NXT có cột "Xuất khác" tách khỏi "Xuất cấp phát". Hủy bằng phiếu đảo như mọi phiếu.
- **Ngày chứng từ** (migration 17: `stock_doc.doc_date`, `stock_count.doc_date`): phiếu nhập, xuất khác, kiểm kê chọn được ngày; lùi tối đa 31 ngày, không tương lai, lùi ngày ghi nhật ký. Khi xác nhận, `stock_txn.created_at` = ngày chứng từ + giờ hiện tại (`StockService.BusinessTime`) nên NXT / thẻ kho theo đúng ngày chứng từ. Kiểm kê lùi ngày: tồn sổ = tồn đến hết ngày đó (`OnHandBefore`), điều chỉnh ghi vào ngày đó.
- **Tồn đầu kỳ** (`CreateOpening`, `sub_kind` = TON_DAU): chỉ cho NPL chưa có giao dịch; NXT tính vào cột Tồn đầu kỳ.
- **Cấp NPL thay thế** (`IssueService.AddSubstitute`; migration 17: `stock_doc_line.subst_of`, `subst_factor`): dòng thay thế trên phiếu cấp nháp; tồn kho trừ NPL thay thế, sổ cân đối ghi vào NPL gốc × hệ số. Trả NPL thay thế: phần vượt lượng đã nhận theo mã của nó được trừ vào NPL gốc, không quá số đã cấp thay thế trừ số đã trả. `Queries.DocLines` không gồm dòng thay thế (xem `Queries.Substitutes`).
- **Sao lưu ra ngoài** (`Ctx.ExternalBackup`, `CompanyInfo.ExternalBackupDir`): thư mục USB / ổ mạng / OneDrive; tự sao lưu khi mở và khi đóng phần mềm, giữ 30 bản; Việc cần làm nhắc khi chưa chọn thư mục hoặc quá 1 ngày.
- **Mã NPL có tiền tố mã khách hàng** (`CatalogRepository.CodeWithPrefix`, `ResolveCode`, `PrefixExistingCodes`): thêm NPL / nhập Excel trên giao diện tự thêm `<mã KH>-`; file BOM, mã hàng, phiếu nhập ghi mã ngắn vẫn tra được mã có tiền tố; NPL cũ đổi mã một nút (dữ liệu gắn theo id nên giữ nguyên).
- Kiểm thử Windows trên GitHub Actions chưa từng chạy: tài khoản GitHub bị khóa do thanh toán ("account is locked due to a billing issue").

## 31. Phiếu cắt / cấp theo vị trí khổ ngang (bản 2.8.1)

Theo góp ý từ bản in thật: trang chi tiết cắt chuyển sang A4 ngang, mỗi NPL một khối (tên + mã + thực cấp gộp dòng), mỗi dòng chỉ còn Vị trí · Cắt dài · SL / SP · SL cần cắt / cấp (đoạn / cái / m) · Dùng cho size. Size trùng toàn bộ size của phiếu ghi "Mọi size của phiếu" (phiếu một size ghi đúng size đó). Bỏ cột số SP, tổng ĐVT tồn và dòng cộng; thêm chữ ký "Người cắt / cấp".

## 32. Phiếu cấp có cột dư phiếu cũ; phiếu cắt kẻ ô, mác size theo size (bản 2.8.2)

- Phiếu xuất kho (cấp phát) và màn phiếu nháp thêm cột **Nhu cầu phiếu** và **Dư (+) / thiếu (−) phiếu cũ**: số dư của nơi nhận trước phiếu này (`IssueService.CarryInfo`: phiếu đã xác nhận lấy `opening` trong sổ cân đối, phiếu nháp lấy số dư hiện tại). Đề xuất = nhu cầu − dư cũ (thiếu thì cộng). Cột NPL gộp tên + mã.
- Phiếu cắt: kẻ ô đầy đủ; NPL theo size (mã / tên có chữ "size", vd. mác size) luôn ghi rõ từng size kèm số lượng.

## 33. Phiếu cấp phát in một lượt (bản 2.8.3)

PDF trộn trang dọc và trang ngang thì máy in áp chiều trang đầu cho cả tệp → phải in 2 lượt. Phiếu cấp phát có trang chi tiết cắt nay dùng **khổ ngang cho mọi trang** (phiếu xuất + chi tiết cắt); thêm cột "Ghi chú" trống; tiêu đề bảng lặp lại ở mỗi trang. Các phiếu khác (nhập, trả, điều chỉnh…) vẫn khổ dọc.

## 34. Lọc kiểu Excel cho mọi bảng (bản 2.9.0)

`FilterGrid` thay cho DataGrid trần trong `Ui.Table` / `Ui.List` / `Ui.SearchList`, nên mọi màn hình và báo cáo có cùng bộ lọc:
- Nút ▾ mỗi cột: sắp xếp, danh sách giá trị có đếm (tính trên các dòng đã qua bộ lọc của cột khác, như Excel), tìm giá trị, chọn tất cả; cột số: khoảng Từ – Đến; cột ngày (dd/MM/yyyy): từ ngày – đến ngày; cột chữ: có chứa. Bấm tên cột để sắp xếp.
- So sánh theo kiểu dữ liệu: số định dạng Việt Nam (1.234,5), ngày dd/MM/yyyy [HH:mm], chữ theo văn hóa vi-VN.
- Trạng thái lọc giữ theo khóa bảng qua các lần vẽ lại; lưu giá trị BỊ BỎ CHỌN (dòng có giá trị mới vẫn hiện).
- Thanh công cụ (tìm nhanh, đếm dòng, xóa lọc, xuất Excel dòng đang lọc) hiện khi bảng > 8 dòng hoặc đang lọc; danh sách có ô tìm thì luôn hiện.
- Báo cáo: dòng tổng cột số theo dòng đang lọc; không cộng khi lẫn nhiều ĐVT, bỏ dòng tổng hợp sẵn ("Tồn đầu kỳ", "Cộng…") và cột "Tồn" lũy kế của thẻ kho. Xuất Excel giữ kiểu số và ghi "Đang lọc n/N dòng".

## 35. Kiểm soát số liệu và nhập nhanh (bản 2.10.0)

- **Khóa sổ theo kỳ** (`PeriodLockService`, migration 18: `period_lock`, `period_lock_balance`): khóa đến hết một ngày (không tương lai, chỉ tiến về sau); `EnsureOpen` chặn xác nhận phiếu, lùi ngày chứng từ, chốt kiểm kê, xác nhận phiếu chuyển, xóa phiếu có giao dịch trong kỳ đã khóa. Phiếu đảo ghi ngày hiện tại nên hủy phiếu cũ vẫn được và không đổi số kỳ đã khóa. Mỗi lần khóa lưu tồn từng NPL tại ngày khóa. Mở khóa cần lý do + PIN, có lịch sử.
- **Tự kiểm tra dữ liệu** (`IntegrityService`): giao dịch chỉ ở phiếu đã xác nhận và khớp dòng phiếu (phiếu đảo ngược dấu); tồn không âm (hiện tại = lỗi, tạm thời theo ngày = cảnh báo); sổ cân đối liên tục; phiếu hủy ↔ phiếu đảo triệt tiêu; tồn kỳ đã khóa = lúc khóa; cấp vượt đơn phải có lý do; đơn đã đóng còn dư / còn giữ kho = cảnh báo. Tự chạy khi mở phần mềm; lỗi hiện ở Việc cần làm.
- **Đối chiếu bảng tổng vật tư của khách** (`CustomerTotalsCompare`): đọc file mẫu hoặc bảng của khách (tự tìm dòng tiêu đề có "Tổng vật tư" + "Mã NPL"/"Tên NPL"), khớp theo mã (có / không tiền tố KH) → tên (không dấu, không hoa thường) → tên gần đúng duy nhất; so với nhu cầu của đơn: KHỚP (≤ 0,01), LỆCH NHỎ (≤ 1%), LỆCH, không tìm thấy, phần mềm có mà bảng khách không có.
- **Dán từ Excel** (`Paste`, `SizeMatrix.ApplyPaste`, `LinesEditor.ApplyPaste`, `BomScreen.ApplyPaste`): bắt sự kiện dán của ô nhập; dán nhiều ô thì phân bổ vào lưới size (vùng ô hoặc 2 cột mã size | số), bảng dòng (mã | số lượng, hoặc một cột số), bảng BOM (nhiều dòng đủ cột như file mẫu); dán một giá trị như bình thường.

## 36. Hai bản phần mềm: Quản trị và Khách hàng (bản 2.11.0)

- Cùng mã nguồn, khác cờ build: `dotnet publish -p:Edition=Admin` → hằng `ADMIN`, `QuanLyNPL_Admin.exe`; mặc định → bản Khách hàng `QuanLyNPL.exe`. `Edition` (App) quyết định giao diện, thư mục dữ liệu (`QuanLyNPL` / `QuanLyNPL_Admin`), tiêu đề + nhãn "BẢN QUẢN TRỊ / BẢN KHÁCH HÀNG".
- Bản Khách hàng: `MasterData.Locked = true` chặn ở TẦNG DỮ LIỆU mọi ghi dữ liệu khai báo (thêm / sửa / xóa khách hàng, NPL, lưới size, mã hàng, chủng loại, BOM, nhập Excel). Chỉ `ConfigService.Apply` (gói đã xác thực chữ ký) và dọn dữ liệu (`Purge…`) mở khóa tạm (`MasterData.Unlock`). Quy đổi kg → m, ngừng sử dụng NPL vẫn được.
- Giao diện bản Khách hàng: các màn Khách hàng / NPL / Lưới size / Mã hàng / Chủng loại / BOM hiện banner "nhận từ gói cấu hình – chỉ xem", ẩn thẻ khai báo, nút sửa / xóa / nhập Excel; BOM hiện bảng định mức chỉ xem + xuất Excel; Gói cấu hình chỉ có Cài gói. Trang Việc cần làm: bước bắt đầu = cài gói cấu hình.
- Bản Quản trị: như cũ + Xuất gói (nhớ đường dẫn tệp khóa ký, không lưu nội dung khóa).
- Bộ cài: `installer/QuanLyNPL.nsi` thêm `-DADMIN` (tên, thư mục cài, lối tắt, khóa gỡ cài đặt, thư mục dữ liệu riêng). Kiểm thử chạy tuần tự (trạng thái tĩnh `MasterData.Locked`).

## 37. Mỗi gói cấu hình chỉ dùng cho một máy (bản 2.12.0)

- **Danh tính máy** (`MachineIdentity`): khóa ECDH P-256 sinh cố định từ `MachineGuid` của Windows (HKLM\SOFTWARE\Microsoft\Cryptography). Mã máy = khóa công khai nén (33 byte) + 2 byte kiểm tra, base32, 14 nhóm × 4 ký tự; dấu máy (Fp) = 16 hex đầu của SHA-256 khóa công khai. Gõ / dán sai một ký tự → báo mã không hợp lệ.
- **Xuất gói** (bản Quản trị): chọn máy trong danh sách `config_machine` (mã máy + tên gợi nhớ). Nội dung đã ký mang `Machine = Fp`; kèm `MachineSig` = chữ ký trên `QLNPL-LIC|gói|phiên bản|Fp`. Tệp gói được mã hóa cho máy đó (ECDH tạm thời + AES-256-GCM, AAD = Fp) → máy khác không đọc được nội dung, không sửa được vỏ để đổi máy (giải mã thất bại; dấu máy trong nội dung đã ký cũng không khớp).
- **Cài gói** (bản Khách hàng): chỉ nhận gói mã hóa cho đúng máy, chữ ký + `MachineSig` hợp lệ; gói không gắn máy bị từ chối (bản Quản trị vẫn cài được để chạy thử). Lưu `machine`, `machine_sig` vào `config_install`.
- **Chỉ xem** (`MachineLock`): khi mở phần mềm / phục hồi dữ liệu / sau khi cài gói, với mỗi gói đã cài (phiên bản mới nhất) kiểm tra dấu máy = máy đang chạy và `MachineSig` đúng khóa nhà cung cấp; có dữ liệu mã hàng mà không có gói nào cũng tính là sai. Sai → `ViewOnly`: `Db.Exec` chặn mọi câu lệnh ghi (trừ `app_setting`, PRAGMA, nâng cấp cấu trúc); thanh đỏ CHỈ XEM trên đầu, mục Việc cần làm, danh sách gói cần xin lại. Cài gói cấp cho máy này (mở tạm `MachineLock.Unlock`) → kiểm tra lại → dùng bình thường. Sửa tay cột `machine` trong SQLite không qua được vì chữ ký.
- **Truy vết**: chân trang mọi phiếu / báo cáo PDF in "Máy XXXX-XXXX".
- Giới hạn: chống chia sẻ tệp thông thường; không chống được người dịch ngược / sửa chương trình – phần đó dựa vào hợp đồng và dấu máy trên tài liệu.

## 38. Sửa theo audit toàn diện (12/2026)

- **Giảm đơn sau khi đã cấp** (chủ dự án duyệt phương án a): phần đã cấp vượt số lượng đơn mà KHÔNG có lý do cấp vượt được tính cho các phiếu cấp sau cùng. Nhu cầu NPL của phần vượt được trừ khỏi nhu cầu của nơi nhận bằng dòng sổ cân đối `order_adjust = 1`, nên phần đó thành **dư** của tổ. Cân đối tổ, Tổng quan ("Tổ đang dư"), Trả hết phần dư và điều chuyển đều thấy phần dư này. Đóng đơn bị chặn đến khi trả kho hoặc điều chuyển xong.
  - Hệ thống tự ghi lại phần dư khi: điều chỉnh đơn, hủy phiếu cấp, đóng đơn, và một lần khi nâng cấp (cho các đơn đang mở đã giảm từ trước).
  - Phần vượt nằm trên phiếu có lý do cấp vượt (đã nhập PIN) là hợp lệ, không tính là dư.
  - Kết luận quyết toán: "Dư (vượt đơn)".
- **Quyết toán khi có phiếu hủy**: bỏ cả cặp phiếu gốc và phiếu đảo, nên cột "Đã cấp" và "Trả / chuyển đi" chỉ gồm nghiệp vụ thật. Số dư không đổi.
- **Kiểm tra toàn vẹn**: đơn đã điều chỉnh mà đã cấp nhiều hơn số lượng đơn thì báo "Cảnh báo" kèm việc cần làm (trả kho hoặc điều chuyển), không báo "Lỗi".
- **Tốc độ**: phạm vi đọc (`StockService.ReadScope`) đọc toàn bộ số liệu kho một lần (tồn, nhập, xuất khác, giữ kho, phiếu nháp, sổ cân đối). Tổng quan dùng chung một lần tính vị thế kho cho Kiểm tra đáp ứng và Số bộ tối đa.
  - Với 150 đơn đang mở: Tổng quan từ 14 s còn 1,2 s.
  - Với 500 đơn đang mở: từ 75 s còn 3,9 s.
- **Bảng**:
  - Một thanh công cụ duy nhất: Tìm · số dòng · Xuất Excel · Xuất PDF · Cột.
  - Cột trống hoàn toàn được ẩn sẵn; bật lại ở "Cột ▾".
  - Cột số rộng vừa nội dung; tiêu đề xuống dòng theo từ.
  - Không chừa chỗ cho biểu tượng sắp xếp.
  - Thanh cuộn ngang nằm riêng, không đè lên dòng cuối.
  - Lưới size chữ có trên 12 size thì xuống dòng mỗi 10 size.
- **Menu gọn** (đợt 3): ẩn 11 mục trùng thông tin khỏi thanh bên: Việc cần làm, Tra cứu nhanh, Nhà cung cấp, Tồn theo nhóm, Nhu cầu theo đơn, Số bộ tối đa, Vượt tối đa, Tồn lâu ngày, Theo nhà cung cấp, Đáp ứng đơn hàng, Cân đối cấp phát. Các màn này **vẫn còn**: mở từ Tổng quan, chuông thông báo, ô tra cứu và các nút liên quan. Khi đang mở, mục đó hiện lại trên menu.
- **Tổng quan** nhận thêm:
  - Nhóm "An toàn dữ liệu" (chế độ chỉ xem, lỗi số liệu, sao lưu), xếp trên cùng.
  - Hướng dẫn thiết lập ban đầu khi máy chưa thiết lập xong.
- **Báo cáo nhập kho** theo phiếu nhập mới: Ngày CT, Số phiếu, Khách hàng, Bên giao, Bên nhận, Lý do nhập, NPL, SL thực nhập, Trạng thái. Bỏ các cột SL chứng từ / chênh lệch / ghi chú kiểm nhận (phiếu mới không còn nhập).
- **In ấn**:
  - Phiếu nhập không lặp dòng Khách hàng khi bên giao là khách hàng, và không in dòng Đơn hàng trống.
  - Báo cáo PDF canh phải cột số.
- **Khác**:
  - Đường dẫn tệp dữ liệu chỉ hiện ở màn Sao lưu.
  - Lưu phiếu nhập và ghi danh mục + nhật ký chạy trong một giao dịch.
  - Kiểm tra tồn âm khi xóa phiếu cộng bằng decimal.

## 39. Cảnh báo thiếu NPL theo khâu (12/2026)

Ba loại BOM ứng với ba khâu: **Cắt** (BOM Tổ cắt), **Sản xuất**, **Đóng gói**. Thiếu NPL của BOM khâu nào thì cảnh báo đúng khâu đó. Ví dụ: thiếu thẻ bài đóng gói không có nghĩa là chưa cắt hay may được.

- **Số bộ theo khâu**:
  - Mỗi khâu chỉ xét NPL thuộc BOM của khâu đó.
  - "Làm được tới hết khâu" không vượt khâu trước: không may quá số đã cắt, không đóng gói quá số đã may.
  - Ví dụ: "Cắt được 400 · Sản xuất được 400 · Đóng gói được 0 / 400 bộ".
  - Số bộ tối đa của đơn (bộ hoàn chỉnh) vẫn theo công thức cũ, bằng số của khâu cuối.
  - Khâu không có BOM (Cắt / Đóng gói không bắt buộc) thì không hiện.
- **Trạng thái đơn**: "Thiếu NPL khâu Cắt / Sản xuất / Đóng gói".
  - Nhiều khâu cùng thiếu thì báo khâu sớm nhất (thiếu NPL cắt là chưa bắt đầu được).
  - Danh sách mã thiếu ghi theo khâu, vd "Cắt: VAI 242,6 · Đóng gói: THE 400".
- **"Không đủ NPL làm hết đơn"** (trước là "… may hết đơn"): "hụt N bộ, giới hạn bởi …" ghi khâu quyết định số bộ, tức là khâu làm được ít bộ nhất.
- Kiểm tra đáp ứng, Cảnh báo thiếu và Số bộ tối đa có thêm:
  - Cột **Khâu**.
  - Dòng tóm tắt thiếu NPL theo từng khâu.
- Một mã dùng ở nhiều khâu thì thuộc mọi khâu đó. Tồn kho tính chung cho cả đơn, như trước.

## 40. Sửa theo audit độc lập (12/2026)

Đã sửa (đều có test):
- **Kiểm tra khả năng đáp ứng:** thứ tự cột đọc từ trái sang phải: Nhu cầu → Đã nhập → Cân đối → Trạng thái → Tồn khả dụng (mục 73) → các cột cấu thành (Đã cấp cho đơn, Bù hao hụt, Xuất khác / điều chỉnh, Tồn thực tế, Giữ cho đơn, Giữ cho đơn khác). Cột "Thực nhập" đổi tên "Đã nhập".
- **NT-01:** không hủy được phiếu cấp khi phần dư của nơi nhận đã điều chuyển sang đơn / nơi nhận khác (số dư sau hủy sẽ âm). Phải điều chuyển ngược phần dư về rồi mới hủy.
- **C-03:** mở tệp dữ liệu cũ cần nâng cấp cấu trúc thì tự chép bản gốc sang `backups/TruocNangCap_v<phiên bản cũ>_<ngày giờ>.db` (giữ 5 bản). Không sao lưu được thì không nâng cấp.
- **C-04:** Nhập – xuất – tồn tính phiếu chuyển sang khách hàng khác vào "Xuất khác" (như Kiểm tra đáp ứng); phía nhận vẫn là "Nhập" (= "Đã nhập"). Chưa thêm cột mới.
- **TB-03:** cột Quyết toán đổi tên "Nhu cầu phần đã cấp". **T-04:** câu kết luận không ghi "đã cân đối đủ" khi đơn còn chưa cấp hết.
- **T-08:** `Fulfillment` chỉ coi lỗi nghiệp vụ là "chưa đủ dữ liệu". **T-09:** sao lưu ghi tệp tạm, kiểm tra rồi mới đổi tên. **TB-01 (một phần):** bỏ dữ liệu biểu đồ không dùng khỏi `DashData`. **T-10:** sửa mô tả kiến trúc (Avalonia, không Dapper).

Chưa làm vì cần chủ dự án quyết (xem báo cáo audit mục 6): TB-04 xóa vật lý chứng từ, TB-05 thêm "khách đã giao" vào Quyết toán, TB-06 ngưỡng dung sai dư, TB-07 giãn thời gian nhập sai PIN, TB-08 website, cắt gọn tính năng (mục 4 báo cáo), C-01 / C-02 (cấu hình GitHub: kho Private, bỏ bản Admin khỏi artifact).

## 41. Sửa tiếp theo audit: các mục cần quyết định, làm theo đề xuất (12/2026)

Chủ dự án yêu cầu làm nốt theo đề xuất của báo cáo audit. Đã làm (đều có test):
- **TB-04 (xem lại mục 24):** bản Khách hàng không xóa vật lý chứng từ đã xác nhận (xóa đơn kèm phiếu, xóa phiếu đã xác nhận, dọn dữ liệu khách hàng / mã hàng có phiếu đã xác nhận); dùng "Hủy phiếu đã xác nhận" (phiếu đảo). Phiếu nháp vẫn xóa được. Bản Quản trị giữ nguyên (lý do + PIN + sao lưu) để dọn dữ liệu chạy thử.
- **TB-05:** Quyết toán (màn hình, PDF, Excel) thêm dòng "Khách đã giao (tổng nhập kho của khách hàng) · tồn kho còn" theo từng mã NPL của đơn. Không đổi mô hình nhập kho theo khách hàng.
- **TB-06 (xem lại mục 29):** dung sai đóng đơn cấu hình ở Danh mục › Nơi xuất / Nơi nhận › "Mặc định khi lập phiếu" (0–5 % nhu cầu của dòng quyết toán; **mặc định 0 = tắt**, hành vi cũ). Dòng dư nhỏ hơn ngưỡng không chặn đóng đơn; đơn đóng ghi nhật ký "Đóng đơn – dư coi là hao hụt".
- **TB-07:** giới hạn thử PIN ở tầng dữ liệu, dùng chung PIN đăng nhập và PIN quản lý (cả hộp thoại PIN quản lý và đổi PIN): sai 5 lần khóa 30 giây, 10 lần 60 giây, 15 lần 2 phút… tối đa 15 phút; nhập đúng thì xóa bộ đếm. PIN chỉ khóa giao diện, **không mã hóa tệp dữ liệu**: ai có tệp `data.db` đều đọc được.
- **TB-02:** bảng nhiều cột ẩn sẵn các cột phụ "Giữ cho đơn", "Chờ nhập", "Chờ xuất", "Vị trí" (bật lại ở "Cột ▾", vẫn có trong Excel / PDF).
- **Gọn menu (mục 4 báo cáo):** Mã hàng, Chủng loại, Lưới size, Gói cấu hình chuyển từ "Định mức NPL" sang "Danh mục"; xóa mã chết `SetReceiptParties`, `SetLineChecks`, `LineChecks`, biến `missing` của `DemandCalculator`. Giữ lại màn Nhà cung cấp và thông tin NPL vì còn đường vào ở giao diện.
- **T-02, T-03, T-05, T-07, T-11, T-10:** Tổng quan còn một dòng "n mục khác đã kiểm tra" (chi tiết ở tooltip); Thẻ kho ghi chú cách gộp cột Nhập / Xuất; hook kiểm thử `Dialog.AutoAnswer` chỉ bật được khi có biến môi trường `QLNPL_UITEST=1` (bản chạy thật không có); thông báo thiếu định mức dùng hằng chung thay vì gõ lại chuỗi, so sánh `Ordinal`; cột thẻ "Đơn đang thiếu NPL" đổi thành "Tồn dùng được cho đơn" (Còn phải cấp − Tồn dùng được = Thiếu); CI chỉ dựng bản Khách hàng, lấy phiên bản từ csproj; build không còn cảnh báo.

Chưa làm: C-01 (chuyển kho sang Private: thao tác trên GitHub của chủ dự án), TB-08 (website nằm ở nhánh `website`, ngoài nhánh làm việc của phiên này), menu giữ nguyên các mục Nhà cung cấp / thông tin NPL.

**Gộp chọn lọc vào nhánh làm việc (12/2026).** Chủ dự án yêu cầu chỉ lấy thay đổi cải tiến / củng cố luồng vận hành. **Không lấy** phần cắt bớt tính năng: vẫn giữ thẻ Tổng quan "Tồn vượt tối đa", "Tồn lâu ngày" và mục menu "Tồn hiện tại", "Lịch sử cấu hình". Sửa thêm khi gộp:
- Đóng đơn theo dung sai: ghi lại các dòng dư được chấp nhận (`app_setting` `close_tolerated:{đơn}`); kiểm tra toàn vẹn không còn báo mãi "đã đóng nhưng còn dư" cho các dòng này, nhưng dư tăng thêm sau khi đóng vẫn báo.
- Sao lưu trước nâng cấp giữ 5 bản **mới nhất theo thời gian tệp** (trước xếp theo tên nên "v9" đứng trên "v14", xóa nhầm bản mới).
- Bộ đếm mở khóa `MasterData` / `MachineLock` dùng `Interlocked`; nhóm test "MasterData" không chạy song song với test khác (trước có test lỗi ngẫu nhiên do trạng thái tĩnh dùng chung).

## 42. Màu cảnh báo thiếu NPL theo khâu (12/2026)

Chủ dự án chốt:
- **Thiếu NPL khâu Đóng gói: cảnh báo vàng** (áo đã cắt, may xong, chỉ chờ phụ liệu đóng gói).
- **Thiếu NPL khâu Cắt:** màu theo **% số bộ cắt được / tổng đơn**.
- **Thiếu NPL khâu Sản xuất:** màu theo **% số bộ đồng bộ / tổng đơn** (bộ đồng bộ = cắt được và đủ NPL sản xuất; khâu Cắt kẹt thì số bộ đồng bộ cũng giảm).
- Ngưỡng: từ **80%** trở lên vàng, dưới 80% đỏ (`OrderStages.WarnFromPct`). Đơn thiếu ở nhiều khâu: có một khâu đỏ thì cả đơn đỏ.
- Áp dụng: trạng thái đơn ở Tổng quan ("Thiếu NPL khâu Cắt (cắt được 90%)"), thẻ "Đơn đang thiếu NPL" / "Không đủ NPL làm hết đơn" (vàng khi mọi đơn chỉ thiếu mức vàng), modal chi tiết (ô số bộ từng khâu), dải cảnh báo của màn Kiểm tra đáp ứng (kèm % từng khâu). Đơn thiếu mức vàng xếp sau "Tổ đang thiếu NPL".
- Nhãn "THIẾU" từng mã NPL trong bảng vẫn đỏ: đó là sự thật của mã đó, màu mức độ nằm ở cấp đơn.

## 43. Kho thành phẩm, đóng gói (12/2026)

Mục tiêu: kiểm soát hàng nhập về đóng gói, xuất cho khách hàng, kiểm tồn. Đợt xuất linh hoạt theo sản xuất, không có kế hoạch xuất cố định. Menu mới "Kho thành phẩm": Tiến độ đóng gói, Nhập thành phẩm, Đóng thùng / kiện, Xuất thành phẩm, Tồn thành phẩm.

Chủ dự án chốt:
- **Nhập theo nơi xuất** = nơi đã nhận NPL của đơn. Số được nhập của mỗi nơi, mỗi chủng loại, size = số **kho NPL đã cấp** cho nơi đó (phiếu cấp đã xác nhận, không tính phiếu bù / đã hủy). Cấp theo bộ thì quy ra chiếc theo số chiếc / bộ của chủng loại.
  - Khâu tính: chủng loại có BOM Sản xuất thì lấy phần cấp khâu Sản xuất; không có thì lấy khâu Cắt. Đơn có BOM Sản xuất, phần cấp cho tổ cắt không phải nguồn thành phẩm.
  - **Không được nhập vượt** (chặn cứng, không có ngoại lệ). Phần còn thiếu hiện ở Tiến độ đóng gói ("Chờ nhập: … còn N chiếc").
  - Nhập theo chiếc, số nguyên. Ô nhập hiện "còn / đã cấp"; size của chủng loại hiện trong ngoặc khi khác size mã hàng.
- **Tồn đồng bộ** theo size = min các chủng loại (chiếc chưa đóng thùng ÷ số chiếc / bộ). Size có chủng loại dư hiện "lệch – chờ <chủng loại thiếu>".
- **Thùng và kiện có dãy số riêng** theo đơn. Khai báo trước dãy số + số bộ từng size của mỗi số (một thùng một size hoặc nhiều size). Người dùng chỉ đối chiếu và **xác nhận đã đóng** các số đó.
  - Đóng lấy từ tồn đồng bộ: không đủ bộ thì chặn cứng.
  - NPL đóng gói đã cấp (theo bộ, size) không đủ: chặn, cho vượt bằng **lý do + PIN**. Người đóng gói = nơi nhận NPL đóng gói.
  - Bỏ xác nhận đóng: lý do + PIN, chỉ khi thùng chưa xuất. Xóa khai báo: chỉ số chưa đóng.
- **Xuất theo thùng / kiện** đã đóng: gõ dãy số, hệ thống cộng số bộ theo size. Xuất lẻ bộ chưa đóng thùng là ngoại lệ: lý do + PIN, không vượt tồn đồng bộ.
- Hủy phiếu nhập / xuất thành phẩm: lý do + PIN. Hủy phiếu xuất trả thùng về tồn đóng gói. Hủy phiếu nhập bị chặn nếu làm âm tồn: phải bỏ xác nhận đóng các thùng liên quan trước.
- **Tồn ba góc nhìn**: theo chủng loại × size (chiếc), đồng bộ (bộ theo size), đóng gói (số thùng / kiện trong kho, số thứ tự, số bộ theo size).
- **Tiến độ đóng gói** (dashboard): mỗi đơn 4 thanh so với số bộ đơn – đã cấp NPL (bộ), đã nhập (đồng bộ), đã đóng, đã xuất – và danh sách vấn đề: chờ nhập, lệch đồng bộ, thiếu NPL đóng gói, đã đóng hết số đã khai báo (vàng); quá hạn giao còn bộ chưa xuất (đỏ); sắp đến hạn. Đơn có vấn đề xếp trước. Chỉ hiện đơn đang mở đã có hoạt động thành phẩm hoặc đã cấp NPL nguồn thành phẩm.
- Lỗi, hàng trả về: xử lý ngoài ứng dụng.
- Xóa đơn hàng xóa luôn dữ liệu kho thành phẩm của đơn (đơn có phiếu thành phẩm tính là đơn đã phát sinh, cần lý do + PIN). Nơi đã có phiếu nhập thành phẩm không xóa được.
- Dữ liệu: `fg_doc` (phiếu IN/OUT), `fg_line` (chủng loại, size, số lượng; xuất lẻ ghi chủng loại "(Bộ)"), `fg_pack` (đơn, loại THUNG/KIEN, số, đã đóng, phiếu xuất), `fg_pack_line` (size, số bộ).

### 43a. Điều chỉnh kho thành phẩm (12/2026)

Chủ dự án yêu cầu:
1. **Nhập thành phẩm** chỉ hiện chủng loại và size đang hoạt động, tức là kho NPL đã cấp NPL cho nơi đó. Trần mỗi ô = số đã cấp; gõ vượt thì ô báo đỏ "vượt!" và hệ thống chặn khi lưu.
2. **Khai báo thùng / kiện nhiều dòng.** Mỗi dòng gồm: Loại, dãy số (1-20 hoặc 1,4,9), Size, số bộ mỗi thùng.
   - Ô Size là danh sách chọn, chỉ có các size đang hoạt động của đơn (có số bộ đơn và đã cấp NPL khâu ra thành phẩm).
   - Cùng một số thùng ở nhiều dòng = thùng nhiều size.
   - Một size ghi hai lần cho cùng một số thùng thì bị chặn.
3. **Xác nhận đã đóng theo dòng**: số thùng + size thực tế, số bộ để đối chiếu (bỏ trống thì chỉ kiểm size). Hệ thống chặn khi:
   - số chưa khai báo (**đóng quá số thùng đã khai**);
   - số đã đóng;
   - **sai quy cách**: thiếu size, thừa size hoặc khác số bộ so với khai báo.

   Màn hình luôn hiện, cho từng loại: khai báo / đã đóng / còn phải đóng (kèm dãy số). Đã đóng hết số đã khai báo thì báo vàng để khai báo thêm.
4. **Xuất kho: nơi nhận là khách hàng của đơn** (tự điền, không sửa; lưu `fg_doc.customer_id`).
   - Phiếu xuất nhiều dòng; mỗi dòng gồm Loại, Size, dãy số thùng (1-120 hoặc 1,4,9,11,99).
   - Số thùng không chứa size của dòng, hoặc ghi ở hai dòng, thì bị chặn.
   - Thùng nhiều size ghi ở dòng của một trong các size của thùng đó.
5. **In phiếu PDF tiếng Việt và tiếng Nga** cho phiếu xuất (và phiếu nhập) thành phẩm.
   - Phiếu xuất gồm bảng thùng / kiện, gom theo loại và quy cách với dãy số viết gọn, rồi tổng theo size và chữ ký.
   - Tên công ty, mã hàng, khách hàng giữ nguyên như khai báo; chỉ nhãn được dịch.
6. **Khai báo thùng / kiện vượt số bộ đơn: chặn hẳn.** Tổng số bộ đã khai báo của mỗi size (cũ + mới) không được vượt số bộ đơn; thông báo ghi rõ size, số đơn, đã khai, còn khai được.
7. **Đóng đơn khi kho thành phẩm còn hàng chưa xuất: vẫn đóng được, nhưng quản lý phải duyệt (lý do + PIN).**
   - Hàng còn gồm: thùng / kiện đã đóng chưa xuất, chiếc chưa đóng thùng, số đã khai báo chưa đóng.
   - Hộp thoại liệt kê phần còn lại. Lần đóng được ghi nhật ký "Đóng đơn – kho thành phẩm còn hàng" kèm lý do.
   - Kiểm tra NPL dư / thiếu khi đóng đơn giữ như cũ.

## 44. Địa chỉ, điện thoại liên hệ trên phiếu (12/2026)

Yêu cầu: thêm địa chỉ và số điện thoại liên hệ cho Nơi xuất / Nơi nhận và Khách hàng; phiếu in ra phải kèm địa chỉ, điện thoại.

1. **Dữ liệu.** Nơi xuất / nơi nhận có thêm Điện thoại (Địa chỉ đã có). Khách hàng có thêm Địa chỉ và Điện thoại. Thông tin đơn vị có thêm Điện thoại.
2. **Kiểm tra điện thoại.** Chỉ gồm chữ số, khoảng trắng, + - . ( ) /; ít nhất 6 chữ số; nhiều số cách nhau bằng dấu phẩy. Để trống được.
3. **Liên hệ khách hàng sửa được ở cả bản Khách hàng.** Địa chỉ, điện thoại là thông tin vận hành, không phải dữ liệu cấu hình, nên không khóa như mã/tên khách hàng. Mỗi lần sửa ghi nhật ký "Sửa liên hệ". Gói cấu hình không mang theo liên hệ.
4. **In trên phiếu.**
   - Phiếu NPL: dưới tên Khách hàng / Bên giao / Nơi xuất / Nơi nhận có dòng nhỏ "Đ/c: … · ĐT: …".
   - Phiếu thành phẩm (tiếng Việt, tiếng Nga): phiếu xuất in địa chỉ, điện thoại của khách hàng nhận hàng; phiếu nhập in của nơi giao.
   - Đầu phiếu in điện thoại đơn vị.
   - Chưa khai báo thì in dòng chấm để ghi tay, không bỏ trống dòng.
5. **Logo GS (chữ G xanh navy có móc áo, chữ S cam)** dùng cho ứng dụng và website.
   - Ứng dụng: thanh menu và màn khóa PIN dùng logo nền trong suốt. Biểu tượng cửa sổ, thanh tác vụ và bộ cài dùng logo trên nền trắng bo góc, vì chữ G xanh navy chìm trên nền tối.
   - Website: logo đầu trang, biểu tượng tab (favicon) và biểu tượng iOS. Ở chế độ tối, logo đặt trên ô trắng bo góc.

## 45. Cấp thêm ngoài định mức (hỏng, mất…) và sắp xếp lại menu (12/2026)

Tình huống: tổ đã nhận đủ theo định mức BOM nhưng cần cấp thêm vài mã NPL do hỏng hóc, mất mát. Số liệu phải được tổng hợp khi quyết toán cho tổ nhưng không đưa vào cân đối dư / thiếu so với định mức.

1. **Cách ghi sổ giữ nguyên.** Đây là loại phiếu bù hao hụt đã có (mã nội bộ `BU_HAO_HUT`): sổ cân đối ghi hao hụt = số cấp, nên số dư của tổ không đổi; tồn kho vẫn bị trừ; quyết toán và báo cáo "Hao hụt vượt định mức" cộng riêng phần này.
2. **Đổi tên trên giao diện:** "Cấp thêm ngoài định mức (hỏng, mất…)". Phiếu in "PHIẾU XUẤT KHO (CẤP THÊM NGOÀI ĐỊNH MỨC)". Cột quyết toán, cảnh báo thiếu, tổng quan: "Cấp thêm ngoài ĐM". Màn hình "Trả NPL & xuất bù" đổi thành "Trả NPL & cấp bổ sung".
3. **Lý do bắt buộc + PIN quản lý.** Nhóm lý do: Hỏng hóc / Mất mát / Lỗi NPL / Khác (Khác phải ghi rõ). Lưu ở `stock_doc.extra_reason` (cột riêng, không dùng `over_reason` vì cột đó đánh dấu cấp vượt đơn trên Tổng quan). Ghi nhật ký "Cấp thêm ngoài định mức". Phiếu in dòng "Lý do cấp thêm". Báo cáo hao hụt có cột "Lý do".
4. **Chỉ chọn tổ / nơi nhận.** Không phải chọn phiếu cấp gốc. Phần mềm tự gắn phiếu cấp phát đã xác nhận mới nhất của tổ đó (để biết đơn, loại BOM, nơi xuất). Không cần chọn khâu: sổ cân đối tính theo nơi nhận, không tách khâu. Bù thiếu cũng chọn theo tổ như vậy.
5. **Menu 8 nhóm theo nghiệp vụ** (trước là 11 nhóm). Tên từng mục giữ nguyên (trừ màn Trả NPL & cấp bổ sung), số mục hiện không tăng.
   - Tổng quan.
   - Đơn hàng sản xuất: Đơn hàng, Kiểm tra đáp ứng, Điều chỉnh đơn, Quyết toán & đóng đơn.
   - Cấp phát cho tổ: Cấp phát cho tổ, Trả NPL & cấp bổ sung, Điều chuyển NPL dư, Cân đối tổ, Tiến độ cấp phát theo size, Hao hụt vượt định mức.
   - Kho NPL: Phiếu nhập, Xuất khác, Chuyển NPL giữa khách hàng, Kiểm kê & điều chỉnh tồn.
   - Báo cáo kho NPL: Tồn hiện tại, Nhập – xuất – tồn, Thẻ kho, Lịch sử giao dịch, Báo cáo nhập kho, Báo cáo xuất kho, Hàng sắp hết.
   - Kho thành phẩm: giữ nguyên.
   - Danh mục & định mức: Khách hàng, NPL, Nơi xuất / Nơi nhận, Mã hàng, Chủng loại, Lưới size, BOM & định mức, Định mức một bộ, Gói cấu hình mã hàng.
   - Quản trị: Sao lưu / Phục hồi, Bảo mật & khóa PIN, Khóa sổ & kiểm tra dữ liệu, Nhật ký thay đổi, Lịch sử cấu hình, Dọn dữ liệu.
   - Các mục ẩn trước đây (Số bộ tối đa, Nhu cầu theo đơn, Đáp ứng đơn hàng, Cân đối cấp phát, Tồn theo nhóm, Tồn vượt tối đa, Tồn lâu ngày, Theo NCC, Nhà cung cấp, Việc cần làm, Tra cứu nhanh) vẫn ẩn, vẫn mở được từ Tổng quan và các nút liên quan; đã xếp vào nhóm đúng nghiệp vụ.

## 46. Đơn đặt số lượng khác nhau theo chủng loại; bản Lite – Kho thành phẩm (12/2026)

Chủ dự án yêu cầu: "Tạo 1 bản lite chỉ dùng cho kho TP. Còn bản full thì giữ nguyên. Ngoài ra khi tạo đơn hàng, cần có cơ chế tạo đơn với số lượng mỗi chủng loại khác nhau." Chủ dự án chốt: Lite tự khai báo danh mục; nhập vượt đơn cần lý do + PIN; vẫn nhập số bộ riêng; tên "GarmentStock Lite – Kho thành phẩm".

### 46a. Số lượng theo chủng loại (cả hai bản)
1. **Số bộ vẫn nhập theo size.** Bật "Số lượng khác nhau theo chủng loại" thì có thêm bảng số chiếc chủng loại × size; ô trống = số bộ × SL/bộ.
2. **Lưu** ở `order_variant_qty(order_id, default_size_code, variant_code, qty)`, chỉ dòng khác số bộ × SL/bộ. `OrderLine.Pieces` mang số chiếc; `PiecesOf(variant, qtyPerSet)` là nguồn duy nhất cho số chiếc của chủng loại.
3. **Dùng số chiếc:** phân rã nhu cầu (BOM theo chủng loại), số lượng đơn của từng chủng loại khi cấp phát (tiến độ, còn lại, quyết toán vượt đơn), điều chỉnh đơn, số lượng đơn ở kho thành phẩm.
   **Dùng số bộ:** BOM theo bộ, đóng thùng / kiện, tiến độ và tồn đồng bộ theo bộ, số bộ tối đa.
4. Cấp cả bộ bị giới hạn bởi chủng loại còn ít nhất; phần chiếc dư của chủng loại khác cấp lẻ chủng loại.
5. Mã hàng có BOM Tổ cắt / Sản xuất khai theo bộ mà đơn đặt số chiếc lệch: hỏi lại khi lưu (phần lệch không có NPL của BOM theo bộ). BOM Đóng gói theo bộ thì không hỏi.
6. Số chiếc phải nguyên, không âm, đúng chủng loại của mã hàng; khi đặt theo chủng loại thì số bộ cũng phải nguyên.

### 46b. Bản Lite – Kho thành phẩm
1. **Build:** `-p:Edition=Lite` → `GarmentStock_Lite.exe`, hằng `LITE`; bộ cài `makensis -DLITE`; dữ liệu `%LOCALAPPDATA%\GarmentStock_Lite`; hướng dẫn `installer/HUONG_DAN_LITE.txt` (chép thành HUONG_DAN.txt khi đóng gói). Bản full và bản Quản trị giữ nguyên.
2. **Menu:** Tổng quan (Tiến độ đóng gói) · Đơn hàng sản xuất (Đơn hàng, Điều chỉnh đơn) · Kho thành phẩm (Nhập, Đóng thùng / kiện, Xuất, Tồn) · Danh mục (Khách hàng, Mã hàng, Chủng loại, Lưới size, Nơi xuất / Nơi nhận) · Quản trị (Sao lưu, Bảo mật & PIN, Nhật ký, Dọn dữ liệu). Không có NPL, BOM, cấp phát, gói cấu hình, tra cứu, chuông phiếu nháp.
3. **Tự khai báo danh mục** (`Edition.CanDeclare`), không khóa theo máy, không gói cấu hình.
4. **Kho thành phẩm độc lập** (`FinishedGoodsService.Standalone`):
   - Giới hạn nhập = số lượng đơn từng chủng loại × size, lũy kế cả đơn (mọi nơi giao). Nơi giao chọn từ danh mục, được để trống.
   - Nhập vượt: `FgOverOrderException`; giao diện hỏi lý do + PIN quản lý; phiếu ghi "Nhập vượt đơn: …", nhật ký "Nhập thành phẩm vượt đơn"; Tiến độ đóng gói báo "Nhập vượt đơn".
   - Size hoạt động = size có số lượng đơn. Không kiểm NPL đóng gói. Tiến độ hiện mọi đơn đang mở, không có thanh "Đã cấp NPL".
   - Đóng đơn: kiểm hàng còn trong kho (lý do + PIN nếu còn), không quyết toán NPL.

## 47. Mã hóa dữ liệu theo máy, ẩn đường dẫn dữ liệu (12/2026)

Chủ dự án yêu cầu: "Trước khi build cần cơ chế ẩn các đường dẫn liên quan đến dữ liệu. Và mã hoá dữ liệu theo mã máy. Vì khi một máy copy thư mục dữ liệu của máy khác thì sẽ có đầy đủ dữ liệu của máy đó." Chủ dự án chốt: dùng mã khôi phục; áp dụng cho bản Khách hàng và bản Lite; ẩn đường dẫn trên giao diện và đặt thư mục ẩn; tự mã hóa cả bản sao lưu cũ.

1. **Mã hóa SQLCipher (AES-256)** cho tệp dữ liệu và mọi bản sao lưu. Thư viện: `Microsoft.Data.Sqlite.Core` + `SQLitePCLRaw.bundle_e_sqlcipher`. Bản Quản trị không mã hóa (`Ctx.EncryptData`).
2. **Khóa dữ liệu = PBKDF2(mã khôi phục)**. Mã khôi phục gồm 22 ký tự ngẫu nhiên và 2 ký tự kiểm tra, viết thành 6 nhóm × 4. Bảng chữ bỏ I, O, 0, 1.
   - Cùng một mã mở được dữ liệu và mọi bản sao lưu của dữ liệu đó, ở bất kỳ máy nào.
3. **Tệp khóa `k.dat`** trong thư mục dữ liệu giữ mã khôi phục, bọc theo máy:
   - AES-GCM bằng khóa dẫn xuất từ danh tính máy (`MachineIdentity.DeriveKey`).
   - Trên Windows bọc thêm DPAPI phạm vi máy.
   - Chép thư mục sang máy khác hoặc cài lại Windows thì không gỡ được tệp khóa. Phần mềm hỏi mã khôi phục, hoặc cho "Bắt đầu với dữ liệu trống" (thư mục cũ được cất sang tên khác, không xóa). Nhập đúng mã thì tệp khóa được bọc lại cho máy mới.
4. **Mã khôi phục hiện lần đầu** (máy mới, hoặc lần đầu cập nhật từ bản chưa mã hóa) sau khi mở PIN.
   - Phải tích "Tôi đã ghi lại" mới đóng được hộp; có nút "Lưu ra tệp…".
   - **Không xem lại được** (chủ dự án: "Dữ liệu trên máy nào, phải so khớp với máy đó… nếu biết PIN mà khác mã máy thì cũng không sao lưu hoặc copy được"): PIN không phải đường lấy mã, nên người biết PIN vẫn không mở được dữ liệu / bản sao lưu ở máy khác.
   - Đổi mã khôi phục (Bảo mật & khóa PIN): phải nhập đúng mã hiện tại + lý do + PIN quản lý. Dữ liệu (PRAGMA rekey) và bản sao lưu trong máy / thư mục sao lưu ngoài được mã hóa lại; mã mới hiện một lần để ghi lại; ghi nhật ký "Đổi mã khôi phục".
5. **Dữ liệu cũ chưa mã hóa:** lần mở đầu tiên mã hóa tại chỗ `data.db`, mọi `.db` trong `backups`, và thư mục sao lưu ngoài nếu đang truy cập được.
   - Mã hóa xong báo kết quả, và nhắc tự xóa các bản đã chép ra nơi khác trước đó.
   - Phiên bản cấu trúc (`user_version`) được giữ nguyên khi mã hóa.
6. **Phục hồi:**
   - Nhận bản cùng khóa, bản chưa mã hóa, hoặc bản của dữ liệu khác (hỏi mã khôi phục của bản đó).
   - Dữ liệu sau phục hồi luôn mã hóa lại bằng khóa hiện tại của máy; mã khôi phục của máy không đổi.
   - Bản an toàn trước khi phục hồi cũng mã hóa bằng khóa hiện tại.
7. **Ẩn đường dẫn:**
   - Màn Sao lưu không hiện tệp dữ liệu / thư mục sao lưu; thông báo chỉ ghi tên tệp.
   - Nhật ký sao lưu của bản mã hóa không ghi đường dẫn.
   - Hướng dẫn và bộ cài bỏ đường dẫn `%LOCALAPPDATA%…`.
   - Thư mục dữ liệu đặt thuộc tính ẩn (Windows).
   - Thư mục sao lưu ngoài do người dùng tự chọn vẫn hiện.
8. **Rủi ro đã nói rõ với người dùng:** mất mã khôi phục và hỏng máy là mất dữ liệu; nhà cung cấp cũng không mở được.

## 48. Báo cáo kho thành phẩm, packing list (12/2026)

Chủ dự án yêu cầu làm 3 mục còn thiếu: báo cáo theo khoảng thời gian, báo cáo giao hàng theo khách, packing list in riêng. Màn mới "Báo cáo thành phẩm" nằm trong nhóm Kho thành phẩm (bản full và Lite). Dịch vụ: `FgReportService`.

1. **Nhập – xuất theo kỳ** (`Movements`):
   - Mỗi dòng nhập là một chủng loại × size (chiếc); mỗi dòng xuất là một size (bộ: thùng / kiện + xuất lẻ), kèm dãy thùng / kiện chứa size đó.
   - Lọc theo ngày phiếu, khách hàng, đơn, loại phiếu. Phiếu đã hủy không tính.
2. **Tổng hợp theo đơn** (`Summary`): số phiếu nhập / xuất, chiếc nhập, bộ xuất, thùng / kiện xuất trong kỳ.
3. **Giao hàng theo khách** (`Deliveries`):
   - Đã giao và còn lại tính lũy kế so với số bộ đơn; "Giao trong kỳ" theo khoảng ngày; liệt kê các đợt giao (ngày: số bộ, số phiếu).
   - Tình trạng: Đã giao đủ / Quá hạn (hạn đã qua, còn bộ) / Đang giao / Chưa giao.
   - Gồm đơn đang mở và đơn đã đóng có giao trong kỳ.
4. **Packing list PDF** (`FgVoucherPdf.GeneratePacking`, tiếng Việt / tiếng Nga), hai phạm vi:
   - Cả đơn: mọi thùng / kiện đã đóng, có cột phiếu xuất ("Trong kho" nếu chưa xuất).
   - Một phiếu xuất: chỉ các thùng / kiện của lần giao đó.
   - Nội dung: các thùng cùng loại + cùng quy cách gom một dòng (dãy số gọn), cột số bộ theo từng size, bộ / thùng, số thùng, tổng bộ, dòng tổng theo size, chữ ký. Từ 8 size trở lên in khổ ngang.
   - Đầu trang ghi khách hàng (địa chỉ, điện thoại), mã hàng, số bộ đơn, hạn giao.

## 49. Phông chữ: chỉ dùng Inter, không ghép phông dự phòng (12/2026)

Lỗi chủ dự án báo: trên Windows, ô nhập hiện địa chỉ tiếng Nga thành chữ lạ ("Республика" thành "Pecny6n,,a"), trong khi bảng danh sách vẫn đúng. Dữ liệu lưu đúng UTF-8.
Nguyên nhân: phông ghép "Inter, Segoe UI". Ô nhập (TextBox) dựng chữ Cyrillic theo một phông nhưng vẽ bằng phông kia; chữ Latin / tiếng Việt không lộ lỗi.
Sửa:
- Toàn ứng dụng dùng một phông `Ui.AppFont` = `fonts:Inter#Inter` (Inter nhúng sẵn có đủ Latin, tiếng Việt, Cyrillic): cửa sổ chính, `ContentControlThemeFontFamily` (hộp thoại), kiểu TextBox.
- Nâng Avalonia 11.2.3 → 11.2.8 (bản vá cùng nhánh).

## 50. Vóc / chiều cao dạng khoảng, vd. "80-84" (12/2026)

Lỗi chủ dự án báo: khai báo lưới size với dải vóc "80-84; 88-92…" bị chặn ("giá trị 80-84 không hợp lệ").
Sửa quy tắc đọc trục:
- Chỉ dạng có bước "a-b/bước" mới là dải số (110-150/10).
- Không có "/bước" thì là một giá trị nguyên vẹn, vd. "80-84" (nhãn vòng ngực), cho size "80-84/146".
- Giá trị trục gồm chữ số, chữ cái, dấu . - +; không dùng / * khoảng trắng; không bắt đầu / kết thúc bằng dấu.
- Định mức BOM theo vóc dùng như cũ, vd. "V:80-84".

## 51. Thêm size vào lưới đang dùng (12/2026)

Chủ dự án: "cho thêm size vào lưới đang dùng". Trước đây lưới đã gắn mã hàng thì khóa toàn bộ cấu trúc.
1. **Được thêm size mới** vào lưới đang dùng: Lưới size › chọn lưới › thẻ "Thêm size vào lưới …".
   - Lưới ma trận: nhập vóc × chiều cao, sinh mọi tổ hợp chưa có, có xem trước.
   - Lưới size chữ: nhập danh sách.
   - Ghi nhật ký "Thêm size (lưới đang dùng)".
2. **Vẫn khóa:** xóa, đổi size đã có; trộn size chữ với size Vóc/Chiều cao; trùng size.
3. **Đơn lập trước khi thêm size** đặt được size mới bằng Điều chỉnh đơn. Cấu hình đơn chụp trước đó chưa có size mới thì dùng đúng size của mã hàng (hệ thống không quy đổi size). Định mức theo nền / vóc / chiều cao tự áp dụng cho size mới.
4. **Gói cấu hình** có size mới cho lưới đang dùng: thêm size đó (trước đây báo lỗi, đòi phát hành gói với mã lưới mới).
5. Size thêm sau nằm cuối danh sách của lưới size chữ. Lưới ma trận vẫn xếp theo vóc / chiều cao.

## 52. Bảng đóng thùng theo size; nhập đơn hàng loạt từ Excel (12/2026)

Chủ dự án duyệt đề xuất. Chốt các điểm: giữ cả hai cách (đóng ngay / chỉ khai báo trước); nhớ bộ / thùng; gom phần lẻ có ô tích; nhập đơn hàng loạt.

### 52a. Đóng thùng theo size (`FgPackPlanner`, bản full và Lite)
1. **Bảng theo size đang hoạt động:** số bộ đơn, đã khai báo (chờ), tồn chưa đóng, bộ / thùng, đóng được, lẻ, thùng lần này, cách đánh số, số thùng.
   - Còn đóng được: đóng ngay = min(tồn đồng bộ − thùng đang chờ, đơn − đã khai báo); khai báo trước = đơn − đã khai báo.
2. **Bộ / thùng nhớ theo mã hàng × size** (`app_setting` khóa `fg_ppk|mã hàng|size`). Đơn sau tự điền, kèm số thùng = đóng được.
3. **Đánh số:**
   - Tự tiếp: sau số lớn nhất của loại, nối các size theo thứ tự.
   - Dãy: số bắt đầu, số kết thúc tự tính.
   - Số cố định: danh sách, số lượng phải bằng số thùng.
   - Trùng số đã có thì báo lỗi.
4. **Gom phần lẻ (ô tích):** phần lẻ các size xếp lần lượt vào thùng ghép size. Sức chứa = ô nhập, mặc định bằng bộ / thùng lớn nhất. Đánh số tiếp sau.
5. **Ghi:**
   - Đóng ngay: khai báo + xác nhận đóng trong một giao dịch; lỗi ở bước đóng thì không khai báo gì.
   - Chỉ khai báo trước: chỉ khai báo.
   - Kiểm tra cũ giữ nguyên: tồn đồng bộ, số bộ đơn, NPL đóng gói (lý do + PIN, bản full).
6. **Xác nhận nhanh** thùng khai báo trước theo dãy từ / đến; gợi ý dãy đang chờ đầu tiên.
7. Khai báo dòng tự do (thùng nhiều size quy cách riêng) chuyển vào mục "Khai báo nâng cao".

### 52b. Nhập đơn hàng loạt từ Excel (`OrderExcel`)
1. **File mẫu:** mỗi mã hàng một sheet (B1 = mã hàng). Từ mục 75: dạng dọc, mỗi size một dòng (xem mục 75). File kiểu cũ dưới đây vẫn đọc được: dòng 3 là tiêu đề Số đơn | Ngày đặt | Ngày giao | Chủng loại | các size của lưới. Kèm sheet Hướng dẫn liệt kê chủng loại và SL / bộ.
2. **Dòng dữ liệu:**
   - Chủng loại trống = số bộ theo size; ghi mã chủng loại = số chiếc riêng của chủng loại đó.
   - Nhiều dòng cùng Số đơn trong một sheet = một đơn.
   - Số chiếc bằng số bộ × SL / bộ thì không lưu riêng.
3. **Kiểm tra toàn bộ trước khi ghi**, báo theo sheet / dòng / cột:
   - mã hàng không có / đã ngừng; cột size không có trong lưới (gợi ý thêm size); trùng cột size;
   - số không nguyên ≥ 0; thiếu số đơn; ngày sai;
   - chủng loại lạ; hai dòng số bộ, hai dòng cùng chủng loại cho một đơn;
   - số đơn đã có hoặc trùng giữa các sheet; đơn không có số lượng.
4. **Xem trước** danh sách đơn (bản full ghi chú "BOM chưa đủ"). "Tạo N đơn" tạo tất cả trong một giao dịch, ghi nhật ký "Nhập đơn từ Excel".

## 53. Màn Chi tiết đơn hàng riêng; sửa hạn giao ở Điều chỉnh đơn (12/2026)

Chủ dự án báo: danh sách đơn có ngày đặt và hạn giao, nhưng phần chi tiết đơn không có hạn giao. Yêu cầu: "Cần có chế độ xem chi tiết đơn hàng riêng và Điều chỉnh đơn riêng".
1. **Màn Đơn hàng** chỉ còn danh sách, lập đơn mới, nhập hàng loạt. Bấm một đơn → mở màn **Chi tiết đơn hàng** (`OrderDetailScreen`, mục ẩn trong menu Đơn hàng sản xuất).
2. **Chi tiết đơn hàng** gồm:
   - Thông tin: số đơn, khách hàng, mã hàng (tên), ngày đặt, hạn giao (chip còn / quá N ngày), trạng thái, tổng số bộ, có đặt số chiếc riêng không.
   - Bảng size × (số bộ, số chiếc từng chủng loại).
   - Giao hàng: tình trạng, đã giao / còn lại, các đợt.
   - Các chặng, thao tác, đối chiếu tổng vật tư, phân rã.
   - Mọi chỗ "mở đơn" (Việc cần làm, Tra cứu, Tổng quan, Cấp phát) mở màn này.
3. **Điều chỉnh đơn** thêm thẻ "Thông tin đơn" (`OrderService.UpdateInfo`):
   - Sửa ngày đặt, hạn giao; bắt buộc lý do; ghi nhật ký "Sửa thông tin đơn" trước / sau.
   - Hạn giao không trước ngày đặt; đơn đã đóng không sửa.
   - Đổi ngày đặt không đổi BOM đã chụp.

## 54. Lịch giao theo đợt trong một đơn (phương án A, 12/2026)

Chủ dự án hỏi "tách đơn" (đơn hạn 01/01/2027, khách muốn nhận một phần 25/12/2026) và chọn: "Làm phương án A, khi xuất TP thì tự trừ đợt sớm nhất nhưng vẫn có thể chọn đợt giao của đơn đó."
1. **Không tách đơn thật.** Đơn giữ nguyên số đơn, BOM, cấp phát NPL, quyết toán. Chỉ thêm lịch giao thành phẩm.
2. **Dữ liệu:** `order_delivery` (đơn, ngày giao, ghi chú) + `order_delivery_line` (size, số bộ); `fg_doc.delivery_id` = đợt đã chọn ở phiếu xuất (NULL = tự động, 0 = đợt phần còn lại).
3. **Đợt:** đợt khai báo sắp theo ngày; phần chưa chia là đợt cuối "(phần còn lại)" theo hạn giao đơn (`DeliveryService.Plans`). Số bộ nguyên dương, size phải có trong đơn, không vượt phần chưa chia. Thêm / xóa ghi nhật ký "Thêm đợt giao" / "Xóa đợt giao"; đơn đã đóng không sửa.
4. **Phân bổ xuất** (`DeliveryService.Status`), tính lại từ phiếu xuất (không lưu số đã giao theo đợt, hủy phiếu tự đúng):
   - Phiếu theo thứ tự thời gian, từng size.
   - Phiếu có chọn đợt: trừ đợt đó trước, phần vượt sang đợt sớm nhất còn thiếu.
   - Phiếu tự động: trừ đợt sớm nhất còn thiếu của size đó.
5. **Cảnh báo:** đơn có lịch giao thì Tiến độ đóng gói báo theo từng đợt ("Quá hạn Đợt N: còn X bộ", "Sắp đến hạn…"); báo cáo Giao hàng theo khách thêm trạng thái "Quá hạn đợt" và cột "Đợt kế tiếp (lịch giao)". Phiếu xuất PDF in "Đợt giao" (VI/RU).
6. **Ràng buộc:** Điều chỉnh đơn chặn giảm số bộ size dưới số đã chia vào các đợt. Xóa đơn xóa kèm lịch giao.

## 55. Đánh số thùng "Tự đánh số tiếp" nối chuỗi dòng trên (12/2026)

Chủ dự án báo (ảnh màn Đóng thùng / kiện): size đầu chọn dãy bắt đầu 100 (100-104), các size sau "Tự đánh số tiếp" lại bắt đầu từ 1. Yêu cầu: tự đánh số phải tiếp tục chuỗi của size phía trên, đánh số linh hoạt.
1. `FgPackPlanner.Plan`: con trỏ số chạy theo thứ tự dòng. Dòng "Dãy" / "Số cố định" đặt con trỏ = số cuối của dòng + 1; dòng "Tự đánh số tiếp" lấy từ con trỏ, bỏ qua số đã có / đã cấp trong lần này.
2. Dòng đầu tự đánh: sau số lớn nhất đã có của đơn (như cũ). Thùng ghép size (gom lẻ) cũng nối tiếp chuỗi.
3. Linh hoạt: đổi bất kỳ dòng nào sang "Dãy" để bắt đầu chuỗi mới; các dòng tự đánh bên dưới nối theo. Trùng số đã có vẫn báo lỗi, không ghi.

## 56. Mẫu báo cáo kho thành phẩm khi xuất file (12/2026)

Chủ dự án yêu cầu: "kiểm tra form mẫu báo cáo khi xuất file của KHO TP, cần có đầy đủ thông tin như một phiếu báo cáo hoàn chỉnh". Trước đây file xuất chỉ có tiêu đề, dòng lọc và bảng.
1. `ReportTable` thêm `Dept` (bộ phận) và `Signers` (chức danh ký). Bảng có `Dept` thì `ReportExporter` xuất theo mẫu đầy đủ; báo cáo khác giữ như cũ.
2. Mẫu: tên đơn vị / địa chỉ / điện thoại (`ReportOrg` từ Thông tin đơn vị), bộ phận, ngày giờ lập, số dòng; tên báo cáo in hoa giữa trang; kỳ / phạm vi lọc; bảng có STT, kẻ khung, dòng Cộng (bỏ cột %, cột số thứ tự thùng); khối ký "ngày .. tháng .. năm .." + Người lập, Thủ kho, Kế hoạch, P. TGĐ (đổi ở mục 57).
3. Báo cáo tồn ghi "Số liệu tại thời điểm lập" và phạm vi đơn hàng ("Mọi đơn hàng" hoặc số đơn – mã hàng).
4. Excel: dòng Cộng là công thức SUM, cố định dòng tiêu đề, in A4 ngang vừa 1 trang ngang, lặp tiêu đề cột, số trang ở chân trang.
5. Chủ dự án bổ sung: "Trên báo cáo phải có thông tin Khách hàng, Mã hàng, Đơn hàng, ngày đặt, hạn giao".
   - Mọi báo cáo kho thành phẩm (nhập – xuất, tổng hợp theo đơn, giao hàng theo khách, tồn theo chủng loại / đồng bộ / đóng gói) có 5 cột `FinishedGoodsService.OrderHeads`: Khách hàng, Mã hàng, Đơn hàng, Ngày đặt, Hạn giao (cùng thứ tự).
   - `ReportTable.Info`: khi lọc một đơn, đầu báo cáo (file xuất và màn hình) có khung Khách hàng (mã – tên), Mã hàng (mã – tên), Đơn hàng, Ngày đặt, Hạn giao, Số bộ đơn; lọc một khách thì ghi khách hàng. Packing list luôn có khung này.
   - Mã đọc báo cáo dùng `ReportTable.Val(row, "tên cột")`, không phụ thuộc vị trí cột.
6. Đã áp dụng cho kho NPL – xem mục 58.

## 57. Chân chữ ký thống nhất (thay bởi mục 77 cho phiếu kho) theo loại phiếu / báo cáo (12/2026)

Chủ dự án: "Thay toàn bộ chân chữ ký bao gồm: Người lập / Thủ Kho / Kế Hoạch / P. TGD / Bên nhận. Tùy vào loại báo cáo, loại phiếu để sử dụng chân chữ ký phù hợp".
1. Một nơi khai báo: `Signatures` (Data). Bỏ các chức danh cũ (Người lập phiếu, Người giao hàng, Người nhận hàng, Phụ trách bộ phận, Tổ trưởng nhận, Người cắt / cấp, Người lập biểu, Kế toán trưởng, Giám đốc).
2. Bộ chữ ký:
   - `Issue` – phiếu xuất có hàng giao đi (cấp phát, xuất bù, chuyển NPL – phiếu xuất, xuất thành phẩm): Người lập, Thủ kho, Kế hoạch, P. TGĐ, Bên nhận.
   - `Receipt` – phiếu nhập kho (nhập NPL, nhận chuyển, trả về kho, điều chỉnh tăng / giảm, nhập thành phẩm): Người lập, Thủ kho, Kế hoạch, P. TGĐ (kho là bên nhận).
   - `Report` – mọi báo cáo xuất theo mẫu đầy đủ: Người lập, Thủ kho, Kế hoạch, P. TGĐ.
   - `Handover` – phiếu cắt kèm cấp phát, packing list: Người lập, Thủ kho, Bên nhận.
3. "P. TGD" trong yêu cầu hiểu là P. TGĐ (Phó Tổng giám đốc). Tiếng Nga: Составил, Кладовщик, Отдел планирования, Зам. ген. директора, Получатель.

## 58. Mẫu báo cáo đầy đủ cho kho NPL (12/2026)

Chủ dự án duyệt: "Áp dụng cho kho NPL luôn" (giữ "P. TGĐ").
1. `Ui.Form(t, orderId, customerId, dept)`: báo cáo chưa gắn bộ phận nhận bộ phận "Kho NPL" (bản Lite: "Kho thành phẩm"), chữ ký `Signatures.Report`; có đơn / khách thì thêm khung `Info` (dùng chung `FinishedGoodsService.ReportInfo`) và bỏ dòng lọc trùng nhãn.
2. Mọi bảng báo cáo (`Ui.Table(ReportTable)`) khi xuất Excel / PDF đều qua `Ui.Form` → cùng mẫu. Các bảng xuất để nhập lại (ma trận BOM đầy đủ, đối chiếu tổng vật tư) không đổi.
3. Báo cáo theo một đơn (Báo cáo: quyết toán, tiến độ cấp, nhu cầu, kiểm tra đáp ứng, số bộ tối đa, lịch sử cấu hình; lịch sử giao dịch / hao hụt khi chọn đơn; màn Quyết toán, Kiểm tra đáp ứng, các khung đơn ở Tổng quan) có khung thông tin đơn, hiện cả trên màn hình.
4. Dòng Cộng trong file theo đúng quy tắc dòng tổng trên màn hình: chỉ cộng khi một ĐVT; không cộng cột "Tồn" lũy kế, cột %, cột "tối đa"; bỏ dòng "Tồn đầu kỳ" / "Cộng…" có sẵn. Nhiều ĐVT: không có dòng Cộng, ghi chú cách lọc.
5. Nhật ký thay đổi: bộ phận "Quản trị hệ thống".

## 59. Gói tính năng và gói cấu hình nhiều mã hàng (12/2026)

Chủ dự án: "Tôi muốn có chức năng mới gói cấu hình theo tính năng của ứng dụng"; duyệt: 3 gói Core / Kho NPL / Kho TP; thời hạn vĩnh viễn hoặc đến ngày; tính năng chưa mua "hiện để khách biết… click vào vẫn hiện màn hình nhưng ko thao tác đc"; bản Lite không áp dụng; chưa có khách hàng thật; làm luôn gói nhiều mã "có lựa chọn xuất gói theo khách hàng (kèm theo mọi thông tin, dữ liệu thuộc khách hàng đó)". Bổ sung: "Khi mua gói tính năng thì mở toàn bộ tính năng của gói đó, bao gồm cả khai báo định mức, lưới size, npl".

**Gói tính năng** (`Features`, Data):
1. `FeatureLicense` (Format `QLNPL-FEATURE`): số gói (tăng theo máy), máy, danh sách `FeatureGrant(Code, Expires)`; Core bắt buộc. Ký ECDSA bằng khóa nhà cung cấp, chữ ký gắn máy `Token("TINH-NANG", số gói, máy)`, mã hóa cho máy (như gói cấu hình). Lưu bản đã ký trong `app_setting feature_license`, kiểm lại mỗi lần mở (sửa dữ liệu / máy khác → coi như chưa cấp).
2. Hạn dùng: dùng được hết ngày hết hạn; ngày xét = max(hôm nay, ngày lớn nhất đã thấy `feature_seen`) → lùi đồng hồ không gia hạn được. Kho NPL / Kho TP cần Core còn hạn. Gói mới thay gói cũ, không cài gói số nhỏ hơn.
3. Chặn: menu theo tính năng (`Module.Feature`, `NavItem.Feature`); mục khóa mờ + chú thích; màn hình khóa có dòng "KHÓA TÍNH NĂNG", tắt nút (trừ Xuất Excel / PDF, In, Packing list, Cột, Lọc), ô nhập chỉ đọc (trừ ô tìm). Tầng dữ liệu (`Features.Guard` trong `Db.Exec`): không INSERT vào bảng chứng từ của tính năng bị khóa (sửa / xóa không chặn để đóng đơn, xóa đơn… vẫn chạy). `MachineLock.Unlock` (cài gói, phục hồi, nâng cấp) mở cả khóa tính năng.
4. Quyền khai báo theo gói: `MasterData.Locked` = không có Core; `MasterData.NplLocked` = không có Kho NPL (NPL, BOM); `MasterData.Bound` = bản Khách hàng (gói gắn máy, chỉ xem khi dữ liệu sang máy khác, không xóa chứng từ đã xác nhận). Tự khai báo khi có gói tính năng của máy này không làm "chỉ xem"; dữ liệu chép sang máy khác (gói tính năng không hợp lệ) → chỉ xem.
5. Có Kho TP không có Kho NPL: `Fg.Standalone` (nhập theo số lượng đơn như bản Lite). Việc cần làm: chưa cài gói, hết hạn, còn ≤ 15 ngày.
6. Bản Quản trị: thẻ "Gói tính năng" (máy, tính năng, Vĩnh viễn / ngày, tên) → `Features.Export`. Bản Quản trị và Lite không áp dụng gói tính năng.

**Gói nhiều mã hàng** (`ConfigBundle`, Format `QLNPL-BUNDLE`):
1. Một tệp nhiều `ConfigData` (mỗi mã định danh, phiên bản riêng); `SignedConfig.MachineSigs` = chữ ký gắn máy từng mã → `config_install`, `MachineLock` vẫn theo từng mã.
2. Theo khách hàng: mọi mã hàng có BOM (mã chưa có BOM bỏ qua, báo lại), mọi NPL đang dùng của khách (gắn vào mã đầu), địa chỉ / điện thoại (`ConfigData.CustomerAddress/Phone`, chỉ điền khi máy khách chưa có). Không gồm đơn hàng, tồn, chứng từ.
3. Cài: `PreviewBundle` → `ApplyMany` trong một giao dịch (mã nào lỗi → không cài mã nào); `Apply` = `ApplyMany` một mã. `ConfigService.Open` dùng chung cho mọi loại gói (giải mã theo máy + chữ ký + Format).

## 60. Audit mã nguồn + đồng bộ mẫu bảng biểu, báo cáo (12/2026)

Chủ dự án: "Audit toàn diện code, loại bỏ code dư thừa và các hàm chức năng ko dùng đến, sau đó kiểm tra toàn bộ mẫu bảng biểu, báo cáo để đồng bộ form mẫu."
1. **Dọn mã** (bật tạm cảnh báo IDE0005/0051/0052/0059/0060 + dò tham chiếu public toàn giải pháp):
   - Xóa hàm không dùng: `DeliveryService.LeftOf / Scheduled / DocDeliveries / DocDeliveryLabel`, `FgProgress.InStock`, `WarehouseInfoService.ReceiptParties`, các hàm private thừa (`ReportService.Materials`, `FgReportService.CustomerName`), trường `ConfigScreen._prod`, tham số thừa, 10 `using` thừa; hai bộ menu Quản trị / Khách hàng trùng nhau gộp một.
   - Hàm chỉ test gọi (giao diện không dùng) – xóa, test chuyển sang đường thật: `FinishedGoodsService.DeclarePacks` (trùng logic `DeclareRows`), `StockService.IssuedNet`, `MaxSetsSummary.Bottleneck`.
   - Đường xuất "trơn" của `ReportExporter` bỏ: mọi tệp xuất dùng một mẫu.
   - Giữ: các móc kiểm thử giao diện (FilterGrid, MainWindow, `Ui.NextPath`, `Dialog.AutoAnswer`); `StockService.SetInvoice` (số hóa đơn – xem mục chờ quyết). Sửa công cụ `tools/BomScreenCheck` (hỏng từ khi tách màn Chi tiết đơn hàng).
2. **Mẫu xuất file thống nhất** (`Ui.Export` → `Ui.Form` → `ReportExporter`): mọi bảng (báo cáo và danh sách) xuất Excel / PDF đều có đơn vị, bộ phận, ngày lập, tên báo cáo, phạm vi, STT, dòng Cộng (theo ĐVT), chữ ký Người lập – Thủ kho – Kế hoạch – P. TGĐ.
   - Tên báo cáo của bảng danh sách = tiêu đề khung chứa bảng (trước đây "Danh sách"); cột số xuất thành số thật.
   - Bộ phận theo phân hệ đang mở (`Ui.DeptOf`): Kho NPL, Kho thành phẩm, Kế hoạch (đơn hàng, danh mục), Quản trị hệ thống; bản Lite: Kho thành phẩm.
3. **Phiếu PDF đồng bộ** (`PdfForm`): khối đơn vị "TÊN (in hoa) / Địa chỉ: / Điện thoại:" (tiếng Nga Адрес / Телефон); ngày "Ngày dd tháng MM năm yyyy" (tiếng Nga "Дата: dd.MM.yyyy"; trong thân phiếu tiếng Việt dd/MM/yyyy); chân trang dấu máy + "[số phiếu ·] Trang x / y". Trước đây: phiếu NPL ghi "ĐT:", phiếu TP / packing list tiếng Việt ghi ngày kiểu Nga, packing list không có dấu máy, phiếu xuất TP không có chân trang.
4. Mẫu nhập Excel (tải mẫu đơn hàng, NPL, BOM, mã hàng, phiếu nhập, tổng vật tư) giữ dạng bảng trơn – là tệp để điền và nhập lại.

## 61. Cải tiến cho thủ kho (đánh giá dưới góc nhìn thủ kho, 12/2026)

Chủ dự án duyệt: "1. Tem thùng in theo mẫu của KH nên ko in từ ứng dụng được. Thay vào đó ứng dụng cần tạo checklist để bộ phận đóng gói làm theo checklist. 2. Trong phần khai báo tên công ty, có thêm mục Người vận hành. 3. Phiếu nhập phải có ô số hoá đơn… Đây là số hoá đơn của KH. 5. Mở máy là biết việc gì còn giang dở, việc gì cần làm ngay. 6. Ko cần mã QR. 7. Bổ sung phím tắt và có hướng dẫn. 8. Bổ sung xuất phiếu kiểm kê. Hiện tại ko dùng vị trí kệ. 9. Có nhưng chỉ in hoặc xuất khi cần. 10. Chỉ thực hiện khi cần. 11. Phải có. Ngoài ra khi mở lần đầu, cần chọn thư mục lưu dữ liệu… tự động tạo thư mục theo Khách hàng, mã hàng, đơn hàng, phiếu nhập/ phiếu xuất/ báo cáo… mỗi khi tạo báo cáo hoặc xuất file."
1. **Checklist đóng gói** (`FinishedGoodsService.PackChecklist`): mỗi thùng / kiện một dòng (số thùng là nhãn, không cộng), size × số bộ, số chiếc từng chủng loại (= số bộ × SL/bộ), cột tích Đã đóng / Đã dán tem KH, ghi chú; mặc định chỉ thùng chưa đóng. Chữ ký Người lập – Thủ kho – Bên nhận. Không in tem.
2. **Người vận hành** (`CompanyInfo.Operator`): in tên dưới chữ ký "Người lập" ở mọi phiếu / báo cáo (`PdfForm.Signs`, Excel).
3. **Số hóa đơn của khách hàng** ở phiếu nhập (ô tùy chọn; `StockService.SetInvoice` khi lưu nháp; in "Số hóa đơn KH" trên phiếu).
4. **Mở máy = Việc cần làm** (hiện trên menu, F2; bản Lite cũng có): 3 nhóm Cần làm ngay / Đang dở dang / Cần lưu ý, gộp việc NPL (`WorkflowService`) và thành phẩm (`Fg.Progress`: quá hạn, hạn giao ≤ 3 ngày, thùng khai báo chưa đóng, thùng đã đóng chờ xuất).
5. **Phím tắt** (`MainWindow.Shortcuts`, bảng F1, nút "Phím tắt (F1)"): F1, F2, Ctrl+K, Alt+1..9, Ctrl+S, Ctrl+Enter, Ctrl+P, Ctrl+E, F5, Ctrl+L, Esc – bấm nút đầu tiên đang bật của màn hình theo tên.
6. **Phiếu kiểm kê** (`ReportService.CountSheet`): danh sách NPL của khách, cột Số đếm thực tế / Chênh lệch / Ghi chú để trống; tùy chọn in kèm tồn sổ (mặc định đếm độc lập). Không dùng vị trí kệ.
7. **Báo cáo ngày** (`ReportService.Daily`, màn Tổng quan › Báo cáo ngày): phiếu NPL + thành phẩm trong ngày và phiếu NPL nháp còn treo; in / xuất khi cần.
8. **Mục 10 (chênh lệch kiểm kê)**: hiểu là "chỉ làm khi cần" – chưa làm đợt này.
9. **Số lần in** (`doc_print`, `PrintLog`): mỗi lần tạo PDF phiếu NPL / TP / packing list tăng đếm; lần 2 trở đi in "In lần N – bản in lại" (đỏ), ghi nhật ký "In lại phiếu"; danh sách phiếu có cột "Đã in (lần)". In được cả khi dữ liệu chỉ xem.
10. **Thư mục lưu tài liệu** (`CompanyInfo.ExportRoot`): lần đầu mở (sau PIN) hỏi chọn thư mục (hoặc mặc định Tài liệu\GarmentStock). Mọi tệp xuất (`Ui.SaveDoc` / `Ui.DocPath`) tự lưu vào gốc / Khách hàng / Mã hàng / Đơn hàng / loại tài liệu, không hỏi nơi lưu, trùng tên thêm (2); thanh trạng thái có "Mở tệp" / "Mở thư mục". Hiểu "thư mục lưu dữ liệu" là thư mục tài liệu xuất ra; dữ liệu gốc vẫn ẩn và mã hóa theo máy (mục mã hóa dữ liệu). Sao lưu và mã khôi phục vẫn hỏi nơi lưu.

## 62. Đợt tối ưu cốt lõi: tốc độ, ít thao tác, số liệu đúng (bản 2.21, 12/2026)

Chủ dự án: "tập trung vào các chức năng cốt lõi hiện có và hoàn thiện nó… Ko mở rộng quá nhiều chức năng". Không thêm màn hình, báo cáo hay trường dữ liệu mới.

1. **Tốc độ trên dữ liệu 1 năm** (150 đơn, 300 phiếu thành phẩm, công cụ `tools/Perf`):
   - Bộ nhớ đệm bản chụp đơn (`OrderService.LoadSnapshot`), theo khóa (mã bản chụp, thời điểm, độ dài) cho từng kết nối. Bản chụp không bao giờ bị sửa, vì điều chỉnh đơn ghi thêm bản mới. Phục hồi dữ liệu thì xóa bộ nhớ đệm (`OrderService.ClearCache`).
   - Kết quả: LoadSnapshot ×150 giảm từ 365 xuống 23 ms. Fg.Progress giảm từ 1,5 xuống 0,4 giây. Màn Việc cần làm giảm từ 2,8 xuống khoảng 1,35 giây; Tiến độ đóng gói từ 1,9 xuống 0,8 giây; Tổng quan đơn hàng & NPL từ 1,9 xuống 1,1 giây.
   - Màn Việc cần làm hiện 8 việc quan trọng nhất mỗi nhóm (đỏ trước, vàng sau), có nút "Xem tất cả N việc".
2. **Đơn đang làm** (`Opts.WorkingOrder`): chọn đơn ở một màn thì các màn chọn đơn khác mở sẵn đúng đơn đó. Áp dụng cho Nhập / Đóng thùng / Xuất thành phẩm, Cấp phát, Trả – bù, Kiểm tra đáp ứng, Điều chỉnh, Quyết toán, báo cáo theo đơn và Chi tiết đơn hàng.
3. **Xuất thành phẩm theo số thùng**: size ở dòng xuất không bắt buộc, mặc định là "(mọi size)", vì số thùng / kiện là duy nhất trong một đơn. Nếu chọn size thì phần mềm đối chiếu, báo thùng không có size đó. Khai báo thùng vẫn bắt buộc size.
4. **In ngay phiếu vừa lập**: sau khi xác nhận phiếu nhập NPL, phiếu xuất / cấp NPL, phiếu nhập hoặc xuất thành phẩm, thanh trạng thái có nút "In phiếu vừa …". Phiếu xuất thành phẩm có thêm "In phiếu (tiếng Nga)" và "Packing list". Không phải tìm lại phiếu trong danh sách.
5. **Phím tắt theo khung đang nhập**: Ctrl+S / Ctrl+Enter bấm nút của khung (card) đang có con trỏ trước; không có thì mới tìm trên cả màn.
6. **Tính năng bị khóa vẫn xem được**: nút đổi kiểu xem (Theo chủng loại / Đồng bộ / Đóng gói…) không bị khóa.
7. **Kiểm tra số liệu trên dữ liệu lớn** (`PERF_CHECK=1 tools/Perf`). Kết quả 0 sai:
   - Toàn vẹn dữ liệu.
   - Tồn cuối Nhập – xuất – tồn = Tồn hiện tại = sổ kho từng NPL.
   - Đã giao (báo cáo giao hàng) = đã xuất (tiến độ). Tổng xuất theo kỳ = tổng đã xuất.
   - Đã xuất ≤ đã đóng ≤ đã nhập.
   - Lịch giao: tổng đợt = số bộ đơn, đã giao theo đợt = đã xuất.

## 63. Rà soát và làm đẹp giao diện (12/2026)

Chủ dự án chọn "Rà soát và làm đẹp giao diện". Chỉ chỉnh hiển thị, không đổi nghiệp vụ.

1. **Ô chọn ngày**: thay biểu tượng lịch mặc định (vẽ thiếu nét, chỉ hiện "•22") bằng biểu tượng lịch nét mảnh cùng bộ icon menu (`Ui.DateBox`, icon `calendar`). Ô trống có chữ gợi ý dd/mm/yyyy.
2. **Bộ lọc báo cáo**: các ô Khách hàng / Mã NPL / Nhóm NPL… có khoảng cách 12 px, không còn dính sát nhau (`ReportScreen`, `AdminScreens`).
3. **Số âm trong bảng tô đỏ**, ví dụ khả dụng âm hay thiếu, để nhìn là thấy (`FilterGrid`).
4. **Chữ đơn cạnh ô nhập** (số dòng, số thùng…) căn giữa theo chiều cao ô nhập (`Ui.Row`).
5. **Thẻ Tổng quan** rộng 300 px; dòng mô tả xuống 2 dòng. Giá trị dạng chữ ("Sao lưu") dùng cỡ vừa; tooltip ghi đủ tiêu đề và mô tả.
6. **Bỏ chữ thừa**:
   - Ô thực cấp không lặp "chưa nhập" (đã có ghi chú bên cạnh).
   - Gợi ý số hóa đơn rút gọn, không bị cắt.
   - Màn Đóng thùng bỏ dòng "Tồn đồng bộ (bộ):" trống và đổi "in tem" thành "in checklist", theo quyết định không in tem.

## 64. Giao diện mới "Denim & Chalk" – hướng quy trình (12/2026)

Chủ dự án: "nâng cấp toàn bộ giao diện hướng người dùng… chuyên nghiệp, hiện đại, đột phá… theo workflow… tối giản nhưng đầy đủ thông tin, quản lý nhìn là thấy ngay vấn đề". Chỉ đổi giao diện; nghiệp vụ, số liệu, mẫu in giữ nguyên.

1. **Ngôn ngữ thiết kế riêng, lấy cảm hứng từ nghề may**:
   - Mực denim `#14213D` cho chữ và nút chính (chữ trắng).
   - Nền màu phấn may `#F5F4F0`, thẻ trắng viền mảnh `#E7E4DC`.
   - Sợi chỉ teal `#0FB5A3` (màu thương hiệu) chỉ dùng làm điểm nhấn: mục đang chọn, bước quy trình, viền ô đang nhập.
   - Dấu ấn: **đường chỉ may nét đứt** (`Ui.Stitch`) nối các bước quy trình.
   - Chữ: tiêu đề 22 đậm, nhãn nhóm in hoa giãn chữ (`Ui.Overline`).
2. **Khung ứng dụng**:
   - Menu trái nền sáng; mục đang mở có vạch chỉ teal.
   - Chân menu hiện người vận hành và tên đơn vị.
   - Thanh trên: ô tra cứu có biểu tượng, chuông, Phím tắt, Khóa ngay dạng biểu tượng nét mảnh.
   - Đường dẫn không lặp tên khi phân hệ trùng tên mục.
   - Thanh trạng thái có chấm màu theo kết quả.
3. **Dải quy trình** (`Flow`): Nhận NPL → Cấp phát → Nhập thành phẩm → Đóng thùng → Xuất hàng.
   - Hiện dưới tiêu đề 5 màn nghiệp vụ.
   - Bước đang đứng tô mực denim; các bước đã qua nối bằng chỉ teal.
   - Mỗi bước kèm số việc đang chờ: phiếu nháp, thùng chờ đóng, thùng chờ xuất. Không có việc chờ thì hiện số phiếu hôm nay.
   - Bấm một bước để mở màn của bước đó.
   - Bản Lite chỉ có 3 bước thành phẩm; gói tính năng chưa có thì ẩn bước của gói đó.
4. **Menu có số việc chờ** cạnh mục của bước đang ùn việc.
5. **Màn Việc cần làm (bàn làm việc)**:
   - Ngày hôm nay, dải quy trình bản lớn và 4 ô số liệu.
   - Mỗi việc có vạch màu mức độ, nhóm (chữ nhỏ), nội dung, chi tiết và nút xử lý; các việc ngăn bằng đường kẻ mảnh.
6. **Thành phần chung**:
   - Thông báo (`Ui.Banner`) có biểu tượng tròn theo mức độ, nền dịu.
   - Ô số liệu (`Ui.Stat`, `Fg.Stat`) nền trắng, nhãn in hoa, số đậm.
   - Bảng: nền trắng, tiêu đề cột chữ nhỏ màu xám, đường dọc rất nhạt, số âm đỏ.
   - Khung thu gọn nền phấn; màn khóa PIN chuyển màu denim → teal.

## 65. Bố cục từng màn nghiệp vụ: khung phiếu – khu – thanh thao tác (12/2026)

Chủ dự án: "Làm tiếp bố cục từng màn nghiệp vụ". Mọi phiếu nghiệp vụ dùng chung một khung (`Ui.Form`, `Ui.Section`, `Ui.ActionBar`):

1. **Đầu khung**: tên phiếu kèm số phiếu (vd. "Phiếu nhập mới · NK-0004") và nhãn trạng thái: Đang lập / Nháp – chưa ghi sổ / Đóng ngay / Khai báo trước.
2. **Các khu** có nhãn nhóm in hoa, ngăn bằng đường kẻ mảnh:
   - Phiếu nhập NPL: Thông tin phiếu → Danh sách NPL nhập kho.
   - Lập phiếu cấp: Nơi nhận & phạm vi cấp → Số bộ cấp theo size.
   - Phiếu nháp cấp: Thông tin phiếu → NPL cấp – nhập thực cấp. Viền chỉ teal = phiếu đang làm dở.
   - Nhập thành phẩm: Thông tin phiếu → Số lượng nhập theo chủng loại × size.
   - Đóng thùng: Đơn hàng & cách đóng → Bảng đóng theo size. Khung "Xác nhận đã đóng" cũng có thanh thao tác.
   - Xuất thành phẩm: Thông tin phiếu (gồm đợt giao) → Thùng / kiện xuất.
3. **Thanh thao tác ở đáy khung**, nền phấn, tràn hết bề ngang khung:
   - Bên trái là tóm tắt sống: số dòng có số lượng, tổng nhập, "Sẽ đóng N thùng", số thùng / bộ sẽ xuất, hoặc lỗi.
   - Bên phải: nút hủy → nút phụ → nút chính ngoài cùng bên phải.
   - Enter trong ô nhập và Ctrl+S / Ctrl+Enter vẫn bấm đúng nút của khung.

## 66. Tinh gọn menu trái theo trình tự công việc (12/2026)

Chủ dự án: "sidebar quá nhiều tab. Trùng lặp. Tinh gọn lại một cách khoa học hơn". Menu từ 8 phân hệ, 45 mục còn **7 phân hệ, 31 mục**, xếp theo trình tự công việc:

| Phân hệ | Mục hiện |
|---|---|
| Tổng quan | Việc cần làm · Tổng quan đơn hàng & NPL · Báo cáo ngày |
| Đơn hàng | Đơn hàng · Kiểm tra đáp ứng · Điều chỉnh đơn · Quyết toán & đóng đơn |
| Kho NPL | Phiếu nhập · Cấp phát cho tổ · Trả NPL & cấp bổ sung · Cân đối tổ · Kiểm kê & điều chỉnh tồn · Xuất khác & điều chuyển |
| Kho thành phẩm | Tiến độ đóng gói · Nhập thành phẩm · Đóng thùng / kiện · Xuất thành phẩm · Tồn thành phẩm |
| Báo cáo | Tồn hiện tại · Nhập – xuất – tồn · Thẻ kho · Thư viện báo cáo |
| Thiết lập | Khách hàng & nơi nhận · Mã hàng & size · NPL & định mức · Gói cấu hình mã hàng |
| Hệ thống | Sao lưu / Phục hồi · Bảo mật & khóa PIN · Khóa sổ & kiểm tra dữ liệu · Nhật ký thay đổi · Dọn dữ liệu |

1. Gộp "Cấp phát cho tổ" và "Kho NPL" làm một: đều là chứng từ của kho NPL, theo dòng NPL nhận → cấp → trả / bù → cân đối → kiểm kê.
2. **Thư viện báo cáo** (`ReportLibraryScreen`):
   - 23 báo cáo xếp theo nhóm Kho NPL / Tổ – chuyền / Đơn hàng / Thành phẩm / Hệ thống; mỗi báo cáo là một thẻ có mô tả ngắn.
   - Menu chỉ giữ 3 báo cáo dùng hằng ngày.
3. **Màn có thẻ con** (`TabsScreen`) gom các màn cùng chủ đề:
   - Xuất khác & điều chuyển = Xuất khác | Chuyển NPL giữa khách hàng | Điều chuyển NPL dư.
   - Khách hàng & nơi nhận = Khách hàng | Nơi xuất / Nơi nhận | Nhà cung cấp.
   - Mã hàng & size = Mã hàng | Chủng loại | Lưới size.
   - NPL & định mức = Nguyên phụ liệu | BOM & định mức | Định mức một bộ.
   - Mỗi thẻ là màn gốc, giữ nguyên chức năng, quyền và khóa tính năng.
4. **Không mất đường vào màn nào**:
   - Màn cũ là mục ẩn, giữ nguyên tên.
   - Nút liên kết, cảnh báo, tra cứu mở bằng tên (`Go` / `Open`). Nếu màn là một thẻ thì mở màn gom đúng thẻ đó, menu không mọc thêm mục.
5. Bản Lite có 5 phân hệ: Tổng quan · Đơn hàng · Kho thành phẩm · Thiết lập (2 mục gom) · Hệ thống.
6. Chữ hướng dẫn trong phần mềm đổi đường dẫn "Danh mục & định mức ›" → "Thiết lập ›", "Quản trị ›" → "Hệ thống ›".

## 67. Bố cục các màn còn lại + Excel mẫu có Mã / Tên / ĐVT (12/2026)

Chủ dự án: "Làm tiếp bố cục các màn còn lại. File excel mẫu phải bao gồm cả mã NPL và tên NPL Đơn vị tính".

1. **Khung phiếu cho các màn còn lại** (`Ui.Sheet`): đầu khung có nhãn trạng thái; hàng nút cuối khung chuyển xuống thanh thao tác ở đáy khung.
   - Áp dụng: Trả NPL, Cấp bổ sung, Điều chuyển NPL dư, Xuất khác, Kiểm kê, Chuyển NPL giữa khách hàng, Lập đơn hàng, Điều chỉnh đơn (Số bộ mới).
   - Nút lưu của Kiểm kê và Chuyển NPL tách khỏi hàng "Lý do" để nằm ở thanh thao tác.
2. **Mọi file Excel mẫu có NPL đều có Mã NPL, Tên NPL, ĐVT tồn đứng cạnh nhau** (`NplColumns`):
   - Phiếu nhập: Mã NPL | Tên NPL | ĐVT tồn | Số lượng | Đơn vị nhập | Hệ số.
   - BOM: Mã NPL | Tên NPL | ĐVT tồn | Size code | Số lượng | Kích thước | Đơn vị kích thước | Vị trí sử dụng | Hao hụt %.
   - Mã hàng (sheet BOM): Loại BOM | Áp dụng | Mã NPL | Tên NPL | ĐVT tồn | Size code | …
   - Mẫu danh mục NPL và mẫu tổng vật tư đã có sẵn ba cột này.
   - Dòng đã có NPL ghi sẵn tên và ĐVT. Dòng trống có công thức tra từ sheet danh sách NPL: gõ mã là hiện tên và ĐVT; gõ sai mã thì hiện "(không có mã này)".
   - Khi đọc lại, phần mềm lấy theo Mã NPL; Tên và ĐVT chỉ để đối chiếu.
   - File theo mẫu cũ (không có hai cột này) vẫn nhập được. Dán BOM từ Excel nhận cả dạng mới (9 cột) lẫn dạng cũ.

## 68. Cấp phát và nhập thành phẩm linh hoạt theo ô chủng loại × size (bản 2.22.0, 12/2026)

Chủ dự án dùng thử đơn đặt lệch 166 / 167 chiếc giữa chủng loại: không cấp được 500 SP size 128 (= 166 + 167 + 167), không cấp được "100 SP size 92 của 1275 và 166 SP size 128 của 1374" trên một phiếu; số liệu đơn chưa rõ. Chốt (xem `docs/KE_HOACH_CAP_PHAT_LINH_HOAT.md`):
- **Cấp phát nhập theo lưới chủng loại × size (chiếc)** thay cho "tích chủng loại + số bộ theo size". Mỗi ô hiện "còn X" (tích nhiều loại BOM: số còn ít nhất); điền nhanh theo bộ (bộ × SL/bộ), điền phần còn lại tất cả / theo chủng loại / theo size; ô gõ vượt đỏ "vượt +n", khi cấp hỏi lý do + PIN quản lý. Chọn nơi nhận: tự tích loại BOM và tự điền phần còn lại cho các chủng loại nơi đó nhận lần trước.
- **BOM khai theo bộ** (Đóng gói…): dòng "Bộ" theo size, để trống = số bộ đồng bộ của các ô (min chiếc ÷ SL/bộ). Chủng loại thiếu BOM loại bắt buộc: dòng ⚠, không nhập được (không bỏ qua âm thầm).
- **Phiếu nháp sửa được số lượng** (lưới); NPL tính lại, thực cấp để trống (mục 74), dòng NPL thay thế giữ nguyên.
- Lưu trữ không đổi: `issue_qty` (loại BOM × chủng loại / "(Bộ)" × size); `issue_set` = số bộ đồng bộ của phiếu; nhu cầu NPL, sổ cân đối, quyết toán, nguồn nhập thành phẩm như cũ. Cách nhập cũ (`CreateIssueDraft` theo bộ) giữ cho tương thích, cho ra kết quả giống hệt.
- **Phiếu in, màn hình**: khung "Số lượng cấp – chủng loại × size" có cột Tổng, dòng Tổng sản phẩm, dòng bộ; trang chi tiết cắt ghi tổng sản phẩm.
- **Chi tiết đơn**: bảng chủng loại × size (chiếc) có tổng theo size / chủng loại / cả đơn, dòng số bộ đồng bộ, xuất Excel / PDF; **tiến độ theo ô** từng khâu (đã cấp Tổ cắt / Sản xuất / Đóng gói, đã nhập TP, đã xuất; ghi phần đang ở phiếu nháp); bảng theo nơi nhận (đã cấp, đã nộp TP, còn phải nộp). Lập / điều chỉnh đơn: bảng số chiếc theo chủng loại có dòng Tổng sản phẩm; lưới số bộ ghi "Cộng (bộ)".
- **Nhập thành phẩm (bản đầy đủ)** – thay quyết định mục 43 "không được nhập vượt": nộp vượt số NPL đã cấp, hoặc nhập từ nơi chưa nhận NPL của đơn (nguồn khác: làm hộ, gia công), **được với lý do + PIN quản lý**; lý do ghi trên phiếu. Chủng loại / size phải thuộc đơn, số chiếc nguyên.
- Chưa làm (đợt sau): chuyển thành phẩm giữa đơn; tỉ lệ được làm dư theo đơn. Chuyển việc giữa tổ: xem mục 69 (thu hồi việc về kho). Hàng lỗi, khách trả hàng: ngoài phần mềm.

## 69. Kim chỉ nam v2 và thu hồi việc về kho (12/2026)

Chủ dự án chốt: "1. Cho nhập kèm lý do. 2. Có, nhất là việc đã chuyển cho Gia Công nhưng sau thu hồi để chuyền nội bộ sản xuất. Nhớ rằng đây là ứng dụng quản lý KHO. 3. Đúng. 4. Áp dụng linh hoạt. 5. Sử dụng giải pháp hợp lý nhất cho quy trình vận hành trong xưởng may."

- `docs/VAI_TRO_VA_KIM_CHI_NAM.md` thay bằng bản v2 (bối cảnh kho gia công, giá trị cốt lõi, luồng B0–B8, quy tắc R1–R13, ngoại lệ, nguyên tắc làm việc).
- Nhập thành phẩm vượt số NPL đã cấp / từ nguồn khác: giữ như mục 68 (lý do + PIN, nhật ký).
- Hàng lỗi, khách trả hàng: xử lý ngoài phần mềm (bỏ khỏi danh sách "đợt sau" của mục 68).
- **Thu hồi việc về kho** (`IssueService.CreateRecall`, màn Trả NPL & cấp bổ sung › khung "Thu hồi việc về kho"): việc đã cấp chỉ chuyển giữa các nơi bằng thu hồi về kho rồi cấp lại, không chuyển thẳng tổ → tổ.
  - Phiếu `RETURN` của nơi nhận, ghi chú "Thu hồi việc: <lý do>", số sản phẩm thu hồi lưu ở `issue_qty` với **số âm** (không thêm bảng / cột).
  - Nhập: nơi trả, số sản phẩm chưa làm theo ô chủng loại × size (mỗi ô hiện số còn thu hồi được = đã cấp − đã thu hồi − đã nộp thành phẩm), lý do. Loại BOM lấy theo các loại nơi đó đã nhận.
  - NPL điền sẵn = định mức của phần thu hồi, không quá số nơi đó đang giữ; thủ kho sửa "thực trả" ở phiếu nháp.
  - Xác nhận: NPL vào tồn; sổ cân đối của nơi đó giảm đã nhận và giảm nhu cầu (dòng `demand` âm) → trả chưa đủ thì nơi đó còn dư phải trả; số đã cấp của đơn giảm (đơn có lại phần đó để cấp); nguồn nhập thành phẩm của nơi đó giảm.
  - Chặn: vượt số đã cấp cho nơi đó; phần đã nộp thành phẩm; thiếu lý do. Hủy phiếu thu hồi bằng phiếu đảo. Hủy phiếu cấp gốc của nơi đã có phiếu thu hồi → phải hủy phiếu thu hồi trước.
  - Test: `RecallTests` (6 bài), UiSmoke chạy trọn luồng trên giao diện.

## 70. Đợt audit 6 vai trò song song (24/12/2026)

Chủ dự án yêu cầu audit bằng nhiều tác nhân (chạy thử, logic & số liệu, giao diện & thao tác, luồng vận hành, an toàn dữ liệu, báo cáo/BI); sửa lỗi phát hiện, không phình dự án. Mọi bản sửa có test tái hiện (mã cũ không đạt). Thay đổi hành vi người dùng thấy:

- **Chặn hủy phiếu** (`IssueService.ReverseBlocks`, gọi trong `StockService.Reverse`):
  - Hủy phiếu cấp làm số đã cấp của nơi nhận nhỏ hơn số thành phẩm nơi đó đã nộp → phải hủy phiếu nhập thành phẩm trước.
  - Hủy phiếu thu hồi khi phần thu hồi đã cấp lại cho nơi khác → phải hủy phiếu cấp lại trước.
- **Thu hồi việc**: kiểm tra lại khi xác nhận; mỗi ô chỉ thu hồi các loại BOM nơi đó đã nhận; phiếu thu hồi nháp không sửa qua đường sửa phiếu thường; phiếu in "PHIẾU NHẬP KHO (THU HỒI VIỆC)" có khung chủng loại × size; xác nhận xong có nút "Cấp lại cho nơi khác".
- **Phiếu trả / điều chuyển dư**: một mã NPL chỉ một dòng.
- **% đã cấp / đã giao** làm tròn xuống (`Num.PctDone`): còn thiếu thì không bao giờ hiện 100%.
- **Việc cần làm**: đơn quá hạn / còn ≤ 3 ngày mà chưa cấp đủ vào "Cần làm ngay"; không giục đóng đơn khi kho thành phẩm còn dở (xưởng dùng kho TP); vấn đề đỏ của kho TP lên đầu.
- **Nhập thành phẩm**: lý do nhập vượt / nguồn khác hiện ở danh sách và in trên phiếu; nơi đã nộp đủ tự chuyển sang nơi còn phải nộp.
- **Báo cáo**: cột số nguyên xuất Excel là số; Lịch sử giao dịch và Tiến độ cấp có cột ĐVT, không cộng lẫn đơn vị / loại BOM; báo cáo nhập / xuất chỉ có dòng Cộng khi cùng trạng thái; Báo cáo ngày không đếm phiếu đã hủy / phiếu đảo, chuyển NPL giữa khách đếm đúng; ô cảnh báo Tổng quan đếm đúng dòng của báo cáo; Đáp ứng đơn hàng có số thiếu + ĐVT, hạn giao, làm được tối đa (bộ); Giao hàng theo khách có "Trễ hạn (ngày)".
- **An toàn**: màn khóa PIN chặn Tab / hộp thoại phía sau; đếm nhập sai PIN lưu trong dữ liệu; đổi PIN trong một giao dịch; nhập Excel (mã hàng một file, NPL) cả tệp trong một giao dịch; tệp sai / rỗng / .csv báo lỗi tiếng Việt; số "1,234.5" / "1.234,5" đọc theo dấu đứng sau cùng là thập phân, sai nhóm nghìn thì từ chối; tệp khóa hỏng cho mở bằng mã khôi phục; phục hồi xong tự kiểm tra lại; bản sao lưu là một tệp độc lập (không để .tmp-wal/.tmp-shm); **chạy qua đêm tự sao lưu ngày mới** (trước chỉ sao lưu khi mở); nhật ký ghi đúng tên thiết lập.
- **Giao diện**: phiếu thu hồi nháp giữ số "Thực trả" riêng từng phiếu; Ctrl+S ở phiếu cấp không bấm nhầm "Lưu nơi xuất/nhận"; cửa sổ 1024×700 không chồng thanh trên, dải quy trình đủ 5 bước; nút "Điền…" luôn báo kết quả; Nhập TP cột "Cộng (chiếc)" + dòng Tổng sản phẩm.
- **Kiểm thử thêm**: mô phỏng ngẫu nhiên 17 loại thao tác đối chiếu chéo (`ReconcileSimTests`), bấm mọi nút mọi màn, khóa PIN, kịch bản xưởng thật T1–T7 trong UiTrial, AuditRun 142 mục.

## 71. Chốt sau audit: 3 xác nhận + 8 đề xuất (24/12/2026)

Chủ dự án: "1. Đúng 2. Sắp hết chỉ cảnh báo với NPL đang được sử dụng trong BOM của đơn hàng đang active. 3. Đúng. Các đề xuất: 1. Đây là quyết toán theo tổ khi đóng đơn 2. Phải giữ cho phiếu nháp. 3. Đúng 4, 5 6 7 8 làm như đề xuất".

- Giữ: chạy qua đêm tự sao lưu ngày mới; dòng "Tổng sản phẩm" ở Nhập thành phẩm.
- **Sắp hết / Hết hàng** (`ReportService.InUseMaterials`): chỉ cảnh báo NPL có trong BOM (bản chụp) của đơn đang mở – ô Tổng quan, báo cáo Hàng sắp hết, cột Mức tồn ở Tồn hiện tại, Tồn theo nhóm. Mã khác có ngưỡng thì ghi "Bình thường".
- **Quyết toán theo tổ khi đóng đơn**: báo cáo Quyết toán NPL (màn Quyết toán & đóng đơn) thêm cột "Định mức × TP đã nộp" và "Hao hụt thực tế" = đã nhận (kể cả cấp thêm ngoài ĐM) − trả − định mức × thành phẩm nơi đó đã nộp (`IssueService.FinishedGoodsNorm`; BOM theo bộ tính theo số bộ đồng bộ đã nộp); dòng tóm tắt theo nơi nhận kèm %. Nơi không nộp thành phẩm (tổ cắt) để trống.
- **Phiếu nháp giữ hàng** (R2): xác nhận phiếu xuất / cấp / chuyển khách trừ phần phiếu xuất nháp của **đơn khác** (hoặc không theo đơn) **lập trước** nó đang giữ (`StockService.ReservedForOthers` + `DraftHolders`); thiếu thì báo rõ phiếu nào đang giữ. Phiếu nháp cùng đơn không chặn nhau; phiếu lập sau không chặn phiếu lập trước.
- **NPL không đơn mở nào cần**: Tồn hiện tại thêm "Đơn mở còn cần" (Σ nhu cầu − đã cấp của đơn đang mở) và "Thừa / thiếu so với đơn mở" = đáp ứng các đơn đang mở: tồn thực tế − phiếu xuất nháp không theo đơn − phần đơn mở còn phải cấp (+ thừa, − thiếu; để trống khi đơn liên quan chưa đủ dữ liệu – chủ dự án chỉnh: phải có cả thừa và thiếu); Việc cần làm › Cần lưu ý mỗi khách một dòng "n mã NPL tồn vượt nhu cầu các đơn đang mở" → Xem tồn.
- **Đơn thiếu NPL** vào Cần làm ngay khi thiếu NPL khâu Cắt hoặc còn ≤ 7 ngày đến hạn giao (ghi lý do trong tiêu đề).
- **Điều chỉnh đơn**: cảnh báo khi số mới thấp hơn thành phẩm đã nhập (theo chủng loại × size) hoặc số bộ đã khai báo vào thùng / kiện.
- **Thu hồi việc**: NPL đếm được (cuộn, cái…) điền sẵn làm tròn xuống.
- **Việc định kỳ** (Cần lưu ý): chưa khóa sổ tháng trước (khi tháng đó có phát sinh); quá 30 ngày chưa kiểm kê (hoặc chưa kiểm kê lần nào, khi kho có hàng).
- **Một dữ liệu, một cửa sổ** (`InstanceLock`, tệp `dang_mo.lock` trong thư mục dữ liệu): mở cửa sổ thứ hai thì báo "GarmentStock đang mở ở một cửa sổ khác" và không mở dữ liệu.
- Test: `PostAuditTests` (10 bài, viết trước – mã cũ không đạt).

## 72. Audit toàn bộ nghiệp vụ (12/2026)

Chủ dự án: "chạy audit toàn bộ nghiệp vụ… kiểm tra từng màn hình, nút bấm, hiển thị và số liệu… chưa khớp, chưa đúng nghiệp vụ, chưa khoa học, hiển thị chưa ngay ngắn thì fix ngay". Không thêm màn hình / báo cáo / trường; mọi bản sửa có bài kiểm tra tái hiện (mã cũ không đạt). Thay đổi người dùng thấy:

- **Bảng (mọi báo cáo, danh sách)**:
  - Tiêu đề cột chữ căn trái sát mép ô. Trước: căn giữa, cột rộng (Nội dung, Ghi chú, Lý do, BOM áp dụng…) mất tiêu đề vì chữ trôi ra ngoài vùng nhìn.
  - Bảng nhiều cột (> 8): cột Mã hàng / Ngày đặt / Hạn giao (và Khách hàng khi không đứng đầu) giống nhau ở mọi dòng thì ẩn sẵn – tính lại mỗi lần mở (có thêm đơn khác thì hiện lại), bật / tắt ở "Cột ▾" thì giữ theo người dùng; vẫn có trong Excel / PDF. Bảng ≥ 10 cột: cột Nơi nhận / Nơi xuất rộng tối đa 170 px (tên đủ khi rê chuột). Cột "Nội dung" có chú thích khi rê chuột.
- **Tổng quan đơn hàng & NPL** (cửa sổ chi tiết): cột Mã NPL không bị cắt; "Tổ đang dư / thiếu NPL" có cột "Cấp thêm ngoài ĐM" khi tổ có cấp thêm, để Đã nhận − cấp thêm − định mức = Dư (trước 90 − 86,52 mà hiện dư 0,48); dòng mô tả của mỗi mục bên trái xuống 2 dòng.
- **Đầu màn**: câu mô tả dài xuống tối đa 2 dòng, không cắt "…". **Dải quy trình** ở Việc cần làm: mô tả bước gọn ("Khách giao NPL vào kho", "Cấp NPL cho tổ, chuyền", "Hàng may xong vào kho", "Đóng theo size") – đủ 5 bước trong khung ở 1366 px (trước "Xuất hàng" bị cắt khi máy trống).
- **Quyết toán & đóng đơn**: cột "Tên NPL" chuyển xuống cuối để Số dư, Kết luận, Định mức × TP đã nộp, Hao hụt thực tế thấy ngay ở 1366 px; còn dòng "Chưa cấp" thì thông báo vàng (trước dấu ✓ xanh). Phiếu / Excel: hao hụt thực tế âm (thành phẩm nộp nhiều hơn NPL nhận theo định mức) ghi riêng dòng "Dùng ít hơn định mức … xem lại định mức / số nhận", không lẫn vào dòng hao hụt.
- **Hao hụt vượt định mức**: cột "Loại BOM" ghi khâu của phiếu cấp gốc (Tổ cắt / Sản xuất / Đóng gói); trước luôn ghi "Theo nơi nhận".
- **% không làm tròn lên 100 khi còn thiếu** (cùng nguyên tắc mục 70): Việc cần làm › Hạn giao (1.999 / 2.000 chiếc trước thành "100%" và không nhắc), "cắt được / đồng bộ …%", cột "Đáp ứng %" của Số bộ tối đa, câu "Có thể sản xuất tối đa …".
- **Số viết kiểu Việt Nam** trong câu tóm tắt Số bộ tối đa ("1.000 / 1.500 bộ (66,6%)"), dung lượng dữ liệu, KB bản sao lưu – trước theo cài đặt máy ("1,000", "66.7").
- **Báo cáo ngày**: phiếu xuất / cấp nháp chưa nhập thực cấp ghi số đề xuất đang giữ ở cột Nội dung (trước để trống).
- **Kho thành phẩm**: size có thành phẩm nhập từ nguồn khác (mục 68) đóng thùng / xuất được dù kho NPL chưa cấp size đó (trước hàng kẹt trong kho: "chưa được cấp NPL"). Tiến độ đóng gói: "3/4 thùng đã đóng" thay cho "3/4 số".
- **Bản Lite**: Việc cần làm, Báo cáo ngày, Điều chỉnh đơn, thư mục lưu tài liệu, Nhật ký, Dọn dữ liệu không nhắc NPL / BOM / phiếu cấp.
- Kiểm thử thêm: `FullAuditTests` (8 bài); UiSmoke kiểm tiêu đề cột căn trái và mô tả đầu màn không bị cắt ở mọi màn, bản Lite không có chữ "NPL", cột Tồn chưa đóng thấy ngay; UiTrial kiểm dải quy trình máy trống và cột kết quả quyết toán ở 1366 px. `QLNPL_SMOKE_WALK_ONLY=1` chạy nhanh chỉ lượt mở mọi màn (cổng phát hành vẫn chạy đủ).

## 73. Chốt 5 đề xuất sau audit toàn bộ (25/12/2026)

Chủ dự án: "Duyệt tất cả". Mỗi việc có bài kiểm tra tái hiện (`AfterFullAuditTests`, mã cũ không đạt):

1. **Xuất khác › Trả khách hàng**: để trống Nơi nhận nghĩa là nơi nhận là **khách hàng của phiếu** – ô chọn ghi "Khách hàng của phiếu (<mã khách>)" thay cho "(chưa chọn)"; danh sách phiếu, thẻ kho, lịch sử giao dịch ghi tên khách ở cột Nơi nhận; phiếu in ghi tên + địa chỉ / ĐT của khách. Chọn một nơi nhận cụ thể thì theo nơi đã chọn. Loại xuất khác (trả NCC, thanh lý, xuất mẫu, khác) không đổi.
2. **Kiểm tra đáp ứng / Cảnh báo thiếu NPL**: cột "Tồn khả dụng" đứng ngay sau Cân đối và Trạng thái (Trạng thái giữ liền Cân đối vì là kết luận của Cân đối) – thấy ở 1366 px không cần kéo ngang. Các cột cấu thành (đã cấp, cấp thêm, xuất khác, tồn thực tế, giữ) giữ thứ tự cũ phía sau. Cập nhật thứ tự đã chốt ở mục 40.
3. **Giao hàng theo khách**: bỏ cột "Lần giao gần nhất" (trùng với đợt cuối trong "Các đợt giao"); "Đợt kế tiếp (lịch giao)" đứng ngay sau Tình trạng ("Quá hạn đợt" đọc liền đợt nào); "Các đợt giao" (lịch sử dài) để cuối.
4. **Tiến độ đóng gói**: đơn mới nhập chiếc lẻ chưa ghép đủ bộ (vd. có áo, chưa có quần) vẫn hiện, kèm cảnh báo "Lệch đồng bộ: size … chờ …" – trước bị ẩn vì đã nhập (đồng bộ) = 0.
5. **Kiểm thử chập chờn**:
   - `MachineBindingTests` / `FeatureBundleTests` dò chữ "VAI" / "CORE" trần trong gói đã mã hóa; phần mã hóa viết base64 nên tự chứa 3–4 chữ đó một cách ngẫu nhiên (đo: 9/400 gói có "VAI"). Nay dò mã có dấu nháy (`"VAI"`) và tên tiếng Việt – không thể xuất hiện trong base64. Phần mềm không có lỗi.
   - Công cụ chụp màn (UiSmoke, UiTrial, BomScreenCheck, IssueDemo): ảnh chụp giải phóng ngay sau khi lưu (`using`), không để bộ dọn rác giải phóng bộ nhớ Skia trên luồng khác trong lúc đang vẽ – nghi là nguyên nhân văng mã 139 khi chạy không màn hình. Cổng phát hành vẫn tự chạy lại 1 lần nếu văng.

## 74. Phiếu cấp nháp: thực cấp để trống, chỉ NPL của BOM phiếu; tách Phiếu cắt NPL (25/12/2026)

Chủ dự án: "Trong phiếu nháp của cấp phát NPL cho tổ thì thực cấp để trống. Chỉ hiện NPL theo BOM của phiếu đó. Phiếu cắt NPL thì chỉ hiện NPL phải cắt. Và tách hẳn loại NPL phải cắt này sang 1 trang riêng, ko gộp chung với trang của NPL ko cần cắt." Chốt thêm: NPL phải cắt = dòng BOM có **cắt dài**; NPL không cắt in trang riêng **Phiếu cấp NPL theo định mức**. Tên hai trang theo chủ dự án: "Phiếu cấp NPL theo định mức" và "Phiếu Cắt NPL" (trước gọi "Phiếu cấp theo vị trí" / "Phiếu cắt NPL").

- **Lập phiếu nháp** (và sửa số lượng phiếu nháp): thực cấp **để trống** – kho nhập số cấp thật; nút "Thực cấp = đề xuất" vẫn có để điền nhanh. Xác nhận khi còn dòng trống thì báo "Kho chưa nhập thực cấp cho: …" (nhập 0 nếu không cấp). Phiếu in nháp để trống cột Thực cấp để ghi tay. **Cấp ngay** không đổi (lập + thực cấp = đề xuất + xác nhận một bước).
- **Dòng NPL của phiếu** = NPL theo BOM của các loại BOM trên phiếu. NPL nơi nhận đang thiếu từ phiếu trước chỉ được kéo vào để cấp bù khi NPL đó thuộc BOM của phiếu (trước: kéo mọi NPL đang thiếu, vd. phiếu BOM Sản xuất có cả vải của BOM Tổ cắt). Phiếu để trống số lượng (chỉ cấp bù) giữ nguyên.
- **Phiếu in**: trang 1 phiếu xuất kho (mọi NPL của phiếu) · trang **Phiếu Cắt NPL** (chỉ dòng BOM có cắt dài: vị trí, cắt dài, SL / SP, SL cần cắt, size) · trang **Phiếu cấp NPL theo định mức** (NPL không cắt: vị trí, SL / SP, SL cần cấp, size). Trang không có dòng nào thì không in. Màn cấp phát hiện hai khung tương ứng.
- Kiểm thử: `DraftIssuePrintTests` (2 bài, mã cũ không đạt); UiTrial kiểm phiếu nháp nhà cắt để trống thực cấp.

## 75. File mẫu nhập đơn dạng dọc – mỗi size một dòng (25/12/2026)

Chủ dự án: "File mẫu đang dàn size hàng ngang, và dán tất cả size trong lưới size dù một số size sẽ ko có trong đơn. Việc này khiến cho khai báo đơn hàng trở nên phức tạp hơn." Duyệt phương án dạng dọc.

- **File mẫu** (mỗi mã hàng một sheet, B1 = mã hàng): tiêu đề dòng 3 `Số đơn | Ngày đặt | Ngày giao | Size | Số bộ | <mã chủng loại> (chiếc)…`. Mỗi size của đơn một dòng; **chỉ ghi size có trong đơn**. Ô Size có danh sách thả xuống = size của lưới (danh sách nằm ở sheet Hướng dẫn, cột C trở đi, mỗi mã hàng một cột), ô định dạng chữ để "110/56" không thành ngày.
- **Cột chủng loại (chiếc)**: để trống = số bộ × SL / bộ; ghi số khi chủng loại đó đặt số chiếc riêng (bằng số bộ × SL / bộ thì không lưu riêng – như cũ). Thay cho cách cũ "thêm dòng cùng Số đơn, ghi mã chủng loại".
- Số đơn ghi ở mọi dòng của đơn; Ngày đặt / Ngày giao ghi ở một dòng bất kỳ của đơn.
- **Kiểm tra** (báo sheet / dòng / cột, có lỗi thì không tạo đơn nào): thiếu Số đơn, thiếu Size, size không có trong lưới (liệt kê size của lưới), một đơn hai dòng cùng size, số không nguyên ≥ 0, ngày sai, cột lạ (không phải cột chủng loại của mã hàng), số đơn đã có / trùng giữa các sheet, đơn không có số lượng.
- **File kiểu cũ** (size dàn ngang) vẫn đọc được – nhận biết theo có cột "Size" hay không.
- Kiểm thử: `OrderExcelTests` – 3 bài dạng dọc (mã cũ không đạt), 3 bài file kiểu cũ giữ nguyên.

## 76. Đơn giản hoá thao tác – Đợt 1 theo báo cáo thủ kho vận hành đơn A–Z (26/12/2026)

Chủ dự án: "Đơn giản hoá mọi thao tác, logic, tư duy vận hành hệ thống cho người sử dụng" – duyệt thực hiện các đề xuất của báo cáo dùng thử. Đợt 1 (mỗi việc có kiểm tra, mã cũ không đạt – `UxRound1Tests`):

- **BUG-01**: phiếu cấp lẻ chủng loại theo ô (không có dòng bộ) không còn ghi "chỉ cấp bù phần thiếu"; nhãn này chỉ cho phiếu thật sự không có số lượng (cấp bù).
- **UX-01 – thiếu khi tính chung các đơn đang mở**: tồn thực tế − phiếu xuất nháp không theo đơn − Σ phần các đơn mở còn phải cấp < 0 thì báo, dù từng đơn tự "đủ" (R2 giữ nguyên – chỉ thêm cảnh báo). Hiện ở Kiểm tra đáp ứng (banner "ĐỦ cho đơn này nhưng THIẾU KHI TÍNH CHUNG…: VAI thiếu 30 m (cùng cần với DH1)"), chặng Đáp ứng của đơn (vàng), Việc cần làm (nhóm "Thiếu khi tính chung các đơn mở", phần đã báo ở việc thiếu của từng đơn không báo lại). Số liệu cùng cột "Thừa / thiếu so với đơn mở" của Tồn hiện tại (mục 71).
- **UX-03 / UX-04 – nơi nhận khai theo Khâu**: ô "Loại: Nơi xuất và nơi nhận / Chỉ là nơi xuất / Chỉ là nơi nhận" thay bằng **Khâu**: Tổ cắt · May (chuyền / tổ may) · Hoàn thiện – đóng gói · Gia công (xưởng ngoài) · Kho · Nhà cung cấp / bên giao · Khác. Loại nơi tự suy ra (nhà cung cấp = chỉ là nơi xuất, còn lại = xuất và nhận). Khâu quyết định loại BOM tích sẵn ở **lần cấp đầu** (Cắt → BOM Tổ cắt; May, Gia công → BOM Sản xuất; Hoàn thiện → BOM Đóng gói); từ lần sau theo hồ sơ lần cấp trước (mục 11). Lưu `app_setting place_stage:{id}` (không đổi cấu trúc dữ liệu). **Máy trống** (chưa có nơi nào): mở Nơi xuất / Nơi nhận hoặc Phiếu nhập là tự có "KHO – Kho NPL" làm nơi nhận của phiếu nhập và nơi xuất của phiếu xuất. Dữ liệu đã có nơi thì không tự tạo gì. Bản Lite không có khâu, không tự tạo kho.
- **UX-17 – Trả NPL & cấp bổ sung tách 3 thẻ**: Trả NPL về kho · Cấp bổ sung · Thu hồi việc – mỗi lần một biểu mẫu. Ô nơi nhận mặc định là nơi **đang dư** (Trả) / **đang thiếu** (Cấp bổ sung) / **còn việc thu hồi được** (Thu hồi); không có thì để trống (trước: cả ba mặc định mục đầu danh sách, dễ ghi nhầm tổ). Mở từ Việc cần làm "Bù phần thiếu" thì vào thẳng thẻ Cấp bổ sung.
- **UX-18 – đóng thùng**: ô "Bộ / thùng cho mọi size" ở đầu bảng (ô từng size vẫn sửa). Chưa nhớ quy cách của size thì gợi ý từ BOM đóng gói theo bộ: NPL thùng carton (ĐVT thùng / kiện hoặc tên có "thùng" / "carton") định mức 0,1 / bộ → 10 bộ / thùng (chỉ khi chia ra số nguyên).
- **UX-10 – file mẫu phiếu nhập**: không điền sẵn đơn vị nhập phụ (kg) và hệ số; tiêu đề cột ghi "Số lượng (theo ĐVT tồn; nhập theo đơn vị khác thì ghi ở cột E)". Ghi "kg" ở cột E thì quy đổi theo hệ số đã khai cho NPL (như cũ). Trước: gõ 40 (ý là m) thành 40 kg × 3,03 = 121 m.
- **UX-19**: danh sách phiếu nhập / xuất thành phẩm chọn sẵn phiếu mới nhất – vừa xuất xong bấm In / Packing list ngay.
- **UX-15**: nơi nhận đang có phiếu cấp nháp → khung "Lập phiếu cấp" không hiện lưới điền sẵn cho chính nơi đó mà nhắc "đang có phiếu nháp PX-… – xác nhận hoặc hủy trước" (nút mở phiếu nháp). Tiêu đề phiếu nháp ghi "· BOM Tổ cắt" (trước lặp "Tổ cắt · Tổ cắt").
- **Hiển thị**: lưới số bộ theo size chữ > 8 size xuống dòng mỗi 8 size, bỏ dòng "Cộng" trùng dòng số bộ (BUG-02, UX-12 một phần); nút chặng "Nhập phần thiếu" không cắt chữ (BUG-03); bảng phân rã chi tiết đơn xếp size theo lưới (BUG-05); chân menu trái đổi tên người vận hành / đơn vị ngay khi lưu (BUG-06); cấp chỉ BOM theo bộ (Đóng gói) ghi "220 bộ (đóng gói theo bộ)", không ghi "0 chủng loại · 0 sản phẩm", lưới không có dòng "Tổng sản phẩm 0" (BUG-07).

## 77. Đơn giản hoá thao tác – Đợt 2 (26/12/2026)

Tiếp mục 76 (kiểm tra: `UxRound2Tests`, mã cũ không đạt):

- **UX-02 – size thiếu định mức NPL theo size**: NPL khai theo size cụ thể (không có dòng `*`) mà không có dòng cho một size của đơn → vẫn tính 0 (mục 17 giữ nguyên, không chặn) nhưng **cảnh báo vàng** ở Lập đơn / Điều chỉnh đơn (ngay khi gõ số bộ size đó), Kiểm tra đáp ứng và Cấp phát: "size XS: TN-THUN, TN-MAC chưa có định mức trong BOM – tính 0 ở size đó…". Ghi **0 tường minh** trong BOM cho size không dùng thì hết cảnh báo (`DemandResult.Gaps`, `OrderService.GapsBySize`). Thay cho việc âm thầm tính 0 (R8).
- **UX-14 – "NPL sẽ cấp" trước khi bấm Cấp ngay**: dưới lưới cấp phát có bảng mã · nhu cầu · dư / thiếu phiếu cũ · đề xuất · tồn khả dụng · đủ / thiếu, cập nhật khi gõ ô (cùng cách tính phiếu nháp – `IssueService.PreviewCells`). Dòng thiếu tồn báo trước "Cấp ngay sẽ giữ phiếu nháp".
- **UX-11 – phiếu nhập**: mỗi dòng có cột "Đơn mở còn cần → sau phiếu" (cùng số cột "Thừa / thiếu so với đơn mở" của Tồn hiện tại, cộng số đang nhập; âm tô đỏ). Nút "Điền phần các đơn mở đang thiếu".
- **UX-12**: màn Đơn hàng – khung Lập đơn lên trước danh sách (cùng mục 76: lưới > 8 size xuống dòng, bỏ dòng Cộng trùng).
- **UX-16 – cấp tròn**: xác nhận phiếu cấp có thực cấp > đề xuất thì hỏi một lần: phần vượt là **DƯ** (tổ trả lại, như cũ) hay **HAO HỤT cho phép** (sổ cân đối ghi vào hao hụt của nơi nhận – không nhắc trả, quyết toán tính hao hụt). Quyết toán: NPL đếm được lẻ dưới 1 đơn vị ghi "(lẻ do cấp nguyên cuộn)" thay cho % (trước: 0,6 cuộn = "150%").
- **UX-20 + BUG-04 – phiếu in gọn**: chân chữ ký theo loại phiếu (thay mục 57): phiếu xuất NPL (cấp phát, cấp bổ sung, xuất khác) **Thủ kho · Bên nhận**; phiếu nhập / trả / thu hồi / điều chỉnh **Bên giao · Thủ kho**; phiếu xuất thành phẩm **Thủ kho · Kế hoạch · Bên nhận**; trang kèm (Phiếu Cắt, Phiếu cấp theo định mức, packing list) **Thủ kho · Bên nhận**; báo cáo giữ 4 chữ ký. Tên người vận hành in dưới Thủ kho (hoặc Người lập nếu có). Trang 1 phiếu cấp luôn khổ dọc và khung chữ ký không bị tách – hết trang chỉ có chữ ký.
- **UX-24 – kiểm kê**: "Nạp toàn bộ NPL" để ô Thực đếm **trống**; dòng trống = chưa đếm, không vào phiếu, không điều chỉnh (lưu phiếu báo số dòng để trống). Nút "Nhập số đếm từ Excel…" đọc chính file Phiếu kiểm kê đã xuất (cột "Số đếm thực tế").
- **UX-09 – file mẫu BOM**: ô Mã NPL, Size code (gồm `*`), Đơn vị kích thước có danh sách chọn (vẫn gõ được giá trị khác như "S;M"); lưới size chữ: hướng dẫn và thông báo lỗi không nhắc vóc / chiều cao, lỗi size liệt kê size của lưới.

## 78. Đơn giản hoá thao tác – Đợt 3 (phần đã làm, 26/12/2026)

Kiểm tra: `UxRound3Tests` (mã cũ không đạt) và UiSmoke (một nút lưu ở Điều chỉnh đơn).

- **UX-01 đầy đủ – phân bổ theo hạn giao**: cảnh báo "thiếu khi tính chung" (mục 76) ghi thêm kết quả khi **ưu tiên đơn hạn giao sớm** (cùng hạn: đơn lập trước; chưa có hạn: xếp cuối): "ưu tiên theo hạn giao: đơn này ĐỦ" hoặc "… THIẾU 30". Không đổi R2, chỉ thêm thông tin để thủ kho quyết.
- **UX-06**: thẻ "Mã hàng & size" xếp **Lưới size · Mã hàng · Chủng loại** (thứ tự phải làm); chỉ có một lưới thì ô Lưới size chọn sẵn; lưu mã hàng có nút "Khai báo chủng loại ›"; kiểu lưới mặc định theo lưới khai gần nhất (máy chưa có lưới: Size chữ).
- **UX-13 – Chi tiết đơn**: bỏ bảng "Phân rã theo chủng loại và size" (trùng bảng chủng loại × size); bỏ nút Kiểm tra đáp ứng / Cấp phát ở hàng nút (chặng đang cần làm tự có nút); 7 chặng xếp **Đơn hàng → Nhập kho → Đáp ứng → Cấp phát → Cân đối → Quyết toán → Đóng đơn**.
- **UX-25 – NPL**: danh sách NPL lên đầu màn; file mẫu NPL thêm cột Nhóm, Màu, Quy cách, Mã nhà cung cấp, Tồn tối thiểu, Tồn tối đa, Vị trí kho (để trống cả 7 ô = giữ thông tin đang có); cột "Ghi chú / quy cách" đổi thành "Ghi chú" (quy cách có cột riêng).
- **UX-28 – Điều chỉnh đơn**: một ô Lý do, một nút "Lưu điều chỉnh" lưu cả ngày đặt / hạn giao và số lượng (một giao dịch).
- **UX-22 (một phần)**: "Dư / thiếu phiếu cũ" → "Tổ đang dư / thiếu" (màn) và "Nơi nhận đang dư (+) / thiếu (−)" (phiếu in); "Tạo phiếu xuất" (Kiểm tra đáp ứng) → "Lập phiếu cấp cho đơn"; báo cáo "Cân đối cấp phát" → "Sổ dư thiếu theo phiếu cấp" (khỏi nhầm với Cân đối tổ).
- **UX-23 (một phần)**: HUONG_DAN có phần "Hành trình một đơn hàng" B0–B8 ở đầu; sửa đánh số trùng (7b, 8b); mục cấp phát tả đúng lưới chủng loại × size hiện tại.
- Bảng không có tiêu đề xuất Excel được (sheet "Bang") – lỗi lượt bấm thử mọi nút tìm ra ở bảng "NPL sẽ cấp" mới.

**Chủ dự án chốt (26/12/2026): GIỮ NGUYÊN, không làm 3 việc dưới đây** – BOM giữ cách khai theo loại BOM / phạm vi / chủng loại (mục 19, 26), định mức theo size mỗi size một dòng, thuật ngữ giữ như hiện tại (chỉ các đổi tên nhỏ ở trên):
- UX-07: một bảng BOM cho cả mã hàng (cột Khâu | Áp dụng), bỏ bước Tạo BOM / Phạm vi.
- UX-08: định mức theo size trong một dòng ("S:70; M:74…") hoặc nút "Tách theo size"; Định mức một bộ chỉ hiện size đang dùng.
- UX-22 đầy đủ: từ điển thuật ngữ tiếng xưởng cho mọi màn và phiếu ("Khâu" thay "Loại BOM", "Theo định mức" thay "Đề xuất"…).

## 79. Theo cách xưởng vận hành (26/12/2026)

Chủ dự án trả lời: lập phiếu nháp, soạn hàng, nhập thực cấp, xác nhận mới trừ tồn; nhà cắt nhận nguyên cây; không theo dõi vị trí qua kho; cần báo cáo số liệu; khách chỉ cần bảng đã nhận – dùng hết – còn lại, lập theo một hoặc nhiều đơn; xong đơn nhà cắt phải trả về kho và quyết toán như sản xuất.

- **Lập phiếu nháp** là nút chính của Cấp phát; "Cấp ngay" là nút phụ.
- Thực cấp vượt đề xuất luôn là **dư** của nơi nhận (thay lựa chọn dư / hao hụt lúc xác nhận ở UX-16). Phần không trả được: **Duyệt hao hụt** với lý do + PIN, hủy duyệt được khi đơn còn mở. *(đề xuất của Claude, chờ chủ dự án xác nhận)*
- Phiếu nhập có ô không bắt buộc "Nhập cho đơn"; **Bảng NPL cho khách hàng** có cột "từ hàng nhập chung" cho phần không gắn đơn. *(đề xuất của Claude, chờ xác nhận)*
- **Báo cáo theo tổ**: số lượng của nhà cắt = số đã giao cắt (phần mềm không ghi nhận số cắt xong).

## 80. Tổ chức lại toàn bộ (26/12/2026)

Chủ dự án yêu cầu refactor toàn diện: số liệu đúng, nghiệp vụ đơn giản và khép kín, giao diện gọn.

- **Số liệu** (`SubstituteReturnTests`, mã cũ không đạt): trả / thu hồi / điều chuyển theo đúng mã thực giữ khi đã cấp NPL thay thế; không hủy phiếu cấp khi nơi nhận đã trả lại NPL đó. `ReconcileSimTests` đối chiếu bằng phép tính độc lập; chạy rộng bằng `SIM_SEEDS`, `SIM_STEPS`, `SIM_FROM`.
- **Một cách tính**: xem trước "NPL sẽ cấp" và lập phiếu cùng dùng `IssueService.PlanLines`; dư / thiếu ở Cân đối tổ và Quyết toán cùng dùng `PlaceBalance`; định dạng số chỉ ở `AuditLog.N`. API cấp phát theo số bộ (chỉ kiểm thử dùng) đã bỏ khỏi phần mềm, kịch bản kiểm thử gọi qua `tests/shared/IssueBySets.cs`.
- **Menu**: "Dư – thiếu của tổ" gom Cân đối tổ, Trả NPL về kho, Cấp bổ sung, Thu hồi việc, Điều chuyển NPL dư; Tổng quan đơn hàng & NPL mở từ Việc cần làm.
- **Quyết toán**: xếp theo thứ tự việc, nút Đóng đơn ở đầu màn.
- **Mã nguồn**: `Screens/` chia theo phân hệ, mỗi màn một tệp; `QuanLyNPL.Data/` chia theo nghiệp vụ, `IssueService` và `FinishedGoodsService` tách nhiều tệp.

## 81. Mẫu phiếu nhập / xuất (26/12/2026)

Chủ dự án: "Thông tin trên phiếu chưa khoa học và hợp lý." Đã duyệt mẫu mới và ba đề xuất. Kiểm tra: `VoucherFormTests`, UiSmoke.

- **Một khung cho mọi phiếu** (`PdfForm`): ô số phiếu góc phải · tên phiếu + dòng mục đích · khối ai giao / ai nhận · bảng số · chữ ký. Mục không có nội dung thì không in; địa chỉ, điện thoại chỉ in khi đã khai báo (bỏ dòng chấm).
- **Phiếu nhập NPL**: Theo chứng từ · Thực nhận · Lệch · Ghi chú. "Theo chứng từ" tự bằng thực nhận, chỉ sửa khi lệch; tồn kho chỉ tính theo thực nhận. Phiếu cũ chưa có số chứng từ thì không in hai cột này. Cột dữ liệu `doc_qty`, `line_note` đã có sẵn, không đổi cấu trúc.
- **Phiếu cấp NPL** (thay mục 74): bỏ trang "Phiếu cấp NPL theo định mức"; định mức / SP có cột riêng, vị trí và chủng loại / size dùng ghi dưới tên NPL. Trang **Phiếu cắt** chỉ có khi NPL phải cắt dài: số đoạn từng size, tổng đoạn, tổng mét, ô Đã cắt. Có trang cắt thì cả phiếu khổ ngang để in một lượt (giữ mục 79).
- **Phiếu thành phẩm**: nhập có bảng chủng loại × size và tiến độ của đơn; xuất có thùng theo size và đối chiếu với đơn. Số "trước" tính theo các phiếu lập trước phiếu đang in, nên in lại phiếu cũ vẫn ra số lúc lập. Bản tiếng Nga cùng mẫu.
- Chữ ký: "Người giao" / "Người nhận" thay "Bên giao" / "Bên nhận".

## 82. Kiểm tra đáp ứng nhiều đơn, chọn đơn cần sản xuất (26/12/2026)

Chủ dự án: "Có những đơn đang mở nhưng chưa sản xuất thì mình có thể loại bỏ nó bằng cách kích chọn những đơn đang mở và đang cần cho sản xuất để tính đáp ứng." Đã duyệt mẫu. Kiểm tra: `PlanCheckTests`, UiSmoke. Bổ sung cho mục 76, 77, 78.

- Màn Kiểm tra đáp ứng có hai chế độ: **Một đơn** (như cũ) và **Nhiều đơn của khách** (tích đơn; bảng mã NPL × đơn, xếp theo hạn giao; xuất Excel / PDF).
- Lựa chọn lưu theo đơn (`order.plan_off`, mặc định 0 = có tính). Đơn mới luôn được tính. Lập hoặc xác nhận phiếu cấp cho đơn đã bỏ tích thì đơn tự được tính lại. Không đổi trạng thái đơn, không đụng tồn kho; có ghi nhật ký.
- Tồn dùng được = tồn thực tế − phiếu xuất nháp không theo đơn − NPL đơn không tính đang giữ (giữ kho, phiếu cấp nháp).
- Chia cho từng đơn: phần đơn đã giữ thuộc về đơn đó, còn lại theo hạn giao. Tổng thiếu các đơn = thiếu chung.
- Dùng chung (`ReportService.OpenPlan`, `PlanFree`): cảnh báo thiếu khi tính chung, Tổng quan theo mã NPL, Tồn hiện tại, Phiếu nhập; nơi nào cũng ghi đơn không tính.
- **Không** áp dụng cho nhắc "Tồn kho không đơn nào cần": vẫn tính mọi đơn mở, để không nhắc trả khách NPL của đơn sắp làm. Cảnh báo thiếu của riêng từng đơn giữ nguyên.

## 83. Nhập phiếu bằng điện thoại (27/12/2026)

Chủ dự án: "Thủ kho dùng điện thoại hoặc ipad nhập số liệu. Số liệu lưu dạng chờ. Khi cùng mạng với máy tính sẽ tự đồng bộ." Đã duyệt mẫu. Kiểm tra: `PhoneTests`, UiSmoke, `tools/PhoneRig/thu_app.js`, `thu_apk.js`.

- **Phạm vi đợt 1**: Nhập NPL, Thực cấp (theo phiếu nháp lập trên máy tính), Nhập thành phẩm, Kiểm kê NPL. Đóng thùng, xuất thành phẩm, in, BOM, đơn hàng vẫn làm trên máy tính. Chỉ bản Khách hàng.
- **Phiếu điện thoại không đụng tồn kho**. Về máy tính nằm ở "Phiếu từ điện thoại"; bấm Xác nhận mới thành phiếu kho, qua đúng các dịch vụ và quy tắc chặn như nhập tay (thành phẩm vượt NPL đã cấp vẫn cần lý do + PIN).
- **Không trùng**: mỗi phiếu một mã riêng, gửi lại bao nhiêu lần cũng là một phiếu. Máy tính đã sửa số hoặc đã xử lý thì bản sửa trên điện thoại không đè lên.
- **Kiểm kê**: phiếu nhập / xuất ghi sau lúc đếm được cộng trừ vào số chốt; giờ đếm tính theo từng dòng, có hiệu chỉnh đồng hồ điện thoại lệch.
- **Ngày chứng từ** mặc định là ngày nhập trên điện thoại.
- **An toàn**: ghép bằng mã QR dùng một lần, hết hạn 10 phút; mỗi điện thoại một khóa riêng, gói tin mã hóa AES-256-GCM; chỉ nhận trong mạng nội bộ; không gửi số tồn kho xuống điện thoại; ngắt máy nào thì máy đó bị từ chối. Không qua Internet. Chưa ghép điện thoại thì phần mềm không mở cổng mạng.
- **Giới hạn**: phần mềm trên máy tính phải đang mở; phiếu chưa gửi chỉ có trên điện thoại (gỡ app hoặc mất máy là mất phiếu chưa gửi).
- Giao diện viết một lần (`mobile/www`), vỏ Android ở `mobile/android`. iPhone / iPad: cần tài khoản Apple Developer và máy Mac, chưa làm.

## 84. Sửa BOM phải có tác dụng (02/01/2027)

Chủ dự án: "khi điều chỉnh BOM thì hệ thống ko áp dụng số liệu của BOM mới mà vẫn sử dụng BOM phiên bản cũ." Kiểm tra: `BomApplyTests`, UiSmoke (`KeyboardAndBom`).

- Nguyên nhân 1 (lỗi): đơn ghi lùi ngày đặt lấy phiên bản BOM có trước ngày đó. Nay đơn mới luôn lấy phiên bản mới nhất. Thay quy tắc ở dòng 2 bảng đầu tài liệu.
- Nguyên nhân 2 (quy tắc cũ, không ai báo): đơn đang mở giữ BOM đã chụp, chỉ đổi được bằng một ô tích trong Điều chỉnh đơn. Nay lưu BOM, nhập BOM từ Excel, sao chép BOM, cài gói cấu hình đều **hỏi áp dụng cho các đơn đang mở**. Không áp dụng thì Chi tiết đơn, Kiểm tra đáp ứng, Cấp phát báo "ĐƠN ĐANG TÍNH THEO BOM CŨ" kèm nút áp dụng.
- Áp dụng (`BomApplyService.Apply`): giữ chủng loại, SL/bộ của đơn; nhu cầu và phiếu cấp nháp tính lại, **thực cấp đã nhập giữ nguyên**; ghi nhật ký Điều chỉnh. BOM mới thiếu dữ liệu hơn thì từ chối.
- Phiếu đã xác nhận và sổ dư / thiếu **không tính lại**.

## 85. Nhập liệu bằng bàn phím (02/01/2027)

Chủ dự án: "tối ưu hoá thao tác nhập liệu cho user bằng cách sử dụng phím tắt thay vì phải liên tục dùng chuột." Mã: `KeyNav.cs`. Kiểm tra: UiSmoke `KeyboardAndBom` bấm phím thật (chạy riêng: `QLNPL_SMOKE_KEYS_ONLY=1`).

- **Enter không còn bấm nút chính.** Enter = ô kế tiếp; ô cuối thì đứng ở nút chính, Enter lần nữa mới thực hiện. Riêng khung chỉ có một ô thì Enter làm luôn. Shift+Enter = ô trước.
- Mũi tên đi trong bảng số như Excel; trái / phải chỉ sang ô khi con trỏ ở mép chữ.
- Ô chọn: gõ để tìm, không cần dấu; Enter mới đổi lựa chọn.
- Ctrl+Enter = nút chính của **đúng phiếu đang đứng**, không bao giờ là Xuất Excel hay phiếu nháp khác. Trước khi bấm, số đang gõ dở được chốt vào phiếu. Ctrl+D = điền nhanh. Ctrl+F = ô tìm. F3, F6, F7, F8, F9 mở thẳng màn nhập.
- Màn vẽ lại thì con trỏ và vị trí cuộn trở về đúng ô đang làm.
- Hộp thoại: Enter đồng ý, Esc bỏ. Hộp thoại xóa không nhận Enter; Enter trong 0,4 giây đầu không tính.
- Thanh nút của phiếu ghi sẵn phím tắt, lấy từ chính các nút trên thanh.
- Sửa kèm: Phiếu nhập gõ từng chữ số ở Thực nhận thì "Theo chứng từ" dừng ở chữ số đầu, sinh lệch giả trên phiếu (có từ 2.24.0; tồn kho không sai). Bài thử phải gõ **từng phím**, không gán cả số một lần.

## 86. Bố cục màn nhập liệu (02/01/2027)

Chủ dự án: "hiển thị các thông tin trên màn hình một cách khoa học, dễ kiểm tra, dễ thao tác"; duyệt mẫu `docs/mockup/bo_cuc_nhap_lieu_01-2027.html` rồi yêu cầu đưa vào phần mềm. Mã: `WorkPage.cs`. Áp dụng cho 6 màn: Phiếu nhập, Cấp phát cho tổ, Nhập thành phẩm, Đóng thùng / kiện, Xuất thành phẩm, Kiểm kê.

- **Khung chung:** đầu phiếu một hàng ghim trên; bảng số cuộn ở giữa; thanh tổng kết + nút ghim đáy, luôn thấy. Cuộn bảng dài thì hàng tên cột đứng yên.
- Các màn này không có dòng mô tả (chuyển vào dấu "?" cạnh tên màn) và không có dải quy trình (còn ở Việc cần làm). Số việc đang chờ vẫn thấy trên menu, kể cả khi menu thu gọn.
- **Menu trái tự thu gọn** ở các màn này khi cửa sổ hẹp hơn 1560 px; người dùng tự mở / thu thì giữ theo ý người dùng. Menu thu gọn có tên phân hệ, bấm ra danh sách màn.
- **Phiếu nhập:** Thực nhận đứng trước Theo chứng từ; thêm cột Lệch; "Đơn mở cần" và "Dư / thiếu sau" là hai cột số riêng. Dòng lệch có nền màu và mở ô ghi chú.
- **Cấp phát:** mỗi lúc một phiếu. Lập phiếu mới: trái là lưới số lượng, phải là NPL sẽ cấp, mã thiếu tồn lên đầu. Đơn có phiếu nháp thì mở phiếu nháp trước; nút "Phiếu mới" và từng phiếu nháp nằm ở góc phải trên. Cửa sổ hẹp thì hai khung tự xếp dọc. Nơi xuất và Ngày chọn ngay lúc lập (trước: nơi xuất chỉ sửa ở phiếu nháp, không chọn được ngày); ngày sai thì báo trước khi lập. Trên phiếu nháp, chọn ngày là lưu ngay.
- **Kiểm kê:** thanh đáy đếm số dòng đã đếm và chưa đếm.
- Cách tính, dữ liệu và quyền không đổi.
- Kiểm tra: UiSmoke `WorkAudit` (đầu phiếu ≤ 128 px, thanh nút ở đáy, không tràn ngang) và `LongTable` (30 mã NPL, thấy từ 11 dòng ở 1366×768).

## 87. Chặng Cấp phát ở Chi tiết đơn (02/01/2027)

Chủ dự án: "đã làm lệnh cấp phát cho tổ nhưng mục 4 hiện Đã cấp 0%". Phần trăm chỉ tính phiếu **đã xác nhận xuất** (phiếu nháp chưa trừ tồn) – giữ nguyên cách tính, sửa cách báo:
- Mọi phiếu còn nháp: "Chưa xuất kho: PX-0001 (Tổ may 1) chờ xác nhận xuất", nút **Mở phiếu nháp** vào thẳng phiếu đó.
- Phần trăm có một số lẻ (làm tròn xuống); đã cấp mà dưới 0,1% thì ghi "dưới 0,1%", không ghi 0%.

## 88. Tiến độ cấp phát ghi riêng từng khâu (02/01/2027, chủ dự án duyệt)

Trước đây 3 loại BOM cộng chung thành một số (cấp đủ Sản xuất, chưa cấp Tổ cắt và Đóng gói → "Đã cấp 40%"), lẫn chiếc với bộ. Nay thay cách báo ở mục 87:
- Chi tiết đơn, chặng 4: mỗi khâu một dòng – "Tổ cắt: chưa cấp (PX-0003 chờ xác nhận)", "Sản xuất: đủ 100%", "Đóng gói: 12,5%". Khâu đơn không có BOM thì không hiện.
- Tổng quan đơn hàng (đơn thiếu NPL, quá hạn / sắp hạn) và Việc cần làm (hạn giao) ghi cùng kiểu, dùng chung một phép tính (`StageIssued`).
- Chặng chỉ xong khi mọi khâu đủ và không còn phiếu nháp – như cũ. Không bắt cấp Tổ cắt trước Sản xuất.
- Cùng lần này sửa lỗi cũ: bảng "Các size còn phải cấp" ở cảnh báo Quá hạn / sắp hạn giao lệch một cột và chỉ liệt kê size đang có phiếu nháp; nay đủ mọi size chưa cấp đủ, Còn lại = số lượng đơn − đã xác nhận.
