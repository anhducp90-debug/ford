using Microsoft.Data.Sqlite;

namespace QuanLyNPL.Data;

/// <summary>
/// Xóa hẳn dữ liệu khai báo (NPL, BOM / phiên bản BOM, lưới size, mã hàng, chủng loại, khách hàng, nơi xuất / nhận).
/// Chỉ xóa được mục CHƯA phát sinh dữ liệu (phiếu kho, đơn hàng, BOM, kiểm kê…); đang dùng thì báo rõ dùng ở đâu và
/// gợi ý "Ngừng sử dụng". Xóa mục cha thì xóa kèm dữ liệu con (vd. mã hàng → chủng loại, BOM, phiên bản, dòng định mức).
/// Mọi lần xóa ghi nhật ký.
/// </summary>
public sealed class DeleteService(SqliteConnection c)
{
    long Count(string sql, params (string, object?)[] p) => Convert.ToInt64(Db.Scalar(c, sql, null, p));

    static BusinessException InUse(string what, IEnumerable<string> uses) =>
        new($"Không xóa được {what} vì đã được dùng:\n" + string.Join("\n", uses.Select(u => "  • " + u)) +
            "\nCách xử lý: xóa trước dữ liệu đang dùng (Đơn hàng > \"Xóa đơn hàng\", phiếu > \"Xóa hẳn phiếu\") hoặc dùng Hệ thống › Dọn dữ liệu để xóa một lần " +
            "toàn bộ dữ liệu của mã hàng / khách hàng. Nếu chỉ muốn ẩn khỏi danh sách chọn: \"Ngừng sử dụng\".");

    void Run(Action<SqliteTransaction> work)
    {
        using var tx = Db.Begin(c);
        work(tx);
        tx.Commit();
    }

    /// <summary>Phiên bản BOM đã được đơn hàng chụp (đơn tính nhu cầu và in chi tiết cắt theo phiên bản đó).</summary>
    List<string> OrdersUsingVersions(IEnumerable<long> versionIds)
    {
        var ids = versionIds.ToHashSet();
        if (ids.Count == 0) return new();
        var res = new List<string>();
        foreach (var (no, json) in Db.Query(c, "SELECT o.order_no, s.config_json FROM order_snapshot s JOIN \"order\" o ON o.id=s.order_id", r => (r.GetString(0), r.GetString(1))))
            if (ids.Any(v => json.Contains($"\"VersionId\":{v},"))) res.Add(no);
        return res.Distinct().ToList();
    }

    List<long> VersionsOfBoms(IEnumerable<long> bomIds) =>
        bomIds.SelectMany(b => Db.Query(c, "SELECT id FROM bom_version WHERE bom_id=$b", r => r.GetInt64(0), null, ("$b", b))).ToList();

    void DeleteBomRows(IEnumerable<long> bomIds, SqliteTransaction tx)
    {
        foreach (var b in bomIds)
        {
            Db.Exec(c, "DELETE FROM bom_line WHERE bom_version_id IN (SELECT id FROM bom_version WHERE bom_id=$b)", tx, ("$b", b));
            Db.Exec(c, "DELETE FROM bom_version WHERE bom_id=$b", tx, ("$b", b));
            Db.Exec(c, "DELETE FROM bom WHERE id=$b", tx, ("$b", b));
        }
    }

    // ---------------- NPL ----------------
    public List<string> MaterialUses(string code)
    {
        var id = Db.Scalar(c, "SELECT id FROM material WHERE code=$c", null, ("$c", code)) ?? throw new BusinessException($"NPL {code} không tồn tại.");
        var p = ("$m", id);
        var uses = new List<string>();
        var boms = Db.Query(c, @"SELECT DISTINCT b.name FROM bom_line l JOIN bom_version v ON v.id=l.bom_version_id JOIN bom b ON b.id=v.bom_id WHERE l.material_id=$m", r => r.GetString(0), null, p);
        if (boms.Count > 0) uses.Add($"định mức trong BOM: {string.Join(", ", boms.Take(5))}{(boms.Count > 5 ? " …" : "")}");
        var docs = Count("SELECT COUNT(DISTINCT doc_id) FROM stock_doc_line WHERE material_id=$m", p);
        if (docs > 0) uses.Add($"{docs} phiếu kho");
        if (Count("SELECT COUNT(*) FROM stock_txn WHERE material_id=$m", p) > 0 && docs == 0) uses.Add("giao dịch kho");
        if (Count("SELECT COUNT(*) FROM stock_count_line WHERE material_id=$m", p) > 0) uses.Add("phiếu kiểm kê");
        if (Count("SELECT COUNT(*) FROM reservation WHERE material_id=$m", p) > 0) uses.Add("giữ kho cho đơn");
        if (Count("SELECT COUNT(*) FROM carry_ledger WHERE material_id=$m", p) > 0) uses.Add("sổ cân đối cấp phát");
        if (Count("SELECT COUNT(*) FROM material_transfer_line WHERE from_material_id=$m OR to_material_id=$m", p) > 0) uses.Add("phiếu chuyển NPL giữa khách hàng");
        if (Count("SELECT COUNT(*) FROM surplus_transfer_line WHERE material_id=$m", p) > 0) uses.Add("điều chuyển NPL dư");
        return uses;
    }

