using Microsoft.Data.Sqlite;
using QuanLyNPL.Core;

namespace QuanLyNPL.Data;

/// <summary>Số lượng một phiếu cấp phục vụ: đối tượng sản xuất (mã chủng loại, hoặc "(Bộ)" cho BOM theo bộ) × size.</summary>
public sealed record IssueQty(string Object, string Size, decimal Qty);
/// <summary>Một dòng số lượng của phiếu cấp: loại BOM × đối tượng × size.</summary>
public sealed record IssueQtyRow(string Type, string Object, string Size, decimal Qty);

/// <summary>Một dòng "NPL sẽ cấp" xem trước trên màn cấp phát (UX-14): nhu cầu, dư (+) / thiếu (−) phiếu cũ, đề xuất, tồn khả dụng.</summary>
public sealed record IssuePreviewLine(string Material, string Name, string Unit, decimal Demand, decimal Previous, decimal Suggested, decimal Available)
{
    public bool Short => Suggested > Available;
}

/// <summary>
/// Một dòng chi tiết cắt / cấp theo vị trí của phiếu cấp: NPL, vị trí, chủng loại, quy cách mỗi sản phẩm (SL × kích thước),
/// số sản phẩm, số đoạn / chiếc phải cắt / cấp, tổng theo ĐVT tồn (theo định mức, chưa gồm hao hụt) và phân theo size.
/// </summary>
public sealed record CutRow(string Material, string MaterialName, string Unit, string Part, string Variant,
    decimal? PerQty, decimal? Dim, string? DimUnit, decimal PerUsage, decimal Products, decimal Pieces, decimal Usage, string Sizes)
{
    public string Spec => Dim is not null ? BomQty.Text(PerQty, Dim, DimUnit) : PerQty is not null ? $"{AuditLog.N(PerQty.Value)} {Unit}" : $"{AuditLog.N(PerUsage)} {Unit}";
}
/// <summary>Một ô lưới cấp phát: số sản phẩm (chiếc) của chủng loại ở size.</summary>
public sealed record IssueCell(string Variant, string Size, decimal Qty);
/// <summary>
/// Ô lưới cấp phát: số chiếc đơn, còn cấp được (theo các loại BOM đã tích – lấy số còn ít nhất), lý do không cấp được (chủng loại thiếu BOM bắt buộc).
/// Dòng bộ (BOM khai theo bộ): Variant = "(Bộ)", đơn vị bộ.
/// </summary>
public sealed record CellCap(string Variant, string Size, decimal Ordered, decimal Remaining, string? Missing = null);

/// <summary>Chủng loại của đơn (số lượng trên một bộ).</summary>
public sealed record OrderVariant(string Code, string Name, decimal QtyPerSet);
/// <summary>Số bộ tối đa còn cấp được ở một size cho tổ hợp loại BOM + chủng loại đã chọn.</summary>
public sealed record SizeCapacity(string Size, decimal OrderedSets, decimal MaxSets);

/// <summary>Tiến độ cấp theo size của một đối tượng: số lượng đơn hàng, đã cấp (đã xác nhận), đang ở phiếu nháp, còn lại.</summary>
public sealed record SizeProgress(string Size, decimal Ordered, decimal Issued, decimal Draft)
{
    public decimal Remaining => Ordered - Issued - Draft;
}

public sealed record IssuableObject(string Code, string Label, IReadOnlyList<SizeProgress> Sizes);

public sealed record SettlementLine(string Place, long? PlaceId, string Scope, string Material, string MaterialName, string Unit,
    decimal Demand, decimal Issued, decimal Loss, decimal Returned, decimal Balance, decimal OverOrder = 0, decimal WrittenOff = 0)
{
    /// <summary>Số dư cần xử lý (trả / bù): ĐVT đếm được thì bỏ dư lẻ &lt; 1 và làm tròn thiếu lên.</summary>
    public decimal Due => NplUnits.Due(Balance, Unit);
    /// <summary>OverOrder: nhu cầu của phần đã cấp vượt số lượng đơn (giảm đơn sau khi cấp) – đã trừ khỏi Demand.</summary>
    public string Conclusion => Due > 0 ? (OverOrder > 0 ? "Dư (vượt đơn)" : "Dư") : Due < 0 ? "Thiếu" : Balance != 0 ? "Đủ (dư lẻ)" : "Đủ";   // dư lẻ < 1 do cấp nguyên đơn vị đếm được
}

public sealed record SurplusLine(string Material, decimal Qty);

/// <summary>Một dòng hao hụt đã duyệt (phần dư nơi nhận không trả lại được).</summary>
public sealed record WriteOffRow(long Id, string DocNo, long PlaceId, string Place, string Material, string Unit, decimal Qty, string Reason, DateTime At);

/// <summary>Đóng đơn khi còn thiếu (chưa cấp hết số lượng đơn hoặc nơi nhận còn thiếu NPL) cần người dùng xác nhận.</summary>
public sealed class ShortageOnCloseException(string message) : BusinessException(message);

/// <summary>
/// Cấp phát NPL theo SỐ LƯỢNG SẢN PHẨM cho NƠI NHẬN:
/// đơn hàng = tổng cần sản xuất. Mỗi phiếu cấp: nơi nhận + các loại BOM được tích (Tổ cắt / Sản xuất / Đóng gói; tích cả ba = trọn gói A–Z)
/// + các chủng loại được tích (tích tất cả = cấp cả bộ; một = lẻ chủng loại; vài = gộp) + số bộ theo size.
/// Số lượng mỗi chủng loại = số bộ × SL chủng loại/bộ. BOM theo bộ (Đóng gói) chỉ áp dụng khi cấp cả bộ.
/// Lũy kế số lượng cấp mỗi loại BOM / đối tượng / size không vượt đơn hàng.
/// Cân đối (thừa/thiếu) tính riêng theo nơi nhận; số dư của tổ này không dùng cho tổ khác.
/// </summary>
public sealed class IssueService(SqliteConnection c, OrderService orders, StockService stock)
{
    // ---------------- Đối tượng & tiến độ cấp theo size ----------------

    Dictionary<string, string?> BomTypes(OrderSnapshot snap) => snap.Boms.ToDictionary(b => b.Id, b => b.Type ??
        Db.Scalar(c, "SELECT type FROM bom WHERE id=$i", null, ("$i", long.TryParse(b.Id, out var id) ? id : 0)) as string);

    /// <summary>BOM của một loại trong cấu hình đơn. Loại không bắt buộc (Tổ cắt / Đóng gói): chỉ BOM có phiên bản hiệu lực.</summary>
    static List<SnapshotBom> TypeBoms(OrderSnapshot snap, Dictionary<string, string?> bt, string type) =>
        snap.Boms.Where(b => bt.GetValueOrDefault(b.Id) == type && (b.VersionId is not null || !IssueScopes.Optional(type))).ToList();

    /// <summary>
    /// Các đối tượng cấp được cho một loại BOM, kèm tiến độ theo size: chủng loại có BOM loại đó (số lượng = số bộ × SL/bộ),
    /// và "(Bộ)" nếu loại đó khai báo theo bộ (số lượng = số bộ).
    /// </summary>
    public List<IssuableObject> Objects(long orderId, string type) =>
        Objects(orderId, type, orders.LoadSnapshot(orderId), orders.LoadLines(orderId), null);

    List<IssuableObject> Objects(long orderId, string type, OrderSnapshot snap, List<OrderLine> lines, Dictionary<string, string>? names)
    {
        IssueScopes.Require(type);
        var types = BomTypes(snap);
        var boms = TypeBoms(snap, types, type);
        var issued = IssuedQuantities(orderId, type);
        var result = new List<IssuableObject>();
        SizeProgress P(string obj, string size, decimal ordered) =>
            new(size, ordered, issued.GetValueOrDefault((obj, size, true)), issued.GetValueOrDefault((obj, size, false)));
        if (boms.Any(b => b.PerSet))
            result.Add(new IssuableObject(IssueScopes.SetObject, "Cả bộ", lines.Select(l => P(IssueScopes.SetObject, l.DefaultSize, l.Sets)).ToList()));
        var variantCodes = boms.Any(b => !b.PerSet && b.ScopeVariant is null)
            ? snap.Variants.Select(v => v.Code).ToList()
            : boms.Where(b => !b.PerSet && b.ScopeVariant is not null).Select(b => b.ScopeVariant!).Distinct().ToList();
        names ??= VariantNames(orderId);
        foreach (var v in snap.Variants.Where(v => variantCodes.Contains(v.Code)))
            result.Add(new IssuableObject(v.Code, names.GetValueOrDefault(v.Code, v.Code), lines.Select(l => P(v.Code, l.DefaultSize, l.PiecesOf(v.Code, v.QtyPerSet))).ToList()));
        return result;
    }

    /// <summary>
    /// Số lượng chủng loại × size đã cấp NPL (đã xác nhận, không gồm xuất bù, phiếu đã hủy) cho từng nơi nhận ở khâu ra thành phẩm:
    /// khâu Sản xuất nếu chủng loại có BOM Sản xuất, không có thì khâu Cắt. Là số thành phẩm nơi đó phải nhập về kho thành phẩm.
    /// Dòng "(Bộ)" (BOM theo bộ) quy ra từng chủng loại = số bộ × SL/bộ; một phiếu vừa có dòng chủng loại vừa có dòng bộ thì lấy số lớn (không cộng trùng).
    /// </summary>
    public List<(long PlaceId, string Place, string Variant, string Size, decimal Qty)> ProductionIssued(long orderId, long? excludeDoc = null)
    {
        var snap = orders.LoadSnapshot(orderId); var bt = BomTypes(snap);
        var rows = Db.Query(c, @"SELECT d.id,d.issue_place_id,COALESCE(p.name,''),q.bom_type,q.object,q.size_code,q.qty FROM issue_qty q JOIN stock_doc d ON d.id=q.doc_id
                                 LEFT JOIN place p ON p.id=d.issue_place_id
                                 WHERE d.order_id=$o AND d.type IN ('OUT','RETURN') AND d.status='CONFIRMED' AND d.ref_doc_id IS NULL AND d.cancelled_by IS NULL AND d.reversal_of IS NULL
                                   AND d.issue_place_id IS NOT NULL AND d.id<>$x",   // RETURN có issue_qty = phiếu thu hồi việc (số âm)
            r => (doc: r.GetInt64(0), place: r.GetInt64(1), name: r.GetString(2), type: r.GetString(3), obj: r.GetString(4), size: r.GetString(5), q: Db.D(r.GetString(6))), null, ("$o", orderId), ("$x", excludeDoc ?? -1L));
        var res = new Dictionary<(long, string, string, string), decimal>();
        foreach (var d in rows.GroupBy(r => (r.doc, r.place, r.name)))
            foreach (var (v, size, qty) in StagePieces(snap, bt, d.Select(r => (r.type, r.obj, r.size, r.q)).ToList()))
            {
                var k = (d.Key.place, d.Key.name, v, size);
                res[k] = res.GetValueOrDefault(k) + qty;
            }
        return res.Where(kv => kv.Value > 0).Select(kv => (kv.Key.Item1, kv.Key.Item2, kv.Key.Item3, kv.Key.Item4, kv.Value)).ToList();
    }

    /// <summary>
    /// Hủy (đảo) phiếu đã xác nhận không được làm lệch việc giữa kho NPL và kho thành phẩm:
    /// phiếu cấp – nơi nhận đã nộp thành phẩm nhiều hơn số còn lại sau khi hủy (hủy phiếu nhập thành phẩm trước);
    /// phiếu thu hồi việc – phần thu hồi đã cấp lại cho nơi khác, hủy thì đơn bị cấp vượt (hủy phiếu cấp lại trước).
    /// </summary>
    public List<string> ReverseBlocks(long docId)
    {
        var d = Db.Query(c, "SELECT type,order_id,issue_place_id,doc_no,COALESCE(note,''),scope,ref_doc_id FROM stock_doc WHERE id=$i",
            r => (type: r.GetString(0), o: r.IsDBNull(1) ? (long?)null : r.GetInt64(1), p: r.IsDBNull(2) ? (long?)null : r.GetInt64(2), no: r.GetString(3),
                  note: r.GetString(4), scope: r.IsDBNull(5) ? null : r.GetString(5), refDoc: !r.IsDBNull(6)), null, ("$i", docId)).SingleOrDefault();
        var res = new List<string>();
        if (d == default || d.o is not long o || d.p is not long p) return res;
        if (d.type == "OUT" && d.scope is not null && !d.refDoc)
        {
            var recv = Db.Query(c, @"SELECT l.variant_code,l.size_code,l.qty,d.doc_no FROM fg_line l JOIN fg_doc d ON d.id=l.doc_id
                                     WHERE d.order_id=$o AND d.place_id=$p AND d.type='IN' AND d.cancelled_at IS NULL",
                    r => (v: r.GetString(0), s: r.GetString(1), q: Db.D(r.GetString(2)), no: r.GetString(3)), null, ("$o", o), ("$p", p));
            if (recv.Count == 0) return res;
            var before = ProductionIssued(o).Where(x => x.PlaceId == p).ToDictionary(x => (x.Variant, x.Size), x => x.Qty);
            var after = ProductionIssued(o, docId).Where(x => x.PlaceId == p).ToDictionary(x => (x.Variant, x.Size), x => x.Qty);
            foreach (var g in recv.GroupBy(x => (x.v, x.s)))
            {
                var got = g.Sum(x => x.q); var left = after.GetValueOrDefault(g.Key);
                if (got > left && left < before.GetValueOrDefault(g.Key))
                    res.Add($"{g.Key.v} size {g.Key.s}: nơi nhận đã nộp {AuditLog.N(got)} thành phẩm (phiếu {string.Join(", ", g.Select(x => x.no).Distinct())}), hủy phiếu {d.no} thì chỉ còn {AuditLog.N(left)} đã cấp – hủy phiếu nhập thành phẩm trước.");
            }
        }
        else if (d.type == "RETURN" && IsRecall(c, docId))
        {
            foreach (var r in DocQuantities(docId).Where(r => r.Qty < 0))
            {
                var rem = Objects(o, r.Type).FirstOrDefault(x => x.Code == r.Object)?.Sizes.FirstOrDefault(z => z.Size == r.Size)?.Remaining ?? 0m;
                if (rem + r.Qty >= 0) continue;   // hủy thu hồi vẫn trong số lượng đơn
                var later = Db.Query(c, @"SELECT DISTINCT d.doc_no FROM issue_qty q JOIN stock_doc d ON d.id=q.doc_id
                                          WHERE d.order_id=$o AND d.type='OUT' AND d.id>$i AND d.ref_doc_id IS NULL AND d.cancelled_by IS NULL AND d.reversal_of IS NULL
                                            AND q.bom_type=$t AND q.object=$b AND q.size_code=$s AND CAST(q.qty AS REAL)>0",
                    x => x.GetString(0), null, ("$o", o), ("$i", docId), ("$t", r.Type), ("$b", r.Object), ("$s", r.Size));
                if (later.Count > 0)
                    res.Add($"{IssueScopes.Label(r.Type)} – {(r.Object == IssueScopes.SetObject ? "bộ" : r.Object)} size {r.Size}: phần thu hồi đã được cấp lại ở phiếu {string.Join(", ", later)} – hủy phiếu cấp lại trước (hủy thu hồi lúc này làm đơn bị cấp vượt).");
            }
        }
        return res;
    }

    /// <summary>Khâu ra thành phẩm của chủng loại: Sản xuất nếu có BOM Sản xuất cho chủng loại, không có thì Cắt; null = không có cả hai.</summary>
    static string? OutputStage(OrderSnapshot snap, Dictionary<string, string?> bt, string variant) => new[] { IssueScopes.SanXuat, IssueScopes.ToCat }.FirstOrDefault(t =>
        TypeBoms(snap, bt, t).Any(b => b.PerSet || b.ScopeVariant is null || b.ScopeVariant == variant));

    /// <summary>
    /// Số sản phẩm chủng loại × size ở khâu ra thành phẩm của các dòng số lượng MỘT phiếu (cấp: số dương, thu hồi: số âm).
    /// Dòng "(Bộ)" quy ra chủng loại = số bộ × SL/bộ; phiếu vừa có dòng chủng loại vừa có dòng bộ thì lấy số lớn (không cộng trùng).
    /// </summary>
    static IEnumerable<(string Variant, string Size, decimal Qty)> StagePieces(OrderSnapshot snap, Dictionary<string, string?> bt,
        IReadOnlyCollection<(string type, string obj, string size, decimal q)> rows)
    {
        foreach (var v in snap.Variants)
        {
            var t = OutputStage(snap, bt, v.Code);
            if (t is null) continue;
            foreach (var g in rows.Where(r => r.type == t && (r.obj == v.Code || r.obj == IssueScopes.SetObject)).GroupBy(r => r.size))
            {
                decimal a = g.Where(r => r.obj == v.Code).Sum(r => r.q), b = g.Where(r => r.obj == IssueScopes.SetObject).Sum(r => r.q) * v.QtyPerSet;
                yield return (v.Code, g.Key, Math.Abs(a) >= Math.Abs(b) ? a : b);   // thu hồi: số âm lớn
            }
        }
    }

