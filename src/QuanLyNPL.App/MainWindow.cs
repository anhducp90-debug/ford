using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using QuanLyNPL.App.Screens;
using QuanLyNPL.Core;

namespace QuanLyNPL.App;

/// <param name="Hidden">Không hiện ở menu trái (vẫn mở được từ cảnh báo / nút / tra cứu); hiện tạm khi đang mở.</param>
/// <param name="Feature">Tính năng cần có (gói tính năng, bản Khách hàng); null = theo phân hệ; "" = luôn dùng được.</param>
public sealed record NavItem(string Title, Func<Screen> Make, bool Hidden = false, string? Feature = null);
/// <param name="Feature">Tính năng của cả phân hệ (Core / Kho NPL / Kho TP); null = luôn dùng được.</param>
public sealed record Module(string Title, NavItem[] Items, string Icon = "", string? Feature = null)
{
    public string? FeatureOf(NavItem i) => i.Feature is "" ? null : i.Feature ?? Feature;
}

public sealed class MainWindow : Window
{
    static NavItem R(string id, bool hidden = false, string? feature = null) => new(ReportScreen.Kinds.First(k => k.Id == id).Title, () => new ReportScreen(id), hidden, feature);
    const string Core = QuanLyNPL.Data.Features.Core, Npl = QuanLyNPL.Data.Features.Npl, Tp = QuanLyNPL.Data.Features.Tp;

    /// <summary>
    /// Kiến trúc menu theo phân hệ nghiệp vụ kho NPL (cùng cây cho hai bản; bản Khách hàng xem danh mục định mức, nhận từ gói cấu hình).
    /// Mỗi chức năng chỉ có một mục; tên mục giữ nguyên để Go/Open và kiểm thử tìm theo tên.
    /// </summary>
    public static Module[] Modules => Edition.IsLite ? _lite ??= BuildLite() : Edition.IsAdmin ? _admin ??= Build() : _full ??= Build();
    static Module[]? _full, _admin, _lite;

    /// <summary>
    /// Màn gom thẻ con: mục menu → các thẻ (mỗi thẻ là một màn gốc, mục ẩn cùng phân hệ). Mở một thẻ từ nút liên kết (Go / Open)
    /// thì mở màn gom đúng thẻ đó – menu không mọc thêm mục.
    /// </summary>
    public const string BalanceHub = "Dư – thiếu của tổ";
    public static readonly (string Host, string Subtitle, string[] Tabs)[] Hubs =
    {
        (BalanceHub, "Sau khi cấp: tổ nào dư thì trả kho hoặc chuyển đơn khác, tổ nào thiếu thì bù, tổ làm không kịp thì thu hồi việc.",
            new[] { "Cân đối tổ", ReturnScreen.TabTra, ReturnScreen.TabBoSung, ReturnScreen.TabThuHoi, SurplusScreen.ScreenTitle }),
        ("Xuất khác & điều chuyển", "Chứng từ NPL không theo đơn: xuất khác (mẫu, hủy, trả khách) và chuyển NPL giữa khách hàng.",
            new[] { "Xuất khác", "Chuyển NPL giữa khách hàng" }),
        ("Khách hàng & nơi nhận", "Khách hàng, nơi xuất / nơi nhận (kho, tổ cắt, chuyền may…) và nhà cung cấp.",
            new[] { "Khách hàng", "Nơi xuất / Nơi nhận", "Nhà cung cấp" }),
        ("Mã hàng & size", "Lưới size, mã hàng và chủng loại trong bộ – khai báo theo đúng thứ tự từ trái sang phải.", new[] { "Lưới size", "Mã hàng", "Chủng loại" }),   // UX-06 (mục 78): thứ tự phải làm
        ("NPL & định mức", "Danh mục nguyên phụ liệu, BOM định mức theo chủng loại / size và định mức một bộ.", new[] { "Nguyên phụ liệu", "BOM & định mức", "Định mức một bộ" }),
    };

    /// <summary>Màn gom chứa thẻ <paramref name="tab"/> (null nếu không thuộc màn gom nào của bản đang chạy).</summary>
    public static string? HubOf(string tab) => Hubs.FirstOrDefault(h => h.Tabs.Contains(tab) && FindItem(h.Host) is not null).Host;

    static NavItem Hub(string host, string? feature = null)
    {
        var h = Hubs.First(x => x.Host == host);
        return new(host, () => new TabsScreen(host, h.Subtitle, h.Tabs.Where(t => FindItem(t) is not null).ToArray()), false, feature);
    }

    /// <summary>Tìm mục menu theo tên (kể cả mục ẩn).</summary>
    public static (Module Module, NavItem Item)? FindItem(string title)
    {
        foreach (var m in Modules) foreach (var i in m.Items) if (i.Title == title) return (m, i);
        return null;
    }

    /// <summary>Bản Lite – Kho thành phẩm: chỉ đơn hàng, kho thành phẩm, thiết lập mã hàng, hệ thống. Tên mục trùng bản full để dùng chung màn hình.</summary>
    static Module[] BuildLite() => new[]
    {
        new Module("Tổng quan", new NavItem[] { new("Việc cần làm", () => new HomeScreen()), new("Tiến độ đóng gói", () => new FgDashboardScreen()), new(DailyScreen.ScreenTitle, () => new DailyScreen()) }, "home"),
        new Module("Đơn hàng", new NavItem[] { new("Đơn hàng", () => new OrderScreen()), new(OrderDetailScreen.ScreenTitle, () => new OrderDetailScreen(), true), new("Điều chỉnh đơn", () => new AdjustScreen()) }, "orders"),
        new Module("Kho thành phẩm", new NavItem[] { new("Nhập thành phẩm", () => new FgReceiptScreen()), new("Đóng thùng / kiện", () => new FgPackScreen()),
            new("Xuất thành phẩm", () => new FgShipScreen()), new("Tồn thành phẩm", () => new FgStockScreen()), new("Báo cáo thành phẩm", () => new FgReportScreen()) }, "box"),
        new Module("Thiết lập", new NavItem[] { Hub("Khách hàng & nơi nhận"), Hub("Mã hàng & size"),
            new("Khách hàng", () => new CustomerScreen(), true), new("Nơi xuất / Nơi nhận", () => new PlaceScreen(), true),
            new("Mã hàng", () => new ProductScreen(), true), new("Chủng loại", () => new VariantScreen(), true), new("Lưới size", () => new GridScreen(), true) }, "catalog"),
        new Module("Hệ thống", new NavItem[] { new("Sao lưu / Phục hồi", () => new BackupScreen()), new("Bảo mật & khóa PIN", () => new SecurityScreen()),
            new("Nhật ký thay đổi", () => new AuditScreen()), new("Dọn dữ liệu", () => new PurgeScreen()) }, "admin"),
    };

