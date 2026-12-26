namespace QuanLyNPL.Data;

/// <summary>Báo cáo vận hành kho: nhập kho, xuất kho, tồn theo nhóm, sắp hết, vượt tối đa, chậm luân chuyển, nhà cung cấp.</summary>
/// <summary>Mã NPL thiếu khi tính chung các đơn đang mở (UX-01): số thiếu, các đơn mở khác cùng cần.</summary>
public sealed record CrossShort(string Material, string Unit, decimal Short, IReadOnlyList<string> OtherOrders)
{
    /// <summary>
    /// UX-01 đầy đủ (mục 78): nếu ưu tiên đơn có hạn giao sớm hơn (cùng hạn: lập trước), đơn đang xem còn thiếu bao nhiêu mã này
    /// (0 = đơn này được ưu tiên đủ, phần thiếu rơi vào đơn hạn muộn hơn). Null khi gọi không theo một đơn.
    /// </summary>
    public decimal? ShortByDue { get; init; }
}

public sealed partial class ReportService
{
    sealed record Mat(string Code, string Name, string Unit, string Cust, string? Group, decimal? Min, decimal? Max, string? Location, string Supplier, long? SupplierId);

    List<Mat> Mats(ReportFilter f) =>
        Db.Query(c, @"SELECT m.code,m.name,m.unit,COALESCE(k.code,'(chưa gán)'),m.grp,m.min_qty,m.max_qty,m.location,COALESCE(s.code,''),m.supplier_id
                      FROM material m LEFT JOIN customer k ON k.id=m.customer_id LEFT JOIN supplier s ON s.id=m.supplier_id
                      WHERE ($c IS NULL OR m.code=$c) AND ($k IS NULL OR m.customer_id=$k) AND ($g IS NULL OR m.grp=$g) AND ($s IS NULL OR m.supplier_id=$s) ORDER BY m.code",
            r => new Mat(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4),
                r.IsDBNull(5) ? null : Db.D(r.GetString(5)), r.IsDBNull(6) ? null : Db.D(r.GetString(6)), r.IsDBNull(7) ? null : r.GetString(7), r.GetString(8), r.IsDBNull(9) ? null : r.GetInt64(9)),
            null, ("$c", f.MaterialCode), ("$k", f.CustomerId), ("$g", f.Group), ("$s", f.SupplierId));

    Dictionary<string, decimal> SumBy(string sql) =>
        Db.Query(c, sql, r => (code: r.GetString(0), q: Db.D(r.GetString(1)))).GroupBy(x => x.code).ToDictionary(g => g.Key, g => g.Sum(x => x.q));

    /// <summary>Tồn thực tế mọi mã (một truy vấn, cộng bằng decimal).</summary>
    public Dictionary<string, decimal> OnHandAll() => SumBy("SELECT m.code,t.qty_signed FROM stock_txn t JOIN material m ON m.id=t.material_id");
    /// <summary>
    /// Phần các đơn đang mở còn phải cấp theo mã NPL = Σ max(0, nhu cầu − đã cấp). Mã thuộc đơn chưa đủ dữ liệu BOM / định mức nằm trong Unknown
    /// (không kết luận dư). Dùng cho cột "Thừa / thiếu so với đơn mở" (Tồn hiện tại: + thừa, − thiếu) và việc "Tồn kho không đơn nào cần".
    /// </summary>
    public (Dictionary<string, decimal> Need, HashSet<string> Unknown) OpenOrderNeed()
    {
        var (per, unknown) = OpenOrderNeedByOrder();
        var need = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var m in per.Values.SelectMany(d => d)) need[m.Key] = need.GetValueOrDefault(m.Key) + m.Value;
        return (need, unknown);
    }

    /// <summary>Phần còn phải cấp theo từng đơn đang mở (số đơn → mã NPL → max(0, nhu cầu − đã cấp)).</summary>
    (Dictionary<string, Dictionary<string, decimal>> PerOrder, HashSet<string> Unknown) OpenOrderNeedByOrder()
    {
        var per = new Dictionary<string, Dictionary<string, decimal>>(StringComparer.Ordinal); var unknown = new HashSet<string>(StringComparer.Ordinal);
        using var scope = stock.ReadScope();
        // thứ tự ưu tiên: hạn giao sớm trước (chưa có hạn xếp cuối), cùng hạn thì đơn lập trước
        foreach (var (o, no) in Db.Query(c, "SELECT id,order_no FROM \"order\" WHERE status='OPEN' ORDER BY due_date IS NULL, due_date, id", r => (r.GetInt64(0), r.GetString(1))))
        {
            var demand = orders.CalculateDemand(o);
            if (!demand.OrderComplete) { foreach (var m in orders.LoadSnapshot(o).Boms.SelectMany(b => b.Lines.Select(l => l.Material))) unknown.Add(m); continue; }
            var need = per[no] = new(StringComparer.Ordinal);
            foreach (var l in stock.CheckOrder(o, demand).Lines)
            {
                if (l.Incomplete) unknown.Add(l.MaterialCode);
                need[l.MaterialCode] = need.GetValueOrDefault(l.MaterialCode) + Math.Max(0m, l.Demand - l.Issued);
            }
        }
        return (per, unknown);
    }

    /// <summary>
    /// UX-11 (mục 77): theo mã NPL – các đơn mở còn phải cấp (Need) và thừa (+) / thiếu (−) so với đơn mở NGAY BÂY GIỜ (Balance, như cột của Tồn hiện tại;
    /// null = chưa đủ dữ liệu BOM). Phiếu nhập cộng số đang nhập vào Balance để thấy "sau phiếu này".
    /// </summary>
    public Dictionary<string, (decimal Need, decimal? Balance)> OpenNeedBalance()
    {
        var (need, unknown) = OpenOrderNeed();
        var onHand = OnHandAll();
        var otherOut = SumBy($"SELECT m.code,{StockService.HeldQty} FROM stock_doc_line l JOIN stock_doc d ON d.id=l.doc_id JOIN material m ON m.id=l.material_id WHERE d.type='OUT' AND d.status='DRAFT' AND d.order_id IS NULL");
        return need.Keys.Union(onHand.Keys).Distinct().ToDictionary(k => k,
            k => (need.GetValueOrDefault(k), unknown.Contains(k) ? (decimal?)null : onHand.GetValueOrDefault(k) - otherOut.GetValueOrDefault(k) - need.GetValueOrDefault(k)), StringComparer.Ordinal);
    }

    /// <summary>
    /// UX-01 (mục 76): mã NPL thiếu khi tính CHUNG các đơn đang mở = tồn thực tế − phiếu xuất nháp không theo đơn − Σ phần các đơn mở còn phải cấp &lt; 0.
    /// <paramref name="orderId"/> có giá trị: chỉ các mã đơn đó còn phải cấp, kèm các đơn mở khác cùng cần. Từng đơn có thể tự "đủ" (tồn khả dụng không trừ đơn khác
    /// chưa lập phiếu – R2) nhưng cộng lại thiếu: báo để thủ kho đòi khách giao bù sớm. Mã chưa đủ dữ liệu BOM không kết luận.
    /// </summary>
    public List<CrossShort> CrossOrderShortage(long? orderId = null)
    {
        var (per, unknown) = OpenOrderNeedByOrder();
        var myNo = orderId is long oid ? Db.Scalar(c, "SELECT order_no FROM \"order\" WHERE id=$o", null, ("$o", oid)) as string : null;
        if (orderId is not null && (myNo is null || !per.ContainsKey(myNo))) return new();
        var onHand = OnHandAll();
        var otherOut = SumBy($"SELECT m.code,{StockService.HeldQty} FROM stock_doc_line l JOIN stock_doc d ON d.id=l.doc_id JOIN material m ON m.id=l.material_id WHERE d.type='OUT' AND d.status='DRAFT' AND d.order_id IS NULL");
        var units = Db.Query(c, "SELECT code,unit FROM material", r => (r.GetString(0), r.GetString(1))).ToDictionary(x => x.Item1, x => x.Item2, StringComparer.Ordinal);
        var mats = myNo is null ? per.Values.SelectMany(d => d.Where(kv => kv.Value > 0).Select(kv => kv.Key)).Distinct() : per[myNo].Where(kv => kv.Value > 0).Select(kv => kv.Key);
        var res = new List<CrossShort>();
        foreach (var m in mats.Where(m => !unknown.Contains(m)).OrderBy(m => m, StringComparer.Ordinal))
        {
            var bal = onHand.GetValueOrDefault(m) - otherOut.GetValueOrDefault(m) - per.Values.Sum(d => d.GetValueOrDefault(m));
            if (bal >= 0) continue;
            var others = per.Where(kv => kv.Key != myNo && kv.Value.GetValueOrDefault(m) > 0).Select(kv => kv.Key).ToList();
            if (myNo is not null && others.Count == 0) continue;   // chỉ đơn này cần: đã báo ở dòng thiếu của chính đơn
            decimal? byDue = null;
            if (myNo is not null)
            {   // phân bổ tồn theo hạn giao: các đơn đứng trước (per giữ thứ tự ưu tiên) lấy trước
                var free = onHand.GetValueOrDefault(m) - otherOut.GetValueOrDefault(m);
                foreach (var (no, need) in per)
                {
                    var n = need.GetValueOrDefault(m);
                    if (no == myNo) { byDue = Math.Max(0m, n - Math.Max(0m, free)); break; }
                    free -= n;
                }
            }
            res.Add(new CrossShort(m, units.GetValueOrDefault(m, ""), -bal, others) { ShortByDue = byDue });
        }
        return res;
    }

    /// <summary>NPL đang dùng trong BOM (bản chụp) của các đơn đang mở – chỉ những mã này mới cảnh báo Sắp hết / Hết hàng (chủ dự án chốt 12/2026).</summary>
    public HashSet<string> InUseMaterials() =>
        Db.Query(c, "SELECT id FROM \"order\" WHERE status='OPEN'", r => r.GetInt64(0))
            .SelectMany(o => orders.LoadSnapshot(o).Boms.SelectMany(b => b.Lines.Select(l => l.Material))).ToHashSet(StringComparer.Ordinal);

    Dictionary<string, decimal> ReservedAll() => SumBy("SELECT m.code,r.qty FROM reservation r JOIN material m ON m.id=r.material_id WHERE r.active=1");

    /// <summary>Chờ nhập = dòng phiếu nhập nháp; chờ xuất = dòng phiếu xuất nháp (chưa nhập thực cấp thì theo số đề xuất).</summary>
    (Dictionary<string, decimal> pendingIn, Dictionary<string, decimal> pendingOut) PendingAll() =>
        (SumBy("SELECT m.code,l.qty FROM stock_doc_line l JOIN stock_doc d ON d.id=l.doc_id JOIN material m ON m.id=l.material_id WHERE d.type='IN' AND d.status='DRAFT'"),
         SumBy($"SELECT m.code,{StockService.HeldQty} FROM stock_doc_line l JOIN stock_doc d ON d.id=l.doc_id JOIN material m ON m.id=l.material_id WHERE d.type='OUT' AND d.status='DRAFT'"));

    static string DocStatus(string st, bool cancelled) => st == "DRAFT" ? "Nháp" : cancelled ? "Đã hủy" : "Đã xác nhận";

    /// <summary>
    /// Báo cáo nhập kho: từng dòng phiếu nhập trong kỳ (theo ngày chứng từ) – nhà cung cấp, người giao / nhận, số lượng theo chứng từ,
    /// số lượng thực nhập, chênh lệch, ghi chú kiểm nhận, trạng thái. Không gồm phiếu đảo (hủy); phiếu bị hủy hiện trạng thái "Đã hủy".
    /// </summary>
    public ReportTable ReceiptReport(ReportFilter f)
    {   // Theo phiếu nhập tối giản: bên giao (khách hàng / nơi giao) → bên nhận (kho), lý do nhập, số lượng thực nhận
        var from = f.From ?? DateTime.MinValue; var toEx = EndOfDay(f.To) ?? DateTime.MaxValue;
        var rows = Db.Query(c, $@"SELECT COALESCE(d.doc_date,d.created_at),d.doc_no,COALESCE(k.code,''),COALESCE(fp.name,k.name,''),COALESCE(tp.name,''),COALESCE(d.note,''),COALESCE(d.sub_kind,''),
                                        m.code,m.name,COALESCE(l.entry_unit,m.unit),COALESCE(l.entry_qty,l.qty),d.status,d.cancelled_by IS NOT NULL
                                 FROM stock_doc_line l JOIN stock_doc d ON d.id=l.doc_id JOIN material m ON m.id=l.material_id
                                 LEFT JOIN customer k ON k.id=d.customer_id LEFT JOIN place fp ON fp.id=d.from_place_id LEFT JOIN place tp ON tp.id=d.to_place_id
                                 WHERE d.type='IN' AND d.kind IS NULL AND l.subst_of IS NULL
                                   AND ($k IS NULL OR d.customer_id=$k) AND ($m IS NULL OR m.code=$m) AND ($s IS NULL OR d.supplier_id=$s) AND ($g IS NULL OR m.grp=$g)
                                 ORDER BY COALESCE(d.doc_date,d.created_at),d.id,l.id",
                r => (at: Db.Date(r.GetString(0)), row: new object?[]
                {
                    Db.Date(r.GetString(0)).ToString("dd/MM/yyyy"), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4),
                    r.GetString(6) == StockService.OpeningKind ? OpeningText : r.GetString(5).Length > 0 ? r.GetString(5) : "Nhập kho",
                    r.GetString(7), r.GetString(8), r.GetString(9), Db.D(r.GetString(10)), DocStatus(r.GetString(11), r.GetInt64(12) == 1)
                }), null, ("$k", f.CustomerId), ("$m", f.MaterialCode), ("$s", f.SupplierId), ("$g", f.Group))
            .Where(x => x.at >= from && x.at < toEx).Select(x => x.row).ToList();
        // Không cộng lẫn phiếu nháp / đã hủy vào số đã nhập: dòng Cộng chỉ có khi lọc một trạng thái (và một ĐVT)
        return new ReportTable("Báo cáo nhập kho", Describe(f), new[] { "Ngày CT", "Số phiếu", "Khách hàng", "Bên giao", "Bên nhận", "Lý do nhập", "Mã NPL", "Tên", "ĐVT", "SL thực nhập", "Trạng thái" }, rows)
            with { TotalKeys = new[] { "ĐVT", "Trạng thái" } };
    }

    /// <summary>
    /// Báo cáo xuất kho: từng dòng phiếu xuất trong kỳ – loại xuất, đơn, mã hàng, nơi nhận, số đề xuất theo định mức, thực xuất,
    /// phần vượt đề xuất, trạng thái. Không gồm phiếu đảo (hủy).
    /// </summary>
    public ReportTable IssueReport(ReportFilter f)
    {
        var from = f.From ?? DateTime.MinValue; var toEx = EndOfDay(f.To) ?? DateTime.MaxValue;
        var rows = Db.Query(c, $@"SELECT COALESCE(d.doc_date,d.created_at),d.doc_no,d.type,COALESCE(d.kind,''),d.ref_doc_id,d.scope,COALESCE(d.sub_kind,''),
                                        COALESCE(o.order_no,''),COALESCE(p.code,''),COALESCE(pt.name,pi.name,''),m.code,m.name,m.unit,l.qty_suggested,l.qty,l.entered,d.status,d.cancelled_by IS NOT NULL,COALESCE(m.grp,'')
                                 FROM stock_doc_line l JOIN stock_doc d ON d.id=l.doc_id JOIN material m ON m.id=l.material_id
                                 LEFT JOIN ""order"" o ON o.id=d.order_id LEFT JOIN product p ON p.id=o.product_id
                                 LEFT JOIN place pt ON pt.id=d.to_place_id LEFT JOIN place pi ON pi.id=d.issue_place_id
                                 WHERE d.type='OUT' AND COALESCE(d.kind,'')<>$rev
                                   AND ($k IS NULL OR m.customer_id=$k) AND ($m IS NULL OR m.code=$m) AND ($o IS NULL OR d.order_id=$o) AND ($g IS NULL OR m.grp=$g)
                                 ORDER BY COALESCE(d.doc_date,d.created_at),d.id,l.id",
                r =>
                {
                    var sug = r.IsDBNull(13) ? (decimal?)null : Db.D(r.GetString(13));
                    var draft = r.GetString(16) == "DRAFT"; var entered = r.GetInt32(15) == 1;
                    decimal? qty = draft && !entered ? null : Db.D(r.GetString(14));
                    return (at: Db.Date(r.GetString(0)), row: new object?[]
                    {
                        Db.Date(r.GetString(0)).ToString("dd/MM/yyyy"), r.GetString(1), TypeText(r.GetString(2), !r.IsDBNull(4), r.GetString(3), r.IsDBNull(5) ? null : r.GetString(5), r.GetString(6)),
                        r.GetString(7), r.GetString(8), r.GetString(9), r.GetString(10), r.GetString(11), r.GetString(18), r.GetString(12), sug, qty,
                        sug is decimal s && qty is decimal q && q > s ? q - s : null, DocStatus(r.GetString(16), r.GetInt64(17) == 1)
                    });
                }, null, ("$rev", StockService.ReversalKind), ("$k", f.CustomerId), ("$m", f.MaterialCode), ("$o", f.OrderId), ("$g", f.Group))
            .Where(x => x.at >= from && x.at < toEx).Select(x => x.row).ToList();
        return new ReportTable("Báo cáo xuất kho", Describe(f), new[] { "Ngày CT", "Số phiếu", "Loại xuất", "Đơn hàng", "Mã hàng", "Nơi nhận", "Mã NPL", "Tên", "Nhóm", "ĐVT",
            "Đề xuất theo định mức", "Thực xuất", "Vượt đề xuất", "Trạng thái" }, rows) with { TotalKeys = new[] { "ĐVT", "Trạng thái" } };
    }

    /// <summary>Tồn theo nhóm NPL (tách theo ĐVT – không cộng lẫn m / cái / cuộn).</summary>
    public ReportTable StockByGroup(ReportFilter f)
    {
        var onHand = OnHandAll(); var reserved = ReservedAll(); var (_, pout) = PendingAll();
        decimal Av(Mat m) => onHand.GetValueOrDefault(m.Code) - reserved.GetValueOrDefault(m.Code) - pout.GetValueOrDefault(m.Code);
        var use = InUseMaterials();
        string Lv(Mat m) => Level(Av(m), onHand.GetValueOrDefault(m.Code), use.Contains(m.Code) ? m.Min : null, m.Max);
        var rows = Mats(f).GroupBy(m => (g: m.Group ?? "(chưa phân nhóm)", m.Unit)).OrderBy(g => g.Key.g).ThenBy(g => g.Key.Unit)
            .Select(g => new object?[]
            {
                g.Key.g, g.Key.Unit, g.Count(), g.Count(m => onHand.GetValueOrDefault(m.Code) > 0), g.Sum(m => onHand.GetValueOrDefault(m.Code)),
                g.Sum(Av), g.Count(m => Lv(m) is "Sắp hết" or "Hết hàng"), g.Count(m => Lv(m) == "Vượt tối đa")
            }).ToList();
        return new("Tồn theo nhóm NPL", Describe(f), new[] { "Nhóm NPL", "ĐVT", "Số mã", "Số mã còn tồn", "Tồn thực tế", "Khả dụng", "Mã sắp hết / hết", "Mã vượt tối đa" }, rows);
    }

    /// <summary>
    /// Hàng sắp hết: mã có tồn tối thiểu và khả dụng (tồn − chờ xuất − đã giữ) ≤ tối thiểu. Đề xuất nhập = (tối đa nếu có, không thì tối thiểu) − khả dụng − chờ nhập.
    /// </summary>
    public ReportTable LowStock(ReportFilter f)
    {
        var onHand = OnHandAll(); var reserved = ReservedAll(); var (pin, pout) = PendingAll();
        var rows = new List<object?[]>();
        var use = InUseMaterials();
        foreach (var m in Mats(f).Where(m => m.Min is not null && use.Contains(m.Code)))
        {
            var oh = onHand.GetValueOrDefault(m.Code); var avail = oh - pout.GetValueOrDefault(m.Code) - reserved.GetValueOrDefault(m.Code);
            if (avail > m.Min) continue;
            var target = m.Max ?? m.Min!.Value; var pi = pin.GetValueOrDefault(m.Code);
            rows.Add(new object?[] { m.Code, m.Name, m.Group ?? "", m.Unit, oh, avail, m.Min, m.Max, pi, Math.Max(0m, target - avail - pi), m.Supplier, avail <= 0 ? "Hết hàng" : "Sắp hết" });
        }
        return new("Hàng sắp hết", Describe(f), new[] { "Mã NPL", "Tên", "Nhóm", "ĐVT", "Tồn thực tế", "Khả dụng", "Tồn tối thiểu", "Tồn tối đa", "Chờ nhập", "Đề xuất nhập thêm", "NCC chính", "Mức tồn" }, rows);
    }

    /// <summary>Tồn vượt tối đa: mã có tồn tối đa và tồn thực tế lớn hơn mức đó.</summary>
    public ReportTable OverStock(ReportFilter f)
    {
        var onHand = OnHandAll();
        var rows = Mats(f).Where(m => m.Max is decimal mx && onHand.GetValueOrDefault(m.Code) > mx)
            .Select(m => new object?[] { m.Code, m.Name, m.Group ?? "", m.Unit, onHand.GetValueOrDefault(m.Code), m.Max, onHand.GetValueOrDefault(m.Code) - m.Max!.Value, m.Location ?? "" }).ToList();
        return new("Tồn vượt tối đa", Describe(f), new[] { "Mã NPL", "Tên", "Nhóm", "ĐVT", "Tồn thực tế", "Tồn tối đa", "Vượt", "Vị trí" }, rows);
    }

    /// <summary>
    /// Tồn lâu ngày / chậm luân chuyển: mã còn tồn mà không có phiếu xuất đã xác nhận trong f.SlowDays ngày gần nhất
    /// (tính từ lần xuất gần nhất; chưa xuất bao giờ thì từ lần nhập đầu tiên).
    /// </summary>
    public ReportTable SlowMoving(ReportFilter f)
    {
        var onHand = OnHandAll(); var today = DateTime.Today;
        var dates = Db.Query(c, @"SELECT m.code,d.type,MIN(t.created_at),MAX(t.created_at) FROM stock_txn t JOIN stock_doc d ON d.id=t.doc_id JOIN material m ON m.id=t.material_id
                                  WHERE COALESCE(d.kind,'')<>$rev AND d.cancelled_by IS NULL GROUP BY m.code,d.type",
            r => (code: r.GetString(0), type: r.GetString(1), first: Db.Date(r.GetString(2)), last: Db.Date(r.GetString(3))), null, ("$rev", StockService.ReversalKind)).ToLookup(x => x.code);
        var rows = new List<object?[]>();
        foreach (var m in Mats(f))
        {
            var oh = onHand.GetValueOrDefault(m.Code); if (oh <= 0) continue;
            var d = dates[m.Code].ToList();
            DateTime? lastIn = d.Where(x => x.type == "IN").Select(x => (DateTime?)x.last).Max(), lastOut = d.Where(x => x.type == "OUT").Select(x => (DateTime?)x.last).Max();
            var since = lastOut ?? d.Select(x => (DateTime?)x.first).Min(); if (since is null) continue;
            var days = (int)(today - since.Value.Date).TotalDays;
            if (days < f.SlowDays) continue;
            rows.Add(new object?[] { m.Code, m.Name, m.Group ?? "", m.Unit, oh, lastIn?.ToString("dd/MM/yyyy") ?? "", lastOut?.ToString("dd/MM/yyyy") ?? "(chưa xuất)", days, m.Location ?? "" });
        }
        rows.Sort((a, b) => ((int)b[7]!).CompareTo((int)a[7]!));
        var filters = Describe(f); filters.Add($"Không xuất từ {f.SlowDays} ngày trở lên");
        return new("Tồn lâu ngày", filters, new[] { "Mã NPL", "Tên", "Nhóm", "ĐVT", "Tồn thực tế", "Nhập gần nhất", "Xuất gần nhất", "Số ngày không xuất", "Vị trí" }, rows);
    }

    /// <summary>
    /// Theo nhà cung cấp: số phiếu nhập đã xác nhận trong kỳ, số dòng, dòng giao thiếu / thừa so với chứng từ, tỷ lệ giao đủ, phiếu gần nhất, đánh giá.
    /// Tỷ lệ giao đủ chỉ tính trên các dòng có ghi số lượng chứng từ.
    /// </summary>
    public ReportTable SupplierReport(ReportFilter f)
    {
        var from = f.From ?? DateTime.MinValue; var toEx = EndOfDay(f.To) ?? DateTime.MaxValue;
        var lines = Db.Query(c, @"SELECT d.supplier_id,d.id,COALESCE(d.doc_date,d.created_at),l.doc_qty,l.qty FROM stock_doc_line l JOIN stock_doc d ON d.id=l.doc_id
                                  WHERE d.type='IN' AND d.kind IS NULL AND d.status='CONFIRMED' AND d.cancelled_by IS NULL AND d.supplier_id IS NOT NULL AND ($k IS NULL OR d.customer_id=$k)",
            r => (sup: r.GetInt64(0), doc: r.GetInt64(1), at: Db.Date(r.GetString(2)), dq: r.IsDBNull(3) ? (decimal?)null : Db.D(r.GetString(3)), q: Db.D(r.GetString(4))), null, ("$k", f.CustomerId))
            .Where(x => x.at >= from && x.at < toEx).ToLookup(x => x.sup);
        var rows = new WarehouseInfoService(c).Suppliers().Where(s => f.SupplierId is null || s.Id == f.SupplierId).Select(s =>
        {
            var l = lines[s.Id].ToList(); var chk = l.Where(x => x.dq is not null).ToList();
            var shortL = chk.Count(x => x.q < x.dq); var overL = chk.Count(x => x.q > x.dq);
            return new object?[] { s.Code, s.Name, s.Groups ?? "", l.Select(x => x.doc).Distinct().Count(), l.Count, shortL, overL,
                chk.Count == 0 ? null : Math.Round(100m * (chk.Count - shortL - overL) / chk.Count, 1), l.Count == 0 ? "" : l.Max(x => x.at).ToString("dd/MM/yyyy"),
                s.Rating is int r ? new string('★', r) : "", s.Active ? "Đang dùng" : "Ngừng sử dụng" };
        }).ToList();
        return new("Theo nhà cung cấp", Describe(f), new[] { "Mã NCC", "Tên nhà cung cấp", "Nhóm NPL cung cấp", "Số phiếu nhập", "Số dòng", "Dòng giao thiếu", "Dòng giao thừa", "Tỷ lệ giao đủ %", "Nhập gần nhất", "Đánh giá", "Trạng thái" }, rows);
    }
}
