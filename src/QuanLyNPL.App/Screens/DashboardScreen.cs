using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

/// <summary>
/// Tổng quan lấy ĐƠN HÀNG làm trung tâm – đúng các nỗi đau của xưởng: đơn thiếu NPL (mã nào, bao nhiêu), tồn hiện có may được tối đa bao nhiêu bộ,
/// size nào chưa cấp đủ, tổ nào dư / thiếu, hao hụt vượt định mức, cấp vượt đơn, đơn sắp / quá hạn giao, đơn sẵn sàng quyết toán.
/// Mỗi thẻ mở đúng màn xử lý. Tình hình kho chung (tồn, nhập – xuất, ngưỡng tồn) để ở phần dưới, thu gọn.
/// </summary>
public sealed class DashboardScreen : Screen
{
    public override string Title => "Tổng quan đơn hàng & NPL";
    public override string Subtitle => "Đơn nào đang thiếu NPL, may được tối đa bao nhiêu bộ, size nào chưa cấp đủ, tổ nào dư / thiếu, hao hụt vượt định mức và cấp vượt đơn – bấm vào thẻ để mở màn xử lý. Số liệu tính đúng như các màn chi tiết.";

    // Màu biểu đồ (đã kiểm tra tương phản và phân biệt cho người mù màu): Nhập / Xuất
    static readonly IBrush InBrush = Brush.Parse("#12A08F"), OutBrush = Brush.Parse("#3A6DB5");
    int _days = 30; bool _month; long? _cust; string? _group, _unit; long? _selOrder;
    static bool _whOpen;

    protected override Control Build()
    {
        var to = DateTime.Today;
        var from = _month ? new DateTime(to.Year, to.Month, 1).AddMonths(-11) : to.AddDays(-(_days - 1));
        var p = X.Pulse.Load(_cust, from, to);

        var period = Ui.Combo(new[] { new Opt<int>("7 ngày", 7), new Opt<int>("30 ngày", 30), new Opt<int>("90 ngày", 90), new Opt<int>("12 tháng", 365) }, _month ? 365 : _days, 130,
            v => { _month = v == 365; if (!_month) _days = v; Reload(); });
        var filters = Ui.Row(F("Khách hàng", Ui.Combo(Opts.Customers(false, "Tất cả"), _cust, 220, v => { _cust = v; Reload(); })),
            F("Kỳ (hao hụt, cấp vượt, nhập – xuất)", period), F(" ", Ui.Text($"{Ui.D(from)} – {Ui.D(to)} · {p.OpenOrders} đơn đang mở", Ui.Muted)));

        if (p.OpenOrders == 0)
            return Ui.Col(filters, Ui.Banner("Chưa có đơn hàng đang mở. Lập đơn ở Đơn hàng sản xuất › Đơn hàng để theo dõi thiếu NPL, số bộ may được và cân đối tổ tại đây.", "info"),
                WarehouseSection(from, to));

        var shortCodes = p.ShortMaterials.Count;
        var kpi = new WrapPanel();
        kpi.Children.Add(Kpi("Đơn đang thiếu NPL", $"{p.OrdersShort} / {p.OpenOrders}", shortCodes == 0 ? "đủ NPL cho mọi đơn" : $"{shortCodes} mã NPL thiếu", p.OrdersShort > 0 ? "bad" : "ok", () => App.Main.Go("Kiểm tra đáp ứng")));
        kpi.Children.Add(Kpi("Đơn không đủ NPL may hết", Ui.N(p.OrdersCannotFinish), p.OrdersCannotFinish == 0 ? "đủ may hết mọi đơn" : $"hụt {Ui.N(p.SetsAtRisk)} bộ", p.OrdersCannotFinish > 0 ? "bad" : "ok", () => App.Main.Go("Số bộ tối đa sản xuất được")));
        kpi.Children.Add(Kpi("Tổ đang thiếu NPL", Ui.N(p.PlacesShort), p.PlacesShort == 0 ? "không tổ nào chờ NPL" : "chuyền chờ NPL – xuất bù", p.PlacesShort > 0 ? "bad" : "ok", () => App.Main.Go("Cân đối tổ")));
        kpi.Children.Add(Kpi("Tổ đang dư NPL", Ui.N(p.PlacesSurplus), p.PlacesSurplus == 0 ? "không có NPL dư ở tổ" : "thu hồi / chuyển đơn khác", p.PlacesSurplus > 0 ? "warn" : "ok", () => App.Main.Go("Cân đối tổ")));
        kpi.Children.Add(Kpi("Hao hụt vượt định mức", Ui.N(p.LossLines), p.LossLines == 0 ? "trong kỳ không có" : $"dòng NPL · {p.LossOrders} đơn", p.LossLines > 0 ? "warn" : "ok", () => App.Main.Go("Hao hụt vượt định mức")));
        kpi.Children.Add(Kpi("Cấp vượt số lượng đơn", Ui.N(p.OverIssues), "phiếu trong kỳ (có PIN)", p.OverIssues > 0 ? "warn" : "ok", () => App.Main.Go("Nhật ký thay đổi")));
        kpi.Children.Add(Kpi("Quá hạn / sắp hạn giao", $"{p.Overdue} / {p.DueSoonBehind}", $"chưa cấp đủ · {OrderPulseService.DueSoonDays} ngày tới", p.Overdue > 0 ? "bad" : p.DueSoonBehind > 0 ? "warn" : "ok", () => App.Main.Go("Tiến độ cấp phát theo size")));
        kpi.Children.Add(Kpi("Đơn sẵn sàng quyết toán", Ui.N(p.ReadyToSettle), "cấp đủ, tổ cân đối xong", p.ReadyToSettle > 0 ? "ok" : "info", () => App.Main.Go("Quyết toán & đóng đơn")));
        if (p.Incomplete > 0) kpi.Children.Add(Kpi("Đơn thiếu dữ liệu BOM", Ui.N(p.Incomplete), "chưa tính được nhu cầu NPL", "bad", () => App.Main.Go("BOM & định mức")));

        return Ui.Col(filters, kpi, OrdersCard(p), ShortCard(p), PlacesCard(p), WarehouseSection(from, to));
    }

