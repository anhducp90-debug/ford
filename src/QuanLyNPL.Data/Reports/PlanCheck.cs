namespace QuanLyNPL.Data;

/// <summary>Một đơn đang mở trong bảng đáp ứng nhiều đơn. On = có tính vào nhu cầu; HeldText = NPL đơn đang giữ (giữ kho, phiếu cấp nháp).</summary>
public sealed record PlanOrder(long Id, string No, string Product, DateTime? Due, bool On, string Stage, int ShortCount, bool Incomplete, string HeldText);
/// <summary>Một mã NPL: tồn dùng được, tổng còn phải cấp, thừa (+) / thiếu (−; null = chưa đủ dữ liệu BOM), phần của từng đơn được tính.</summary>
public sealed record PlanRow(string Code, string Name, string Unit, decimal Free, decimal Need, decimal? Balance, IReadOnlyDictionary<long, (decimal Need, decimal Short)> Cells);
public sealed record PlanCheckResult(IReadOnlyList<PlanOrder> Orders, IReadOnlyList<PlanRow> Rows)
{
    public IEnumerable<PlanOrder> Counted => Orders.Where(o => o.On);
    public int ShortMaterials => Rows.Count(r => r.Balance < 0);
}

/// <summary>
/// Nhu cầu chung của các đơn đang mở (mục 76, 78, 82). Đơn bỏ tích ở Kiểm tra đáp ứng (plan_off) không cộng vào nhu cầu; NPL đơn đó đang giữ vẫn trừ khỏi tồn dùng được.
/// Mọi màn báo thừa / thiếu chung (Kiểm tra đáp ứng, Tổng quan, Tồn hiện tại, Phiếu nhập) dùng chung các hàm ở đây.
/// </summary>
public sealed partial class ReportService
{
    public sealed record PlanNeed(long Id, string No, bool On, bool Incomplete, Dictionary<string, decimal> Need, Dictionary<string, decimal> Held);

    /// <summary>Orders theo thứ tự ưu tiên: hạn giao sớm trước (chưa có hạn xếp cuối), cùng hạn thì đơn lập trước.</summary>
    public sealed record PlanData(List<PlanNeed> Orders, HashSet<string> Unknown)
    {
        public IEnumerable<PlanNeed> On => Orders.Where(o => o.On);
        /// <summary>Tổng còn phải cấp theo mã của các đơn được tính.</summary>
        public Dictionary<string, decimal> Need { get; } = Sum(Orders.Where(o => o.On).SelectMany(o => o.Need));
        /// <summary>NPL các đơn không tính đang giữ (giữ kho + phiếu cấp nháp).</summary>
        public Dictionary<string, decimal> HeldByOff { get; } = Sum(Orders.Where(o => !o.On).SelectMany(o => o.Held));
        static Dictionary<string, decimal> Sum(IEnumerable<KeyValuePair<string, decimal>> xs)
        {
            var d = new Dictionary<string, decimal>(StringComparer.Ordinal);
            foreach (var (k, v) in xs) d[k] = d.GetValueOrDefault(k) + v;
            return d;
        }
    }

