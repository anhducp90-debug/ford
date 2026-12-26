using Microsoft.Data.Sqlite;
using QuanLyNPL.Core;

namespace QuanLyNPL.Data;

/// <summary>Chi tiết cắt theo vị trí.</summary>
public sealed partial class IssueService
{
    // ---------------- Chi tiết cắt theo vị trí ----------------

    /// <summary>
    /// Chi tiết cắt / cấp theo vị trí của một phiếu cấp: từ số lượng sản phẩm theo size của phiếu và phiên bản BOM đơn đã chụp,
    /// mỗi (NPL, vị trí, chủng loại, quy cách) một dòng – vd. "Khóa cuộn #5 · Túi sườn · 2 × 30 cm · 200 SP → 400 đoạn".
    /// Kích thước khác nhau theo size thì tách dòng (vd. nách 43 cm cho chiều cao 176, 45 cm cho 182).
    /// </summary>
    public List<CutRow> CutList(long docId)
    {
        var orderId = Db.Scalar(c, "SELECT order_id FROM stock_doc WHERE id=$i", null, ("$i", docId)) is long o ? o : 0;
        if (orderId == 0) return new();
        var qty = DocQuantities(docId).Where(r => r.Qty > 0).ToList();
        if (qty.Count == 0) return new();
        var snap = orders.LoadSnapshot(orderId);
        var types = BomTypes(snap);
        // Số lượng × kích thước lấy từ đúng phiên bản BOM đơn đã chụp (phiên bản không sửa được)
        var detail = new Dictionary<long, Dictionary<(string, string, string), (decimal? q, decimal? d, string? u)>>();
        (decimal? q, decimal? d, string? u) Det(long vid, string mat, string size, string part)
        {
            if (!detail.TryGetValue(vid, out var map))
                detail[vid] = map = Db.Query(c, "SELECT m.code,l.size_code,l.part,l.qty,l.dim,l.dim_unit FROM bom_line l JOIN material m ON m.id=l.material_id WHERE l.bom_version_id=$v",
                        r => (k: (r.GetString(0), r.GetString(1), r.GetString(2)), v: (r.IsDBNull(3) ? (decimal?)null : Db.D(r.GetString(3)), r.IsDBNull(4) ? (decimal?)null : Db.D(r.GetString(4)), r.IsDBNull(5) ? null : r.GetString(5))),
                        null, ("$v", vid))
                    .GroupBy(x => x.k).ToDictionary(g => g.Key, g => g.First().v);
            return map.GetValueOrDefault((mat, size, part));
        }
        var order = MaterialOrder(snap, qty.Select(q => q.Type).Distinct().ToList(), types);
        var entries = new List<(string mat, string part, string variant, decimal? q, decimal? d, string? u, decimal per, string size, decimal products, int seq)>();
        var seq = 0;
        foreach (var r in qty)
        {
            var isSet = r.Object == IssueScopes.SetObject;
            var bs = snap.Boms.Where(b => b.VersionId is not null && types.GetValueOrDefault(b.Id) == r.Type
                && (isSet ? b.PerSet : !b.PerSet && (b.ScopeVariant == r.Object || b.ScopeVariant is null)));
            foreach (var b in bs)
                foreach (var g in b.Lines.Where(l => isSet || l.Variant is null || l.Variant == r.Object).GroupBy(l => (l.Material, Part: l.Part ?? "")))
                {
                    var ranked = g.Select(l => (l, rk: BomScope.Rank(l.Size, r.Size))).Where(x => x.rk >= 0).ToList();
                    if (ranked.Count == 0) continue;   // không dùng ở size này
                    var best = ranked.Min(x => x.rk);
                    foreach (var (l, _) in ranked.Where(x => x.rk == best))
                    {
                        var (dq, dd, du) = Det(b.VersionId!.Value, l.Material, l.Size, g.Key.Part);
                        entries.Add((l.Material, g.Key.Part, isSet ? "Bộ" : r.Object, dq, dd, du, l.Usage, r.Size, r.Qty, seq++));
                    }
                }
        }
        var mats = new Queries(c).Materials().ToDictionary(m => m.Code);
        // Trong một NPL: gom theo vị trí (thứ tự khai báo), rồi chủng loại, rồi kích thước tăng dần
        var partSeq = entries.GroupBy(e => (e.mat, e.part)).ToDictionary(g => g.Key, g => g.Min(e => e.seq));
        return entries.GroupBy(e => (e.mat, e.part, e.variant, e.q, e.d, e.u, e.per))
            .OrderBy(g => order.IndexOf(g.Key.mat) is var i && i >= 0 ? i : int.MaxValue).ThenBy(g => g.Key.mat, StringComparer.Ordinal)
            .ThenBy(g => partSeq[(g.Key.mat, g.Key.part)]).ThenBy(g => g.Key.variant, StringComparer.Ordinal).ThenBy(g => g.Key.d ?? g.Key.per)
            .Select(g =>
            {
                var products = g.Sum(e => e.products);
                var m = mats.GetValueOrDefault(g.Key.mat);
                var sizes = string.Join(", ", g.GroupBy(e => e.size).Select(z => $"{z.Key}: {AuditLog.N(z.Sum(e => e.products))}"));
                return new CutRow(g.Key.mat, m?.Name ?? g.Key.mat, m?.Unit ?? "", g.Key.part, g.Key.variant, g.Key.q, g.Key.d, g.Key.u, g.Key.per,
                    products, g.Key.q is decimal pq ? products * pq : 0m, Math.Round(g.Sum(e => e.products * e.per), 4), sizes) { BySize = g.GroupBy(e => e.size).ToDictionary(z => z.Key, z => z.Sum(e => e.products)) };
            }).ToList();
    }

    /// <summary>Thứ tự NPL theo BOM (thứ tự khai báo) của các loại BOM trên phiếu – dùng để xếp dòng phiếu cấp.</summary>
    List<string> MaterialOrder(OrderSnapshot snap, IReadOnlyList<string> docTypes, Dictionary<string, string?> types)
    {
        var res = new List<string>();
        foreach (var t in IssueScopes.Types.Where(docTypes.Contains))
            foreach (var b in snap.Boms.Where(b => types.GetValueOrDefault(b.Id) == t).OrderBy(b => b.PerSet ? 0 : 1))
                foreach (var l in b.Lines) if (!res.Contains(l.Material)) res.Add(l.Material);
        return res;
    }

    /// <summary>Thứ tự NPL của phiếu cấp theo BOM (NPL không có trong BOM xếp cuối theo mã).</summary>
    public List<string> MaterialOrder(long docId)
    {
        var d = Db.Query(c, "SELECT order_id, scope FROM stock_doc WHERE id=$i", r => (o: r.IsDBNull(0) ? 0L : r.GetInt64(0), s: r.IsDBNull(1) ? null : r.GetString(1)), null, ("$i", docId)).SingleOrDefault();
        if (d.o == 0 || d.s is null) return new();
        var snap = orders.LoadSnapshot(d.o);
        var types = IssueScopes.Split(d.s).ToList();
        return MaterialOrder(snap, types.Count > 0 ? types : DocQuantities(docId).Select(q => q.Type).Distinct().ToList(), BomTypes(snap));
    }
}