    // ---------- Từng đơn đang mở, xếp theo mức rủi ro ----------
    Control OrdersCard(OrderPulse p)
    {
        string[] h = { "Đơn", "Trạng thái", "Số bộ đơn", "May được tối đa (bộ)", "Đã cấp %", "Thiếu NPL", "Tổ dư / thiếu", "Size chưa cấp đủ", "Hạn giao",
            "Mã hàng", "Khách hàng", "NPL giới hạn", "Số mã thiếu", "Hao hụt vượt", "Cấp vượt" };
        var rows = p.Orders.Select(o => new GridRow(new[] { o.No, o.Status, Ui.N(o.OrderedSets), o.MaxSets is decimal m ? Ui.N(m) : "", Ui.N(o.IssuedPct),
            o.ShortText, o.PlaceText, o.SizesText, o.Due is DateTime d ? Ui.D(d) : "", o.Product, o.Customer, o.Limiting, o.ShortMaterials == 0 ? "" : Ui.N(o.ShortMaterials),
            o.LossLines == 0 ? "" : $"{o.LossLines} dòng, tới {Ui.N(o.LossQtyMaxPct)}%", o.OverIssues == 0 ? "" : $"{o.OverIssues} phiếu" }, o)).ToList();
        _selOrder ??= p.Orders.FirstOrDefault()?.Id;
        var grid = new FilterGrid("dash|orders", h, rows, new HashSet<int> { 2, 3, 4, 12 }, 380,
            onSelect: t => { if (t is OrderPulseRow r && r.Id != _selOrder) { _selOrder = r.Id; Reload(); } }, isSelected: t => t is OrderPulseRow r && r.Id == _selOrder,
            export: rs => new ReportTable("Tình trạng đơn đang mở", new List<string>(), h, rs.Select(r => r.C.Cast<object?>().ToArray()).ToList()), alwaysToolbar: true,
            searchHint: "Tìm đơn, mã hàng, NPL thiếu…");
        var sel = p.Orders.FirstOrDefault(o => o.Id == _selOrder);
        var actions = sel is null ? null : Ui.Row(Ui.Text($"Đơn {sel.No}:", null, true),
            Ui.Btn("Kiểm tra đáp ứng", () => App.Main.Open("Kiểm tra đáp ứng", new CheckScreen(sel.Id))),
            sel.ShortMaterials > 0 ? Ui.Btn("Nhập phần thiếu", () => App.Main.Open("Phiếu nhập", new ReceiptScreen(shortForOrder: sel.Id))) : null,
            Ui.Btn("Số bộ tối đa", () => App.Main.Open("Số bộ tối đa sản xuất được", new ReportScreen("max") { OrderId = sel.Id })),
            Ui.Btn("Tiến độ theo size", () => App.Main.Open("Tiến độ cấp phát theo size", new ReportScreen("progress") { OrderId = sel.Id })),
            Ui.Btn("Cấp phát", () => App.Main.Open("Cấp phát cho tổ", new IssueScreen(sel.Id))),
            sel.PlacesShort + sel.PlacesSurplus > 0 ? Ui.Btn("Cân đối tổ", () => App.Main.Go("Cân đối tổ")) : null,
            Ui.Btn("Quyết toán", () => App.Main.Open("Quyết toán & đóng đơn", new SettleScreen(sel.Id)), primary: sel.Status == "Sẵn sàng quyết toán"));
        return Ui.Card("Tình trạng từng đơn đang mở (đơn rủi ro nhất ở trên)", grid.View, actions,
            Ui.Hint("May được tối đa = theo cơ cấu size của đơn, từ phần đã cấp + tồn khả dụng (như màn Số bộ tối đa). Thiếu NPL = như Kiểm tra đáp ứng. Tổ dư / thiếu = như Cân đối tổ."));
    }

