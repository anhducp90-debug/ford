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
            "\nDữ liệu đã phát sinh phải giữ để đối chiếu. Dùng \"Ngừng sử dụng\" để ẩn khỏi các danh sách chọn.");

    void Run(Action<SqliteTransaction> work)
    {
        using var tx = c.BeginTransaction();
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
        var name = Db.Scalar(c, "SELECT name FROM bom WHERE id=$b", null, ("$b", bomId)) as string ?? throw new BusinessException("BOM không tồn tại.");
        var orders = OrdersUsingVersions(VersionsOfBoms(new[] { bomId }));
        if (orders.Count > 0) throw InUse($"BOM {name}", new[] { $"đơn hàng {string.Join(", ", orders.Take(8))} dùng phiên bản của BOM này" });
        Run(tx => { DeleteBomRows(new[] { bomId }, tx); AuditLog.Write(c, "bom", "Xóa", name, null, null, entityId: bomId, tx: tx); });
    }

    public void DeleteBomVersion(long versionId)
    {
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
        if (uses.Count > 0) throw InUse($"nơi {code}", uses);
        Run(tx =>
        {
            Db.Exec(c, "DELETE FROM place WHERE id=$p", tx, p);
            Db.Exec(c, "DELETE FROM app_setting WHERE key=$k OR ((key='place_in_to' OR key='place_out_from') AND value=$v)", tx, ("$k", $"place_profile:{placeId}"), ("$v", placeId.ToString()));
            AuditLog.Write(c, "place", "Xóa", code, null, null, entityId: placeId, tx: tx);
        });
    }
}
