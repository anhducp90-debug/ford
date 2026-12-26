using Microsoft.Data.Sqlite;
using QuanLyNPL.Core;

namespace QuanLyNPL.Data;

/// <summary>Bảng báo cáo dùng chung cho giao diện, Excel và PDF.</summary>
public sealed record ReportTable(string Title, IReadOnlyList<string> Filters, IReadOnlyList<string> Headers, IReadOnlyList<object?[]> Rows)
{
    /// <summary>Bộ phận lập báo cáo (vd. "Kho thành phẩm"). Có giá trị thì file xuất theo mẫu báo cáo đầy đủ: thông tin đơn vị, ngày lập, STT, dòng Cộng, chữ ký.</summary>
    public string? Dept { get; init; }
    /// <summary>Các chức danh ký cuối báo cáo (mặc định: Signatures.Report).</summary>
    public IReadOnlyList<string>? Signers { get; init; }
    /// <summary>Khối thông tin in đầu báo cáo (vd. Khách hàng, Mã hàng, Đơn hàng, Ngày đặt, Hạn giao khi báo cáo cho một đơn).</summary>
    public IReadOnlyList<(string Label, string Value)>? Info { get; init; }
    /// <summary>Đơn / khách hàng của báo cáo (để lưu tệp xuất vào đúng thư mục khách hàng › mã hàng › đơn).</summary>
    public long? OrderId { get; init; }
    public long? CustomerId { get; init; }
    /// <summary>
    /// Các cột mà mọi dòng phải cùng một giá trị thì mới có dòng Cộng (mặc định: ĐVT – không cộng lẫn m / cái / cuộn).
    /// Vd. tiến độ cấp: ĐVT + Loại BOM (không cộng bộ với chiếc, không cộng Tổ cắt với Sản xuất); báo cáo phiếu: + Trạng thái (không cộng nháp / đã hủy vào số đã nhập).
    /// </summary>
    public IReadOnlyList<string>? TotalKeys { get; init; }
    /// <summary>Giá trị ô theo tên cột (không phụ thuộc vị trí cột).</summary>
    public object? Val(object?[] row, string header) { var i = Headers.ToList().IndexOf(header); return i < 0 ? throw new ArgumentException("Không có cột " + header) : row[i]; }
}

/// <summary>Thông tin đơn vị in đầu báo cáo (Thiết lập › Thông tin công ty).</summary>
public sealed record ReportOrg(string Name, string Address, string Phone, string? Operator = null);

public sealed record ReportFilter(DateTime? From = null, DateTime? To = null, long? CustomerId = null, long? ProductId = null,
    long? OrderId = null, string? MaterialCode = null, bool OnlyShortage = false, string? Group = null, long? SupplierId = null, int SlowDays = 90);

/// <summary>
/// Số bộ làm được ở một khâu (Cắt → Sản xuất → Đóng gói). Own: chỉ xét NPL của BOM khâu đó.
/// Done: làm được tới hết khâu này = min(Own của khâu này và các khâu trước) – không may quá số đã cắt, không đóng gói quá số đã may.
/// </summary>
public sealed record StageMax(string Type, decimal Own, decimal Done, IReadOnlyList<string> Limiting)
{
    public string Name => OrderStages.Name(Type);
}

/// <summary>Kết quả tóm tắt số bộ tối đa theo cơ cấu size của đơn.</summary>
public sealed record MaxSetsSummary(bool Complete, decimal OrderedSets, decimal MaxSets, decimal Ratio, IReadOnlyList<string> Limiting, IReadOnlyList<StageMax>? Stages = null)
{
    /// <summary>Khâu quyết định số bộ làm hết được (ít bộ nhất; bằng nhau thì khâu trước) – dùng cho "hụt N bộ, giới hạn bởi …".</summary>
    public StageMax? Binding => Stages?.Where(s => s.Own < OrderedSets).OrderBy(s => s.Own).FirstOrDefault();
    /// <summary>"khâu Cắt (VAI_XANH), khâu Sản xuất (NUT)" – mọi khâu không đủ NPL cho cả đơn.</summary>
    public string ShortStagesText => Stages is null ? "" :
        string.Join(", ", Stages.Where(s => s.Own < OrderedSets).Select(s => $"khâu {s.Name} ({string.Join(", ", s.Limiting)})"));
    /// <summary>"Cắt được 400 · Sản xuất được 400 · Đóng gói được 0 / 400 bộ".</summary>
    public string StageText => Stages is not { Count: > 0 } ? "" :
        string.Join(" · ", Stages.Select(s => $"{s.Name} được {AuditLog.N(s.Done)}")) + $" / {AuditLog.N(OrderedSets)} bộ";

    public StageMax? Stage(string? type) => Stages?.FirstOrDefault(s => s.Type == type);
    /// <summary>Màu cảnh báo khi thiếu NPL ở các khâu cho trước (xem <see cref="OrderStages.Severity"/>): có khâu "bad" thì "bad".</summary>
    public string SeverityOf(IEnumerable<string> types)
    {
        var sev = types.Distinct().Select(t => OrderStages.Severity(t, this)).ToList();
        return sev.Count == 0 ? "ok" : sev.Contains("bad") ? "bad" : "warn";
    }
    /// <summary>Màu cảnh báo theo các khâu không đủ NPL cho cả đơn ("ok" khi mọi khâu đủ).</summary>
    public string Severity => Stages is { Count: > 0 } ? SeverityOf(Stages.Where(s => s.Own < OrderedSets).Select(s => s.Type)) : MaxSets < OrderedSets ? "bad" : "ok";
}

/// <summary>Khâu sản xuất theo loại BOM: Cắt (BOM Tổ cắt), Sản xuất, Đóng gói. Thiếu NPL của BOM khâu nào thì báo đúng khâu đó.</summary>
public static class OrderStages
{
    public static readonly string[] Order = IssueScopes.Types;
    public static string Name(string? type) => type switch { IssueScopes.ToCat => "Cắt", IssueScopes.SanXuat => "Sản xuất", IssueScopes.DongGoi => "Đóng gói", _ => "" };

    /// <summary>Các khâu dùng từng mã NPL (theo thứ tự Cắt, Sản xuất, Đóng gói). Một mã có thể thuộc nhiều khâu.</summary>
    public static Dictionary<string, List<string>> ByMaterial(DemandResult d, IReadOnlyDictionary<string, string?> bomTypes) =>
        d.Sources.Where(x => x.Qty > 0).GroupBy(x => x.MaterialCode, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => Order.Where(t => g.Any(x => bomTypes.GetValueOrDefault(x.BomId) == t)).ToList(), StringComparer.Ordinal);

    /// <summary>
    /// Thiếu NPL khâu này tô màu gì. Đóng gói: luôn vàng (đã may xong, chỉ chờ phụ liệu đóng gói).
    /// Cắt: theo % số bộ cắt được / tổng đơn. Sản xuất: theo % số bộ đồng bộ (cắt được và đủ NPL sản xuất) / tổng đơn.
    /// Từ <see cref="WarnFromPct"/>% trở lên: vàng ("warn"); dưới: đỏ ("bad"). Không tính được số bộ thì đỏ.
    /// </summary>
    public static string Severity(string? type, MaxSetsSummary? m)
    {
        if (type == IssueScopes.DongGoi) return "warn";
        return Pct(type, m) is decimal p && p >= WarnFromPct ? "warn" : "bad";
    }

    /// <summary>Ngưỡng % (số bộ khâu làm được / tổng đơn) từ đó thiếu NPL khâu Cắt / Sản xuất chỉ cảnh báo vàng.</summary>
    public const decimal WarnFromPct = 80m;

    /// <summary>% số bộ khâu làm được so với tổng đơn (Cắt: cắt được; Sản xuất: đồng bộ). null khi chưa tính được.</summary>
    public static decimal? Pct(string? type, MaxSetsSummary? m) =>
        m is { Complete: true, OrderedSets: > 0 } && m.Stage(type) is StageMax s ? Num.PctDone(s.Done, m.OrderedSets) : null;   // thiếu thì không thành 100%

    /// <summary>"cắt được 94%" / "đồng bộ 67%" / "" (Đóng gói hoặc chưa tính được).</summary>
    public static string PctText(string? type, MaxSetsSummary? m) =>
        type == IssueScopes.DongGoi || Pct(type, m) is not decimal p ? "" : (type == IssueScopes.ToCat ? "cắt được " : "đồng bộ ") + AuditLog.N(p) + "%";

    /// <summary>Tên các khâu của một mã ("Cắt", "Sản xuất, Đóng gói"…).</summary>
    public static string Text(IReadOnlyDictionary<string, List<string>> byMat, string material) =>
        byMat.TryGetValue(material, out var l) ? string.Join(", ", l.Select(Name)) : "";

    /// <summary>Khâu sớm nhất trong các mã đang thiếu (thiếu NPL cắt thì chưa bắt đầu được – báo trước).</summary>
    public static string? Earliest(IReadOnlyDictionary<string, List<string>> byMat, IEnumerable<string> materials)
    {
        var set = materials.SelectMany(m => byMat.TryGetValue(m, out var l) ? l : new List<string>()).ToHashSet();
        return Order.FirstOrDefault(set.Contains);
    }
}

public sealed partial class ReportService(SqliteConnection c, OrderService orders, StockService stock)
{
    static string FDate(DateTime d) => d.ToString("dd/MM/yyyy");

    List<string> Describe(ReportFilter f)
    {
        var l = new List<string>();
        if (f.From is not null || f.To is not null) l.Add($"Thời gian: {(f.From is null ? "…" : FDate(f.From.Value))} – {(f.To is null ? "…" : FDate(f.To.Value))}");
        if (f.CustomerId is long ci) l.Add("Khách hàng: " + Db.Scalar(c, "SELECT code FROM customer WHERE id=$i", null, ("$i", ci)));
        if (f.ProductId is long pi) l.Add("Mã hàng: " + Db.Scalar(c, "SELECT code FROM product WHERE id=$i", null, ("$i", pi)));
        if (f.OrderId is long oi) l.Add("Đơn hàng: " + Db.Scalar(c, "SELECT order_no FROM \"order\" WHERE id=$i", null, ("$i", oi)));
        if (f.MaterialCode is not null) l.Add("Mã NPL: " + f.MaterialCode);
        if (f.OnlyShortage) l.Add("Chỉ mã thiếu");
        if (f.Group is not null) l.Add("Nhóm NPL: " + f.Group);
        if (f.SupplierId is long si) l.Add("Nhà cung cấp: " + Db.Scalar(c, "SELECT code||' – '||name FROM supplier WHERE id=$i", null, ("$i", si)));
        return l;
    }

