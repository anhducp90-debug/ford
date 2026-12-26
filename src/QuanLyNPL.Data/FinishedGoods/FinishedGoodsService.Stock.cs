using Microsoft.Data.Sqlite;

namespace QuanLyNPL.Data;

/// <summary>Tồn · Bảng tồn (màn hình + Excel / PDF) · Tiến độ đóng gói.</summary>
public sealed partial class FinishedGoodsService
{
    // ---------------- Tồn ----------------

    /// <summary>Số chiếc từng chủng loại × size đã nhập (phiếu chưa hủy) – công khai cho bảng tiến độ của đơn.</summary>
    public Dictionary<(string v, string s), decimal> ReceivedPieces(long orderId) => Received(orderId);

    /// <summary>Số chiếc từng chủng loại × size đã nhập (phiếu chưa hủy).</summary>
    Dictionary<(string v, string s), decimal> Received(long orderId) =>
        ReceivedByPlace(orderId).GroupBy(kv => (kv.Key.v, kv.Key.s)).ToDictionary(g => g.Key, g => g.Sum(kv => kv.Value));

    /// <summary>Số bộ đã rời tồn đồng bộ theo size: đã đóng thùng / kiện + xuất lẻ (phiếu xuất chưa hủy).</summary>
    (Dictionary<string, decimal> packed, Dictionary<string, decimal> loose, Dictionary<string, decimal> shipped) Used(long orderId)
    {
        var packs = Packs(orderId);
        var packed = packs.Where(p => p.PackedAt is not null).SelectMany(p => p.Lines).GroupBy(l => l.Size).ToDictionary(g => g.Key, g => g.Sum(l => l.Sets));
        var shippedPacks = packs.Where(p => p.OutDocNo is not null).SelectMany(p => p.Lines).GroupBy(l => l.Size).ToDictionary(g => g.Key, g => g.Sum(l => l.Sets));
        var loose = Db.Query(c, @"SELECT l.size_code,l.qty FROM fg_line l JOIN fg_doc d ON d.id=l.doc_id WHERE d.order_id=$o AND d.type='OUT' AND d.cancelled_at IS NULL",
                r => (r.GetString(0), Db.D(r.GetString(1))), null, ("$o", orderId))
            .GroupBy(x => x.Item1).ToDictionary(g => g.Key, g => g.Sum(x => x.Item2));
        var shipped = shippedPacks.Keys.Union(loose.Keys).ToDictionary(k => k, k => shippedPacks.GetValueOrDefault(k) + loose.GetValueOrDefault(k));
        return (packed, loose, shipped);
    }

    static decimal Sets(decimal pieces, decimal qps) => qps <= 0 ? 0 : Math.Floor(pieces / qps);

    /// <summary>Tồn theo size của đơn: chiếc từng chủng loại (chưa đóng thùng), bộ đồng bộ, bộ đã đóng còn trong kho, đã xuất.</summary>
    public List<FgSizeStock> SizeStock(long orderId)
    {
        var vars = Variants(orderId);
        var rec = Received(orderId);
        var (packed, loose, shipped) = Used(orderId);
        var pkg = Standalone ? null : issue.PackagingIssuedSets(orderId);
        var packs = Packs(orderId);
        return Sizes(orderId).Select(s =>
        {
            var used = packed.GetValueOrDefault(s.Size) + loose.GetValueOrDefault(s.Size);
            var pieces = vars.ToDictionary(v => v.Code, v => rec.GetValueOrDefault((v.Code, s.Size)) - used * v.QtyPerSet);
            var synced = vars.Count == 0 ? 0 : vars.Min(v => Sets(pieces[v.Code], v.QtyPerSet));
            var receivedSynced = vars.Count == 0 ? 0 : vars.Min(v => Sets(rec.GetValueOrDefault((v.Code, s.Size)), v.QtyPerSet));
            var lim = vars.Count < 2 ? "" : string.Join(", ", vars.Where(v => Sets(pieces[v.Code], v.QtyPerSet) == synced && vars.Any(o => Sets(pieces[o.Code], o.QtyPerSet) > synced)).Select(v => v.Code));
            var packedInStock = packs.Where(p => p.PackedAt is not null && p.OutDocNo is null).SelectMany(p => p.Lines).Where(l => l.Size == s.Size).Sum(l => l.Sets);
            return new FgSizeStock(s.Size, s.Sets, pieces, Math.Max(0, synced), packedInStock, shipped.GetValueOrDefault(s.Size), receivedSynced,
                pkg?.GetValueOrDefault(s.Size), packed.GetValueOrDefault(s.Size)) { Limiting = lim };
        }).ToList();
    }

