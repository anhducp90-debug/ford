using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

/// <summary>Phần dùng chung của các màn Kho thành phẩm: chọn đơn, thanh tiến độ, số bộ theo size.</summary>
static class Fg
{
    public static FinishedGoodsService S => App.X.Fg;

    /// <summary>Đơn đang mở; giữ đơn đã chọn nếu còn.</summary>
    public static (ComboBox box, long? id) OrderBox(long? current, Action<long?> changed)
    {
        var opts = Opts.Orders();
        var id = current is long c && opts.Any(o => o.Value == c) ? current : Opts.DefaultOrder(opts);
        return (Ui.Combo(opts, id, 380, v => { Opts.WorkingOrder = v; changed(v); }), id);
    }

    public static string SetsText(IEnumerable<FgSizeSets> l) => string.Join(" · ", l.Where(x => x.Sets != 0).Select(x => $"{x.Size}: {Ui.N(x.Sets)}"));

    /// <summary>Thanh tiến độ: nhãn, phần đã đạt / tổng, màu.</summary>
    public static Control Bar(string label, decimal value, decimal total, IBrush color, string? note = null)
    {
        var pct = total <= 0 ? 0 : Math.Min(1m, Math.Max(0m, value / total));
        var track = new Grid { Height = 10, MinWidth = 160 };
        track.ColumnDefinitions.Add(new ColumnDefinition((double)Math.Max(pct, 0.0001m), GridUnitType.Star));
        track.ColumnDefinitions.Add(new ColumnDefinition((double)Math.Max(1 - pct, 0.0001m), GridUnitType.Star));
        track.Children.Add(new Border { Background = Brush.Parse("#EFEDE6"), CornerRadius = new CornerRadius(5), [Grid.ColumnSpanProperty] = 2 });
        if (pct > 0) track.Children.Add(new Border { Background = color, CornerRadius = new CornerRadius(5) });
        var g = new Grid { Margin = new Thickness(0, 3) };
        g.ColumnDefinitions.Add(new ColumnDefinition(150, GridUnitType.Pixel));
        g.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
        g.ColumnDefinitions.Add(new ColumnDefinition(280, GridUnitType.Pixel));
        g.Children.Add(new TextBlock { Text = label, Foreground = Ui.Muted, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center });
        track.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(track, 1); g.Children.Add(track);
        var t = new TextBlock { Text = $"{Ui.N(value)} / {Ui.N(total)} bộ · {Ui.N(Num.PctDone(value, total, 0))}%" + (note is null ? "" : " · " + note),
            FontSize = 12.5, Foreground = Ui.Ink, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        ToolTip.SetTip(t, t.Text);
        Grid.SetColumn(t, 2); g.Children.Add(t);
        return g;
    }

    public static Control Stat(string label, string value, IBrush? fg = null) => new Border
    {
        Background = Ui.Surface, BorderBrush = Ui.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 9), Margin = new Thickness(0, 0, 10, 10),
        MinWidth = 150, BoxShadow = Ui.CardShadow,
        Child = new StackPanel { Spacing = 1, Children = { Ui.Overline(label),
            new TextBlock { Text = value, FontSize = 17, FontWeight = FontWeight.Bold, Foreground = fg ?? Ui.Navy } } }
    };

    public static WrapPanel Stats(params Control[] s) { var p = new WrapPanel { Orientation = Orientation.Horizontal }; foreach (var x in s) p.Children.Add(x); return p; }

    /// <summary>Một dòng nhập liệu thùng / kiện trên giao diện.</summary>
    public sealed class Row { public string Kind = FinishedGoodsService.Thung, Nums = "", Sets = ""; public string? Size; }

    public static List<Opt<string>> Kinds() => new() { new("Thùng", FinishedGoodsService.Thung), new("Kiện", FinishedGoodsService.Kien) };

    /// <summary>
    /// Bảng nhiều dòng: Loại · Số thùng / kiện (1-20 hoặc 1,4,9) · Size (chọn trong size đang hoạt động) · [Số bộ mỗi thùng] · nút xóa dòng; nút Thêm dòng.
    /// </summary>
    /// <param name="anySize">Phiếu xuất: size không bắt buộc ("(mọi size)" = xuất theo số thùng), chọn size để đối chiếu.</param>
    public static Control Rows(List<Row> rows, List<string> sizes, string? setsHeader, Action changed, Action reload, string numsWatermark = "vd. 1-20 hoặc 1,4,9", bool anySize = false)
    {
        if (rows.Count == 0) rows.Add(new Row { Size = anySize ? null : sizes.FirstOrDefault() });
        var g = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var w in new double[] { 30, 130, 220, 150, setsHeader is null ? 0 : 130, 70 }) g.ColumnDefinitions.Add(new ColumnDefinition(w, GridUnitType.Pixel));
        void Put(Control c, int r, int col) { c.Margin = new Thickness(0, 3, 10, 3); while (g.RowDefinitions.Count <= r) g.RowDefinitions.Add(new RowDefinition(GridLength.Auto)); Grid.SetRow(c, r); Grid.SetColumn(c, col); g.Children.Add(c); }
        TextBlock H(string t) => new() { Text = t, Foreground = Ui.Muted, FontWeight = FontWeight.SemiBold, FontSize = 12.5 };
        Put(H("#"), 0, 0); Put(H("Loại"), 0, 1); Put(H("Số thùng / kiện"), 0, 2); Put(H("Size"), 0, 3); if (setsHeader is not null) Put(H(setsHeader), 0, 4);
        var sizeOpts = sizes.Select(z => new Opt<string>(z, z)).ToList();
        if (anySize) sizeOpts.Insert(0, new Opt<string>("(mọi size)", null!));
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i]; var ri = i + 1;
            if (r.Size is not null && !sizes.Contains(r.Size)) r.Size = null;
            Put(new TextBlock { Text = ri.ToString(), Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center }, ri, 0);
            Put(Ui.Combo(Kinds(), r.Kind, 120, v => { r.Kind = v ?? FinishedGoodsService.Thung; changed(); }), ri, 1);
            var n = Ui.Input(210, numsWatermark, r.Nums); n.Classes.Add("fg-nums"); n.TextChanged += (_, _) => { r.Nums = n.Text ?? ""; changed(); }; Put(n, ri, 2);
            var sz = Ui.Combo(sizeOpts, r.Size, 140, v => { r.Size = v; changed(); }); sz.Classes.Add("fg-size"); Put(sz, ri, 3);
            if (setsHeader is not null) { var q = Ui.Input(110, "số bộ", r.Sets); q.Classes.Add("fg-sets"); q.HorizontalContentAlignment = HorizontalAlignment.Right; q.TextChanged += (_, _) => { r.Sets = q.Text ?? ""; changed(); }; Put(q, ri, 4); }
            var del = Ui.Btn("Xóa", () => { rows.Remove(r); reload(); }); ToolTip.SetTip(del, "Xóa dòng"); Put(del, ri, 5);
        }
        return Ui.Col(g, Ui.Row(Ui.Btn("+ Thêm dòng", () => { var last = rows.LastOrDefault(); rows.Add(new Row { Kind = last?.Kind ?? FinishedGoodsService.Thung, Size = anySize ? null : last?.Size ?? sizes.FirstOrDefault() }); reload(); })));
    }

    public static decimal? SetsOf(Row r, int i) => string.IsNullOrWhiteSpace(r.Sets) ? null : Ui.Dec(r.Sets, $"số bộ dòng {i}");
    public static List<FgPackRow> PackRows(List<Row> rows) => rows.Select((r, i) => (r, i)).Where(x => !string.IsNullOrWhiteSpace(x.r.Nums))
        .Select(x => new FgPackRow(x.r.Kind, x.r.Nums, x.r.Size ?? "", SetsOf(x.r, x.i + 1))).ToList();

    /// <summary>Lưu packing list (cả đơn hoặc một phiếu xuất) ra PDF tiếng Việt / tiếng Nga.</summary>
    public static async Task Packing(long orderId, string lang, FgDocRow? doc = null)
    {
        var no = doc?.DocNo ?? App.X.Q.Orders().FirstOrDefault(o => o.Id == orderId)?.No ?? "";
        var path = await Ui.SaveDoc(Ui.KPacking, orderId, null, $"PackingList_{no}{(lang == FgVoucherPdf.Ru ? "_RU" : "")}", "pdf");
        using (var fs = File.Create(path)) FgVoucherPdf.GeneratePacking(App.X.C, S, orderId, lang, fs, doc?.Id);
        App.Main.StatusFile("Đã lưu packing list: " + path, path);
    }

    /// <summary>Hai nút in packing list (tiếng Việt / tiếng Nga).</summary>
    public static Control PackingButtons(long orderId, Func<FgDocRow?>? doc = null, string suffix = "") => Ui.Row(
        Ui.BtnAsync("Packing list tiếng Việt" + suffix, () => Packing(orderId, FgVoucherPdf.Vi, Need(doc))),
        Ui.BtnAsync("Packing list tiếng Nga" + suffix, () => Packing(orderId, FgVoucherPdf.Ru, Need(doc))));

    static FgDocRow? Need(Func<FgDocRow?>? doc) => doc is null ? null : doc() ?? throw new BusinessException("Chọn một phiếu xuất trong danh sách.");

    /// <summary>Lưu phiếu thành phẩm ra PDF (tiếng Việt / tiếng Nga).</summary>
    public static async Task Pdf(FgDocRow d, string lang)
    {
        var path = await Ui.SaveDoc(d.Type == "IN" ? Ui.KPhieuNhapTp : Ui.KPhieuXuatTp, d.OrderId, null, $"{d.DocNo}{(lang == FgVoucherPdf.Ru ? "_RU" : "")}", "pdf");
        using (var fs = File.Create(path)) FgVoucherPdf.Generate(App.X.C, S, d.Id, lang, fs);
        App.Main.StatusFile("Đã lưu phiếu: " + path, path);
    }

    /// <summary>Danh sách phiếu kho thành phẩm của đơn, có nút hủy (lý do + PIN).</summary>
    /// <summary>Khối thông tin đầu báo cáo (khách hàng, mã hàng, đơn, ngày đặt, hạn giao) – giống file xuất.</summary>
    public static Control? InfoLine(ReportTable t) => Ui.InfoLine(t);

    public static Control DocList(long orderId, string type, Action reload)
    {
        var docs = S.Docs(orderId, type);
        if (docs.Count == 0) return Ui.Hint(type == "IN" ? "Chưa có phiếu nhập thành phẩm cho đơn này." : "Chưa có phiếu xuất thành phẩm cho đơn này.");
        // UX-19 (mục 76): phiếu mới nhất (chưa hủy) được chọn sẵn – vừa xuất xong bấm In / Packing list ngay, không phải chọn lại dòng
        FgDocRow? sel = docs.Where(d => !d.Cancelled).OrderByDescending(d => d.Id).FirstOrDefault();
        var dmap = type == "OUT" && App.X.Dlv.HasSchedule(orderId) ? App.X.Dlv.DocMap(orderId) : new();
        var cols = type == "IN"
            ? new (string, Func<FgDocRow, string>, bool)[] { ("Số phiếu", d => d.DocNo, false), ("Ngày", d => Ui.DT(d.CreatedAt), false), ("Nơi xuất", d => d.Place, false),
                ("Số chiếc", d => Ui.N(d.Qty), true), ("Trạng thái", d => d.Cancelled ? "Đã hủy" : "Đã xác nhận", false), ("Đã in (lần)", d => PrintLog.Count(App.X.C, "TP", d.Id) is int k && k > 0 ? k.ToString() : "", true), ("Lý do / ghi chú", d => d.CancelReason ?? d.Reason ?? d.Note ?? "", false) }
            : new (string, Func<FgDocRow, string>, bool)[] { ("Số phiếu", d => d.DocNo, false), ("Ngày", d => Ui.DT(d.CreatedAt), false), ("Nơi nhận", d => d.Place, false), ("Số thùng / kiện", d => Ui.N(d.Packs), true),
                ("Bộ xuất lẻ", d => d.Qty == 0 ? "" : Ui.N(d.Qty), true), ("Đợt giao", d => d.Cancelled ? "" : string.Join(", ", dmap.GetValueOrDefault(d.Id)?.Select(p => $"Đợt {p.No}") ?? Array.Empty<string>()), false),
                ("Trạng thái", d => d.Cancelled ? "Đã hủy" : "Đã xác nhận", false), ("Đã in (lần)", d => PrintLog.Count(App.X.C, "TP", d.Id) is int k && k > 0 ? k.ToString() : "", true),
                ("Lý do / ghi chú", d => d.CancelReason ?? d.Reason ?? d.Note ?? "", false) };
        var lines = new TextBlock { Foreground = Ui.Muted, FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
        string LinesOf(FgDocRow? d) => d is null ? "" : string.Join(" · ", S.DocLines(d.Id).Select(l => l.Variant == IssueScopes.SetObject ? $"bộ {l.Size}: {Ui.N(l.Qty)}" : $"{l.Variant} {l.Size}: {Ui.N(l.Qty)}"))
            + (type == "OUT" ? FgShipScreen.PacksOf(d) : "");
        lines.Text = sel is null ? "" : $"Đang chọn {sel.DocNo}: " + LinesOf(sel);
        var first = sel;
        return Ui.Col(
            Ui.List(docs, cols, d => { sel = d; lines.Text = d is null ? "" : $"Đang chọn {d.DocNo}: " + LinesOf(d); }, 260, d => d.Id == first?.Id, key: "fgdocs|" + type),
            lines,
            Ui.Row(
                Ui.BtnAsync("In PDF tiếng Việt", async () => { if (sel is null) throw new BusinessException("Chọn một phiếu trong danh sách."); await Pdf(sel, FgVoucherPdf.Vi); }),
                Ui.BtnAsync("In PDF tiếng Nga", async () => { if (sel is null) throw new BusinessException("Chọn một phiếu trong danh sách."); await Pdf(sel, FgVoucherPdf.Ru); }),
                type != "OUT" ? null : PackingButtons(orderId, () => sel, " (phiếu đã chọn)"),
                Ui.BtnAsync("Hủy phiếu đã chọn…", async () =>
            {
                if (sel is null) throw new BusinessException("Chọn một phiếu trong danh sách.");
                if (sel.Cancelled) throw new BusinessException($"Phiếu {sel.DocNo} đã hủy.");
                if (await Dialog.ReasonAndPin($"Hủy phiếu {sel.DocNo}", type == "IN" ? "Hàng của phiếu được trừ khỏi kho thành phẩm. Nhập lý do và PIN quản lý." : "Các thùng / kiện của phiếu trở lại tồn đóng gói. Nhập lý do và PIN quản lý.") is not string r) return;
                S.Cancel(sel.Id, r); App.Main.Status($"Đã hủy phiếu {sel.DocNo}.", "ok"); reload();
            }, danger: true)));
    }
}