    // Ngày 'To' tính hết ngày đó.
    static DateTime? EndOfDay(DateTime? d) => d?.Date.AddDays(1);

    /// <summary>
    /// Tồn hiện tại theo mã NPL: tồn thực tế, đã giữ (giữ kho cho đơn + phiếu xuất nháp), khả dụng = tồn − đã giữ,
    /// mức tồn so với tối thiểu (theo khả dụng) / tối đa (theo tồn thực tế), vị trí.
    /// </summary>
    /// <summary>
    /// Phiếu kiểm kê để in / xuất: mỗi NPL một dòng – mã, tên, nhóm, ĐVT, (tồn sổ nếu chọn), ô trống "Số đếm thực tế", "Chênh lệch", "Ghi chú".
    /// Không kèm tồn sổ = kiểm kê "mù" (người đếm không thấy số sổ).
    /// </summary>
    public ReportTable CountSheet(long? customerId, bool withBook)
    {
        var st = CurrentStock(new ReportFilter(CustomerId: customerId));
        var rows = st.Rows.Select(r => (withBook
            ? new object?[] { st.Val(r, "Mã NPL"), st.Val(r, "Tên"), st.Val(r, "Nhóm"), st.Val(r, "ĐVT"), st.Val(r, "Tồn thực tế"), null, null, "" }
            : new object?[] { st.Val(r, "Mã NPL"), st.Val(r, "Tên"), st.Val(r, "Nhóm"), st.Val(r, "ĐVT"), null, null, "" })).ToList();
        var heads = withBook ? new[] { "Mã NPL", "Tên", "Nhóm", "ĐVT", "Tồn sổ", "Số đếm thực tế", "Chênh lệch", "Ghi chú" }
                             : new[] { "Mã NPL", "Tên", "Nhóm", "ĐVT", "Số đếm thực tế", "Chênh lệch", "Ghi chú" };
        return new ReportTable("Phiếu kiểm kê", Describe(new ReportFilter(CustomerId: customerId)).Prepend("Ngày kiểm kê: ……/……/………… · Người đếm: ……………………………")
                .Append(withBook ? "Tồn sổ tại thời điểm in phiếu" : "Không in tồn sổ (kiểm kê đếm độc lập)").ToList(), heads, rows)
            with { Dept = "Kho NPL", Signers = Signatures.Report, CustomerId = customerId };
    }

    /// <summary>
    /// Báo cáo ngày (in / xuất khi cần): phiếu NPL và thành phẩm trong ngày (đã xác nhận / đã hủy) + mọi phiếu NPL nháp còn treo.
    /// </summary>
    public ReportTable Daily(DateTime day, bool npl = true)
    {
        var q = new Queries(c);
        var rows = new List<(DateTime at, object?[] r)>();
        string BaseType(DocRow d) => d.Kind == TransferService.Kind ? (d.Type == "IN" ? "Nhận NPL từ khách hàng khác" : "Chuyển NPL sang khách hàng khác") : d.Type switch
        {
            "IN" => "Nhập NPL", "RETURN" => d.Note?.StartsWith("Thu hồi việc") == true ? "Thu hồi việc về kho" : "Trả về kho", "ADJUST_UP" or "ADJUST_DOWN" => "Điều chỉnh tồn",
            _ => d.Scope is not null && d.RefDocId is null ? "Cấp phát" : d.RefDocId is not null ? "Cấp bổ sung" : "Xuất khác"
        };
        // Phiếu đảo (hủy phiếu đã xác nhận) giữ loại của phiếu gốc: ghi rõ là hủy, không đếm thành một phiếu nhập / xuất mới
        string NplType(DocRow d) => d.Kind == StockService.ReversalKind ? "Hủy phiếu " + BaseType(d).ToLowerInvariant() : BaseType(d);
        foreach (var d in q.Docs())
        {
            var draft = d.Status == "DRAFT";
            if (!draft && d.Date.Date != day.Date) continue;
            // phiếu xuất nháp chưa nhập thực cấp đang giữ số đề xuất (như Tồn hiện tại › Đã giữ): ghi số đang giữ
            decimal Shown(DocLineRow l) => draft && d.Type == "OUT" && !l.Entered ? l.Suggested ?? l.Qty : l.Qty;
            var lines = q.DocLines(d.Id).Where(l => Shown(l) != 0).ToList();
            var content = string.Join(", ", lines.Take(4).Select(l => $"{l.Material} {AuditLog.N(Shown(l))} {l.Unit}")) + (lines.Count > 4 ? $" (+{lines.Count - 4} NPL)" : "");
            rows.Add((draft ? d.CreatedAt : d.Date, new object?[] { "NPL", (draft ? d.CreatedAt : d.Date).ToString("dd/MM HH:mm"), NplType(d), d.DocNo,
                draft ? "Nháp – chưa xác nhận" : d.CancelledBy is not null ? "Đã hủy" : "Đã xác nhận", d.CustomerCode, d.OrderNo, content }));
        }
        var fg = Db.Query(c, @"SELECT f.id,f.type,f.doc_no,f.created_at,o.order_no,k.code,f.cancelled_at FROM fg_doc f JOIN ""order"" o ON o.id=f.order_id
                               JOIN product p ON p.id=o.product_id JOIN customer k ON k.id=p.customer_id WHERE substr(f.created_at,1,10)=$d ORDER BY f.created_at",
            r => (id: r.GetInt64(0), type: r.GetString(1), no: r.GetString(2), at: Db.Date(r.GetString(3)), order: r.GetString(4), cust: r.GetString(5), cancelled: !r.IsDBNull(6)),
            null, ("$d", day.ToString("yyyy-MM-dd")));
        foreach (var f in fg)
        {
            string content;
            if (f.type == "IN")
                content = AuditLog.N(Db.Query(c, "SELECT qty FROM fg_line WHERE doc_id=$i", r => Db.D(r.GetString(0)), null, ("$i", f.id)).Sum()) + " chiếc";
            else
            {
                var packs = Convert.ToInt64(Db.Scalar(c, "SELECT COUNT(*) FROM fg_pack WHERE out_doc_id=$i", null, ("$i", f.id)));
                var sets = Db.Query(c, "SELECT l.sets FROM fg_pack_line l JOIN fg_pack p ON p.id=l.pack_id WHERE p.out_doc_id=$i", r => Db.D(r.GetString(0)), null, ("$i", f.id)).Sum()
                         + Db.Query(c, "SELECT qty FROM fg_line WHERE doc_id=$i AND variant_code=$v", r => Db.D(r.GetString(0)), null, ("$i", f.id), ("$v", IssueScopes.SetObject)).Sum();
                content = $"{packs} thùng / kiện · {AuditLog.N(sets)} bộ";
            }
            rows.Add((f.at, new object?[] { "Thành phẩm", f.at.ToString("dd/MM HH:mm"), f.type == "IN" ? "Nhập thành phẩm" : "Xuất thành phẩm", f.no,
                f.cancelled ? "Đã hủy" : "Đã xác nhận", f.cust, f.order, content }));
        }
        var list = rows.OrderBy(x => x.at).Select(x => x.r).ToList();
        // Đếm phiếu còn hiệu lực: đã xác nhận, chưa bị hủy, không phải phiếu đảo; phiếu hủy đếm riêng
        bool Live(object?[] r) => (string)r[4]! == "Đã xác nhận" && !((string)r[2]!).StartsWith("Hủy phiếu");
        // nhận NPL chuyển từ khách hàng khác là một lần nhập (như cột Nhập của Nhập – xuất – tồn)
        bool IsIn(object?[] r) => ((string)r[2]!).StartsWith("Nhập") || ((string)r[2]!).StartsWith("Nhận");
        int N(string kho, string loai) => list.Count(r => (string)r[0]! == kho && Live(r) && (loai == "Nhập" ? IsIn(r) : ((string)r[2]!).StartsWith(loai)));
        var drafts = list.Count(r => (string)r[4]! == "Nháp – chưa xác nhận");
        // hủy trong ngày: phiếu đảo NPL lập hôm nay + phiếu thành phẩm đã hủy (thành phẩm hủy không có phiếu đảo)
        var cancelled = list.Count(r => (string)r[0]! == "NPL" ? ((string)r[2]!).StartsWith("Hủy phiếu") : (string)r[4]! == "Đã hủy");
        return new ReportTable($"Báo cáo ngày {day:dd/MM/yyyy}",
            new[] { (npl ? $"NPL: {N("NPL", "Nhập")} phiếu nhập, {list.Count(r => (string)r[0]! == "NPL" && Live(r) && !IsIn(r))} phiếu xuất / trả / điều chỉnh · " : "") +   // bản Lite: không có kho NPL
                    $"Thành phẩm: {N("Thành phẩm", "Nhập")} phiếu nhập, {N("Thành phẩm", "Xuất")} phiếu xuất" + (npl ? $" · {drafts} phiếu NPL nháp còn treo" : "") + (cancelled > 0 ? $" · {cancelled} phiếu hủy trong ngày" : "") },
            new[] { "Kho", "Giờ", "Loại phiếu", "Số phiếu", "Trạng thái", "Khách hàng", "Đơn hàng", "Nội dung" }, list) with { Signers = Signatures.Report };
    }