    // ---------- NPL đang thiếu cho các đơn đang mở ----------
    static Control ShortCard(OrderPulse p)
    {
        if (p.ShortMaterials.Count == 0) return Ui.Card("NPL đang thiếu cho đơn đang mở", Ui.Banner("Tồn kho và phần đã cấp đủ cho mọi đơn đang mở.", "ok"));
        string[] h = { "Mã NPL", "Tên", "ĐVT", "Tồn thực tế", "Còn phải cấp (các đơn)", "Thiếu khi tính chung", "Thiếu theo từng đơn", "Đơn thiếu" };
        var rows = p.ShortMaterials.Select(m => new GridRow(new[] { m.Code, m.Name, m.Unit, Ui.N(m.OnHand), Ui.N(m.RemainingNeed), Ui.N(m.ShortCombined), Ui.N(m.ShortByOrders), m.Orders }, m));
        var grid = new FilterGrid("dash|short", h, rows, new HashSet<int> { 3, 4, 5, 6 }, 320,
            export: rs => new ReportTable("NPL đang thiếu cho đơn đang mở", new List<string>(), h, rs.Select(r => r.C.Cast<object?>().ToArray()).ToList()), alwaysToolbar: true);
        return Ui.Card($"NPL đang thiếu cho đơn đang mở – {p.ShortMaterials.Count} mã", grid.View,
            Ui.Hint("Thiếu khi tính chung = tổng phần còn phải cấp của mọi đơn đang mở − tồn thực tế: nhiều đơn dùng chung một mã thì từng đơn có thể \"đủ\" nhưng cộng lại vẫn thiếu. Nhập phần thiếu của từng đơn bằng nút ở bảng đơn phía trên."));
    }