/// <summary>Tiến độ đóng gói: mỗi đơn một khung – đã cấp NPL, đã nhập (đồng bộ), đã đóng thùng, đã xuất so với số bộ đơn; vấn đề cần xử lý.</summary>
public sealed class FgDashboardScreen : Screen
{
    public override string Title => "Tiến độ đóng gói";
    public override string Subtitle => Edition.IsLite ? "Mỗi đơn đang mở: số bộ đã nhập thành phẩm (đồng bộ), đã đóng thùng / kiện, đã xuất so với số bộ đơn. Đơn có vấn đề hiện trước."
        : "Mỗi đơn: số bộ đã cấp NPL, đã nhập thành phẩm (đồng bộ), đã đóng thùng / kiện, đã xuất so với số bộ đơn. Đơn có vấn đề hiện trước.";
    long? _cust;

    protected override Control Build()
    {
        var rows = Fg.S.Progress(_cust);
        var filters = Ui.Row(Ui.Label("Khách hàng"), Ui.Combo(Opts.Customers(false, "Tất cả"), _cust, 220, v => { _cust = v; Reload(); }));
        if (rows.Count == 0)
            return Edition.IsLite
                ? Ui.Col(filters, Ui.Empty("Chưa có đơn đang mở. Bắt đầu: Thiết lập › Khách hàng, Lưới size, Mã hàng, Chủng loại, Nơi xuất / Nơi nhận → Đơn hàng → Nhập thành phẩm.", "box",
                    Ui.Btn("Khai báo mã hàng", () => App.Main.Go("Mã hàng")), Ui.Btn("Lập đơn hàng", () => App.Main.Go("Đơn hàng"), primary: true)))
                : Ui.Col(filters, Ui.Empty("Chưa có đơn đang mở nào nhập thành phẩm. Khi kho NPL cấp NPL khâu Sản xuất (hoặc Cắt) cho nơi nhận, đơn sẽ hiện ở đây.", "box",
                Ui.Btn("Nhập thành phẩm", () => App.Main.Open("Nhập thành phẩm", new FgReceiptScreen()), primary: true)));
        var total = rows.Sum(r => r.Ordered);
        var summary = Fg.Stats(
            Fg.Stat("Đơn đang đóng gói", Ui.N(rows.Count)),
            Fg.Stat("Đơn cần xử lý", Ui.N(rows.Count(r => r.Severity == "bad")), rows.Any(r => r.Severity == "bad") ? Ui.Bad : null),
            Fg.Stat("Đã nhập (đồng bộ)", $"{Ui.N(rows.Sum(r => r.Received))} / {Ui.N(total)} bộ"),
            Fg.Stat("Đã đóng", $"{Ui.N(rows.Sum(r => r.Packed))} bộ · {Ui.N(rows.Sum(r => r.PacksPacked))} thùng/kiện"),
            Fg.Stat("Đã xuất", $"{Ui.N(rows.Sum(r => r.Shipped))} bộ"));
        return Ui.Col(filters, summary, Ui.Col(rows.Select(Card).ToArray()));
    }

    Control Card(FgProgress r)
    {
        var chip = r.Severity switch { "bad" => Ui.Chip("Cần xử lý", "bad"), "warn" => Ui.Chip("Lưu ý", "warn"), _ => Ui.Chip(r.Shipped >= r.Ordered ? "Đã xuất đủ" : "Đúng tiến độ", "ok") };
        var head = Ui.Row(Ui.Text($"{r.OrderNo} · {r.Product} · {r.Customer}", Ui.Navy, true), Ui.Text($"{Ui.N(r.Ordered)} bộ" + (r.Due is DateTime d ? $" · giao {Ui.D(d)}" : ""), Ui.Muted), chip);
        var bars = Ui.Col(
            Edition.IsLite ? null : Fg.Bar("Đã cấp NPL", r.Issued, r.Ordered, Brush.Parse("#8AA4C8")),
            Fg.Bar("Đã nhập (đồng bộ)", r.Received, r.Ordered, Ui.Accent),
            Fg.Bar("Đã đóng thùng", r.Packed, r.Ordered, Ui.TealDark, $"{Ui.N(r.PacksPacked)}/{Ui.N(r.PacksDeclared)} thùng đã đóng"),
            Fg.Bar("Đã xuất", r.Shipped, r.Ordered, Ui.Ok, r.PacksShipped > 0 ? $"{Ui.N(r.PacksShipped)} thùng/kiện" : null));
        var problems = r.Problems.Count == 0 ? null : Ui.Col(r.Problems.Select(p => (Control)new TextBlock
        {
            Text = "• " + p, TextWrapping = TextWrapping.Wrap, FontSize = 12.5,
            Foreground = p.StartsWith("Quá hạn") || (p.StartsWith("Sắp đến hạn") && r.Severity == "bad") ? Ui.Bad : Ui.Warn
        }).ToArray());
        var id = r.OrderId;
        var actions = Ui.Row(
            Ui.Btn("Chi tiết theo size", () => Detail(r)),
            Ui.Btn("Nhập thành phẩm", () => App.Main.Open("Nhập thành phẩm", new FgReceiptScreen(id))),
            Ui.Btn("Đóng thùng / kiện", () => App.Main.Open("Đóng thùng / kiện", new FgPackScreen(id))),
            Ui.Btn("Xuất thành phẩm", () => App.Main.Open("Xuất thành phẩm", new FgShipScreen(id))));
        return Ui.Card(null, head, bars, problems, actions);
    }