    /// <summary>
    /// Menu theo trình tự công việc: Tổng quan → Đơn hàng → Kho NPL → Kho thành phẩm → Báo cáo → Thiết lập → Hệ thống.
    /// Mỗi phân hệ chỉ giữ việc làm hằng ngày; báo cáo ít dùng ở Thư viện báo cáo; danh mục cùng chủ đề gom thành thẻ con.
    /// Mục ẩn vẫn mở được bằng tên (nút liên kết, cảnh báo, tra cứu, kiểm thử).
    /// </summary>
    static Module[] Build() => new[]
    {
        new Module("Tổng quan", new NavItem[] { new("Việc cần làm", () => new HomeScreen()), new("Tổng quan đơn hàng & NPL", () => new DashboardScreen(), true, Npl),
            new(PhoneScreen.ScreenTitle, () => new PhoneScreen(), Edition.IsAdmin, ""), new(DailyScreen.ScreenTitle, () => new DailyScreen()), new("Tra cứu nhanh", () => new SearchScreen(), true) }, "home", Core),
        // Vòng đời đơn: lập đơn → kiểm tra đủ NPL → điều chỉnh → quyết toán & đóng.
        new Module("Đơn hàng", new NavItem[] { new("Đơn hàng", () => new OrderScreen()), new(OrderDetailScreen.ScreenTitle, () => new OrderDetailScreen(), true), new("Kiểm tra đáp ứng", () => new CheckScreen(), Feature: Npl),
            new("Điều chỉnh đơn", () => new AdjustScreen()), new("Quyết toán & đóng đơn", () => new SettleScreen(), Feature: Npl) }, "orders", Core),
        // Kho NPL theo dòng NPL: nhận → cấp cho tổ → xử lý dư / thiếu của tổ → kiểm kê; chứng từ khác gom một mục.
        new Module("Kho NPL", new NavItem[] { new("Phiếu nhập", () => new ReceiptScreen()), new("Cấp phát cho tổ", () => new IssueScreen()), Hub(BalanceHub),
            new("Kiểm kê & điều chỉnh tồn", () => new CountScreen()), Hub("Xuất khác & điều chuyển"),
            new("Xuất khác", () => new OtherOutScreen(), true), new("Chuyển NPL giữa khách hàng", () => new TransferScreen(), true), 
            new("Cân đối tổ", () => new BalanceScreen(), true), new(ReturnScreen.TabTra, () => new ReturnScreen(ReturnScreen.Tab.Tra), true), new(ReturnScreen.TabBoSung, () => new ReturnScreen(ReturnScreen.Tab.BoSung), true),
            new(ReturnScreen.TabThuHoi, () => new ReturnScreen(ReturnScreen.Tab.ThuHoi), true), new(SurplusScreen.ScreenTitle, () => new SurplusScreen(), true) }, "in", Npl),
        new Module("Kho thành phẩm", new NavItem[] { new("Tiến độ đóng gói", () => new FgDashboardScreen()), new("Nhập thành phẩm", () => new FgReceiptScreen()),
            new("Đóng thùng / kiện", () => new FgPackScreen()), new("Xuất thành phẩm", () => new FgShipScreen()), new("Tồn thành phẩm", () => new FgStockScreen()) }, "box", Tp),
        // Báo cáo dùng hằng ngày + thư viện; các báo cáo còn lại là mục ẩn (mở từ thư viện / nút liên kết).
        new Module("Báo cáo", new NavItem[] { R("stock", false, Npl), R("inout", false, Npl), R("card", false, Npl), new(ReportLibraryScreen.ScreenTitle, () => new ReportLibraryScreen(), Feature: ""),
            R("hist", true, Npl), R("receipt", true, Npl), R("issue", true, Npl), R("low", true, Npl), R("group", true, Npl), R("over", true, Npl), R("slow", true, Npl), R("supplier", true, Npl),
            R("progress", true, Npl), R("place", true, Npl), R("cust", true, Npl), R("loss", true, Npl), new("Sổ dư thiếu theo phiếu cấp", () => new CarryScreen(), true, Npl), R("max", true, Npl), R("demand", true, Npl), R("fulfil", true, Npl),
            new("Báo cáo thành phẩm", () => new FgReportScreen(), true, Tp), R("cfg", true, Core) }, "chart", Core),
        new Module("Thiết lập", new NavItem[] { Hub("Khách hàng & nơi nhận"), Hub("Mã hàng & size"), Hub("NPL & định mức", Npl), new("Gói cấu hình mã hàng", () => new ConfigScreen(), Feature: ""),
            new("Khách hàng", () => new CustomerScreen(), true), new("Nơi xuất / Nơi nhận", () => new PlaceScreen(), true), new("Nhà cung cấp", () => new SupplierScreen(), true, Npl),
            new("Mã hàng", () => new ProductScreen(), true), new("Chủng loại", () => new VariantScreen(), true), new("Lưới size", () => new GridScreen(), true),
            new("Nguyên phụ liệu", () => new MaterialScreen(), true, Npl), new("BOM & định mức", () => new BomScreen(), true, Npl), R("norm", true, Npl) }, "catalog", Core),
        new Module("Hệ thống", new NavItem[] { new("Sao lưu / Phục hồi", () => new BackupScreen()), new("Bảo mật & khóa PIN", () => new SecurityScreen()),
            new("Khóa sổ & kiểm tra dữ liệu", () => new ControlScreen(), Feature: Npl), new("Nhật ký thay đổi", () => new AuditScreen()), new("Dọn dữ liệu", () => new PurgeScreen()) }, "admin"),
    };

    /// <summary>Bộ icon nét (24×24) thống nhất cho menu.</summary>
    static readonly Dictionary<string, string> Icons = new()
    {
        ["home"] = "M4,11 L12,4 L20,11 M6,9.5 V20 H18 V9.5 M10,20 V14 H14 V20",
        ["catalog"] = "M9,6 H20 M9,12 H20 M9,18 H20 M4,5 H6 V7 H4 Z M4,11 H6 V13 H4 Z M4,17 H6 V19 H4 Z",
        ["in"] = "M12,3 V14 M7.5,9.5 L12,14 L16.5,9.5 M4,16 V20 H20 V16",
        ["out"] = "M12,14 V3 M7.5,7.5 L12,3 L16.5,7.5 M4,16 V20 H20 V16",
        ["chart"] = "M4,20 H20 M7,17 V11 M12,17 V6 M17,17 V9",
        ["check"] = "M6,4 H18 V20 H6 Z M9,10 L11,12 L15,8 M9,16 H15",
        ["orders"] = "M7,5 H17 V21 H7 Z M10,3 H14 V6 H10 Z M10,11 H14 M10,15 H14",
        ["ruler"] = "M3.5,16.5 L16.5,3.5 L20.5,7.5 L7.5,20.5 Z M8,12 L10,14 M11,9 L13,11 M14,6 L16,8",
        ["box"] = "M4,8 L12,4 L20,8 V17 L12,21 L4,17 Z M4,8 L12,12 L20,8 M12,12 V21 M8,6 L16,10",
        ["report"] = "M6,3 H14 L18,7 V21 H6 Z M14,3 V7 H18 M9,12 H15 M9,16 H15",
        ["menu"] = "M4,7 H20 M4,12 H20 M4,17 H14",
        ["lock"] = "M7,11 V8 A5,5 0 0 1 17,8 V11 M5.5,11 H18.5 V20 H5.5 Z M12,14.5 V16.5",
        ["keys"] = "M3.5,7 H20.5 V17 H3.5 Z M7,10.5 H8 M10.5,10.5 H11.5 M14,10.5 H15 M17,10.5 H17.5 M7.5,13.5 H16.5",
        ["bell"] = "M6,16 V11 A6,6 0 0 1 18,11 V16 L19.5,18 H4.5 Z M10,20.5 H14",
        ["search"] = "M10.5,4 A6.5,6.5 0 1 1 10.49,4 Z M15.5,15.5 L20,20",
        ["user"] = "M12,4 A4,4 0 1 1 11.99,4 Z M4.5,20.5 A7.5,6 0 0 1 19.5,20.5",
        ["calendar"] = "M5,6 H19 V20 H5 Z M5,10 H19 M9,4 V7.5 M15,4 V7.5 M8.5,13.5 H9.5 M11.5,13.5 H12.5 M14.5,13.5 H15.5 M8.5,16.5 H9.5 M11.5,16.5 H12.5",
        ["admin"] = "M4,7 H13 M17,7 H20 M15,5 V9 M4,12 H7 M11,12 H20 M9,10 V14 M4,17 H15 M19,17 H20 M17,15 V19",
    };

    public static Control NavIcon(string key, IBrush brush, double size = 18) => new Avalonia.Controls.Shapes.Path
    {
        Data = Geometry.Parse(Icons.GetValueOrDefault(key, Icons["report"])), Stroke = brush, StrokeThickness = 1.8, Width = size, Height = size, Stretch = Stretch.Uniform,
        StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round, VerticalAlignment = VerticalAlignment.Center
    };