    public void DeleteMaterial(string code)
    {
        MasterData.Require("xóa NPL");
        var uses = MaterialUses(code);
        if (uses.Count > 0) throw InUse($"NPL {code}", uses);
        Run(tx =>
        {
            var name = Db.Scalar(c, "SELECT name FROM material WHERE code=$c", tx, ("$c", code)) as string;
            Db.Exec(c, "DELETE FROM material WHERE code=$c", tx, ("$c", code));
            AuditLog.Write(c, "material", "Xóa", code, name, null, tx: tx);
        });
    }

    /// <summary>Xóa mọi NPL CHƯA DÙNG của một khách hàng (vd. nhập nhầm file). NPL đã dùng được giữ lại.</summary>
    public (int deleted, List<string> kept) DeleteUnusedMaterials(long customerId)
    {
        MasterData.Require("xóa NPL");
        var codes = Db.Query(c, "SELECT code FROM material WHERE customer_id=$k ORDER BY code", r => r.GetString(0), null, ("$k", customerId));
        var kept = codes.Where(x => MaterialUses(x).Count > 0).ToList();
        var del = codes.Except(kept).ToList();
        Run(tx =>
        {
            foreach (var x in del) Db.Exec(c, "DELETE FROM material WHERE code=$c", tx, ("$c", x));
            if (del.Count > 0) AuditLog.Write(c, "material", "Xóa", $"{del.Count} NPL chưa dùng", string.Join(", ", del), null, tx: tx);
        });
        return (del.Count, kept);
    }

    // ---------------- Lưới size ----------------
    public void DeleteGrid(long gridId)
    {
        MasterData.Require("xóa lưới size");
        var code = Db.Scalar(c, "SELECT code FROM size_grid WHERE id=$g", null, ("$g", gridId)) as string ?? throw new BusinessException("Lưới size không tồn tại.");
        var prods = Db.Query(c, "SELECT code FROM product WHERE default_grid_id=$g UNION SELECT p.code FROM variant v JOIN product p ON p.id=v.product_id WHERE v.grid_id=$g", r => r.GetString(0), null, ("$g", gridId));
        if (prods.Count > 0) throw InUse($"lưới size {code}", new[] { $"mã hàng {string.Join(", ", prods.Distinct())}" });
        Run(tx =>
        {
            Db.Exec(c, "DELETE FROM size_grid_item WHERE grid_id=$g", tx, ("$g", gridId));
            Db.Exec(c, "DELETE FROM size_grid WHERE id=$g", tx, ("$g", gridId));
            AuditLog.Write(c, "size_grid", "Xóa", code, null, null, entityId: gridId, tx: tx);
        });
    }

    // ---------------- Mã hàng / chủng loại ----------------
    List<string> ProductOrders(long productId) =>
        Db.Query(c, "SELECT order_no FROM \"order\" WHERE product_id=$p ORDER BY id", r => r.GetString(0), null, ("$p", productId));

    /// <summary>Xóa mã hàng chưa có đơn: xóa kèm chủng loại, quy đổi size, mọi BOM / phiên bản / dòng định mức.</summary>
    public void DeleteProduct(long productId)
    {
        MasterData.Require("xóa mã hàng");
        var code = Db.Scalar(c, "SELECT code FROM product WHERE id=$p", null, ("$p", productId)) as string ?? throw new BusinessException("Mã hàng không tồn tại.");
        var orders = ProductOrders(productId);
        if (orders.Count > 0) throw InUse($"mã hàng {code}", new[] { $"đơn hàng {string.Join(", ", orders.Take(8))}{(orders.Count > 8 ? " …" : "")}" });
        var boms = Db.Query(c, "SELECT id FROM bom WHERE product_id=$p", r => r.GetInt64(0), null, ("$p", productId));
        Run(tx =>
        {
            DeleteBomRows(boms, tx);
            Db.Exec(c, "DELETE FROM size_map WHERE variant_id IN (SELECT id FROM variant WHERE product_id=$p)", tx, ("$p", productId));
            Db.Exec(c, "DELETE FROM variant WHERE product_id=$p", tx, ("$p", productId));
            Db.Exec(c, "DELETE FROM product WHERE id=$p", tx, ("$p", productId));
            Db.Exec(c, "DELETE FROM app_setting WHERE key=$k", tx, ("$k", $"cfg_out:{productId}"));
            AuditLog.Write(c, "product", "Xóa", code, $"{boms.Count} BOM kèm theo", null, entityId: productId, tx: tx);
        });
    }