    static void Detail(FgProgress r)
    {
        var sizes = Fg.S.SizeStock(r.OrderId);
        var t = new ReportTable($"Tiến độ đóng gói {r.OrderNo}", Array.Empty<string>(),
            new[] { "Size", "Số bộ đơn", "Đã nhập (đồng bộ)", "Tồn đồng bộ", "Đã đóng", "Trong thùng / kiện", "Đã xuất", "Còn phải xuất" }.Concat(Edition.IsLite ? Array.Empty<string>() : new[] { "NPL đóng gói đã cấp (bộ)" }).Append("Ghi chú").ToArray(),
            sizes.Select(s => new object?[] { s.Size, s.OrderedSets, s.ReceivedSynced, s.Synced, s.PackedTotal, s.Packed, s.Shipped, Math.Max(0, s.OrderedSets - s.Shipped) }
                .Concat(Edition.IsLite ? Array.Empty<object?>() : new object?[] { s.PackagingSets }).Append(s.Limiting.Length > 0 ? "lệch – chờ " + s.Limiting : "").ToArray()).ToList());
        App.Main.ShowModal($"Đơn {r.OrderNo} · {r.Product}", "Số bộ theo size. Tồn đồng bộ = bộ ghép được từ hàng chưa đóng thùng.", Ui.Table(t));
    }
}

/// <summary>Nhập thành phẩm từ nơi nhận NPL: lưới chủng loại × size, không vượt số đã cấp.</summary>
public sealed class FgReceiptScreen : Screen
{
    public override string Title => "Nhập thành phẩm";
    public override string Subtitle => Edition.IsLite ? "Nhập theo nơi giao, chủng loại, size. Lũy kế cả đơn không vượt số lượng đơn của từng chủng loại × size; nhập vượt cần lý do + PIN quản lý. Phần còn thiếu hiện ở Tiến độ đóng gói."
        : "Nhập theo nơi xuất (nơi đã nhận NPL của đơn), chủng loại, size. Mỗi ô hiện số còn phải nộp theo NPL đã cấp; nộp vượt số đã cấp, hoặc nhập từ nơi chưa nhận NPL của đơn (nguồn khác: làm hộ, gia công), cần lý do + PIN quản lý.";
    long? _order, _place; string _no = "", _note = "";
    readonly Dictionary<(string, string), string> _q = new();

    public FgReceiptScreen(long? orderId = null) { _order = orderId; }