    // ---------------- Bảng tồn (màn hình + Excel / PDF) ----------------

    /// <summary>Đơn có dữ liệu kho thành phẩm (phiếu hoặc thùng / kiện), mới nhất trước.</summary>
    public List<OrderRow> ActiveOrders() =>
        new Queries(c).Orders().Where(o => Db.Scalar(c, "SELECT EXISTS(SELECT 1 FROM fg_doc WHERE order_id=$o) OR EXISTS(SELECT 1 FROM fg_pack WHERE order_id=$o)", null, ("$o", o.Id)) is long n && n == 1)
            .OrderByDescending(o => o.Id).ToList();

    IEnumerable<OrderRow> Scope(long? orderId) => orderId is long id ? new Queries(c).Orders().Where(o => o.Id == id) : ActiveOrders();

    /// <summary>Tồn theo chủng loại × size (chiếc chưa đóng thùng).</summary>
    /// <summary>Báo cáo kho thành phẩm xuất theo mẫu đầy đủ (thông tin đơn vị, ngày lập, STT, dòng Cộng, chữ ký).</summary>
    public const string ReportDept = "Kho thành phẩm";
    public static IReadOnlyList<string> ReportSigners => Signatures.Report;

    /// <summary>Năm cột thông tin đơn đứng đầu mọi báo cáo kho thành phẩm.</summary>
    public static readonly string[] OrderHeads = { "Khách hàng", "Mã hàng", "Đơn hàng", "Ngày đặt", "Hạn giao" };
    public static object?[] OrderCols(OrderRow o) => new object?[] { o.CustomerCode, o.ProductCode, o.No, o.OrderDate.Date, o.DueDate?.Date };

    /// <summary>Khối thông tin đầu báo cáo: một đơn → khách hàng, mã hàng, đơn, ngày đặt, hạn giao, số bộ; một khách → khách hàng.</summary>
    public static List<(string, string)>? ReportInfo(SqliteConnection c, long? customerId, long? orderId)
    {
        string? Q(string sql, long id) => Db.Scalar(c, sql, null, ("$i", id)) as string;
        if (orderId is long oid && new Queries(c).Orders().FirstOrDefault(x => x.Id == oid) is { } o)
            return new()
            {
                ("Khách hàng", Q("SELECT code||' – '||name FROM customer WHERE id=$i", o.CustomerId) ?? o.CustomerCode),
                ("Mã hàng", Q("SELECT code||' – '||name FROM product WHERE id=$i", o.ProductId) ?? o.ProductCode),
                ("Đơn hàng", o.No + (o.Status == "OPEN" ? "" : " (đã đóng)")),
                ("Ngày đặt", o.OrderDate.ToString("dd/MM/yyyy")),
                ("Hạn giao", o.DueDate is DateTime d ? d.ToString("dd/MM/yyyy") : "chưa có"),
                ("Số bộ đơn", AuditLog.N(o.TotalSets) + " bộ"),
            };
        if (customerId is long k) return new() { ("Khách hàng", Q("SELECT code||' – '||name FROM customer WHERE id=$i", k) ?? "") };
        return null;
    }

    ReportTable Form(ReportTable t, long? orderId) => t with
    {
        Dept = ReportDept, Signers = ReportSigners, Info = ReportInfo(c, null, orderId), OrderId = orderId,
        Filters = t.Filters.Prepend(orderId is null ? "Mọi đơn hàng đang mở" : "Một đơn hàng")
            .Prepend($"Số liệu tại thời điểm lập: {DateTime.Now:dd/MM/yyyy HH:mm}").ToList()
    };