    public ReportTable CurrentStock(ReportFilter? f = null)
    {
        f ??= new();
        var onHand = OnHandAll(); var reserved = ReservedAll(); var (_, pout) = PendingAll(); var use = InUseMaterials(); var (need, unknown) = OpenOrderNeed();
        // phiếu xuất nháp không theo đơn (xuất khác / trả khách) cũng lấy đi tồn: trừ khi tính thừa / thiếu cho đơn mở
        var otherOut = SumBy($"SELECT m.code,{StockService.HeldQty} FROM stock_doc_line l JOIN stock_doc d ON d.id=l.doc_id JOIN material m ON m.id=l.material_id WHERE d.type='OUT' AND d.status='DRAFT' AND d.order_id IS NULL");
        var rows = new List<object?[]>();
        foreach (var m in Mats(f))
        {
            var oh = onHand.GetValueOrDefault(m.Code); var rs = reserved.GetValueOrDefault(m.Code) + pout.GetValueOrDefault(m.Code);
            rows.Add(new object?[] { m.Code, m.Name, m.Group ?? "", m.Cust, m.Unit, oh, rs, oh - rs, m.Min, m.Max,
                Level(oh - rs, oh, use.Contains(m.Code) ? m.Min : null, m.Max, m.Min is not null), m.Location ?? "",
                need.TryGetValue(m.Code, out var nd) ? nd : 0m, unknown.Contains(m.Code) ? null : oh - otherOut.GetValueOrDefault(m.Code) - need.GetValueOrDefault(m.Code) });
        }
        return new("Tồn hiện tại", Describe(f), new[] { "Mã NPL", "Tên", "Nhóm", "Khách hàng", "ĐVT", "Tồn thực tế", "Đã giữ", "Khả dụng", "Tồn tối thiểu", "Tồn tối đa", "Mức tồn", "Vị trí", "Đơn mở còn cần", "Thừa / thiếu so với đơn mở" }, rows);
    }

    /// <summary>
    /// Mức tồn: khả dụng ≤ tối thiểu → "Sắp hết" ("Hết hàng" khi khả dụng ≤ 0); tồn thực tế > tối đa → "Vượt tối đa";
    /// có ngưỡng mà không vi phạm → "Bình thường"; chưa đặt ngưỡng → để trống.
    /// Chỉ NPL đang dùng trong BOM của đơn đang mở mới cảnh báo Sắp hết / Hết hàng: mã khác truyền min = null, <paramref name="hasMin"/> = có đặt ngưỡng (hiện "Bình thường").
    /// </summary>
    public static string Level(decimal available, decimal onHand, decimal? min, decimal? max, bool hasMin = false) =>
        min is decimal mn && available <= mn ? (available <= 0 ? "Hết hàng" : "Sắp hết") : max is decimal mx && onHand > mx ? "Vượt tối đa" : min is null && max is null && !hasMin ? "" : "Bình thường";

    /// <summary>
    /// Nhập – xuất – tồn theo kỳ. Tồn cuối = đầu + nhập − xuất + trả + điều chỉnh.
    /// Chờ nhập (phiếu nhập nháp), chờ xuất (phiếu xuất nháp) và khả dụng tính tại thời điểm hiện tại: Khả dụng = Tồn hiện tại − Chờ xuất − Đã giữ cho đơn.
    /// </summary>
    public ReportTable InOutStock(ReportFilter f)
    {
        var from = f.From ?? DateTime.MinValue; var toEx = EndOfDay(f.To) ?? DateTime.MaxValue;
        var txns = Db.Query(c, "SELECT m.code,d.type,t.qty_signed,t.created_at,COALESCE(d.sub_kind,''),COALESCE(d.kind,'') FROM stock_txn t JOIN material m ON m.id=t.material_id JOIN stock_doc d ON d.id=t.doc_id",
            r => (code: r.GetString(0), type: r.GetString(1), q: Db.D(r.GetString(2)), at: Db.Date(r.GetString(3)), sub: r.GetString(4), kind: r.GetString(5))).ToLookup(t => t.code);
        var other = StockService.OtherOutKinds.Select(k => k.Code).ToHashSet();
        var onHand = OnHandAll(); var reserved = ReservedAll(); var (pin, pout) = PendingAll();
        var rows = new List<object?[]>();
        foreach (var m in Mats(f))
        {
            var mine = txns[m.Code].ToList();
            var inP = mine.Where(t => t.at >= from && t.at < toEx).ToList();
            // Phiếu tồn đầu kỳ (khởi tạo) trong kỳ tính vào cột Tồn đầu kỳ, không tính là Nhập
            var open = mine.Where(t => t.at < from).Sum(t => t.q) + inP.Where(t => t.sub == StockService.OpeningKind).Sum(t => t.q);
            var nhap = inP.Where(t => t.type == "IN" && t.sub != StockService.OpeningKind).Sum(t => t.q);
            // Chuyển sang khách hàng khác là "xuất khác" (cùng cách tính với Kiểm tra đáp ứng), không phải xuất cấp phát cho đơn; phía nhận tính vào Nhập (= "Đã nhập")
            bool khac(string sub, string kind) => other.Contains(sub) || kind == TransferService.Kind;
            var xuat = -inP.Where(t => t.type == "OUT" && !khac(t.sub, t.kind)).Sum(t => t.q);
            var xuatKhac = -inP.Where(t => t.type == "OUT" && khac(t.sub, t.kind)).Sum(t => t.q);
            var tra = inP.Where(t => t.type == "RETURN").Sum(t => t.q);
            var dc = inP.Where(t => t.type is "ADJUST_UP" or "ADJUST_DOWN").Sum(t => t.q);
            var po = pout.GetValueOrDefault(m.Code);
            rows.Add(new object?[] { m.Code, m.Name, m.Group ?? "", m.Cust, m.Unit, open, nhap, xuat, xuatKhac, tra, dc, open + nhap - xuat - xuatKhac + tra + dc,
                pin.GetValueOrDefault(m.Code), po, onHand.GetValueOrDefault(m.Code) - po - reserved.GetValueOrDefault(m.Code), m.Location ?? "" });
        }
        return new("Nhập – xuất – tồn", Describe(f), new[] { "Mã NPL", "Tên", "Nhóm", "Khách hàng", "ĐVT", "Tồn đầu kỳ", "Nhập", "Xuất cấp phát", "Xuất khác", "Trả về kho", "Điều chỉnh", "Tồn cuối kỳ",
            "Chờ nhập", "Chờ xuất", "Khả dụng hiện tại", "Vị trí" }, rows);
    }

    /// <summary>Nhu cầu theo đơn: tổng hợp theo mã NPL.</summary>
    public ReportTable OrderDemand(long orderId)
    {
        var d = orders.CalculateDemand(orderId);
        var inc = d.IncompleteMaterials;
        var rows = d.TotalByMaterial.Keys.Union(inc).Distinct().OrderBy(k => k, StringComparer.Ordinal)
            .Select(k => new object?[] { k, MatName(k), MatUnit(k), d.TotalByMaterial.GetValueOrDefault(k),
                inc.Contains(k) ? "CHƯA ĐỦ DỮ LIỆU – thiếu định mức size " + string.Join(", ", d.Issues.Where(i => i.Material == k).Select(i => i.Message.Split("size ").Last()).Distinct()) : "" }).ToList();
        var filters = Describe(new ReportFilter(OrderId: orderId));
        if (!d.IsComplete) filters.Add("CHƯA ĐỦ DỮ LIỆU: " + string.Join("; ", d.Issues.Select(i => i.Message).Distinct()));
        return new("Nhu cầu theo đơn", filters, new[] { "Mã NPL", "Tên", "ĐVT", "Tổng nhu cầu", "Ghi chú" }, rows);
    }

    /// <summary>Drill-down: nhu cầu phát sinh từ BOM nào, chủng loại nào, size nào.</summary>
    public ReportTable OrderDemandDetail(long orderId)
    {
        var d = orders.CalculateDemand(orderId);
        var bomNames = orders.LoadSnapshot(orderId).Boms.ToDictionary(b => b.Id, b => b.Name);
        var rows = d.Sources.OrderBy(s => s.MaterialCode, StringComparer.Ordinal).ThenBy(s => s.BomId).ThenBy(s => s.Variant).ThenBy(s => s.VariantSize)
            .Select(s => new object?[] { s.MaterialCode, MatUnit(s.MaterialCode), bomNames.GetValueOrDefault(s.BomId, s.BomId), s.Variant, s.VariantSize, s.Qty }).ToList();
        return new("Nhu cầu theo đơn – chi tiết nguồn", Describe(new ReportFilter(OrderId: orderId)), new[] { "Mã NPL", "ĐVT", "BOM", "Chủng loại", "Size", "Nhu cầu (chưa làm tròn)" }, rows);
    }

    /// <summary>
    /// Định mức một bộ của mã hàng theo từng size: tổng (SL chủng loại/bộ × định mức × (1+hao hụt)) của mọi BOM theo chủng loại
    /// cộng định mức các BOM theo bộ; dùng phiên bản BOM hiệu lực tại <paramref name="asOf"/>. Giá trị làm tròn 4 số lẻ để xem.
    /// </summary>
    public (ReportTable Summary, ReportTable Detail, IReadOnlyList<string> Issues) PerSetNorm(long productId, DateTime? asOf = null)
    {
        var at = asOf ?? DateTime.Now;
        var snap = orders.BuildSnapshot(productId, at);
        var sizes = new Queries(c).ProductSizes(productId);
        var bomNames = snap.Boms.ToDictionary(b => b.Id, b => b.Name);
        var perSize = new Dictionary<string, Dictionary<string, decimal>>();
        var detail = new List<object?[]>();
        var issues = new List<string>();
        foreach (var s in sizes)
        {
            var r = OrderService.Calculate(snap, new[] { new OrderLine(s, 1m) });
            issues.AddRange(r.Issues.Select(i => i.Message));
            perSize[s] = r.Sources.GroupBy(x => x.MaterialCode).ToDictionary(g => g.Key, g => g.Sum(x => x.Qty));
            detail.AddRange(r.Sources.OrderBy(x => x.MaterialCode, StringComparer.Ordinal).ThenBy(x => x.Variant)
                .Select(x => new object?[] { s, x.MaterialCode, MatName(x.MaterialCode), bomNames.GetValueOrDefault(x.BomId, x.BomId),
                    x.Variant == DemandCalculator.SetScope ? "Cả bộ" : x.Variant, Math.Round(x.Qty, 4) }));
        }
        var mats = perSize.Values.SelectMany(d => d.Keys).Distinct().OrderBy(m => m, StringComparer.Ordinal).ToList();
        var rows = mats.Select(m => new object?[] { m, MatName(m), MatUnit(m) }
            .Concat(sizes.Select(s => (object?)(perSize[s].TryGetValue(m, out var q) ? Math.Round(q, 4) : 0m))).ToArray()).ToList();
        var p = Db.Query(c, "SELECT p.code,k.code FROM product p JOIN customer k ON k.id=p.customer_id WHERE p.id=$p", r => (r.GetString(0), r.GetString(1)), null, ("$p", productId)).Single();
        var filters = new List<string> { $"Mã hàng: {p.Item1} · Khách hàng: {p.Item2}", $"Phiên bản BOM hiệu lực ngày {at:dd/MM/yyyy}", "Đã gồm hao hụt; làm tròn 4 số lẻ để xem" };
        var distinctIssues = issues.Distinct().ToList();
        if (distinctIssues.Count > 0) filters.Add("CHƯA ĐỦ DỮ LIỆU: " + string.Join("; ", distinctIssues));
        return (new ReportTable("Định mức một bộ", filters, new[] { "Mã NPL", "Tên", "ĐVT" }.Concat(sizes.Select(s => "Size " + s)).ToList(), rows),
                new ReportTable("Định mức một bộ – chi tiết nguồn", filters, new[] { "Size", "Mã NPL", "Tên", "BOM", "Chủng loại", "Lượng / bộ" }, detail),
                distinctIssues);
    }