    /// <summary>
    /// Phần các đơn đang mở còn phải cấp = max(0, nhu cầu − đã cấp). Mã thuộc đơn được tính mà chưa đủ dữ liệu BOM nằm trong Unknown (không kết luận).
    /// <paramref name="all"/>: tính cả đơn đã bỏ tích; <paramref name="include"/>: luôn tính đơn này (đang xem riêng đơn đó).
    /// </summary>
    public PlanData OpenPlan(bool all = false, long? include = null, long? customerId = null)
    {
        var list = new List<PlanNeed>(); var unknown = new HashSet<string>(StringComparer.Ordinal);
        var held = Db.Query(c, $@"SELECT d.order_id,m.code,{StockService.HeldQty} FROM stock_doc_line l JOIN stock_doc d ON d.id=l.doc_id JOIN material m ON m.id=l.material_id
                                  WHERE d.type='OUT' AND d.status='DRAFT' AND d.order_id IS NOT NULL
                                  UNION ALL SELECT r.order_id,m.code,r.qty FROM reservation r JOIN material m ON m.id=r.material_id WHERE r.active=1",
            r => (order: r.GetInt64(0), code: r.GetString(1), q: Db.D(r.GetString(2)))).ToLookup(x => x.order);
        using var scope = stock.ReadScope();
        foreach (var (o, no, off) in Db.Query(c, "SELECT id,order_no,plan_off FROM \"order\" WHERE status='OPEN' AND ($k IS NULL OR customer_id=$k) ORDER BY due_date IS NULL, due_date, id",
                     r => (r.GetInt64(0), r.GetString(1), r.GetInt32(2) == 1), null, ("$k", customerId)))
        {
            var on = all || !off || o == include;
            var need = new Dictionary<string, decimal>(StringComparer.Ordinal);
            var mine = held[o].GroupBy(x => x.code).Select(g => (g.Key, q: g.Sum(x => x.q))).Where(x => x.q > 0).ToDictionary(x => x.Key, x => x.q, StringComparer.Ordinal);
            var incomplete = false;
            if (on)
            {
                var demand = orders.CalculateDemand(o);
                if (!demand.OrderComplete)
                {
                    incomplete = true;
                    foreach (var m in orders.LoadSnapshot(o).Boms.SelectMany(b => b.Lines.Select(l => l.Material))) unknown.Add(m);
                }
                else foreach (var l in stock.CheckOrder(o, demand).Lines)
                {
                    if (l.Incomplete) { incomplete = true; unknown.Add(l.MaterialCode); }
                    need[l.MaterialCode] = need.GetValueOrDefault(l.MaterialCode) + Math.Max(0m, l.Demand - l.Issued);
                }
            }
            list.Add(new(o, no, on, incomplete, need, mine));
        }
        return new(list, unknown);
    }

    /// <summary>Tồn dùng được cho các đơn được tính = tồn thực tế − phiếu xuất nháp không theo đơn − NPL các đơn không tính đang giữ.</summary>
    public Dictionary<string, decimal> PlanFree(PlanData plan)
    {
        var free = OnHandAll();
        foreach (var (k, v) in SumBy($"SELECT m.code,{StockService.HeldQty} FROM stock_doc_line l JOIN stock_doc d ON d.id=l.doc_id JOIN material m ON m.id=l.material_id WHERE d.type='OUT' AND d.status='DRAFT' AND d.order_id IS NULL")
                     .Concat(plan.HeldByOff)) free[k] = free.GetValueOrDefault(k) - v;
        return free;
    }

    /// <summary>
    /// Chia tồn dùng được cho các đơn: phần đơn đã giữ (giữ kho, phiếu nháp) thuộc về đơn đó, phần còn lại theo thứ tự ưu tiên. Trả về số thiếu của từng đơn.
    /// </summary>
    static Dictionary<long, decimal> ShortByOrder(string mat, decimal free, IEnumerable<PlanNeed> on)
    {
        var list = on.Select(o => (o.Id, need: o.Need.GetValueOrDefault(mat), held: o.Held.GetValueOrDefault(mat))).ToList();
        var got = new Dictionary<long, decimal>(); free = Math.Max(0m, free);
        foreach (var o in list) { var t = Math.Min(free, Math.Min(o.need, o.held)); got[o.Id] = t; free -= t; }
        foreach (var o in list) { var t = Math.Min(free, o.need - got[o.Id]); got[o.Id] += t; free -= t; }
        return list.ToDictionary(o => o.Id, o => o.need - got[o.Id]);
    }