    public ReportTable StockByVariant(long? orderId = null)
    {
        var rows = new List<object?[]>();
        foreach (var o in Scope(orderId))
        {
            var vars = Variants(o.Id); var vsz = VariantSizes(o.Id); var rec = Received(o.Id); var ord = OrderedPieces(o.Id);
            foreach (var s in SizeStock(o.Id))
                foreach (var v in vars)
                {
                    var r = rec.GetValueOrDefault((v.Code, s.Size));
                    var ordered = ord.GetValueOrDefault((v.Code, s.Size));
                    if (r == 0 && s.Pieces[v.Code] == 0) continue;
                    rows.Add(OrderCols(o).Concat(new object?[] { v.Code, v.Name, s.Size + (vsz.TryGetValue((v.Code, s.Size), out var vs) ? $" ({vs})" : ""),
                        ordered, r, r - s.Pieces[v.Code], s.Pieces[v.Code] }).ToArray());
                }
        }
        return Form(new("Tồn thành phẩm theo chủng loại", new[] { "Đã đóng thùng / xuất lẻ = số bộ đã đóng × SL trong 1 bộ" },
            OrderHeads.Concat(new[] { "Chủng loại", "Tên", "Size", "Số lượng đơn (chiếc)", "Đã nhập (chiếc)", "Đã đóng thùng / xuất lẻ (chiếc)", "Tồn chưa đóng (chiếc)" }).ToArray(), rows), orderId);
    }

    /// <summary>Tồn đồng bộ theo size: số bộ ghép được từ các chủng loại (min), chủng loại đang thiếu.</summary>
    public ReportTable StockSynced(long? orderId = null)
    {
        var rows = new List<object?[]>();
        foreach (var o in Scope(orderId))
            foreach (var s in SizeStock(o.Id).Where(s => s.ReceivedSynced > 0 || s.Pieces.Values.Any(v => v != 0)))
                rows.Add(OrderCols(o).Concat(new object?[] { s.Size, s.OrderedSets, s.ReceivedSynced, s.PackedTotal, s.Synced,
                    s.Limiting.Length > 0 ? "Lệch – chờ " + s.Limiting : "Đồng bộ" }).ToArray());
        return Form(new("Tồn đồng bộ", new[] { "Tồn đồng bộ = min(tồn chưa đóng của từng chủng loại ÷ SL trong 1 bộ)" },
            OrderHeads.Concat(new[] { "Size", "Số bộ đơn", "Đã nhập (đồng bộ)", "Đã đóng / xuất lẻ (bộ)", "Tồn đồng bộ", "Tình trạng" }).ToArray(), rows), orderId);
    }

    /// <summary>Tồn đóng gói: theo đơn × loại – số thùng / kiện trong kho, số thứ tự, số bộ theo size; đã xuất; chưa đóng.</summary>
    public ReportTable StockPacked(long? orderId = null)
    {
        var rows = new List<object?[]>();
        foreach (var o in Scope(orderId))
            foreach (var g in Packs(o.Id).GroupBy(p => p.Kind))
            {
                var inStock = g.Where(p => p.Status == "Đã đóng").ToList();
                var bySize = inStock.SelectMany(p => p.Lines).GroupBy(l => l.Size).Select(x => $"{x.Key} × {AuditLog.N(x.Sum(l => l.Sets))}");
                rows.Add(OrderCols(o).Concat(new object?[] { KindLabel(g.Key), (decimal)inStock.Count, Ranges(inStock.Select(p => p.No)), string.Join(" · ", bySize),
                    inStock.Sum(p => p.Sets), (decimal)g.Count(p => p.Status == "Đã xuất"), (decimal)g.Count(p => p.Status == "Chưa đóng") }).ToArray());
            }
        return Form(new("Tồn đóng gói", Array.Empty<string>(),
            OrderHeads.Concat(new[] { "Loại", "Trong kho", "Số thứ tự", "Bộ theo size", "Tổng bộ", "Đã xuất", "Chưa đóng" }).ToArray(), rows), orderId);
    }