    readonly StackPanel _nav = new() { Spacing = 2, Margin = new Thickness(10, 6, 10, 12) };
    readonly TextBlock _brandSub = new() { Foreground = Ui.Muted, FontSize = 11.5 };
    readonly TextBlock _operator = new() { Foreground = Ui.Navy, FontSize = 12.5, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock _company = new() { Foreground = Ui.Muted, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly Border _chip = new() { CornerRadius = new CornerRadius(20), Padding = new Thickness(10, 3), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(18, 4, 0, 10),
        Child = new TextBlock { FontSize = 10.5, FontWeight = FontWeight.Bold } };

    /// <summary>Tên bản trên menu trái (theo bản đang chạy).</summary>
    public void RefreshBrand()
    {
        _brandSub.Text = Edition.Sub;
        _chip.Background = Edition.IsAdmin ? Brush.Parse("#FCF1E1") : Ui.TealSoft;
        var t = (TextBlock)_chip.Child!;
        t.Text = Edition.ShortLabel; t.Foreground = Edition.IsAdmin ? Brush.Parse("#A65A06") : Ui.TealDark;
        _operator.Text = string.IsNullOrWhiteSpace(App.X.Company.Operator) ? "Chưa đặt người vận hành" : App.X.Company.Operator;
        _company.Text = string.IsNullOrWhiteSpace(App.X.Company.Name) ? "Chưa đặt tên đơn vị" : App.X.Company.Name;
    }

    readonly TextBlock _crumbMod = new() { Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center, FontSize = 13 };
    readonly TextBlock _crumbItem = new() { Foreground = Ui.Navy, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly ContentControl _content = new();
    readonly TextBlock _crumbSep = new() { Text = "/", Foreground = Ui.LineStrong, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _status = new() { Margin = new Thickness(8, 6, 20, 6), FontSize = 12.5, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    readonly Border _statusDot = new() { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Margin = new Thickness(20, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    readonly Panel _lockLayer = new()
    {
        Background = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Color.Parse("#14213D"), 0), new GradientStop(Color.Parse("#1F3A68"), 0.6), new GradientStop(Color.Parse("#0B6F67"), 1) }
        }
    };
    int _mod = 0, _item = 0;
    /// <summary>Phân hệ / mục đang mở (kiểm thử).</summary>
    public int CurrentModule => _mod; public int CurrentItem => _item;
    AutoLock _autoLock;
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(5) };

    public MainWindow()
    {
        Title = Edition.Name;
        try { Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://QuanLyNPL/app.ico"))); } catch (Exception ex) { Log.Error("Icon", ex); }
        Width = 1280; Height = 820; MinWidth = 900; MinHeight = 600;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Ui.Bg;
        FontSize = 13.5;

        FontFamily = Ui.AppFont;

        // Thanh trên: vị trí hiện tại + tra cứu + khóa
        var lockBtn = TopIcon("lock", "Khóa ngay", Lock);
        ToolTip.SetTip(lockBtn, "Khóa ngay (Ctrl+L) – cần PIN để mở");
        var keysBtn = TopIcon("keys", "Phím tắt", ShowShortcuts);
        ToolTip.SetTip(keysBtn, "Bảng phím tắt thao tác nhanh (F1)");
        var toggle = new Button { Content = NavIcon("menu", Ui.Navy, 18), Padding = new Thickness(8, 6), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, Classes = { "ghost" } };
        ToolTip.SetTip(toggle, "Thu gọn / mở rộng menu");
        toggle.Click += (_, _) => { var want = !_collapsed; _userMenu = want == AutoCollapse ? null : want; ApplyScale(); };
        _bell.Click += (_, _) => Go("Việc cần làm");
        ToolTip.SetTip(_bell, "Phiếu nháp và phiếu từ điện thoại chờ xác nhận – mở Việc cần làm");
        var topbar = new Border
        {
            Background = Ui.Surface, BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(20, 9),
            Child = new DockPanel
            {
                Children =
                {
                    Dock(lockBtn, Avalonia.Controls.Dock.Right),
                    Dock(keysBtn, Avalonia.Controls.Dock.Right),
                    Dock(_bell, Avalonia.Controls.Dock.Right),
                    Dock(_search, Avalonia.Controls.Dock.Right),
                    Crumbs(toggle)
                }
            }
        };

        // Menu trái nền navy: logo, phân hệ (mở mục của phân hệ đang chọn), đường dẫn dữ liệu
        var logo = new Border
        {
            Background = Brushes.White, CornerRadius = new CornerRadius(10), Width = 38, Height = 38, Padding = new Thickness(4), VerticalAlignment = VerticalAlignment.Center,
            BorderBrush = Ui.Line, BorderThickness = new Thickness(1),
            Child = LogoImage()
        };
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(18, 18, 12, 6), Children = {
            logo,
            new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = {
                new TextBlock { Inlines = new Avalonia.Controls.Documents.InlineCollection {
                    new Avalonia.Controls.Documents.Run("Garment") { Foreground = Ui.Navy },
                    new Avalonia.Controls.Documents.Run("Stock") { Foreground = Ui.TealDark } }, FontSize = 18, FontWeight = FontWeight.Bold, LetterSpacing = -0.3 },
                _brandSub } } } };
        var chip = _chip;
        // Đường dẫn tệp dữ liệu chỉ hiện ở màn Sao lưu – không để lộ ở thanh bên
        _brandText = (Control)brand.Children[1]; _brand = brand;
        // chân menu: người vận hành + đơn vị (biết ngay ai đang lập phiếu)
        var avatar = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Background = Ui.Navy, VerticalAlignment = VerticalAlignment.Center,
            Child = NavIcon("user", Brushes.White, 15) };
        _foot = new Border { BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(16, 10),
            Child = new DockPanel { Children = { Dock(avatar, Avalonia.Controls.Dock.Left),
                new StackPanel { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { _operator, _company } } } } };
        ToolTip.SetTip(_foot, "Người vận hành – in dưới chữ ký Người lập (đổi ở Thiết lập › Nơi xuất / Nơi nhận)");
        var side = new DockPanel { Children = { Dock(brand, Avalonia.Controls.Dock.Top), Dock(chip, Avalonia.Controls.Dock.Top), Dock(_foot, Avalonia.Controls.Dock.Bottom),
            new ScrollViewer { Content = _nav } } };
        var left = new Border { Width = 248, Background = Brush.Parse("#FBFAF7"), BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 0, 1, 0), Child = side };
        _left = left;
        PropertyChanged += (_, e) => { if (e.Property == ClientSizeProperty) ApplyScale(); };
        DockPanel.SetDock(_statusFile, Avalonia.Controls.Dock.Right);
        DockPanel.SetDock(_statusDot, Avalonia.Controls.Dock.Left);
        var statusBar = new Border { Background = Ui.Surface, BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 1, 0, 0), MinHeight = 32, Child = new DockPanel { Children = { _statusFile, _statusDot, _status } } };
        var work = new DockPanel { Background = Ui.Bg };
        DockPanel.SetDock(topbar, Avalonia.Controls.Dock.Top); DockPanel.SetDock(_lockBar, Avalonia.Controls.Dock.Top); DockPanel.SetDock(statusBar, Avalonia.Controls.Dock.Bottom);
        work.Children.Add(topbar); work.Children.Add(_lockBar); work.Children.Add(statusBar); work.Children.Add(_content);
        var main = new DockPanel();
        DockPanel.SetDock(left, Avalonia.Controls.Dock.Left);
        main.Children.Add(left); main.Children.Add(work);

        _main = main;
        _scaleHost.Child = new Panel { Children = { main, _modalLayer, _lockLayer } };
        _modalLayer.PointerPressed += (_, e) => { if (e.Source == _modalLayer) CloseModal(); };   // bấm ra ngoài khung = đóng
        Content = _scaleHost;

