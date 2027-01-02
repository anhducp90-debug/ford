using System.Text.Json;
using Microsoft.Data.Sqlite;
using QuanLyNPL.Core;

namespace QuanLyNPL.Data;

/// <summary>Đơn đang mở còn tính theo BOM cũ. Drafts = số phiếu cấp nháp sẽ được tính lại khi áp dụng.</summary>
public sealed record OutdatedOrder(long OrderId, string OrderNo, string ProductCode, IReadOnlyList<string> Changes, int Drafts)
{
    public string Text => string.Join("; ", Changes);
}

/// <summary>
/// Áp dụng BOM mới cho đơn đang mở (mục 84). Sửa BOM tạo phiên bản mới; đơn đã lập giữ bản chụp cũ cho tới khi áp dụng, nên:
/// phần mềm phải chỉ ra đơn nào đang dùng BOM cũ và cho áp dụng một lần bấm. Số lượng đơn và phiếu đã xác nhận không đổi;
/// phần chưa cấp và phiếu cấp nháp tính theo BOM mới.
/// </summary>
public sealed class BomApplyService(SqliteConnection c, OrderService orders, StockService stock, IssueService issue)
{
    /// <summary>Các đơn ĐANG MỞ chưa dùng phiên bản BOM mới nhất (lọc theo mã hàng / một đơn).</summary>
    public List<OutdatedOrder> Outdated(long? productId = null, long? orderId = null)
    {
        var open = Db.Query(c, @"SELECT o.id,o.order_no,o.product_id,p.code FROM ""order"" o JOIN product p ON p.id=o.product_id
                                 WHERE o.status='OPEN' AND ($p IS NULL OR o.product_id=$p) AND ($o IS NULL OR o.id=$o) ORDER BY o.id",
            r => (id: r.GetInt64(0), no: r.GetString(1), prod: r.GetInt64(2), code: r.GetString(3)), null, ("$p", productId), ("$o", orderId));
        var res = new List<OutdatedOrder>();
        foreach (var g in open.GroupBy(x => x.prod))
        {
            var latest = Db.Query(c, @"SELECT b.id,b.name,v.id,v.version_no FROM bom b JOIN bom_version v ON v.bom_id=b.id
                                       WHERE b.product_id=$p AND v.version_no=(SELECT MAX(version_no) FROM bom_version WHERE bom_id=b.id) ORDER BY b.id",
                r => (bom: r.GetInt64(0).ToString(), name: r.GetString(1), vid: r.GetInt64(2), no: r.GetInt32(3)), null, ("$p", g.Key));
            foreach (var o in g)
            {
                var now = orders.LoadSnapshot(o.id).Boms.ToDictionary(b => b.Id);
                var ch = latest.Where(l => now.GetValueOrDefault(l.bom)?.VersionId != l.vid)
                    .Select(l => now.GetValueOrDefault(l.bom)?.VersionNo is int old ? $"{l.name}: v{old} → v{l.no}" : $"{l.name}: mới khai (v{l.no})").ToList();
                if (ch.Count > 0) res.Add(new(o.id, o.no, o.code, ch, Drafts(o.id).Count));
            }
        }
        return res;
    }

    List<(long Id, string No, string? Over)> Drafts(long orderId) =>
        Db.Query(c, "SELECT id,doc_no,over_reason FROM stock_doc WHERE order_id=$o AND type='OUT' AND status='DRAFT' AND scope IS NOT NULL AND ref_doc_id IS NULL ORDER BY id",
            r => (r.GetInt64(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2)), null, ("$o", orderId));