    /// <summary>
    /// UX-11 (mục 77): theo mã NPL – các đơn mở được tính còn phải cấp (Need) và thừa (+) / thiếu (−) NGAY BÂY GIỜ (Balance, như cột của Tồn hiện tại;
    /// null = chưa đủ dữ liệu BOM). Phiếu nhập cộng số đang nhập vào Balance để thấy "sau phiếu này".
    /// </summary>
    public Dictionary<string, (decimal Need, decimal? Balance)> OpenNeedBalance()
    {
        var plan = OpenPlan(); var free = PlanFree(plan);
        return plan.Need.Keys.Union(free.Keys).ToDictionary(k => k,
            k => (plan.Need.GetValueOrDefault(k), plan.Unknown.Contains(k) ? (decimal?)null : free.GetValueOrDefault(k) - plan.Need.GetValueOrDefault(k)), StringComparer.Ordinal);
    }

    /// <summary>
    /// UX-01 (mục 76): mã NPL thiếu khi tính CHUNG các đơn đang mở được tính = tồn dùng được − Σ phần còn phải cấp &lt; 0.
    /// <paramref name="orderId"/> có giá trị: chỉ các mã đơn đó còn phải cấp (đơn đã bỏ tích vẫn được cộng khi xem riêng), kèm các đơn khác cùng cần.
    /// Từng đơn có thể tự "đủ" nhưng cộng lại thiếu: báo để thủ kho đòi khách giao bù sớm. Mã chưa đủ dữ liệu BOM không kết luận.
    /// </summary>
    public List<CrossShort> CrossOrderShortage(long? orderId = null)
    {
        var plan = OpenPlan(include: orderId); var res = new List<CrossShort>();
        var me = orderId is null ? null : plan.Orders.SingleOrDefault(o => o.Id == orderId);
        if (orderId is not null && me is null) return res;
        var free = PlanFree(plan);
        var units = Db.Query(c, "SELECT code,unit FROM material", r => (r.GetString(0), r.GetString(1))).ToDictionary(x => x.Item1, x => x.Item2, StringComparer.Ordinal);
        foreach (var m in (me?.Need ?? plan.Need).Where(kv => kv.Value > 0 && !plan.Unknown.Contains(kv.Key)).Select(kv => kv.Key).OrderBy(m => m, StringComparer.Ordinal))
        {
            var bal = free.GetValueOrDefault(m) - plan.Need[m];
            if (bal >= 0) continue;
            var others = plan.On.Where(o => o.Id != orderId && o.Need.GetValueOrDefault(m) > 0).Select(o => o.No).ToList();
            if (me is not null && others.Count == 0) continue;   // chỉ đơn này cần: đã báo ở dòng thiếu của chính đơn
            res.Add(new CrossShort(m, units.GetValueOrDefault(m, ""), -bal, others) { ShortByDue = me is null ? null : ShortByOrder(m, free.GetValueOrDefault(m), plan.On)[me.Id] });
        }
        return res;
    }

    /// <summary>"Không tính 2 đơn chưa sản xuất: DH-1, DH-2" ("" = mọi đơn mở đều được tính).</summary>
    public string ExcludedText(long? customerId = null)
    {
        var no = Db.Query(c, "SELECT order_no FROM \"order\" WHERE status='OPEN' AND plan_off=1 AND ($k IS NULL OR customer_id=$k) ORDER BY due_date IS NULL, due_date, id",
            r => r.GetString(0), null, ("$k", customerId));
        return no.Count == 0 ? "" : $"Không tính {no.Count} đơn chưa sản xuất: {string.Join(", ", no)}";
    }

