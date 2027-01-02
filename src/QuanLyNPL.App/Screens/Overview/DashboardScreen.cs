using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

/// <summary>
/// Tổng quan = bảng CẢNH BÁO. Chỉ hiện những cảnh báo đang có (đơn thiếu NPL, không đủ NPL may hết, tổ thiếu / dư, hao hụt vượt,
/// cấp vượt đơn, quá hạn giao, thiếu dữ liệu BOM, đơn chờ quyết toán; cảnh báo kho: sắp hết, vượt tối đa, chậm luân chuyển, phiếu nháp).
/// Bấm một cảnh báo → cửa sổ nổi (modal) với bảng chi tiết và nút xử lý; không rời màn tổng quan.
/// Số liệu dùng lại đúng phép tính của các màn chi tiết (Kiểm tra đáp ứng, Số bộ tối đa, Cân đối tổ, Hao hụt vượt…).
/// </summary>
public sealed class DashboardScreen : Screen
{
    public override string Title => "Tổng quan đơn hàng & NPL";
    public override string Subtitle => "Chỉ hiện các cảnh báo cần xử lý. Bấm vào một cảnh báo để xem chi tiết và xử lý ngay.";

    int _days = 30; long? _cust;

    sealed record Alert(string Group, string Severity, string Title, string Value, string Sub, Action Open);

    /// <summary>Tiêu đề các cảnh báo đang hiện (kiểm thử).</summary>
    public List<string> AlertTitles { get; } = new();
    /// <summary>Mở modal của cảnh báo theo tiêu đề (kiểm thử).</summary>
    public void OpenAlert(string title) => _alerts.First(a => a.Title == title).Open();
    List<Alert> _alerts = new();