        _autoLock = new AutoLock(TimeSpan.FromMinutes(App.X.Pin.IdleMinutes), () => DateTime.Now);
        AddHandler(PointerPressedEvent, (_, _) => _autoLock.Touch(), RoutingStrategies.Tunnel, true);
        AddHandler(PointerMovedEvent, (_, _) => _autoLock.Touch(), RoutingStrategies.Tunnel, true);
        AddHandler(KeyDownEvent, (_, _) => _autoLock.Touch(), RoutingStrategies.Tunnel, true);
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.K && e.KeyModifiers.HasFlag(KeyModifiers.Control) && !_lockLayer.IsVisible) { e.Handled = true; _search.Focus(); _search.SelectAll(); }
            if (e.Key == Key.Escape && ModalOpen) { e.Handled = true; CloseModal(); }
            if (!_lockLayer.IsVisible && !e.Handled && (Shortcut(e.Key, e.KeyModifiers) || KeyNav.Handle(e))) e.Handled = true;
        }, RoutingStrategies.Tunnel);
        _search.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            var t = _search.Text ?? "";
            var hits = App.X.Q.Search(t);
            if (hits.Count == 1) Ui.Try(() => SearchScreen.Go(hits[0])); else Open("Tra cứu nhanh", new SearchScreen(t));
        };
        _timer.Tick += (_, _) =>
        {
            if (!_lockLayer.IsVisible && _autoLock.Tick()) ShowLock();
            try { App.X.DailyBackup(); } catch (Exception ex) { Log.Error("DailyBackup", ex); }   // chạy qua đêm: sang ngày mới tự sao lưu
        };
        _timer.Start();

        Status("Sẵn sàng.", "muted");
        RefreshMachineLock();
        // Dữ liệu còn trống (mới cài) → mở Việc cần làm: thấy các bước thiết lập ban đầu
        _item = Math.Max(0, Array.FindIndex(Modules[0].Items, i => i.Title == "Việc cần làm"));   // mở máy: biết ngay việc dở dang, việc cần làm
        if (Edition.IsLite) { _bell.IsVisible = false; _search.IsVisible = false; }   // bản Lite: không có phiếu NPL nháp / tra cứu NPL
        Navigate(_mod, _item);
        ShowLock();
    }

    Control _main = null!;   // khung làm việc (menu + màn hình): khóa PIN thì tắt hẳn – Tab / phím tắt không với tới được

    /// <summary>Thao tác trong hộp thoại cũng tính là đang dùng (không tự khóa khi đang gõ lý do, mã khôi phục…).</summary>
    public void TouchIdle() => _autoLock.Touch();

    /// <summary>Hộp thoại thuộc cửa sổ chính: thao tác trong đó tính là đang dùng (tự khóa không bắt đầu đếm).</summary>
    public static void TrackIdle(Window w)
    {
        w.AddHandler(PointerPressedEvent, (_, _) => App.Main?.TouchIdle(), RoutingStrategies.Tunnel, true);
        w.AddHandler(KeyDownEvent, (_, _) => App.Main?.TouchIdle(), RoutingStrategies.Tunnel, true);
    }

    readonly Border _lockBar = new() { Background = Ui.BadSoft, BorderBrush = Ui.Bad, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(16, 6), IsVisible = false };

    /// <summary>Thanh báo CHỈ XEM (dữ liệu có gói cấu hình không cấp cho máy này). Gọi lại sau khi cài gói / phục hồi dữ liệu.</summary>
    public void RefreshMachineLock()
    {
        _lockBar.IsVisible = QuanLyNPL.Data.MachineLock.ViewOnly;
        if (!_lockBar.IsVisible) { _lockBar.Child = null; return; }
        var go = Ui.Btn("Mở Gói cấu hình mã hàng", () => Go("Gói cấu hình mã hàng"));
        DockPanel.SetDock(go, Avalonia.Controls.Dock.Right);
        _lockBar.Child = new DockPanel { Children = { go, new TextBlock { Text = "CHỈ XEM – " + QuanLyNPL.Data.MachineLock.Reason + " Gửi Mã máy cho nhà cung cấp để nhận gói cấp cho máy này.",
            Foreground = Ui.Bad, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) } } };
    }

    /// <summary>Đường dẫn trên thanh trên: phần còn lại sau ô tra cứu; cửa sổ hẹp thì rút gọn tên màn ("…"), không chồng lên ô tra cứu.</summary>
    Control Crumbs(Control toggle)
    {
        var d = new DockPanel { VerticalAlignment = VerticalAlignment.Center, ClipToBounds = true };
        foreach (var c in new[] { toggle, _crumbMod, _crumbSep }) { c.Margin = new Thickness(0, 0, 8, 0); DockPanel.SetDock(c, Avalonia.Controls.Dock.Left); d.Children.Add(c); }
        _crumbItem.HorizontalAlignment = HorizontalAlignment.Left; d.Children.Add(_crumbItem);
        return d;
    }

    readonly TextBox _search = new() { Width = 360, Watermark = "Tra cứu đơn, NPL, phiếu, hóa đơn…   Ctrl+K", Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
        Background = Ui.Surface2, CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 7), BorderBrush = Ui.Line,
        InnerLeftContent = new Border { Padding = new Thickness(10, 0, 0, 0), Child = NavIcon("search", Ui.Muted, 15) } };

    static Control LogoImage()
    {
        try { return new Image { Source = new Avalonia.Media.Imaging.Bitmap(Avalonia.Platform.AssetLoader.Open(new Uri("avares://QuanLyNPL/logo-mark.png"))) }; }
        catch (Exception ex) { Log.Error("Logo", ex); return new TextBlock { Text = "GS", FontWeight = FontWeight.Bold, Foreground = Ui.Navy, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; }
    }

    static Control Dock(Control c, Avalonia.Controls.Dock d) { DockPanel.SetDock(c, d); return c; }

    readonly LayoutTransformControl _scaleHost = new();
    Border? _left;

    /// <summary>Tỉ lệ hiển thị theo kích thước màn hình (hoặc theo thiết lập): màn hình lớn phóng to chữ và ô nhập; menu trái co theo bề rộng.</summary>
    public double Scale { get; private set; } = 1;
    public void ApplyScale()
    {
        var w = ClientSize.Width;
        var set = App.X.Company.UiScale;
        Scale = set != "auto" && double.TryParse(set, out var pct) ? Math.Clamp(pct / 100, 0.8, 1.6)
            : w < 1450 ? 1.0 : w < 1750 ? 1.1 : w < 2300 ? 1.2 : 1.4;
        _scaleHost.LayoutTransform = Math.Abs(Scale - 1) < 0.001 ? null : new ScaleTransform(Scale, Scale);
        var effective = w / Scale;
        _wide = effective >= 1560;
        var was = _collapsed; _collapsed = _userMenu ?? AutoCollapse;
        if (was != _collapsed && _nav.Children.Count > 0) RenderNav();
        if (_left is not null) _left.Width = _collapsed ? RailWidth : effective < 1200 ? 220 : effective >= 1600 ? 264 : 248;
        _search.Width = effective < 1200 ? 250 : 360;   // cửa sổ hẹp: ô tra cứu ngắn lại, chừa chỗ cho đường dẫn
        _search.Watermark = effective < 1200 ? "Tra cứu đơn, phiếu…   Ctrl+K" : "Tra cứu đơn, NPL, phiếu, hóa đơn…   Ctrl+K";
        if (_brandText is not null) _brandText.IsVisible = !_collapsed;
        if (_brand is not null) _brand.Margin = _collapsed ? new Thickness(19, 14, 8, 6) : new Thickness(18, 18, 12, 6);
        _chip.IsVisible = !_collapsed;
        if (_foot is not null) _foot.IsVisible = !_collapsed;
    }

    const double RailWidth = 78;
    /// <summary>Người dùng tự thu / mở menu (null = tự động: màn nhập liệu trên cửa sổ hẹp thì thu gọn).</summary>
    bool? _userMenu; bool _wide;
    bool AutoCollapse => !_wide && _content.Content is Screen { Wider: true };
    bool _collapsed; Control? _brandText; StackPanel? _brand; Border? _foot;

    /// <summary>Nút biểu tượng trên thanh trên (nét mảnh) kèm chữ ngắn.</summary>
    static Button TopIcon(string icon, string text, Action click)
    {
        var b = new Button { Classes = { "ghost" }, Padding = new Thickness(10, 6), Margin = new Thickness(2, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Children = { NavIcon(icon, Ui.Navy, 16), new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, FontSize = 13 } } } };
        b.Click += (_, _) => click();
        return b;
    }
    readonly Button _bell = new() { Padding = new Thickness(10, 6), Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center, Classes = { "ghost" } };
    public bool MenuCollapsed => _collapsed;

    /// <summary>Số phiếu nháp chờ xác nhận (chuông thông báo trên thanh trên).</summary>
    void RefreshBell()
    {
        var n = Convert.ToInt32(QuanLyNPL.Data.Db.Scalar(App.X.C, "SELECT (SELECT COUNT(*) FROM stock_doc WHERE status='DRAFT')+(SELECT COUNT(*) FROM phone_doc WHERE status='WAIT')"));
        _bell.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = {
            NavIcon("bell", Ui.Navy, 16),
            new Border { Background = n > 0 ? Ui.Warn : Ui.Line, CornerRadius = new CornerRadius(9), Padding = new Thickness(7, 1), Child = new TextBlock { Text = n.ToString(), Foreground = n > 0 ? Brushes.White : Ui.Muted, FontSize = 12, FontWeight = FontWeight.SemiBold } } } };
    }

    /// <summary>Áp dụng thời gian tự khóa mới ngay (khi đang mở khóa).</summary>
    public void ResetIdle()
    {
        if (IsLocked) return;
        _autoLock = new AutoLock(TimeSpan.FromMinutes(App.X.Pin.IdleMinutes), () => DateTime.Now);
        _autoLock.Unlock();
    }

    public string StatusText => _status.Text ?? "";

    /// <summary>Điện thoại vừa gửi phiếu / vừa ghép: báo và vẽ lại màn Phiếu từ điện thoại nếu đang mở (không đụng khi đang sửa số).</summary>
    public void PhoneChanged(int added)
    {
        RefreshBell();
        var open = _content.Content as PhoneScreen;
        open?.Arrived();
        if (added <= 0) return;
        if (open is not null) Status($"Vừa nhận {added} phiếu từ điện thoại.", "ok");
        else StatusAction($"Vừa nhận {added} phiếu từ điện thoại, chờ xác nhận.", ("Mở phiếu từ điện thoại", () => { Go(PhoneScreen.ScreenTitle); return Task.CompletedTask; }));
    }

    readonly StackPanel _statusFile = new() { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 2, 12, 2), IsVisible = false };

    /// <summary>Thông báo đã lưu tệp + nút Mở tệp / Mở thư mục.</summary>
    public void StatusFile(string text, string path)
    {
        Status(text, "ok");
        static void Run(string p) { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(p) { UseShellExecute = true }); } catch (Exception ex) { Log.Error("Mở tệp", ex); } }
        _statusFile.Children.Clear();
        _statusFile.Children.Add(Ui.Btn("Mở tệp", () => Run(path)));
        _statusFile.Children.Add(Ui.Btn("Mở thư mục", () => Run(Path.GetDirectoryName(path)!)));
        _statusFile.IsVisible = true;
        LastFile = path;
    }
    /// <summary>Thông báo kèm nút việc tiếp theo (vd. "In phiếu vừa lập") – không phải tìm lại phiếu trong danh sách.</summary>
    public void StatusAction(string text, params (string Label, Func<Task> Act)[] actions)
    {
        Status(text, "ok");
        _statusFile.Children.Clear();
        foreach (var (label, act) in actions) { var b = Ui.BtnAsync(label, act); b.Classes.Add("status-action"); _statusFile.Children.Add(b); }
        _statusFile.IsVisible = actions.Length > 0;
    }

    /// <summary>Tệp vừa lưu gần nhất (kiểm thử).</summary>
    public string? LastFile { get; private set; }

    public void Status(string text, string kind)
    {
        _statusFile.IsVisible = false;
        _status.Text = text;
        _status.Foreground = kind switch { "ok" => Ui.Ok, "bad" => Ui.Bad, "warn" => Ui.Warn, _ => Ui.Muted };
        _status.FontWeight = kind is "ok" or "bad" or "warn" ? FontWeight.SemiBold : FontWeight.Normal;
        _statusDot.Background = kind switch { "ok" => Ui.Ok, "bad" => Ui.Bad, "warn" => Ui.Warn, _ => Ui.LineStrong };
    }

    // ---------- Cửa sổ nổi (modal) trong màn hình: chi tiết cảnh báo, không rời màn đang xem ----------
    readonly Border _modalLayer = new() { Background = new SolidColorBrush(Color.Parse("#8C0B1A2C")), IsVisible = false };
    public bool ModalOpen => _modalLayer.IsVisible;
    public string? ModalTitle { get; private set; }
    /// <summary>Thân modal đang mở (kiểm thử).</summary>
    public Control? ModalBody { get; private set; }

    /// <summary>Mở modal: tiêu đề, mô tả ngắn, nội dung (bảng chi tiết), hàng nút xử lý. Đóng bằng ✕, Esc hoặc bấm ra ngoài khung.</summary>
    public void ShowModal(string title, string? subtitle, Control body, Control? actions = null)
    {
        ModalTitle = title; ModalBody = body;
        var close = new Button { Content = "✕", FontSize = 16, Padding = new Thickness(10, 4), Background = Brushes.Transparent, BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Top };
        ToolTip.SetTip(close, "Đóng (Esc)");
        close.Click += (_, _) => CloseModal();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(close, Avalonia.Controls.Dock.Right); head.Children.Add(close);
        head.Children.Add(new StackPanel { Spacing = 4, Children = { Ui.H3(title), subtitle is null ? new Control() : Ui.Hint(subtitle) } });
        var foot = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        var closeBtn = Ui.Btn("Đóng", CloseModal); closeBtn.HorizontalAlignment = HorizontalAlignment.Right; DockPanel.SetDock(closeBtn, Avalonia.Controls.Dock.Right); foot.Children.Add(closeBtn);
        if (actions is not null) foot.Children.Add(actions);
        var layout = new DockPanel();
        DockPanel.SetDock(head, Avalonia.Controls.Dock.Top); DockPanel.SetDock(foot, Avalonia.Controls.Dock.Bottom);
        layout.Children.Add(head); layout.Children.Add(foot); layout.Children.Add(new ScrollViewer { Content = body, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        var w = Math.Max(600, ClientSize.Width / Scale - (_collapsed ? RailWidth : 248) - 64);
        _modalLayer.Child = new Border
        {
            Background = Ui.Surface, CornerRadius = new CornerRadius(14), Padding = new Thickness(22, 18), BoxShadow = Ui.CardShadow,
            Width = Math.Min(1120, w), MaxHeight = Math.Max(400, ClientSize.Height / Scale - 80),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(_collapsed ? RailWidth : 248, 0, 0, 0),
            Child = layout
        };
        _modalLayer.IsVisible = true;
    }

    public void CloseModal() { _modalLayer.IsVisible = false; _modalLayer.Child = null; ModalTitle = null; ModalBody = null; }

    /// <summary>Mở lại mục đang chọn bằng màn mới hoàn toàn (tự phục hồi khi màn dựng lỗi).</summary>
    public void Reopen() => Navigate(_mod, _item);

    public void Navigate(int module, int item, Screen? screen = null)
    {
        if (ModalOpen) CloseModal();
        if (module != _mod || item != _item) Status("Sẵn sàng.", "muted");   // không để thông báo của màn trước nằm lại
        _mod = module; _item = item;
        RefreshBrand(); RefreshBell();
        _crumbMod.Text = Modules[module].Title;
        _crumbItem.Text = Modules[module].Items[item].Title;
        _crumbMod.IsVisible = _crumbSep.IsVisible = _crumbMod.Text != _crumbItem.Text;   // không lặp "Cấp phát cho tổ / Cấp phát cho tổ"
        var s = screen ?? Modules[module].Items[item].Make();
        s.Feature = Modules[module].FeatureOf(Modules[module].Items[item]);
        s.NavTitle = Modules[module].Items[item].Title;
        s.Reload();
        _content.Content = s;
        _collapsed = _userMenu ?? AutoCollapse;
        ApplyScale(); RenderNav();
    }

    /// <summary>Menu thu gọn: số việc đang chờ của phân hệ gắn cạnh biểu tượng.</summary>
    static Control WithCount(Control icon, int n)
    {
        if (n == 0) return icon;
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        var badge = new Border { Background = Ui.Warn, CornerRadius = new CornerRadius(8), MinWidth = 16, Height = 16, Padding = new Thickness(4, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -4, 2, 0),
            Child = new TextBlock { Text = n > 99 ? "99+" : n.ToString(), Foreground = Brushes.White, FontSize = 10, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        badge.Classes.Add("nav-badge");
        return new Panel { Children = { icon, badge } };
    }

    /// <summary>Menu trái: đầy đủ, hoặc thu gọn (biểu tượng + tên; bấm mở bảng mục con).</summary>
    void RenderNav()
    {
        int module = _mod, item = _item;
        _nav.Children.Clear();
        var loads = Flow.Loads();
        if (!_collapsed) { var mh = Ui.Overline("Không gian làm việc"); mh.Margin = new Thickness(10, 6, 0, 6); mh.FontSize = 10.5; _nav.Children.Add(mh); }
        for (var i = 0; i < Modules.Length; i++)
        {
            var mi = i; var open = i == module;
            var icon = NavIcon(Modules[i].Icon, open ? Ui.TealDark : Brush.Parse("#667085"));
            var mb = new Button
            {
                Content = _collapsed ? new StackPanel { Spacing = 3, Children = { WithCount(icon, Modules[i].Items.Sum(it => Flow.Steps.FirstOrDefault(st => st.NavTitle == it.Title) is { } fst ? loads.GetValueOrDefault(fst.No)?.Pending ?? 0 : 0)),
                    new TextBlock { Text = Modules[i].Title == "Kho thành phẩm" ? "Kho TP" : Modules[i].Title, FontSize = 11, FontWeight = open ? FontWeight.SemiBold : FontWeight.Normal, Foreground = open ? Ui.TealDark : Ui.Muted, HorizontalAlignment = HorizontalAlignment.Center } } } : new DockPanel { Children = {
                    Dock(new TextBlock { Text = open ? "▾" : "▸", Foreground = Brush.Parse(open ? "#0B8C7F" : "#98A2B3"), FontSize = 11, VerticalAlignment = VerticalAlignment.Center }, Avalonia.Controls.Dock.Right),
                    Dock(new Border { Width = 26, Child = icon }, Avalonia.Controls.Dock.Left),
                    new TextBlock { Text = Modules[i].Title, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) } } },
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = _collapsed ? HorizontalAlignment.Center : HorizontalAlignment.Stretch,
                Padding = _collapsed ? new Thickness(0, 7) : new Thickness(10, 9), CornerRadius = new CornerRadius(8), Margin = new Thickness(0, i == 0 ? 0 : 2, 0, 0)
            };
            ToolTip.SetTip(mb, Modules[i].Title);
            mb.Classes.Add("nav"); mb.Classes.Add("mod");
            if (open && _collapsed) mb.Classes.Add("active");
            if (!_collapsed) mb.Click += (_, _) => Navigate(mi, 0);
            else
            {   // menu thu gọn: bấm phân hệ mở bảng mục con ngay cạnh – không mất đường tới màn nào
                var list = new MenuFlyout { Placement = PlacementMode.RightEdgeAlignedTop };
                for (var j = 0; j < Modules[i].Items.Length; j++)
                {
                    if (Modules[i].Items[j].Hidden) continue;
                    var ij = j; var pend = Flow.Steps.FirstOrDefault(st => st.NavTitle == Modules[mi].Items[ij].Title) is { } st0 && loads.GetValueOrDefault(st0.No) is { Pending: > 0 } l0 ? $"  ({l0.Pending} {l0.PendingText})" : "";
                    var it = new MenuItem { Header = Modules[i].Items[j].Title + pend };
                    if (Modules[i].FeatureOf(Modules[i].Items[j]) is string lf && !QuanLyNPL.Data.Features.Has(lf)) { it.Opacity = 0.55; it.Classes.Add("feature-locked"); ToolTip.SetTip(it, QuanLyNPL.Data.Features.LockText(lf)); }
                    it.Click += (_, _) => Navigate(mi, ij);
                    list.Items.Add(it);
                }
                if (list.Items.Count > 0 && list.Items.OfType<MenuItem>().All(x => x.Classes.Contains("feature-locked")))
                {   // cả phân hệ chưa cấp phép: mờ như ở menu đầy đủ
                    mb.Opacity = 0.55; mb.Classes.Add("feature-locked"); ToolTip.SetTip(mb, Modules[i].Title + " – chưa được cấp phép hoặc đã hết hạn");
                }
                mb.Flyout = list;
            }
            _nav.Children.Add(mb);
            if (!open || _collapsed) continue;
            var items = new StackPanel { Spacing = 1, Margin = new Thickness(6, 2, 0, 8) };
            for (var j = 0; j < Modules[i].Items.Length; j++)
            {
                var idx = j; var active = j == item && i == module;
                if (Modules[i].Items[j].Hidden && !active) continue;   // màn trùng nội dung: ẩn khỏi menu (theo audit), vẫn mở được từ Tổng quan / nút liên quan
                var b = new Button
                {
                    Content = new TextBlock { Text = Modules[i].Items[j].Title, TextWrapping = TextWrapping.Wrap },
                    HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(12, 7), CornerRadius = new CornerRadius(8),
                    FontWeight = active ? FontWeight.SemiBold : FontWeight.Normal, FontSize = 13
                };
                b.Classes.Add("nav");
                if (active) b.Classes.Add("active");
                if (Modules[i].FeatureOf(Modules[i].Items[j]) is string nf && !QuanLyNPL.Data.Features.Has(nf))
                {   // tính năng chưa cấp phép / hết hạn: vẫn hiện để khách biết, mờ đi
                    b.Opacity = 0.55; b.Classes.Add("feature-locked");
                    ToolTip.SetTip(b, QuanLyNPL.Data.Features.LockText(nf));
                }
                b.Click += (_, _) => Navigate(module, idx);
                var bar = new Border { Width = 3, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 6, 6, 6), Background = active ? Ui.Teal : Brushes.Transparent };
                var row = new DockPanel { Children = { Dock(bar, Avalonia.Controls.Dock.Left) } };
                // bước quy trình đang ùn việc: số việc chờ ngay trên menu
                if (Flow.Steps.FirstOrDefault(st => st.NavTitle == Modules[i].Items[j].Title) is { } fs && loads.GetValueOrDefault(fs.No) is { Pending: > 0 } ld)
                {
                    var badge = new Border { Background = Ui.WarnSoft, CornerRadius = new CornerRadius(9), Padding = new Thickness(7, 1), Margin = new Thickness(4, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center,
                        Child = new TextBlock { Text = ld.Pending.ToString(), Foreground = Ui.Warn, FontSize = 11, FontWeight = FontWeight.Bold }, IsHitTestVisible = false };
                    badge.Classes.Add("nav-badge");
                    ToolTip.SetTip(b, $"{ld.Pending} {ld.PendingText}");
                    row.Children.Add(Dock(badge, Avalonia.Controls.Dock.Right));
                }
                row.Children.Add(b);
                items.Children.Add(row);
            }
            _nav.Children.Add(items);
        }
    }

    /// <summary>Phím tắt toàn cục: (phím, mô tả) – hiện ở bảng F1 và hướng dẫn sử dụng.</summary>
    public static readonly (string Keys, string What)[] Shortcuts =
    {
        ("F1", "Bảng phím tắt này"),
        ("F2", "Việc cần làm (việc cần làm ngay, đang dở dang)"),
        ("F3", "Mở Phiếu nhập NPL, đứng sẵn ở ô số lượng đầu tiên"),
        ("F6", "Mở Cấp phát cho tổ"),
        ("F7 · F8 · F9", "Mở Nhập thành phẩm · Đóng thùng / kiện · Xuất thành phẩm"),
        ("Ctrl + F", "Đến ô lọc / tìm của màn hình đang mở"),
        ("Ctrl + K", "Tra cứu nhanh: số đơn, mã NPL, số phiếu, số hóa đơn"),
        ("Alt + 1 … 9", "Mở phân hệ thứ 1 … 9 trên menu"),
        ("Ctrl + S", "Lưu (nút \"Lưu…\" đầu tiên của màn hình, vd. Lưu nháp)"),
        ("Ctrl + Enter", "Xác nhận (nút \"Xác nhận…\" của màn hình, không có thì nút chính)"),
        ("Enter", "Sang ô kế tiếp; ở ô cuối thì đứng tại nút chính, bấm Enter lần nữa mới thực hiện. Shift + Enter: về ô trước"),
        ("↑ ↓ ← →", "Trong bảng số lượng: sang ô bên cạnh như Excel"),
        ("Gõ chữ ở ô chọn", "Tìm khách hàng, đơn, mã NPL… (không cần dấu); Enter chọn, Esc bỏ. F4: mở danh sách"),
        ("Ctrl + D", "Điền nhanh: phần còn lại của đơn / thực cấp = đề xuất"),
        ("Ctrl + P", "In phiếu / in PDF của màn hình"),
        ("Ctrl + E", "Xuất Excel bảng đầu tiên của màn hình"),
        ("F5", "Tải lại màn hình (cập nhật số liệu)"),
        ("Ctrl + L", "Khóa ngay (cần PIN để mở)"),
        ("Esc", "Đóng cửa sổ nổi"),
    };

    /// <summary>Bảng phím tắt (F1).</summary>
    public void ShowShortcuts()
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        for (var i = 0; i < Shortcuts.Length; i++)
        {
            g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var k = Ui.Chip(Shortcuts[i].Keys, "muted"); k.Margin = new Thickness(0, 3, 14, 3); k.HorizontalAlignment = HorizontalAlignment.Left;
            var t = Ui.Text(Shortcuts[i].What); t.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetRow(k, i); Grid.SetRow(t, i); Grid.SetColumn(t, 1); g.Children.Add(k); g.Children.Add(t);
        }
        ShowModal("Phím tắt", "Dùng được ở mọi màn hình (trừ khi đang khóa PIN). Nút bị khóa / mờ thì phím tắt không bấm được.", g);
    }

    /// <summary>
    /// Ctrl+Enter: nút chính của ĐÚNG phiếu đang đứng (Xác nhận… → nút chính ở thanh thao tác). Không bao giờ bấm Xuất Excel của bảng,
    /// và đang lập phiếu mới thì không bấm "Xác nhận xuất" của phiếu nháp khác trên cùng màn.
    /// </summary>
    bool ClickMain()
    {
        if (FocusManager?.GetFocusedElement() is Visual f && Avalonia.VisualTree.VisualExtensions.GetVisualAncestors(f).OfType<Border>().FirstOrDefault(x => x.Classes.Contains("card")) is { } card && KeyNav.MainButton(card) is { } own)
            return ClickFirst((b, _) => b == own);
        return ClickFirst((_, t) => t.StartsWith("Xác nhận")) || ClickFirst((b, _) => KeyNav.InActionBar(b) && b.Classes.Contains("primary")) || ClickFirst((b, t) => b.Classes.Contains("primary") && !b.Classes.Contains("view-toggle") && !t.StartsWith("Xuất Excel"));
    }

    /// <summary>Bấm nút đầu tiên của màn hình đang mở thỏa điều kiện (đang hiện, đang bật).</summary>
    bool ClickFirst(Func<Button, string, bool> pick)
    {
        var root = (Control?)(ModalOpen ? _modalLayer.Child : _content.Content);
        if (root is null) return false;
        Button? Find(Visual scope) => Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(scope).OfType<Button>()
            .FirstOrDefault(x => x.IsEffectivelyVisible && x.IsEffectivelyEnabled && pick(x, x.Content as string ?? (x.Content as TextBlock)?.Text ?? ""));
        // ưu tiên khung (card) đang nhập liệu – màn có nhiều khung thì bấm đúng nút của khung đó
        var card = FocusManager?.GetFocusedElement() is Visual f ? Avalonia.VisualTree.VisualExtensions.GetVisualAncestors(f).OfType<Border>().FirstOrDefault(x => x.Classes.Contains("card")) : null;
        var b = (card is null ? null : Find(card)) ?? Find(root);
        if (b is null) return false;
        // chốt ô đang gõ như khi rời ô (điền nhanh theo bộ, ô ngày, số theo chứng từ), đợi số vào bảng xong rồi mới bấm nút
        if (FocusManager?.GetFocusedElement() is TextBox typing) typing.RaiseEvent(new RoutedEventArgs(LostFocusEvent));
        Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (b.IsEffectivelyVisible && b.IsEffectivelyEnabled && !IsLocked) b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }, Avalonia.Threading.DispatcherPriority.Background);
        return true;
    }

    bool Found(bool ok) { if (!ok) Status("Màn hình này không có nút cho phím tắt vừa bấm (hoặc nút đang khóa).", "muted"); return true; }

    /// <summary>Nút điền nhanh (Ctrl+D).</summary>
    public static bool IsFill(string t) => t is "Điền tất cả phần còn lại" or "Điền đủ phần còn lại" or "Thực cấp = đề xuất";

    /// <summary>Mở màn nhập liệu bằng phím: đứng sẵn ở ô nhập số đầu tiên.</summary>
    bool Entry(string title)
    {
        if (ModalOpen) return true;
        if (FindItem(title) is null) { Status($"Bản này không có màn {title}.", "muted"); return true; }
        Go(title);
        if (_content.Content is Screen s) KeyNav.FocusEntryLater(s);
        return true;
    }

    bool FocusFilter()
    {
        if (_content.Content is not Visual v) return false;
        var box = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(v).OfType<TextBox>()
            .FirstOrDefault(t => t.IsEffectivelyVisible && t.IsEffectivelyEnabled && t.Watermark is { } m && (m.StartsWith("Lọc") || m.StartsWith("Tìm")));
        if (box is null) return false;
        KeyNav.Focus(box); return true;
    }

    /// <summary>Xử lý phím tắt; true = đã xử lý.</summary>
    public bool Shortcut(Key key, KeyModifiers mods)
    {
        var ctrl = mods.HasFlag(KeyModifiers.Control); var alt = mods.HasFlag(KeyModifiers.Alt);
        switch (key)
        {
            case Key.F1: ShowShortcuts(); return true;
            case Key.F2: Go("Việc cần làm"); return true;
            case Key.F5 when _content.Content is Screen s: s.Reload(); Status("Đã tải lại màn hình.", "muted"); return true;
            case Key.L when ctrl: Lock(); return true;
            case Key.S when ctrl: return Found(ClickFirst((b, t) => t.StartsWith("Lưu") && !b.Classes.Contains("no-shortcut")) || ClickFirst((_, t) => t.StartsWith("Lưu")));
            case Key.Enter when ctrl: return Found(ClickMain());
            case Key.D when ctrl: return Found(ClickFirst((_, t) => IsFill(t)));
            case Key.F when ctrl: return Found(FocusFilter());
            case Key.F3: return Entry("Phiếu nhập");
            case Key.F6: return Entry("Cấp phát cho tổ");
            case Key.F7: return Entry("Nhập thành phẩm");
            case Key.F8: return Entry("Đóng thùng / kiện");
            case Key.F9: return Entry("Xuất thành phẩm");
            case Key.P when ctrl: return Found(ClickFirst((_, t) => t.StartsWith("In ")));
            case Key.E when ctrl: return Found(ClickFirst((_, t) => t.StartsWith("Xuất Excel")));
        }
        if (alt && key >= Key.D1 && key <= Key.D9)
        {
            var m = key - Key.D1;
            if (m < Modules.Length) { Navigate(m, 0); return true; }
        }
        return false;
    }

    /// <summary>Màn hình đang mở (bộ phận in trên báo cáo xuất file).</summary>
    public Screen? CurrentScreen => _content.Content as Screen;

    /// <summary>Bề rộng vùng nội dung (đã trừ menu trái, theo tỉ lệ hiển thị) – màn hình chọn bố cục gọn khi cửa sổ hẹp.</summary>
    public double ContentWidth => ClientSize.Width / Scale - (_left?.Width ?? 0);

    /// <summary>Mở màn hình mặc định của một mục theo tên.</summary>
    public void Go(string itemTitle)
    {
        if (OpenInHub(itemTitle, null)) return;
        for (var m = 0; m < Modules.Length; m++)
            for (var i = 0; i < Modules[m].Items.Length; i++)
                if (Modules[m].Items[i].Title == itemTitle) { Navigate(m, i); return; }
    }

    /// <summary>Mở một màn hình theo tên mục (dùng khi chuyển từ màn này sang màn khác).</summary>
    /// <summary>Mục là thẻ của màn gom: mở màn gom đúng thẻ (kèm màn đã dựng sẵn dữ liệu nếu có).</summary>
    bool OpenInHub(string itemTitle, Screen? screen)
    {
        if (HubOf(itemTitle) is not string host) return false;
        for (var m = 0; m < Modules.Length; m++)
            for (var i = 0; i < Modules[m].Items.Length; i++)
                if (Modules[m].Items[i].Title == host && Modules[m].Items[i].Make() is TabsScreen ts) { Navigate(m, i, ts.Select(itemTitle, screen)); return true; }
        return false;
    }

    public void Open(string itemTitle, Screen screen)
    {
        if (OpenInHub(itemTitle, screen)) return;
        for (var m = 0; m < Modules.Length; m++)
            for (var i = 0; i < Modules[m].Items.Length; i++)
                if (Modules[m].Items[i].Title == itemTitle) { Navigate(m, i, screen); return; }
    }

    // ---------- Khóa PIN ----------
    void Lock() => ShowLock();


    void ShowLock()
    {
        _autoLock.Lock();
        _lockLayer.IsVisible = true;
        _lockLayer.Children.Clear();
        // Khóa thật: khung làm việc tắt (phím Tab không chuyển được tới nút / ô nhập phía sau màn khóa);
        // hộp thoại đang mở (xác nhận xóa, lý do + PIN, mã khôi phục…) đóng lại = hủy thao tác đang dở.
        _main.IsEnabled = false; _modalLayer.IsEnabled = false;
        foreach (var o in OwnedWindows.ToList()) try { o.Close(); } catch (Exception ex) { Log.Error("Lock", ex); }
        var hasPin = App.X.Pin.HasPin;
        var msg = new TextBlock { Foreground = Ui.Bad, TextWrapping = TextWrapping.Wrap, MinHeight = 18, HorizontalAlignment = HorizontalAlignment.Center };
        var pin = new TextBox { PasswordChar = '•', Width = 220, FontSize = 20, HorizontalContentAlignment = HorizontalAlignment.Center, Watermark = hasPin ? "Mã PIN" : "PIN mới (≥ 4 số)" };
        var pin2 = new TextBox { PasswordChar = '•', Width = 220, FontSize = 20, HorizontalContentAlignment = HorizontalAlignment.Center, Watermark = "Nhập lại PIN", IsVisible = !hasPin };
        void Submit()
        {
            if (hasPin && App.X.Pin.BlockedSeconds > 0) { msg.Text = $"Nhập sai nhiều lần. Thử lại sau {App.X.Pin.BlockedSeconds} giây."; return; }
            if (!hasPin)
            {
                if (pin.Text != pin2.Text) { msg.Text = "Hai lần nhập PIN không khớp."; return; }
                try { App.X.Pin.SetPin(pin.Text ?? ""); } catch (Exception ex) { msg.Text = ex.Message; return; }
                Unlock(); Status("Đã tạo mã PIN.", "ok"); return;
            }
            if (App.X.Pin.Verify(pin.Text ?? "")) { Unlock(); return; }
            pin.Text = "";
            msg.Text = App.X.Pin.BlockedSeconds > 0 ? $"Nhập sai nhiều lần. Tạm khóa {App.X.Pin.BlockedSeconds} giây." : "Mã PIN không đúng.";
        }
        pin.KeyDown += (_, e) => { if (e.Key == Key.Enter) { if (hasPin) Submit(); else pin2.Focus(); } };
        pin2.KeyDown += (_, e) => { if (e.Key == Key.Enter) Submit(); };
        var keys = new UniformGrid { Columns = 3, Width = 220, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var k in new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9", "⌫", "0", "OK" })
        {
            var b = new Button { Classes = { k == "OK" ? "primary" : "sec" }, Content = k, Height = 44, Margin = new Thickness(3), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, FontSize = 17 };
            if (k == "OK") b.FontWeight = FontWeight.SemiBold;
            b.Click += (_, _) =>
            {
                var target = !hasPin && pin2.IsFocused ? pin2 : pin;
                if (k == "OK") Submit();
                else if (k == "⌫") target.Text = (target.Text ?? "").Length > 0 ? target.Text![..^1] : "";
                else target.Text += k;
            };
            keys.Children.Add(b);
        }
        var box = new Border
        {
            Background = Ui.Surface, CornerRadius = new CornerRadius(18), Padding = new Thickness(30, 26), Width = 340, BoxShadow = BoxShadows.Parse("0 20 50 0 #55000000"),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Child = new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    new Border { Width = 56, Height = 56, HorizontalAlignment = HorizontalAlignment.Center, Child = LogoImage() },
                    new TextBlock { Inlines = new Avalonia.Controls.Documents.InlineCollection {
                        new Avalonia.Controls.Documents.Run("Garment") { Foreground = Ui.Navy }, new Avalonia.Controls.Documents.Run("Stock") { Foreground = Ui.TealDark } },
                        FontSize = 22, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = Edition.Sub, Foreground = Ui.Muted, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, -8, 0, 4) },
                    new TextBlock { Text = hasPin ? "Nhập mã PIN để mở khóa" : "Lần đầu sử dụng: tạo mã PIN (ít nhất 4 chữ số)", Foreground = Ui.Muted, HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center },
                    pin, pin2, msg, keys,
                    new TextBlock { Text = $"Tự khóa sau {App.X.Pin.IdleMinutes} phút không thao tác.", Foreground = Ui.Muted, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center }
                }
            }
        };
        _lockLayer.Children.Add(box);
        Dispatcher.UIThread.Post(() => pin.Focus(), DispatcherPriority.Background);
    }

    void Unlock()
    {
        _lockLayer.IsVisible = false;
        _lockLayer.Children.Clear();
        _main.IsEnabled = true; _modalLayer.IsEnabled = true;
        _autoLock = new AutoLock(TimeSpan.FromMinutes(App.X.Pin.IdleMinutes), () => DateTime.Now);
        _autoLock.Unlock();
        if (App.X.Vault is { CodeConfirmed: false } || App.X.StartupNotes.Count > 0) Dispatcher.UIThread.Post(() => _ = AfterUnlock());
        else if (App.X.Company.ExportRoot.Length == 0 && Environment.GetEnvironmentVariable("QLNPL_UITEST") != "1") Dispatcher.UIThread.Post(AskExportRoot);
    }

    /// <summary>Lần đầu mở: chọn thư mục lưu tài liệu (phiếu, báo cáo xuất ra) – phần mềm tự chia thư mục theo khách hàng › mã hàng › đơn › loại tài liệu.</summary>
    public void AskExportRoot()
    {
        var def = Ui.ExportRoot;
        ShowModal("Chọn thư mục lưu tài liệu", "Làm một lần – đổi lại được ở Thiết lập › Nơi xuất / Nơi nhận › Thông tin đơn vị.",
            Ui.Col(Ui.Text("Phiếu, báo cáo, packing list, checklist đóng gói, mẫu Excel xuất ra sẽ được lưu tự động vào thư mục này, chia theo:"),
                Ui.Hint("Khách hàng › Mã hàng › Đơn hàng › Phiếu nhập NPL / Phiếu xuất NPL / Phiếu nhập – xuất thành phẩm / Packing list / Checklist đóng gói / Báo cáo"),
                Ui.Hint("Nên chọn ổ dữ liệu (vd. D:\\GarmentStock) hoặc thư mục được sao lưu / đồng bộ (OneDrive, ổ mạng).")),
            Ui.Row(Ui.BtnAsync("Chọn thư mục…", async () =>
            {
                if (await Ui.FolderPath("Chọn thư mục lưu tài liệu") is not string d) return;
                App.X.Company.ExportRoot = d; CloseModal(); Status("Tài liệu xuất ra sẽ lưu tại: " + d, "ok");
            }, primary: true),
                Ui.Btn("Dùng thư mục mặc định", () => { App.X.Company.ExportRoot = def; CloseModal(); Status("Tài liệu xuất ra sẽ lưu tại: " + def, "ok"); })));
    }

    /// <summary>Sau khi mở khóa: báo kết quả mã hóa dữ liệu cũ (một lần), hiện mã khôi phục nếu chủ dữ liệu chưa xác nhận đã ghi lại.</summary>
    async Task AfterUnlock()
    {
        try
        {
            if (App.X.StartupNotes.Count > 0)
            {
                var notes = string.Join("\n", App.X.StartupNotes.Select(n => "• " + n)); App.X.StartupNotes.Clear();
                await Dialog.Info("Mã hóa dữ liệu", notes);
            }
            if (App.X.Vault is { CodeConfirmed: false }) await Recovery.ShowCode(firstTime: true);
        }
        catch (Exception ex) { Log.Error("AfterUnlock", ex); }
    }

    public bool IsLocked => _lockLayer.IsVisible;

    /// <summary>Dùng cho kiểm thử tự động: mở khóa bằng PIN.</summary>
    public bool TryUnlock(string pin) { if (!App.X.Pin.Verify(pin)) return false; Unlock(); return true; }
}
