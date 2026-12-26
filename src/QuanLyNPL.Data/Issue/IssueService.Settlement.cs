using Microsoft.Data.Sqlite;
using QuanLyNPL.Core;

namespace QuanLyNPL.Data;

/// <summary>Quyết toán · Duyệt hao hụt (mục 79) · Giảm đơn sau khi đã cấp.</summary>
public sealed partial class IssueService
{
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
}