    protected override Control Build()
    {
        var to = DateTime.Today; var from = to.AddDays(-(_days - 1));
        var p = X.Pulse.Load(_cust, from, to);
        var w = X.Dash.Load(new DashFilter(from, to, _cust, null, null, false), null);

        var period = Ui.Combo(new[] { new Opt<int>("7 ngày", 7), new Opt<int>("30 ngày", 30), new Opt<int>("90 ngày", 90), new Opt<int>("365 ngày", 365) }, _days, 130, v => { _days = v; Reload(); });
        var filters = Ui.Row(F("Khách hàng", Ui.Combo(Opts.Customers(false, "Tất cả"), _cust, 220, v => { _cust = v; Reload(); })),
            F("Kỳ xét hao hụt, cấp vượt", period), F(" ", Ui.Text($"{p.OpenOrders} đơn đang mở · cập nhật {DateTime.Now:HH:mm}", Ui.Muted)));

        var a = new List<Alert>();
        var ok = new List<string>();
        void Add(bool on, string group, string sev, string title, string value, string sub, Action open) { if (on) a.Add(new(group, sev, title, value, sub, open)); else ok.Add(title); }

        var ordersShort = p.Orders.Where(o => o.ShortMaterials > 0).ToList();
        var cannot = p.Orders.Where(o => o.MaxSets is decimal m && m < o.OrderedSets).ToList();
        var late = p.Orders.Where(o => o.Due is DateTime d && o.IssuedPct < 100 && (d.Date - DateTime.Today).TotalDays <= OrderPulseService.DueSoonDays).ToList();
        var ready = p.Orders.Where(o => o.Status == "Sẵn sàng quyết toán").ToList();
        var incomplete = p.Orders.Where(o => o.Incomplete).ToList();
        var drafts = X.Q.Docs(status: "DRAFT");

        Add(incomplete.Count > 0, "Đơn hàng", "bad", "Đơn thiếu dữ liệu BOM", Ui.N(incomplete.Count), "chưa tính được nhu cầu NPL", () => ModalIncomplete(incomplete));
        Add(ordersShort.Count > 0, "Đơn hàng", ordersShort.Any(o => o.ShortSeverity != "warn") ? "bad" : "warn", "Đơn đang thiếu NPL", $"{ordersShort.Count} / {p.OpenOrders}", ShortSub(ordersShort, p), () => ModalShort(ordersShort, p));
        Add(cannot.Count > 0, "Đơn hàng", cannot.Any(o => o.Max?.Severity != "warn") ? "bad" : "warn", "Không đủ NPL làm hết đơn", Ui.N(cannot.Count), CannotSub(cannot), () => ModalCannot(cannot));
        Add(p.PlacesShort > 0, "Tổ / chuyền", "bad", "Tổ đang thiếu NPL", Ui.N(p.PlacesShort), "chuyền chờ NPL – cần xuất bù", () => ModalPlaces(p, true));
        Add(late.Count > 0, "Đơn hàng", p.Overdue > 0 ? "bad" : "warn", "Quá hạn / sắp hạn giao", $"{p.Overdue} / {late.Count - p.Overdue}", $"chưa cấp đủ · {OrderPulseService.DueSoonDays} ngày tới", () => ModalLate(late));
        Add(p.PlacesSurplus > 0, "Tổ / chuyền", "warn", "Tổ đang dư NPL", Ui.N(p.PlacesSurplus), "thu hồi / chuyển đơn khác", () => ModalPlaces(p, false));
        Add(p.LossLines > 0, "Tổ / chuyền", "warn", "Hao hụt vượt định mức", Ui.N(p.LossLines), $"dòng NPL · {p.LossOrders} đơn trong kỳ", () => ModalLoss(from, to));
        Add(p.OverIssues > 0, "Tổ / chuyền", "warn", "Cấp vượt số lượng đơn", Ui.N(p.OverIssues), "phiếu trong kỳ (có PIN)", () => ModalOver(p));
        Add(ready.Count > 0, "Đơn hàng", "ok", "Đơn chờ quyết toán", Ui.N(ready.Count), "cấp đủ, tổ cân đối xong", () => ModalReady(ready));
        Add(w.Low + w.Out > 0, "Kho", w.Out > 0 ? "bad" : "warn", "NPL sắp hết / hết hàng", $"{w.Low} / {w.Out}", "khả dụng ≤ tồn tối thiểu", () => ModalReport("Hàng sắp hết", X.Reports.LowStock(new ReportFilter(CustomerId: _cust)), "low"));
        Add(w.Over > 0, "Kho", "warn", "Tồn vượt tối đa", Ui.N(w.Over), "tồn thực tế > tối đa", () => ModalReport("Tồn vượt tối đa", X.Reports.OverStock(new ReportFilter(CustomerId: _cust)), "over"));
        Add(w.Slow > 0, "Kho", "warn", "Tồn lâu ngày", Ui.N(w.Slow), "≥ 90 ngày chưa xuất", () => ModalReport("Tồn lâu ngày", X.Reports.SlowMoving(new ReportFilter(CustomerId: _cust)), "slow"));
        Add(drafts.Count > 0, "Kho", drafts.Any(d => (DateTime.Now - d.CreatedAt).TotalDays >= 2) ? "warn" : "info", "Phiếu nháp chờ xác nhận", Ui.N(drafts.Count), "chưa ghi sổ – đang giữ chỗ", () => ModalDrafts(drafts));

        // An toàn dữ liệu (chỉ xem, lỗi số liệu, sao lưu) – trước nằm riêng ở Việc cần làm
        foreach (var t in X.Flow.Safety()) a.Add(new("An toàn dữ liệu", t.Severity, t.Title, t.Action, t.Detail, () => HomeScreen.Open(t)));

        _alerts = a; AlertTitles.Clear(); AlertTitles.AddRange(a.Select(x => x.Title));
        var col = Ui.Col(filters);
        var setup = X.Flow.Setup();
        if (setup.Any(st => !st.Done))
        {   // máy mới: hướng dẫn thiết lập ban đầu ngay trên màn hình đầu tiên
            var next = setup.First(st => !st.Done);
            col.Children.Add(Ui.Banner($"Thiết lập ban đầu: còn {setup.Count(st => !st.Done)} / {setup.Count} bước. Bước tiếp theo: {next.Title}.", "warn"));
            col.Children.Add(Ui.Row(Ui.Btn("Mở " + next.Hint, () => App.Main.Go(next.Screen), primary: true), Ui.Btn("Xem mọi bước", () => App.Main.Go("Việc cần làm"))));
        }
        if (a.Count(x => x.Severity != "ok" && x.Severity != "info") == 0)
            col.Children.Add(Ui.Banner(p.OpenOrders == 0 ? "Không có cảnh báo. Chưa có đơn hàng đang mở." : "Không có cảnh báo: mọi đơn đủ NPL, tổ đã cân đối, không hao hụt vượt hay cấp vượt đơn.", "ok"));
        foreach (var g in a.OrderBy(x => x.Severity switch { "bad" => 0, "warn" => 1, "info" => 2, _ => 3 }).GroupBy(x => x.Group).OrderBy(g => g.Key switch { "An toàn dữ liệu" => -1, "Đơn hàng" => 0, "Tổ / chuyền" => 1, _ => 2 }))
        {
            var gh = Ui.Overline(g.Key); gh.Margin = new Thickness(2, 8, 0, 6); col.Children.Add(gh);
            var wrap = new WrapPanel();
            foreach (var x in g) wrap.Children.Add(Tile(x));
            col.Children.Add(wrap);
        }
        if (ok.Count > 0)
        {   // gọn một dòng; danh sách đầy đủ ở tooltip
            var okHint = Ui.Hint($"{ok.Count} mục khác đã kiểm tra, không có vấn đề.");
            ToolTip.SetTip(okHint, string.Join(" · ", ok));
            col.Children.Add(okHint);
        }
        return col;
    }

    static Control F(string label, Control c) => Ui.Field(label, c);