    /// <summary>
    /// Số bộ tối đa sản xuất được với tồn khả dụng hiện tại (đã trừ lượng giữ cho đơn khác):
    /// (1) theo cơ cấu size của đơn: hệ số k = min(tồn khả dụng / nhu cầu) trên mọi mã NPL, số bộ = k × tổng số bộ (không vượt số bộ đặt);
    /// (2) riêng từng size: min(tồn khả dụng / định mức 1 bộ của size) – mỗi size tính độc lập, không cộng các size với nhau.
    /// </summary>
    public (ReportTable ByOrderMix, ReportTable BySize, MaxSetsSummary Summary) MaxSets(long orderId)
    {
        var snap = orders.LoadSnapshot(orderId);
        var lines = orders.LoadLines(orderId);
        var total = lines.Sum(l => l.Sets);
        var d = OrderService.Calculate(snap, lines);
        // Năng lực của mỗi mã = phần đã cấp cho đơn + tồn khả dụng hiện tại.
        // Lượng dùng được cho đơn = tồn thực tế − giữ cho đơn khác (phiếu nháp của chính đơn vẫn dành cho đơn) + đã cấp
        var pos = stock.Positions(orderId, d.Sources.Select(x => x.MaterialCode).Distinct()).ToDictionary(p => p.MaterialCode);
        decimal Avail(string m) => pos.TryGetValue(m, out var p) ? MaxSetsAvail(p) : 0m;
        var mixRows = MixRows(d, pos);
        var k = mixRows.Count == 0 ? 0m : Math.Min(1m, mixRows.Min(x => x.ratio));
        var maxMix = Math.Floor(k * total);
        var limiting = mixRows.Where(x => x.ratio == mixRows[0].ratio).Select(x => x.mat).ToList();

        var byMat = OrderStages.ByMaterial(d, orders.BomTypes(snap));
        var stages = StagesOf(mixRows, byMat, total);

        var filters = Describe(new ReportFilter(OrderId: orderId));
        var incomplete = !d.IsComplete;
        if (incomplete) filters.Add("CHƯA ĐỦ DỮ LIỆU: " + string.Join("; ", d.Issues.Select(i => i.Message).Distinct()) + " – không kết luận số bộ tối đa.");
        else
        {
            filters.Add($"Theo cơ cấu size của đơn: tối đa {AuditLog.N(maxMix)} / {AuditLog.N(total)} bộ ({AuditLog.N(Num.PctDone(k, 1m))}%), giới hạn bởi: {string.Join(", ", limiting)}");
            var sum = new MaxSetsSummary(true, total, maxMix, k, limiting, stages);
            if (stages.Count > 0) filters.Add("Theo khâu: " + sum.StageText + (sum.ShortStagesText.Length > 0 ? " – thiếu NPL " + sum.ShortStagesText : " – đủ NPL mọi khâu"));
        }

        var byMix = new ReportTable("Số bộ tối đa – theo cơ cấu size của đơn", filters,
            new[] { "Mã NPL", "Tên", "ĐVT", "Khâu", "Nhu cầu cả đơn", "Đã cấp + tồn khả dụng", "Đáp ứng %", "Số bộ tối đa theo mã" },
            mixRows.Select(x => new object?[] { x.mat, MatName(x.mat), MatUnit(x.mat), OrderStages.Text(byMat, x.mat), Math.Round(x.need, 2), x.avail, x.ratio < 1 ? Num.PctDone(x.ratio, 1m) : Math.Round(Math.Min(x.ratio, 9.99m) * 100, 1), Math.Floor(Math.Min(x.ratio, 1m) * total) }).ToList());

        var sizeRows = new List<object?[]>();
        foreach (var l in lines)
        {
            var r = OrderService.Calculate(snap, new[] { new OrderLine(l.DefaultSize, 1m) });
            var norm = r.Sources.GroupBy(x => x.MaterialCode).Select(g => (mat: g.Key, q: g.Sum(x => x.Qty))).Where(x => x.q > 0).ToList();
            if (norm.Count == 0 || !r.IsComplete) { sizeRows.Add(new object?[] { l.DefaultSize, l.Sets, null, "CHƯA ĐỦ DỮ LIỆU" }); continue; }
            var per = norm.Select(x => (x.mat, max: Math.Floor(Avail(x.mat) / x.q))).OrderBy(x => x.max).ToList();
            sizeRows.Add(new object?[] { l.DefaultSize, l.Sets, per[0].max, string.Join(", ", per.Where(x => x.max == per[0].max).Select(x => x.mat)) });
        }
        var bySize = new ReportTable("Số bộ tối đa – riêng từng size", filters,
            new[] { "Size", "Số bộ đặt", "Tối đa nếu chỉ sản xuất size này", "NPL giới hạn" }, sizeRows);
        return (byMix, bySize, new MaxSetsSummary(!incomplete, total, incomplete ? 0 : maxMix, incomplete ? 0 : k, limiting, incomplete ? null : stages));
    }

    /// <summary>Năng lực của một mã cho đơn = phần đã cấp cho đơn + tồn khả dụng (tồn thực tế − giữ cho đơn khác).</summary>
    static decimal MaxSetsAvail(StockPosition p) => Math.Max(0m, p.OnHand - p.ReservedForOthers) + Math.Max(0m, p.IssuedToOrder);

    static List<(string mat, decimal need, decimal avail, decimal ratio)> MixRows(DemandResult d, IReadOnlyDictionary<string, StockPosition> pos) =>
        d.Sources.GroupBy(x => x.MaterialCode).Select(g => (mat: g.Key, need: g.Sum(x => x.Qty))).Where(x => x.need > 0)
            .Select(x => { var a = pos.TryGetValue(x.mat, out var p) ? MaxSetsAvail(p) : 0m; return (x.mat, x.need, avail: a, ratio: a / x.need); })
            .OrderBy(x => x.ratio).ThenBy(x => x.mat, StringComparer.Ordinal).ToList();

    /// <summary>Chỉ phần tóm tắt của Số bộ tối đa (cho Tổng quan) – cùng công thức, dùng nhu cầu và vị thế kho đã tính sẵn.</summary>
    public static MaxSetsSummary MaxSetsSummaryOf(DemandResult d, decimal total, IReadOnlyDictionary<string, StockPosition> pos, IReadOnlyDictionary<string, List<string>>? byMat = null)
    {
        if (!d.IsComplete) return new(false, total, 0, 0, Array.Empty<string>());
        var mix = MixRows(d, pos);
        var k = mix.Count == 0 ? 0m : Math.Min(1m, mix.Min(x => x.ratio));
        return new(true, total, Math.Floor(k * total), k, mix.Where(x => x.ratio == mix[0].ratio).Select(x => x.mat).ToList(),
            byMat is null ? null : StagesOf(mix, byMat, total));
    }

    /// <summary>Số bộ làm được theo từng khâu có BOM: mỗi khâu chỉ xét NPL của khâu đó; "làm được tới hết khâu" không vượt khâu trước.</summary>
    static List<StageMax> StagesOf(List<(string mat, decimal need, decimal avail, decimal ratio)> mix, IReadOnlyDictionary<string, List<string>> byMat, decimal total)
    {
        var res = new List<StageMax>(); var done = total;
        foreach (var t in OrderStages.Order)
        {
            var rows = mix.Where(x => byMat.TryGetValue(x.mat, out var l) && l.Contains(t)).ToList();
            if (rows.Count == 0) continue;   // khâu không có BOM (Cắt / Đóng gói không bắt buộc)
            var min = rows.Min(x => x.ratio);
            var own = Math.Floor(Math.Min(1m, min) * total);
            done = Math.Min(done, own);
            res.Add(new StageMax(t, own, done, own < total ? rows.Where(x => x.ratio == min).Select(x => x.mat).ToList() : new List<string>()));
        }
        return res;
    }

    string MatUnit(string code) => (string)Db.Scalar(c, "SELECT unit FROM material WHERE code=$c", null, ("$c", code))!;