    /// <summary>Số bộ đã cấp NPL Đóng gói theo size (null: mã hàng không có BOM Đóng gói – không kiểm tra).</summary>
    public Dictionary<string, decimal>? PackagingIssuedSets(long orderId)
    {
        var snap = orders.LoadSnapshot(orderId);
        if (TypeBoms(snap, BomTypes(snap), IssueScopes.DongGoi).Count == 0) return null;
        return Db.Query(c, @"SELECT q.size_code,q.qty FROM issue_qty q JOIN stock_doc d ON d.id=q.doc_id
                             WHERE d.order_id=$o AND q.bom_type=$t AND q.object=$s AND d.type IN ('OUT','RETURN') AND d.status='CONFIRMED' AND d.ref_doc_id IS NULL
                               AND d.cancelled_by IS NULL AND d.reversal_of IS NULL",
                r => (r.GetString(0), Db.D(r.GetString(1))), null, ("$o", orderId), ("$t", IssueScopes.DongGoi), ("$s", IssueScopes.SetObject))
            .GroupBy(x => x.Item1).ToDictionary(g => g.Key, g => g.Sum(x => x.Item2));
    }

    Dictionary<string, string> VariantNames(long orderId) =>
        Db.Query(c, "SELECT v.code,v.name FROM variant v JOIN \"order\" o ON o.product_id=v.product_id WHERE o.id=$o", r => (r.GetString(0), r.GetString(1)), null, ("$o", orderId))
            .ToDictionary(x => x.Item1, x => x.Item2);

    /// <summary>Số lượng đã đưa vào phiếu cấp (true = đã xác nhận, false = đang nháp) theo đối tượng/size.</summary>
    Dictionary<(string obj, string size, bool confirmed), decimal> IssuedQuantities(long orderId, string type, SqliteTransaction? tx = null) =>
        Db.Query(c, @"SELECT q.object,q.size_code,d.status,q.qty FROM issue_qty q JOIN stock_doc d ON d.id=q.doc_id
                      WHERE d.order_id=$o AND q.bom_type=$t AND (d.type='OUT' OR (d.type='RETURN' AND d.status='CONFIRMED')) AND d.ref_doc_id IS NULL AND d.cancelled_by IS NULL",
                r => (obj: r.GetString(0), size: r.GetString(1), conf: r.GetString(2) == "CONFIRMED", q: Db.D(r.GetString(3))), tx, ("$o", orderId), ("$t", type))
            .GroupBy(x => (x.obj, x.size, x.conf)).ToDictionary(g => g.Key, g => g.Sum(x => x.q));

    /// <summary>Số lượng ghi trên một phiếu cấp.</summary>
    public List<IssueQtyRow> DocQuantities(long docId) =>
        Db.Query(c, "SELECT bom_type,object,size_code,qty FROM issue_qty WHERE doc_id=$d ORDER BY id", r => new IssueQtyRow(r.GetString(0), r.GetString(1), r.GetString(2), Db.D(r.GetString(3))), null, ("$d", docId));

    /// <summary>Phiếu cấp: phạm vi (cả bộ / lẻ / gộp chủng loại) và số bộ theo size (thứ tự lưới) – khung size riêng trên màn hình và phiếu in.</summary>
    public static (string Scope, List<(string Size, decimal Qty)> Sets) ScopeAndSets(SqliteConnection c, long docId)
    {
        var d = Db.Query(c, "SELECT d.issue_variants,o.product_id FROM stock_doc d LEFT JOIN \"order\" o ON o.id=d.order_id WHERE d.id=$i",
            r => (vars: r.IsDBNull(0) ? null : r.GetString(0), prod: r.IsDBNull(1) ? 0L : r.GetInt64(1)), null, ("$i", docId)).SingleOrDefault();
        var sets = Db.Query(c, "SELECT size_code,qty FROM issue_set WHERE doc_id=$d ORDER BY id", r => (r.GetString(0), Db.D(r.GetString(1))), null, ("$d", docId));
        if (d.vars is null) return (Describe(c, docId), new());   // phiếu bản 1.4.0: số lượng theo đối tượng (giữ dòng mô tả)
        var all = Db.Query(c, "SELECT code,name FROM variant WHERE product_id=$p ORDER BY id", r => (r.GetString(0), r.GetString(1)), null, ("$p", d.prod));
        var chosen = IssueScopes.Split(d.vars);
        var who = all.Count > 0 && all.All(v => chosen.Contains(v.Item1)) ? "Cả bộ (tất cả chủng loại)"
            : (chosen.Length == 1 ? "Lẻ chủng loại: " : "Gộp chủng loại: ") + string.Join(", ", chosen.Select(v => $"{v} – {all.FirstOrDefault(a => a.Item1 == v).Item2}"));
        return (sets.Count == 0 && !HasCells(c, docId) ? who + " · chỉ cấp bù phần thiếu" : who, sets);
    }

    /// <summary>Phiếu có số lượng theo ô chủng loại × size (phiếu cấp lẻ chủng loại không có dòng bộ – không phải phiếu "chỉ cấp bù", BUG-01).</summary>
    static bool HasCells(SqliteConnection c, long docId) =>
        Convert.ToInt64(Db.Scalar(c, "SELECT COUNT(*) FROM issue_qty WHERE doc_id=$d AND CAST(qty AS REAL)<>0", null, ("$d", docId))) > 0;

    /// <summary>Mô tả phiếu cấp: chủng loại đã chọn và số bộ theo size (một dòng – nhật ký, tra cứu).</summary>
    public static string Describe(SqliteConnection c, long docId)
    {
        var d = Db.Query(c, "SELECT d.issue_variants,o.product_id FROM stock_doc d LEFT JOIN \"order\" o ON o.id=d.order_id WHERE d.id=$i",
            r => (vars: r.IsDBNull(0) ? null : r.GetString(0), prod: r.IsDBNull(1) ? 0L : r.GetInt64(1)), null, ("$i", docId)).SingleOrDefault();
        var sets = Db.Query(c, "SELECT size_code,qty FROM issue_set WHERE doc_id=$d ORDER BY id", r => (r.GetString(0), Db.D(r.GetString(1))), null, ("$d", docId));
        if (d.vars is null)   // phiếu bản 1.4.0: số lượng theo đối tượng
        {
            var q = Db.Query(c, "SELECT object,size_code,qty FROM issue_qty WHERE doc_id=$d ORDER BY id", r => (o: r.GetString(0), s: r.GetString(1), q: Db.D(r.GetString(2))), null, ("$d", docId));
            return string.Join(" · ", q.GroupBy(x => x.o).Select(g => $"{(g.Key == IssueScopes.SetObject ? "Cả bộ" : g.Key)}: " + string.Join(", ", g.Select(x => $"{x.s}={AuditLog.N(x.q)}"))));
        }
        var all = Db.Query(c, "SELECT code,name FROM variant WHERE product_id=$p ORDER BY id", r => (r.GetString(0), r.GetString(1)), null, ("$p", d.prod));
        var chosen = IssueScopes.Split(d.vars);
        var who = all.Count > 0 && all.All(v => chosen.Contains(v.Item1)) ? "Cả bộ (tất cả chủng loại)"
            : (chosen.Length == 1 ? "Lẻ chủng loại: " : "Gộp chủng loại: ") + string.Join(", ", chosen.Select(v => $"{v} – {all.FirstOrDefault(a => a.Item1 == v).Item2}"));
        return sets.Count == 0 ? who + (HasCells(c, docId) ? "" : " · chỉ cấp bù phần thiếu") :
            who + " · Số bộ: " + string.Join(", ", sets.Select(x => $"{x.Item1}={AuditLog.N(x.Item2)}")) + $" (tổng {AuditLog.N(sets.Sum(x => x.Item2))})";
    }

    /// <summary>Các chủng loại của đơn (theo cấu hình đơn) kèm tên.</summary>
    public List<OrderVariant> Variants(long orderId)
    {
        var snap = orders.LoadSnapshot(orderId);
        var names = Db.Query(c, "SELECT v.code,v.name FROM variant v JOIN \"order\" o ON o.product_id=v.product_id WHERE o.id=$o", r => (r.GetString(0), r.GetString(1)), null, ("$o", orderId))
            .ToDictionary(x => x.Item1, x => x.Item2);
        return snap.Variants.Select(v => new OrderVariant(v.Code, names.GetValueOrDefault(v.Code, v.Code), v.QtyPerSet)).ToList();
    }

    /// <summary>
    /// Mọi chủng loại của đơn, kèm các loại BOM (trong các loại đã chọn) mà chủng loại đó CHƯA có BOM hiệu lực;
    /// và có loại nào khai báo theo bộ không (khi đó phải cấp cả bộ, không cần BOM theo chủng loại cho loại đó).
    /// </summary>
    public (List<(OrderVariant Variant, List<string> MissingTypes)> variants, bool setOnly) VariantsFor(long orderId, IReadOnlyCollection<string> types)
    {
        var snap = orders.LoadSnapshot(orderId);
        var bt = BomTypes(snap);
        var res = Variants(orderId).Select(v => (v, IssueScopes.Types.Where(types.Contains).Where(t => !IssueScopes.Optional(t)).Where(t =>
        {
            var boms = TypeBoms(snap, bt, t);
            return !boms.Any(b => b.PerSet) && !boms.Any(b => !b.PerSet && (b.ScopeVariant == v.Code || b.ScopeVariant is null));
        }).ToList())).ToList();
        return (res, types.Any(t => TypeBoms(snap, bt, t).Any(b => b.PerSet)));
    }

    /// <summary>
    /// Phân rã lựa chọn (loại BOM, chủng loại, số bộ theo size) thành số lượng từng loại BOM / đối tượng / size.
    /// BOM theo bộ của một loại chỉ áp dụng khi chọn đủ tất cả chủng loại.
    /// </summary>
    public (List<IssueQtyRow> rows, List<string> errors) Expand(long orderId, IReadOnlyList<string> types, IReadOnlyList<string> variants, IReadOnlyList<OrderLine> sets)
    {
        var snap = orders.LoadSnapshot(orderId);
        return Expand(snap, BomTypes(snap), types, variants, sets);
    }

    static (List<IssueQtyRow> rows, List<string> errors) Expand(OrderSnapshot snap, Dictionary<string, string?> bt, IReadOnlyList<string> types, IReadOnlyList<string> variants, IReadOnlyList<OrderLine> sets)
    {
        var errs = new List<string>(); var rows = new List<IssueQtyRow>();
        if (types.Count == 0) errs.Add("Chọn ít nhất một loại BOM (Tổ cắt / Sản xuất / Đóng gói).");
        if (variants.Count == 0) errs.Add("Chọn ít nhất một chủng loại.");
        foreach (var t in types) IssueScopes.Require(t);
        foreach (var v in variants.Where(v => snap.Variants.All(x => x.Code != v))) errs.Add($"Chủng loại {v} không thuộc đơn.");
        var all = snap.Variants.All(v => variants.Contains(v.Code));
        var anyAdded = false;
        foreach (var t in IssueScopes.Types.Where(types.Contains))
        {
            var boms = TypeBoms(snap, bt, t);
            var opt = IssueScopes.Optional(t);
            var added = false;
            if (boms.Any(b => b.PerSet))
            {
                if (all) { rows.AddRange(sets.Select(s => new IssueQtyRow(t, IssueScopes.SetObject, s.DefaultSize, s.Sets))); added = true; }
                else errs.Add($"BOM {IssueScopes.Label(t)} khai báo theo bộ: phải tích đủ tất cả chủng loại (cấp cả bộ).");
            }
            foreach (var v in snap.Variants.Where(v => variants.Contains(v.Code)))
                if (boms.Any(b => !b.PerSet && (b.ScopeVariant == v.Code || b.ScopeVariant is null)))
                { rows.AddRange(sets.Select(s => new IssueQtyRow(t, v.Code, s.DefaultSize, s.Sets * v.QtyPerSet))); added = true; }
                else if (!boms.Any(b => b.PerSet) && !opt)   // Sản xuất: không bỏ qua âm thầm – thiếu BOM thì NPL của chủng loại này không được tính → chặn
                    errs.Add($"Chủng loại {v.Code} chưa có BOM {IssueScopes.Label(t)} hiệu lực cho đơn: khai báo BOM (rồi cập nhật cấu hình đơn) hoặc bỏ tích chủng loại / loại BOM này.");
            anyAdded |= added;
            if (!added && !opt && !boms.Any(b => b.PerSet) && variants.Count > 0 && errs.Count == 0) errs.Add($"Đơn không có BOM {IssueScopes.Label(t)} hiệu lực.");
        }
        // Chỉ tích loại không bắt buộc mà đơn không có BOM loại đó
        if (!anyAdded && errs.Count == 0 && types.Count > 0 && variants.Count > 0)
            errs.Add($"Đơn không có BOM {string.Join(" / ", IssueScopes.Types.Where(types.Contains).Select(IssueScopes.Label))} cho các chủng loại đã chọn – tích thêm BOM Sản xuất.");
        return (rows, errs);
    }

    /// <summary>
    /// Size nào thiếu dữ liệu BOM cho lựa chọn loại BOM + chủng loại (tính riêng từng size của đơn): size → thông báo.
    /// Dùng để cảnh báo ngay khi nhập số bộ ở size đó; size không cấp thì không cảnh báo, không chặn.
    /// </summary>
    public Dictionary<string, List<string>> MissingBySize(long orderId, IReadOnlyList<string> types, IReadOnlyList<string> variants)
    {
        var res = new Dictionary<string, List<string>>();
        var snap = orders.LoadSnapshot(orderId); var bt = BomTypes(snap);
        foreach (var l in orders.LoadLines(orderId))
        {
            var (rows, errs) = Expand(snap, bt, types, variants, new[] { new OrderLine(l.DefaultSize, 1m) });
            if (errs.Count > 0) return new();
            var iss = rows.GroupBy(r => r.Type).SelectMany(g => DemandFor(snap, bt, g.Key, g.Select(r => new IssueQty(r.Object, r.Size, r.Qty)).ToList()).issues).Distinct().ToList();
            if (iss.Count > 0) res[l.DefaultSize] = OrderService.Trim(iss);
        }
        return res;
    }

    /// <summary>Số bộ tối đa còn cấp được theo size cho lựa chọn loại BOM + chủng loại (không vượt phần còn lại của đơn ở bất kỳ đối tượng nào).</summary>
    public (List<SizeCapacity> sizes, List<string> errors) Capacity(long orderId, IReadOnlyList<string> types, IReadOnlyList<string> variants)
    {
        var lines = orders.LoadLines(orderId);
        var (rows, errs) = Expand(orderId, types, variants, lines.Select(l => new OrderLine(l.DefaultSize, 1m)).ToList());
        if (errs.Count > 0) return (new(), errs);
        var rem = types.Distinct().SelectMany(t => Objects(orderId, t).SelectMany(o => o.Sizes.Select(p => (k: (t, o.Code, p.Size), p.Remaining)))).ToDictionary(x => x.k, x => x.Remaining);
        return (lines.Select(l => new SizeCapacity(l.DefaultSize, l.Sets,
            Math.Max(0m, rows.Where(r => r.Size == l.DefaultSize && r.Qty > 0).Select(r => Math.Floor(rem.GetValueOrDefault((r.Type, r.Object, r.Size)) / r.Qty * 100m) / 100m).DefaultIfEmpty(0m).Min()))).ToList(), errs);
    }

    /// <summary>Nhu cầu NPL (chưa làm tròn) của một tập số lượng: định mức các BOM thuộc loại × số lượng chủng loại/bộ theo size.</summary>
    public (Dictionary<string, decimal> demand, List<string> issues) DemandFor(long orderId, string type, IReadOnlyList<IssueQty> qty)
    {
        var snap = orders.LoadSnapshot(orderId);
        return DemandFor(snap, BomTypes(snap), type, qty);
    }