    /// <summary>Xóa chủng loại khi mã hàng chưa có đơn: xóa kèm BOM của chủng loại và dòng định mức gắn chủng loại.</summary>
    public void DeleteVariant(long variantId)
    {
        MasterData.Require("xóa chủng loại");
        var v = Db.Query(c, "SELECT v.code, v.product_id, p.code FROM variant v JOIN product p ON p.id=v.product_id WHERE v.id=$v",
            r => (code: r.GetString(0), prod: r.GetInt64(1), pcode: r.GetString(2)), null, ("$v", variantId)).SingleOrDefault();
        if (v == default) throw new BusinessException("Chủng loại không tồn tại.");
        var orders = ProductOrders(v.prod);
        if (orders.Count > 0) throw InUse($"chủng loại {v.pcode} / {v.code}", new[] { $"mã hàng đã có đơn {string.Join(", ", orders.Take(8))} (đơn chụp cấu hình chủng loại)" });
        var boms = Db.Query(c, "SELECT id FROM bom WHERE scope_variant_id=$v", r => r.GetInt64(0), null, ("$v", variantId));
        Run(tx =>
        {
            DeleteBomRows(boms, tx);
            Db.Exec(c, "DELETE FROM bom_line WHERE variant_id=$v", tx, ("$v", variantId));
            Db.Exec(c, "DELETE FROM size_map WHERE variant_id=$v", tx, ("$v", variantId));
            Db.Exec(c, "DELETE FROM variant WHERE id=$v", tx, ("$v", variantId));
            AuditLog.Write(c, "variant", "Xóa", $"{v.pcode} / {v.code}", $"{boms.Count} BOM kèm theo", null, entityId: variantId, tx: tx);
        });
    }

    // ---------------- BOM ----------------
    public void DeleteBom(long bomId)
    {
        MasterData.Require("xóa BOM");
        var name = Db.Scalar(c, "SELECT name FROM bom WHERE id=$b", null, ("$b", bomId)) as string ?? throw new BusinessException("BOM không tồn tại.");
        var orders = OrdersUsingVersions(VersionsOfBoms(new[] { bomId }));
        if (orders.Count > 0) throw InUse($"BOM {name}", new[] { $"đơn hàng {string.Join(", ", orders.Take(8))} dùng phiên bản của BOM này" });
        Run(tx => { DeleteBomRows(new[] { bomId }, tx); AuditLog.Write(c, "bom", "Xóa", name, null, null, entityId: bomId, tx: tx); });
    }

    public void DeleteBomVersion(long versionId)
    {
        MasterData.Require("xóa phiên bản BOM");
        var v = Db.Query(c, "SELECT b.name, v.version_no, b.id FROM bom_version v JOIN bom b ON b.id=v.bom_id WHERE v.id=$v",
            r => (name: r.GetString(0), no: r.GetInt32(1), bom: r.GetInt64(2)), null, ("$v", versionId)).SingleOrDefault();
        if (v == default) throw new BusinessException("Phiên bản BOM không tồn tại.");
        var orders = OrdersUsingVersions(new[] { versionId });
        if (orders.Count > 0) throw InUse($"phiên bản v{v.no} của BOM {v.name}", new[] { $"đơn hàng {string.Join(", ", orders.Take(8))}" });
        Run(tx =>
        {
            Db.Exec(c, "DELETE FROM bom_line WHERE bom_version_id=$v", tx, ("$v", versionId));
            Db.Exec(c, "DELETE FROM bom_version WHERE id=$v", tx, ("$v", versionId));
            AuditLog.Write(c, "bom", "Xóa phiên bản", $"{v.name} v{v.no}", null, null, entityId: v.bom, tx: tx);
        });
    }

    // ---------------- Khách hàng ----------------
    public void DeleteCustomer(long customerId)
    {
        MasterData.Require("xóa khách hàng");
        var code = Db.Scalar(c, "SELECT code FROM customer WHERE id=$k", null, ("$k", customerId)) as string ?? throw new BusinessException("Khách hàng không tồn tại.");
        var p = ("$k", customerId);
        var uses = new List<string>();
        void Add(long n, string what) { if (n > 0) uses.Add($"{n} {what}"); }
        Add(Count("SELECT COUNT(*) FROM product WHERE customer_id=$k", p), "mã hàng (xóa mã hàng trước)");
        Add(Count("SELECT COUNT(*) FROM material WHERE customer_id=$k", p), "NPL (xóa NPL trước – có nút xóa mọi NPL chưa dùng)");
        Add(Count("SELECT COUNT(*) FROM \"order\" WHERE customer_id=$k", p), "đơn hàng");
        Add(Count("SELECT COUNT(*) FROM stock_doc WHERE customer_id=$k", p), "phiếu kho");
        Add(Count("SELECT COUNT(*) FROM stock_count WHERE customer_id=$k", p), "phiếu kiểm kê");
        Add(Count("SELECT COUNT(*) FROM material_transfer WHERE from_customer_id=$k OR to_customer_id=$k", p), "phiếu chuyển NPL");
        if (uses.Count > 0) throw InUse($"khách hàng {code}", uses);
        Run(tx =>
        {
            Db.Exec(c, "DELETE FROM customer WHERE id=$k", tx, p);
            Db.Exec(c, "DELETE FROM app_setting WHERE key LIKE $a", tx, ("$a", $"%:{customerId}:%"));
            AuditLog.Write(c, "customer", "Xóa", code, null, null, entityId: customerId, tx: tx);
        });
    }