    /// <summary>Khả năng đáp ứng một đơn: từng mã NPL kèm trạng thái.</summary>
    public ReportTable OrderAvailability(long orderId, bool onlyShortage = false)
    {
        var r = stock.CheckOrder(orderId, orders);
        var byMat = StagesByMaterial(orderId);
        // Mỗi dòng cân: Tồn thực tế = Đã nhập − Đã cấp cho đơn − Bù hao hụt − Xuất khác / điều chỉnh.
        // Cân đối = Đã cấp + Tồn thực tế − Giữ cho đơn khác − Nhu cầu (dương = thừa, âm = thiếu). Tồn khả dụng không âm; âm = phiếu nháp vượt tồn.
        var rows = r.Lines.Where(l => !onlyShortage || l.Shortage > 0)
            // Thứ tự đọc: Nhu cầu → Đã nhập → Cân đối → Trạng thái → Tồn khả dụng (thấy ở khổ 1366), rồi tới các cột cấu thành (đã cấp, bù, xuất khác, tồn, giữ)
            .Select(l => new object?[] { l.MaterialCode, MatName(l.MaterialCode), MatUnit(l.MaterialCode), OrderStages.Text(byMat, l.MaterialCode), l.Demand, l.Received, l.Balance,
                l.Incomplete ? "CHƯA ĐỦ DỮ LIỆU" : (l.Balance < 0 ? "THIẾU" : l.Balance > 0 ? "THỪA" : "ĐỦ") + (l.OverCommitted ? $" · nháp vượt tồn {AuditLog.N(-l.Available)}" : ""),
                Math.Max(0m, l.Available), l.Issued, l.LossIssued, l.OtherOut, l.OnHand, l.Held, l.Reserved }).ToList();
        var filters = Describe(new ReportFilter(OrderId: orderId, OnlyShortage: onlyShortage));
        filters.Insert(0, "Trạng thái đơn: " + StatusText(r.Status));
        var shortByStage = StageShortText(byMat, r.Lines.Where(l => !l.Incomplete && l.Shortage > 0).Select(l => l.MaterialCode));
        if (shortByStage.Length > 0) filters.Insert(1, shortByStage);
        var d = orders.CalculateDemand(orderId);
        if (d.Issues.Count > 0) filters.Add("CHƯA ĐỦ DỮ LIỆU: " + string.Join("; ", d.Issues.Select(i => i.Message).Distinct()) +
            (d.OrderComplete ? " – nhu cầu các dòng này chỉ tạm tính phần size đã có định mức." : ""));
        return new("Cảnh báo thiếu NPL", filters, new[] { "Mã NPL", "Tên", "ĐVT", "Khâu", "Nhu cầu", "Đã nhập", "Cân đối (+ thừa / − thiếu)", "Trạng thái", "Tồn khả dụng", "Đã cấp cho đơn", "Cấp thêm ngoài ĐM", "Xuất khác / điều chỉnh", "Tồn thực tế", "Giữ cho đơn", "Giữ cho đơn khác" }, rows);
    }

    /// <summary>Các khâu (Cắt / Sản xuất / Đóng gói) dùng từng mã NPL của đơn, theo cấu hình BOM đã chụp của đơn.</summary>
    public Dictionary<string, List<string>> StagesByMaterial(long orderId)
    {
        var snap = orders.LoadSnapshot(orderId);
        return OrderStages.ByMaterial(OrderService.Calculate(snap, orders.LoadLines(orderId)), orders.BomTypes(snap));
    }

    /// <summary>"Thiếu NPL khâu Cắt: VAI · khâu Đóng gói: THE" – mỗi mã thiếu báo ở mọi khâu dùng nó.</summary>
    public static string StageShortText(IReadOnlyDictionary<string, List<string>> byMat, IEnumerable<string> shortMaterials)
    {
        var list = shortMaterials.ToList();
        var parts = OrderStages.Order.Select(t => (t, mats: list.Where(m => byMat.TryGetValue(m, out var l) && l.Contains(t)).ToList()))
            .Where(x => x.mats.Count > 0).Select(x => $"khâu {OrderStages.Name(x.t)}: {string.Join(", ", x.mats)}").ToList();
        return parts.Count == 0 ? "" : "Thiếu NPL " + string.Join(" · ", parts);
    }

    /// <summary>
    /// Đáp ứng đơn hàng: mỗi đơn mở một dòng – trạng thái, mã thiếu kèm số lượng thiếu (để báo khách giao bù), hạn giao, số bộ đơn
    /// và số bộ làm được tối đa với NPL hiện có (cùng công thức màn Số bộ tối đa).
    /// </summary>
    public ReportTable Fulfillment(ReportFilter? f = null)
    {
        f ??= new();
        var rows = new List<object?[]>();
        using var scope = stock.ReadScope();
        foreach (var o in OpenOrders(f))
        {
            string status, missing = ""; decimal? max = null;
            var total = orders.LoadLines(o.id).Sum(l => l.Sets);
            try
            {
                var d = orders.CalculateDemand(o.id);
                var r = stock.CheckOrder(o.id, d);
                status = StatusText(r.Status);
                var shortL = r.Lines.Where(l => !l.Incomplete && l.Shortage > 0).ToList();
                missing = string.Join(", ", shortL.Select(l => $"{l.MaterialCode} {AuditLog.N(l.Shortage)} {MatUnit(l.MaterialCode)}"))
                    + (r.Lines.Any(l => l.Incomplete) ? (shortL.Count > 0 ? " · " : "") + "chưa đủ dữ liệu: " + string.Join(", ", r.Lines.Where(l => l.Incomplete).Select(l => l.MaterialCode)) : "");
                if (d.IsComplete)
                {
                    var pos = stock.Positions(o.id, d.Sources.Select(x => x.MaterialCode).Distinct()).ToDictionary(p => p.MaterialCode);
                    max = MaxSetsSummaryOf(d, total, pos).MaxSets;
                }
            }
            catch (BusinessException) { status = StatusText(FulfillStatus.Incomplete); }   // chỉ lỗi nghiệp vụ (thiếu BOM…) mới thành "chưa đủ dữ liệu"; lỗi hệ thống không bị che
            if (f.OnlyShortage && status != "THIẾU NPL") continue;
            rows.Add(new object?[] { o.no, o.cust, o.prod, FDate(o.date), status, missing, o.due, total, max });
        }
        return new("Đáp ứng đơn hàng", Describe(f), new[] { "Số đơn", "Khách hàng", "Mã hàng", "Ngày đặt", "Trạng thái", "Mã NPL thiếu", "Hạn giao", "Số bộ đơn", "Làm được tối đa (bộ)" }, rows);
    }

    /// <summary>Lịch sử giao dịch kho theo mã NPL / kỳ / đơn / khách hàng: mọi biến động tồn đã xác nhận, kèm nơi xuất, nơi nhận, phạm vi, ghi chú.</summary>
    public ReportTable TransactionHistory(ReportFilter f)
    {
        var from = f.From ?? DateTime.MinValue; var toEx = EndOfDay(f.To) ?? DateTime.MaxValue;
        var rows = Txns(f.MaterialCode, f.OrderId, f.CustomerId).Where(t => t.At >= from && t.At < toEx)
            .Select(t => new object?[] { t.At.ToString("dd/MM/yyyy HH:mm"), t.DocNo, t.TypeText, t.Customer, t.Material, t.Qty, t.Unit, t.Order, t.ScopeText, t.FromPlace, t.ToPlace, t.Note }).ToList();
        // Có ĐVT: dòng Cộng chỉ hiện khi các dòng cùng một đơn vị (không cộng m với cuộn)
        return new("Lịch sử giao dịch", Describe(f), new[] { "Thời gian", "Số phiếu", "Loại", "Khách hàng", "Mã NPL", "Số lượng (±)", "ĐVT", "Đơn", "Loại BOM", "Nơi xuất", "Nơi nhận", "Ghi chú" }, rows);
    }

    /// <summary>
    /// Thẻ kho một mã NPL: tồn đầu kỳ, từng giao dịch đã xác nhận trong kỳ (nhập/xuất) và tồn sau mỗi giao dịch, tồn cuối kỳ.
    /// Tồn cuối kỳ = tồn đầu + tổng nhập − tổng xuất (khớp với Nhập – xuất – tồn).
    /// </summary>
    public ReportTable StockCard(string materialCode, DateTime? fromDate, DateTime? toDate)
    {
        var from = fromDate?.Date ?? DateTime.MinValue; var toEx = EndOfDay(toDate) ?? DateTime.MaxValue;
        var all = Txns(materialCode, null, null);
        var opening = all.Where(t => t.At < from).Sum(t => t.Qty);
        var balance = opening;
        var rows = new List<object?[]> { new object?[] { fromDate is null ? "" : Ui(from), "", "Tồn đầu kỳ", null, null, opening, "", "", "", "" } };
        decimal tin = 0, tout = 0;
        foreach (var t in all.Where(t => t.At >= from && t.At < toEx))
        {
            balance += t.Qty;
            if (t.Qty > 0) tin += t.Qty; else tout -= t.Qty;
            rows.Add(new object?[] { t.At.ToString("dd/MM/yyyy HH:mm"), t.DocNo, t.TypeText,
                t.Qty > 0 ? t.Qty : null, t.Qty < 0 ? -t.Qty : null, balance, t.Order, t.FromPlace, t.ToPlace, t.Note ?? "" });
        }
        rows.Add(new object?[] { toDate is null ? "" : Ui(toDate.Value), "", "Cộng phát sinh / tồn cuối kỳ", tin, tout, balance, "", "", "", "" });
        var m = Db.Query(c, "SELECT m.name,m.unit,COALESCE(k.code,'') FROM material m LEFT JOIN customer k ON k.id=m.customer_id WHERE m.code=$c",
            r => (r.GetString(0), r.GetString(1), r.GetString(2)), null, ("$c", materialCode)).SingleOrDefault();
        var filters = new List<string> { $"Mã NPL: {materialCode} – {m.Item1} · ĐVT: {m.Item2} · Khách hàng: {m.Item3}" };
        filters.AddRange(Describe(new ReportFilter(fromDate, toDate)));
        filters.Add("Cột Nhập / Xuất gộp mọi biến động tăng / giảm tồn (kể cả trả về kho, điều chỉnh, phiếu hủy); báo cáo Nhập – xuất – tồn tách riêng từng loại, tồn cuối hai báo cáo bằng nhau.");
        return new("Thẻ kho", filters, new[] { "Ngày", "Số phiếu", "Diễn giải", "Nhập", "Xuất", "Tồn", "Đơn", "Nơi xuất", "Nơi nhận", "Ghi chú" }, rows);
        static string Ui(DateTime d) => d.ToString("dd/MM/yyyy");
    }

