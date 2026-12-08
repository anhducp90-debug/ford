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
        var id = current is long c && opts.Any(o => o.Value == c) ? current : opts.FirstOrDefault()?.Value;
        return (Ui.Combo(opts, id, 380, v => changed(v)), id);
    }

    public static string SetsText(IEnumerable<FgSizeSets> l) => string.Join(" · ", l.Where(x => x.Sets != 0).Select(x => $"{x.Size}: {Ui.N(x.Sets)}"));

    /// <summary>Thanh tiến độ: nhãn, phần đã đạt / tổng, màu.</summary>
    public static Control Bar(string label, decimal value, decimal total, IBrush color, string? note = null)
    {
        var pct = total <= 0 ? 0 : Math.Min(1m, Math.Max(0m, value / total));
        var track = new Grid { Height = 10, MinWidth = 160 };
        track.ColumnDefinitions.Add(new ColumnDefinition((double)Math.Max(pct, 0.0001m), GridUnitType.Star));
        track.ColumnDefinitions.Add(new ColumnDefinition((double)Math.Max(1 - pct, 0.0001m), GridUnitType.Star));
        track.Children.Add(new Border { Background = Ui.Surface2, CornerRadius = new CornerRadius(5), [Grid.ColumnSpanProperty] = 2 });
        if (pct > 0) track.Children.Add(new Border { Background = color, CornerRadius = new CornerRadius(5) });
        var g = new Grid { Margin = new Thickness(0, 3) };
        g.ColumnDefinitions.Add(new ColumnDefinition(150, GridUnitType.Pixel));
        g.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
        g.ColumnDefinitions.Add(new ColumnDefinition(230, GridUnitType.Pixel));
        g.Children.Add(new TextBlock { Text = label, Foreground = Ui.Muted, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center });
        track.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(track, 1); g.Children.Add(track);
        var t = new TextBlock { Text = $"{Ui.N(value)} / {Ui.N(total)} bộ · {Ui.N(Math.Round(pct * 100, 0))}%" + (note is null ? "" : " · " + note),
            FontSize = 12.5, Foreground = Ui.Ink, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        ToolTip.SetTip(t, t.Text);
        Grid.SetColumn(t, 2); g.Children.Add(t);
        return g;
    }

    public static Control Stat(string label, string value, IBrush? fg = null) => new Border
    {
        Background = Ui.Surface2, CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 6), Margin = new Thickness(0, 0, 8, 8),
        Child = new StackPanel { Children = { new TextBlock { Text = label, FontSize = 11.5, Foreground = Ui.Muted },
            new TextBlock { Text = value, FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = fg ?? Ui.Ink } } }
    };

    public static WrapPanel Stats(params Control[] s) { var p = new WrapPanel { Orientation = Orientation.Horizontal }; foreach (var x in s) p.Children.Add(x); return p; }

    /// <summary>Danh sách phiếu kho thành phẩm của đơn, có nút hủy (lý do + PIN).</summary>
    public static Control DocList(long orderId, string type, Action reload)
    {
        var docs = S.Docs(orderId, type);
        if (docs.Count == 0) return Ui.Hint(type == "IN" ? "Chưa có phiếu nhập thành phẩm cho đơn này." : "Chưa có phiếu xuất thành phẩm cho đơn này.");
        FgDocRow? sel = null;
        var cols = type == "IN"
            ? new (string, Func<FgDocRow, string>, bool)[] { ("Số phiếu", d => d.DocNo, false), ("Ngày", d => Ui.DT(d.CreatedAt), false), ("Nơi xuất", d => d.Place, false),
                ("Số chiếc", d => Ui.N(d.Qty), true), ("Trạng thái", d => d.Cancelled ? "Đã hủy" : "Đã xác nhận", false), ("Ghi chú / lý do hủy", d => d.CancelReason ?? d.Note ?? "", false) }
            : new (string, Func<FgDocRow, string>, bool)[] { ("Số phiếu", d => d.DocNo, false), ("Ngày", d => Ui.DT(d.CreatedAt), false), ("Số thùng / kiện", d => Ui.N(d.Packs), true),
                ("Bộ xuất lẻ", d => d.Qty == 0 ? "" : Ui.N(d.Qty), true), ("Trạng thái", d => d.Cancelled ? "Đã hủy" : "Đã xác nhận", false),
                ("Lý do / ghi chú", d => d.CancelReason ?? d.Reason ?? d.Note ?? "", false) };
        var lines = new TextBlock { Foreground = Ui.Muted, FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
        return Ui.Col(
            Ui.List(docs, cols, d =>
            {
                sel = d;
                lines.Text = d is null ? "" : string.Join(" · ", S.DocLines(d.Id).Select(l => l.Variant == IssueScopes.SetObject ? $"bộ {l.Size}: {Ui.N(l.Qty)}" : $"{l.Variant} {l.Size}: {Ui.N(l.Qty)}"))
                    + (type == "OUT" && d is not null ? FgShipScreen.PacksOf(d) : "");
            }, 260, key: "fgdocs|" + type),
            lines,
            Ui.Row(Ui.BtnAsync("Hủy phiếu đã chọn…", async () =>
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
    public override string Subtitle => "Mỗi đơn: số bộ đã cấp NPL, đã nhập thành phẩm (đồng bộ), đã đóng thùng / kiện, đã xuất so với số bộ đơn. Đơn có vấn đề hiện trước.";
    long? _cust;

    protected override Control Build()
    {
        var rows = Fg.S.Progress(_cust);
        var filters = Ui.Row(Ui.Label("Khách hàng"), Ui.Combo(Opts.Customers(false, "Tất cả"), _cust, 220, v => { _cust = v; Reload(); }));
        if (rows.Count == 0)
            return Ui.Col(filters, Ui.Banner("Chưa có đơn đang mở nào nhập thành phẩm. Khi kho NPL cấp NPL khâu Sản xuất (hoặc Cắt) cho nơi nhận, đơn sẽ hiện ở đây.", "info"),
                Ui.Row(Ui.Btn("Nhập thành phẩm", () => App.Main.Open("Nhập thành phẩm", new FgReceiptScreen()), primary: true)));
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
            Fg.Bar("Đã cấp NPL", r.Issued, r.Ordered, Ui.Cyan),
            Fg.Bar("Đã nhập (đồng bộ)", r.Received, r.Ordered, Ui.Accent),
            Fg.Bar("Đã đóng thùng", r.Packed, r.Ordered, Ui.TealDark, $"{Ui.N(r.PacksPacked)}/{Ui.N(r.PacksDeclared)} số"),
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
            new[] { "Size", "Số bộ đơn", "Đã nhập (đồng bộ)", "Tồn đồng bộ", "Đã đóng", "Trong thùng / kiện", "Đã xuất", "Còn phải xuất", "NPL đóng gói đã cấp (bộ)", "Ghi chú" },
            sizes.Select(s => new object?[] { s.Size, s.OrderedSets, s.ReceivedSynced, s.Synced, s.PackedTotal, s.Packed, s.Shipped, Math.Max(0, s.OrderedSets - s.Shipped),
                s.PackagingSets, s.Limiting.Length > 0 ? "lệch – chờ " + s.Limiting : "" }).ToList());
        App.Main.ShowModal($"Đơn {r.OrderNo} · {r.Product}", "Số bộ theo size. Tồn đồng bộ = bộ ghép được từ hàng chưa đóng thùng.", Ui.Table(t));
    }
}

/// <summary>Nhập thành phẩm từ nơi nhận NPL: lưới chủng loại × size, không vượt số đã cấp.</summary>
public sealed class FgReceiptScreen : Screen
{
    public override string Title => "Nhập thành phẩm";
    public override string Subtitle => "Nhập theo nơi xuất (nơi đã nhận NPL của đơn), chủng loại, size. Số nhập phải khớp số kho NPL đã cấp cho nơi đó: không được vượt; phần còn thiếu hiện ở Tiến độ đóng gói.";
    long? _order, _place; string _no = "", _note = "";
    readonly Dictionary<(string, string), string> _q = new();

    public FgReceiptScreen(long? orderId = null) { _order = orderId; }

    protected override Control Build()
    {
        var (orderBox, oid) = Fg.OrderBox(_order, v => { _order = v; _place = null; _q.Clear(); Reload(); });
        _order = oid;
        if (_order is not long o) return Ui.Col(Ui.Banner("Không có đơn đang mở.", "warn"));
        var sources = Fg.S.Sources(o);
        if (sources.Count == 0)
            return Ui.Col(Ui.Row(Ui.Label("Đơn hàng"), orderBox),
                Ui.Banner("Đơn chưa cấp NPL khâu Sản xuất (hoặc Cắt) cho nơi nhận nào – chưa có thành phẩm để nhập.", "info"));
        if (_place is null || sources.All(s => s.PlaceId != _place)) _place = (sources.FirstOrDefault(s => s.Remaining > 0) ?? sources[0]).PlaceId;
        var p = _place!.Value;
        if (_no.Length == 0) _no = X.Q.NextNo("NTP");
        var placeBox = Ui.Combo(sources.Select(s => new Opt<long?>($"{s.Place} – còn {Ui.N(s.Remaining)} / {Ui.N(s.Issued)} chiếc", s.PlaceId)), _place, 320, v => { _place = v; _q.Clear(); Reload(); });
        var no = Ui.Input(140, "Số phiếu", _no); no.TextChanged += (_, _) => _no = no.Text ?? "";
        var note = Ui.Input(260, "Ghi chú (không bắt buộc)", _note); note.TextChanged += (_, _) => _note = note.Text ?? "";

        var cells = Fg.S.ReceiptCells(o, p);
        var vars = Fg.S.Variants(o).Where(v => cells.Any(c => c.Variant == v.Code)).ToList();
        var sizes = Fg.S.Sizes(o).Select(s => s.Size).Where(z => cells.Any(c => c.Size == z)).ToList();
        var vsz = Fg.S.VariantSizes(o);
        var grid = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        foreach (var _ in sizes) grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        void Put(Control c, int r, int col) { c.Margin = new Thickness(0, 3, 10, 3); while (grid.RowDefinitions.Count <= r) grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto)); Grid.SetRow(c, r); Grid.SetColumn(c, col); grid.Children.Add(c); }
        TextBlock H(string t) => new() { Text = t, Foreground = Ui.Muted, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        Put(H("Chủng loại \\ Size"), 0, 0);
        for (var j = 0; j < sizes.Count; j++) Put(H(sizes[j]), 0, j + 1);
        Put(H("Cộng"), 0, sizes.Count + 1);
        var totals = new List<TextBlock>();
        var grand = new TextBlock { FontWeight = FontWeight.Bold, Foreground = Ui.Navy };
        decimal V((string, string) k) => Num.TryDec(_q.GetValueOrDefault(k, ""), out var d) ? d : 0;
        void Sum() { for (var i = 0; i < vars.Count; i++) totals[i].Text = Ui.N(sizes.Sum(z => V((vars[i].Code, z)))); grand.Text = $"Tổng nhập: {Ui.N(_q.Keys.Sum(V))} chiếc"; }
        for (var i = 0; i < vars.Count; i++)
        {
            var v = vars[i];
            Put(new TextBlock { Text = $"{v.Code} – {v.Name}", VerticalAlignment = VerticalAlignment.Center, Foreground = Ui.Ink }, i + 1, 0);
            for (var j = 0; j < sizes.Count; j++)
            {
                var c = cells.FirstOrDefault(x => x.Variant == v.Code && x.Size == sizes[j]);
                var k = (v.Code, sizes[j]);
                if (c is null || c.Issued == 0) { Put(new TextBlock { Text = "–", Foreground = Ui.Muted, HorizontalAlignment = HorizontalAlignment.Center }, i + 1, j + 1); continue; }
                var tb = Ui.Input(84, "0", _q.GetValueOrDefault(k, "")); tb.HorizontalContentAlignment = HorizontalAlignment.Right;
                tb.TextChanged += (_, _) => { _q[k] = tb.Text ?? ""; Sum(); };
                ToolTip.SetTip(tb, $"{v.Code} size {sizes[j]}" + (vsz.TryGetValue(k, out var s1) ? $" (size chủng loại {s1})" : "") + $": đã cấp {Ui.N(c.Issued)}, đã nhập {Ui.N(c.Received)}");
                var hint = new TextBlock { Text = c.Remaining > 0 ? $"còn {Ui.N(c.Remaining)}/{Ui.N(c.Issued)}" : "đã đủ", FontSize = 11.5, Foreground = c.Remaining > 0 ? Ui.Muted : Ui.Ok };
                var head = vsz.TryGetValue(k, out var s2) ? new TextBlock { Text = $"({s2})", FontSize = 11, Foreground = Ui.Muted } : null;
                var cell = new StackPanel(); if (head is not null) cell.Children.Add(head); cell.Children.Add(tb); cell.Children.Add(hint);
                Put(cell, i + 1, j + 1);
            }
            var t = new TextBlock { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            totals.Add(t); Put(t, i + 1, sizes.Count + 1);
        }
        Sum();
        var left = cells.Sum(c => c.Remaining);
        var form = Ui.Card("Phiếu nhập thành phẩm",
            Ui.Row(Ui.Label("Đơn hàng", true), orderBox, Ui.Label("Nơi xuất (nơi đã nhận NPL)", true), placeBox, Ui.Label("Số phiếu", true), no, Ui.Label("Ghi chú"), note),
            left <= 0 ? Ui.Banner("Nơi này đã nhập đủ số thành phẩm tương ứng số NPL đã cấp.", "ok") : null,
            new ScrollViewer { Content = grid, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled },
            grand,
            Ui.Row(
                Ui.Btn("Điền đủ phần còn lại", () => { foreach (var c in cells.Where(c => c.Remaining > 0)) _q[(c.Variant, c.Size)] = Ui.N(c.Remaining); Reload(); }),
                Ui.Btn("Nhập kho", () => Ui.Try(() =>
                {
                    var lines = _q.Where(kv => !string.IsNullOrWhiteSpace(kv.Value)).Select(kv => new FgLineInput(kv.Key.Item1, kv.Key.Item2, Ui.Dec(kv.Value, $"số lượng {kv.Key.Item1} size {kv.Key.Item2}"))).ToList();
                    Fg.S.Receive(o, p, lines, _no, _note);
                    App.Main.Status($"Đã nhập thành phẩm phiếu {_no}.", "ok");
                    _q.Clear(); _no = ""; _note = ""; Reload();
                }), primary: true)));
        return Ui.Col(form, Ui.Card("Phiếu nhập thành phẩm của đơn", Fg.DocList(o, "IN", Reload)));
    }
}

/// <summary>Đóng thùng / kiện: khai báo dãy số + quy cách size, xác nhận đã đóng đúng số; danh sách từng thùng / kiện.</summary>
public sealed class FgPackScreen : Screen
{
    public override string Title => "Đóng thùng / kiện";
    public override string Subtitle => "Thùng và kiện có dãy số riêng. Khai báo trước dãy số và số bộ từng size của mỗi số, rồi xác nhận đã đóng đúng các số đó. Hàng lấy từ tồn đồng bộ; NPL đóng gói đã cấp không đủ thì cần lý do và PIN.";
    long? _order; string _kind = FinishedGoodsService.Thung, _nums = "", _confirm = "", _confirmKind = FinishedGoodsService.Thung;
    readonly Dictionary<string, string> _spec = new();

    public FgPackScreen(long? orderId = null) { _order = orderId; }

    static List<Opt<string>> Kinds() => new() { new("Thùng", FinishedGoodsService.Thung), new("Kiện", FinishedGoodsService.Kien) };

    protected override Control Build()
    {
        var (orderBox, oid) = Fg.OrderBox(_order, v => { _order = v; _spec.Clear(); Reload(); });
        _order = oid;
        if (_order is not long o) return Ui.Col(Ui.Banner("Không có đơn đang mở.", "warn"));
        var sizes = Fg.S.SizeStock(o);
        var packs = Fg.S.Packs(o);

        // Khai báo dãy số
        var kind = Ui.Combo(Kinds(), _kind, 120, v => _kind = v);
        var nums = Ui.Input(180, "vd. 1-20, 25", _nums); nums.TextChanged += (_, _) => _nums = nums.Text ?? "";
        var specRow = new WrapPanel();
        foreach (var s in sizes)
        {
            var tb = Ui.Input(70, "0", _spec.GetValueOrDefault(s.Size, "")); tb.HorizontalContentAlignment = HorizontalAlignment.Right;
            var z = s.Size; tb.TextChanged += (_, _) => _spec[z] = tb.Text ?? "";
            specRow.Children.Add(new StackPanel { Margin = new Thickness(0, 0, 10, 6), Children = { new TextBlock { Text = s.Size, Foreground = Ui.Muted, FontSize = 12.5 }, tb } });
        }
        var declared = packs.SelectMany(p => p.Lines).GroupBy(l => l.Size).ToDictionary(g => g.Key, g => g.Sum(l => l.Sets));
        var cmp = string.Join(" · ", sizes.Select(s => $"{s.Size}: {Ui.N(declared.GetValueOrDefault(s.Size))}/{Ui.N(s.OrderedSets)}"));
        var over = sizes.Where(s => declared.GetValueOrDefault(s.Size) > s.OrderedSets).ToList();
        var declare = Ui.Card("1. Khai báo dãy số thùng / kiện",
            Ui.Row(Ui.Label("Đơn hàng", true), orderBox, Ui.Label("Loại", true), kind, Ui.Label("Số thứ tự", true), nums),
            Ui.Hint("Số bộ từng size trong MỖI thùng / kiện của dãy (thùng một size: chỉ nhập size đó; thùng nhiều size: nhập mỗi size một số):"),
            specRow,
            Ui.Row(Ui.Btn("Khai báo", () => Ui.Try(() =>
                {
                    var spec = _spec.Where(kv => !string.IsNullOrWhiteSpace(kv.Value)).Select(kv => new FgSizeSets(kv.Key, Ui.Dec(kv.Value, "số bộ size " + kv.Key))).ToList();
                    var n = Fg.S.DeclarePacks(o, _kind, _nums, spec);
                    App.Main.Status($"Đã khai báo {n} {FinishedGoodsService.KindLabel(_kind).ToLowerInvariant()}.", "ok"); _nums = ""; Reload();
                }), primary: true),
                Ui.BtnAsync("Xóa khai báo các số này", async () =>
                {
                    if (!await Dialog.Confirm("Xóa khai báo", $"Xóa khai báo {FinishedGoodsService.KindLabel(_kind).ToLowerInvariant()} số {_nums}? (chỉ xóa được số chưa đóng)")) return;
                    var n = Fg.S.DeletePacks(o, _kind, _nums); App.Main.Status($"Đã xóa {n} số.", "ok"); _nums = ""; Reload();
                })),
            Ui.Text("Đã khai báo / số bộ đơn theo size: " + cmp, over.Count > 0 ? Ui.Warn : Ui.Muted),
            over.Count > 0 ? Ui.Banner("Khai báo vượt số bộ đơn ở size " + string.Join(", ", over.Select(s => s.Size)) + " – kiểm tra lại quy cách.", "warn") : null);

        // Xác nhận đóng
        var ck = Ui.Combo(Kinds(), _confirmKind, 120, v => _confirmKind = v);
        var cn = Ui.Input(180, "vd. 1-20", _confirm); cn.TextChanged += (_, _) => _confirm = cn.Text ?? "";
        var pending = packs.Where(p => p.PackedAt is null).GroupBy(p => p.Kind).Select(g => $"{FinishedGoodsService.KindLabel(g.Key)} chưa đóng: {FinishedGoodsService.Ranges(g.Select(p => p.No))}").ToList();
        var stockLine = "Tồn đồng bộ (bộ): " + string.Join(" · ", sizes.Select(s => $"{s.Size}: {Ui.N(s.Synced)}" + (s.Limiting.Length > 0 ? $" (chờ {s.Limiting})" : "")));
        var pkgShort = sizes.Where(s => s.PackagingSets is decimal pk && pk < s.OrderedSets).ToList();
        var confirm = Ui.Card("2. Xác nhận đã đóng",
            Ui.Text(stockLine, Ui.Ink),
            pkgShort.Count > 0 ? Ui.Hint("NPL đóng gói đã cấp (bộ): " + string.Join(" · ", pkgShort.Select(s => $"{s.Size}: {Ui.N(s.PackagingSets ?? 0)}/{Ui.N(s.OrderedSets)}"))) : null,
            pending.Count > 0 ? Ui.Hint(string.Join(" · ", pending)) : null,
            Ui.Row(Ui.Label("Loại", true), ck, Ui.Label("Số đã đóng", true), cn,
                Ui.BtnAsync("Xác nhận đã đóng", async () =>
                {
                    int n;
                    try { n = Fg.S.ConfirmPacked(o, _confirmKind, _confirm); }
                    catch (PackagingShortException ex)
                    {
                        if (await Dialog.ReasonAndPin("Thiếu NPL đóng gói", ex.Message + "\n\nVẫn đóng: nhập lý do và PIN quản lý.") is not string r) return;
                        n = Fg.S.ConfirmPacked(o, _confirmKind, _confirm, r);
                    }
                    App.Main.Status($"Đã xác nhận đóng {n} {FinishedGoodsService.KindLabel(_confirmKind).ToLowerInvariant()}.", "ok"); _confirm = ""; Reload();
                }, primary: true),
                Ui.BtnAsync("Bỏ xác nhận đóng…", async () =>
                {
                    if (await Dialog.ReasonAndPin("Bỏ xác nhận đóng", $"{FinishedGoodsService.KindLabel(_confirmKind)} số {_confirm}: bộ trở lại tồn đồng bộ. Nhập lý do và PIN quản lý.") is not string r) return;
                    var n = Fg.S.UndoPacked(o, _confirmKind, _confirm, r); App.Main.Status($"Đã bỏ xác nhận {n} số.", "ok"); _confirm = ""; Reload();
                })));

        var list = Ui.Card("Danh sách thùng / kiện",
            packs.Count == 0 ? Ui.Hint("Chưa khai báo thùng / kiện cho đơn này.") :
            Ui.Table(Fg.S.PackList(o)));
        return Ui.Col(declare, confirm, list);
    }
}

/// <summary>Xuất thành phẩm theo thùng / kiện đã đóng; xuất lẻ bộ chưa đóng là ngoại lệ (lý do + PIN).</summary>
public sealed class FgShipScreen : Screen
{
    public override string Title => "Xuất thành phẩm";
    public override string Subtitle => "Xuất cho khách hàng theo thùng / kiện đã đóng: gõ dãy số, hệ thống cộng số bộ theo size. Xuất lẻ bộ chưa đóng thùng (hàng mẫu, gửi gấp) cần lý do và PIN.";
    long? _order; string _thung = "", _kien = "", _no = "", _note = ""; bool _loose;
    readonly Dictionary<string, string> _looseQ = new();

    public FgShipScreen(long? orderId = null) { _order = orderId; }

    internal static string PacksOf(FgDocRow d)
    {
        var packs = Fg.S.Packs(d.OrderId).Where(p => p.OutDocNo == d.DocNo).ToList();
        return packs.Count == 0 ? "" : " · " + string.Join("; ", packs.GroupBy(p => p.Kind).Select(g => $"{FinishedGoodsService.KindLabel(g.Key)} {FinishedGoodsService.Ranges(g.Select(p => p.No))}"));
    }

    protected override Control Build()
    {
        var (orderBox, oid) = Fg.OrderBox(_order, v => { _order = v; _thung = _kien = ""; _looseQ.Clear(); Reload(); });
        _order = oid;
        if (_order is not long o) return Ui.Col(Ui.Banner("Không có đơn đang mở.", "warn"));
        if (_no.Length == 0) _no = X.Q.NextNo("XTP");
        var packs = Fg.S.Packs(o);
        var ready = packs.Where(p => p.Status == "Đã đóng").ToList();
        var no = Ui.Input(140, "Số phiếu", _no); no.TextChanged += (_, _) => _no = no.Text ?? "";
        var note = Ui.Input(260, "Ghi chú (không bắt buộc)", _note); note.TextChanged += (_, _) => _note = note.Text ?? "";
        var preview = new TextBlock { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold };
        List<FgPack> Selected()
        {
            var res = new List<FgPack>();
            foreach (var (kind, text) in new[] { (FinishedGoodsService.Thung, _thung), (FinishedGoodsService.Kien, _kien) })
            {
                if (string.IsNullOrWhiteSpace(text)) continue;
                var nums = FinishedGoodsService.ParseNumbers(text).ToHashSet();
                var found = packs.Where(p => p.Kind == kind && nums.Contains(p.No)).ToList();
                var miss = nums.Where(n => found.All(p => p.No != n)).ToList();
                if (miss.Count > 0) throw new BusinessException($"{FinishedGoodsService.KindLabel(kind)} số {FinishedGoodsService.Ranges(miss)} chưa khai báo.");
                res.AddRange(found);
            }
            return res;
        }
        void Preview()
        {
            try
            {
                var sel = Selected();
                if (sel.Count == 0) { preview.Text = "Chưa chọn thùng / kiện."; preview.Foreground = Ui.Muted; return; }
                var bySize = sel.SelectMany(p => p.Lines).GroupBy(l => l.Size).Select(g => new FgSizeSets(g.Key, g.Sum(l => l.Sets)));
                var bad = sel.Where(p => p.Status != "Đã đóng").ToList();
                preview.Text = $"{sel.Count(p => p.Kind == FinishedGoodsService.Thung)} thùng, {sel.Count(p => p.Kind == FinishedGoodsService.Kien)} kiện · {Ui.N(sel.Sum(p => p.Sets))} bộ ({Fg.SetsText(bySize)})"
                    + (bad.Count > 0 ? " · KHÔNG XUẤT ĐƯỢC: " + string.Join("; ", bad.Select(p => $"{p.KindLabel} {p.No} {p.Status.ToLowerInvariant()}")) : "");
                preview.Foreground = bad.Count > 0 ? Ui.Bad : Ui.Navy;
            }
            catch (BusinessException ex) { preview.Text = ex.Message; preview.Foreground = Ui.Bad; }
        }
        var th = Ui.Input(200, "vd. 1-20, 25", _thung); th.TextChanged += (_, _) => { _thung = th.Text ?? ""; Preview(); };
        var ki = Ui.Input(200, "vd. 1-3", _kien); ki.TextChanged += (_, _) => { _kien = ki.Text ?? ""; Preview(); };
        Preview();
        var readyText = ready.Count == 0 ? "Chưa có thùng / kiện đã đóng chờ xuất."
            : "Đã đóng, chờ xuất: " + string.Join(" · ", ready.GroupBy(p => p.Kind).Select(g => $"{FinishedGoodsService.KindLabel(g.Key)} {FinishedGoodsService.Ranges(g.Select(p => p.No))} ({Ui.N(g.Sum(p => p.Sets))} bộ)"));

        Control? looseBox = null;
        if (_loose)
        {
            var sizes = Fg.S.SizeStock(o);
            var w = new WrapPanel();
            foreach (var s in sizes)
            {
                var tb = Ui.Input(70, "0", _looseQ.GetValueOrDefault(s.Size, "")); tb.HorizontalContentAlignment = HorizontalAlignment.Right;
                var z = s.Size; tb.TextChanged += (_, _) => _looseQ[z] = tb.Text ?? "";
                w.Children.Add(new StackPanel { Margin = new Thickness(0, 0, 10, 6), Children = { new TextBlock { Text = s.Size, Foreground = Ui.Muted, FontSize = 12.5 }, tb,
                    new TextBlock { Text = $"tồn {Ui.N(s.Synced)}", FontSize = 11.5, Foreground = Ui.Muted } } });
            }
            looseBox = Ui.Col(Ui.Banner("Xuất lẻ bộ chưa đóng thùng (ngoại lệ): khi bấm Xuất kho sẽ hỏi lý do và PIN quản lý.", "warn"), w);
        }

        var form = Ui.Card("Phiếu xuất thành phẩm",
            Ui.Row(Ui.Label("Đơn hàng", true), orderBox, Ui.Label("Số phiếu", true), no, Ui.Label("Ghi chú"), note),
            Ui.Hint(readyText),
            Ui.Row(Ui.Label("Thùng số"), th, Ui.Label("Kiện số"), ki),
            preview,
            looseBox,
            Ui.Row(
                Ui.BtnAsync("Xuất kho", async () =>
                {
                    var sel = Selected();
                    var loose = _loose ? _looseQ.Where(kv => !string.IsNullOrWhiteSpace(kv.Value)).Select(kv => new FgSizeSets(kv.Key, Ui.Dec(kv.Value, "số bộ size " + kv.Key))).Where(x => x.Sets != 0).ToList() : new();
                    string? reason = null;
                    if (loose.Count > 0 && (reason = await Dialog.ReasonAndPin("Xuất lẻ bộ chưa đóng thùng", $"Xuất lẻ {Fg.SetsText(loose)} bộ. Nhập lý do (vd. hàng mẫu) và PIN quản lý.")) is null) return;
                    Fg.S.Ship(o, _no, sel.Select(p => p.Id), loose, reason, _note);
                    App.Main.Status($"Đã xuất thành phẩm phiếu {_no}.", "ok");
                    _thung = _kien = _no = _note = ""; _looseQ.Clear(); _loose = false; Reload();
                }, primary: true),
                Ui.Btn(_loose ? "Bỏ xuất lẻ" : "Xuất lẻ bộ chưa đóng thùng…", () => { _loose = !_loose; _looseQ.Clear(); Reload(); })));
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
            var b = Ui.Btn(t, () => { _view = k; Reload(); }, primary: _view == k);
            seg.Children.Add(b);
        }
        var head = Ui.Row(Ui.Label("Đơn hàng"), Ui.Combo(opts, _order, 380, v => { _order = v; Reload(); }), seg);
        if (orders.Count == 0) return Ui.Col(head, Ui.Banner("Chưa có thành phẩm nhập kho.", "info"));
        var table = _view switch { "variant" => Fg.S.StockByVariant(_order), "pack" => Fg.S.StockPacked(_order), _ => Fg.S.StockSynced(_order) };
        return Ui.Col(head, Ui.Card(table.Title, table.Rows.Count == 0 ? Ui.Hint("Không có dòng tồn.") : Ui.Table(table),
            _view == "pack" && _order is long oid ? Ui.Col(Ui.H3("Từng thùng / kiện"), Ui.Table(Fg.S.PackList(oid))) : null));
    }
}
