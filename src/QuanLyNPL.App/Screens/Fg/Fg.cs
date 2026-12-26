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