    /// <summary>
    /// Checklist đóng gói cho bộ phận đóng gói (thay in tem – tem in theo mẫu khách hàng): mỗi thùng / kiện một dòng – size × số bộ,
    /// số chiếc từng chủng loại cần cho vào thùng, cột tích "Đã đóng", "Đã dán tem KH", ghi chú.
    /// </summary>
    public ReportTable PackChecklist(long orderId, bool onlyPending = true)
    {
        var o = new Queries(c).Orders().First(x => x.Id == orderId);
        var vars = Variants(orderId);
        var packs = Packs(orderId).Where(p => !onlyPending || p.Status == "Chưa đóng").OrderByDescending(p => p.Kind).ThenBy(p => p.No).ToList();
        var rows = packs.Select(p => new object?[]
        {
            p.KindLabel, p.No.ToString(), p.SizesText,   // số thùng là nhãn (chữ) – không cộng ở dòng Cộng
            string.Join(" · ", vars.Select(v => $"{v.Code} {AuditLog.N(p.Sets * v.QtyPerSet)}")),
            p.Sets, p.Status == "Chưa đóng" ? "" : p.Status, "", "", ""
        }).ToList();
        return new ReportTable($"Checklist đóng gói – đơn {o.No}",
            new[] { onlyPending ? "Các thùng / kiện đã khai báo, chưa đóng" : "Mọi thùng / kiện đã khai báo của đơn",
                    $"{packs.Count} thùng / kiện · {AuditLog.N(packs.Sum(p => p.Sets))} bộ. Đóng đúng size × số bộ và số chiếc từng chủng loại; dán tem theo mẫu khách hàng; tích ✓ từng thùng." },
            new[] { "Loại", "Số thùng / kiện", "Size × số bộ", "Chủng loại × số chiếc", "Số bộ", "Trạng thái", "Đã đóng (✓)", "Đã dán tem KH (✓)", "Ghi chú" }, rows)
            with { Dept = ReportDept, Signers = Signatures.Handover, Info = ReportInfo(c, null, orderId), OrderId = orderId, CustomerId = o.CustomerId };
    }

    /// <summary>Danh sách từng thùng / kiện (packing list).</summary>
    public ReportTable PackList(long orderId)
    {
        var o = new Queries(c).Orders().First(x => x.Id == orderId);
        var sizes = Sizes(orderId).Select(s => s.Size).ToList();
        var packs = Packs(orderId);
        var headers = new[] { "Loại", "Số" }.Concat(sizes).Concat(new[] { "Số bộ", "Trạng thái", "Phiếu xuất" }).ToArray();
        return Form(new($"Packing list {o.No}", Array.Empty<string>(), headers,
            packs.Select(p => new object?[] { p.KindLabel, (decimal)p.No }
                .Concat(sizes.Select(z => p.Lines.FirstOrDefault(l => l.Size == z)?.Sets is decimal q ? (object?)q : null))
                .Concat(new object?[] { p.Sets, p.Status, p.OutDocNo }).ToArray()).ToList()), orderId);
    }

    // ---------------- Tiến độ đóng gói ----------------

