using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

/// <summary>
/// Tổng quan kho: thẻ chỉ số (danh mục, tồn theo ĐVT, phiếu trong ngày / kỳ, cảnh báo ngưỡng tồn, việc chờ xử lý) và biểu đồ
/// xu hướng nhập – xuất, cơ cấu tồn theo nhóm, top xuất dùng, top tồn. Số lượng chỉ cộng trong một ĐVT (chọn ở bộ lọc).
/// Mỗi thẻ / biểu đồ mở báo cáo dạng bảng tương ứng.
/// </summary>
public sealed class DashboardScreen : Screen
{
    public override string Title => "Tổng quan kho";
    public override string Subtitle => "Tình hình kho theo thời gian thực: tồn, nhập – xuất trong kỳ, cảnh báo sắp hết / vượt tối đa / chậm luân chuyển và việc đang chờ. Số lượng chỉ cộng trong cùng một đơn vị tính.";

    // Màu biểu đồ (đã kiểm tra tương phản và phân biệt cho người mù màu): Nhập / Xuất
    static readonly IBrush InBrush = Brush.Parse("#12A08F"), OutBrush = Brush.Parse("#3A6DB5");
    int _days = 30; bool _month; long? _cust; string? _group, _unit;

    protected override Control Build()
    {
        var to = DateTime.Today;
        var from = _month ? new DateTime(to.Year, to.Month, 1).AddMonths(-11) : to.AddDays(-(_days - 1));
        var d = X.Dash.Load(new DashFilter(from, to, _cust, _group, _unit, _month), X.Orders);
        _unit = d.Unit;

        var period = Ui.Combo(new[] { new Opt<int>("7 ngày", 7), new Opt<int>("30 ngày", 30), new Opt<int>("90 ngày", 90), new Opt<int>("12 tháng", 365) }, _month ? 365 : _days, 130,
            v => { _month = v == 365; if (!_month) _days = v; Reload(); });
        var groups = X.Wh.Groups().Select(g => new Opt<string>(g, g)).ToList(); groups.Insert(0, new Opt<string>("Tất cả nhóm", ""));
        var filters = Ui.Row(F("Thời gian", period), F("Khách hàng", Ui.Combo(Opts.Customers(false, "Tất cả"), _cust, 220, v => { _cust = v; Reload(); })),
            F("Nhóm NPL", Ui.Combo(groups, _group ?? "", 170, v => { _group = v == "" ? null : v; Reload(); })),
            F("Đơn vị tính (biểu đồ)", Ui.Combo(d.Units.Select(u => new Opt<string>(u, u)).ToList(), d.Unit, 120, v => { _unit = v; Reload(); })),
            F(" ", Ui.Text($"Kỳ: {Ui.D(from)} – {Ui.D(to)}", Ui.Muted)));

        var kpi1 = new WrapPanel();
        kpi1.Children.Add(Kpi("Mã NPL đang dùng", Ui.N(d.Materials), $"{d.MaterialsInStock} mã còn tồn", "info", () => Rep("stock")));
        foreach (var u in d.StockByUnit.Take(3)) kpi1.Children.Add(Kpi($"Tổng tồn ({u.Unit})", Ui.N(u.Qty), $"{u.Codes} mã", "info", () => Rep("group")));
        kpi1.Children.Add(Kpi("Phiếu nhập hôm nay", Ui.N(d.ReceiptsToday), $"{d.ReceiptsInPeriod} phiếu trong kỳ", "info", () => Rep("receipt")));
        kpi1.Children.Add(Kpi("Phiếu xuất hôm nay", Ui.N(d.IssuesToday), $"{d.IssuesInPeriod} phiếu trong kỳ", "info", () => Rep("issue")));
        kpi1.Children.Add(Kpi($"Nhập / xuất trong kỳ ({d.Unit})", $"{Ui.N(d.InQty)} / {Ui.N(d.OutQty)}", "chỉ cộng mã cùng ĐVT", "info", () => Rep("inout")));

        var kpi2 = new WrapPanel();
        kpi2.Children.Add(Kpi("Sắp hết / hết hàng", $"{d.Low} / {d.Out}", "khả dụng ≤ tồn tối thiểu", d.Low + d.Out > 0 ? "bad" : "ok", () => Rep("low")));
        kpi2.Children.Add(Kpi("Vượt tồn tối đa", Ui.N(d.Over), "tồn thực tế > tối đa", d.Over > 0 ? "warn" : "ok", () => Rep("over")));
        kpi2.Children.Add(Kpi("Chậm luân chuyển", Ui.N(d.Slow), "≥ 90 ngày chưa xuất", d.Slow > 0 ? "warn" : "ok", () => Rep("slow")));
        kpi2.Children.Add(Kpi("Phiếu nháp chờ xác nhận", Ui.N(d.DraftIn + d.DraftOut + d.DraftOther), $"nhập {d.DraftIn} · xuất {d.DraftOut} · khác {d.DraftOther}", d.DraftIn + d.DraftOut + d.DraftOther > 0 ? "warn" : "ok", () => App.Main.Go("Việc cần làm")));
        kpi2.Children.Add(Kpi("Đơn đang mở thiếu NPL", $"{d.OrdersShort} / {d.OpenOrders}", "đơn thiếu / đơn đang mở", d.OrdersShort > 0 ? "bad" : "ok", () => App.Main.Go("Kiểm tra đáp ứng")));

        var hint = d.NoThreshold > 0 ? Ui.Hint($"{d.NoThreshold} mã chưa đặt tồn tối thiểu / tối đa nên chưa cảnh báo được – đặt ở Danh mục › Nguyên phụ liệu (Thông tin kho).") : null;

        var charts = new Grid { ColumnDefinitions = new ColumnDefinitions("*,16,*") };
        var left = Ui.Col(ChartCard($"Xu hướng nhập – xuất ({d.Unit}, {(_month ? "theo tháng" : "theo ngày")})", Trend(d.Trend, d.Unit), "inout"),
            ChartCard($"Cơ cấu tồn theo nhóm NPL ({d.Unit})", Bars(d.ByGroup, d.Unit), "group"));
        var right = Ui.Col(ChartCard($"Top 10 NPL xuất dùng nhiều nhất trong kỳ ({d.Unit})", Bars(d.TopIssued, d.Unit), "issue"),
            ChartCard($"Top 10 NPL tồn kho lớn nhất ({d.Unit})", Bars(d.TopStock, d.Unit), "stock"));
        Grid.SetColumn(right, 2);
        charts.Children.Add(left); charts.Children.Add(right);
        return Ui.Col(filters, kpi1, kpi2, hint, charts);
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
                Background = Ui.Surface, BorderBrush = Ui.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 12), Width = 210, MinHeight = 92,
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