    /// <summary>Quyết toán NPL của đơn theo nơi nhận / phạm vi / mã NPL (dư – thiếu – đủ).</summary>
    public ReportTable SettlementReport(long orderId)
    {
        var iss = new IssueService(c, orders, stock);
        var settle = iss.Settlement(orderId);
        // Hao hụt thực tế theo nơi nhận (quyết toán theo tổ khi đóng đơn): đã nhận (kể cả cấp thêm ngoài ĐM) − trả − định mức × thành phẩm đã nộp
        var norm = iss.FinishedGoodsNorm(orderId);
        // Nhà cắt không nộp thành phẩm về kho: số lượng đã làm = số lượng đã giao cắt (mục 79) → quyết toán như tổ sản xuất
        var cutters = iss.CuttingPlaces(orderId);
        decimal? Norm(SettlementLine s) => s.PlaceId is not long p || s.Scope != IssueScopes.Place ? null
            : norm.TryGetValue((p, s.Material), out var n) ? n : cutters.Contains(p) ? s.Demand : null;
        decimal? Lost(SettlementLine s) => Norm(s) is decimal n ? s.Issued + s.Loss - s.Returned - n : null;
        // Cột kết quả (Số dư, Kết luận, Định mức × TP, Hao hụt thực tế) đứng trước Tên NPL: thấy ngay ở màn 1366 px, không phải cuộn ngang
        var rows = settle.Select(s => new object?[] { s.Scope == IssueScopes.Place ? s.Place : $"{s.Place} ({IssueScopes.Label(s.Scope)})", s.Material, s.Unit,
            s.Demand, s.Issued, s.Loss, s.Returned, s.Balance, s.Conclusion, Norm(s), Lost(s), s.WrittenOff == 0 ? null : s.WrittenOff, s.MaterialName }).ToList();
        var filters = Describe(new ReportFilter(OrderId: orderId));
        var lossLines = settle.Where(s => Lost(s) is decimal l && l != 0).Select(s => (s, l: Lost(s)!.Value)).ToList();
        string Lines(IEnumerable<(SettlementLine s, decimal l)> xs) { var l = xs.ToList(); return string.Join("; ", l.Take(8).Select(x =>
            $"{x.s.Place} {x.s.Material} {AuditLog.N(Math.Abs(x.l))} {x.s.Unit}" +
            // UX-16 (mục 77): NPL đếm được lẻ dưới 1 đơn vị (cấp nguyên cuộn / cái) không phải hao hụt thật – không ghi % (vd. 0,6 cuộn = "150%" làm khách hoảng)
            (NplUnits.IsCount(x.s.Unit) && Math.Abs(x.l) < 1 ? " (lẻ do cấp nguyên " + x.s.Unit + ")"
             : Norm(x.s) is decimal n && n > 0 ? $" ({AuditLog.N(Math.Round(Math.Abs(x.l) * 100 / n, 1))}%)" : ""))) + (l.Count > 8 ? " …" : ""); }
        if (lossLines.Any(x => x.l > 0))
            filters.Add("Hao hụt thực tế theo nơi nhận (đã nhận − trả − định mức × số lượng đã làm; tổ may: thành phẩm đã nộp, nhà cắt: số đã giao cắt; gồm cả phần chưa trả về kho): " + Lines(lossLines.Where(x => x.l > 0)));
        // âm: thành phẩm nộp nhiều hơn NPL nhận theo định mức – không phải hao hụt, cần xem lại định mức / số nhận
        if (lossLines.Any(x => x.l < 0))
            filters.Add("Dùng ít hơn định mức (thành phẩm nộp nhiều hơn NPL đã nhận theo định mức – xem lại định mức / số nhận): " + Lines(lossLines.Where(x => x.l < 0)));
        // Số lượng chưa cấp / cấp vượt đơn theo loại BOM, đối tượng, size
        var prog = iss.Progress(orderId);
        var notIssued = prog.Where(p => p.P.Ordered - p.P.Issued > 0).Select(p => $"{IssueScopes.Label(p.Type)} {p.Obj.Label} {p.P.Size}: {AuditLog.N(p.P.Ordered - p.P.Issued)}").ToList();
        var over = prog.Where(p => p.P.Issued > p.P.Ordered).Select(p => $"{IssueScopes.Label(p.Type)} {p.Obj.Label} {p.P.Size}: vượt {AuditLog.N(p.P.Issued - p.P.Ordered)}").ToList();
        // Nhiều dòng thì chỉ tóm tắt (chi tiết ở Tiến độ cấp theo size), không liệt kê thành khối chữ dài.
        static string Brief(List<string> xs) => xs.Count <= 6 ? string.Join(" · ", xs) : $"{xs.Count} dòng size/chủng loại – xem chi tiết ở Tiến độ cấp theo size";
        if (notIssued.Count > 0) filters.Add("Chưa cấp – " + Brief(notIssued));
        if (over.Count > 0)   // phần vượt có lý do + PIN là hợp lệ (tính vào nhu cầu); chỉ phần vượt không lý do (giảm đơn sau khi cấp) mới tính là dư
            filters.Add("Cấp vượt đơn – " + Brief(over) + (iss.OverOrderDemand(orderId).Values.Any(v => v != 0)
                ? ". NPL của phần vượt không có lý do cấp vượt (thường do giảm đơn sau khi cấp) đã tính là dư của nơi nhận"
                : " (đã duyệt: lý do + PIN quản lý) – NPL của phần vượt tính vào nhu cầu của nơi nhận"));
        // Khách đã giao bao nhiêu (NPL nhập theo khách hàng, không theo đơn nên ghi tổng của cả khách hàng) và kho còn bao nhiêu – đủ để quyết toán với khách
        var mats = settle.Select(s => s.Material).Distinct().OrderBy(m => m, StringComparer.Ordinal).ToList();
        if (mats.Count > 0)
        {
            var pos = stock.Positions(orderId, mats);
            filters.Add("Khách đã giao (tổng nhập kho của khách hàng) · tồn kho còn: " + string.Join("; ", pos.Take(8).Select(p => $"{p.MaterialCode} {AuditLog.N(p.Received)} {MatUnit(p.MaterialCode)} · còn {AuditLog.N(p.OnHand)}")) + (pos.Count > 8 ? " …" : ""));
        }
        var dư = settle.Count(s => s.Due > 0); var thiếu = settle.Count(s => s.Due < 0);   // theo số dư, không đọc lại chữ trong cột Kết luận
        filters.Add(dư == 0 && thiếu == 0 ? (notIssued.Count > 0 ? "Kết luận: NPL các nơi nhận đã cân đối; đơn còn chưa cấp hết số lượng (xem dòng \"Chưa cấp\")" : "Kết luận: đã cân đối đủ") : $"Kết luận: {dư} dòng dư (phải trả kho / điều chuyển / duyệt hao hụt trước khi đóng), {thiếu} dòng thiếu");
        return new("Quyết toán NPL theo đơn", filters,
            new[] { "Nơi nhận", "Mã NPL", "ĐVT", "Nhu cầu phần đã cấp", "Đã cấp", "Cấp thêm ngoài ĐM", "Trả / chuyển đi", "Số dư", "Kết luận",
                "Định mức × SL đã làm", "Hao hụt thực tế", "Hao hụt đã duyệt", "Tên NPL" }, rows);
    }

    /// <summary>Tiến độ cấp phát theo size: số lượng đơn hàng / đã cấp / đang nháp / còn lại cho từng loại BOM và chủng loại (hoặc bộ).</summary>
    public ReportTable IssueProgress(long orderId)
    {
        var rows = new IssueService(c, orders, stock).Progress(orderId)
            .Select(p => new object?[] { IssueScopes.Label(p.Type), p.Obj.Label, p.P.Size, p.Obj.Code == IssueScopes.SetObject ? "bộ" : "chiếc", p.P.Ordered, p.P.Issued, p.P.Draft, p.P.Remaining,
                p.P.Remaining < 0 ? "Vượt đơn" : p.P.Remaining == 0 ? (p.P.Draft > 0 ? "Đủ (còn phiếu nháp)" : "Đã cấp đủ") : p.P.Issued + p.P.Draft == 0 ? "Chưa cấp" : "Đang cấp" }).ToList();
        var f = Describe(new ReportFilter(OrderId: orderId));
        f.Add("Chủng loại tính theo chiếc (sản phẩm), \"Cả bộ\" tính theo bộ; mỗi loại BOM theo dõi riêng – dòng Cộng chỉ có khi lọc một loại BOM, một ĐVT");
        // Không cộng bộ với chiếc, không cộng Tổ cắt với Sản xuất (cùng một sản phẩm được đếm hai lần)
        return new ReportTable("Tiến độ cấp phát theo size", f,
            new[] { "Loại BOM", "Chủng loại", "Size", "ĐVT", "Số lượng đơn", "Đã cấp", "Đang nháp", "Còn lại", "Trạng thái" }, rows) with { TotalKeys = new[] { "ĐVT", "Loại BOM" } };
    }

    /// <summary>Hao hụt vượt định mức (cấp thêm ngoài định mức: hỏng, mất…) theo đơn / nơi nhận / mã NPL, so với nhu cầu theo định mức.</summary>
    public ReportTable LossReport(ReportFilter f)
    {
        var from = f.From ?? DateTime.MinValue; var toEx = EndOfDay(f.To) ?? DateTime.MaxValue;
        // Loại BOM = khâu của phiếu cấp (phiếu bù: phiếu cấp gốc) – sổ cân đối theo nơi nhận chỉ ghi phạm vi "Theo nơi nhận", vô nghĩa với thủ kho
        var data = Db.Query(c, @"SELECT o.order_no,COALESCE(p.name,''),l.scope,m.code,m.name,m.unit,l.demand,l.loss,l.created_at,COALESCE(d.extra_reason,CASE WHEN w.cancelled_by IS NULL AND w.reversal_of IS NULL THEN 'Hao hụt đã duyệt: '||w.reason END),COALESCE(g.scope,d.scope)
                                 FROM carry_ledger l JOIN ""order"" o ON o.id=l.order_id JOIN material m ON m.id=l.material_id LEFT JOIN place p ON p.id=l.place_id
                                 LEFT JOIN stock_doc d ON d.id=l.doc_id LEFT JOIN stock_doc g ON g.id=d.ref_doc_id LEFT JOIN loss_writeoff w ON w.id=l.writeoff_id
                                 WHERE ($o IS NULL OR l.order_id=$o) AND ($k IS NULL OR o.customer_id=$k)",
            r => (order: r.GetString(0), place: r.GetString(1), scope: r.GetString(2), mat: r.GetString(3), name: r.GetString(4), unit: r.GetString(5),
                  demand: Db.D(r.GetString(6)), loss: Db.D(r.GetString(7)), at: Db.Date(r.GetString(8)), why: r.IsDBNull(9) ? null : r.GetString(9),
                  types: r.IsDBNull(10) ? Array.Empty<string>() : IssueScopes.Split(r.GetString(10)).Where(IssueScopes.Types.Contains).ToArray()), null, ("$o", f.OrderId), ("$k", f.CustomerId));
        string Kind(IEnumerable<(string scope, string[] types)> g)
        {
            var t = g.SelectMany(x => x.types).Distinct().ToList();
            return t.Count > 0 ? IssueScopes.Label(IssueScopes.Join(t)) : string.Join(" + ", g.Select(x => x.scope).Where(x => x != IssueScopes.Place).Distinct().Select(IssueScopes.Label));
        }
        var rows = data.GroupBy(x => (x.order, x.place, ledger: IssueScopes.Ledger(x.scope) == IssueScopes.Place ? IssueScopes.Place : x.scope, x.mat, x.name, x.unit))
            .Select(g => (g.Key, kind: Kind(g.Select(x => (x.scope, x.types))), demand: g.Sum(x => x.demand), loss: g.Where(x => x.at >= from && x.at < toEx).Sum(x => x.loss),
                why: string.Join("; ", g.Where(x => x.at >= from && x.at < toEx && x.loss > 0 && x.why is not null).Select(x => x.why).Distinct())))
            .Where(x => x.loss > 0).OrderByDescending(x => x.demand == 0 ? 0 : x.loss / x.demand)
            .Select(x => new object?[] { x.Key.order, x.Key.place, x.kind, x.Key.mat, x.Key.name, x.Key.unit, x.demand, x.loss,
                x.demand == 0 ? null : Math.Round(x.loss / x.demand * 100, 2), x.why }).ToList();
        return new("Hao hụt vượt định mức", Describe(f), new[] { "Đơn", "Nơi nhận", "Loại BOM", "Mã NPL", "Tên", "ĐVT", "Nhu cầu theo định mức", "Cấp thêm + hao hụt duyệt", "Hao hụt vượt %", "Lý do" }, rows);
    }