    static Control Tile(Alert x)
    {
        var accent = x.Severity switch { "bad" => Ui.Bad, "warn" => Ui.Warn, "ok" => Ui.Ok, _ => Ui.Navy };
        var b = new Button
        {
            Classes = { "kpi" }, Padding = new Thickness(0), Margin = new Thickness(0, 0, 12, 12), Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            Content = new Border
            {
                Background = Ui.Surface, BorderBrush = Ui.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(18, 14), Width = 300, Height = 132,
                BoxShadow = Ui.CardShadow,
                Child = new DockPanel { Children = {
                    Bottom(new TextBlock { Text = "Xem chi tiết ›", Foreground = Ui.Navy, FontSize = 12, FontWeight = FontWeight.SemiBold }),
                    new StackPanel { Spacing = 2, Children = {
                        new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Children = {
                            new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(5), Background = accent, VerticalAlignment = VerticalAlignment.Center },
                            new TextBlock { Text = x.Title, Foreground = Ui.Ink, FontSize = 13, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 250 } } },
                        // số: chữ lớn; chữ (vd. "Sao lưu"): cỡ vừa để không lấn át
                        new TextBlock { Text = x.Value, FontSize = x.Value.Any(char.IsDigit) ? 24 : 17, FontWeight = FontWeight.Bold, Foreground = accent, Margin = new Thickness(0, x.Value.Any(char.IsDigit) ? 0 : 4, 0, 2) },
                        new TextBlock { Text = x.Sub, Foreground = Ui.Muted, FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis } } } } }
            }
        };
        ToolTip.SetTip(b, x.Title + (string.IsNullOrWhiteSpace(x.Sub) ? "" : "\n" + x.Sub) + "\nBấm để xem chi tiết");
        b.Click += (_, _) => x.Open();
        return b;
    }

    static Control Bottom(Control c) { DockPanel.SetDock(c, Dock.Bottom); return c; }

    // ================= Modal chi tiết: danh sách bên trái – chi tiết bên phải =================

    sealed record Item(string Primary, string Secondary, string Badge, string Kind, Func<Detail> Detail);
    sealed record Detail(string Title, string Sub, Control Body, params Control?[] Actions);

    static readonly IBrush Zebra = Brush.Parse("#F7F9FC");

    /// <summary>Bảng gọn cho modal: không nút lọc, không cuộn ngang; số căn phải; một cột nhấn mạnh (thiếu / dư) in đậm màu.</summary>
    static Control Plain(string[] h, IEnumerable<string[]> rows, ISet<int> num, int emphasis = -1, IBrush? emphasisBrush = null, double maxHeight = 400)
    {
        var g = new Grid();
        for (var c = 0; c < h.Length; c++)
            g.ColumnDefinitions.Add(new ColumnDefinition(num.Contains(c) || h[c] is "ĐVT" or "Size" or "Lập" or "Khâu" or "Mã NPL" ? GridLength.Auto : new GridLength(c == 1 ? 2 : 1, GridUnitType.Star)) { MinWidth = num.Contains(c) ? 84 : 60 });
        var r = 0;
        void Row(string[] cells, bool head)
        {
            g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var bg = new Border { Background = head ? Brushes.Transparent : r % 2 == 0 ? Brushes.Transparent : Zebra, BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 0, 0, head ? 1.5 : 0.5) };
            Grid.SetRow(bg, r); Grid.SetColumnSpan(bg, h.Length); g.Children.Add(bg);
            for (var c = 0; c < h.Length; c++)
            {
                var em = !head && c == emphasis;
                var t = new TextBlock
                {
                    Text = c < cells.Length ? cells[c] : "", Margin = new Thickness(10, head ? 6 : 9), VerticalAlignment = VerticalAlignment.Center,
                    TextAlignment = num.Contains(c) ? TextAlignment.Right : TextAlignment.Left, TextWrapping = head ? TextWrapping.Wrap : TextWrapping.NoWrap,
                    TextTrimming = TextTrimming.CharacterEllipsis, FontSize = head ? 12 : 13.5,
                    Foreground = head ? Ui.Muted : em ? emphasisBrush ?? Ui.Bad : Ui.Ink, FontWeight = head || em ? FontWeight.SemiBold : FontWeight.Normal
                };
                if (!head && c < cells.Length) ToolTip.SetTip(t, cells[c]);
                Grid.SetRow(t, r); Grid.SetColumn(t, c); g.Children.Add(t);
            }
            r++;
        }
        Row(h, true);
        var any = false;
        foreach (var x in rows) { Row(x, false); any = true; }
        if (!any) return Ui.Hint("Không có dòng nào.");
        return new ScrollViewer { Content = g, MaxHeight = maxHeight, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    }

    /// <summary>Ô số liệu nhỏ ở đầu phần chi tiết (vd. "May được 80 / 120 bộ").</summary>
    static Control Stat(string label, string value, IBrush? fg = null) => new Border
    {
        Background = Zebra, CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 6), Margin = new Thickness(0, 0, 8, 0),
        Child = new StackPanel { Children = { new TextBlock { Text = label, FontSize = 11.5, Foreground = Ui.Muted },
            new TextBlock { Text = value, FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = fg ?? Ui.Ink } } }
    };

    static Control Stats(params Control[] s) { var p = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 12) }; foreach (var x in s) p.Children.Add(x); return p; }

    /// <summary>Modal danh sách – chi tiết. altLabel/alt: thêm nút chuyển sang góc nhìn thứ hai (vd. theo mã NPL).</summary>
    static void MasterDetail(string title, string sub, IReadOnlyList<Item> items, string? altLabel = null, Func<Control>? alt = null)
    {
        var list = new StackPanel { Spacing = 6 };
        var right = new ContentControl();
        var idx = 0;
        void Render()
        {
            list.Children.Clear();
            for (var k = 0; k < items.Count; k++)
            {
                var it = items[k]; var me = k; var sel = k == idx;
                var b = new Button
                {
                    Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                    Content = new Border
                    {
                        Background = sel ? Ui.AccentSoft : Ui.Surface, BorderBrush = sel ? Ui.Navy : Ui.Line, BorderThickness = new Thickness(sel ? 1.5 : 1), CornerRadius = new CornerRadius(10),
                        Padding = new Thickness(12, 9),
                        Child = new DockPanel { Children = {
                            Right(Ui.Chip(it.Badge, it.Kind)),
                            new StackPanel { Spacing = 2, Children = {
                                new TextBlock { Text = it.Primary, FontWeight = FontWeight.SemiBold, Foreground = Ui.Ink, TextTrimming = TextTrimming.CharacterEllipsis },
                                new TextBlock { Text = it.Secondary, FontSize = 12, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis } } } } }
                    }
                };
                b.Click += (_, _) => { idx = me; Render(); };
                list.Children.Add(b);
            }
            var d = items[idx].Detail();
            var acts = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Top };
            foreach (var a in d.Actions) if (a is not null) acts.Children.Add(a);
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
            DockPanel.SetDock(acts, Dock.Right); head.Children.Add(acts);
            head.Children.Add(new StackPanel { Children = { new TextBlock { Text = d.Title, FontSize = 17, FontWeight = FontWeight.Bold, Foreground = Ui.Navy, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = d.Sub, Foreground = Ui.Muted, FontSize = 12.5, TextWrapping = TextWrapping.Wrap } } });
            right.Content = new StackPanel { Spacing = 8, Children = { head, d.Body } };
        }
        Render();
        var split = new Grid { ColumnDefinitions = new ColumnDefinitions("270,24,*") };
        var left = new ScrollViewer { Content = list, MaxHeight = 520, VerticalAlignment = VerticalAlignment.Top };
        Grid.SetColumn(right, 2); split.Children.Add(left); split.Children.Add(right);
        if (alt is null) { App.Main.ShowModal(title, sub, split); return; }

        var host = new ContentControl { Content = split };
        var b1 = Seg("Theo đơn hàng", true); var b2 = Seg(altLabel!, false);
        b1.Click += (_, _) => { host.Content = split; Mark(b1, true); Mark(b2, false); };
        b2.Click += (_, _) => { host.Content = alt(); Mark(b1, false); Mark(b2, true); };
        var seg = new Border { Background = Zebra, CornerRadius = new CornerRadius(9), Padding = new Thickness(3), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 14),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Children = { b1, b2 } } };
        App.Main.ShowModal(title, sub, new StackPanel { Children = { seg, host } });
    }

    static Button Seg(string text, bool on) { var b = new Button { Content = text, Padding = new Thickness(14, 5), CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(0) }; Mark(b, on); return b; }
    static void Mark(Button b, bool on) { b.Background = on ? Ui.Surface : Brushes.Transparent; b.FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal; b.Foreground = on ? Ui.Navy : Ui.Muted; }
    static Control Right(Control c) { DockPanel.SetDock(c, Dock.Right); return c; }

    static void Simple(string title, string sub, Control body, params Control?[] actions) =>
        App.Main.ShowModal(title, sub, body, actions.Any(x => x is not null) ? new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { } }.Also(p => { foreach (var a in actions) if (a is not null) p.Children.Add(a); }) : null);

    static Button Act(string text, Action a, bool primary = false) => Ui.Btn(text, a, primary);

    static Dictionary<string, (string name, string unit)> Mats() => X.Q.Materials().ToDictionary(m => m.Code, m => (m.Name, m.Unit));
    static string Sets(decimal? n) => n is decimal v ? Ui.N(v) : "–";

    // ---------- Khâu sản xuất (Cắt / Sản xuất / Đóng gói) ----------
    /// <summary>Đếm đơn theo khâu đang thiếu: "2 thiếu khâu Cắt · 1 thiếu khâu Đóng gói".</summary>
    static string ByStage(IEnumerable<string> stages, string verb) =>
        string.Join(" · ", stages.Where(s => s.Length > 0).GroupBy(s => s).OrderBy(g => Array.IndexOf(new[] { "Cắt", "Sản xuất", "Đóng gói" }, g.Key)).Select(g => $"{g.Count()} {verb} {g.Key}"));
    static string ShortSub(List<OrderPulseRow> rows, OrderPulse p) { var s = ByStage(rows.Select(o => o.ShortStage), "thiếu khâu"); return s.Length > 0 ? s : $"{p.ShortMaterials.Count} mã NPL thiếu"; }
    static string CannotSub(List<OrderPulseRow> rows) { var s = ByStage(rows.Select(o => o.LimitStage), "kẹt khâu"); return s.Length > 0 ? s : $"hụt {Ui.N(rows.Sum(o => o.OrderedSets - (o.MaxSets ?? 0)))} bộ"; }
    /// <summary>
    /// Ô số liệu từng khâu: "Cắt được 400 bộ". Khâu thiếu NPL tô màu theo mức: Đóng gói vàng; Cắt / Sản xuất theo % số bộ làm được / đơn
    /// (≥ ngưỡng vàng, dưới đỏ). Khâu đủ NPL nhưng ít bộ vì khâu trước kẹt thì không tô.
    /// </summary>
    static Control[] StageStats(OrderPulseRow o) => o.Max?.Stages is { Count: > 0 } st
        ? st.Select(s => Stat($"{s.Name} được", Ui.N(s.Done) + " bộ", s.Own < o.OrderedSets ? (OrderStages.Severity(s.Type, o.Max) == "bad" ? Ui.Bad : Ui.Warn) : null)).ToArray()
        : new[] { Stat("May được tối đa", Sets(o.MaxSets) + " bộ", o.MaxSets < o.OrderedSets ? Ui.Bad : null) };

    // ---------- Từng cảnh báo ----------
    void ModalShort(List<OrderPulseRow> rows, OrderPulse p)
    {
        var mats = Mats();
        var items = rows.Select(o => new Item($"{o.No} · {o.Product}", o.ShortStage.Length > 0 ? $"{o.ShortStatus} · {o.StageText}" : $"May được {Sets(o.MaxSets)} / {Ui.N(o.OrderedSets)} bộ", $"thiếu {o.ShortMaterials} mã", o.ShortSeverity is "warn" ? "warn" : "bad", () =>
        {
            var lines = X.Stock.CheckOrder(o.Id, X.Orders).Lines.Where(l => !l.Incomplete && l.Shortage > 0).OrderByDescending(l => l.Shortage).ToList();
            var byMat = X.Reports.StagesByMaterial(o.Id);
            lines = lines.OrderBy(l => Array.IndexOf(OrderStages.Order, OrderStages.Earliest(byMat, new[] { l.MaterialCode }) ?? "")).ThenByDescending(l => l.Shortage).ToList();
            var body = Ui.Col(
                Stats(new[] { Stat("Số bộ đơn", Ui.N(o.OrderedSets)) }.Concat(StageStats(o)).Append(Stat("Mã thiếu", Ui.N(lines.Count), o.ShortSeverity is "warn" ? Ui.Warn : Ui.Bad)).ToArray()),
                Ui.Hint("Đã cấp – " + o.IssuedText),
                Plain(new[] { "Mã NPL", "Tên", "ĐVT", "Khâu", "Còn phải cấp", "Tồn dùng được cho đơn", "Thiếu" },
                    lines.Select(l => new[] { l.MaterialCode, mats.GetValueOrDefault(l.MaterialCode).name ?? "", mats.GetValueOrDefault(l.MaterialCode).unit ?? "", OrderStages.Text(byMat, l.MaterialCode),
                        Ui.N(Math.Max(0, l.Demand - l.Issued)), Ui.N(Math.Max(0, l.Demand - l.Issued - l.Shortage)), Ui.N(l.Shortage) }), new HashSet<int> { 4, 5, 6 }, 6));   // Thiếu = Còn phải cấp − Tồn dùng được (tồn thực tế − giữ cho đơn khác; phiếu nháp của chính đơn không trừ)
            return new Detail($"Đơn {o.No}", $"{o.Product} · khách {o.Customer}" + (o.Due is DateTime d ? $" · hạn giao {Ui.D(d)}" : ""), body,
                Act("Mở Kiểm tra đáp ứng", () => App.Main.Open("Kiểm tra đáp ứng", new CheckScreen(o.Id))),
                Act("Lập phiếu nhập phần thiếu", () => App.Main.Open("Phiếu nhập", new ReceiptScreen(shortForOrder: o.Id)), true));
        })).ToList();
        var combined = p.ShortMaterials.Where(m => m.ShortCombined > 0).ToList();
        MasterDetail("Đơn đang thiếu NPL", $"{rows.Count} đơn thiếu · {p.ShortMaterials.Count} mã NPL", items,
            combined.Count == 0 ? null : $"Theo mã NPL ({combined.Count})",
            () => Ui.Col(Ui.Hint("Cộng phần còn phải cấp của mọi đơn đang mở rồi trừ tồn kho – nhiều đơn dùng chung một mã có thể từng đơn đủ nhưng cộng lại thiếu." + (X.Reports.ExcludedText() is { Length: > 0 } ex ? " " + ex + "." : "")),
                Plain(new[] { "Mã NPL", "Tên", "ĐVT", "Tồn thực tế", "Còn phải cấp", "Thiếu", "Đơn cần" },
                    combined.Select(m => new[] { m.Code, m.Name, m.Unit, Ui.N(m.OnHand), Ui.N(m.RemainingNeed), Ui.N(m.ShortCombined), m.Orders.Replace(" thiếu ", ": ") }), new HashSet<int> { 3, 4, 5 }, 5)));
    }

    void ModalCannot(List<OrderPulseRow> rows) =>
        MasterDetail("Không đủ NPL làm hết đơn", "Số bộ làm được theo từng khâu (Cắt → Sản xuất → Đóng gói), tính theo cơ cấu size của đơn, từ phần đã cấp và tồn khả dụng.", rows.Select(o =>
            new Item($"{o.No} · {o.Product}",
                $"Hụt {Ui.N(o.OrderedSets - (o.MaxSets ?? 0))} bộ · giới hạn bởi {o.Limiting}" + (o.LimitStage.Length > 0 ? $" (khâu {o.LimitStage})" : ""), $"{Sets(o.MaxSets)}/{Ui.N(o.OrderedSets)}", o.Max?.Severity is "warn" ? "warn" : "bad", () =>
            {
                var t = Ui.Form(X.Reports.MaxSets(o.Id).ByOrderMix, o.Id);
                var lim = t.Rows.Where(r => r[6] is decimal pct && pct < 100).OrderBy(r => r[7] as decimal? ?? 0m);   // mã giới hạn số bộ nhiều nhất lên đầu
                var body = Ui.Col(
                    Stats(new[] { Stat("Số bộ đơn", Ui.N(o.OrderedSets)) }.Concat(StageStats(o)).Append(Stat("Hụt", Ui.N(o.OrderedSets - (o.MaxSets ?? 0)) + " bộ", o.Max?.Severity is "warn" ? Ui.Warn : Ui.Bad)).ToArray()),
                    Plain(new[] { "Mã NPL", "Tên", "ĐVT", "Khâu", "Nhu cầu cả đơn", "Đã cấp + tồn", "Đáp ứng", "Đủ làm (bộ)" },
                        lim.Select(r => new[] { Ui.Cell(r[0]), Ui.Cell(r[1]), Ui.Cell(r[2]), Ui.Cell(r[3]), Ui.Cell(r[4]), Ui.Cell(r[5]), Ui.Cell(r[6]) + "%", Ui.Cell(r[7]) }), new HashSet<int> { 4, 5, 6, 7 }, 7));
                return new Detail($"Đơn {o.No}", $"{o.Product} · " + (o.Max?.ShortStagesText is { Length: > 0 } st ? $"thiếu NPL {st}" : "các mã NPL không đủ cho cả đơn"), body,
                    Act("Mở Số bộ tối đa", () => App.Main.Open("Số bộ tối đa sản xuất được", new ReportScreen("max") { OrderId = o.Id })),
                    Act("Lập phiếu nhập phần thiếu", () => App.Main.Open("Phiếu nhập", new ReceiptScreen(shortForOrder: o.Id)), true));
            })).ToList());

    void ModalPlaces(OrderPulse p, bool isShort)
    {
        var list = p.Places.Where(x => x.Short == isShort).ToList();
        MasterDetail(isShort ? "Tổ đang thiếu NPL" : "Tổ đang dư NPL",
            isShort ? "So với định mức × số sản phẩm đã cấp cho tổ. Bù một lần cho cả tổ ở màn Cân đối tổ." : "Tổ nhận nhiều hơn định mức × số sản phẩm đã cấp. Trả về kho hoặc chuyển sang đơn khác.",
            list.Select(x => new Item(x.Place, $"Đơn {x.Order}", $"{(isShort ? "thiếu" : "dư")} {x.Materials} mã", isShort ? "bad" : "warn", () =>
            {
                var lines = X.Issue.Settlement(x.OrderId).Where(s => s.PlaceId == x.PlaceId && (isShort ? s.Due < 0 : s.Due > 0)).ToList();
                // Đã nhận gồm cả cấp thêm ngoài định mức (hỏng, mất – đã dùng, không tính vào dư / thiếu): hiện cột đó để Đã nhận − Cấp thêm − Định mức = Dư
                var loss = lines.Any(s => s.Loss + s.WrittenOff != 0);
                var body = loss
                    ? Plain(new[] { "Mã NPL", "Tên", "ĐVT", "Định mức × đã cấp", "Đã nhận", lines.Any(s => s.WrittenOff != 0) ? "Cấp thêm + hao hụt duyệt" : "Cấp thêm ngoài ĐM", isShort ? "Thiếu" : "Dư" },
                        lines.Select(s => new[] { s.Material, s.MaterialName, s.Unit, Ui.N(s.Demand), Ui.N(s.Issued + s.Loss - s.Returned), Ui.N(s.Loss + s.WrittenOff), Ui.N(Math.Abs(s.Due)) }),
                        new HashSet<int> { 3, 4, 5, 6 }, 6, isShort ? Ui.Bad : Ui.Warn)
                    : Plain(new[] { "Mã NPL", "Tên", "ĐVT", "Định mức × đã cấp", "Đã nhận", isShort ? "Thiếu" : "Dư" },
                        lines.Select(s => new[] { s.Material, s.MaterialName, s.Unit, Ui.N(s.Demand), Ui.N(s.Issued + s.Loss - s.Returned), Ui.N(Math.Abs(s.Due)) }),
                        new HashSet<int> { 3, 4, 5 }, 5, isShort ? Ui.Bad : Ui.Warn);
                return new Detail(x.Place, $"Đơn {x.Order}", body,
                    isShort ? null : Act("Chuyển sang đơn khác", () => App.Main.Go("Điều chuyển NPL dư")),
                    Act(isShort ? "Xuất bù phần thiếu" : "Trả phần dư về kho", () => App.Main.Go("Cân đối tổ"), true));
            })).ToList());
    }

    void ModalLate(List<OrderPulseRow> rows) =>
        MasterDetail("Quá hạn / sắp hạn giao", $"Đơn đã quá hạn hoặc còn ≤ {OrderPulseService.DueSoonDays} ngày mà chưa cấp đủ.", rows.OrderBy(o => o.Due).Select(o =>
        {
            var days = (int)((o.Due ?? DateTime.Today).Date - DateTime.Today).TotalDays;
            return new Item($"{o.No} · {o.Product}", $"Hạn giao {Ui.D(o.Due ?? DateTime.Today)}", days < 0 ? $"quá {-days} ngày" : $"còn {days} ngày", days < 0 ? "bad" : "warn", () =>
            {
                var open = X.Issue.Progress(o.Id).Where(p => p.P.Ordered > p.P.Issued);   // phiếu nháp chưa xuất kho: vẫn là còn phải cấp
                var body = Ui.Col(Ui.Hint("Đã cấp – " + o.IssuedText), Plain(new[] { "Loại BOM", "Chủng loại", "Size", "Số lượng đơn", "Đã cấp", "Còn lại" },
                    open.Select(p => new[] { IssueScopes.Label(p.Type), p.Obj.Label, p.P.Size, Ui.N(p.P.Ordered), Ui.N(p.P.Issued), Ui.N(p.P.Ordered - p.P.Issued) }), new HashSet<int> { 3, 4, 5 }, 5, Ui.Warn));
                return new Detail($"Đơn {o.No}", "Các size còn phải cấp", body,
                    Act("Mở Tiến độ theo size", () => App.Main.Open("Tiến độ cấp phát theo size", new ReportScreen("progress") { OrderId = o.Id })),
                    Act("Cấp phát", () => App.Main.Open("Cấp phát cho tổ", new IssueScreen(o.Id)), true));
            });
        }).ToList());

    void ModalIncomplete(List<OrderPulseRow> rows) =>
        MasterDetail("Đơn thiếu dữ liệu BOM", "Chưa đủ định mức hoặc quy đổi nên chưa tính được nhu cầu NPL.", rows.Select(o =>
            new Item($"{o.No} · {o.Product}", $"Khách {o.Customer} · {Ui.N(o.OrderedSets)} bộ", "thiếu BOM", "bad", () =>
            {
                var msgs = X.Orders.CalculateDemand(o.Id).Issues.Select(i => i.Message).Distinct().Take(40).ToList();
                var body = new StackPanel { Spacing = 6 };
                foreach (var m in msgs) body.Children.Add(new TextBlock { Text = "•  " + m, TextWrapping = TextWrapping.Wrap, Foreground = Ui.Ink });
                return new Detail($"Đơn {o.No}", "Cần bổ sung", body,
                    Act("Mở đơn hàng", () => OrderScreen.OpenDetail(o.Id)),
                    Act("Khai báo BOM", () => App.Main.Open("BOM & định mức", new BomScreen(X.Q.Orders().First(x => x.Id == o.Id).ProductId)), true));
            })).ToList());

    void ModalReady(List<OrderPulseRow> rows) =>
        MasterDetail("Đơn chờ quyết toán", "Đã cấp đủ số lượng đơn, không còn phiếu nháp, các tổ đã cân đối.", rows.Select(o =>
            new Item($"{o.No} · {o.Product}", $"Khách {o.Customer} · {Ui.N(o.OrderedSets)} bộ", "sẵn sàng", "ok", () =>
            {
                var t = Ui.Form(X.Reports.SettlementReport(o.Id), o.Id);
                var body = Plain(new[] { "Nơi nhận", "Mã NPL", "ĐVT", "Nhu cầu", "Đã cấp", "Cấp thêm ngoài ĐM", "Trả" },
                    t.Rows.Select(r => new[] { "Nơi nhận", "Mã NPL", "ĐVT", "Nhu cầu phần đã cấp", "Đã cấp", "Cấp thêm ngoài ĐM", "Trả / chuyển đi" }.Select(h => Ui.Cell(t.Val(r, h))).ToArray()), new HashSet<int> { 3, 4, 5, 6 });
                return new Detail($"Đơn {o.No}", "Tóm tắt cấp – dùng – trả", body,
                    Act("Quyết toán & đóng đơn", () => App.Main.Open("Quyết toán & đóng đơn", new SettleScreen(o.Id)), true));
            })).ToList());

    void ModalLoss(DateTime from, DateTime to)
    {
        var t = X.Reports.LossReport(new ReportFilter(from, to, CustomerId: _cust));
        MasterDetail("Hao hụt vượt định mức", $"Phần cấp thêm ngoài định mức (hỏng, mất…), {Ui.D(from)} – {Ui.D(to)}.", t.Rows.GroupBy(r => (string)r[0]!).Select(g =>
            new Item($"Đơn {g.Key}", string.Join(", ", g.Select(r => (string)r[1]!).Distinct()), $"{g.Count()} mã", "warn", () =>
                new Detail($"Đơn {g.Key}", "Mã NPL cấp thêm ngoài định mức", Plain(new[] { "Tổ / nơi nhận", "Mã NPL", "Tên", "ĐVT", "Định mức", "Cấp thêm", "Vượt", "Lý do" },
                    g.Select(r => new[] { Ui.Cell(r[1]), Ui.Cell(r[3]), Ui.Cell(r[4]), Ui.Cell(r[5]), Ui.Cell(r[6]), Ui.Cell(r[7]), r[8] is null ? "" : Ui.Cell(r[8]) + "%", Ui.Cell(r[9]) }), new HashSet<int> { 4, 5, 6 }, 6, Ui.Warn),
                    Act("Mở báo cáo hao hụt", () => App.Main.Go("Hao hụt vượt định mức"))))).ToList());
    }

    static void ModalOver(OrderPulse p) =>
        Simple("Cấp vượt số lượng đơn", "Phiếu cấp vượt trần số lượng đơn, đã nhập lý do và PIN quản lý.",
            Plain(new[] { "Phiếu", "Đơn", "Tổ / nơi nhận", "Thời điểm", "Lý do" }, p.OverDocs.Select(x => new[] { x.DocNo, x.Order, x.Place, Ui.DT(x.At), x.Reason }), new HashSet<int>()),
            Act("Mở Nhật ký thay đổi", () => App.Main.Go("Nhật ký thay đổi")));

    static void ModalDrafts(List<DocRow> drafts)
    {
        static string Kind(DocRow d) => d.Type switch { "IN" => "Phiếu nhập", "RETURN" => "Phiếu trả", "OUT" => d.RefDocId is not null ? "Xuất bù" : d.Scope is not null ? "Phiếu cấp" : "Xuất khác", _ => "Điều chỉnh" };
        static string Age(DateTime t) { var d = (int)(DateTime.Now - t).TotalDays; return d <= 0 ? "hôm nay" : $"{d} ngày trước"; }
        Simple("Phiếu nháp chờ xác nhận", "Chưa ghi sổ nên chưa đổi tồn, nhưng đang giữ chỗ số lượng.",
            Plain(new[] { "Phiếu", "Loại", "Đơn", "Nơi nhận", "Lập" }, drafts.Select(d => new[] { d.DocNo, Kind(d), d.OrderNo, d.IssuePlace, Age(d.CreatedAt) }), new HashSet<int>()),
            Act("Xác nhận ở Việc cần làm", () => App.Main.Go("Việc cần làm"), true));
    }

    static void ModalReport(string title, ReportTable t, string kind)
    {
        string[] keep = kind switch
        {
            "low" => new[] { "Mã NPL", "Tên", "ĐVT", "Khả dụng", "Tồn tối thiểu", "Chờ nhập", "Đề xuất nhập thêm" },
            "over" => new[] { "Mã NPL", "Tên", "ĐVT", "Tồn thực tế", "Tồn tối đa", "Vượt", "Vị trí" },
            _ => new[] { "Mã NPL", "Tên", "ĐVT", "Tồn thực tế", "Xuất gần nhất", "Số ngày không xuất", "Vị trí" },
        };
        var cols = keep.Select(k => t.Headers.ToList().IndexOf(k)).Where(i => i >= 0).ToArray();
        var hs = cols.Select(i => t.Headers[i]).ToArray();
        var num = new HashSet<int>(Enumerable.Range(0, cols.Length).Where(j => t.Rows.Any(r => r[cols[j]] is decimal or int or long)));
        var em = Array.IndexOf(hs, kind switch { "low" => "Đề xuất nhập thêm", "over" => "Vượt", _ => "Số ngày không xuất" });
        Simple(title, string.Join(" · ", t.Filters.Where(f => !f.StartsWith("Khách hàng: Tất cả"))),
            Plain(hs, t.Rows.Select(r => cols.Select(i => Ui.Cell(r[i])).ToArray()), num, em, kind == "low" ? Ui.Bad : Ui.Warn),
            Act("Mở báo cáo đầy đủ", () => App.Main.Go(ReportScreen.Kinds.First(k => k.Id == kind).Title)));
    }
}

static class ControlExt
{
    public static T Also<T>(this T x, Action<T> a) { a(x); return x; }
}
