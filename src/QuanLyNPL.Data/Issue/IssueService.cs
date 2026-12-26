using Microsoft.Data.Sqlite;
using QuanLyNPL.Core;

namespace QuanLyNPL.Data;

/// <summary>
/// Cấp phát NPL theo SỐ LƯỢNG SẢN PHẨM cho NƠI NHẬN:
/// đơn hàng = tổng cần sản xuất. Mỗi phiếu cấp: nơi nhận + các loại BOM được tích (Tổ cắt / Sản xuất / Đóng gói; tích cả ba = trọn gói A–Z)
/// + các chủng loại được tích (tích tất cả = cấp cả bộ; một = lẻ chủng loại; vài = gộp) + số bộ theo size.
/// Số lượng mỗi chủng loại = số bộ × SL chủng loại/bộ. BOM theo bộ (Đóng gói) chỉ áp dụng khi cấp cả bộ.
/// Lũy kế số lượng cấp mỗi loại BOM / đối tượng / size không vượt đơn hàng.
/// Cân đối (thừa/thiếu) tính riêng theo nơi nhận; số dư của tổ này không dùng cho tổ khác.
/// </summary>
public sealed partial class IssueService(SqliteConnection c, OrderService orders, StockService stock)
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
    /// Phân rã lựa chọn (loại BOM, chủng loại, số bộ theo size) thành số lượng từng loại BOM / đối tượng / size.
    /// BOM theo bộ của một loại chỉ áp dụng khi chọn đủ tất cả chủng loại.
    /// </summary>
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
}