    /// <summary>
    /// Báo cáo theo tổ, gồm nhiều đơn (mục 79): Đã nhận = Định mức + Đã trả / chuyển đi + Còn giữ + Cấp thêm ngoài ĐM + Hao hụt đã duyệt.
    /// Kỳ báo cáo chọn các đơn CÓ PHÁT SINH ở nơi đó trong kỳ; số liệu là lũy kế cả đơn (tách theo ngày thì số còn giữ không còn nghĩa).
    /// byOrder = false: gộp các đơn theo tổ + mã NPL.
    /// </summary>
    public ReportTable PlaceReport(ReportFilter f, long? placeId = null, bool byOrder = true)
    {
        var from = f.From ?? DateTime.MinValue; var toEx = EndOfDay(f.To) ?? DateTime.MaxValue;
        var keys = Db.Query(c, @"SELECT l.order_id,o.order_no,l.place_id,l.created_at,d.extra_reason,w.reason,l.material_id,m.code FROM carry_ledger l JOIN ""order"" o ON o.id=l.order_id JOIN material m ON m.id=l.material_id
                                 LEFT JOIN stock_doc d ON d.id=l.doc_id LEFT JOIN loss_writeoff w ON w.id=l.writeoff_id
                                 WHERE l.place_id IS NOT NULL AND ($p IS NULL OR l.place_id=$p) AND ($o IS NULL OR l.order_id=$o) AND ($k IS NULL OR o.customer_id=$k)
                                   AND (d.id IS NULL OR (d.cancelled_by IS NULL AND d.reversal_of IS NULL)) AND (w.id IS NULL OR (w.cancelled_by IS NULL AND w.reversal_of IS NULL))",
            r => (o: r.GetInt64(0), no: r.GetString(1), p: r.GetInt64(2), at: Db.Date(r.GetString(3)), why: r.IsDBNull(4) ? r.IsDBNull(5) ? null : r.GetString(5) : r.GetString(4), mat: r.GetString(7)),
            null, ("$p", placeId), ("$o", f.OrderId), ("$k", f.CustomerId));
        var active = keys.Where(k => k.at >= from && k.at < toEx).Select(k => (k.o, k.p)).ToHashSet();
        var why = keys.Where(k => k.why is not null).GroupBy(k => (k.o, k.p, k.mat)).ToDictionary(g => g.Key, g => g.Select(x => x.why!).Distinct().ToList());
        var iss = new IssueService(c, orders, stock);
        var lines = keys.Select(k => (k.o, k.no)).Distinct().Where(x => active.Any(a => a.o == x.o))
            .SelectMany(x => iss.Settlement(x.o).Where(s => s.PlaceId is long p && active.Contains((x.o, p))).Select(s => (x.o, x.no, s))).ToList();
        object?[] Nums(IEnumerable<SettlementLine> g) { var l = g.ToList(); decimal? Z(decimal v) => v == 0 ? null : v;
            return new object?[] { l.Sum(s => s.Issued + s.Loss), l.Sum(s => s.Demand), Z(l.Sum(s => s.Returned)), l.Sum(s => s.Balance), Z(l.Sum(s => s.Loss)), Z(l.Sum(s => s.WrittenOff)) }; }
        string Why(IEnumerable<(long o, string no, SettlementLine s)> g) =>
            string.Join("; ", g.SelectMany(x => why.GetValueOrDefault((x.o, x.s.PlaceId!.Value, x.s.Material)) ?? new()).Distinct());
        var filters = Describe(f);
        filters.Insert(0, "Nơi nhận: " + (placeId is long pid ? Db.Scalar(c, "SELECT name FROM place WHERE id=$i", null, ("$i", pid)) as string : "Tất cả"));
        if (f.From is not null || f.To is not null) filters.Add("Gồm các đơn có phát sinh ở nơi nhận trong kỳ; số liệu lũy kế của cả đơn");
        filters.Add("Đã nhận = Định mức + Đã trả / chuyển đi + Còn giữ + Cấp thêm ngoài ĐM + Hao hụt đã duyệt. Còn giữ âm = nơi nhận đang thiếu");
        string[] mid = { "Đã nhận", "Định mức", "Đã trả / chuyển đi", "Còn giữ", "Cấp thêm ngoài ĐM", "Hao hụt đã duyệt", "Lý do" };
        if (byOrder)
            return new("Báo cáo theo tổ", filters, new[] { "Nơi nhận", "Đơn", "Mã NPL", "Tên", "ĐVT" }.Concat(mid).ToArray(),
                lines.OrderBy(x => x.s.Place).ThenBy(x => x.no, StringComparer.Ordinal).ThenBy(x => x.s.Material, StringComparer.Ordinal)
                    .GroupBy(x => (x.s.PlaceId, x.s.Place, x.o, x.no, x.s.Material, x.s.MaterialName, x.s.Unit))
                    .Select(g => new object?[] { g.Key.Place, g.Key.no, g.Key.Material, g.Key.MaterialName, g.Key.Unit }.Concat(Nums(g.Select(x => x.s))).Append(Why(g)).ToArray()).ToList());
        return new("Báo cáo theo tổ", filters.Append("Gộp các đơn: còn giữ của đơn này đã bù trừ với thiếu của đơn khác").ToList(), new[] { "Nơi nhận", "Mã NPL", "Tên", "ĐVT", "Số đơn" }.Concat(mid).ToArray(),
            lines.GroupBy(x => (x.s.PlaceId, x.s.Place, x.s.Material, x.s.MaterialName, x.s.Unit)).OrderBy(g => g.Key.Place).ThenBy(g => g.Key.Material, StringComparer.Ordinal)
                .Select(g => new object?[] { g.Key.Place, g.Key.Material, g.Key.MaterialName, g.Key.Unit, g.Select(x => x.o).Distinct().Count() }.Concat(Nums(g.Select(x => x.s))).Append(Why(g)).ToArray()).ToList());
    }

