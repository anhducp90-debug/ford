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
        Add(ordersShort.Count > 0, "Đơn hàng", "bad", "Đơn đang thiếu NPL", $"{ordersShort.Count} / {p.OpenOrders}", $"{p.ShortMaterials.Count} mã NPL thiếu", () => ModalShort(ordersShort, p));
        Add(cannot.Count > 0, "Đơn hàng", "bad", "Không đủ NPL may hết đơn", Ui.N(cannot.Count), $"hụt {Ui.N(p.SetsAtRisk)} bộ", () => ModalCannot(cannot));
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

        _alerts = a; AlertTitles.Clear(); AlertTitles.AddRange(a.Select(x => x.Title));
        var col = Ui.Col(filters);
        if (a.Count(x => x.Severity != "ok" && x.Severity != "info") == 0)
            col.Children.Add(Ui.Banner(p.OpenOrders == 0 ? "Không có cảnh báo. Chưa có đơn hàng đang mở." : "Không có cảnh báo: mọi đơn đủ NPL, tổ đã cân đối, không hao hụt vượt hay cấp vượt đơn.", "ok"));
        foreach (var g in a.OrderBy(x => x.Severity switch { "bad" => 0, "warn" => 1, "info" => 2, _ => 3 }).GroupBy(x => x.Group).OrderBy(g => g.Key switch { "Đơn hàng" => 0, "Tổ / chuyền" => 1, _ => 2 }))
        {
            col.Children.Add(Ui.Text(g.Key.ToUpperInvariant(), Ui.Muted, true));
            var wrap = new WrapPanel();
            foreach (var x in g) wrap.Children.Add(Tile(x));
            col.Children.Add(wrap);
        }
        if (ok.Count > 0) col.Children.Add(Ui.Hint("Đã kiểm tra, không có vấn đề: " + string.Join(" · ", ok)));
        return col;
    }

    static Control F(string label, Control c) => new StackPanel { Children = { Ui.Text(label, Ui.Muted), c } };

    static Control Tile(Alert x)
    {
        var accent = x.Severity switch { "bad" => Ui.Bad, "warn" => Ui.Warn, "ok" => Ui.Ok, _ => Ui.Navy };
        var b = new Button
        {
            Classes = { "kpi" }, Padding = new Thickness(0), Margin = new Thickness(0, 0, 12, 12), Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            Content = new Border
            {
                Background = Ui.Surface, BorderBrush = Ui.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 12), Width = 250, Height = 116,
                BoxShadow = Ui.CardShadow,
                Child = new DockPanel { Children = {
                    Bottom(new TextBlock { Text = "Xem chi tiết ›", Foreground = Ui.Navy, FontSize = 12, FontWeight = FontWeight.SemiBold }),
                    new StackPanel { Spacing = 2, Children = {
                        new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Children = {
                            new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(5), Background = accent, VerticalAlignment = VerticalAlignment.Center },
                            new TextBlock { Text = x.Title, Foreground = Ui.Ink, FontSize = 13, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 200 } } },
                        new TextBlock { Text = x.Value, FontSize = 24, FontWeight = FontWeight.Bold, Foreground = accent },
                        new TextBlock { Text = x.Sub, Foreground = Ui.Muted, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis } } } } }
            }
        };
        ToolTip.SetTip(b, "Xem chi tiết");
        b.Click += (_, _) => x.Open();
        return b;
    }

    static Control Bottom(Control c) { DockPanel.SetDock(c, Dock.Bottom); return c; }

    // ---------- Modal ----------
    static void Show(string title, string? sub, Control body, params Control?[] actions) =>
        App.Main.ShowModal(title, sub, body, actions.Any(x => x is not null) ? Ui.Row(actions) : null);

    static ReportTable Rt(string title, string[] h, IEnumerable<string[]> rows) => new(title, new List<string>(), h, rows.Select(r => r.Cast<object?>().ToArray()).ToList());

    /// <summary>Bảng đơn trong modal: chọn một đơn → chi tiết của đơn đó + nút xử lý hiện ngay bên dưới.</summary>
    void OrderPicker(string title, string? sub, IReadOnlyList<OrderPulseRow> rows, string[] h, Func<OrderPulseRow, string[]> cells,
        Func<OrderPulseRow, Control?> detail, Func<OrderPulseRow, Control?[]> actions, ISet<int>? num = null)
    {
        var detailHost = new ContentControl(); var actHost = new ContentControl();
        OrderPulseRow? sel = null;
        void Pick(OrderPulseRow r)
        {
            sel = r;
            detailHost.Content = detail(r) is { } d ? Ui.Col(Ui.Text($"Chi tiết đơn {r.No} – {r.Product}", null, true), d) : null;
            actHost.Content = Ui.Row(new[] { Ui.Text($"Đơn {r.No}:", null, true) }.Concat(actions(r)).ToArray());
        }
        var grid = new FilterGrid("dash|m|" + title, h, rows.Select(r => new GridRow(cells(r), r)), num, 260,
            onSelect: t => { if (t is OrderPulseRow r && r != sel) Pick(r); }, isSelected: t => t == sel,
            export: rs => Rt(title, h, rs.Select(r => r.C)));
        if (rows.Count > 0) Pick(rows[0]);
        App.Main.ShowModal(title, sub, Ui.Col(grid.View, detailHost), actHost);
    }

    static Button Act(string text, Action a, bool primary = false) => Ui.Btn(text, a, primary);

    void ModalShort(List<OrderPulseRow> rows, OrderPulse p)
    {
        string[] h = { "Đơn", "Mã hàng", "Khách hàng", "Số mã thiếu", "Thiếu", "May được tối đa", "Số bộ đơn" };
        OrderPicker("Đơn đang thiếu NPL", "Thiếu = nhu cầu − đã cấp − tồn khả dụng (như màn Kiểm tra đáp ứng). Chọn một đơn để xem từng mã thiếu.", rows, h,
            o => new[] { o.No, o.Product, o.Customer, Ui.N(o.ShortMaterials), o.ShortText, o.MaxSets is decimal m ? Ui.N(m) : "", Ui.N(o.OrderedSets) },
            o => Ui.Table(X.Reports.OrderAvailability(o.Id, onlyShortage: true), maxHeight: 260),
            o => new Control?[] { Act("Lập phiếu nhập phần thiếu", () => App.Main.Open("Phiếu nhập", new ReceiptScreen(shortForOrder: o.Id)), true),
                Act("Mở Kiểm tra đáp ứng", () => App.Main.Open("Kiểm tra đáp ứng", new CheckScreen(o.Id))) },
            new HashSet<int> { 3, 5, 6 });
        if (p.ShortMaterials.Any(m => m.ShortCombined > m.ShortByOrders) && App.Main.ModalBody is StackPanel body)
        {
            string[] h2 = { "Mã NPL", "Tên", "ĐVT", "Tồn thực tế", "Còn phải cấp (các đơn)", "Thiếu khi tính chung", "Đơn" };
            body.Children.Add(Ui.Text("Tính chung các đơn (nhiều đơn dùng chung một mã)", null, true));
            body.Children.Add(Ui.Table(Rt("NPL thiếu khi tính chung", h2, p.ShortMaterials.Where(m => m.ShortCombined > 0)
                .Select(m => new[] { m.Code, m.Name, m.Unit, Ui.N(m.OnHand), Ui.N(m.RemainingNeed), Ui.N(m.ShortCombined), m.Orders })), maxHeight: 220));
        }
    }

    void ModalCannot(List<OrderPulseRow> rows)
    {
        string[] h = { "Đơn", "Mã hàng", "Số bộ đơn", "May được tối đa", "Hụt (bộ)", "NPL giới hạn" };
        OrderPicker("Không đủ NPL may hết đơn", "May được tối đa = theo cơ cấu size của đơn, từ phần đã cấp + tồn khả dụng (như màn Số bộ tối đa).", rows, h,
            o => new[] { o.No, o.Product, Ui.N(o.OrderedSets), Ui.N(o.MaxSets ?? 0), Ui.N(o.OrderedSets - (o.MaxSets ?? 0)), o.Limiting },
            o => Ui.Table(X.Reports.MaxSets(o.Id).ByOrderMix, maxHeight: 260),
            o => new Control?[] { Act("Lập phiếu nhập phần thiếu", () => App.Main.Open("Phiếu nhập", new ReceiptScreen(shortForOrder: o.Id)), true),
                Act("Mở Số bộ tối đa", () => App.Main.Open("Số bộ tối đa sản xuất được", new ReportScreen("max") { OrderId = o.Id })) },
            new HashSet<int> { 2, 3, 4 });
    }

    void ModalPlaces(OrderPulse p, bool shortOnly)
    {
        var list = p.Places.Where(x => x.Short == shortOnly).ToList();
        string[] h = { "Đơn", "Tổ / nơi nhận", "Số mã", "Chi tiết" };
        var detailHost = new ContentControl();
        PlaceBalanceRow? sel = null;
        void Pick(PlaceBalanceRow r)
        {
            sel = r;
            string[] h2 = { "Mã NPL", "Tên", "ĐVT", "Nhu cầu", "Đã cấp", "Bù hao hụt", "Trả / chuyển đi", shortOnly ? "Thiếu" : "Dư" };
            var lines = X.Issue.Settlement(r.OrderId).Where(s => s.PlaceId == r.PlaceId && (shortOnly ? s.Due < 0 : s.Due > 0))
                .Select(s => new[] { s.Material, s.MaterialName, s.Unit, Ui.N(s.Demand), Ui.N(s.Issued), Ui.N(s.Loss), Ui.N(s.Returned), Ui.N(Math.Abs(s.Due)) });
            detailHost.Content = Ui.Col(Ui.Text($"{r.Place} – đơn {r.Order}", null, true), Ui.Table(h2, lines.Select(l => new GridRow(l)), new HashSet<int> { 3, 4, 5, 6, 7 }, 240));
        }
        var grid = new FilterGrid("dash|m|places" + shortOnly, h, list.Select(x => new GridRow(new[] { x.Order, x.Place, Ui.N(x.Materials), x.Text }, x)), new HashSet<int> { 2 }, 240,
            onSelect: t => { if (t is PlaceBalanceRow r && r != sel) Pick(r); }, isSelected: t => t == sel);
        if (list.Count > 0) Pick(list[0]);
        Show(shortOnly ? "Tổ đang thiếu NPL" : "Tổ đang dư NPL",
            shortOnly ? "Thiếu = nhu cầu (định mức × số bộ đã cấp) − đã cấp − bù + trả (như Cân đối tổ). Bù một nút ở màn Cân đối tổ." : "Dư = đã cấp vượt nhu cầu theo số bộ đã cấp. Trả về kho hoặc chuyển sang đơn khác.",
            Ui.Col(grid.View, detailHost),
            Act(shortOnly ? "Bù phần thiếu (Cân đối tổ)" : "Trả phần dư (Cân đối tổ)", () => App.Main.Go("Cân đối tổ"), true),
            shortOnly ? null : Act("Điều chuyển NPL dư sang đơn khác", () => App.Main.Go("Điều chuyển NPL dư")));
    }

    void ModalLate(List<OrderPulseRow> rows)
    {
        string[] h = { "Đơn", "Mã hàng", "Hạn giao", "Còn (ngày)", "Đã cấp %", "Size chưa cấp đủ" };
        OrderPicker("Quá hạn / sắp hạn giao, chưa cấp đủ", $"Đơn đã quá hạn hoặc còn ≤ {OrderPulseService.DueSoonDays} ngày mà chưa cấp đủ số lượng.", rows.OrderBy(o => o.Due).ToList(), h,
            o => new[] { o.No, o.Product, o.Due is DateTime d ? Ui.D(d) : "", o.Due is DateTime d2 ? Ui.N((decimal)(d2.Date - DateTime.Today).TotalDays) : "", Ui.N(o.IssuedPct), o.SizesText },
            o => Ui.Table(X.Reports.IssueProgress(o.Id), maxHeight: 260),
            o => new Control?[] { Act("Cấp phát", () => App.Main.Open("Cấp phát cho tổ", new IssueScreen(o.Id)), true),
                Act("Mở Tiến độ theo size", () => App.Main.Open("Tiến độ cấp phát theo size", new ReportScreen("progress") { OrderId = o.Id })) },
            new HashSet<int> { 3, 4 });
    }

    void ModalIncomplete(List<OrderPulseRow> rows)
    {
        string[] h = { "Đơn", "Mã hàng", "Khách hàng", "Số bộ đơn" };
        OrderPicker("Đơn thiếu dữ liệu BOM", "Chưa đủ định mức / quy đổi nên chưa tính được nhu cầu NPL, thiếu – đủ và số bộ may được.", rows, h,
            o => new[] { o.No, o.Product, o.Customer, Ui.N(o.OrderedSets) },
            o => Ui.Col(X.Orders.CalculateDemand(o.Id).Issues.Select(i => i.Message).Distinct().Take(30).Select(m => (Control?)Ui.Text("• " + m)).ToArray()),
            o => new Control?[] { Act("Mở BOM & định mức", () => App.Main.Open("BOM & định mức", new BomScreen(X.Q.Orders().First(x => x.Id == o.Id).ProductId)), true),
                Act("Mở đơn hàng", () => App.Main.Open("Đơn hàng", new OrderScreen(o.Id))) },
            new HashSet<int> { 3 });
    }

    void ModalReady(List<OrderPulseRow> rows)
    {
        string[] h = { "Đơn", "Mã hàng", "Khách hàng", "Số bộ đơn" };
        OrderPicker("Đơn chờ quyết toán", "Đã cấp đủ số lượng đơn, không còn phiếu nháp, mọi tổ đã cân đối – quyết toán rồi đóng đơn.", rows, h,
            o => new[] { o.No, o.Product, o.Customer, Ui.N(o.OrderedSets) },
            o => Ui.Table(X.Reports.SettlementReport(o.Id), maxHeight: 260),
            o => new Control?[] { Act("Quyết toán & đóng đơn", () => App.Main.Open("Quyết toán & đóng đơn", new SettleScreen(o.Id)), true) },
            new HashSet<int> { 3 });
    }

    void ModalLoss(DateTime from, DateTime to) =>
        ModalReport("Hao hụt vượt định mức", X.Reports.LossReport(new ReportFilter(from, to, CustomerId: _cust)), "loss");

    static void ModalOver(OrderPulse p)
    {
        string[] h = { "Phiếu", "Đơn", "Tổ / nơi nhận", "Thời điểm", "Lý do cấp vượt" };
        Show("Cấp vượt số lượng đơn", "Phiếu cấp vượt trần số lượng đơn – đã nhập lý do và PIN quản lý.",
            Ui.Table(Rt("Cấp vượt", h, p.OverDocs.Select(x => new[] { x.DocNo, x.Order, x.Place, Ui.DT(x.At), x.Reason })), maxHeight: 420),
            Act("Mở Nhật ký thay đổi", () => App.Main.Go("Nhật ký thay đổi")));
    }

    static void ModalDrafts(List<DocRow> drafts)
    {
        string[] h = { "Phiếu", "Loại", "Đơn", "Nơi nhận", "Khách hàng", "Lập lúc" };
        static string Kind(DocRow d) => d.Type switch { "IN" => "Phiếu nhập", "RETURN" => "Phiếu trả", "OUT" => d.RefDocId is not null ? "Xuất bù" : d.Scope is not null ? "Phiếu cấp" : "Xuất khác", _ => "Điều chỉnh" };
        Show("Phiếu nháp chờ xác nhận", "Phiếu nháp chưa ghi sổ: chưa đổi tồn nhưng đang giữ chỗ số lượng. Xác nhận hoặc xóa ở màn Việc cần làm.",
            Ui.Table(Rt("Phiếu nháp", h, drafts.Select(d => new[] { d.DocNo, Kind(d), d.OrderNo, d.IssuePlace, d.CustomerCode, Ui.DT(d.CreatedAt) })), maxHeight: 420),
            Act("Mở Việc cần làm", () => App.Main.Go("Việc cần làm"), true));
    }

    static void ModalReport(string title, ReportTable t, string kind) =>
        Show(title, string.Join(" · ", t.Filters), Ui.Table(t, maxHeight: 440),
            Act("Mở báo cáo đầy đủ", () => App.Main.Go(ReportScreen.Kinds.First(k => k.Id == kind).Title)));
}