    /// <summary>
    /// Áp dụng BOM mới nhất cho một đơn: bản chụp mới (giữ chủng loại và SL/bộ của đơn), tính lại phiếu cấp nháp, ghi nhật ký – một giao dịch.
    /// BOM mới làm đơn thiếu dữ liệu hơn trước thì từ chối, đơn giữ nguyên. Thực cấp đã nhập trên phiếu nháp được giữ.
    /// </summary>
    public void Apply(long orderId)
    {
        OrderService.RequireOpen(c, orderId);
        var x = Outdated(orderId: orderId).SingleOrDefault() ?? throw new BusinessException("Đơn đã dùng BOM mới nhất.");
        var old = orders.LoadSnapshot(orderId); var lines = orders.LoadLines(orderId);
        var prod = Convert.ToInt64(Db.Scalar(c, "SELECT product_id FROM \"order\" WHERE id=$o", null, ("$o", orderId)));
        var vars = old.Variants.Select(v => v.Code).ToHashSet();
        var built = orders.BuildSnapshot(prod);
        var snap = new OrderSnapshot(old.Variants, built.Maps.Where(m => vars.Contains(m.Variant)).ToList(),
            built.Boms.Where(b => b.ScopeVariant is null || vars.Contains(b.ScopeVariant)).ToList());
        var before = OrderService.Calculate(old, lines); var after = OrderService.Calculate(snap, lines);
        var had = before.Issues.Select(i => i.Message).ToHashSet();
        var worse = after.Issues.Select(i => i.Message).Where(m => !had.Contains(m)).Distinct().ToList();
        if (worse.Count > 0) throw new BusinessException($"Đơn {x.OrderNo}: BOM mới chưa đủ dữ liệu, chưa áp dụng (đơn giữ BOM cũ):\n" + string.Join("\n", worse));

        using var tx = Db.Begin(c, deferred: false);
        Db.Exec(c, "INSERT INTO order_snapshot(order_id,created_at,config_json) VALUES($o,$t,$j)", tx,
            ("$o", orderId), ("$t", Db.Date(DateTime.Now)), ("$j", JsonSerializer.Serialize(snap)));
        var mats = before.TotalByMaterial.Keys.Union(after.TotalByMaterial.Keys).OrderBy(m => m, StringComparer.Ordinal)
            .Select(m => (m, d: after.TotalByMaterial.GetValueOrDefault(m) - before.TotalByMaterial.GetValueOrDefault(m))).Where(v => v.d != 0);
        var qty = OrderService.LinesText(lines, old);
        AuditLog.Write(c, "order", "Điều chỉnh", x.OrderNo, qty, qty + " · áp dụng BOM mới · chênh lệch: " + string.Join("; ", mats.Select(v => $"{v.m} {AuditLog.Signed(v.d)}")),
            "Áp dụng BOM mới: " + x.Text, orderId, tx);
        foreach (var d in Drafts(orderId)) Recalculate(d.Id, d.No, d.Over, tx);
        tx.Commit();
        issue.ReconcileOverOrder(orderId);
    }

    void Recalculate(long docId, string no, string? over, SqliteTransaction tx)
    {
        var entered = Db.Query(c, "SELECT material_id,qty FROM stock_doc_line WHERE doc_id=$d AND subst_of IS NULL AND entered=1", r => (m: r.GetInt64(0), q: r.GetString(1)), tx, ("$d", docId));
        var all = IssueService.DocCells(c, docId);
        var sets = all.Where(x => x.Variant == IssueScopes.SetObject).Select(x => new OrderLine(x.Size, x.Qty)).ToList();
        try { issue.UpdateIssueDraftCells(docId, all.Where(x => x.Variant != IssueScopes.SetObject).ToList(), sets.Count == 0 ? null : sets, over); }
        catch (BusinessException ex) { throw new BusinessException($"Phiếu nháp {no} không tính lại được theo BOM mới – xác nhận hoặc hủy phiếu này rồi áp dụng lại:\n{ex.Message}"); }
        foreach (var (m, q) in entered)
            Db.Exec(c, "UPDATE stock_doc_line SET qty=$q, entered=1 WHERE doc_id=$d AND material_id=$m AND subst_of IS NULL", tx, ("$q", q), ("$d", docId), ("$m", m));
        // dòng NPL thay thế trỏ vào NPL gốc không còn trong BOM mới: không tự bỏ – để người dùng quyết định
        if (Convert.ToInt64(Db.Scalar(c, @"SELECT COUNT(*) FROM stock_doc_line s WHERE s.doc_id=$d AND s.subst_of IS NOT NULL
                AND NOT EXISTS(SELECT 1 FROM stock_doc_line l WHERE l.doc_id=s.doc_id AND l.subst_of IS NULL AND l.material_id=s.subst_of)", tx, ("$d", docId))) > 0)
            throw new BusinessException($"Phiếu nháp {no} có NPL thay thế cho NPL không còn trong BOM mới – bỏ dòng thay thế đó rồi áp dụng lại.");
    }
}