    /// <summary>
    /// Bảng NPL cho khách hàng theo một hoặc nhiều đơn của khách đó (mục 79): Đã nhận = Đã dùng + Còn lại; Còn lại = Còn ở kho + Tổ chưa trả.
    /// Đã nhận = phiếu nhập ghi số đơn được chọn; NPL các đơn này dùng vượt số đó là lấy từ hàng nhập chung (phiếu nhập không ghi đơn) – cộng vào Đã nhận và ghi cột riêng.
    /// Đã dùng = thực xuất cho đơn (trừ trả kho, trừ phần tổ còn giữ), gồm cả hao hụt và cấp thêm ngoài định mức.
    /// </summary>
    public ReportTable CustomerTable(long customerId, IReadOnlyCollection<long> orderIds)
    {
        if (orderIds.Count == 0) throw new BusinessException("Chọn ít nhất một đơn hàng.");
        var ids = System.Text.Json.JsonSerializer.Serialize(orderIds.Distinct());
        var info = Db.Query(c, @"SELECT order_no,customer_id FROM ""order"" WHERE id IN (SELECT value FROM json_each($ids)) ORDER BY order_no", r => (no: r.GetString(0), k: r.GetInt64(1)), null, ("$ids", ids));
        if (info.Count != orderIds.Distinct().Count() || info.Any(x => x.k != customerId)) throw new BusinessException("Các đơn phải thuộc cùng khách hàng đã chọn.");
        Dictionary<string, decimal> Sum(string sql) => Db.Query(c, sql, r => (code: r.GetString(0), q: Db.D(r.GetString(1))), null, ("$ids", ids)).GroupBy(x => x.code).ToDictionary(g => g.Key, g => g.Sum(x => x.q));
        const string InOrders = "IN (SELECT value FROM json_each($ids))";
        var received = Sum($"SELECT m.code,t.qty_signed FROM stock_txn t JOIN stock_doc d ON d.id=t.doc_id JOIN material m ON m.id=t.material_id WHERE d.type='IN' AND d.order_id {InOrders}");
        var moved = Sum($"SELECT m.code,t.qty_signed FROM stock_txn t JOIN stock_doc d ON d.id=t.doc_id JOIN material m ON m.id=t.material_id WHERE d.type IN ('OUT','RETURN') AND d.order_id {InOrders}");
        // điều chuyển dư thẳng giữa các tổ (không qua kho): vào / ra khỏi nhóm đơn được chọn
        var into = Sum($"SELECT m.code,l.qty FROM surplus_transfer_line l JOIN surplus_transfer s ON s.id=l.transfer_id JOIN material m ON m.id=l.material_id WHERE s.to_order_id {InOrders} AND s.from_order_id NOT {InOrders}");
        var outOf = Sum($"SELECT m.code,l.qty FROM surplus_transfer_line l JOIN surplus_transfer s ON s.id=l.transfer_id JOIN material m ON m.id=l.material_id WHERE s.from_order_id {InOrders} AND s.to_order_id NOT {InOrders}");
        var iss = new IssueService(c, orders, stock);
        var held = orderIds.Distinct().SelectMany(iss.Settlement).Where(s => s.Balance > 0).GroupBy(s => s.Material).ToDictionary(g => g.Key, g => g.Sum(s => s.Balance));
        var codes = received.Keys.Union(moved.Keys).Union(into.Keys).Union(outOf.Keys).OrderBy(x => x, StringComparer.Ordinal).ToList();
        var mats = Db.Query(c, "SELECT code,name,unit FROM material WHERE code IN (SELECT value FROM json_each($c))", r => (code: r.GetString(0), name: r.GetString(1), unit: r.GetString(2)), null,
            ("$c", System.Text.Json.JsonSerializer.Serialize(codes))).ToDictionary(x => x.code);
        var data = new List<(string code, decimal got, decimal used, decimal whs, decimal place, decimal common)>(); var notes = new List<string>();
        foreach (var m in codes)
        {
            var net = -moved.GetValueOrDefault(m) + into.GetValueOrDefault(m) - outOf.GetValueOrDefault(m);
            var rec = received.GetValueOrDefault(m); var common = Math.Max(0m, net - rec);
            var place = Math.Min(held.GetValueOrDefault(m), Math.Max(0m, net));
            var whs = rec + common - net;
            if (rec + common == 0 && net == 0) continue;
            data.Add((m, rec + common, net - place, whs, place, common));
            if (whs > stock.OnHand(m)) notes.Add($"{m} theo đơn còn {AuditLog.N(whs)}, tồn kho thực tế {AuditLog.N(stock.OnHand(m))} {mats[m].unit}");
        }
        var hasCommon = data.Any(x => x.common > 0);
        var heads = new List<string> { "Mã NPL", "Tên NPL", "ĐVT", "Đã nhận", "Đã dùng", "Còn lại", "Còn ở kho", "Tổ chưa trả" };
        if (hasCommon) heads.Add("Trong đó: từ hàng nhập chung");
        var rows = data.Select(x => { var r = new List<object?> { x.code, mats[x.code].name, mats[x.code].unit, x.got, x.used, x.whs + x.place, x.whs, x.place }; if (hasCommon) r.Add(x.common == 0 ? null : x.common); return r.ToArray(); }).ToList();
        var filters = new List<string> { "Khách hàng: " + Db.Scalar(c, "SELECT code||' – '||name FROM customer WHERE id=$k", null, ("$k", customerId)), "Đơn hàng: " + string.Join(", ", info.Select(x => x.no)) };
        filters.Add("Đã nhận = Đã dùng + Còn lại. Đã dùng gồm cả hao hụt. Còn lại = Còn ở kho + Tổ chưa trả");
        if (hasCommon) filters.Add("Từ hàng nhập chung: phần NPL đơn đã lấy ngoài số nhập ghi cho đơn (phiếu nhập không ghi số đơn, hoặc hàng nhập cho đơn khác); đã cộng trong Đã nhận");
        if (notes.Count > 0) filters.Add("Lưu ý – số còn ở kho lớn hơn tồn thực tế, vì hàng đã dùng cho đơn khác, trả khách hoặc điều chỉnh kiểm kê: " + string.Join("; ", notes));
        return new ReportTable("Bảng NPL theo đơn hàng", filters, heads, rows) with
        {
            CustomerId = customerId,
            Info = new[] { ("Khách hàng", filters[0]["Khách hàng: ".Length..]), ("Đơn hàng", string.Join(", ", info.Select(x => x.no))) }
        };
    }

    /// <summary>Nhật ký thay đổi dạng bảng báo cáo (lọc + xuất Excel/PDF).</summary>
    public ReportTable AuditReport(AuditFilter f)
    {
        var rows = new Queries(c).Audit(f).Select(a => new object?[] { a.At.ToString("dd/MM/yyyy HH:mm:ss"), a.Group, a.ActionText, a.RefText, a.Before ?? "", a.After ?? "", a.Reason ?? "" }).ToList();
        var filters = Describe(new ReportFilter(f.From, f.To));
        if (f.Entity is not null) filters.Add("Nhóm: " + AuditLog.Group(f.Entity));
        if (!string.IsNullOrWhiteSpace(f.Keyword)) filters.Add("Từ khóa: " + f.Keyword);
        return new("Nhật ký thay đổi", filters, new[] { "Thời gian", "Nhóm", "Thao tác", "Đối tượng", "Trước", "Sau", "Lý do / ghi chú" }, rows);
    }

    sealed record Txn(DateTime At, string DocNo, string TypeText, string Customer, string Material, decimal Qty, string Order, string ScopeText, string FromPlace, string ToPlace, string? Note, string Unit);

    List<Txn> Txns(string? material, long? orderId, long? customerId) =>
        Db.Query(c, @"SELECT t.created_at,d.doc_no,d.type,COALESCE(d.kind,''),d.ref_doc_id,d.scope,COALESCE(k.code,''),m.code,t.qty_signed,COALESCE(o.order_no,''),
                             COALESCE(pf.name,''),COALESCE(pt.name,CASE WHEN d.type='OUT' AND d.sub_kind='TRA_KH' THEN k.name END,''),d.note,COALESCE(d.sub_kind,''),m.unit
                      FROM stock_txn t JOIN stock_doc d ON d.id=t.doc_id JOIN material m ON m.id=t.material_id
                      LEFT JOIN ""order"" o ON o.id=d.order_id LEFT JOIN customer k ON k.id=d.customer_id
                      LEFT JOIN place pf ON pf.id=d.from_place_id LEFT JOIN place pt ON pt.id=d.to_place_id
                      WHERE ($m IS NULL OR m.code=$m) AND ($o IS NULL OR d.order_id=$o) AND ($k IS NULL OR m.customer_id=$k) ORDER BY t.created_at, t.id",
            r => new Txn(Db.Date(r.GetString(0)), r.GetString(1), RecallText(TypeText(r.GetString(2), !r.IsDBNull(4), r.GetString(3), r.IsDBNull(5) ? null : r.GetString(5), r.GetString(13)), r.GetString(2), r.IsDBNull(12) ? null : r.GetString(12)),
                r.GetString(6), r.GetString(7), Db.D(r.GetString(8)), r.GetString(9),
                IssueScopes.Label(r.IsDBNull(5) ? null : r.GetString(5)),
                r.GetString(10), r.GetString(11), r.IsDBNull(12) ? null : r.GetString(12), r.GetString(14)),
            null, ("$m", material), ("$o", orderId), ("$k", customerId));


    /// <summary>Lịch sử cấu hình của đơn: phiên bản BOM, lưới size, quy đổi và lý do điều chỉnh.</summary>
    public ReportTable ConfigHistory(long orderId)
    {
        var adj = new OrderAdjustmentService(c, orders, stock);
        var rows = adj.History(orderId).Select(v => new object?[] { v.No, v.At.ToString("dd/MM/yyyy HH:mm"), v.Reason, v.BomSummary }).ToList();
        return new("Lịch sử cấu hình", Describe(new ReportFilter(OrderId: orderId)), new[] { "Phiên bản", "Thời điểm", "Lý do", "BOM áp dụng" }, rows);
    }

    // ---- helpers ----

    string MatName(string code) => (string)Db.Scalar(c, "SELECT name FROM material WHERE code=$c", null, ("$c", code))!;

    List<(long id, string no, string cust, string prod, DateTime date, DateTime? due)> OpenOrders(ReportFilter f) =>
        Db.Query(c, @"SELECT o.id,o.order_no,cu.code,p.code,o.order_date,o.due_date FROM ""order"" o JOIN customer cu ON cu.id=o.customer_id JOIN product p ON p.id=o.product_id
                      WHERE o.status='OPEN' AND ($c IS NULL OR o.customer_id=$c) AND ($p IS NULL OR o.product_id=$p) AND ($o IS NULL OR o.id=$o) ORDER BY o.id",
            r => (r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), Db.Date(r.GetString(4)), r.IsDBNull(5) ? (DateTime?)null : Db.Date(r.GetString(5))), null,
            ("$c", f.CustomerId), ("$p", f.ProductId), ("$o", f.OrderId))
          .Where(o => (f.From is null || o.Item5 >= f.From) && (f.To is null || o.Item5 < EndOfDay(f.To))).ToList();

    /// <summary>Nhãn phiếu tồn đầu kỳ (khởi tạo) trong danh sách giao dịch – khác nhãn dòng tổng hợp "Tồn đầu kỳ" của thẻ kho, để dòng này vẫn được cộng.</summary>
    public const string OpeningText = "Tồn đầu kỳ (khởi tạo)";

    /// <summary>Phiếu trả là thu hồi việc về kho (ghi chú "Thu hồi việc: …") thì ghi rõ, không lẫn với trả NPL dư.</summary>
    static string RecallText(string text, string type, string? note) => type == "RETURN" && note?.StartsWith("Thu hồi việc") == true ? text.Replace("Trả", "Thu hồi việc") : text;

    public static string StatusText(FulfillStatus s) => s switch { FulfillStatus.Enough => "ĐỦ NPL", FulfillStatus.Short => "THIẾU NPL", _ => "CHƯA ĐỦ DỮ LIỆU" };

    static string TypeText(string t, bool bu, string kind = "", string? scope = null, string sub = "") => kind == StockService.ReversalKind ? "Hủy phiếu (" + TypeText(t, bu, "", scope, sub).ToLowerInvariant() + ")"
        : kind == TransferService.Kind ? (t == "OUT" ? "Chuyển sang khách hàng khác" : "Nhận từ khách hàng khác") : t switch
    {
        "IN" => sub == StockService.OpeningKind ? OpeningText : "Nhập", "OUT" when StockService.OtherOutKinds.Any(k => k.Code == sub) => "Xuất khác – " + StockService.OtherOutLabel(sub), "OUT" => bu ? (sub == "BU_HAO_HUT" ? "Cấp thêm ngoài định mức" : "Xuất bù thiếu") : scope is not null ? "Xuất cấp phát" : "Xuất", "RETURN" => "Trả", "ADJUST_UP" => "Điều chỉnh tăng", "ADJUST_DOWN" => "Điều chỉnh giảm", _ => t
    };
}