    // ---------------- Nơi xuất / nhận ----------------
    public void DeletePlace(long placeId)
    {
        var code = Db.Scalar(c, "SELECT code FROM place WHERE id=$p", null, ("$p", placeId)) as string ?? throw new BusinessException("Nơi xuất / nhận không tồn tại.");
        var p = ("$p", placeId);
        var uses = new List<string>();
        var docs = Count("SELECT COUNT(*) FROM stock_doc WHERE from_place_id=$p OR to_place_id=$p OR issue_place_id=$p", p);
        if (docs > 0) uses.Add($"{docs} phiếu kho");
        if (Count("SELECT COUNT(*) FROM carry_ledger WHERE place_id=$p", p) > 0) uses.Add("sổ cân đối cấp phát");
        if (Count("SELECT COUNT(*) FROM assignment WHERE place_id=$p", p) > 0) uses.Add("phân công cấp phát");
        if (Count("SELECT COUNT(*) FROM surplus_transfer WHERE from_place_id=$p OR to_place_id=$p", p) > 0) uses.Add("điều chuyển NPL dư");
        if (Count("SELECT COUNT(*) FROM fg_doc WHERE place_id=$p", p) > 0) uses.Add("phiếu nhập thành phẩm");
        if (uses.Count > 0) throw InUse($"nơi {code}", uses);
        Run(tx =>
        {
            Db.Exec(c, "DELETE FROM place WHERE id=$p", tx, p);
            Db.Exec(c, "DELETE FROM app_setting WHERE key=$k OR key=$st OR ((key='place_in_to' OR key='place_out_from') AND value=$v)", tx,
                ("$k", $"place_profile:{placeId}"), ("$st", $"place_stage:{placeId}"), ("$v", placeId.ToString()));
            AuditLog.Write(c, "place", "Xóa", code, null, null, entityId: placeId, tx: tx);
        });
    }

    // ======================= ĐƠN HÀNG, PHIẾU, DỌN DỮ LIỆU =======================

    /// <summary>Tồn kho sau khi bỏ các phiếu: NPL nào âm thì không cho xóa (phiếu khác đã dùng số tồn đó).</summary>
    List<string> NegativeAfterRemoving(IReadOnlyCollection<long> docIds)
    {
        if (docIds.Count == 0) return new();
        var ids = string.Join(",", docIds);
        // cộng bằng decimal (như tồn kho) – không dùng SUM(REAL) để tránh sai số dấu phẩy động
        var set = docIds.ToHashSet();
        return Db.Query(c, $@"SELECT m.code,t.doc_id,t.qty_signed FROM stock_txn t JOIN material m ON m.id=t.material_id
                              WHERE t.material_id IN (SELECT material_id FROM stock_txn WHERE doc_id IN ({ids}))",
                r => (code: r.GetString(0), doc: r.GetInt64(1), q: Db.D(r.GetString(2))))
            .GroupBy(x => x.code).Select(g => (code: g.Key, after: g.Where(x => !set.Contains(x.doc)).Sum(x => x.q)))
            .Where(x => x.after < 0).OrderBy(x => x.code).Select(x => $"{x.code}: tồn còn {AuditLog.N(x.after)}").ToList();
    }

    void DeleteDocRows(IReadOnlyCollection<long> docIds, SqliteTransaction tx)
    {
        if (docIds.Count == 0) return;
        var ids = string.Join(",", docIds);
        // Không xóa giao dịch thuộc kỳ đã khóa sổ (số liệu kỳ đó phải cố định)
        if (PeriodLockService.LockedUntil(c, tx) is DateTime lk)
        {
            var locked = Db.Query(c, $"SELECT DISTINCT d.doc_no FROM stock_txn t JOIN stock_doc d ON d.id=t.doc_id WHERE t.doc_id IN ({ids}) AND t.created_at<$c",
                r => r.GetString(0), tx, ("$c", Db.Date(lk.Date.AddDays(1))));
            if (locked.Count > 0) throw new BusinessException($"Không xóa được: phiếu {string.Join(", ", locked.Take(10))} thuộc kỳ đã khóa sổ (đến {lk:dd/MM/yyyy}). Dùng hủy phiếu (phiếu đảo) hoặc nhờ quản lý mở khóa sổ.");
        }
        Db.Exec(c, $"UPDATE stock_doc SET ref_doc_id=NULL WHERE ref_doc_id IN ({ids})", tx);
        foreach (var t in new[] { "issue_qty", "issue_set", "stock_txn", "stock_doc_line" }) Db.Exec(c, $"DELETE FROM {t} WHERE doc_id IN ({ids})", tx);
        Db.Exec(c, $"DELETE FROM carry_ledger WHERE doc_id IN ({ids})", tx);
        Db.Exec(c, $"UPDATE stock_doc SET cancelled_by=NULL WHERE cancelled_by IN ({ids})", tx);
        Db.Exec(c, $"DELETE FROM stock_doc WHERE id IN ({ids})", tx);
    }