    static (Dictionary<string, decimal> demand, List<string> issues) DemandFor(OrderSnapshot snap, Dictionary<string, string?> types, string type, IReadOnlyList<IssueQty> qty)
    {
        var boms = TypeBoms(snap, types, type);
        var demand = new Dictionary<string, decimal>(); var issues = new List<string>();
        foreach (var g in qty.Where(q => q.Qty > 0).GroupBy(q => q.Object))
        {
            var isSet = g.Key == IssueScopes.SetObject;
            var bs = boms.Where(b => isSet ? b.PerSet : !b.PerSet && (b.ScopeVariant == g.Key || b.ScopeVariant is null)).ToList();
            var r = DemandCalculator.Calculate(
                g.Select(q => new OrderLine(q.Size, q.Qty)).ToList(),
                isSet ? Array.Empty<VariantConfig>() : new[] { new VariantConfig(g.Key, 1m) },
                isSet ? new SizeMap() : g.Aggregate(new SizeMap(), (m, q) => m.Add(g.Key, q.Size, q.Size)),
                bs.Select(b => new Bom(b.Id, b.ScopeVariant, b.PerSet, b.Name)),
                bs.SelectMany(b => b.Lines.Select(l => new BomLine(b.Id, l.Material, l.Size, l.Usage, l.Waste, l.Variant, l.Part ?? ""))));
            issues.AddRange(r.Issues.Select(i => i.Message));
            if (bs.Count == 0 && !IssueScopes.Optional(type)) issues.Add($"Chưa có BOM {IssueScopes.Label(type)} cho {(isSet ? "cả bộ" : "chủng loại " + g.Key)}.");
            foreach (var s in r.Sources) demand[s.MaterialCode] = demand.GetValueOrDefault(s.MaterialCode) + s.Qty;
        }
        return (demand, issues.Distinct().ToList());
    }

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
                    products, g.Key.q is decimal pq ? products * pq : 0m, Math.Round(g.Sum(e => e.products * e.per), 4), sizes);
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

    // ---------------- Phiếu cấp ----------------

    /// <summary>
    /// Phiếu xuất nháp cấp NPL cho một nơi nhận: các loại BOM được tích + các chủng loại được tích + số bộ theo size.
    /// Kiểm tra: lũy kế số lượng (đã xác nhận + nháp) của từng loại BOM / đối tượng / size không vượt đơn hàng.
    /// Đề xuất = max(0, nhu cầu − số dư của nơi nhận); NPL nơi nhận đang thiếu từ lần trước được cộng vào.
    /// Để trống số bộ: phiếu chỉ cấp bù phần nơi nhận đang thiếu.
    /// </summary>
    public long CreateIssueDraft(long orderId, long placeId, IReadOnlyList<string> types, IReadOnlyList<string> variants, IReadOnlyList<OrderLine> sets, string docNo, string? overReason = null)
    {
        OrderService.RequireOpen(c, orderId);
        RequireReceiver(placeId);
        var drafts = Convert.ToInt32(Db.Scalar(c, "SELECT COUNT(*) FROM stock_doc WHERE order_id=$o AND issue_place_id=$p AND type='OUT' AND status='DRAFT' AND ref_doc_id IS NULL AND scope IS NOT NULL",
            null, ("$o", orderId), ("$p", placeId)));
        if (drafts > 0) throw new BusinessException("Nơi nhận này đã có phiếu cấp nháp chưa xác nhận.");
        var lines = orders.LoadLines(orderId);
        var st = sets.Where(x => x.Sets != 0).ToList();
        var errs = new List<string>();
        if (st.Any(x => x.Sets < 0)) errs.Add("Số bộ không được âm.");
        if (st.GroupBy(x => x.DefaultSize).Any(g => g.Count() > 1)) errs.Add("Trùng size.");
        foreach (var x in st.Where(x => lines.All(l => l.DefaultSize != x.DefaultSize))) errs.Add($"Size {x.DefaultSize} không có trong đơn.");
        var (rows, expErr) = Expand(orderId, types, variants, st);
        errs.AddRange(expErr);
        if (errs.Count > 0) throw new BusinessException(string.Join("\n", errs));
        return WriteIssue(orderId, placeId, types, variants, rows, st, docNo, overReason, null);
    }

    /// <summary>
    /// Phần chung của lập / sửa phiếu cấp: kiểm số lượng còn lại từng loại BOM / đối tượng / size (trừ phần của chính phiếu đang sửa),
    /// tính nhu cầu NPL, ghi phiếu. <paramref name="editDoc"/> có giá trị: ghi đè số lượng + dòng NPL của phiếu nháp đó.
    /// </summary>
    long WriteIssue(long orderId, long placeId, IReadOnlyList<string> types, IReadOnlyList<string> variants, List<IssueQtyRow> rows,
        IReadOnlyList<OrderLine> st, string docNo, string? overReason, long? editDoc)
    {
        var errs = new List<string>();
        rows = rows.Where(r => r.Qty != 0).ToList();
        var own = editDoc is long ed ? DocQuantities(ed).GroupBy(r => (r.Type, r.Object, r.Size)).ToDictionary(g => g.Key, g => g.Sum(r => r.Qty)) : new();
        foreach (var t in rows.Select(r => r.Type).Distinct())
        {
            var objs = Objects(orderId, t).ToDictionary(o => o.Code);
            foreach (var q in rows.Where(r => r.Type == t))
            {
                var ob = objs[q.Object];
                var sp = ob.Sizes.First(x => x.Size == q.Size);
                if (q.Qty > sp.Remaining + own.GetValueOrDefault((t, q.Object, q.Size)) && string.IsNullOrWhiteSpace(overReason))
                    errs.Add($"{IssueScopes.Label(t)} – {ob.Label} size {q.Size}: cấp {AuditLog.N(q.Qty)} vượt số lượng còn lại {AuditLog.N(sp.Remaining)} (đơn {AuditLog.N(sp.Ordered)}, đã cấp {AuditLog.N(sp.Issued)}, đang nháp {AuditLog.N(sp.Draft)}).");
            }
        }
        var raw = new Dictionary<string, decimal>();
        foreach (var g in rows.GroupBy(r => r.Type))
        {
            var (dm, issues) = DemandFor(orderId, g.Key, g.Select(r => new IssueQty(r.Object, r.Size, r.Qty)).ToList());
            errs.AddRange(issues.Select(i => "Dữ liệu chưa đủ: " + i));
            foreach (var kv in dm) raw[kv.Key] = raw.GetValueOrDefault(kv.Key) + kv.Value;
        }
        if (errs.Count > 0) throw new BusinessException(string.Join("\n", errs));
        var demand = raw.ToDictionary(kv => kv.Key, kv => DemandCalculator.Round(kv.Value));
        var cat = new CatalogRepository(c);
        const string L = IssueScopes.Place;
        // NPL nơi nhận đang thiếu từ lần cấp trước (số dư âm) cũng được đưa vào để cấp bù – chỉ NPL thuộc BOM của các loại BOM trên phiếu (mục 74):
        // phiếu BOM Sản xuất không kéo vải của BOM Tổ cắt vào
        var snap = orders.LoadSnapshot(orderId);
        var inBom = MaterialOrder(snap, types, BomTypes(snap)).ToHashSet();
        var owed = Db.Query(c, "SELECT DISTINCT m.code FROM carry_ledger l JOIN material m ON m.id=l.material_id WHERE l.order_id=$o AND l.place_id=$p AND l.scope=$s",
                r => r.GetString(0), null, ("$o", orderId), ("$p", placeId), ("$s", L))
            .Where(m => !demand.ContainsKey(m) && inBom.Contains(m) && stock.CarryClosing(orderId, cat.MaterialId(m), L, placeId) < 0).ToList();
        var codes = demand.Keys.Union(owed).OrderBy(x => x, StringComparer.Ordinal).ToList();
        if (rows.Count == 0 && owed.Count == 0) throw new BusinessException("Chưa nhập số lượng cấp.");
        var mats = codes.ToDictionary(k => k, cat.MaterialId);
        var units = new Queries(c).Materials().Where(m => mats.ContainsKey(m.Code)).ToDictionary(m => m.Code, m => m.Unit);
        var scope = IssueScopes.Join(types);

        using var tx = Db.Begin(c, deferred: false);
        var over = string.IsNullOrWhiteSpace(overReason) ? null : overReason.Trim();
        if (editDoc is long eid)
        {   // sửa số lượng phiếu nháp: thay số lượng, dòng NPL theo định mức tính lại (giữ dòng NPL thay thế); thực cấp đặt lại = đề xuất ở màn hình
            Db.Exec(c, "DELETE FROM issue_qty WHERE doc_id=$d", tx, ("$d", eid));
            Db.Exec(c, "DELETE FROM issue_set WHERE doc_id=$d", tx, ("$d", eid));
            Db.Exec(c, "DELETE FROM stock_doc_line WHERE doc_id=$d AND subst_of IS NULL", tx, ("$d", eid));
            Db.Exec(c, "UPDATE stock_doc SET scope=$s, issue_variants=$v, over_reason=COALESCE($ov,over_reason) WHERE id=$d", tx,
                ("$s", scope), ("$v", string.Join(",", variants)), ("$ov", over), ("$d", eid));
            if (over is not null) AuditLog.Write(c, "stock_doc", "Cấp vượt đơn", docNo, null, "Cho phép cấp vượt số lượng đơn", over, null, tx);
            WriteLines(eid, tx);
            AuditLog.Write(c, "stock_doc", "Sửa số lượng phiếu nháp", docNo, null, CellsText(rows), null, eid, tx);
            tx.Commit();
            return eid;
        }
        var id = Db.Insert(c, @"INSERT INTO stock_doc(type,doc_no,order_id,scope,issue_place_id,to_place_id,issue_variants,created_at,customer_id,over_reason)
                                VALUES('OUT',$n,$o,$s,$p,$p,$v,$d,(SELECT customer_id FROM ""order"" WHERE id=$o),$ov)", tx,
            ("$n", docNo), ("$o", orderId), ("$s", scope), ("$p", placeId), ("$v", string.Join(",", variants)), ("$d", Db.Date(DateTime.Now)), ("$ov", over));
        if (over is not null) AuditLog.Write(c, "stock_doc", "Cấp vượt đơn", docNo, null, "Cho phép cấp vượt số lượng đơn", over, null, tx);
        WriteLines(id, tx);
        AuditLog.Write(c, "stock_doc", "Lập phiếu nháp", docNo, null,
            $"Cấp phát · {Db.Scalar(c, "SELECT name FROM place WHERE id=$p", tx, ("$p", placeId))} · {IssueScopes.Label(scope)} · chủng loại {string.Join(",", variants)} · " +
            (st.Count > 0 ? string.Join("; ", st.Select(x => $"{x.DefaultSize}: {AuditLog.N(x.Sets)} bộ")) + " · " : "") + CellsText(rows), null, id, tx);
        tx.Commit();
        return id;

        void WriteLines(long docId, Microsoft.Data.Sqlite.SqliteTransaction t)
        {
            foreach (var x in st.Where(x => x.Sets > 0))
                Db.Exec(c, "INSERT INTO issue_set(doc_id,size_code,qty) VALUES($d,$s,$q)", t, ("$d", docId), ("$s", x.DefaultSize), ("$q", Db.D(x.Sets)));
            foreach (var q in rows)
                Db.Exec(c, "INSERT INTO issue_qty(doc_id,bom_type,object,size_code,qty) VALUES($d,$t,$o,$s,$q)", t, ("$d", docId), ("$t", q.Type), ("$o", q.Object), ("$s", q.Size), ("$q", Db.D(q.Qty)));
            foreach (var code in codes)
            {
                var mid = mats[code];
                var period = demand.GetValueOrDefault(code);
                var suggested = NplUnits.Suggest(Math.Max(0m, period - stock.CarryClosing(orderId, mid, L, placeId, t)), units[code]);
                Db.Exec(c, "INSERT INTO stock_doc_line(doc_id,material_id,qty,qty_suggested,demand,entered) VALUES($d,$m,'0',$s,$p,0)", t,
                    ("$d", docId), ("$m", mid), ("$s", Db.D(suggested)), ("$p", Db.D(period)));
            }
        }
    }

    /// <summary>"AO 110/56: 100; QUAN 120/60: 50" – số lượng phiếu theo chủng loại × size (nhật ký).</summary>
    static string CellsText(IEnumerable<IssueQtyRow> rows) =>
        string.Join("; ", rows.GroupBy(r => (r.Object, r.Size)).Select(g => $"{g.Key.Object} {g.Key.Size}: {AuditLog.N(g.Max(r => r.Qty))}"));

    // ---------------- Cấp theo ô chủng loại × size ----------------

    /// <summary>
    /// Lưới cấp phát cho các loại BOM đã tích: mỗi chủng loại × size số chiếc đơn và còn cấp được (lấy số còn ít nhất giữa các loại BOM
    /// có BOM cho chủng loại đó); chủng loại thiếu BOM loại bắt buộc (Sản xuất) có <see cref="CellCap.Missing"/>.
    /// Loại BOM khai theo bộ (Đóng gói) có thêm dòng bộ theo size.
    /// </summary>
    public (List<CellCap> Cells, List<CellCap> Sets, List<string> Errors) CellCapacity(long orderId, IReadOnlyList<string> types)
    {
        var errs = new List<string>();
        if (types.Count == 0) return (new(), new(), new() { "Chọn ít nhất một loại BOM (Tổ cắt / Sản xuất / Đóng gói)." });
        foreach (var t in types) IssueScopes.Require(t);
        var snap = orders.LoadSnapshot(orderId); var bt = BomTypes(snap); var lines = orders.LoadLines(orderId);
        var objs = types.Distinct().ToDictionary(t => t, t => Objects(orderId, t).ToDictionary(o => o.Code));
        var boms = types.Distinct().ToDictionary(t => t, t => TypeBoms(snap, bt, t));
        var cells = new List<CellCap>();
        foreach (var v in snap.Variants)
        {
            var cover = types.Where(t => boms[t].Any(b => !b.PerSet && (b.ScopeVariant == v.Code || b.ScopeVariant is null))).ToList();
            var lack = types.Where(t => !IssueScopes.Optional(t) && !boms[t].Any(b => b.PerSet) && !cover.Contains(t)).ToList();
            if (cover.Count == 0 && lack.Count == 0) continue;                                  // chỉ loại BOM theo bộ / không bắt buộc: không có ô chủng loại
            var missing = lack.Count == 0 ? null : $"Chủng loại {v.Code} chưa có BOM {string.Join(", ", lack.Select(IssueScopes.Label))} hiệu lực cho đơn.";
            foreach (var l in lines)
            {
                var ordered = l.PiecesOf(v.Code, v.QtyPerSet);
                var rem = cover.Count == 0 ? 0m : cover.Min(t => objs[t].TryGetValue(v.Code, out var ob) ? ob.Sizes.First(s => s.Size == l.DefaultSize).Remaining : 0m);
                cells.Add(new CellCap(v.Code, l.DefaultSize, ordered, rem, missing));
            }
        }
        var setTypes = types.Where(t => boms[t].Any(b => b.PerSet)).ToList();
        var sets = setTypes.Count == 0 ? new List<CellCap>() : lines.Select(l => new CellCap(IssueScopes.SetObject, l.DefaultSize, l.Sets,
            setTypes.Min(t => objs[t].TryGetValue(IssueScopes.SetObject, out var ob) ? ob.Sizes.First(s => s.Size == l.DefaultSize).Remaining : 0m))).ToList();
        if (cells.Count == 0 && sets.Count == 0)
            errs.Add($"Đơn không có BOM {string.Join(" / ", types.Select(IssueScopes.Label))} – tích loại BOM khác.");
        return (cells, sets, errs);
    }

    /// <summary>
    /// Dựng số lượng phiếu từ lưới: mỗi ô chủng loại × size → mỗi loại BOM có BOM cho chủng loại đó; loại khai theo bộ lấy dòng bộ
    /// (<paramref name="setRow"/>; null = tự tính số bộ đồng bộ của các ô). Chủng loại thiếu BOM loại bắt buộc: chặn.
    /// </summary>
    (List<IssueQtyRow> rows, List<string> variants, List<OrderLine> sets, List<string> errs) FromCells(long orderId, IReadOnlyList<string> types,
        IReadOnlyList<IssueCell> cells, IReadOnlyList<OrderLine>? setRow)
    {
        var errs = new List<string>(); var rows = new List<IssueQtyRow>();
        var snap = orders.LoadSnapshot(orderId); var bt = BomTypes(snap); var lines = orders.LoadLines(orderId);
        if (types.Count == 0) errs.Add("Chọn ít nhất một loại BOM (Tổ cắt / Sản xuất / Đóng gói).");
        foreach (var t in types) IssueScopes.Require(t);
        var cs = cells.Where(x => x.Qty != 0).ToList();
        if (cs.Any(x => x.Qty < 0) || (setRow ?? Array.Empty<OrderLine>()).Any(x => x.Sets < 0)) errs.Add("Số lượng không được âm.");
        if (cs.Any(x => x.Qty != Math.Floor(x.Qty))) errs.Add("Số sản phẩm phải là số nguyên.");
        foreach (var x in cs.Where(x => snap.Variants.All(v => v.Code != x.Variant))) errs.Add($"Chủng loại {x.Variant} không thuộc đơn.");
        foreach (var x in cs.Select(x => x.Size).Concat((setRow ?? Array.Empty<OrderLine>()).Select(x => x.DefaultSize)).Distinct().Where(sz => lines.All(l => l.DefaultSize != sz)))
            errs.Add($"Size {x} không có trong đơn.");
        if (cs.GroupBy(x => (x.Variant, x.Size)).Any(g => g.Count() > 1)) errs.Add("Trùng ô chủng loại × size.");
        if (errs.Count > 0) return (rows, new(), new(), errs);
        var qty = cs.ToDictionary(x => (x.Variant, x.Size), x => x.Qty);
        // số bộ đồng bộ của các ô theo size: min(chiếc ÷ SL/bộ) các chủng loại có đặt ở size đó
        var autoSets = lines.ToDictionary(l => l.DefaultSize, l =>
        {
            var vs = snap.Variants.Where(v => l.PiecesOf(v.Code, v.QtyPerSet) > 0).ToList();
            return vs.Count == 0 ? 0m : vs.Min(v => Math.Floor(qty.GetValueOrDefault((v.Code, l.DefaultSize)) / v.QtyPerSet));
        });
        var setBy = setRow?.ToDictionary(x => x.DefaultSize, x => x.Sets);
        var setsOut = lines.Select(l => new OrderLine(l.DefaultSize, setBy is null ? autoSets[l.DefaultSize] : setBy.GetValueOrDefault(l.DefaultSize))).Where(x => x.Sets > 0).ToList();
        foreach (var t in IssueScopes.Types.Where(types.Contains))
        {
            var boms = TypeBoms(snap, bt, t);
            if (boms.Any(b => b.PerSet)) rows.AddRange(setsOut.Select(x => new IssueQtyRow(t, IssueScopes.SetObject, x.DefaultSize, x.Sets)));
            foreach (var g in cs.GroupBy(x => x.Variant))
                if (boms.Any(b => !b.PerSet && (b.ScopeVariant == g.Key || b.ScopeVariant is null)))
                    rows.AddRange(g.Select(x => new IssueQtyRow(t, g.Key, x.Size, x.Qty)));
                else if (!boms.Any(b => b.PerSet) && !IssueScopes.Optional(t))
                    errs.Add($"Chủng loại {g.Key} chưa có BOM {IssueScopes.Label(t)} hiệu lực cho đơn: khai báo BOM (rồi cập nhật cấu hình đơn) hoặc bỏ số lượng của chủng loại này.");
        }
        if (errs.Count == 0 && rows.Count == 0)
            errs.Add(cs.Count == 0 && setsOut.Count == 0 ? "Chưa nhập số lượng cấp." : $"Đơn không có BOM {string.Join(" / ", types.Select(IssueScopes.Label))} cho các ô đã nhập.");
        var variants = snap.Variants.Select(v => v.Code).Where(v => cs.Any(x => x.Variant == v)).ToList();
        if (variants.Count == 0 && rows.Any(r => r.Object == IssueScopes.SetObject)) variants = snap.Variants.Select(v => v.Code).ToList();   // chỉ cấp theo bộ = cả bộ
        return (rows, variants, setsOut, errs);
    }

    /// <summary>
    /// UX-14 (mục 77): xem trước "NPL sẽ cấp" của lưới đang nhập (chưa lập phiếu) – cùng cách tính với phiếu nháp:
    /// nhu cầu theo định mức, dư / thiếu phiếu cũ của nơi nhận, đề xuất, tồn khả dụng, đủ / thiếu. Số lượng chưa hợp lệ → rỗng.
    /// </summary>
    public List<IssuePreviewLine> PreviewCells(long orderId, long placeId, IReadOnlyList<string> types, IReadOnlyList<IssueCell> cells, IReadOnlyList<OrderLine>? setRow)
    {
        var (rows, _, _, errs) = FromCells(orderId, types, cells, setRow);
        rows = rows.Where(r => r.Qty != 0).ToList();
        var raw = new Dictionary<string, decimal>();
        foreach (var g in rows.GroupBy(r => r.Type))
            foreach (var kv in DemandFor(orderId, g.Key, g.Select(r => new IssueQty(r.Object, r.Size, r.Qty)).ToList()).demand)
                raw[kv.Key] = raw.GetValueOrDefault(kv.Key) + kv.Value;
        var demand = raw.ToDictionary(kv => kv.Key, kv => DemandCalculator.Round(kv.Value));
        var cat = new CatalogRepository(c);
        const string L = IssueScopes.Place;
        var snap = orders.LoadSnapshot(orderId);
        var inBom = MaterialOrder(snap, types, BomTypes(snap)).ToHashSet();
        var owed = Db.Query(c, "SELECT DISTINCT m.code FROM carry_ledger l JOIN material m ON m.id=l.material_id WHERE l.order_id=$o AND l.place_id=$p AND l.scope=$s",
                r => r.GetString(0), null, ("$o", orderId), ("$p", placeId), ("$s", L))
            .Where(m => !demand.ContainsKey(m) && inBom.Contains(m) && stock.CarryClosing(orderId, cat.MaterialId(m), L, placeId) < 0);
        var mats = new Queries(c).Materials().ToDictionary(m => m.Code);
        var order = MaterialOrder(snap, types, BomTypes(snap));
        return demand.Keys.Union(owed).Where(mats.ContainsKey).OrderBy(m => order.IndexOf(m) is var i && i >= 0 ? i : int.MaxValue).ThenBy(m => m, StringComparer.Ordinal).Select(code =>
        {
            var m = mats[code]; var period = demand.GetValueOrDefault(code);
            var prev = stock.CarryClosing(orderId, m.Id, L, placeId);
            var sug = NplUnits.Suggest(Math.Max(0m, period - prev), m.Unit);
            var avail = stock.OnHand(code) - stock.ReservedForOthers(code, orderId);
            return new IssuePreviewLine(code, m.Name, m.Unit, period, prev, sug, avail);
        }).ToList();
    }

    /// <summary>Phiếu cấp nháp theo ô chủng loại × size (số chiếc) + dòng bộ cho BOM khai theo bộ (null = tự tính).</summary>
    public long CreateIssueDraftCells(long orderId, long placeId, IReadOnlyList<string> types, IReadOnlyList<IssueCell> cells, IReadOnlyList<OrderLine>? setRow,
        string docNo, string? overReason = null)
    {
        OrderService.RequireOpen(c, orderId);
        RequireReceiver(placeId);
        var drafts = Convert.ToInt32(Db.Scalar(c, "SELECT COUNT(*) FROM stock_doc WHERE order_id=$o AND issue_place_id=$p AND type='OUT' AND status='DRAFT' AND ref_doc_id IS NULL AND scope IS NOT NULL",
            null, ("$o", orderId), ("$p", placeId)));
        if (drafts > 0) throw new BusinessException("Nơi nhận này đã có phiếu cấp nháp chưa xác nhận – sửa số lượng trên phiếu nháp đó.");
        var (rows, variants, sets, errs) = FromCells(orderId, types, cells, setRow);
        if (errs.Count > 0) throw new BusinessException(string.Join("\n", errs));
        return WriteIssue(orderId, placeId, types, variants, rows, sets, docNo, overReason, null);
    }

    /// <summary>Sửa số lượng (ô chủng loại × size, dòng bộ) của phiếu cấp nháp: kiểm lại phần còn lại (trừ phần của chính phiếu), tính lại NPL.</summary>
    public void UpdateIssueDraftCells(long docId, IReadOnlyList<IssueCell> cells, IReadOnlyList<OrderLine>? setRow, string? overReason = null)
    {
        var d = Db.Query(c, "SELECT order_id,issue_place_id,status,doc_no,scope FROM stock_doc WHERE id=$i AND type='OUT' AND scope IS NOT NULL AND ref_doc_id IS NULL",
            r => (o: r.GetInt64(0), p: r.GetInt64(1), st: r.GetString(2), no: r.GetString(3), scope: r.GetString(4)), null, ("$i", docId)).SingleOrDefault();
        if (d == default) throw new BusinessException("Không phải phiếu cấp phát.");
        if (d.st != "DRAFT") throw new BusinessException("Chỉ sửa số lượng phiếu nháp.");
        OrderService.RequireOpen(c, d.o);
        var types = IssueScopes.Split(d.scope);
        var (rows, variants, sets, errs) = FromCells(d.o, types, cells, setRow);
        if (errs.Count > 0) throw new BusinessException(string.Join("\n", errs));
        WriteIssue(d.o, d.p, types, variants, rows, sets, d.no, overReason, docId);
    }

    /// <summary>Lập + xác nhận ngay phiếu cấp theo ô (thực cấp = đề xuất).</summary>
    public long IssueNowCells(long orderId, long placeId, IReadOnlyList<string> types, IReadOnlyList<IssueCell> cells, IReadOnlyList<OrderLine>? setRow,
        string docNo, string? overReason = null, Action<long>? beforeConfirm = null)
    {
        var id = CreateIssueDraftCells(orderId, placeId, types, cells, setRow, docNo, overReason);
        SaveProfile(placeId, types, IssueScopes.Split(Db.Scalar(c, "SELECT issue_variants FROM stock_doc WHERE id=$i", null, ("$i", id)) as string ?? ""));
        FillActualFromSuggested(id);
        beforeConfirm?.Invoke(id);
        try { stock.Confirm(id); }
        catch (BusinessException ex) { throw new BusinessException($"Đã lập phiếu nháp {docNo} nhưng chưa xác nhận được: {ex.Message}\nSửa thực cấp trên phiếu nháp rồi xác nhận."); }
        return id;
    }

    /// <summary>
    /// Số lượng phiếu cấp theo ô chủng loại × size (chiếc; lấy số lớn nhất giữa các loại BOM của phiếu – cùng một số sản phẩm)
    /// và dòng bộ ("(Bộ)", số bộ của BOM khai theo bộ). Màn hình, phiếu in dùng để hiện khung số lượng.
    /// </summary>
    public static List<IssueCell> DocCells(SqliteConnection c, long docId) =>
        Db.Query(c, "SELECT object,size_code,qty FROM issue_qty WHERE doc_id=$d ORDER BY id", r => (o: r.GetString(0), s: r.GetString(1), q: Db.D(r.GetString(2))), null, ("$d", docId))
            .GroupBy(x => (x.o, x.s)).Select(g => new IssueCell(g.Key.o, g.Key.s, g.Max(x => x.q))).ToList();

    void RequireReceiver(long placeId)
    {
        var place = Db.Query(c, "SELECT kind,active,name FROM place WHERE id=$i", r => (kind: r.GetString(0), active: r.GetInt32(1) == 1, name: r.GetString(2)), null, ("$i", placeId)).SingleOrDefault();
        if (place == default) throw new BusinessException("Nơi nhận không tồn tại.");
        if (!place.active) throw new BusinessException($"{place.name} đã ngừng sử dụng.");
        if (place.kind == "XUAT") throw new BusinessException($"{place.name} chỉ là nơi xuất, không nhận cấp phát.");
    }

    /// <summary>Kho nhập thực cấp. 0 được giữ nguyên (không tự thay bằng đề xuất). Trả về các cảnh báo (không chặn).</summary>
    public List<string> SetActual(long docId, string materialCode, decimal actual)
    {
        if (actual < 0) throw new BusinessException("Thực cấp không được âm.");
        var doc = Db.Query(c, "SELECT status,order_id FROM stock_doc WHERE id=$i", r => (st: r.GetString(0), o: r.IsDBNull(1) ? (long?)null : r.GetInt64(1)), null, ("$i", docId)).SingleOrDefault();
        if (doc == default || doc.st != "DRAFT") throw new BusinessException("Chỉ nhập thực cấp cho phiếu nháp.");
        var mid = new CatalogRepository(c).MaterialId(materialCode);
        var line = Db.Query(c, "SELECT id,qty_suggested FROM stock_doc_line WHERE doc_id=$d AND material_id=$m AND subst_of IS NULL",
            r => (id: r.GetInt64(0), sug: r.IsDBNull(1) ? (decimal?)null : Db.D(r.GetString(1))), null, ("$d", docId), ("$m", mid)).SingleOrDefault();
        if (line == default) throw new BusinessException($"NPL {materialCode} không có trong phiếu.");
        Db.Exec(c, "UPDATE stock_doc_line SET qty=$q, entered=1 WHERE id=$i", null, ("$q", Db.D(actual)), ("$i", line.id));
        var warns = new List<string>();
        if (line.sug is decimal s && actual > s) warns.Add($"{materialCode}: thực cấp {AuditLog.N(actual)} vượt đề xuất {AuditLog.N(s)}.");
        var avail = stock.OnHand(materialCode) - stock.ReservedForOthers(materialCode, doc.o, exceptDocId: docId);
        if (actual > avail) warns.Add($"{materialCode}: thực cấp {AuditLog.N(actual)} vượt tồn khả dụng {AuditLog.N(avail)}.");
        return warns;
    }

    /// <summary>
    /// Với mỗi NPL của phiếu cấp: nhu cầu của phiếu (định mức × số SP, gồm hao hụt) và số dư của nơi nhận TRƯỚC phiếu này
    /// (dương = dư phiếu cũ, được trừ; âm = thiếu phiếu cũ, được cộng). Phiếu đã xác nhận lấy từ sổ cân đối; phiếu nháp lấy số dư hiện tại.
    /// </summary>
    public Dictionary<string, (decimal demand, decimal previous)> CarryInfo(long docId)
    {
        var d = Db.Query(c, "SELECT order_id,issue_place_id,status FROM stock_doc WHERE id=$i AND type='OUT' AND scope IS NOT NULL AND ref_doc_id IS NULL",
            r => (o: r.IsDBNull(0) ? 0L : r.GetInt64(0), p: r.IsDBNull(1) ? (long?)null : r.GetInt64(1), st: r.GetString(2)), null, ("$i", docId)).FirstOrDefault();
        if (d == default) return new();
        var lines = Db.Query(c, "SELECT m.code,l.material_id,COALESCE(l.demand,'0') FROM stock_doc_line l JOIN material m ON m.id=l.material_id WHERE l.doc_id=$d AND l.subst_of IS NULL",
            r => (code: r.GetString(0), mid: r.GetInt64(1), demand: Db.D(r.GetString(2))), null, ("$d", docId));
        var opening = d.st == "CONFIRMED"
            ? Db.Query(c, "SELECT material_id,opening FROM carry_ledger WHERE doc_id=$d ORDER BY id", r => (mid: r.GetInt64(0), op: Db.D(r.GetString(1))), null, ("$d", docId))
                .GroupBy(x => x.mid).ToDictionary(g => g.Key, g => g.First().op)
            : lines.ToDictionary(l => l.mid, l => stock.CarryClosing(d.o, l.mid, IssueScopes.Place, d.p));
        return lines.ToDictionary(l => l.code, l => (l.demand, opening.GetValueOrDefault(l.mid)));
    }

    // ---------------- Cấp NPL thay thế ----------------

    /// <summary>
    /// Cấp NPL thay thế trên phiếu cấp nháp (vd. thiếu khóa 61 cm → cấp khóa 64 cm): thêm dòng xuất NPL thay thế,
    /// sổ cân đối ghi vào NPL GỐC theo hệ số (1 đơn vị thay thế = <paramref name="factor"/> đơn vị gốc). Thực cấp NPL gốc nhập riêng (thường giảm tương ứng).
    /// </summary>
    public long AddSubstitute(long docId, string originalCode, string substituteCode, decimal qty, decimal factor = 1m, string? reason = null)
    {
        if (qty <= 0) throw new BusinessException("Số lượng thay thế phải lớn hơn 0.");
        if (factor <= 0) throw new BusinessException("Hệ số quy đổi phải lớn hơn 0.");
        if (originalCode == substituteCode) throw new BusinessException("NPL thay thế phải khác NPL gốc.");
        var d = Db.Query(c, "SELECT status,type,scope,ref_doc_id,customer_id,doc_no FROM stock_doc WHERE id=$i",
            r => (st: r.GetString(0), t: r.GetString(1), scope: r.IsDBNull(2) ? null : r.GetString(2), refd: !r.IsDBNull(3), cust: r.IsDBNull(4) ? (long?)null : r.GetInt64(4), no: r.GetString(5)), null, ("$i", docId)).SingleOrDefault();
        if (d == default || d.t != "OUT" || d.scope is null || d.refd) throw new BusinessException("Chỉ cấp NPL thay thế trên phiếu cấp phát theo đơn.");
        if (d.st != "DRAFT") throw new BusinessException("Phiếu đã xác nhận.");
        var cat = new CatalogRepository(c);
        var orig = cat.MaterialId(originalCode); var sub = cat.MaterialId(substituteCode);
        if (Convert.ToInt32(Db.Scalar(c, "SELECT COUNT(*) FROM stock_doc_line WHERE doc_id=$d AND material_id=$m AND subst_of IS NULL", null, ("$d", docId), ("$m", orig))) == 0)
            throw new BusinessException($"{originalCode} không có trong phiếu cấp này.");
        if (d.cust is long k) cat.RequireMaterialOfCustomer(substituteCode, k);
        var id = Db.Insert(c, "INSERT INTO stock_doc_line(doc_id,material_id,qty,entered,subst_of,subst_factor) VALUES($d,$m,$q,1,$o,$f)", null,
            ("$d", docId), ("$m", sub), ("$q", Db.D(qty)), ("$o", orig), ("$f", Db.D(factor)));
        AuditLog.Write(c, "stock_doc", "Cấp NPL thay thế", d.no, null, $"{substituteCode} {AuditLog.N(qty)} thay cho {originalCode} (hệ số {AuditLog.N(factor)})", reason, docId);
        return id;
    }

    public void RemoveSubstitute(long docId, long lineId)
    {
        if (Db.Scalar(c, "SELECT status FROM stock_doc WHERE id=$i", null, ("$i", docId)) as string != "DRAFT") throw new BusinessException("Phiếu đã xác nhận.");
        if (Db.Exec(c, "DELETE FROM stock_doc_line WHERE id=$l AND doc_id=$d AND subst_of IS NOT NULL", null, ("$l", lineId), ("$d", docId)) == 0)
            throw new BusinessException("Không thấy dòng thay thế.");
    }

    // ---------------- Xuất bù ----------------

    (long order, string scope, long? place, long? toPlace) SourceIssue(long refDocId)
    {
        var o = Db.Query(c, "SELECT order_id,scope,status,type,issue_place_id,ref_doc_id,to_place_id FROM stock_doc WHERE id=$i",
            r => (order: r.IsDBNull(0) ? (long?)null : r.GetInt64(0), scope: r.IsDBNull(1) ? null : r.GetString(1), st: r.GetString(2), t: r.GetString(3),
                  place: r.IsDBNull(4) ? (long?)null : r.GetInt64(4), refd: !r.IsDBNull(5), to: r.IsDBNull(6) ? (long?)null : r.GetInt64(6)), null, ("$i", refDocId)).SingleOrDefault();
        if (o == default || o.order is null || o.scope is null || o.t != "OUT" || o.st != "CONFIRMED" || o.refd || Db.Scalar(c, "SELECT cancelled_by FROM stock_doc WHERE id=$i", null, ("$i", refDocId)) is long)
            throw new BusinessException("Xuất bù phải liên kết một phiếu cấp phát theo đơn đã xác nhận.");
        return (o.order.Value, IssueScopes.Ledger(o.scope), o.place, o.to);
    }

    /// <summary>Cảnh báo trước khi lập xuất bù. Bù thiếu: không vượt phần đang thiếu của nơi nhận. Bù hao hụt: NPL phải có trong định mức đã cấp cho nơi nhận.</summary>
    public List<string> SupplementWarnings(long refDocId, IReadOnlyList<(string material, decimal qty)> lines, SupplementKind kind)
    {
        var (order, scope, place, _) = SourceIssue(refDocId);
        var cat = new CatalogRepository(c);
        var w = new List<string>();
        foreach (var (m, q) in lines)
        {
            var mid = cat.MaterialId(m);
            if (kind == SupplementKind.BuThieu)
            {
                var shortage = Math.Max(0m, -stock.CarryClosing(order, mid, scope, place));
                if (q > shortage) w.Add($"{m}: bù thiếu {AuditLog.N(q)} vượt phần đang thiếu {AuditLog.N(shortage)} của nơi nhận này.");
            }
            else if (stock.CarryAccountedDemand(order, mid, scope, place) <= 0)
                w.Add($"{m}: không có trong định mức đã cấp cho nơi nhận này.");
        }
        return w;
    }

    /// <summary>
    /// Xuất bù: phiếu bổ sung liên kết phiếu cấp gốc, cùng đơn / nơi nhận / loại BOM. Loại bù quyết định cách ghi sổ cân đối.
    /// Cấp thêm ngoài định mức (<see cref="SupplementKind.BuHaoHut"/>) bắt buộc có lý do (PIN quản lý kiểm ở giao diện, như cấp vượt đơn).
    /// </summary>
    public long CreateSupplement(long refDocId, string docNo, IReadOnlyList<(string material, decimal qty)> lines, SupplementKind kind = SupplementKind.BuThieu, string? reason = null)
    {
        var (order, _, place, toPlace) = SourceIssue(refDocId);
        var scope = (string)Db.Scalar(c, "SELECT scope FROM stock_doc WHERE id=$i", null, ("$i", refDocId))!;   // ghi theo phiếu gốc để hiển thị
        OrderService.RequireOpen(c, order);
        var extra = kind == SupplementKind.BuHaoHut;
        reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (extra && reason is null) throw new BusinessException(ExtraIssue.Label + " phải có lý do (hỏng hóc, mất mát…).");
        using var tx = Db.Begin(c);
        var id = stock.CreateDraft("OUT", docNo, lines, order, extra ? $"{ExtraIssue.Label} – {reason}" : "Bù thiếu");
        Db.Exec(c, "UPDATE stock_doc SET scope=$s, ref_doc_id=$r, issue_place_id=$p, to_place_id=$tp, sub_kind=$k, extra_reason=$x WHERE id=$i", tx,
            ("$s", scope), ("$r", refDocId), ("$p", place), ("$tp", toPlace ?? place), ("$k", extra ? "BU_HAO_HUT" : "BU_THIEU"), ("$x", extra ? reason : null), ("$i", id));
        if (extra)
            AuditLog.Write(c, "stock_doc", ExtraIssue.Label, docNo, null,
                $"{Db.Scalar(c, "SELECT name FROM place WHERE id=$p", tx, ("$p", place)) ?? ""}: " + string.Join("; ", lines.Select(l => $"{l.material} {AuditLog.N(l.qty)}")), reason, id, tx);
        tx.Commit();
        return id;
    }

    /// <summary>Phiếu cấp gốc để gắn phiếu bù / cấp thêm: phiếu cấp phát đã xác nhận, chưa hủy, mới nhất của nơi nhận (sổ cân đối theo nơi nhận, không tách khâu).</summary>
    public long? LatestIssueDoc(long orderId, long placeId) => Db.Scalar(c,
        @"SELECT id FROM stock_doc WHERE order_id=$o AND issue_place_id=$p AND type='OUT' AND status='CONFIRMED' AND scope IS NOT NULL AND ref_doc_id IS NULL
          AND cancelled_by IS NULL AND reversal_of IS NULL ORDER BY id DESC LIMIT 1", null, ("$o", orderId), ("$p", placeId)) is long id ? id : null;

    /// <summary>Nơi nhận đã nhận cấp phát (đã xác nhận) của đơn – nơi được bù thiếu / cấp thêm.</summary>
    public List<(long Id, string Name)> IssuedPlaces(long orderId) => Db.Query(c,
        @"SELECT DISTINCT p.id,p.name FROM stock_doc d JOIN place p ON p.id=d.issue_place_id WHERE d.order_id=$o AND d.type='OUT' AND d.status='CONFIRMED'
          AND d.scope IS NOT NULL AND d.ref_doc_id IS NULL AND d.cancelled_by IS NULL AND d.reversal_of IS NULL ORDER BY p.name",
        r => (r.GetInt64(0), r.GetString(1)), null, ("$o", orderId));

    long SourceFor(long orderId, long placeId) => LatestIssueDoc(orderId, placeId)
        ?? throw new BusinessException("Nơi nhận này chưa nhận cấp phát nào (đã xác nhận) của đơn – chưa bù / cấp thêm được.");

    /// <summary>Bù thiếu / cấp thêm theo nơi nhận: không phải chọn phiếu cấp gốc, hệ thống gắn phiếu cấp mới nhất của nơi nhận đó.</summary>
    public long CreateSupplementForPlace(long orderId, long placeId, string docNo, IReadOnlyList<(string material, decimal qty)> lines, SupplementKind kind, string? reason = null) =>
        CreateSupplement(SourceFor(orderId, placeId), docNo, lines, kind, reason);

    public List<string> SupplementWarningsForPlace(long orderId, long placeId, IReadOnlyList<(string material, decimal qty)> lines, SupplementKind kind) =>
        SupplementWarnings(SourceFor(orderId, placeId), lines, kind);

    // ---------------- Trả NPL ----------------

    /// <summary>
    /// Trả NPL từ một nơi nhận về kho: khi xác nhận vừa tăng tồn vừa giảm lượng đã cấp của ĐÚNG nơi nhận/loại BOM
    /// (một nghiệp vụ, không tính hai lần). Không trả vượt lượng nơi đó đã nhận.
    /// </summary>
    public long CreateReturn(long orderId, long placeId, string docNo, IReadOnlyList<(string material, decimal qty)> lines)
    {
        OrderService.RequireOpen(c, orderId);
        const string scope = IssueScopes.Place;
        var id = stock.CreateDraft("RETURN", docNo, lines, orderId);
        // Trả từ nơi nhận về kho: nơi nhận của phiếu = kho nhập mặc định (nếu đã khai báo)
        Db.Exec(c, "UPDATE stock_doc SET scope=$s, issue_place_id=$p, from_place_id=$p, to_place_id=$k WHERE id=$i", null,
            ("$s", scope), ("$p", placeId), ("$k", new PlaceService(c).DefaultInTo), ("$i", id));
        return id;
    }

    // ---------------- Thu hồi việc về kho ----------------

    /// <summary>
    /// Thu hồi việc về kho (vd. đã giao gia công, nay chuyển chuyền nội bộ làm): phiếu RETURN của nơi nhận ghi số sản phẩm chưa làm
    /// (ô chủng loại × size, số âm ở issue_qty) và NPL tương ứng (điền sẵn = định mức × số thu hồi, sửa theo thực trả).
    /// Xác nhận: NPL vào tồn, sổ cân đối của nơi đó giảm đã nhận và giảm nhu cầu (trả chưa đủ NPL thì nơi đó còn dư phải trả),
    /// đã cấp của nơi đó giảm → đơn có lại phần để cấp cho nơi khác; nguồn nhập thành phẩm của nơi đó giảm theo.
    /// Không thu hồi vượt số đã cấp cho nơi đó, không thu hồi phần đã nộp thành phẩm. Lý do bắt buộc.
    /// </summary>
    public long CreateRecall(long orderId, long placeId, IReadOnlyList<string> types, IReadOnlyList<IssueCell> cells, string docNo, string reason)
    {
        OrderService.RequireOpen(c, orderId);
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessException("Thu hồi việc phải có lý do (vd. gia công chậm, chuyển chuyền nội bộ).");
        var (rows, variants, _, errs) = FromCells(orderId, types, cells, null);
        if (errs.Count > 0) throw new BusinessException(string.Join("\n", errs));
        rows = rows.Where(r => r.Qty > 0).ToList();
        // Mỗi ô chỉ thu hồi các loại BOM nơi đó đã nhận cho ô đó (vd. size B chỉ nhận Sản xuất, đã cắt ở nơi khác) – như số "thu hồi được" trên màn hình.
        // Ô không có loại nào đã nhận thì giữ nguyên để báo "vượt số đã cấp".
        var held = Db.Query(c, @"SELECT q.bom_type,q.object,q.size_code,q.qty FROM issue_qty q JOIN stock_doc d ON d.id=q.doc_id
                                 WHERE d.order_id=$o AND d.issue_place_id=$p AND d.ref_doc_id IS NULL AND d.cancelled_by IS NULL AND d.reversal_of IS NULL
                                   AND ((d.type='OUT' AND d.status='CONFIRMED') OR d.type='RETURN')",
                r => (k: (r.GetString(0), r.GetString(1), r.GetString(2)), q: Db.D(r.GetString(3))), null, ("$o", orderId), ("$p", placeId))
            .GroupBy(x => x.k).ToDictionary(g => g.Key, g => g.Sum(x => x.q));
        rows = rows.GroupBy(r => (r.Object, r.Size)).SelectMany(g =>
        {
            var got = g.Where(r => held.GetValueOrDefault((r.Type, r.Object, r.Size)) > 0).ToList();
            return got.Count > 0 ? got : g.ToList();
        }).ToList();
        errs.AddRange(RecallErrors(orderId, placeId, rows, null));
        if (errs.Count > 0) throw new BusinessException(string.Join("\n", errs));
        var raw = new Dictionary<string, decimal>();
        foreach (var g in rows.GroupBy(r => r.Type))
        {
            var (dm, issues) = DemandFor(orderId, g.Key, g.Select(r => new IssueQty(r.Object, r.Size, r.Qty)).ToList());
            if (issues.Count > 0) throw new BusinessException("Dữ liệu chưa đủ: " + string.Join("; ", issues));
            foreach (var kv in dm) raw[kv.Key] = raw.GetValueOrDefault(kv.Key) + kv.Value;
        }
        var demand = raw.Where(kv => kv.Value > 0).ToDictionary(kv => kv.Key, kv => DemandCalculator.Round(kv.Value));
        if (demand.Count == 0) throw new BusinessException("Phần thu hồi không có NPL theo định mức.");
        // NPL điền sẵn = định mức của phần thu hồi, nhưng không quá số nơi đó đang thực giữ (lúc cấp có thể thực cấp ít hơn định mức)
        var cat = new CatalogRepository(c); var ledger = IssueScopes.Ledger(IssueScopes.Place);
        // NPL đếm được (cuộn, cái…): trả nguyên đơn vị – làm tròn xuống (phần lẻ còn lại hiện là dư nhỏ của nơi đó, bỏ qua khi < 1)
        decimal Prefill(string m, decimal q) => NplUnits.IsCount(Db.Scalar(c, "SELECT unit FROM material WHERE code=$m", null, ("$m", m)) as string) ? Math.Floor(Math.Round(q, 4)) : q;
        decimal Holds(string m) => Math.Max(0m, stock.CarryIssued(orderId, cat.MaterialId(m), ledger, placeId));
        // nơi nhận giữ một phần bằng NPL thay thế: điền theo mã thực giữ
        var back = demand.OrderBy(kv => kv.Key, StringComparer.Ordinal).SelectMany(kv => SplitReturn(orderId, placeId, kv.Key, Prefill(kv.Key, Math.Min(kv.Value, Holds(kv.Key)))))
            .GroupBy(x => x.Material).Select(g => (g.Key, g.Sum(x => x.Qty))).ToList();
        var id = stock.CreateDraft("RETURN", docNo, back,
            orderId, "Thu hồi việc: " + reason.Trim());
        using var tx = Db.Begin(c, deferred: false);
        Db.Exec(c, "UPDATE stock_doc SET scope=$s, issue_place_id=$p, from_place_id=$p, to_place_id=$k, issue_variants=$v WHERE id=$i", tx,
            ("$s", IssueScopes.Place), ("$p", placeId), ("$k", new PlaceService(c).DefaultInTo), ("$v", string.Join(",", variants)), ("$i", id));
        Db.Exec(c, "UPDATE stock_doc_line SET entered=1 WHERE doc_id=$i", tx, ("$i", id));
        foreach (var (code, d) in demand)   // nhu cầu của phần thu hồi ghi âm: sổ cân đối giảm nhu cầu khi xác nhận
            Db.Exec(c, "UPDATE stock_doc_line SET demand=$d, qty_suggested=$q, entered=1 WHERE doc_id=$i AND material_id=(SELECT id FROM material WHERE code=$m)", tx,
                ("$d", Db.D(-d)), ("$q", Db.D(d)), ("$i", id), ("$m", code));
        foreach (var r in rows)
            Db.Exec(c, "INSERT INTO issue_qty(doc_id,bom_type,object,size_code,qty) VALUES($d,$t,$o,$s,$q)", tx, ("$d", id), ("$t", r.Type), ("$o", r.Object), ("$s", r.Size), ("$q", Db.D(-r.Qty)));
        AuditLog.Write(c, "stock_doc", "Thu hồi việc", docNo, null, $"{Db.Scalar(c, "SELECT name FROM place WHERE id=$p", tx, ("$p", placeId))} · {CellsText(rows)}", reason.Trim(), id, tx);
        tx.Commit();
        return id;
    }

    /// <summary>
    /// Kiểm tra số sản phẩm thu hồi (số dương) của một nơi nhận theo số liệu HIỆN TẠI: không vượt số đã cấp cho nơi đó
    /// (trừ phần đã / đang thu hồi ở phiếu khác), không thu hồi phần đã nộp thành phẩm (trừ cả phần đang ở phiếu thu hồi nháp khác).
    /// Gọi khi lập phiếu và lại khi xác nhận (giữa hai lúc đó nơi đó có thể đã nộp thêm thành phẩm, hoặc có phiếu thu hồi khác).
    /// </summary>
    List<string> RecallErrors(long orderId, long placeId, IReadOnlyList<IssueQtyRow> rows, long? self)
    {
        var errs = new List<string>();
        var others = Db.Query(c, @"SELECT d.id,d.type,d.status,q.bom_type,q.object,q.size_code,q.qty FROM issue_qty q JOIN stock_doc d ON d.id=q.doc_id
                                   WHERE d.order_id=$o AND d.issue_place_id=$p AND d.ref_doc_id IS NULL AND d.cancelled_by IS NULL AND d.reversal_of IS NULL
                                     AND ((d.type='OUT' AND d.status='CONFIRMED') OR d.type='RETURN') AND d.id<>$self",
                r => (doc: r.GetInt64(0), draftRecall: r.GetString(1) == "RETURN" && r.GetString(2) == "DRAFT", t: r.GetString(3), obj: r.GetString(4), size: r.GetString(5), q: Db.D(r.GetString(6))),
                null, ("$o", orderId), ("$p", placeId), ("$self", self ?? -1));
        // đã cấp (thực) cho nơi này, trừ phần đã / đang thu hồi
        var have = others.GroupBy(x => (x.t, x.obj, x.size)).ToDictionary(g => g.Key, g => g.Sum(x => x.q));
        var place = Db.Scalar(c, "SELECT name FROM place WHERE id=$p", null, ("$p", placeId)) as string ?? "";
        foreach (var r in rows)
        {
            var h = have.GetValueOrDefault((r.Type, r.Object, r.Size));
            if (r.Qty > h) errs.Add($"{IssueScopes.Label(r.Type)} – {(r.Object == IssueScopes.SetObject ? "bộ" : r.Object)} size {r.Size}: thu hồi {AuditLog.N(r.Qty)} vượt số đã cấp cho {place} ({AuditLog.N(Math.Max(0, h))}).");
        }
        // không thu hồi phần đã nộp thành phẩm (khâu ra thành phẩm của chủng loại); phần đang ở phiếu thu hồi nháp khác coi như đã thu hồi
        var snap = orders.LoadSnapshot(orderId); var bt = BomTypes(snap);
        var left = ProductionIssued(orderId).Where(x => x.PlaceId == placeId).GroupBy(x => (x.Variant, x.Size)).ToDictionary(g => g.Key, g => g.Sum(x => x.Qty));
        foreach (var d in others.Where(x => x.draftRecall).GroupBy(x => x.doc))
            foreach (var (v, size, q) in StagePieces(snap, bt, d.Select(x => (x.t, x.obj, x.size, x.q)).ToList()))
                left[(v, size)] = left.GetValueOrDefault((v, size)) + q;
        var recv = FgReceivedAt(orderId, placeId);
        foreach (var (v, size, q) in StagePieces(snap, bt, rows.Select(r => (r.Type, r.Object, r.Size, r.Qty)).ToList()))
        {
            var l = left.GetValueOrDefault((v, size)) - recv.GetValueOrDefault((v, size));
            if (q > l) errs.Add($"{v} size {size}: {place} đã nộp {AuditLog.N(recv.GetValueOrDefault((v, size)))} thành phẩm, chỉ thu hồi được {AuditLog.N(Math.Max(0, l))}.");
        }
        return errs;
    }

    /// <summary>Số thành phẩm (chiếc) một nơi đã nộp cho đơn theo chủng loại × size (phiếu nhập chưa hủy).</summary>
    Dictionary<(string Variant, string Size), decimal> FgReceivedAt(long orderId, long placeId) =>
        Db.Query(c, @"SELECT l.variant_code,l.size_code,l.qty FROM fg_line l JOIN fg_doc d ON d.id=l.doc_id
                      WHERE d.order_id=$o AND d.place_id=$p AND d.type='IN' AND d.cancelled_at IS NULL",
                r => (k: (r.GetString(0), r.GetString(1)), q: Db.D(r.GetString(2))), null, ("$o", orderId), ("$p", placeId))
            .GroupBy(x => x.k).ToDictionary(g => g.Key, g => g.Sum(x => x.q));

    /// <summary>Kiểm tra lại phiếu thu hồi việc (nháp) ngay lúc xác nhận – xem <see cref="RecallErrors"/>. Rỗng = hợp lệ.</summary>
    public List<string> RecallErrorsOnConfirm(long docId)
    {
        var d = Db.Query(c, "SELECT order_id,issue_place_id FROM stock_doc WHERE id=$i AND type='RETURN'", r => (o: r.GetInt64(0), p: r.GetInt64(1)), null, ("$i", docId)).SingleOrDefault();
        if (d == default) return new();
        return RecallErrors(d.o, d.p, DocQuantities(docId).Select(r => r with { Qty = -r.Qty }).ToList(), docId);
    }

    /// <summary>
    /// Phần thu hồi được của một nơi nhận: các loại BOM nơi đó đã nhận, và theo ô (chủng loại, size) số sản phẩm
    /// = đã cấp − đã / đang thu hồi (nhỏ nhất qua các loại BOM), trừ phần đã nộp thành phẩm.
    /// </summary>
    public (List<string> Types, Dictionary<(string Variant, string Size), decimal> Cells) RecallCapacity(long orderId, long placeId)
    {
        var have = Db.Query(c, @"SELECT q.bom_type,q.object,q.size_code,q.qty FROM issue_qty q JOIN stock_doc d ON d.id=q.doc_id
                                 WHERE d.order_id=$o AND d.issue_place_id=$p AND d.ref_doc_id IS NULL AND d.cancelled_by IS NULL AND d.reversal_of IS NULL
                                   AND ((d.type='OUT' AND d.status='CONFIRMED') OR d.type='RETURN')",
                r => (k: (r.GetString(0), r.GetString(1), r.GetString(2)), q: Db.D(r.GetString(3))), null, ("$o", orderId), ("$p", placeId))
            .GroupBy(x => x.k).ToDictionary(g => g.Key, g => g.Sum(x => x.q));
        var types = IssueScopes.Types.Where(t => have.Any(kv => kv.Key.Item1 == t && kv.Value > 0)).ToList();
        var snap = orders.LoadSnapshot(orderId); var lines = orders.LoadLines(orderId);
        var recv = FgReceivedAt(orderId, placeId);
        var cells = new Dictionary<(string, string), decimal>();
        foreach (var v in snap.Variants)
            foreach (var l in lines)
            {
                var per = types.Select(t => have.TryGetValue((t, v.Code, l.DefaultSize), out var q) ? q
                                          : have.GetValueOrDefault((t, IssueScopes.SetObject, l.DefaultSize)) * v.QtyPerSet)
                               .Where(q => q > 0).ToList();
                if (per.Count == 0) continue;
                var left = per.Min() - recv.GetValueOrDefault((v.Code, l.DefaultSize));
                if (left > 0) cells[(v.Code, l.DefaultSize)] = left;
            }
        return (types, cells);
    }

    /// <summary>Số sản phẩm ghi trên phiếu thu hồi (số dương), vd. "AO 110/56: 40".</summary>
    public string RecallText(long docId) => CellsText(DocQuantities(docId).Select(r => r with { Qty = -r.Qty }));

    /// <summary>Phiếu RETURN có số sản phẩm thu hồi (issue_qty) = phiếu thu hồi việc.</summary>
    public static bool IsRecall(SqliteConnection c, long docId) => Convert.ToInt64(Db.Scalar(c, "SELECT COUNT(*) FROM issue_qty q JOIN stock_doc d ON d.id=q.doc_id WHERE d.id=$d AND d.type='RETURN'", null, ("$d", docId))) > 0;

    /// <summary>Các khóa (nơi nhận, loại BOM) đã có trong sổ cân đối của đơn.</summary>
    public List<(long? place, string placeName, string scope)> LedgerKeys(long orderId) =>
        Db.Query(c, @"SELECT DISTINCT l.place_id,COALESCE(p.name,'(chưa có nơi nhận)'),l.scope FROM carry_ledger l LEFT JOIN place p ON p.id=l.place_id WHERE l.order_id=$o ORDER BY 2,3",
            r => (r.IsDBNull(0) ? (long?)null : r.GetInt64(0), r.GetString(1), r.GetString(2)), null, ("$o", orderId));

    // ---------------- Điều chuyển NPL dư ----------------

    /// <summary>
    /// Điều chuyển NPL DƯ đang ở một nơi nhận (đơn / nơi nhận / loại BOM) sang nơi nhận khác hoặc đơn khác cùng khách hàng.
    /// Chỉ trong phạm vi số dư dương của nguồn; NPL phải có trong BOM loại đích của đơn nhận; không đổi tồn kho; ghi sổ hai phía trong một giao dịch.
    /// Phần dư được trừ vào đề xuất các lần cấp sau của nơi nhận đích.
    /// </summary>
    public long TransferSurplus(string docNo, long fromOrderId, long fromPlaceId, long toOrderId, long toPlaceId,
        IReadOnlyList<SurplusLine> lines, string? reason = null)
    {
        const string fromScope = IssueScopes.Place, toScope = IssueScopes.Place;
        if (fromOrderId == toOrderId && fromPlaceId == toPlaceId) throw new BusinessException("Nơi chuyển và nơi nhận phải khác nhau.");
        if (lines.Count == 0) throw new BusinessException("Chưa có dòng nào.");
        if (lines.GroupBy(l => l.Material).FirstOrDefault(g => g.Count() > 1) is { } dup)   // mỗi dòng kiểm riêng với số dư → hai dòng cùng mã sẽ chuyển vượt
            throw new BusinessException($"{dup.Key} ghi {dup.Count()} dòng – gộp thành một dòng.");
        OrderService.RequireOpen(c, fromOrderId); OrderService.RequireOpen(c, toOrderId);
        RequireReceiver(toPlaceId);
        long Cust(long o) => Convert.ToInt64(Db.Scalar(c, "SELECT customer_id FROM \"order\" WHERE id=$o", null, ("$o", o)));
        if (Cust(fromOrderId) != Cust(toOrderId)) throw new BusinessException("Chỉ điều chuyển giữa các đơn cùng khách hàng; khác khách hàng dùng Chuyển NPL giữa khách hàng.");
        var snap = orders.LoadSnapshot(toOrderId);
        var targetMats = snap.Boms.SelectMany(b => b.Lines.Select(l => l.Material)).ToHashSet();
        var cat = new CatalogRepository(c);
        var errs = new List<string>();
        foreach (var (l, i) in lines.Select((l, i) => (l, i + 1)))
        {
            if (l.Qty <= 0) { errs.Add($"Dòng {i}: số lượng phải dương."); continue; }
            if (!targetMats.Contains(l.Material)) { errs.Add($"Dòng {i}: {l.Material} không có trong BOM của đơn nhận."); continue; }
            var surplus = stock.CarryClosing(fromOrderId, cat.MaterialId(l.Material), fromScope, fromPlaceId);
            if (l.Qty > surplus) errs.Add($"Dòng {i}: {l.Material} chuyển {AuditLog.N(l.Qty)} vượt số dư {AuditLog.N(Math.Max(0, surplus))} của nơi chuyển.");
            else if (SplitReturn(fromOrderId, fromPlaceId, l.Material, l.Qty) is { Count: > 0 } held && held[0].Qty < l.Qty)
                errs.Add($"Dòng {i}: nơi chuyển chỉ giữ {AuditLog.N(held[0].Qty)} {l.Material}, phần còn lại là NPL thay thế ({string.Join(", ", held.Skip(1).Select(h => $"{h.Material} {AuditLog.N(h.Qty)}"))}) – trả phần đó về kho rồi cấp lại.");
        }
        if (errs.Count > 0) throw new BusinessException(string.Join("\n", errs));
        var now = Db.Date(DateTime.Now);
        var mids = lines.Select(l => l.Material).Distinct().ToDictionary(m => m, cat.MaterialId);   // tra mã trước khi mở transaction
        using var tx = Db.Begin(c, deferred: false);
        var id = Db.Insert(c, @"INSERT INTO surplus_transfer(doc_no,from_order_id,from_place_id,from_scope,to_order_id,to_place_id,to_scope,reason,created_at)
                                VALUES($n,$fo,$fp,$fs,$to,$tp,$ts,$r,$t)", tx,
            ("$n", docNo), ("$fo", fromOrderId), ("$fp", fromPlaceId), ("$fs", fromScope), ("$to", toOrderId), ("$tp", toPlaceId), ("$ts", toScope), ("$r", reason), ("$t", now));
        foreach (var l in lines)
        {
            var mid = mids[l.Material];
            Db.Exec(c, "INSERT INTO surplus_transfer_line(transfer_id,material_id,qty) VALUES($i,$m,$q)", tx, ("$i", id), ("$m", mid), ("$q", Db.D(l.Qty)));
            Ledger(fromOrderId, mid, fromScope, fromPlaceId, -l.Qty, id, now, tx);
            Ledger(toOrderId, mid, toScope, toPlaceId, l.Qty, id, now, tx);
        }
        string Key(long o, long p, string _) => $"{Db.Scalar(c, "SELECT order_no FROM \"order\" WHERE id=$o", tx, ("$o", o))}/{Db.Scalar(c, "SELECT code FROM place WHERE id=$p", tx, ("$p", p))}";
        AuditLog.Write(c, "stock_doc", "Điều chuyển dư", docNo, Key(fromOrderId, fromPlaceId, fromScope),
            Key(toOrderId, toPlaceId, toScope) + " · " + string.Join("; ", lines.Select(l => $"{l.Material}: {AuditLog.N(l.Qty)}")), reason, id, tx);
        tx.Commit();
        return id;
    }

    void Ledger(long order, long mid, string scope, long place, decimal issued, long transferId, string now, SqliteTransaction tx)
    {
        var opening = stock.CarryClosing(order, mid, scope, place, tx);
        Db.Exec(c, @"INSERT INTO carry_ledger(order_id,material_id,scope,place_id,opening,issued,demand,loss,closing,surplus_transfer_id,created_at)
                     VALUES($o,$m,$s,$p,$op,$i,'0','0',$cl,$st,$t)", tx,
            ("$o", order), ("$m", mid), ("$s", scope), ("$p", place), ("$op", Db.D(opening)), ("$i", Db.D(issued)), ("$cl", Db.D(opening + issued)), ("$st", transferId), ("$t", now));
    }

    /// <summary>Số dư đang DƯ (dương) của một đơn theo nơi nhận / loại BOM / mã NPL – nguồn cho điều chuyển và trả kho.</summary>
    public List<(long PlaceId, string Place, string Scope, string Material, decimal Surplus)> Surpluses(long orderId) =>
        Settlement(orderId).Where(s => s.Due > 0 && s.PlaceId is not null).Select(s => (s.PlaceId!.Value, s.Place, s.Scope, s.Material, s.Due)).ToList();

    // ---------------- Quyết toán ----------------

    /// <summary>Tiến độ cấp theo size của mọi loại BOM và đối tượng: đơn hàng / đã cấp / đang nháp / còn lại.</summary>
    public List<(string Type, IssuableObject Obj, SizeProgress P)> Progress(long orderId)
    {
        var snap = orders.LoadSnapshot(orderId); var lines = orders.LoadLines(orderId); var names = VariantNames(orderId);
        return IssueScopes.Types.SelectMany(t => Objects(orderId, t, snap, lines, names).SelectMany(o => o.Sizes.Select(p => (t, o, p)))).ToList();
    }

    /// <summary>
    /// Quyết toán NPL theo nơi nhận / loại BOM / mã NPL từ sổ cân đối:
    /// nhu cầu (định mức × số lượng đã cấp), đã cấp (không gồm hao hụt), bù hao hụt, trả/chuyển đi, số dư (= số dư cuối mới nhất).
    /// </summary>
    public List<SettlementLine> Settlement(long orderId)
    {
        // Phiếu đã hủy và phiếu đảo của nó triệt tiêu nhau: bỏ cả cặp để "Đã cấp" / "Trả" chỉ gồm nghiệp vụ thật.
        var rows = Db.Query(c, @"SELECT l.place_id,COALESCE(p.name,'(chưa có nơi nhận)'),l.scope,m.code,m.name,m.unit,l.issued,l.loss,l.demand,COALESCE(l.order_adjust,0),l.writeoff_id IS NOT NULL
                                 FROM carry_ledger l JOIN material m ON m.id=l.material_id LEFT JOIN place p ON p.id=l.place_id LEFT JOIN stock_doc d ON d.id=l.doc_id
                                 WHERE l.order_id=$o AND (d.id IS NULL OR (d.cancelled_by IS NULL AND d.reversal_of IS NULL))",
            r => (pid: r.IsDBNull(0) ? (long?)null : r.GetInt64(0), place: r.GetString(1), scope: r.GetString(2), mat: r.GetString(3), name: r.GetString(4), unit: r.GetString(5),
                  issued: Db.D(r.GetString(6)), loss: Db.D(r.GetString(7)), demand: Db.D(r.GetString(8)), adj: r.GetInt64(9) == 1, wo: r.GetInt64(10) == 1), null, ("$o", orderId));
        return rows.GroupBy(r => (r.pid, r.place, r.scope, r.mat, r.name, r.unit))
            .Select(g =>
            {
                var issued = g.Where(r => r.issued > 0).Sum(r => r.issued);
                var returned = -g.Where(r => r.issued < 0).Sum(r => r.issued);
                var loss = g.Where(r => !r.wo).Sum(r => r.loss); var written = g.Where(r => r.wo).Sum(r => r.loss);
                var demand = g.Sum(r => r.demand);
                var over = -g.Where(r => r.adj).Sum(r => r.demand);
                return new SettlementLine(g.Key.place, g.Key.pid, g.Key.scope, g.Key.mat, g.Key.name, g.Key.unit, demand, issued - loss, loss, returned, issued - loss - returned - demand - written, over, written);
            })
            .OrderBy(r => r.Place).ThenBy(r => r.Scope).ThenBy(r => r.Material, StringComparer.Ordinal).ToList();
    }

    // ---------------- Duyệt hao hụt (mục 79) ----------------

    /// <summary>
    /// Duyệt hao hụt phần dư nơi nhận không trả lại được (đầu tấm, lỗi vải, mất…): lý do bắt buộc, giao diện yêu cầu PIN quản lý.
    /// Không đụng tồn kho (NPL đã ra khỏi kho); sổ cân đối ghi hao hụt, số dư của nơi nhận giảm → đóng được đơn. Không duyệt quá số dư.
    /// </summary>
    public void WriteOff(long orderId, long placeId, IReadOnlyList<(string material, decimal qty)> lines, string docNo, string reason)
    {
        OrderService.RequireOpen(c, orderId);
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessException("Duyệt hao hụt phải có lý do.");
        if (lines.Count == 0) throw new BusinessException("Không có phần dư nào để duyệt hao hụt.");
        PeriodLockService.EnsureOpen(c, DateTime.Now, "duyệt hao hụt");
        var cat = new CatalogRepository(c); var now = Db.Date(DateTime.Now);
        var items = lines.GroupBy(l => l.material).Select(g => (mat: g.Key, id: cat.MaterialId(g.Key), qty: g.Sum(x => x.qty))).ToList();
        using var tx = Db.Begin(c, deferred: false);
        foreach (var l in items)
        {
            var bal = stock.CarryClosing(orderId, l.id, IssueScopes.Place, placeId, tx);
            if (l.qty <= 0) throw new BusinessException($"{l.mat}: số lượng hao hụt phải dương.");
            if (l.qty > bal) throw new BusinessException($"{l.mat}: hao hụt {AuditLog.N(l.qty)} vượt số dư {AuditLog.N(Math.Max(0, bal))} của nơi nhận.");
            var id = Db.Insert(c, "INSERT INTO loss_writeoff(doc_no,order_id,place_id,material_id,qty,reason,created_at) VALUES($n,$o,$p,$m,$q,$r,$t)", tx,
                ("$n", docNo), ("$o", orderId), ("$p", placeId), ("$m", l.id), ("$q", Db.D(l.qty)), ("$r", reason.Trim()), ("$t", now));
            WriteOffLedger(orderId, l.id, placeId, l.qty, id, now, tx);
        }
        AuditLog.Write(c, "order", "Duyệt hao hụt", docNo, null, $"{OrderPlace(orderId, placeId, tx)}: " + string.Join("; ", items.Select(l => $"{l.mat} {AuditLog.N(l.qty)}")), reason.Trim(), orderId, tx);
        tx.Commit();
    }

    /// <summary>Hủy một dòng duyệt hao hụt (đơn còn mở): ghi dòng đối ứng, phần đó trở lại là dư nơi nhận phải trả.</summary>
    public void CancelWriteOff(long id, string docNo, string reason)
    {
        var w = Db.Query(c, @"SELECT w.order_id,w.place_id,w.material_id,w.qty,w.doc_no,m.code FROM loss_writeoff w JOIN material m ON m.id=w.material_id
                              WHERE w.id=$i AND w.cancelled_by IS NULL AND w.reversal_of IS NULL",
            r => (o: r.GetInt64(0), p: r.GetInt64(1), m: r.GetInt64(2), q: Db.D(r.GetString(3)), no: r.GetString(4), code: r.GetString(5)), null, ("$i", id)).SingleOrDefault();
        if (w == default) throw new BusinessException("Dòng duyệt hao hụt không tồn tại hoặc đã hủy.");
        OrderService.RequireOpen(c, w.o);
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessException("Hủy duyệt hao hụt phải có lý do.");
        PeriodLockService.EnsureOpen(c, DateTime.Now, "hủy duyệt hao hụt");
        var now = Db.Date(DateTime.Now);
        using var tx = Db.Begin(c, deferred: false);
        var rid = Db.Insert(c, "INSERT INTO loss_writeoff(doc_no,order_id,place_id,material_id,qty,reason,created_at,reversal_of) VALUES($n,$o,$p,$m,$q,$r,$t,$i)", tx,
            ("$n", docNo), ("$o", w.o), ("$p", w.p), ("$m", w.m), ("$q", Db.D(-w.q)), ("$r", $"Hủy {w.no}: {reason.Trim()}"), ("$t", now), ("$i", id));
        Db.Exec(c, "UPDATE loss_writeoff SET cancelled_by=$r WHERE id=$i", tx, ("$r", rid), ("$i", id));
        WriteOffLedger(w.o, w.m, w.p, -w.q, rid, now, tx);
        AuditLog.Write(c, "order", "Hủy duyệt hao hụt", w.no, $"{OrderPlace(w.o, w.p, tx)}: {w.code} {AuditLog.N(w.q)}", null, reason.Trim(), w.o, tx);
        tx.Commit();
    }

    string OrderPlace(long orderId, long placeId, SqliteTransaction tx) =>
        $"{Db.Scalar(c, "SELECT order_no FROM \"order\" WHERE id=$o", tx, ("$o", orderId))} / {Db.Scalar(c, "SELECT name FROM place WHERE id=$p", tx, ("$p", placeId))}";

    void WriteOffLedger(long order, long mid, long place, decimal loss, long writeOffId, string now, SqliteTransaction tx)
    {
        var opening = stock.CarryClosing(order, mid, IssueScopes.Place, place, tx);
        Db.Exec(c, @"INSERT INTO carry_ledger(order_id,material_id,scope,place_id,opening,issued,demand,loss,closing,writeoff_id,created_at)
                     VALUES($o,$m,$s,$p,$op,'0','0',$l,$cl,$w,$t)", tx,
            ("$o", order), ("$m", mid), ("$s", IssueScopes.Place), ("$p", place), ("$op", Db.D(opening)), ("$l", Db.D(loss)), ("$cl", Db.D(opening - loss)), ("$w", writeOffId), ("$t", now));
    }

    /// <summary>Các dòng hao hụt đã duyệt còn hiệu lực của đơn.</summary>
    public List<WriteOffRow> WriteOffs(long orderId) =>
        Db.Query(c, @"SELECT w.id,w.doc_no,w.place_id,p.name,m.code,m.unit,w.qty,w.reason,w.created_at FROM loss_writeoff w JOIN place p ON p.id=w.place_id JOIN material m ON m.id=w.material_id
                      WHERE w.order_id=$o AND w.cancelled_by IS NULL AND w.reversal_of IS NULL ORDER BY w.id",
            r => new WriteOffRow(r.GetInt64(0), r.GetString(1), r.GetInt64(2), r.GetString(3), r.GetString(4), r.GetString(5), Db.D(r.GetString(6)), r.GetString(7), Db.Date(r.GetString(8))), null, ("$o", orderId));

    /// <summary>
    /// Nơi chỉ nhận BOM Tổ cắt và không nộp thành phẩm (nhà cắt): sản phẩm của nơi này là bán thành phẩm, không theo dõi qua kho (mục 79)
    /// → quyết toán lấy số lượng đã giao cắt làm số lượng hoàn thành.
    /// </summary>
    public HashSet<long> CuttingPlaces(long orderId)
    {
        var fg = Db.Query(c, "SELECT DISTINCT place_id FROM fg_doc WHERE order_id=$o AND type='IN' AND cancelled_at IS NULL AND place_id IS NOT NULL", r => r.GetInt64(0), null, ("$o", orderId)).ToHashSet();
        return Db.Query(c, @"SELECT DISTINCT d.issue_place_id,q.bom_type FROM issue_qty q JOIN stock_doc d ON d.id=q.doc_id
                             WHERE d.order_id=$o AND d.type='OUT' AND d.status='CONFIRMED' AND d.ref_doc_id IS NULL AND d.cancelled_by IS NULL AND d.reversal_of IS NULL
                               AND d.issue_place_id IS NOT NULL AND CAST(q.qty AS REAL)>0", r => (p: r.GetInt64(0), t: r.GetString(1)), null, ("$o", orderId))
            .GroupBy(x => x.p).Where(g => !fg.Contains(g.Key) && g.All(x => x.t == IssueScopes.ToCat)).Select(g => g.Key).ToHashSet();
    }

    /// <summary>
    /// Định mức NPL của số thành phẩm mỗi nơi đã nộp (quyết toán theo tổ khi đóng đơn): theo các loại BOM nơi đó đã nhận cho từng chủng loại / bộ,
    /// số lượng = thành phẩm đã nộp (chủng loại, chiếc) hoặc số bộ đồng bộ đã nộp (BOM theo bộ). Nơi chưa nộp thành phẩm không có trong kết quả.
    /// </summary>
    public Dictionary<(long Place, string Material), decimal> FinishedGoodsNorm(long orderId)
    {
        var res = new Dictionary<(long, string), decimal>();
        var recv = Db.Query(c, @"SELECT d.place_id,l.variant_code,l.size_code,l.qty FROM fg_line l JOIN fg_doc d ON d.id=l.doc_id
                                 WHERE d.order_id=$o AND d.type='IN' AND d.cancelled_at IS NULL AND d.place_id IS NOT NULL",
                r => (p: r.GetInt64(0), v: r.GetString(1), s: r.GetString(2), q: Db.D(r.GetString(3))), null, ("$o", orderId))
            .GroupBy(x => x.p).ToDictionary(g => g.Key, g => g.GroupBy(x => (x.v, x.s)).ToDictionary(h => h.Key, h => h.Sum(x => x.q)));
        if (recv.Count == 0) return res;
        var snap = orders.LoadSnapshot(orderId);
        foreach (var (place, got) in recv)
        {
            var have = Db.Query(c, @"SELECT DISTINCT q.bom_type,q.object FROM issue_qty q JOIN stock_doc d ON d.id=q.doc_id
                                     WHERE d.order_id=$o AND d.issue_place_id=$p AND d.type='OUT' AND d.status='CONFIRMED' AND d.ref_doc_id IS NULL
                                       AND d.cancelled_by IS NULL AND d.reversal_of IS NULL AND CAST(q.qty AS REAL)>0",
                r => (t: r.GetString(0), obj: r.GetString(1)), null, ("$o", orderId), ("$p", place));
            var sizes = got.Keys.Select(k => k.s).Distinct().ToList();
            foreach (var g in have.GroupBy(h => h.t))
            {
                var qty = new List<IssueQty>();
                foreach (var obj in g.Select(h => h.obj))
                    if (obj == IssueScopes.SetObject)
                        foreach (var z in sizes)
                        {
                            var sets = snap.Variants.Count == 0 ? 0m : snap.Variants.Min(v => Math.Floor(got.GetValueOrDefault((v.Code, z)) / (v.QtyPerSet == 0 ? 1 : v.QtyPerSet)));
                            if (sets > 0) qty.Add(new IssueQty(obj, z, sets));
                        }
                    else
                        foreach (var ((v, z), q) in got.Where(kv => kv.Key.v == obj && kv.Value > 0)) qty.Add(new IssueQty(v, z, q));
                if (qty.Count == 0) continue;
                var (dm, _) = DemandFor(orderId, g.Key, qty);
                foreach (var (m, q) in dm) res[(place, m)] = res.GetValueOrDefault((place, m)) + q;
            }
        }
        return res.ToDictionary(kv => kv.Key, kv => DemandCalculator.Round(kv.Value));
    }

    // ---------------- Giảm đơn sau khi đã cấp ----------------

    /// <summary>
    /// Nhu cầu NPL của phần đã cấp VƯỢT số lượng đơn mà không có lý do cấp vượt (thường do giảm đơn sau khi đã cấp),
    /// theo nơi nhận / mã NPL. Phần vượt được tính cho phiếu cấp sau cùng (lũy kế theo thứ tự phiếu vượt quá số lượng đơn);
    /// phần vượt nằm trên phiếu có lý do cấp vượt (đã nhập PIN) là hợp lệ, không tính.
    /// </summary>
    public Dictionary<(long place, string material), decimal> OverOrderDemand(long orderId)
    {
        var snap = orders.LoadSnapshot(orderId); var lines = orders.LoadLines(orderId); var bt = BomTypes(snap);
        var raw = new Dictionary<(long, string), decimal>();
        foreach (var t in IssueScopes.Types)
        {
            List<IssuableObject> objs;
            try { objs = Objects(orderId, t, snap, lines, new()); } catch (BusinessException) { continue; }
            var ordered = objs.SelectMany(o => o.Sizes.Select(s => (k: (o.Code, s.Size), s.Ordered))).ToDictionary(x => x.k, x => x.Ordered);
            var rows = Db.Query(c, @"SELECT d.issue_place_id,d.over_reason IS NOT NULL,q.object,q.size_code,q.qty FROM issue_qty q JOIN stock_doc d ON d.id=q.doc_id
                                     WHERE d.order_id=$o AND q.bom_type=$t AND d.type IN ('OUT','RETURN') AND d.status='CONFIRMED' AND d.ref_doc_id IS NULL AND d.cancelled_by IS NULL
                                     ORDER BY d.id,q.id",
                r => (place: r.IsDBNull(0) ? (long?)null : r.GetInt64(0), reasoned: r.GetInt64(1) == 1, obj: r.GetString(2), size: r.GetString(3), q: Db.D(r.GetString(4))),
                null, ("$o", orderId), ("$t", t));
            var perPlace = new Dictionary<long, List<IssueQty>>();
            foreach (var g in rows.GroupBy(r => (r.obj, r.size)))
            {
                var ord = ordered.GetValueOrDefault(g.Key);
                decimal cum = 0;
                // Các phần vượt theo thứ tự phiếu; luôn giữ tổng phần vượt = max(0, lũy kế − đơn).
                var parts = new List<(long? place, bool reasoned, decimal q)>();
                foreach (var r in g)
                {
                    var before = cum; cum += r.q;
                    if (r.q < 0)
                    {   // phiếu thu hồi việc: số thu hồi trừ trước vào phần vượt của chính nơi đó, rồi bớt phần vượt (phiếu sau trước) cho khớp lũy kế mới
                        var back = -r.q;
                        for (var i = parts.Count - 1; i >= 0 && back > 0; i--)
                            if (parts[i].place == r.place) { var take = Math.Min(back, parts[i].q); parts[i] = parts[i] with { q = parts[i].q - take }; back -= take; }
                        var extra = parts.Sum(x => x.q) - Math.Max(0m, cum - ord);
                        for (var i = parts.Count - 1; i >= 0 && extra > 0; i--) { var take = Math.Min(extra, parts[i].q); parts[i] = parts[i] with { q = parts[i].q - take }; extra -= take; }
                        continue;
                    }
                    var excess = cum - Math.Max(ord, before);
                    if (excess > 0) parts.Add((r.place, r.reasoned, excess));
                }
                foreach (var x in parts.Where(x => x.q > 0 && !x.reasoned && x.place is not null))
                {
                    var p = x.place!.Value;
                    if (!perPlace.TryGetValue(p, out var list)) perPlace[p] = list = new();
                    list.Add(new IssueQty(g.Key.obj, g.Key.size, x.q));
                }
            }
            foreach (var (p, qs) in perPlace)
                foreach (var kv in DemandFor(snap, bt, t, qs).demand) raw[(p, kv.Key)] = raw.GetValueOrDefault((p, kv.Key)) + kv.Value;
        }
        return raw.ToDictionary(kv => kv.Key, kv => DemandCalculator.Round(kv.Value));
    }

    /// <summary>
    /// Ghi sổ cân đối cho phần cấp vượt đơn (giảm đơn sau khi đã cấp / hủy phiếu sau khi đã giảm đơn):
    /// nhu cầu của phần vượt được trừ khỏi nhu cầu của nơi nhận → thành DƯ phải trả kho hoặc điều chuyển trước khi đóng đơn.
    /// Chỉ ghi phần chênh lệch so với các lần đã ghi (gọi lại nhiều lần không ghi trùng).
    /// </summary>
    public void ReconcileOverOrder(long orderId)
    {
        var target = OverOrderDemand(orderId);
        const string L = IssueScopes.Place;
        var ledger = Db.Query(c, @"SELECT l.place_id,m.code,l.material_id,l.demand,COALESCE(l.order_adjust,0) FROM carry_ledger l JOIN material m ON m.id=l.material_id
                                   WHERE l.order_id=$o AND l.scope=$s AND l.place_id IS NOT NULL",
            r => (p: r.GetInt64(0), code: r.GetString(1), mid: r.GetInt64(2), dm: Db.D(r.GetString(3)), adj: r.GetInt64(4) == 1), null, ("$o", orderId), ("$s", L));
        var posted = ledger.Where(x => x.adj).GroupBy(x => (x.p, x.code)).ToDictionary(g => g.Key, g => -g.Sum(x => x.dm));
        // Không trừ quá nhu cầu nơi nhận đã nhận (BOM điều chỉnh sau có thể làm nhu cầu phần vượt lớn hơn lúc cấp).
        var recorded = ledger.Where(x => !x.adj).GroupBy(x => (x.p, x.code)).ToDictionary(g => g.Key, g => (g.Sum(x => x.dm), g.First().mid));
        var changes = new List<(long p, string code, long mid, decimal delta)>();
        foreach (var k in target.Keys.Union(posted.Keys))
        {
            if (!recorded.TryGetValue(k, out var rec)) continue;
            var want = Math.Min(Math.Max(0m, target.GetValueOrDefault(k)), Math.Max(0m, rec.Item1));
            var delta = want - posted.GetValueOrDefault(k);
            if (delta != 0) changes.Add((k.Item1, k.Item2, rec.mid, delta));
        }
        if (changes.Count == 0) return;
        var now = Db.Date(DateTime.Now);
        using var tx = Db.Begin(c, deferred: false);
        foreach (var x in changes)
        {
            var opening = stock.CarryClosing(orderId, x.mid, L, x.p, tx);
            Db.Exec(c, @"INSERT INTO carry_ledger(order_id,material_id,scope,place_id,opening,issued,demand,loss,closing,order_adjust,created_at)
                         VALUES($o,$m,$s,$p,$op,'0',$dm,'0',$cl,1,$t)", tx,
                ("$o", orderId), ("$m", x.mid), ("$s", L), ("$p", x.p), ("$op", Db.D(opening)), ("$dm", Db.D(-x.delta)), ("$cl", Db.D(opening + x.delta)), ("$t", now));
        }
        var no = Db.Scalar(c, "SELECT order_no FROM \"order\" WHERE id=$o", tx, ("$o", orderId)) as string;
        AuditLog.Write(c, "order", "Cấp vượt đơn → dư nơi nhận", no, null,
            string.Join("; ", changes.Select(x => $"{Db.Scalar(c, "SELECT name FROM place WHERE id=$p", tx, ("$p", x.p))} / {x.code}: dư {AuditLog.Signed(x.delta)}")),
            "Số lượng đơn nhỏ hơn số đã cấp: NPL của phần vượt phải trả kho hoặc điều chuyển", orderId, tx);
        tx.Commit();
    }

    /// <summary>Một lần sau khi nâng cấp: ghi dư nơi nhận cho các đơn đang mở đã giảm dưới số đã cấp từ trước.</summary>
    public void ReconcileAllOnce()
    {
        const string key = "reconcile_over_order_v1";
        if (Db.Scalar(c, "SELECT value FROM app_setting WHERE key=$k", null, ("$k", key)) is not null) return;
        var ids = Db.Query(c, @"SELECT DISTINCT o.id FROM ""order"" o JOIN audit_log a ON a.entity='order' AND a.entity_id=o.id AND a.action='Điều chỉnh' WHERE o.status='OPEN'", r => r.GetInt64(0));
        foreach (var id in ids) { try { ReconcileOverOrder(id); } catch (BusinessException) { } }
        Db.Exec(c, "INSERT INTO app_setting(key,value) VALUES($k,'1')", null, ("$k", key));
    }

    /// <summary>
    /// Đóng đơn có quyết toán: nơi nhận còn DƯ thì không cho đóng (trả kho hoặc điều chuyển);
    /// còn THIẾU (nơi nhận thiếu NPL hoặc chưa cấp hết số lượng đơn) thì chỉ đóng khi người dùng xác nhận.
    /// </summary>
    static string Where(SettlementLine x) => x.Scope == IssueScopes.Place ? $"{x.Place} / " : $"{x.Place} / {IssueScopes.Label(x.Scope)} / ";

    static string ToleratedKey(long orderId) => $"close_tolerated:{orderId}";
    static string ToleratedLine(SettlementLine x) => $"{x.PlaceId}|{x.Scope}|{x.Material}";

    /// <summary>Dòng dư được chấp nhận theo dung sai khi đóng đơn: (nơi nhận|phạm vi|mã NPL) → số dư lúc đóng.</summary>
    public Dictionary<string, decimal> ToleratedOnClose(long orderId)
    {
        var v = Db.Scalar(c, "SELECT value FROM app_setting WHERE key=$k", null, ("$k", ToleratedKey(orderId))) as string;
        var d = new Dictionary<string, decimal>();
        foreach (var l in (v ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var p = l.Split('\t');
            if (p.Length == 2 && decimal.TryParse(p[1], System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var q)) d[p[0]] = q;
        }
        return d;
    }

    /// <summary>Dòng dư này đã được chấp nhận (dung sai) khi đóng đơn và không tăng thêm sau đó.</summary>
    public bool ToleratedAtClose(SettlementLine x, Dictionary<string, decimal> tolerated) =>
        tolerated.TryGetValue(ToleratedLine(x), out var q) && x.Due <= q + 0.0001m;

    public void CloseOrder(long orderId, bool allowShortage = false)
    {
        ReconcileOverOrder(orderId);
        var s = Settlement(orderId);
        // Dung sai (cấu hình, mặc định tắt): dư nhỏ ≤ x% nhu cầu của dòng được coi là hao hụt tự nhiên, không chặn đóng đơn
        var tolPct = new CompanyInfo(c).CloseTolerancePct;
        bool Tolerated(SettlementLine x) => tolPct > 0 && x.Demand > 0 && x.Due <= x.Demand * tolPct / 100m;
        var tolerated = s.Where(x => x.Due > 0 && Tolerated(x)).ToList();
        var surplus = s.Where(x => x.Due > 0 && !Tolerated(x)).ToList();
        if (surplus.Count > 0)
            throw new BusinessException("Còn NPL dư, cần trả kho, điều chuyển hoặc duyệt hao hụt (phần không trả lại được) trước khi đóng đơn:\n" +
                string.Join("\n", surplus.Select(x => $"  {Where(x)}{x.Material}: dư {AuditLog.N(x.Due)} {x.Unit}")));
        var msgs = s.Where(x => x.Due < 0)
            .Select(x => $"  {Where(x)}{x.Material}: thiếu {AuditLog.N(-x.Due)} {x.Unit}").ToList();
        msgs.AddRange(Progress(orderId).Where(p => p.P.Ordered - p.P.Issued > 0)
            .Select(p => $"  {IssueScopes.Label(p.Type)} / {p.Obj.Label} size {p.P.Size}: chưa cấp {AuditLog.N(p.P.Ordered - p.P.Issued)} / {AuditLog.N(p.P.Ordered)}"));
        if (msgs.Count > 0 && !allowShortage) throw new ShortageOnCloseException("Đơn còn chưa cấp đủ:\n" + string.Join("\n", msgs));
        orders.SetStatus(orderId, false);
        // Nhớ các dòng dư đã chấp nhận theo dung sai để kiểm tra toàn vẹn không báo "đã đóng nhưng còn dư" mãi
        Db.Exec(c, "INSERT INTO app_setting(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=$v", null,
            ("$k", ToleratedKey(orderId)), ("$v", string.Join("\n", tolerated.Select(x => ToleratedLine(x) + "\t" + x.Due.ToString(System.Globalization.CultureInfo.InvariantCulture)))));
        if (tolerated.Count > 0)
            AuditLog.Write(c, "order", "Đóng đơn – dư coi là hao hụt", Db.Scalar(c, "SELECT order_no FROM \"order\" WHERE id=$o", null, ("$o", orderId)) as string ?? "", null,
                string.Join("; ", tolerated.Select(x => $"{Where(x)}{x.Material}: {AuditLog.N(x.Due)} {x.Unit}")), $"Dung sai {AuditLog.N(tolPct)}% nhu cầu", orderId);
    }

    // ---------------- Thao tác nhanh ----------------

    /// <summary>Hồ sơ nơi nhận: loại BOM và chủng loại nơi đó hay làm (nhớ từ lần cấp gần nhất).</summary>
    public (List<string> types, List<string> variants) Profile(long placeId)
    {
        var v = Db.Scalar(c, "SELECT value FROM app_setting WHERE key=$k", null, ("$k", $"place_profile:{placeId}")) as string;
        if (v is null) return (PlaceService.BomTypesOf(new PlaceService(c).Stage(placeId)).ToList(), new());   // chưa cấp lần nào: theo khâu của nơi (UX-03)
        var p = v.Split('|');
        return (IssueScopes.Split(p[0]).ToList(), p.Length > 1 ? p[1].Split(',', StringSplitOptions.RemoveEmptyEntries).ToList() : new());
    }

    public void SaveProfile(long placeId, IEnumerable<string> types, IEnumerable<string> variants) =>
        Db.Exec(c, "INSERT INTO app_setting(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=$v", null,
            ("$k", $"place_profile:{placeId}"), ("$v", IssueScopes.Join(types) + "|" + string.Join(",", variants)));

    /// <summary>Đặt thực cấp = đề xuất cho mọi dòng chưa nhập của phiếu nháp.</summary>
    public void FillActualFromSuggested(long docId)
    {
        foreach (var l in new Queries(c).DocLines(docId).Where(l => !l.Entered)) SetActual(docId, l.Material, l.Suggested ?? 0);
    }

    /// <summary>
    /// Cấp ngay: lập phiếu, thực cấp = đề xuất, xác nhận trong một bước; nhớ hồ sơ nơi nhận.
    /// Không xác nhận được (vd. thiếu tồn) thì giữ phiếu nháp và báo lý do.
    /// </summary>
    public long IssueNow(long orderId, long placeId, IReadOnlyList<string> types, IReadOnlyList<string> variants, IReadOnlyList<OrderLine> sets, string docNo, string? overReason = null,
        Action<long>? beforeConfirm = null)
    {   // beforeConfirm: việc còn phải làm khi phiếu còn nháp (vd. ghi nơi xuất / nơi nhận) – sau xác nhận phiếu đã khóa
        var id = CreateIssueDraft(orderId, placeId, types, variants, sets, docNo, overReason);
        SaveProfile(placeId, types, variants);
        FillActualFromSuggested(id);
        beforeConfirm?.Invoke(id);
        try { stock.Confirm(id); }
        catch (BusinessException ex) { throw new BusinessException($"Đã lập phiếu nháp {docNo} nhưng chưa xác nhận được: {ex.Message}\nSửa thực cấp trên phiếu nháp rồi xác nhận."); }
        return id;
    }

    /// <summary>
    /// Lượng phải trả (tính theo mã gốc) tách thành các mã nơi nhận THỰC GIỮ: mã gốc trước, thiếu thì mã thay thế (quy đổi theo hệ số).
    /// Dòng đầu luôn là mã gốc (có thể = 0).
    /// </summary>
    public List<(string Material, decimal Qty)> SplitReturn(long orderId, long placeId, string material, decimal qty)
    {
        var mid = new CatalogRepository(c).MaterialId(material);
        var subs = stock.SubstitutesAt(orderId, placeId, mid);
        if (subs.Count == 0) return new() { (material, qty) };
        var own = Math.Min(qty, Math.Max(0m, stock.CarryIssued(orderId, mid, IssueScopes.Place, placeId) - subs.Sum(s => s.Qty * s.Factor)));
        var res = new List<(string, decimal)> { (material, own) }; var rest = qty - own;
        foreach (var s in subs)
        {
            var isCount = NplUnits.IsCount(Db.Scalar(c, "SELECT unit FROM material WHERE code=$m", null, ("$m", s.Code)) as string);
            var q = Math.Min(s.Qty, rest / s.Factor); q = isCount ? Math.Floor(Math.Round(q, 4)) : Math.Round(q, 4, MidpointRounding.ToZero);
            if (q <= 0) continue;
            res.Add((s.Code, q)); rest -= q * s.Factor;
        }
        return res;
    }

    /// <summary>Phần đang dư của nơi nhận, ghi theo mã thực giữ (gộp dòng cùng mã).</summary>
    public List<(string Material, decimal Qty)> SurplusToReturn(long orderId, long placeId) =>
        Settlement(orderId).Where(s => s.PlaceId == placeId && s.Due > 0).SelectMany(s => SplitReturn(orderId, placeId, s.Material, s.Due))
            .Where(x => x.Qty > 0).GroupBy(x => x.Material).Select(g => (g.Key, g.Sum(x => x.Qty))).ToList();

    /// <summary>Trả toàn bộ phần đang dư của nơi nhận về kho (lập + xác nhận).</summary>
    public long ReturnSurplus(long orderId, long placeId, string docNo)
    {
        var lines = SurplusToReturn(orderId, placeId);
        if (lines.Count == 0) throw new BusinessException("Nơi nhận này không có NPL dư.");
        var id = CreateReturn(orderId, placeId, docNo, lines);
        stock.Confirm(id);
        return id;
    }

    /// <summary>Bù toàn bộ phần đang thiếu của nơi nhận (gắn phiếu cấp gần nhất của nơi đó; lập + xác nhận).</summary>
    public long SupplementShortage(long orderId, long placeId, string docNo)
    {
        var lines = Settlement(orderId).Where(s => s.PlaceId == placeId && s.Due < 0).Select(s => (s.Material, -s.Due)).ToList();
        if (lines.Count == 0) throw new BusinessException("Nơi nhận này không thiếu NPL.");
        var src = Db.Scalar(c, @"SELECT id FROM stock_doc WHERE order_id=$o AND issue_place_id=$p AND type='OUT' AND status='CONFIRMED' AND ref_doc_id IS NULL
                                 AND scope IS NOT NULL AND cancelled_by IS NULL AND reversal_of IS NULL ORDER BY id DESC LIMIT 1", null, ("$o", orderId), ("$p", placeId))
            ?? throw new BusinessException("Nơi nhận chưa có phiếu cấp đã xác nhận để bù.");
        var id = CreateSupplement(Convert.ToInt64(src), docNo, lines, SupplementKind.BuThieu);
        var srcDoc = new Queries(c).Docs().First(x => x.Id == Convert.ToInt64(src));
        new PlaceService(c).SetDocPlaces(id, srcDoc.FromPlaceId, srcDoc.ToPlaceId ?? placeId);
        stock.Confirm(id);
        return id;
    }
}
