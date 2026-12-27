namespace QuanLyNPL.Data;

/// <summary>Danh sách migration có thứ tự; PRAGMA user_version = số migration đã áp dụng.</summary>
public static class Schema
{
    public static readonly string[] Migrations =
    {
@"
CREATE TABLE customer(id INTEGER PRIMARY KEY, code TEXT NOT NULL UNIQUE, name TEXT NOT NULL, active INTEGER NOT NULL DEFAULT 1);
CREATE TABLE material(id INTEGER PRIMARY KEY, code TEXT NOT NULL UNIQUE, name TEXT NOT NULL, unit TEXT NOT NULL, active INTEGER NOT NULL DEFAULT 1, note TEXT);
CREATE TABLE size_grid(id INTEGER PRIMARY KEY, code TEXT NOT NULL UNIQUE, name TEXT NOT NULL, active INTEGER NOT NULL DEFAULT 1);
CREATE TABLE size_grid_item(id INTEGER PRIMARY KEY, grid_id INTEGER NOT NULL REFERENCES size_grid(id),
  size_code TEXT NOT NULL, voc TEXT, chieu_cao TEXT, UNIQUE(grid_id,size_code));
CREATE TABLE product(id INTEGER PRIMARY KEY, customer_id INTEGER NOT NULL REFERENCES customer(id), code TEXT NOT NULL, name TEXT NOT NULL,
  default_grid_id INTEGER NOT NULL REFERENCES size_grid(id), active INTEGER NOT NULL DEFAULT 1, UNIQUE(customer_id,code));
CREATE TABLE variant(id INTEGER PRIMARY KEY, product_id INTEGER NOT NULL REFERENCES product(id), code TEXT NOT NULL, name TEXT NOT NULL,
  group_name TEXT, qty_per_set TEXT NOT NULL CHECK(CAST(qty_per_set AS REAL) > 0), grid_id INTEGER NOT NULL REFERENCES size_grid(id), UNIQUE(product_id,code));
CREATE TABLE size_map(id INTEGER PRIMARY KEY, variant_id INTEGER NOT NULL REFERENCES variant(id),
  default_size_code TEXT NOT NULL, variant_size_code TEXT NOT NULL, UNIQUE(variant_id,default_size_code));

CREATE TABLE bom(id INTEGER PRIMARY KEY, product_id INTEGER NOT NULL REFERENCES product(id), name TEXT NOT NULL, type TEXT,
  scope_variant_id INTEGER REFERENCES variant(id), UNIQUE(product_id,name));
CREATE TABLE bom_version(id INTEGER PRIMARY KEY, bom_id INTEGER NOT NULL REFERENCES bom(id), version_no INTEGER NOT NULL,
  created_at TEXT NOT NULL, UNIQUE(bom_id,version_no));
CREATE TABLE bom_line(id INTEGER PRIMARY KEY, bom_version_id INTEGER NOT NULL REFERENCES bom_version(id),
  material_id INTEGER NOT NULL REFERENCES material(id), size_code TEXT NOT NULL, usage TEXT NOT NULL, waste_percent TEXT NOT NULL DEFAULT '0',
  variant_id INTEGER REFERENCES variant(id));

CREATE TABLE ""order""(id INTEGER PRIMARY KEY, customer_id INTEGER NOT NULL REFERENCES customer(id), product_id INTEGER NOT NULL REFERENCES product(id),
  order_no TEXT NOT NULL UNIQUE, order_date TEXT NOT NULL, due_date TEXT, status TEXT NOT NULL DEFAULT 'OPEN');
CREATE TABLE order_line(id INTEGER PRIMARY KEY, order_id INTEGER NOT NULL REFERENCES ""order""(id), default_size_code TEXT NOT NULL,
  sets_qty TEXT NOT NULL, UNIQUE(order_id,default_size_code));
CREATE TABLE order_snapshot(id INTEGER PRIMARY KEY, order_id INTEGER NOT NULL REFERENCES ""order""(id), created_at TEXT NOT NULL, config_json TEXT NOT NULL);

CREATE TABLE stock_doc(id INTEGER PRIMARY KEY, type TEXT NOT NULL CHECK(type IN ('IN','OUT','RETURN','ADJUST_UP','ADJUST_DOWN')),
  doc_no TEXT NOT NULL UNIQUE, status TEXT NOT NULL DEFAULT 'DRAFT' CHECK(status IN ('DRAFT','CONFIRMED')),
  order_id INTEGER REFERENCES ""order""(id), note TEXT, created_at TEXT NOT NULL, confirmed_at TEXT);
CREATE TABLE stock_doc_line(id INTEGER PRIMARY KEY, doc_id INTEGER NOT NULL REFERENCES stock_doc(id),
  material_id INTEGER NOT NULL REFERENCES material(id), qty TEXT NOT NULL);
CREATE TABLE stock_txn(id INTEGER PRIMARY KEY, doc_id INTEGER NOT NULL REFERENCES stock_doc(id),
  material_id INTEGER NOT NULL REFERENCES material(id), qty_signed TEXT NOT NULL, created_at TEXT NOT NULL);
CREATE TABLE reservation(id INTEGER PRIMARY KEY, order_id INTEGER NOT NULL REFERENCES ""order""(id),
  material_id INTEGER NOT NULL REFERENCES material(id), qty TEXT NOT NULL, active INTEGER NOT NULL DEFAULT 1);
CREATE TABLE carry_ledger(id INTEGER PRIMARY KEY, order_id INTEGER NOT NULL REFERENCES ""order""(id), material_id INTEGER NOT NULL REFERENCES material(id),
  scope TEXT NOT NULL, opening TEXT NOT NULL, issued TEXT NOT NULL, demand TEXT NOT NULL, closing TEXT NOT NULL, doc_id INTEGER REFERENCES stock_doc(id), created_at TEXT NOT NULL);
CREATE TABLE audit_log(id INTEGER PRIMARY KEY, entity TEXT NOT NULL, entity_id INTEGER, before_json TEXT, after_json TEXT, reason TEXT, created_at TEXT NOT NULL);
CREATE TABLE app_setting(key TEXT PRIMARY KEY, value TEXT NOT NULL);

CREATE INDEX ix_variant_product ON variant(product_id);
CREATE INDEX ix_bom_product ON bom(product_id);
CREATE INDEX ix_bomline_version ON bom_line(bom_version_id);
CREATE INDEX ix_stocktxn_material ON stock_txn(material_id);
CREATE INDEX ix_order_customer ON ""order""(customer_id);
"
    ,
@"
ALTER TABLE stock_doc ADD COLUMN scope TEXT;
ALTER TABLE stock_doc ADD COLUMN ref_doc_id INTEGER REFERENCES stock_doc(id);
ALTER TABLE stock_doc_line ADD COLUMN qty_suggested TEXT;
ALTER TABLE stock_doc_line ADD COLUMN demand TEXT;
ALTER TABLE stock_doc_line ADD COLUMN entered INTEGER NOT NULL DEFAULT 1;
CREATE INDEX ix_carry_scope ON carry_ledger(order_id,material_id,scope);
CREATE INDEX ix_doc_order ON stock_doc(order_id,status);
CREATE TABLE stock_count(id INTEGER PRIMARY KEY, doc_no TEXT NOT NULL UNIQUE, status TEXT NOT NULL DEFAULT 'DRAFT' CHECK(status IN ('DRAFT','CONFIRMED')),
  reason TEXT, created_at TEXT NOT NULL, confirmed_at TEXT);
CREATE TABLE stock_count_line(id INTEGER PRIMARY KEY, count_id INTEGER NOT NULL REFERENCES stock_count(id),
  material_id INTEGER NOT NULL REFERENCES material(id), counted TEXT NOT NULL, book_qty TEXT, diff TEXT, UNIQUE(count_id,material_id));
"
    ,
@"
ALTER TABLE material ADD COLUMN customer_id INTEGER REFERENCES customer(id);
CREATE INDEX ix_material_customer ON material(customer_id);
"
    ,
@"
ALTER TABLE stock_doc ADD COLUMN customer_id INTEGER REFERENCES customer(id);
ALTER TABLE stock_doc ADD COLUMN kind TEXT;
ALTER TABLE stock_count ADD COLUMN customer_id INTEGER REFERENCES customer(id);
UPDATE stock_doc SET customer_id=(SELECT customer_id FROM ""order"" o WHERE o.id=stock_doc.order_id) WHERE order_id IS NOT NULL;
UPDATE stock_doc SET customer_id=(SELECT MIN(m.customer_id) FROM stock_doc_line l JOIN material m ON m.id=l.material_id WHERE l.doc_id=stock_doc.id)
  WHERE customer_id IS NULL AND (SELECT COUNT(DISTINCT m.customer_id) FROM stock_doc_line l JOIN material m ON m.id=l.material_id WHERE l.doc_id=stock_doc.id)=1;
CREATE INDEX ix_doc_customer ON stock_doc(customer_id);
CREATE UNIQUE INDEX ux_bom_variant_type ON bom(scope_variant_id,type) WHERE scope_variant_id IS NOT NULL AND type IN ('TO_CAT','CHUNG_LOAI','DONG_GOI');
CREATE TABLE material_transfer(id INTEGER PRIMARY KEY, doc_no TEXT NOT NULL UNIQUE,
  from_customer_id INTEGER NOT NULL REFERENCES customer(id), to_customer_id INTEGER NOT NULL REFERENCES customer(id),
  out_doc_id INTEGER NOT NULL REFERENCES stock_doc(id), in_doc_id INTEGER NOT NULL REFERENCES stock_doc(id),
  reason TEXT, status TEXT NOT NULL DEFAULT 'DRAFT' CHECK(status IN ('DRAFT','CONFIRMED')), created_at TEXT NOT NULL, confirmed_at TEXT);
CREATE TABLE material_transfer_line(id INTEGER PRIMARY KEY, transfer_id INTEGER NOT NULL REFERENCES material_transfer(id),
  from_material_id INTEGER NOT NULL REFERENCES material(id), to_material_id INTEGER NOT NULL REFERENCES material(id), qty TEXT NOT NULL);
"
    ,
@"
ALTER TABLE bom ADD COLUMN per_set INTEGER NOT NULL DEFAULT 0;
DROP INDEX ux_bom_variant_type;
UPDATE bom SET type='SAN_XUAT', name=replace(name,' – Chủng loại',' – Sản xuất') WHERE type='CHUNG_LOAI';
CREATE UNIQUE INDEX ux_bom_variant_type ON bom(scope_variant_id,type) WHERE scope_variant_id IS NOT NULL AND type IN ('TO_CAT','SAN_XUAT','DONG_GOI');
CREATE UNIQUE INDEX ux_bom_set_type ON bom(product_id,type) WHERE per_set=1;
"
    ,
@"
-- Bỏ quy đổi size: mọi chủng loại dùng lưới size của mã hàng. Bảng size_map giữ lại để tra cứu lịch sử, không dùng nữa.
UPDATE variant SET grid_id=(SELECT p.default_grid_id FROM product p WHERE p.id=variant.product_id);
"
    ,
@"
CREATE TABLE place(id INTEGER PRIMARY KEY, code TEXT NOT NULL UNIQUE, name TEXT NOT NULL, address TEXT,
  kind TEXT NOT NULL DEFAULT 'CA_HAI' CHECK(kind IN ('XUAT','NHAN','CA_HAI')), active INTEGER NOT NULL DEFAULT 1);
ALTER TABLE stock_doc ADD COLUMN from_place_id INTEGER REFERENCES place(id);
ALTER TABLE stock_doc ADD COLUMN to_place_id INTEGER REFERENCES place(id);
"
    ,
@"
ALTER TABLE audit_log ADD COLUMN action TEXT;
ALTER TABLE audit_log ADD COLUMN ref_text TEXT;
CREATE INDEX ix_audit_time ON audit_log(created_at);
CREATE INDEX ix_txn_doc ON stock_txn(doc_id);
"
    ,
@"
-- Cân đối cấp phát theo NƠI NHẬN: khóa sổ = đơn + nơi nhận + phạm vi (loại BOM) + mã NPL.
ALTER TABLE stock_doc ADD COLUMN issue_place_id INTEGER REFERENCES place(id);
ALTER TABLE stock_doc ADD COLUMN sub_kind TEXT;
ALTER TABLE carry_ledger ADD COLUMN place_id INTEGER REFERENCES place(id);
ALTER TABLE carry_ledger ADD COLUMN loss TEXT NOT NULL DEFAULT '0';
ALTER TABLE carry_ledger ADD COLUMN surplus_transfer_id INTEGER;
CREATE INDEX ix_carry_key ON carry_ledger(order_id,material_id,scope,place_id);
CREATE TABLE assignment(id INTEGER PRIMARY KEY, order_id INTEGER NOT NULL REFERENCES ""order""(id), place_id INTEGER NOT NULL REFERENCES place(id),
  scope TEXT NOT NULL, created_at TEXT NOT NULL, UNIQUE(order_id,place_id,scope));
CREATE TABLE assignment_line(id INTEGER PRIMARY KEY, assignment_id INTEGER NOT NULL REFERENCES assignment(id), size_code TEXT NOT NULL, sets TEXT NOT NULL,
  UNIQUE(assignment_id,size_code));
CREATE TABLE surplus_transfer(id INTEGER PRIMARY KEY, doc_no TEXT NOT NULL UNIQUE,
  from_order_id INTEGER NOT NULL REFERENCES ""order""(id), from_place_id INTEGER REFERENCES place(id), from_scope TEXT NOT NULL,
  to_order_id INTEGER NOT NULL REFERENCES ""order""(id), to_place_id INTEGER NOT NULL REFERENCES place(id), to_scope TEXT NOT NULL,
  reason TEXT, created_at TEXT NOT NULL);
CREATE TABLE surplus_transfer_line(id INTEGER PRIMARY KEY, transfer_id INTEGER NOT NULL REFERENCES surplus_transfer(id),
  material_id INTEGER NOT NULL REFERENCES material(id), qty TEXT NOT NULL);
"
    ,
@"
-- Cấp phát theo SỐ LƯỢNG: mỗi phiếu cấp ghi số lượng theo đối tượng sản xuất (chủng loại hoặc '(Bộ)') và size.
-- Lũy kế số lượng đã cấp mỗi đối tượng/size không vượt số lượng của đơn. (Bảng assignment của bản 1.3.0 không dùng nữa.)
CREATE TABLE issue_qty(id INTEGER PRIMARY KEY, doc_id INTEGER NOT NULL REFERENCES stock_doc(id), object TEXT NOT NULL,
  size_code TEXT NOT NULL, qty TEXT NOT NULL, UNIQUE(doc_id,object,size_code));
CREATE INDEX ix_issue_qty_doc ON issue_qty(doc_id);
"
    ,
@"
-- Phiếu cấp chọn (checkbox) nhiều loại BOM và nhiều chủng loại, nhập số bộ theo size.
-- issue_qty ghi thêm loại BOM; issue_set lưu số bộ theo size; stock_doc.issue_variants lưu chủng loại đã chọn.
-- Sổ cân đối theo nơi nhận: mọi khóa có nơi nhận chuyển về phạm vi NOI_NHAN (số dư cuối được tính lại ở Db.Migrate).
CREATE TABLE issue_qty_new(id INTEGER PRIMARY KEY, doc_id INTEGER NOT NULL REFERENCES stock_doc(id), bom_type TEXT NOT NULL, object TEXT NOT NULL,
  size_code TEXT NOT NULL, qty TEXT NOT NULL, UNIQUE(doc_id,bom_type,object,size_code));
INSERT INTO issue_qty_new(id,doc_id,bom_type,object,size_code,qty) SELECT q.id,q.doc_id,d.scope,q.object,q.size_code,q.qty FROM issue_qty q JOIN stock_doc d ON d.id=q.doc_id;
DROP TABLE issue_qty;
ALTER TABLE issue_qty_new RENAME TO issue_qty;
CREATE INDEX ix_issue_qty_doc ON issue_qty(doc_id);
CREATE TABLE issue_set(id INTEGER PRIMARY KEY, doc_id INTEGER NOT NULL REFERENCES stock_doc(id), size_code TEXT NOT NULL, qty TEXT NOT NULL, UNIQUE(doc_id,size_code));
ALTER TABLE stock_doc ADD COLUMN issue_variants TEXT;
UPDATE carry_ledger SET scope='NOI_NHAN' WHERE place_id IS NOT NULL;
UPDATE surplus_transfer SET from_scope='NOI_NHAN', to_scope='NOI_NHAN';
"
    ,
@"
-- Phiếu nhập: số hóa đơn riêng. Quy đổi đơn vị: NPL có đơn vị nhập phụ (vd. kg) + hệ số quy ra đơn vị tồn (vd. m/kg);
-- dòng phiếu lưu số lượng theo đơn vị nhập và hệ số đã dùng (lưu vết), số lượng tồn = số nhập × hệ số.
ALTER TABLE stock_doc ADD COLUMN invoice_no TEXT;
ALTER TABLE material ADD COLUMN alt_unit TEXT;
ALTER TABLE material ADD COLUMN alt_factor TEXT;
ALTER TABLE stock_doc_line ADD COLUMN entry_qty TEXT;
ALTER TABLE stock_doc_line ADD COLUMN entry_unit TEXT;
ALTER TABLE stock_doc_line ADD COLUMN entry_factor TEXT;
"
    ,
@"
-- Linh hoạt có kiểm soát: hủy phiếu đã xác nhận bằng phiếu đảo (cancelled_by / reversal_of), cấp vượt đơn có lý do.
ALTER TABLE stock_doc ADD COLUMN cancelled_by INTEGER;
ALTER TABLE stock_doc ADD COLUMN reversal_of INTEGER;
ALTER TABLE stock_doc ADD COLUMN over_reason TEXT;
",
@"
-- Hạng mục của dòng BOM: một NPL có nhiều hạng mục cộng dồn, mỗi hạng mục khai theo nền / vóc / chiều cao / size.
ALTER TABLE bom_line ADD COLUMN part TEXT NOT NULL DEFAULT '';
",
@"
-- Gói cấu hình mã hàng đã cài (định danh khách hàng/mã hàng, phiên bản, dấu vân tay nội dung, khóa ký).
CREATE TABLE config_install(id INTEGER PRIMARY KEY, config_id TEXT NOT NULL, version INTEGER NOT NULL, title TEXT NOT NULL,
  installed_at TEXT NOT NULL, hash TEXT NOT NULL, key_id TEXT NOT NULL, summary TEXT NOT NULL);
CREATE INDEX ix_config_install ON config_install(config_id);
",
@"
-- Một NPL dùng ở nhiều vị trí trên một chủng loại: mỗi vị trí số lượng và kích thước riêng; định mức = SL × kích thước quy về ĐVT tồn.
ALTER TABLE bom_line ADD COLUMN qty TEXT;
ALTER TABLE bom_line ADD COLUMN dim TEXT;
ALTER TABLE bom_line ADD COLUMN dim_unit TEXT;
",
@"
-- Ngày chứng từ (nghiệp vụ) của phiếu kho / kiểm kê: NULL = ngày lập. Giao dịch kho ghi theo ngày chứng từ.
-- Dòng cấp NPL thay thế: subst_of = NPL gốc được thay, subst_factor = 1 đơn vị NPL thay thế = ? đơn vị NPL gốc.
ALTER TABLE stock_doc ADD COLUMN doc_date TEXT;
ALTER TABLE stock_count ADD COLUMN doc_date TEXT;
ALTER TABLE stock_doc_line ADD COLUMN subst_of INTEGER REFERENCES material(id);
ALTER TABLE stock_doc_line ADD COLUMN subst_factor TEXT;
",
@"
-- Khóa sổ theo kỳ: lịch sử khóa / mở khóa; mỗi lần khóa lưu tồn từng NPL tại ngày khóa để tự kiểm tra số liệu kỳ đã khóa không đổi.
CREATE TABLE period_lock(id INTEGER PRIMARY KEY, action TEXT NOT NULL CHECK(action IN ('LOCK','UNLOCK')), locked_until TEXT, reason TEXT, created_at TEXT NOT NULL);
CREATE TABLE period_lock_balance(lock_id INTEGER NOT NULL REFERENCES period_lock(id), material_id INTEGER NOT NULL REFERENCES material(id), qty TEXT NOT NULL,
  PRIMARY KEY(lock_id, material_id));
",
@"
-- Gói cấu hình gắn với một máy: dấu máy được cấp + chữ ký của nhà cung cấp trên (gói, phiên bản, dấu máy).
-- config_machine: danh sách máy khách (bản Quản trị) để chọn khi xuất gói.
ALTER TABLE config_install ADD COLUMN machine TEXT;
ALTER TABLE config_install ADD COLUMN machine_sig TEXT;
CREATE TABLE config_machine(code TEXT PRIMARY KEY, fp TEXT NOT NULL UNIQUE, label TEXT NOT NULL, created_at TEXT NOT NULL);
",
@"
-- Hiệu năng: chỉ mục cho các khóa ngoại tra cứu thường xuyên.
CREATE INDEX IF NOT EXISTS ix_reservation_material ON reservation(material_id,active);
CREATE INDEX IF NOT EXISTS ix_reservation_order ON reservation(order_id);
CREATE INDEX IF NOT EXISTS ix_docline_doc ON stock_doc_line(doc_id);
CREATE INDEX IF NOT EXISTS ix_orderline_order ON order_line(order_id);
CREATE INDEX IF NOT EXISTS ix_snapshot_order ON order_snapshot(order_id);
CREATE INDEX IF NOT EXISTS ix_carry_material ON carry_ledger(material_id);
",
@"
-- Danh mục vận hành kho (sửa được ở cả bản Khách hàng, không thuộc gói cấu hình):
-- nhà cung cấp; thuộc tính NPL (nhóm, màu, quy cách, NCC chính, tồn tối thiểu / tối đa, vị trí lưu kho);
-- phiếu nhập: nhà cung cấp, người giao, người nhận; dòng phiếu: số lượng theo chứng từ + ghi chú kiểm nhận (lỗi / thiếu / thừa).
CREATE TABLE supplier(id INTEGER PRIMARY KEY, code TEXT NOT NULL UNIQUE COLLATE NOCASE, name TEXT NOT NULL, contact TEXT, phone TEXT, email TEXT, address TEXT,
  groups TEXT, rating INTEGER CHECK(rating IS NULL OR rating BETWEEN 1 AND 5), note TEXT, active INTEGER NOT NULL DEFAULT 1);
ALTER TABLE material ADD COLUMN grp TEXT;
ALTER TABLE material ADD COLUMN color TEXT;
ALTER TABLE material ADD COLUMN spec TEXT;
ALTER TABLE material ADD COLUMN supplier_id INTEGER REFERENCES supplier(id);
ALTER TABLE material ADD COLUMN min_qty TEXT;
ALTER TABLE material ADD COLUMN max_qty TEXT;
ALTER TABLE material ADD COLUMN location TEXT;
ALTER TABLE stock_doc ADD COLUMN supplier_id INTEGER REFERENCES supplier(id);
ALTER TABLE stock_doc ADD COLUMN deliverer TEXT;
ALTER TABLE stock_doc ADD COLUMN receiver TEXT;
ALTER TABLE stock_doc_line ADD COLUMN doc_qty TEXT;
ALTER TABLE stock_doc_line ADD COLUMN line_note TEXT;
CREATE INDEX IF NOT EXISTS ix_stock_doc_supplier ON stock_doc(supplier_id);
",
@"
-- Giảm đơn sau khi đã cấp: dòng sổ cân đối trừ nhu cầu của phần cấp vượt đơn (order_adjust=1) → thành dư của nơi nhận.
ALTER TABLE carry_ledger ADD COLUMN order_adjust INTEGER;
",
@"
-- Kho thành phẩm (đóng gói): nhập từ nơi nhận NPL theo chủng loại × size (khớp số đã cấp), đóng thùng / kiện theo dãy số
-- khai báo trước (quy cách size của từng số), xuất theo thùng. Phiếu lập là xác nhận luôn; hủy bằng cờ hủy + lý do (giữ lịch sử).
CREATE TABLE fg_doc(id INTEGER PRIMARY KEY, type TEXT NOT NULL CHECK(type IN ('IN','OUT')), doc_no TEXT NOT NULL UNIQUE,
  order_id INTEGER NOT NULL REFERENCES ""order""(id), place_id INTEGER REFERENCES place(id), customer_id INTEGER REFERENCES customer(id), note TEXT, reason TEXT,
  created_at TEXT NOT NULL, cancelled_at TEXT, cancel_reason TEXT);
CREATE TABLE fg_line(id INTEGER PRIMARY KEY, doc_id INTEGER NOT NULL REFERENCES fg_doc(id), variant_code TEXT NOT NULL,
  size_code TEXT NOT NULL, qty TEXT NOT NULL);
CREATE INDEX ix_fg_line_doc ON fg_line(doc_id);
CREATE INDEX ix_fg_doc_order ON fg_doc(order_id);
CREATE TABLE fg_pack(id INTEGER PRIMARY KEY, order_id INTEGER NOT NULL REFERENCES ""order""(id), kind TEXT NOT NULL CHECK(kind IN ('THUNG','KIEN')),
  no INTEGER NOT NULL, packed_at TEXT, pack_reason TEXT, out_doc_id INTEGER REFERENCES fg_doc(id), UNIQUE(order_id,kind,no));
CREATE TABLE fg_pack_line(pack_id INTEGER NOT NULL REFERENCES fg_pack(id), size_code TEXT NOT NULL, sets TEXT NOT NULL, PRIMARY KEY(pack_id,size_code));
",
@"
-- Liên hệ in trên chứng từ: điện thoại nơi xuất / nơi nhận; địa chỉ + điện thoại khách hàng.
ALTER TABLE place ADD COLUMN phone TEXT;
ALTER TABLE customer ADD COLUMN address TEXT;
ALTER TABLE customer ADD COLUMN phone TEXT;
",
@"
-- Cấp thêm ngoài định mức (hỏng, mất…): lý do bắt buộc, in trên phiếu và báo cáo hao hụt.
ALTER TABLE stock_doc ADD COLUMN extra_reason TEXT;
",
@"
-- Đơn đặt số lượng khác nhau theo chủng loại: số chiếc riêng của chủng loại ở từng size (không có dòng = số bộ × SL/bộ).
CREATE TABLE IF NOT EXISTS order_variant_qty(id INTEGER PRIMARY KEY, order_id INTEGER NOT NULL REFERENCES ""order""(id),
  default_size_code TEXT NOT NULL, variant_code TEXT NOT NULL, qty TEXT NOT NULL, UNIQUE(order_id,default_size_code,variant_code));
CREATE INDEX IF NOT EXISTS ix_order_variant_qty ON order_variant_qty(order_id);
",
@"
-- Lịch giao theo đợt trong một đơn: mỗi đợt một ngày giao + số bộ theo size; phần chưa chia = đợt cuối (hạn giao của đơn).
CREATE TABLE IF NOT EXISTS order_delivery(id INTEGER PRIMARY KEY, order_id INTEGER NOT NULL REFERENCES ""order""(id), due_date TEXT NOT NULL, note TEXT, created_at TEXT NOT NULL);
CREATE TABLE IF NOT EXISTS order_delivery_line(id INTEGER PRIMARY KEY, delivery_id INTEGER NOT NULL REFERENCES order_delivery(id),
  default_size_code TEXT NOT NULL, sets TEXT NOT NULL, UNIQUE(delivery_id,default_size_code));
CREATE INDEX IF NOT EXISTS ix_order_delivery ON order_delivery(order_id);
-- Phiếu xuất thành phẩm chọn đợt giao (trống = tự trừ đợt sớm nhất còn thiếu).
ALTER TABLE fg_doc ADD COLUMN delivery_id INTEGER;
",
@"
-- Số lần in từng phiếu (NPL, TP, packing list): phiếu in lại ghi ""In lần N"" để chống in trùng.
CREATE TABLE IF NOT EXISTS doc_print(kind TEXT NOT NULL, doc_id INTEGER NOT NULL, count INTEGER NOT NULL, last_at TEXT NOT NULL, PRIMARY KEY(kind, doc_id));
",
@"
-- Mục 79: duyệt hao hụt phần NPL nơi nhận không trả lại được (lý do + PIN quản lý) – không đụng tồn kho, chỉ ghi hao hụt vào sổ cân đối.
-- Hủy duyệt = dòng đối ứng (reversal_of, số âm); dòng gốc giữ lại, ghi cancelled_by.
CREATE TABLE IF NOT EXISTS loss_writeoff(id INTEGER PRIMARY KEY, doc_no TEXT NOT NULL, order_id INTEGER NOT NULL REFERENCES ""order""(id), place_id INTEGER NOT NULL REFERENCES place(id),
  material_id INTEGER NOT NULL REFERENCES material(id), qty TEXT NOT NULL, reason TEXT NOT NULL, created_at TEXT NOT NULL, reversal_of INTEGER, cancelled_by INTEGER);
CREATE INDEX IF NOT EXISTS ix_loss_writeoff ON loss_writeoff(order_id);
ALTER TABLE carry_ledger ADD COLUMN writeoff_id INTEGER;
",
@"
-- Mục 82: đơn đang mở nhưng chưa sản xuất – bỏ tích ở Kiểm tra đáp ứng thì không tính vào nhu cầu chung (0 = có tính, mặc định).
ALTER TABLE ""order"" ADD COLUMN plan_off INTEGER NOT NULL DEFAULT 0;
",
@"
-- Mục 83: phiếu nhập trên điện thoại. Điện thoại ghép bằng mã QR (mỗi máy một khóa); phiếu gửi về nằm ở hộp chờ, bấm Xác nhận mới thành phiếu kho.
CREATE TABLE IF NOT EXISTS phone_device(id INTEGER PRIMARY KEY, uid TEXT NOT NULL UNIQUE, name TEXT NOT NULL, key TEXT NOT NULL, inst TEXT,
  created_at TEXT NOT NULL, last_seen TEXT, revoked_at TEXT);
CREATE TABLE IF NOT EXISTS phone_doc(id INTEGER PRIMARY KEY, uid TEXT NOT NULL UNIQUE, device_id INTEGER NOT NULL REFERENCES phone_device(id), rev INTEGER NOT NULL,
  kind TEXT NOT NULL CHECK(kind IN ('NPL','ISSUE','FG','COUNT')), payload TEXT NOT NULL, entered_at TEXT NOT NULL, received_at TEXT NOT NULL,
  status TEXT NOT NULL DEFAULT 'WAIT' CHECK(status IN ('WAIT','DONE','REJ')), edited INTEGER NOT NULL DEFAULT 0, done_at TEXT, doc_no TEXT, stock_doc_id INTEGER, reason TEXT);
CREATE INDEX IF NOT EXISTS ix_phone_doc_status ON phone_doc(status);
"
    };
}