    /// <summary>
    /// Bản Khách hàng không xóa vật lý chứng từ ĐÃ XÁC NHẬN (nguyên tắc 2.4.5: chứng từ đã xác nhận là khóa, sửa bằng phiếu đảo có lịch sử).
    /// Bản Quản trị vẫn xóa được (dọn dữ liệu chạy thử, lý do + PIN + sao lưu như cũ). Phiếu nháp luôn xóa được.
    /// </summary>
    void RequireCanDeleteConfirmed(int confirmed, string what)
    {
        if (confirmed > 0 && MasterData.Bound)
            throw new BusinessException($"Bản Khách hàng không xóa {what} đã xác nhận ({confirmed} phiếu): chứng từ đã xác nhận là khóa. " +
                "Dùng \"Hủy phiếu đã xác nhận\" (phiếu đảo, có lịch sử); muốn xóa hẳn dữ liệu chạy thử, dùng bản Quản trị.");
    }

    int ConfirmedAmong(IEnumerable<long> ids)
    {
        var l = ids.ToList();
        return l.Count == 0 ? 0 : Db.Query(c, $"SELECT COUNT(*) FROM stock_doc WHERE id IN ({string.Join(",", l)}) AND status='CONFIRMED'", r => r.GetInt32(0)).Single();
    }

    public sealed record OrderDeleteInfo(string OrderNo, int Confirmed, int Drafts, List<string> Blocks);