    protected override Control Build()
    {
        var (orderBox, oid) = Fg.OrderBox(_order, v => { _order = v; _place = null; _q.Clear(); Reload(); });
        _order = oid;
        if (_order is not long o) return Ui.Col(Ui.Banner("Không có đơn đang mở.", "warn"));
        var lite = Edition.IsLite;
        var sources = lite ? X.Q.Places(forFrom: true, activeOnly: true).Select(x => new FgSource(x.Id, x.Name, 0, 0)).Prepend(new FgSource(0, "(không ghi nơi giao)", 0, 0)).ToList() : Fg.S.Sources(o);
        var otherIds = new HashSet<long>();
        if (!lite && sources.Count > 0)
        {   // nơi chưa nhận NPL của đơn (làm hộ, gia công…): nhập được, cần quản lý duyệt
            var others = X.Q.Places(forFrom: false, activeOnly: true).Where(x => sources.All(sx => sx.PlaceId != x.Id)).ToList();
            foreach (var x in others) otherIds.Add(x.Id);
            sources = sources.Concat(others.Select(x => new FgSource(x.Id, x.Name, 0, 0))).ToList();
        }
        if (sources.Count == 0)
            return Ui.Col(Ui.Row(Ui.Label("Đơn hàng"), orderBox),
                Ui.Empty("Đơn chưa cấp NPL khâu Sản xuất (hoặc Cắt) cho nơi nhận nào – chưa có thành phẩm để nhập.", "box"));
        if (_place is null || sources.All(s => s.PlaceId != _place)) _place = lite ? sources.Skip(1).FirstOrDefault()?.PlaceId ?? 0 : (sources.FirstOrDefault(s => s.Remaining > 0) ?? sources[0]).PlaceId;
        var p = _place!.Value;
        long? placeArg = lite && p == 0 ? null : p;
        if (_no.Length == 0) _no = X.Q.NextNo("NTP");
        var placeBox = Ui.Combo(sources.Select(s => new Opt<long?>(lite ? s.Place : otherIds.Contains(s.PlaceId) ? $"{s.Place} (nguồn khác – cần duyệt)" : $"{s.Place} – còn {Ui.N(s.Remaining)} / {Ui.N(s.Issued)} chiếc", s.PlaceId)), _place, 320, v => { _place = v; if (!lite) _q.Clear(); Reload(); });
        var no = Ui.Input(140, "Số phiếu", _no); no.TextChanged += (_, _) => _no = no.Text ?? "";
        var note = Ui.Input(260, "Ghi chú (không bắt buộc)", _note); note.TextChanged += (_, _) => _note = note.Text ?? "";

        var otherSrc = !lite && otherIds.Contains(p);
        var cells = otherSrc
            ? Fg.S.OrderedPieces(o).Where(kv => kv.Value > 0).Select(kv => new FgReceiptCell(kv.Key.v, kv.Key.s, 0, 0)).ToList()   // nguồn khác: mọi ô của đơn
            : Fg.S.ReceiptCells(o, placeArg);
        // Chỉ chủng loại và size kho NPL đã cấp cho nơi này (đang hoạt động); trần = số đã cấp
        var vars = Fg.S.Variants(o).Where(v => cells.Any(c => c.Variant == v.Code && (c.Issued > 0 || otherSrc))).ToList();
        var sizes = Fg.S.Sizes(o).Select(s => s.Size).Where(z => cells.Any(c => c.Size == z && (c.Issued > 0 || otherSrc))).ToList();
        var vsz = Fg.S.VariantSizes(o);
        var grid = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        foreach (var _ in sizes) grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        void Put(Control c, int r, int col) { c.Margin = new Thickness(0, 3, 10, 3); while (grid.RowDefinitions.Count <= r) grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto)); Grid.SetRow(c, r); Grid.SetColumn(c, col); grid.Children.Add(c); }
        TextBlock H(string t) => new() { Text = t, Foreground = Ui.Muted, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        Put(H("Chủng loại \\ Size"), 0, 0);
        for (var j = 0; j < sizes.Count; j++) Put(H(sizes[j]), 0, j + 1);
        Put(H("Cộng (chiếc)"), 0, sizes.Count + 1);
        var totals = new List<TextBlock>();
        var grand = new TextBlock { FontWeight = FontWeight.Bold, Foreground = Ui.Navy };
        decimal V((string, string) k) => Num.TryDec(_q.GetValueOrDefault(k, ""), out var d) ? d : 0;
        // dòng "Tổng sản phẩm" theo size (như lưới cấp phát) – thấy ngay mỗi size nhập bao nhiêu chiếc
        TextBlock Tot() => new() { FontWeight = FontWeight.Bold, Foreground = Ui.Navy, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        var sizeTotals = sizes.Select(_ => Tot()).ToList(); var allTotal = Tot();
        void Sum()
        {
            for (var i = 0; i < vars.Count; i++) totals[i].Text = Ui.N(sizes.Sum(z => V((vars[i].Code, z))));
            for (var j = 0; j < sizes.Count; j++) sizeTotals[j].Text = Ui.N(vars.Sum(v => V((v.Code, sizes[j]))));
            allTotal.Text = Ui.N(_q.Keys.Sum(V));
            grand.Text = $"Tổng nhập: {Ui.N(_q.Keys.Sum(V))} chiếc";
        }
        for (var i = 0; i < vars.Count; i++)
        {
            var v = vars[i];
            Put(new TextBlock { Text = $"{v.Code} – {v.Name}", VerticalAlignment = VerticalAlignment.Center, Foreground = Ui.Ink }, i + 1, 0);
            for (var j = 0; j < sizes.Count; j++)
            {
                var c = cells.FirstOrDefault(x => x.Variant == v.Code && x.Size == sizes[j]);
                var k = (v.Code, sizes[j]);
                if (c is null || (c.Issued == 0 && !otherSrc)) { Put(new TextBlock { Text = "–", Foreground = Ui.Muted, HorizontalAlignment = HorizontalAlignment.Center }, i + 1, j + 1); continue; }
                var tb = Ui.Input(84, "0", _q.GetValueOrDefault(k, "")); tb.HorizontalContentAlignment = HorizontalAlignment.Right;
                var hint = new TextBlock { FontSize = 11.5 };
                void Hint()
                {
                    var over = V(k) > c.Remaining;
                    hint.Text = otherSrc ? "nguồn khác" : over ? (lite ? $"vượt đơn! còn {Ui.N(Math.Max(0, c.Remaining))}" : $"vượt! còn {Ui.N(c.Remaining)}") : c.Remaining > 0 ? $"còn {Ui.N(c.Remaining)}/{Ui.N(c.Issued)}" : "đã đủ";
                    hint.Foreground = over ? Ui.Bad : c.Remaining > 0 ? Ui.Muted : Ui.Ok;
                }
                Hint();
                tb.TextChanged += (_, _) => { _q[k] = tb.Text ?? ""; Sum(); Hint(); };
                ToolTip.SetTip(tb, $"{v.Code} size {sizes[j]}" + (vsz.TryGetValue(k, out var s1) ? $" (size chủng loại {s1})" : "") + (lite ? $": đơn {Ui.N(c.Issued)}, đã nhập (cả đơn) {Ui.N(c.Received)}" : $": đã cấp {Ui.N(c.Issued)}, đã nhập {Ui.N(c.Received)}"));
                var head = vsz.TryGetValue(k, out var s2) ? new TextBlock { Text = $"({s2})", FontSize = 11, Foreground = Ui.Muted } : null;
                var cell = new StackPanel(); if (head is not null) cell.Children.Add(head); cell.Children.Add(tb); cell.Children.Add(hint);
                Put(cell, i + 1, j + 1);
            }
            var t = new TextBlock { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            totals.Add(t); Put(t, i + 1, sizes.Count + 1);
        }
        if (vars.Count > 1)
        {
            Put(new TextBlock { Text = "Tổng sản phẩm", FontWeight = FontWeight.SemiBold, Foreground = Ui.Navy, VerticalAlignment = VerticalAlignment.Center }, vars.Count + 1, 0);
            for (var j = 0; j < sizes.Count; j++) { sizeTotals[j].Margin = new Thickness(0, 0, 6, 0); Put(sizeTotals[j], vars.Count + 1, j + 1); }
            Put(allTotal, vars.Count + 1, sizes.Count + 1);
        }
        Sum();
        var left = cells.Sum(c => c.Remaining);
        var actions = Ui.ActionBar(grand,
                Ui.Btn("Điền đủ phần còn lại", () =>
                {
                    var rest = cells.Where(c => c.Remaining > 0).ToList();
                    foreach (var c in rest) _q[(c.Variant, c.Size)] = Ui.N(c.Remaining);
                    Reload();
                    App.Main.Status(rest.Count > 0 ? $"Đã điền phần còn lại: {Ui.N(rest.Sum(c => c.Remaining))} chiếc – kiểm tra rồi bấm Nhập kho."
                        : lite ? "Đơn đã nhập đủ số lượng đặt – không còn phần nào để điền." : "Nơi này đã nhập đủ số tương ứng NPL đã cấp – không còn phần nào để điền.", rest.Count > 0 ? "ok" : "muted");
                }),
                Ui.BtnAsync("Nhập kho", async () =>
                {
                    var lines = _q.Where(kv => !string.IsNullOrWhiteSpace(kv.Value)).Select(kv => new FgLineInput(kv.Key.Item1, kv.Key.Item2, Ui.Dec(kv.Value, $"số lượng {kv.Key.Item1} size {kv.Key.Item2}"))).ToList();
                    long rid;
                    try { rid = Fg.S.Receive(o, placeArg, lines, _no, _note); }
                    catch (FgOverOrderException ex)
                    {   // nhập vượt số lượng đơn (Lite) / vượt số NPL đã cấp, nguồn khác (bản đầy đủ) – quản lý duyệt
                        if (await Dialog.ReasonAndPin(lite ? "Nhập vượt số lượng đơn" : otherSrc ? "Nhập thành phẩm từ nguồn khác" : "Nhập vượt số NPL đã cấp", ex.Message + "\n\nVẫn nhập: nhập lý do và PIN quản lý.") is not string r) return;
                        rid = Fg.S.Receive(o, placeArg, lines, _no, _note, r);
                    }
                    var rno = _no;
                    _q.Clear(); _no = ""; _note = "";
                    if (!lite && !otherSrc && Fg.S.ReceiptCells(o, placeArg).All(c => c.Remaining <= 0)) _place = null;   // nơi này đã nộp đủ → chuyển sang nơi còn phải nộp
                    Reload();
                    App.Main.StatusAction($"Đã nhập thành phẩm phiếu {rno}.", ("In phiếu vừa nhập", () => Fg.Pdf(Fg.S.Docs(o, "IN").First(d => d.Id == rid), FgVoucherPdf.Vi)));
                }, primary: true));
        var form = Ui.Form($"Phiếu nhập thành phẩm · {_no}", "Đang lập", "muted", actions,
            Ui.Section("Thông tin phiếu",
            Ui.Row(Ui.Label("Đơn hàng", true), orderBox, Ui.Label(lite ? "Nơi giao" : "Nơi xuất (nơi đã nhận NPL)", true), placeBox, Ui.Label("Số phiếu", true), no, Ui.Label("Ghi chú"), note)),
            Ui.Section("Số lượng nhập theo chủng loại × size",
            left <= 0 ? Ui.Banner(lite ? "Đơn đã nhập đủ số lượng đặt (nhập thêm là vượt đơn: cần lý do + PIN quản lý)." : "Nơi này đã nhập đủ số thành phẩm tương ứng số NPL đã cấp.", "ok") : null,
            new ScrollViewer { Content = grid, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled }));
        return Ui.Col(form, Ui.Card("Phiếu nhập thành phẩm của đơn", Fg.DocList(o, "IN", Reload)));
    }
}

/// <summary>Đóng thùng / kiện: khai báo nhiều dòng (dãy số, size, số bộ), xác nhận đã đóng theo dòng – chặn đóng quá số đã khai và sai quy cách.</summary>
public sealed class FgPackScreen : Screen
{
    public override string Title => "Đóng thùng / kiện";
    public override string Subtitle => "Bảng theo size: tồn chưa đóng, bộ / thùng (nhớ theo mã hàng), số thùng đóng được, đánh số tự tiếp / dãy / cố định – một nút Đóng thùng (hoặc chỉ khai báo trước để in checklist cho tổ đóng gói). Thùng nhiều size quy cách riêng: Khai báo nâng cao. Thùng đã khai báo trước: xác nhận nhanh theo dãy.";
    long? _order; string _fixKind = FinishedGoodsService.Thung, _fixNums = "";
    readonly List<Fg.Row> _decl = new(), _conf = new();
    /// <summary>Trạng thái từng dòng của bảng đóng thùng theo size.</summary>
    sealed class PlanRow { public string PerPack = "", Count = "", Start = "", Fixed = ""; public FgNumbering Mode = FgNumbering.Auto; public bool CountTouched; }
    readonly Dictionary<string, PlanRow> _plan = new();
    long? _planFor; bool _packNow = true, _mix, _adv; string _mixCap = "", _planKind = FinishedGoodsService.Thung, _qFrom = "", _qTo = "";

    public FgPackScreen(long? orderId = null) { _order = orderId; }

    static readonly Opt<FgNumbering>[] Modes = { new("Tự đánh số tiếp", FgNumbering.Auto), new("Dãy: số bắt đầu", FgNumbering.Range), new("Số cố định", FgNumbering.Fixed) };

    /// <summary>
    /// Bảng đóng thùng theo size: tồn chưa đóng, bộ / thùng (nhớ theo mã hàng × size), đóng được, lẻ, số thùng lần này, cách đánh số;
    /// tùy chọn gom phần lẻ vào thùng ghép size; một nút "Đóng thùng" (khai báo + xác nhận đóng) hoặc chỉ khai báo trước.
    /// </summary>
    Control PlanCard(long o, Control orderBox)
    {
        var info = X.FgPlan.Sizes(o);
        if (_planFor != o) { _plan.Clear(); _planFor = o; }
        foreach (var z in info)
            if (!_plan.ContainsKey(z.Size))
            {
                var r = new PlanRow();
                if (z.Remembered is decimal pp) { r.PerPack = Ui.N(pp); var n = FgPlanSize.CanPack(z.Available(_packNow), pp); r.Count = n > 0 ? n.ToString() : ""; }
                _plan[z.Size] = r;
            }
        if (info.Count == 0) return Ui.Card("1. Đóng thùng theo size", Ui.Row(Ui.Label("Đơn hàng", true), orderBox),
            Ui.Banner(Edition.IsLite ? "Đơn chưa có số lượng ở size nào." : "Đơn chưa cấp NPL Sản xuất (hoặc Cắt) và chưa nhập thành phẩm ở size nào – chưa đóng thùng được.", "info"));

        static decimal D(string t) => Num.TryDec(t, out var d) ? d : 0;
        static int I(string t) => int.TryParse(t.Trim(), out var n) ? n : 0;
        List<FgPlanInput> Inputs() => info.Select(z => { var r = _plan[z.Size]; return new FgPlanInput(z.Size, D(r.PerPack), I(r.Count), r.Mode, I(r.Start) is var st && st > 0 ? st : null, r.Fixed); })
            .Where(i => i.Count > 0 || i.SetsPerPack > 0).ToList();
        FgPlan Compute() => X.FgPlan.Plan(o, _planKind, Inputs(), _packNow, _mix, D(_mixCap) is var cap && cap > 0 ? cap : null);

        var g = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        string[] heads = { "Size", "Số bộ đơn", "Đã khai báo", _packNow ? "Tồn chưa đóng" : "Còn khai báo được", "Bộ / thùng", "Đóng được", "Lẻ", "Thùng lần này", "Đánh số", "", "Số thùng" };
        foreach (var _ in heads) g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        void Put(Control c, int r, int col) { c.Margin = new Thickness(0, 3, 12, 3); c.VerticalAlignment = VerticalAlignment.Center; while (g.RowDefinitions.Count <= r) g.RowDefinitions.Add(new RowDefinition(GridLength.Auto)); Grid.SetRow(c, r); Grid.SetColumn(c, col); g.Children.Add(c); }
        for (var j = 0; j < heads.Length; j++) Put(new TextBlock { Text = heads[j], Foreground = Ui.Muted, FontWeight = FontWeight.SemiBold, FontSize = 12.5 }, 0, j);
        var can = new Dictionary<string, TextBlock>(); var left = new Dictionary<string, TextBlock>(); var nums = new Dictionary<string, TextBlock>(); var counts = new Dictionary<string, TextBox>();
        var ppBoxes = new Dictionary<string, TextBox>();
        var summary = new TextBlock { FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        var mixText = new TextBlock { Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap };
        void Recalc()
        {
            foreach (var z in info)
            {
                var r = _plan[z.Size]; var avail = z.Available(_packNow); var pp = D(r.PerPack); var n = FgPlanSize.CanPack(avail, pp);
                can[z.Size].Text = pp > 0 ? $"{n} thùng" : "–";
                left[z.Size].Text = pp > 0 ? Ui.N(avail - Math.Min(I(r.Count), n) * pp) + " bộ" : Ui.N(avail) + " bộ";
                if (!r.CountTouched && pp > 0 && counts[z.Size].Text != (n > 0 ? n.ToString() : "")) { r.Count = n > 0 ? n.ToString() : ""; counts[z.Size].Text = r.Count; }
            }
            var plan = Compute();
            foreach (var z in info) nums[z.Size].Text = plan.NumbersBySize.TryGetValue(z.Size, out var l) && l.Count > 0 ? FinishedGoodsService.Ranges(l) : "";
            var mixed = plan.Packs.Where(p => p.Mixed).ToList();
            mixText.Text = !_mix ? "" : mixed.Count == 0 ? "Không có phần lẻ để gom." : "Thùng ghép: " + string.Join(" · ", mixed.Select(p => $"số {p.No}: " + string.Join(" + ", p.Lines.Select(x => $"{x.Size} × {Ui.N(x.Sets)}"))));
            summary.Text = plan.Errors.Count > 0 ? "SAI: " + string.Join("; ", plan.Errors.Take(4)) : plan.Packs.Count == 0 ? "Nhập bộ / thùng và số thùng."
                : $"Sẽ {(_packNow ? "đóng" : "khai báo")} {plan.Packs.Count} {FinishedGoodsService.KindLabel(_planKind).ToLowerInvariant()} ({FinishedGoodsService.Ranges(plan.Packs.Select(p => p.No))}), {Ui.N(plan.Sets)} bộ";
            summary.Foreground = plan.Errors.Count > 0 ? Ui.Bad : Ui.Navy;
        }
        for (var i = 0; i < info.Count; i++)
        {
            var z = info[i]; var r = _plan[z.Size]; var ri = i + 1;
            Put(new TextBlock { Text = z.Size, FontWeight = FontWeight.SemiBold, Foreground = Ui.Ink }, ri, 0);
            Put(new TextBlock { Text = Ui.N(z.OrderedSets), Foreground = Ui.Ink, HorizontalAlignment = HorizontalAlignment.Right }, ri, 1);
            Put(new TextBlock { Text = Ui.N(z.DeclaredSets) + (z.Pending > 0 ? $" (chờ {Ui.N(z.Pending)})" : ""), Foreground = Ui.Muted }, ri, 2);
            var shown = _packNow ? z.Unpacked : z.Available(false);
            Put(new TextBlock { Text = Ui.N(shown) + (z.Available(_packNow) != shown ? $" (đóng được {Ui.N(z.Available(_packNow))})" : ""), Foreground = Ui.Ink, FontWeight = FontWeight.SemiBold }, ri, 3);
            var pp = Ui.Input(80, "bộ", r.PerPack); pp.HorizontalContentAlignment = HorizontalAlignment.Right; pp.Classes.Add("plan-pp"); pp.Tag = z.Size;
            pp.TextChanged += (_, _) => { r.PerPack = pp.Text ?? ""; Recalc(); }; Put(pp, ri, 4); ppBoxes[z.Size] = pp;
            can[z.Size] = new TextBlock { Foreground = Ui.Ink }; Put(can[z.Size], ri, 5);
            left[z.Size] = new TextBlock { Foreground = Ui.Muted }; Put(left[z.Size], ri, 6);
            var cn = Ui.Input(80, "0", r.Count); cn.HorizontalContentAlignment = HorizontalAlignment.Right; cn.Classes.Add("plan-count"); cn.Tag = z.Size; counts[z.Size] = cn;
            cn.TextChanged += (_, _) => { if (cn.Text != r.Count) { r.Count = cn.Text ?? ""; r.CountTouched = true; } Recalc(); }; Put(cn, ri, 7);
            var mcb = Ui.Combo(Modes, r.Mode, 160, v => { r.Mode = v; Reload(); }); mcb.Classes.Add("plan-mode"); mcb.Tag = z.Size; Put(mcb, ri, 8);
            if (r.Mode == FgNumbering.Range) { var st = Ui.Input(90, "số bắt đầu", r.Start); st.Classes.Add("plan-start"); st.TextChanged += (_, _) => { r.Start = st.Text ?? ""; Recalc(); }; Put(st, ri, 9); }
            else if (r.Mode == FgNumbering.Fixed) { var fx = Ui.Input(150, "vd. 3, 7, 12", r.Fixed); fx.TextChanged += (_, _) => { r.Fixed = fx.Text ?? ""; Recalc(); }; Put(fx, ri, 9); }
            nums[z.Size] = new TextBlock { Foreground = Ui.Navy, FontWeight = FontWeight.SemiBold, Tag = z.Size }; nums[z.Size].Classes.Add("plan-nums"); Put(nums[z.Size], ri, 10);
        }
        Recalc();
        // UX-18 (mục 76): cả đơn cùng quy cách thì gõ một lần cho mọi size (ô từng size vẫn sửa được)
        var allPp = Ui.Input(80, "bộ", info.Select(z => _plan[z.Size].PerPack).Distinct().Count() == 1 ? _plan[info[0].Size].PerPack : "");
        allPp.HorizontalContentAlignment = HorizontalAlignment.Right; allPp.Classes.Add("plan-pp-all");
        allPp.TextChanged += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(allPp.Text)) return;
            foreach (var z in info) { _plan[z.Size].PerPack = allPp.Text!; _plan[z.Size].CountTouched = false; if (ppBoxes[z.Size].Text != allPp.Text) ppBoxes[z.Size].Text = allPp.Text; }
            Recalc();
        };
        var allRow = info.Count < 2 ? null : Ui.Row(Ui.Label("Bộ / thùng cho mọi size"), allPp,
            Ui.Hint(info.Any(z => z.Remembered is not null) ? "Gợi ý theo lần đóng trước của mã hàng (hoặc thùng carton trong BOM đóng gói). Size nào khác quy cách thì sửa ở dòng đó." : "Gõ một lần cho cả đơn; size nào khác quy cách thì sửa ở dòng đó."));
        var mode = new WrapPanel();
        var grp = Ui.Group("pn");
        foreach (var (v, label) in new[] { (true, "Đóng ngay (khai báo + xác nhận đã đóng)"), (false, "Chỉ khai báo trước (chưa đóng, để in checklist đóng gói)") })
        {
            var rb = new RadioButton { Content = label, GroupName = grp, IsChecked = _packNow == v, Margin = new Thickness(0, 0, 16, 0) };
            rb.IsCheckedChanged += (_, _) => { if (rb.IsChecked == true && _packNow != v) { _packNow = v; foreach (var x in _plan.Values) x.CountTouched = false; Reload(); } };
            mode.Children.Add(rb);
        }
        var mix = new CheckBox { Content = "Gom phần lẻ vào thùng ghép size", IsChecked = _mix };
        mix.IsCheckedChanged += (_, _) => { _mix = mix.IsChecked == true; Reload(); };
        var cap = Ui.Input(80, "bộ / thùng", _mixCap); cap.TextChanged += (_, _) => { _mixCap = cap.Text ?? ""; Recalc(); };
        var actions = Ui.ActionBar(summary,
                Ui.Btn("Điền tất cả theo tồn", () =>
                {
                    var total = 0;
                    foreach (var z in info) { var r = _plan[z.Size]; var n = FgPlanSize.CanPack(z.Available(_packNow), D(r.PerPack)); r.Count = n > 0 ? n.ToString() : ""; r.CountTouched = true; total += Math.Max(0, n); }
                    Reload();
                    App.Main.Status(total > 0 ? $"Đã điền theo tồn: {total} thùng / kiện lần này." : "Không đủ tồn để đóng thêm thùng nào (hoặc chưa nhập số bộ / thùng).", total > 0 ? "ok" : "muted");
                }),
                Ui.Btn("Bỏ trống", () => { foreach (var r in _plan.Values) { r.Count = "0"; r.CountTouched = true; } Reload(); App.Main.Status("Đã bỏ trống số thùng lần này.", "muted"); }),
                Ui.BtnAsync(_packNow ? "Đóng thùng" : "Khai báo trước", async () =>
                {
                    var inputs = Inputs(); var plan = Compute(); int n;
                    try { n = X.FgPlan.Execute(o, plan, inputs, _packNow); }
                    catch (PackagingShortException ex)
                    {
                        if (await Dialog.ReasonAndPin("Thiếu NPL đóng gói", ex.Message + "\n\nVẫn đóng: nhập lý do và PIN quản lý.") is not string why) return;
                        n = X.FgPlan.Execute(o, plan, inputs, _packNow, why);
                    }
                    App.Main.Status($"Đã {(_packNow ? "đóng" : "khai báo")} {n} {FinishedGoodsService.KindLabel(_planKind).ToLowerInvariant()}: {FinishedGoodsService.Ranges(plan.Packs.Select(p => p.No))}.", "ok");
                    _plan.Clear(); Reload();
                }, primary: true));
        return Ui.Form("1. Đóng thùng theo size", _packNow ? "Đóng ngay" : "Khai báo trước", _packNow ? "ok" : "muted", actions,
            Ui.Section("Đơn hàng & cách đóng",
            Ui.Row(Ui.Label("Đơn hàng", true), orderBox, Ui.Label("Loại"), Ui.Combo(Fg.Kinds(), _planKind, 120, v => { _planKind = v ?? FinishedGoodsService.Thung; Reload(); })),
            mode),
            Ui.Section("Bảng đóng theo size",
            allRow,
            new ScrollViewer { Content = g, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled },
            Ui.Row(mix, _mix ? Ui.Label("Sức chứa thùng ghép") : null, _mix ? cap : null, _mix ? Ui.Hint("bỏ trống = bộ / thùng lớn nhất") : null),
            _mix ? mixText : null,
            Ui.Hint("Bộ / thùng được nhớ theo mã hàng × size cho đơn sau. \"Tự đánh số tiếp\" nối tiếp chuỗi của dòng size phía trên (dòng đầu: sau số lớn nhất đã có), bỏ qua số đã dùng. Chọn \"Dãy\" ở dòng nào để bắt đầu chuỗi mới từ số đó (số kết thúc tự tính) – các dòng tự đánh bên dưới đánh tiếp theo; \"Số cố định\" để nhập danh sách.")));
    }

    protected override Control Build()
    {
        var (orderBox, oid) = Fg.OrderBox(_order, v => { _order = v; _decl.Clear(); _conf.Clear(); Reload(); });
        _order = oid;
        if (_order is not long o) return Ui.Col(Ui.Banner("Không có đơn đang mở.", "warn"));
        var sizes = Fg.S.SizeStock(o);
        var active = Fg.S.ActiveSizes(o);
        var packs = Fg.S.Packs(o);
        var counts = Fg.S.PackCounts(o);

        // 1. Khai báo
        var declared = packs.SelectMany(p => p.Lines).GroupBy(l => l.Size).ToDictionary(g => g.Key, g => g.Sum(l => l.Sets));
        var cmp = string.Join(" · ", sizes.Where(s => active.Contains(s.Size) || declared.ContainsKey(s.Size)).Select(s => $"{s.Size}: {Ui.N(declared.GetValueOrDefault(s.Size))}/{Ui.N(s.OrderedSets)}"));
        var over = sizes.Where(s => declared.GetValueOrDefault(s.Size) > s.OrderedSets).ToList();
        var declPreview = new TextBlock { Foreground = Ui.Navy, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        void DeclPreview()
        {
            try
            {
                var rows = Fg.PackRows(_decl);
                if (rows.Count == 0) { declPreview.Text = ""; return; }
                var n = rows.GroupBy(r => r.Kind).Select(g => (g.Key, g.SelectMany(r => FinishedGoodsService.ParseNumbers(r.Numbers)).Distinct().Count()));
                var sets = rows.GroupBy(r => r.Size).Select(g => $"{g.Key}: {Ui.N(g.Sum(r => FinishedGoodsService.ParseNumbers(r.Numbers).Count * (r.Sets ?? 0)))}");
                declPreview.Text = "Sẽ khai báo " + string.Join(", ", n.Select(x => $"{x.Item2} {FinishedGoodsService.KindLabel(x.Key).ToLowerInvariant()}")) + " · bộ theo size: " + string.Join(" · ", sets);
                declPreview.Foreground = Ui.Navy;
            }
            catch (BusinessException ex) { declPreview.Text = ex.Message; declPreview.Foreground = Ui.Bad; }
        }
        var declRows = Fg.Rows(_decl, active, "Số bộ / thùng", DeclPreview, Reload);
        DeclPreview();
        var declare = new Expander { Header = "Khai báo nâng cao: dòng tự do (thùng nhiều size quy cách riêng, dãy số bất kỳ)", HorizontalAlignment = HorizontalAlignment.Stretch, IsExpanded = _adv || _decl.Any(r => r.Nums.Length > 0), Content = Ui.Col(
            active.Count == 0 ? Ui.Banner(Edition.IsLite ? "Đơn chưa có số lượng ở size nào – chưa khai báo thùng được." : "Đơn chưa cấp NPL Sản xuất (hoặc Cắt) và chưa nhập thành phẩm ở size nào – chưa khai báo thùng được.", "info") : null,
            active.Count == 0 ? null : declRows,
            declPreview,
            active.Count == 0 ? null : Ui.Row(Ui.Btn("Khai báo", () => Ui.Try(() =>
            {
                var n = Fg.S.DeclareRows(o, Fg.PackRows(_decl));
                App.Main.Status($"Đã khai báo {n} thùng / kiện.", "ok"); _decl.Clear(); Reload();
            }), primary: true)),
            Ui.Text("Đã khai báo / số bộ đơn theo size: " + (cmp.Length > 0 ? cmp : "chưa có"), over.Count > 0 ? Ui.Warn : Ui.Muted),
            over.Count > 0 ? Ui.Banner("Khai báo vượt số bộ đơn ở size " + string.Join(", ", over.Select(s => s.Size)) + " – kiểm tra lại quy cách.", "warn") : null) };

        // 2. Xác nhận đóng
        var status = counts.Count == 0 ? (Control)Ui.Hint("Chưa khai báo thùng / kiện.") : Ui.Col(counts.Select(cn =>
            (Control)Ui.Banner(cn.Text + (cn.Pending.Count == 0 ? " – đã đóng hết số đã khai báo, khai báo thêm nếu còn hàng." : ""), cn.Pending.Count == 0 ? "warn" : "info")).ToArray());
        var stockSizes = sizes.Where(s => active.Contains(s.Size)).ToList();
        var stockLine = stockSizes.Count == 0 ? null : "Tồn đồng bộ (bộ): " + string.Join(" · ", sizes.Where(s => active.Contains(s.Size)).Select(s => $"{s.Size}: {Ui.N(s.Synced)}" + (s.Limiting.Length > 0 ? $" (chờ {s.Limiting})" : "")));
        var pkgShort = sizes.Where(s => active.Contains(s.Size) && s.PackagingSets is decimal pk && pk < s.OrderedSets).ToList();
        var confPreview = new TextBlock { FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        void ConfPreview()
        {
            try
            {
                var rows = Fg.PackRows(_conf);
                if (rows.Count == 0) { confPreview.Text = ""; return; }
                var byKey = packs.ToDictionary(p => (p.Kind, p.No));
                var issues = new List<string>(); var ok = 0;
                foreach (var r in rows)
                    foreach (var n in FinishedGoodsService.ParseNumbers(r.Numbers))
                    {
                        if (!byKey.TryGetValue((r.Kind, n), out var p)) { issues.Add($"{FinishedGoodsService.KindLabel(r.Kind)} {n} chưa khai báo"); continue; }
                        if (p.PackedAt is not null) { issues.Add($"{p.KindLabel} {n} đã đóng"); continue; }
                        var l = p.Lines.FirstOrDefault(x => x.Size == r.Size);
                        if (l is null) issues.Add($"{p.KindLabel} {n} khai báo {p.SizesText}, không có size {r.Size}");
                        else if (r.Sets is decimal q && q != l.Sets) issues.Add($"{p.KindLabel} {n} size {r.Size} khai báo {Ui.N(l.Sets)} bộ, xác nhận {Ui.N(q)}");
                        else ok++;
                    }
                confPreview.Text = issues.Count == 0 ? $"Khớp khai báo: {ok} dòng thùng / kiện." : "SAI: " + string.Join("; ", issues.Take(6)) + (issues.Count > 6 ? $" … ({issues.Count} lỗi)" : "");
                confPreview.Foreground = issues.Count == 0 ? Ui.Ok : Ui.Bad;
            }
            catch (BusinessException ex) { confPreview.Text = ex.Message; confPreview.Foreground = Ui.Bad; }
        }
        var confRows = Fg.Rows(_conf, packs.SelectMany(p => p.Lines).Select(l => l.Size).Distinct().OrderBy(z => sizes.FindIndex(s => s.Size == z)).ToList(),
            "Số bộ (đối chiếu)", ConfPreview, Reload, "vd. 1-12 hoặc 1,4,9");
        ConfPreview();
        var fp = X.FgPlan.FirstPending(o, _planKind);
        if (_qFrom.Length == 0 && fp is { } f0) { _qFrom = f0.from.ToString(); _qTo = f0.to.ToString(); }
        var qf = Ui.Input(80, "từ số", _qFrom); qf.TextChanged += (_, _) => _qFrom = qf.Text ?? "";
        var qt = Ui.Input(80, "đến số", _qTo); qt.TextChanged += (_, _) => _qTo = qt.Text ?? "";
        var quick = fp is null ? null : Ui.Row(Ui.Label($"Xác nhận nhanh ({FinishedGoodsService.KindLabel(_planKind).ToLowerInvariant()} đang chờ)"), qf, qt,
            Ui.BtnAsync("Xác nhận đã đóng dãy này", async () =>
            {
                var range = _qTo.Trim().Length == 0 ? _qFrom.Trim() : $"{_qFrom.Trim()}-{_qTo.Trim()}";
                int n;
                try { n = Fg.S.ConfirmPacked(o, _planKind, range); }
                catch (PackagingShortException ex)
                {
                    if (await Dialog.ReasonAndPin("Thiếu NPL đóng gói", ex.Message + "\n\nVẫn đóng: nhập lý do và PIN quản lý.") is not string r) return;
                    n = Fg.S.ConfirmPacked(o, _planKind, range, r);
                }
                App.Main.Status($"Đã xác nhận đóng {n} {FinishedGoodsService.KindLabel(_planKind).ToLowerInvariant()} số {range}.", "ok");
                _qFrom = _qTo = ""; Reload();
            }, primary: true));
        var confirmBtn = packs.Count == 0 ? null : Ui.BtnAsync("Xác nhận đã đóng", async () =>
            {
                var rows = Fg.PackRows(_conf);
                int n;
                try { n = Fg.S.ConfirmRows(o, rows); }
                catch (PackagingShortException ex)
                {
                    if (await Dialog.ReasonAndPin("Thiếu NPL đóng gói", ex.Message + "\n\nVẫn đóng: nhập lý do và PIN quản lý.") is not string r) return;
                    n = Fg.S.ConfirmRows(o, rows, r);
                }
                var left = Fg.S.PackCounts(o);
                App.Main.Status($"Đã xác nhận đóng {n} thùng / kiện. " + string.Join(" · ", left.Select(c => $"{FinishedGoodsService.KindLabel(c.Kind)}: đã đóng {c.Packed.Count}/{c.Declared.Count}, còn {c.Pending.Count}")), "ok");
                _conf.Clear(); Reload();
            }, primary: true);
        var confirm = Ui.Form("2. Xác nhận đã đóng (thùng / kiện đã khai báo trước)", null, "", packs.Count == 0 ? null : Ui.ActionBar(confPreview, confirmBtn),
            status,
            quick,
            stockLine is null ? null : Ui.Text(stockLine, Ui.Ink),
            pkgShort.Count > 0 ? Ui.Hint("NPL đóng gói đã cấp (bộ): " + string.Join(" · ", pkgShort.Select(s => $"{s.Size}: {Ui.N(s.PackagingSets ?? 0)}/{Ui.N(s.OrderedSets)}"))) : null,
            packs.Count == 0 ? null : Ui.Hint("Mỗi dòng: số thùng đã đóng + size thực tế trong thùng (số bộ để đối chiếu, bỏ trống thì chỉ kiểm size). Thùng nhiều size: mỗi size một dòng cùng số thùng."),
            packs.Count == 0 ? null : confRows);

        // Sửa nhầm
        var fk = Ui.Combo(Fg.Kinds(), _fixKind, 120, v => _fixKind = v ?? FinishedGoodsService.Thung);
        var fn = Ui.Input(180, "số cần sửa, vd. 5-6", _fixNums); fn.TextChanged += (_, _) => _fixNums = fn.Text ?? "";
        var fix = Ui.Card("Sửa nhầm",
            Ui.Row(Ui.Label("Loại"), fk, Ui.Label("Số"), fn,
                Ui.BtnAsync("Bỏ xác nhận đóng…", async () =>
                {
                    if (await Dialog.ReasonAndPin("Bỏ xác nhận đóng", $"{FinishedGoodsService.KindLabel(_fixKind)} số {_fixNums}: bộ trở lại tồn đồng bộ. Nhập lý do và PIN quản lý.") is not string r) return;
                    var n = Fg.S.UndoPacked(o, _fixKind, _fixNums, r); App.Main.Status($"Đã bỏ xác nhận {n} số.", "ok"); _fixNums = ""; Reload();
                }),
                Ui.BtnAsync("Xóa khai báo", async () =>
                {
                    if (!await Dialog.Confirm("Xóa khai báo", $"Xóa khai báo {FinishedGoodsService.KindLabel(_fixKind).ToLowerInvariant()} số {_fixNums}? (chỉ xóa được số chưa đóng)")) return;
                    var n = Fg.S.DeletePacks(o, _fixKind, _fixNums); App.Main.Status($"Đã xóa {n} số.", "ok"); _fixNums = ""; Reload();
                }, danger: true)));

        var list = Ui.Card("Danh sách thùng / kiện", packs.Count == 0 ? Ui.Hint("Chưa khai báo thùng / kiện cho đơn này.") : Ui.Table(Fg.S.PackList(o)),
            packs.Any(p => p.PackedAt is not null) ? Ui.Col(Fg.PackingButtons(o), Ui.Hint("Packing list in mọi thùng / kiện đã đóng của đơn (kể cả đã xuất), gom dãy số cùng quy cách, cột số bộ theo size.")) : null);
        declare.PropertyChanged += (_, e) => { if (e.Property == Expander.IsExpandedProperty) _adv = declare.IsExpanded; };
        return Ui.Col(PlanCard(o, orderBox), Ui.Card(null, declare), confirm, ChecklistCard(o), list, fix);
    }

    bool _ckAll;
    /// <summary>Checklist cho bộ phận đóng gói (tem in theo mẫu khách hàng – không in từ phần mềm): mỗi thùng một dòng, cột tích đã đóng / đã dán tem.</summary>
    Control ChecklistCard(long o)
    {
        var cl = X.Fg.PackChecklist(o, !_ckAll);
        var all = new CheckBox { Content = "Gồm cả thùng / kiện đã đóng, đã xuất", IsChecked = _ckAll };
        all.IsCheckedChanged += (_, _) => { _ckAll = all.IsChecked == true; Reload(); };
        return Ui.Card("Checklist đóng gói (giao bộ phận đóng gói)",
            Ui.Hint("Khai báo thùng trước (\"Chỉ khai báo trước\"), rồi in checklist cho tổ đóng gói: mỗi thùng / kiện ghi size × số bộ, số chiếc từng chủng loại, cột tích Đã đóng và Đã dán tem KH. Tem in theo mẫu của khách hàng."),
            Ui.Row(all, new TextBlock { Text = $"{cl.Rows.Count} thùng / kiện", Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center }),
            cl.Rows.Count == 0 ? Ui.Hint(_ckAll ? "Đơn chưa khai báo thùng / kiện nào." : "Không có thùng / kiện đã khai báo mà chưa đóng.") :
            Ui.Row(Ui.BtnAsync("In checklist (PDF)", () => Ui.Export(cl, true), primary: true), Ui.BtnAsync("Xuất checklist Excel", () => Ui.Export(cl, false))));
    }
}

/// <summary>Xuất thành phẩm cho khách hàng theo dòng: mỗi dòng một size và dãy số thùng / kiện đã đóng; xuất lẻ là ngoại lệ (lý do + PIN).</summary>
public sealed class FgShipScreen : Screen
{
    public override string Title => "Xuất thành phẩm";
    public override string Subtitle => "Nơi nhận là khách hàng của đơn. Gõ số thùng / kiện dạng 1-120 hoặc 1,4,9,11,99 (không cần chọn size; chọn size để đối chiếu nếu muốn). Xuất lẻ bộ chưa đóng thùng cần lý do và PIN. In phiếu PDF tiếng Việt / tiếng Nga.";
    long? _order; string _no = "", _note = ""; bool _loose;
    long? _dlv;   // đợt giao: null = tự động (đợt sớm nhất còn thiếu), 0 = đợt phần còn lại, khác = id đợt
    readonly List<Fg.Row> _rows = new();
    readonly Dictionary<string, string> _looseQ = new();

    public FgShipScreen(long? orderId = null) { _order = orderId; }

    /// <summary>Chọn đợt giao của phiếu xuất: mặc định tự trừ đợt sớm nhất còn thiếu; đơn không có lịch giao thì không hiện.</summary>
    internal static Control? DeliveryBox(long orderId, long? current, Action<long?> changed)
    {
        if (!App.X.Dlv.HasSchedule(orderId)) return null;
        var st = App.X.Dlv.Status(orderId);
        var next = App.X.Dlv.NextOpen(orderId);
        var opts = new List<Opt<long?>> { new("Tự động – " + (next is null ? "đã giao đủ mọi đợt" : $"{next.Plan.Label}, còn {Ui.N(next.Left)} bộ"), null) };
        opts.AddRange(st.Select(s => new Opt<long?>($"{s.Plan.Label} – còn {Ui.N(s.Left)} / {Ui.N(s.Plan.Total)} bộ", DeliveryService.ChoiceId(s.Plan))));
        var cb = Ui.Combo(opts, current, 420, changed); cb.Classes.Add("dlv-pick");
        return Ui.Row(Ui.Label("Đợt giao"), cb,
            Ui.Hint("Tự động: trừ vào đợt sớm nhất còn thiếu, phần vượt chuyển sang đợt kế tiếp. Chọn đợt khi khách nhận sớm / muộn theo đợt khác."));
    }

    internal static string PacksOf(FgDocRow d)
    {
        var packs = Fg.S.Packs(d.OrderId).Where(p => p.OutDocNo == d.DocNo).ToList();
        return packs.Count == 0 ? "" : " · " + string.Join("; ", packs.GroupBy(p => p.Kind).Select(g => $"{FinishedGoodsService.KindLabel(g.Key)} {FinishedGoodsService.Ranges(g.Select(p => p.No))}"));
    }

    protected override Control Build()
    {
        var (orderBox, oid) = Fg.OrderBox(_order, v => { _order = v; _dlv = null; _rows.Clear(); _looseQ.Clear(); Reload(); });
        _order = oid;
        if (_order is not long o) return Ui.Col(Ui.Banner("Không có đơn đang mở.", "warn"));
        if (_no.Length == 0) _no = X.Q.NextNo("XTP");
        var dlvBox = DeliveryBox(o, _dlv, v => { _dlv = v; Reload(); });
        var packs = Fg.S.Packs(o);
        var ready = packs.Where(p => p.Status == "Đã đóng").ToList();
        var sizes = Fg.S.SizeStock(o);
        var readySizes = ready.SelectMany(p => p.Lines).Select(l => l.Size).Distinct().OrderBy(z => sizes.FindIndex(s => s.Size == z)).ToList();
        var no = Ui.Input(140, "Số phiếu", _no); no.TextChanged += (_, _) => _no = no.Text ?? "";
        var note = Ui.Input(260, "Ghi chú (không bắt buộc)", _note); note.TextChanged += (_, _) => _note = note.Text ?? "";
        var ct = Contacts.OfCustomer(X.C, Fg.S.CustomerOf(o));
        var customer = new StackPanel { MinWidth = 220, VerticalAlignment = VerticalAlignment.Center, Children = {
            new TextBlock { Text = Fg.S.CustomerName(o), FontWeight = FontWeight.SemiBold, Foreground = Ui.Navy },
            new TextBlock { Text = ct.address is null && ct.phone is null ? "chưa có địa chỉ, điện thoại – khai báo ở Thiết lập › Khách hàng" : Contacts.Text(ct.address, ct.phone),
                FontSize = 12, Foreground = ct.address is null || ct.phone is null ? Ui.Warn : Ui.Muted, TextWrapping = TextWrapping.Wrap, MaxWidth = 360 } } };
        var preview = new TextBlock { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold, MaxWidth = 620 };
        List<FgShipRow> Rows() => _rows.Where(r => !string.IsNullOrWhiteSpace(r.Nums)).Select(r => new FgShipRow(r.Kind, r.Size ?? "", r.Nums)).ToList();
        void Preview()
        {
            try
            {
                var sel = Fg.S.ResolveShipRows(o, Rows());
                if (sel.Count == 0) { preview.Text = "Chưa chọn thùng / kiện."; preview.Foreground = Ui.Muted; return; }
                var bySize = sel.SelectMany(p => p.Lines).GroupBy(l => l.Size).Select(g => new FgSizeSets(g.Key, g.Sum(l => l.Sets)));
                var bad = sel.Where(p => p.Status != "Đã đóng").ToList();
                preview.Text = $"{sel.Count(p => p.Kind == FinishedGoodsService.Thung)} thùng, {sel.Count(p => p.Kind == FinishedGoodsService.Kien)} kiện · {Ui.N(sel.Sum(p => p.Sets))} bộ ({Fg.SetsText(bySize)})"
                    + (bad.Count > 0 ? " · KHÔNG XUẤT ĐƯỢC: " + string.Join("; ", bad.GroupBy(p => (p.Kind, p.Status)).Select(g => $"{FinishedGoodsService.KindLabel(g.Key.Kind)} {FinishedGoodsService.Ranges(g.Select(p => p.No))} {g.Key.Status.ToLowerInvariant()}")) : "");
                preview.Foreground = bad.Count > 0 ? Ui.Bad : Ui.Navy;
            }
            catch (BusinessException ex) { preview.Text = ex.Message; preview.Foreground = Ui.Bad; }
        }
        var rowsUi = Fg.Rows(_rows, readySizes, null, Preview, Reload, "vd. 1-120 hoặc 1,4,9,11,99", anySize: true);
        Preview();
        var readyText = ready.Count == 0 ? "Chưa có thùng / kiện đã đóng chờ xuất."
            : "Đã đóng, chờ xuất: " + string.Join(" · ", ready.GroupBy(p => (p.Kind, Size: p.Lines.Count == 1 ? p.Lines[0].Size : "nhiều size"))
                .Select(g => $"{FinishedGoodsService.KindLabel(g.Key.Kind)} {g.Key.Size}: {FinishedGoodsService.Ranges(g.Select(p => p.No))} ({Ui.N(g.Sum(p => p.Sets))} bộ)"));

        Control? looseBox = null;
        if (_loose)
        {
            var w = new WrapPanel();
            foreach (var s in sizes.Where(s => s.Synced > 0 || _looseQ.ContainsKey(s.Size)))
            {
                var tb = Ui.Input(70, "0", _looseQ.GetValueOrDefault(s.Size, "")); tb.HorizontalContentAlignment = HorizontalAlignment.Right;
                var z = s.Size; tb.TextChanged += (_, _) => _looseQ[z] = tb.Text ?? "";
                w.Children.Add(new StackPanel { Margin = new Thickness(0, 0, 10, 6), Children = { new TextBlock { Text = s.Size, Foreground = Ui.Muted, FontSize = 12.5 }, tb,
                    new TextBlock { Text = $"tồn {Ui.N(s.Synced)}", FontSize = 11.5, Foreground = Ui.Muted } } });
            }
            looseBox = Ui.Col(Ui.Banner("Xuất lẻ bộ chưa đóng thùng (ngoại lệ): khi bấm Xuất kho sẽ hỏi lý do và PIN quản lý.", "warn"),
                w.Children.Count == 0 ? Ui.Hint("Không có tồn đồng bộ để xuất lẻ.") : w);
        }

        var actions = Ui.ActionBar(preview,
                Ui.BtnAsync("Xuất kho", async () =>
                {
                    var rows = Rows();
                    var loose = _loose ? _looseQ.Where(kv => !string.IsNullOrWhiteSpace(kv.Value)).Select(kv => new FgSizeSets(kv.Key, Ui.Dec(kv.Value, "số bộ size " + kv.Key))).Where(x => x.Sets != 0).ToList() : new();
                    Fg.S.ResolveShipRows(o, rows);   // kiểm tra trước khi hỏi PIN
                    string? reason = null;
                    if (loose.Count > 0 && (reason = await Dialog.ReasonAndPin("Xuất lẻ bộ chưa đóng thùng", $"Xuất lẻ {Fg.SetsText(loose)} bộ. Nhập lý do (vd. hàng mẫu) và PIN quản lý.")) is null) return;
                    var docNo = _no;
                    var sid = Fg.S.ShipRows(o, docNo, rows, loose, reason, _note, deliveryId: _dlv);
                    _rows.Clear(); _no = _note = ""; _looseQ.Clear(); _loose = false; _dlv = null; Reload();
                    FgDocRow Doc() => Fg.S.Docs(o, "OUT").First(d => d.Id == sid);
                    App.Main.StatusAction($"Đã xuất thành phẩm phiếu {docNo} cho {Fg.S.CustomerName(o)}.",
                        ("In phiếu (tiếng Việt)", () => Fg.Pdf(Doc(), FgVoucherPdf.Vi)), ("In phiếu (tiếng Nga)", () => Fg.Pdf(Doc(), FgVoucherPdf.Ru)),
                        ("Packing list", () => Fg.Packing(o, FgVoucherPdf.Vi, Doc())));
                }, primary: true),
                Ui.Btn(_loose ? "Bỏ xuất lẻ" : "Xuất lẻ bộ chưa đóng thùng…", () => { _loose = !_loose; _looseQ.Clear(); Reload(); }));
        var form = Ui.Form($"Phiếu xuất thành phẩm · {_no}", "Đang lập", "muted", actions,
            Ui.Section("Thông tin phiếu",
            Ui.Row(Ui.Label("Đơn hàng", true), orderBox, Ui.Label("Nơi nhận (khách hàng)"), customer, Ui.Label("Số phiếu", true), no, Ui.Label("Ghi chú"), note),
            dlvBox),
            Ui.Section("Thùng / kiện xuất",
            Ui.Hint(readyText),
            ready.Count == 0 ? null : rowsUi,
            looseBox));
        return Ui.Col(form, Ui.Card("Phiếu xuất thành phẩm của đơn", Fg.DocList(o, "OUT", Reload)));
    }
}
/// <summary>Tồn thành phẩm: theo chủng loại, đồng bộ, đóng gói (thùng / kiện).</summary>
public sealed class FgStockScreen : Screen
{
    public override string Title => "Tồn thành phẩm";
    public override string Subtitle => "Ba góc nhìn: theo chủng loại × size (chiếc chưa đóng thùng), tồn đồng bộ (bộ ghép được theo size), tồn đóng gói (thùng / kiện trong kho, số thứ tự, số bộ theo size).";
    long? _order; string _view = "sync";

    protected override Control Build()
    {
        var orders = Fg.S.ActiveOrders();
        var opts = new List<Opt<long?>> { new("Tất cả đơn", null) }.Concat(orders.Select(o => new Opt<long?>($"{o.No} – {o.ProductCode} ({o.CustomerCode})", o.Id))).ToList();
        if (_order is long id && orders.All(o => o.Id != id)) _order = null;
        var seg = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var (k, t) in new[] { ("variant", "Theo chủng loại"), ("sync", "Đồng bộ"), ("pack", "Đóng gói") })
        {
            var b = Ui.Btn(t, () => { _view = k; Reload(); }, primary: _view == k); b.Classes.Add("view-toggle");
            seg.Children.Add(b);
        }
        var head = Ui.Row(Ui.Label("Đơn hàng"), Ui.Combo(opts, _order, 380, v => { _order = v; Reload(); }), seg);
        if (orders.Count == 0) return Ui.Col(head, Ui.Empty("Chưa có thành phẩm nhập kho.", "box"));
        var table = _view switch { "variant" => Fg.S.StockByVariant(_order), "pack" => Fg.S.StockPacked(_order), _ => Fg.S.StockSynced(_order) };
        return Ui.Col(head, Ui.Card(table.Title, Fg.InfoLine(table), table.Rows.Count == 0 ? Ui.Hint("Không có dòng tồn.") : Ui.Table(table),
            _view == "pack" && _order is long oid ? Ui.Col(Ui.H3("Từng thùng / kiện"), Ui.Table(Fg.S.PackList(oid))) : null));
    }
}

/// <summary>Báo cáo kho thành phẩm: nhập – xuất theo kỳ, tổng hợp theo đơn, giao hàng theo khách; packing list PDF.</summary>
public sealed class FgReportScreen : Screen
{
    public override string Title => "Báo cáo thành phẩm";
    public override string Subtitle => "Nhập – xuất thành phẩm theo khoảng ngày (nhập theo chiếc, xuất theo bộ), tổng hợp theo đơn, giao hàng theo khách: đã giao / còn lại so với đơn và các đợt giao. Không tính phiếu đã hủy.";
    DateTime? _from = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1), _to = DateTime.Today;
    long? _cust, _order; string _view = "move", _type = "";

    public static readonly (string Id, string Label)[] Views = { ("move", "Nhập – xuất theo kỳ"), ("sum", "Tổng hợp theo đơn"), ("ship", "Giao hàng theo khách") };

    protected override Control Build()
    {
        var f = Ui.DateBox(_from); f.SelectedDateChanged += (_, _) => { if (f.SelectedDate?.Date != _from?.Date) { _from = f.SelectedDate?.Date; Reload(); } };
        var t = Ui.DateBox(_to); t.SelectedDateChanged += (_, _) => { if (t.SelectedDate?.Date != _to?.Date) { _to = t.SelectedDate?.Date; Reload(); } };
        var orders = X.Q.Orders(_cust).Select(o => new Opt<long?>($"{o.No} – {o.ProductCode} ({o.CustomerCode}){(o.Status == "OPEN" ? "" : " · đã đóng")}", o.Id)).Prepend(new Opt<long?>("Tất cả đơn", null)).ToList();
        if (_order is long oid && orders.All(o => o.Value != oid)) _order = null;
        var seg = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var (k, label) in Views) { var vb = Ui.Btn(label, () => { _view = k; Reload(); }, primary: _view == k); vb.Classes.Add("view-toggle"); seg.Children.Add(vb); }
        var filters = Ui.Row(Ui.Label("Từ ngày"), f, Ui.Label("Đến ngày"), t,
            Ui.Label("Khách hàng"), Ui.Combo(Opts.Customers(false, "Tất cả"), _cust, 240, v => { _cust = v; Reload(); }),
            Ui.Label("Đơn hàng"), Ui.Combo(orders, _order, 300, v => { _order = v; Reload(); }),
            _view != "move" ? null : Ui.Label("Loại phiếu"),
            _view != "move" ? null : Ui.Combo(new[] { new Opt<string>("Nhập và xuất", ""), new("Chỉ nhập", "IN"), new("Chỉ xuất", "OUT") }, _type, 160, v => { _type = v ?? ""; Reload(); }));
        var table = _view switch
        {
            "sum" => X.FgRep.Summary(_from, _to, _cust, _order),
            "ship" => X.FgRep.Deliveries(_from, _to, _cust, _order),
            _ => X.FgRep.Movements(_from, _to, _cust, _order, _type.Length == 0 ? null : _type)
        };
        return Ui.Col(seg, filters,
            Ui.Card(table.Title, Fg.InfoLine(table), Ui.Col(table.Filters.Select(x => (Control)Ui.Hint(x)).ToArray()),
                table.Rows.Count == 0 ? Ui.Hint("Không có dữ liệu trong phạm vi đã chọn.") : Ui.Table(table)),
            _order is long o2 ? Ui.Card("Packing list của đơn", Fg.PackingButtons(o2),
                Ui.Hint("Mọi thùng / kiện đã đóng của đơn (kể cả đã xuất). Packing list của từng lần giao: Xuất thành phẩm › chọn phiếu › Packing list (phiếu đã chọn).")) : null);
    }
}