    // ---------- Tổ / nơi nhận đang dư, thiếu ----------
    static Control PlacesCard(OrderPulse p)
    {
        if (p.Places.Count == 0) return Ui.Card("Tổ đang dư / thiếu NPL", Ui.Banner("Mọi tổ đã cân đối: không tổ nào dư hay thiếu NPL so với định mức × số bộ đã cấp.", "ok"));
        string[] h = { "Đơn", "Tổ / nơi nhận", "Tình trạng", "Số mã", "Chi tiết" };
        var rows = p.Places.Select(x => new GridRow(new[] { x.Order, x.Place, x.Short ? "Thiếu" : "Dư", Ui.N(x.Materials), x.Text }, x));
        var grid = new FilterGrid("dash|places", h, rows, new HashSet<int> { 3 }, 280);
        return Ui.Card($"Tổ đang dư / thiếu NPL – {p.PlacesShort} thiếu, {p.PlacesSurplus} dư", grid.View,
            Ui.Row(Ui.Btn("Mở Cân đối tổ (bù thiếu / trả dư một nút)", () => App.Main.Go("Cân đối tổ"), primary: p.PlacesShort > 0),
                Ui.Btn("Điều chuyển NPL dư sang đơn khác", () => App.Main.Go("Điều chuyển NPL dư"))));
    }

    // ---------- Tình hình kho chung (thu gọn) ----------
    Control WarehouseSection(DateTime from, DateTime to)
    {
        var ex = new Expander { Header = Ui.Text("Tình hình kho chung: tồn, nhập – xuất, ngưỡng tồn tối thiểu / tối đa", null, true), IsExpanded = _whOpen, HorizontalAlignment = HorizontalAlignment.Stretch };
        ex.PropertyChanged += (_, e) => { if (e.Property == Expander.IsExpandedProperty) { _whOpen = ex.IsExpanded; if (_whOpen && ex.Content is null) ex.Content = WarehouseBody(from, to); } };
        if (_whOpen) ex.Content = WarehouseBody(from, to);
        return ex;
    }

    Control WarehouseBody(DateTime from, DateTime to)
    {
        var d = X.Dash.Load(new DashFilter(from, to, _cust, _group, _unit, _month), X.Orders);
        _unit = d.Unit;
        var groups = X.Wh.Groups().Select(g => new Opt<string>(g, g)).ToList(); groups.Insert(0, new Opt<string>("Tất cả nhóm", ""));
        var filters = Ui.Row(F("Nhóm NPL", Ui.Combo(groups, _group ?? "", 170, v => { _group = v == "" ? null : v; Reload(); })),
            F("Đơn vị tính (biểu đồ)", Ui.Combo(d.Units.Select(u => new Opt<string>(u, u)).ToList(), d.Unit, 120, v => { _unit = v; Reload(); })));

        var kpi1 = new WrapPanel();
        kpi1.Children.Add(Kpi("Mã NPL đang dùng", Ui.N(d.Materials), $"{d.MaterialsInStock} mã còn tồn", "info", () => Rep("stock")));
        foreach (var u in d.StockByUnit.Take(3)) kpi1.Children.Add(Kpi($"Tổng tồn ({u.Unit})", Ui.N(u.Qty), $"{u.Codes} mã", "info", () => Rep("group")));
        kpi1.Children.Add(Kpi("Phiếu nhập / xuất trong kỳ", $"{d.ReceiptsInPeriod} / {d.IssuesInPeriod}", $"hôm nay {d.ReceiptsToday} / {d.IssuesToday}", "info", () => Rep("receipt")));
        kpi1.Children.Add(Kpi("Sắp hết / hết hàng", $"{d.Low} / {d.Out}", "khả dụng ≤ tồn tối thiểu", d.Low + d.Out > 0 ? "bad" : "ok", () => Rep("low")));
        kpi1.Children.Add(Kpi("Vượt tồn tối đa", Ui.N(d.Over), "tồn thực tế > tối đa", d.Over > 0 ? "warn" : "ok", () => Rep("over")));
        kpi1.Children.Add(Kpi("Chậm luân chuyển", Ui.N(d.Slow), "≥ 90 ngày chưa xuất", d.Slow > 0 ? "warn" : "ok", () => Rep("slow")));
        kpi1.Children.Add(Kpi("Phiếu nháp chờ xác nhận", Ui.N(d.DraftIn + d.DraftOut + d.DraftOther), $"nhập {d.DraftIn} · xuất {d.DraftOut} · khác {d.DraftOther}", d.DraftIn + d.DraftOut + d.DraftOther > 0 ? "warn" : "ok", () => App.Main.Go("Việc cần làm")));
        var hint = d.NoThreshold > 0 ? Ui.Hint($"{d.NoThreshold} mã chưa đặt tồn tối thiểu / tối đa nên chưa cảnh báo được – đặt ở Danh mục › Nguyên phụ liệu (Thông tin kho).") : null;

        var charts = new Grid { ColumnDefinitions = new ColumnDefinitions("*,16,*") };
        var left = Ui.Col(ChartCard($"Xu hướng nhập – xuất ({d.Unit}, {(_month ? "theo tháng" : "theo ngày")})", Trend(d.Trend, d.Unit), "inout"));
        var right = Ui.Col(ChartCard($"Top 10 NPL xuất dùng nhiều nhất trong kỳ ({d.Unit})", Bars(d.TopIssued, d.Unit), "issue"));
        Grid.SetColumn(right, 2);
        charts.Children.Add(left); charts.Children.Add(right);
        return Ui.Col(filters, kpi1, hint, charts);
    }