    /// <summary>Đơn có gì: số phiếu xuất / trả đã xác nhận, phiếu nháp, và lý do chặn (điều chuyển dư với đơn khác, tồn âm).</summary>
    public OrderDeleteInfo OrderInfo(long orderId, IReadOnlyCollection<long>? alsoDeleting = null)
    {
        var no = Db.Scalar(c, "SELECT order_no FROM \"order\" WHERE id=$o", null, ("$o", orderId)) as string ?? throw new BusinessException("Đơn hàng không tồn tại.");
        var docs = OrderDocs(orderId);
        var confirmed = Db.Query(c, $"SELECT COUNT(*) FROM stock_doc WHERE id IN ({(docs.Count == 0 ? "0" : string.Join(",", docs))}) AND status='CONFIRMED'", r => r.GetInt32(0)).Single();
        var blocks = new List<string>();
        var set = new HashSet<long>(alsoDeleting ?? Array.Empty<long>()) { orderId };
        foreach (var (doc, other) in Db.Query(c, @"SELECT s.doc_no, CASE WHEN s.from_order_id=$o THEN s.to_order_id ELSE s.from_order_id END FROM surplus_transfer s
                                                   WHERE (s.from_order_id=$o OR s.to_order_id=$o)", r => (r.GetString(0), r.GetInt64(1)), null, ("$o", orderId)))
            if (!set.Contains(other))
                blocks.Add($"điều chuyển NPL dư {doc} với đơn {Db.Scalar(c, "SELECT order_no FROM \"order\" WHERE id=$x", null, ("$x", other))} (xóa đơn đó cùng lúc hoặc giữ lại)");
        var neg = NegativeAfterRemoving(docs);
        if (neg.Count > 0) blocks.Add("xóa phiếu của đơn làm tồn kho âm: " + string.Join(", ", neg));
        var fg = Db.Scalar(c, "SELECT COUNT(*) FROM fg_doc WHERE order_id=$o", null, ("$o", orderId)) is long n ? (int)n : 0;   // phiếu kho thành phẩm: ghi sổ luôn = đã xác nhận
        return new(no, confirmed + fg, docs.Count - confirmed, blocks);
    }

    /// <summary>Phiếu thuộc luồng đơn: cấp phát, xuất bù, trả, hủy (đảo). Phiếu nhập gắn đơn KHÔNG thuộc – chỉ bỏ liên kết.</summary>
    List<long> OrderDocs(long orderId) =>
        Db.Query(c, "SELECT id FROM stock_doc WHERE order_id=$o AND type IN ('OUT','RETURN')", r => r.GetInt64(0), null, ("$o", orderId));

    /// <summary>
    /// Xóa đơn hàng. Chưa có phiếu đã xác nhận: xóa luôn (kèm phiếu nháp). Có phiếu đã xác nhận: chỉ xóa khi withConfirmedDocs
    /// (giao diện yêu cầu lý do + PIN quản lý và sao lưu trước): xóa kèm phiếu cấp / bù / trả của đơn, tồn kho hoàn lại theo.
    /// Phiếu nhập có gắn đơn được giữ, chỉ bỏ liên kết. Chặn nếu có điều chuyển dư với đơn khác hoặc tồn kho bị âm.
    /// </summary>
    public void DeleteOrder(long orderId, bool withConfirmedDocs = false, string? reason = null, IReadOnlyCollection<long>? alsoDeleting = null)
    {
        var info = OrderInfo(orderId, alsoDeleting);
        if (info.Blocks.Count > 0) throw InUse($"đơn hàng {info.OrderNo}", info.Blocks);
        RequireCanDeleteConfirmed(info.Confirmed, $"đơn hàng {info.OrderNo} (kèm phiếu)");
        if (info.Confirmed > 0 && !withConfirmedDocs)
            throw new ConfirmedDocsException($"Đơn hàng {info.OrderNo} đã có {info.Confirmed} phiếu xuất / trả / kho thành phẩm đã xác nhận. Xóa đơn sẽ xóa kèm các phiếu này và hoàn lại tồn kho.", info.Confirmed);
        var docs = OrderDocs(orderId);
        Run(tx =>
        {
            DeleteDocRows(docs, tx);
            Db.Exec(c, "UPDATE stock_doc SET order_id=NULL WHERE order_id=$o", tx, ("$o", orderId));
            Db.Exec(c, "DELETE FROM carry_ledger WHERE order_id=$o", tx, ("$o", orderId));
            Db.Exec(c, "DELETE FROM loss_writeoff WHERE order_id=$o", tx, ("$o", orderId));
            Db.Exec(c, "DELETE FROM surplus_transfer_line WHERE transfer_id IN (SELECT id FROM surplus_transfer WHERE from_order_id=$o OR to_order_id=$o)", tx, ("$o", orderId));
            Db.Exec(c, "DELETE FROM surplus_transfer WHERE from_order_id=$o OR to_order_id=$o", tx, ("$o", orderId));
            Db.Exec(c, "DELETE FROM assignment_line WHERE assignment_id IN (SELECT id FROM assignment WHERE order_id=$o)", tx, ("$o", orderId));
            foreach (var t in new[] { "assignment", "reservation", "order_snapshot", "order_variant_qty", "order_line" }) Db.Exec(c, $"DELETE FROM {t} WHERE order_id=$o", tx, ("$o", orderId));
            Db.Exec(c, "DELETE FROM app_setting WHERE key=$k", tx, ("$k", $"close_tolerated:{orderId}"));
            Db.Exec(c, "DELETE FROM fg_pack_line WHERE pack_id IN (SELECT id FROM fg_pack WHERE order_id=$o)", tx, ("$o", orderId));
            Db.Exec(c, "DELETE FROM fg_pack WHERE order_id=$o", tx, ("$o", orderId));
            Db.Exec(c, "DELETE FROM fg_line WHERE doc_id IN (SELECT id FROM fg_doc WHERE order_id=$o)", tx, ("$o", orderId));
            Db.Exec(c, "DELETE FROM fg_doc WHERE order_id=$o", tx, ("$o", orderId));
            Db.Exec(c, "DELETE FROM order_delivery_line WHERE delivery_id IN (SELECT id FROM order_delivery WHERE order_id=$o)", tx, ("$o", orderId));
            Db.Exec(c, "DELETE FROM order_delivery WHERE order_id=$o", tx, ("$o", orderId));
            Db.Exec(c, "DELETE FROM \"order\" WHERE id=$o", tx, ("$o", orderId));
            AuditLog.Write(c, "order", "Xóa", info.OrderNo, info.Confirmed > 0 ? $"kèm {info.Confirmed} phiếu đã xác nhận, {info.Drafts} phiếu nháp" : $"{info.Drafts} phiếu nháp", null, reason, orderId, tx);
        });
    }

    /// <summary>
    /// Xóa hẳn một phiếu không thuộc luồng đơn (phiếu nhập, điều chỉnh, chuyển NPL giữa khách hàng – xóa cả cặp phiếu).
    /// Đã xác nhận thì tồn kho hoàn lại; chặn nếu làm tồn âm. Phiếu cấp / bù / trả của đơn: dùng Hủy phiếu (đảo) hoặc xóa đơn hàng.
    /// </summary>
    public void DeleteDoc(long docId, string? reason = null)
    {
        var d = Db.Query(c, "SELECT doc_no, type, order_id, status, COALESCE(kind,'') FROM stock_doc WHERE id=$i",
            r => (no: r.GetString(0), type: r.GetString(1), order: r.IsDBNull(2) ? (long?)null : r.GetInt64(2), status: r.GetString(3), kind: r.GetString(4)), null, ("$i", docId)).SingleOrDefault();
        if (d == default) throw new BusinessException("Phiếu không tồn tại.");
        if (d.order is not null && d.type is "OUT" or "RETURN")
            throw new BusinessException($"Phiếu {d.no} thuộc đơn hàng: dùng \"Hủy phiếu đã xác nhận\" (lập phiếu đảo) hoặc xóa cả đơn hàng.");
        RequireCanDeleteConfirmed(d.status == "CONFIRMED" ? 1 : 0, $"phiếu {d.no}");
        var docs = new List<long> { docId };
        var transfer = Db.Query(c, "SELECT id, out_doc_id, in_doc_id FROM material_transfer WHERE out_doc_id=$i OR in_doc_id=$i", r => (id: r.GetInt64(0), o: r.GetInt64(1), i: r.GetInt64(2)), null, ("$i", docId)).SingleOrDefault();
        if (transfer != default) docs = new() { transfer.o, transfer.i };
        // Phiếu đã hủy bằng phiếu đảo: xóa cả cặp (chỉ xóa phiếu gốc thì giao dịch đảo ở lại, tồn bị trừ hai lần)
        docs.AddRange(Db.Query(c, $"SELECT cancelled_by FROM stock_doc WHERE id IN ({string.Join(",", docs)}) AND cancelled_by IS NOT NULL", r => r.GetInt64(0)).Where(x => !docs.Contains(x)).ToList());
        var refs = Db.Query(c, $"SELECT doc_no FROM stock_doc WHERE ref_doc_id IN ({string.Join(",", docs)}) AND id NOT IN ({string.Join(",", docs)})", r => r.GetString(0));
        if (refs.Count > 0) throw InUse($"phiếu {d.no}", new[] { $"phiếu {string.Join(", ", refs)} gắn với phiếu này" });
        var neg = NegativeAfterRemoving(docs);
        if (neg.Count > 0) throw InUse($"phiếu {d.no}", new[] { "số tồn của phiếu đã được dùng (xóa sẽ làm tồn âm): " + string.Join(", ", neg) });
        Run(tx =>
        {
            if (transfer != default)
            {
                Db.Exec(c, "DELETE FROM material_transfer_line WHERE transfer_id=$t", tx, ("$t", transfer.id));
                Db.Exec(c, "DELETE FROM material_transfer WHERE id=$t", tx, ("$t", transfer.id));
            }
            DeleteDocRows(docs, tx);
            AuditLog.Write(c, "stock_doc", "Xóa hẳn", d.no, d.status == "CONFIRMED" ? "đã xác nhận – hoàn lại tồn kho" : "nháp", null, reason, docId, tx);
        });
    }

    /// <summary>Xóa phiếu kiểm kê (nháp hoặc đã chốt). Phiếu điều chỉnh tồn do kiểm kê tạo ra là phiếu riêng – xóa bằng "Xóa hẳn phiếu" nếu cần.</summary>
    public void DeleteCount(long countId, string? reason = null)
    {
        var no = Db.Scalar(c, "SELECT doc_no FROM stock_count WHERE id=$i", null, ("$i", countId)) as string ?? throw new BusinessException("Phiếu kiểm kê không tồn tại.");
        Run(tx =>
        {
            Db.Exec(c, "DELETE FROM stock_count_line WHERE count_id=$i", tx, ("$i", countId));
            Db.Exec(c, "DELETE FROM stock_count WHERE id=$i", tx, ("$i", countId));
            AuditLog.Write(c, "stock_count", "Xóa", no, null, null, reason, countId, tx);
        });
    }

    public sealed record PurgeInfo(string Title, int Orders, int OrderDocs, int OtherDocs, int Counts, int Products, int Materials, List<string> Blocks);

    List<long> CustomerOtherDocs(long customerId) =>
        Db.Query(c, @"SELECT DISTINCT d.id FROM stock_doc d WHERE (d.customer_id=$k OR d.id IN (SELECT l.doc_id FROM stock_doc_line l JOIN material m ON m.id=l.material_id WHERE m.customer_id=$k))
                      AND NOT (d.order_id IS NOT NULL AND d.type IN ('OUT','RETURN'))", r => r.GetInt64(0), null, ("$k", customerId));

    public PurgeInfo CustomerPurgeInfo(long customerId)
    {
        var code = Db.Scalar(c, "SELECT code FROM customer WHERE id=$k", null, ("$k", customerId)) as string ?? throw new BusinessException("Khách hàng không tồn tại.");
        var orders = Db.Query(c, "SELECT id FROM \"order\" WHERE customer_id=$k", r => r.GetInt64(0), null, ("$k", customerId));
        var blocks = new List<string>();
        foreach (var o in orders) blocks.AddRange(OrderInfo(o, orders).Blocks.Where(b => !b.StartsWith("xóa phiếu của đơn làm tồn kho âm")));
        foreach (var t in Db.Query(c, "SELECT doc_no FROM material_transfer WHERE (from_customer_id=$k) <> (to_customer_id=$k)", r => r.GetString(0), null, ("$k", customerId)))
            blocks.Add($"phiếu chuyển NPL {t} với khách hàng khác (xóa sẽ đổi tồn của khách hàng kia) – xóa phiếu chuyển đó trước nếu chắc chắn");
        var orderDocs = orders.Sum(o => OrderDocs(o).Count);
        return new($"khách hàng {code}", orders.Count, orderDocs, CustomerOtherDocs(customerId).Count,
            (int)Count("SELECT COUNT(*) FROM stock_count WHERE customer_id=$k OR id IN (SELECT l.count_id FROM stock_count_line l JOIN material m ON m.id=l.material_id WHERE m.customer_id=$k)", ("$k", customerId)),
            (int)Count("SELECT COUNT(*) FROM product WHERE customer_id=$k", ("$k", customerId)), (int)Count("SELECT COUNT(*) FROM material WHERE customer_id=$k", ("$k", customerId)), blocks);
    }

    /// <summary>Xóa TOÀN BỘ dữ liệu của một khách hàng: đơn (kèm phiếu), phiếu nhập / điều chỉnh, kiểm kê, mã hàng (kèm BOM), NPL, khách hàng.</summary>
    public void PurgeCustomer(long customerId, string reason)
    {
        using var _unlock = MasterData.Unlock();   // dọn dữ liệu: được xóa cả dữ liệu khai báo
        var info = CustomerPurgeInfo(customerId);
        if (info.Blocks.Count > 0) throw InUse(info.Title, info.Blocks);
        RequireCanDeleteConfirmed(ConfirmedAmong(Db.Query(c, "SELECT id FROM \"order\" WHERE customer_id=$k", r => r.GetInt64(0), null, ("$k", customerId)).SelectMany(OrderDocs).Concat(CustomerOtherDocs(customerId))), info.Title);
        var orders = Db.Query(c, "SELECT id FROM \"order\" WHERE customer_id=$k", r => r.GetInt64(0), null, ("$k", customerId));
        foreach (var o in orders)
        {
            var docs = OrderDocs(o);
            Run(tx => { DeleteDocRows(docs, tx); });   // tồn của khách hàng sẽ về 0 khi xóa hết phiếu, nên không xét âm từng đơn
            DeleteOrder(o, true, reason, orders);
        }
        var other = CustomerOtherDocs(customerId);
        Run(tx =>
        {
            foreach (var t in Db.Query(c, "SELECT id FROM material_transfer WHERE from_customer_id=$k AND to_customer_id=$k", r => r.GetInt64(0), tx, ("$k", customerId)))
            {
                Db.Exec(c, "DELETE FROM material_transfer_line WHERE transfer_id=$t", tx, ("$t", t));
                Db.Exec(c, "DELETE FROM material_transfer WHERE id=$t", tx, ("$t", t));
            }
            DeleteDocRows(other, tx);
            var counts = Db.Query(c, "SELECT id FROM stock_count WHERE customer_id=$k OR id IN (SELECT l.count_id FROM stock_count_line l JOIN material m ON m.id=l.material_id WHERE m.customer_id=$k)", r => r.GetInt64(0), tx, ("$k", customerId));
            foreach (var ct in counts) { Db.Exec(c, "DELETE FROM stock_count_line WHERE count_id=$i", tx, ("$i", ct)); Db.Exec(c, "DELETE FROM stock_count WHERE id=$i", tx, ("$i", ct)); }
            Db.Exec(c, "DELETE FROM reservation WHERE material_id IN (SELECT id FROM material WHERE customer_id=$k)", tx, ("$k", customerId));
        });
        foreach (var p in Db.Query(c, "SELECT id FROM product WHERE customer_id=$k", r => r.GetInt64(0), null, ("$k", customerId))) DeleteProduct(p);
        DeleteUnusedMaterials(customerId);
        DeleteCustomer(customerId);
        AuditLog.Write(c, "customer", "Dọn toàn bộ dữ liệu", info.Title, $"{info.Orders} đơn, {info.OrderDocs + info.OtherDocs} phiếu, {info.Counts} kiểm kê, {info.Products} mã hàng, {info.Materials} NPL", null, reason);
    }

    public PurgeInfo ProductPurgeInfo(long productId)
    {
        var code = Db.Scalar(c, "SELECT code FROM product WHERE id=$p", null, ("$p", productId)) as string ?? throw new BusinessException("Mã hàng không tồn tại.");
        var orders = Db.Query(c, "SELECT id FROM \"order\" WHERE product_id=$p", r => r.GetInt64(0), null, ("$p", productId));
        var blocks = orders.SelectMany(o => OrderInfo(o, orders).Blocks).Distinct().ToList();
        return new($"mã hàng {code}", orders.Count, orders.Sum(o => OrderDocs(o).Count), 0, 0, 1, 0, blocks);
    }

    /// <summary>Xóa mã hàng kèm mọi đơn hàng (và phiếu cấp / bù / trả của các đơn), chủng loại, BOM.</summary>
    public void PurgeProduct(long productId, string reason)
    {
        using var _unlock = MasterData.Unlock();   // dọn dữ liệu: được xóa cả dữ liệu khai báo
        var info = ProductPurgeInfo(productId);
        if (info.Blocks.Count > 0) throw InUse(info.Title, info.Blocks);
        RequireCanDeleteConfirmed(ConfirmedAmong(Db.Query(c, "SELECT id FROM \"order\" WHERE product_id=$p", r => r.GetInt64(0), null, ("$p", productId)).SelectMany(OrderDocs)), info.Title);
        var orders = Db.Query(c, "SELECT id FROM \"order\" WHERE product_id=$p", r => r.GetInt64(0), null, ("$p", productId));
        foreach (var o in orders) DeleteOrder(o, true, reason, orders);
        DeleteProduct(productId);
    }
}

/// <summary>Đơn có phiếu đã xác nhận: giao diện hỏi lý do + PIN quản lý rồi gọi lại với withConfirmedDocs.</summary>
public sealed class ConfirmedDocsException(string message, int count) : BusinessException(message)
{
    public int Count { get; } = count;
}