    /// <summary>
    /// Tiến độ đóng gói các đơn đang mở (đơn vị bộ): đã cấp NPL (bộ đồng bộ), đã nhập (đồng bộ), đã đóng, đã xuất;
    /// vấn đề: nơi nhận chưa nhập đủ, size lệch chủng loại, thiếu NPL đóng gói, đến hạn chưa xuất đủ.
    /// </summary>
    public List<FgProgress> Progress(long? customerId = null, int dueSoonDays = 7)
    {
        var today = DateTime.Today;
        var res = new List<FgProgress>();
        foreach (var o in new Queries(c).Orders(customerId, "OPEN"))
        {
            var vars = Variants(o.Id);
            var iss = Standalone ? new() : issue.ProductionIssued(o.Id);
            var issuedBy = iss.GroupBy(x => (x.Variant, x.Size)).ToDictionary(g => g.Key, g => g.Sum(x => x.Qty));
            var sizes = SizeStock(o.Id);
            decimal Synced(Func<string, string, decimal> pieces, string size) => vars.Count == 0 ? 0 : vars.Min(v => Sets(pieces(v.Code, size), v.QtyPerSet));
            var issuedSets = sizes.Sum(s => Synced((v, z) => issuedBy.GetValueOrDefault((v, z)), s.Size));
            var received = sizes.Sum(s => s.ReceivedSynced);
            var packs = Packs(o.Id);
            var packed = sizes.Sum(s => s.PackedTotal);
            var shipped = sizes.Sum(s => s.Shipped);
            var loose = sizes.Any(s => s.Pieces.Values.Any(p => p > 0));   // đã nhập chiếc lẻ chưa ghép đủ bộ (vd. mới có áo, chưa có quần) – vẫn phải hiện
            if (!Standalone && issuedSets == 0 && received == 0 && !loose && packs.Count == 0) continue;   // chưa có gì về thành phẩm (bản Lite: hiện mọi đơn đang mở)
            var problems = new List<string>(); var sev = "ok"; var nBad = 0;
            // việc gấp (đỏ) đứng đầu danh sách: Việc cần làm lấy dòng đầu làm tiêu đề của việc
            void P(string t, string s) { if (s == "bad") problems.Insert(nBad++, t); else problems.Add(t); sev = s == "bad" || sev == "bad" ? "bad" : "warn"; }
            if (Standalone)
            {
                var ord = OrderedPieces(o.Id); var rec = Received(o.Id);
                var left = ord.Sum(kv => Math.Max(0, kv.Value - rec.GetValueOrDefault(kv.Key)));
                var got = rec.Values.Sum();
                if (got > 0 && left > 0) P($"Chờ nhập: còn {AuditLog.N(left)} chiếc so với đơn", "warn");
                var overIn = ord.Keys.Union(rec.Keys).Where(k => rec.GetValueOrDefault(k) > ord.GetValueOrDefault(k)).ToList();
                if (overIn.Count > 0) P("Nhập vượt đơn: " + string.Join(", ", overIn.Take(4).Select(k => $"{k.v} {k.s} +{AuditLog.N(rec.GetValueOrDefault(k) - ord.GetValueOrDefault(k))}")), "warn");
            }
            var waiting = Standalone ? new List<FgSource>() : Sources(o.Id).Where(s => s.Remaining > 0).ToList();
            if (waiting.Count > 0) P("Chờ nhập: " + string.Join(", ", waiting.Select(s => $"{s.Place} còn {AuditLog.N(s.Remaining)} chiếc")), "warn");
            var uneven = sizes.Where(s => s.Limiting.Length > 0 && vars.Any(v => s.Pieces[v.Code] > 0) && !(Standalone && s.PackedTotal + s.Synced >= s.OrderedSets)).ToList();   // Lite: đã đủ bộ đơn – chiếc dư không phải "chờ"
            if (uneven.Count > 0) P("Lệch đồng bộ: " + string.Join(", ", uneven.Take(4).Select(s => $"size {s.Size} chờ {s.Limiting}")), "warn");
            var pkgShort = sizes.Where(s => s.PackagingSets is decimal pk && pk < Math.Min(s.OrderedSets, s.PackedTotal + s.Synced)).ToList();
            if (pkgShort.Count > 0) P("Thiếu NPL đóng gói: " + string.Join(", ", pkgShort.Take(4).Select(s => $"size {s.Size} ({AuditLog.N(s.PackagingSets ?? 0)} / {AuditLog.N(Math.Min(s.OrderedSets, s.PackedTotal + s.Synced))} bộ)")), "warn");
            var declared = packs.Sum(p => p.Sets);
            if (declared > 0 && declared < o.TotalSets && packs.All(p => p.PackedAt is not null)) P($"Đã đóng hết {AuditLog.N(packs.Count)} số đã khai báo – khai báo thêm thùng / kiện", "warn");
            var dlv = new DeliveryService(c, orders, new FgReportService(c, this));
            if (dlv.HasSchedule(o.Id))
                foreach (var ds in dlv.Status(o.Id).Where(x => x.Left > 0 && x.Plan.Due is not null))
                {
                    var d0 = ds.Plan.Due!.Value.Date;
                    if (d0 < today) P($"Quá hạn {ds.Plan.Label}: còn {AuditLog.N(ds.Left)} bộ chưa xuất", "bad");
                    else if ((d0 - today).TotalDays <= dueSoonDays) P($"Sắp đến hạn {ds.Plan.Label}: còn {AuditLog.N(ds.Left)} bộ chưa xuất", "warn");
                }
            else if (o.DueDate is DateTime due && shipped < o.TotalSets)
            {
                if (due.Date < today) P($"Quá hạn giao {Ui0(due)}: còn {AuditLog.N(o.TotalSets - shipped)} bộ chưa xuất", "bad");
                else if ((due.Date - today).TotalDays <= dueSoonDays) P($"Sắp đến hạn {Ui0(due)}: còn {AuditLog.N(o.TotalSets - shipped)} bộ chưa xuất", packed + Math.Max(0, received - packed) < o.TotalSets ? "bad" : "warn");
            }
            res.Add(new FgProgress(o.Id, o.No, o.CustomerCode, o.ProductCode, o.DueDate, o.TotalSets, issuedSets, received, packed, shipped,
                packs.Count, packs.Count(p => p.PackedAt is not null), packs.Count(p => p.OutDocNo is not null), problems, sev));
        }
        return res.OrderBy(r => r.Severity switch { "bad" => 0, "warn" => 1, _ => 2 }).ThenBy(r => r.Due ?? DateTime.MaxValue).ThenBy(r => r.OrderNo, StringComparer.Ordinal).ToList();
    }

    static string Ui0(DateTime d) => d.ToString("dd/MM");
}