    static Control F(string label, Control c) => new StackPanel { Children = { Ui.Text(label, Ui.Muted), c } };

    static void Rep(string kind) => App.Main.Go(ReportScreen.Kinds.First(k => k.Id == kind).Title);

    static Control Kpi(string label, string value, string sub, string kind, Action open)
    {
        var accent = kind switch { "bad" => Ui.Bad, "warn" => Ui.Warn, "ok" => Ui.Ok, _ => Ui.Navy };
        var b = new Button
        {
            Classes = { "kpi" }, Padding = new Thickness(0), Margin = new Thickness(0, 0, 12, 12), Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            Content = new Border
            {
                Background = Ui.Surface, BorderBrush = Ui.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 12), Width = 210, Height = 100,
                BoxShadow = Ui.CardShadow,
                Child = new StackPanel { Spacing = 2, Children = {
                    new TextBlock { Text = label, Foreground = Ui.Muted, FontSize = 12.5, TextWrapping = TextWrapping.Wrap },
                    new TextBlock { Text = value, FontSize = 24, FontWeight = FontWeight.Bold, Foreground = kind == "info" ? Ui.Ink : accent },
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = {
                        new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = accent, VerticalAlignment = VerticalAlignment.Center },
                        new TextBlock { Text = sub, Foreground = Ui.Muted, FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxWidth = 170 } } } } }
            }
        };
        ToolTip.SetTip(b, "Mở báo cáo chi tiết");
        b.Click += (_, _) => open();
        return b;
    }

    static Control ChartCard(string title, Control chart, string report) =>
        Ui.Card(title, chart, Ui.Btn("Xem dạng bảng ›", () => Rep(report)));

    /// <summary>Cột nhóm Nhập / Xuất theo kỳ; một trục, đáy chung; di chuột vào cột để xem số.</summary>
    static Control Trend(IReadOnlyList<DashPoint> pts, string unit)
    {
        if (pts.All(p => p.In == 0 && p.Out == 0)) return Ui.Hint("Chưa có giao dịch nhập / xuất trong kỳ cho ĐVT này.");
        const double H = 160;
        var max = Math.Max(pts.Max(p => Math.Max(p.In, p.Out)), 1m);
        var bars = new Grid { Height = H + 22 };
        var every = Math.Max(1, (int)Math.Ceiling(pts.Count / 10.0));
        for (var i = 0; i < pts.Count; i++)
        {
            bars.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
            var p = pts[i];
            Border Bar(decimal v, IBrush b) => new()
            {
                Background = b, Height = v <= 0 ? 0 : Math.Max(2, (double)(v / max) * H), CornerRadius = new CornerRadius(4, 4, 0, 0), VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(1, 0), MinWidth = 2
            };
            var pair = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), Height = H, VerticalAlignment = VerticalAlignment.Top, Background = Brushes.Transparent, Margin = new Thickness(pts.Count > 40 ? 0 : 2, 0) };
            var bo = Bar(p.Out, OutBrush); Grid.SetColumn(bo, 1);
            pair.Children.Add(Bar(p.In, InBrush)); pair.Children.Add(bo);
            ToolTip.SetTip(pair, $"{p.Label}\nNhập: {Ui.N(p.In)} {unit}\nXuất: {Ui.N(p.Out)} {unit}");
            var cell = new Grid { RowDefinitions = new RowDefinitions($"{H},22") };
            cell.Children.Add(pair);
            Grid.SetColumn(cell, i); bars.Children.Add(cell);
            if (i % every == 0)
            {   // nhãn trục trải qua các cột bị bỏ nhãn để không bị cắt chữ
                var label = new TextBlock { Text = p.Label, FontSize = 11, Foreground = Ui.Muted, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, TextWrapping = TextWrapping.NoWrap };
                Grid.SetColumn(label, i); Grid.SetColumnSpan(label, Math.Min(every, pts.Count - i)); bars.Children.Add(label);
            }
        }
        var axis = new Border { BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 0, 0, 1), Height = H, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
        var top = new TextBlock { Text = "tối đa " + Ui.N(max) + " " + unit, FontSize = 11, Foreground = Ui.Muted, HorizontalAlignment = HorizontalAlignment.Right };
        Control Legend(string t, IBrush b, decimal total) => new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 0, 16, 0), Children = {
            new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(3), Background = b, VerticalAlignment = VerticalAlignment.Center },
            new TextBlock { Text = $"{t}: {Ui.N(total)} {unit}", Foreground = Ui.Ink, FontSize = 12.5 } } };
        return Ui.Col(new DockPanel { Children = { Dock(top), new StackPanel { Orientation = Orientation.Horizontal, Children = { Legend("Nhập", InBrush, pts.Sum(p => p.In)), Legend("Xuất", OutBrush, pts.Sum(p => p.Out)) } } } },
            new Panel { Children = { axis, bars } });
    }

    static Control Dock(Control c) { DockPanel.SetDock(c, Avalonia.Controls.Dock.Right); return c; }

    /// <summary>Thanh ngang một màu (một chuỗi số liệu): nhãn mã + thanh + giá trị; di chuột để xem tên đầy đủ.</summary>
    static Control Bars(IReadOnlyList<DashBar> bars, string unit)
    {
        if (bars.Count == 0) return Ui.Hint("Chưa có số liệu cho ĐVT này.");
        var max = Math.Max(bars.Max(b => b.Value), 1m);
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("150,*,110") };
        for (var i = 0; i < bars.Count; i++)
        {
            var b = bars[i];
            g.RowDefinitions.Add(new RowDefinition(26, GridUnitType.Pixel));
            var label = new TextBlock { Text = b.Label, FontSize = 12.5, Foreground = Ui.Ink, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            var track = new Grid { ColumnDefinitions = new ColumnDefinitions($"{(double)(b.Value / max)}*,{1 - (double)(b.Value / max)}*"), Margin = new Thickness(6, 5), Background = Brushes.Transparent };
            track.Children.Add(new Border { Background = OutBrush, CornerRadius = new CornerRadius(0, 4, 4, 0), MinWidth = 2 });
            var val = new TextBlock { Text = Ui.N(b.Value), FontSize = 12.5, Foreground = Ui.Ink, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            var tip = $"{b.Label}{(b.Note is null ? "" : " – " + b.Note)}: {Ui.N(b.Value)} {unit}";
            ToolTip.SetTip(track, tip); ToolTip.SetTip(label, tip);
            Grid.SetRow(label, i); Grid.SetRow(track, i); Grid.SetRow(val, i); Grid.SetColumn(track, 1); Grid.SetColumn(val, 2);
            g.Children.Add(label); g.Children.Add(track); g.Children.Add(val);
        }
        return g;
    }
}