    /// <summary>Mục 82: đáp ứng nhiều đơn của một khách – mã thiếu nhiều nhất lên đầu, đơn xếp theo hạn giao.</summary>
    public PlanCheckResult PlanCheck(long customerId)
    {
        var plan = OpenPlan(customerId: customerId); var free = PlanFree(plan); var on = plan.On.ToList();
        var mats = Db.Query(c, "SELECT code,name,unit FROM material", r => (code: r.GetString(0), name: r.GetString(1), unit: r.GetString(2))).ToDictionary(m => m.code, StringComparer.Ordinal);
        var rows = plan.Need.Where(kv => kv.Value > 0).Select(kv => kv.Key).Union(plan.Unknown).Select(m =>
            {
                var sh = ShortByOrder(m, free.GetValueOrDefault(m), on); var need = plan.Need.GetValueOrDefault(m); var f = free.GetValueOrDefault(m);
                return new PlanRow(m, mats[m].name, mats[m].unit, f, need, plan.Unknown.Contains(m) ? null : f - need,
                    on.Where(o => o.Need.GetValueOrDefault(m) > 0).ToDictionary(o => o.Id, o => (o.Need[m], sh[o.Id])));
            })
            .OrderBy(r => r.Balance is null ? 1 : r.Balance < 0 ? 0 : 2).ThenBy(r => r.Code, StringComparer.Ordinal).ToList();
        var info = new Queries(c).Orders(customerId, "OPEN").ToDictionary(o => o.Id);
        var names = Db.Query(c, "SELECT id,name FROM product", r => (r.GetInt64(0), r.GetString(1))).ToDictionary(x => x.Item1, x => x.Item2);
        var docs = Db.Query(c, "SELECT order_id,status FROM stock_doc WHERE type='OUT' AND scope IS NOT NULL AND order_id IS NOT NULL AND cancelled_by IS NULL AND reversal_of IS NULL",
            r => (o: r.GetInt64(0), st: r.GetString(1))).ToLookup(x => x.o, x => x.st);
        return new(plan.Orders.Select(o => new PlanOrder(o.Id, o.No, names[info[o.Id].ProductId], info[o.Id].DueDate, o.On,
            docs[o.Id].Contains("CONFIRMED") ? "Đang sản xuất" : docs[o.Id].Any() ? "Có phiếu cấp nháp" : "Chưa cấp NPL",
            rows.Count(r => r.Balance is not null && r.Cells.TryGetValue(o.Id, out var x) && x.Short > 0), o.Incomplete,
            string.Join(", ", o.Held.OrderBy(h => h.Key, StringComparer.Ordinal).Select(h => $"{h.Key} {AuditLog.N(h.Value)} {mats[h.Key].unit}")))).ToList(), rows);
    }

    /// <summary>Bảng xuất Excel / PDF của đáp ứng nhiều đơn: mỗi đơn hai cột còn cần / thiếu.</summary>
    public ReportTable PlanTable(long customerId, bool onlyShortage = false)
    {
        var p = PlanCheck(customerId); var on = p.Counted.ToList();
        var filters = new List<string> { "Tính cho " + (on.Count == 0 ? "0 đơn" : $"{on.Count} đơn: " + string.Join(", ", on.Select(o => o.No + (o.Due is DateTime d ? $" (hạn {d:dd/MM/yyyy})" : "")))) };
        if (ExcludedText(customerId) is { Length: > 0 } ex) filters.Add(ex);
        if (on.Any(o => o.Incomplete)) filters.Add("Chưa đủ dữ liệu BOM: " + string.Join(", ", on.Where(o => o.Incomplete).Select(o => o.No)));
        filters.Add("Đơn hạn giao sớm được tính trước; NPL đơn đã giữ kho hoặc có phiếu cấp nháp thuộc về đơn đó.");
        return new("Đáp ứng NPL nhiều đơn", filters,
            new[] { "Mã NPL", "Tên", "ĐVT", "Tồn dùng được", "Tổng còn cần", "Thừa / thiếu", "Trạng thái" }.Concat(on.SelectMany(o => new[] { o.No + " còn cần", o.No + " thiếu" })).ToList(),
            p.Rows.Where(r => !onlyShortage || r.Balance < 0).Select(r => new object?[] { r.Code, r.Name, r.Unit, r.Free, r.Need, r.Balance, r.Balance is null ? "CHƯA ĐỦ DỮ LIỆU" : r.Balance < 0 ? "THIẾU" : r.Balance > 0 ? "THỪA" : "ĐỦ" }
                .Concat(on.SelectMany(o => r.Cells.TryGetValue(o.Id, out var x) ? new object?[] { x.Need, r.Balance is null ? null : x.Short } : new object?[] { null, null })).ToArray()).ToList())
            { CustomerId = customerId };
    }
}
