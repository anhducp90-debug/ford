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

public sealed record NavItem(string Title, Func<Screen> Make);
public sealed record Module(string Title, NavItem[] Items);

public sealed class MainWindow : Window
{
    static readonly NavItem[] Declare =
    {
        new("Khách hàng", () => new CustomerScreen()), new("Nguyên phụ liệu", () => new MaterialScreen()), new("Lưới size", () => new GridScreen()),
        new("Mã hàng", () => new ProductScreen()), new("Chủng loại", () => new VariantScreen()), new("BOM & định mức", () => new BomScreen())
    };
    static readonly NavItem Places = new("Nơi xuất / Nơi nhận", () => new PlaceScreen()), Config = new("Gói cấu hình mã hàng", () => new ConfigScreen());
    static readonly NavItem[] AdminTools =
    {
        new("Sao lưu / Phục hồi", () => new BackupScreen()), new("Khóa sổ & kiểm tra dữ liệu", () => new ControlScreen()), new("Bảo mật & khóa PIN", () => new SecurityScreen()), new("Nhật ký thay đổi", () => new AuditScreen())
    };
    static readonly NavItem[] AdminTail =
    {
        new("Dọn dữ liệu", () => new PurgeScreen()), new("Trả NPL & xuất bù", () => new ReturnScreen()), new("Điều chuyển NPL dư", () => new SurplusScreen()), new("Cân đối cấp phát", () => new CarryScreen())
    };

    /// <summary>
    /// Phân hệ và mục. Bản Khách hàng: chỉ cài gói cấu hình + vận hành kho (đơn hàng, kho, báo cáo); danh mục khai báo gom vào "Cấu hình" (chỉ xem, nhận từ gói).
    /// Tên mục giữ nguyên ở cả hai bản (Go/Open và kiểm thử tìm theo tên).
    /// </summary>
    public static Module[] Modules => Edition.IsAdmin ? _admin ??= Build(true) : _cust ??= Build(false);
    static Module[]? _admin, _cust;

    static Module[] Build(bool admin)
    {
        var home = new Module("Trang chủ", new NavItem[] { new("Việc cần làm", () => new HomeScreen()), new("Tra cứu nhanh", () => new SearchScreen()) });
        var orders = new Module("Đơn hàng", new NavItem[] { new("Đơn hàng", () => new OrderScreen()), new("Kiểm tra đáp ứng", () => new CheckScreen()), new("Điều chỉnh đơn", () => new AdjustScreen()),
            new("Quyết toán & đóng đơn", () => new SettleScreen()) });
        NavItem[] stock = { new("Phiếu nhập", () => new ReceiptScreen()), new("Cấp phát cho tổ", () => new IssueScreen()), new("Cân đối tổ", () => new BalanceScreen()),
            new("Xuất khác", () => new OtherOutScreen()), new("Kiểm kê & điều chỉnh tồn", () => new CountScreen()), new("Chuyển NPL giữa khách hàng", () => new TransferScreen()) };
        var reports = new Module("Báo cáo", ReportScreen.Kinds.Select(k => new NavItem(k.Title, () => new ReportScreen(k.Id))).ToArray());
        if (admin)
            return new[] { home, orders, new Module("Kho", stock), reports, new Module("Danh mục", Declare.Append(Places).ToArray()),
                new Module("Quản trị", AdminTools.Append(Config).Concat(AdminTail).ToArray()) };
        return new[] { home, orders, new Module("Kho", stock.Append(Places).ToArray()), reports, new Module("Cấu hình", Declare.Prepend(Config).ToArray()),
            new Module("Quản trị", AdminTools.Concat(AdminTail).ToArray()) };
    }

    readonly StackPanel _nav = new() { Spacing = 2, Margin = new Thickness(12, 6, 12, 12) };
    readonly TextBlock _brandSub = new() { Foreground = Brush.Parse("#9FB3C8"), FontSize = 11.5 };
    readonly Border _chip = new() { CornerRadius = new CornerRadius(20), Padding = new Thickness(10, 3), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(18, 4, 0, 10),
        Child = new TextBlock { FontSize = 10.5, FontWeight = FontWeight.Bold } };

    /// <summary>Tên bản trên menu trái (theo bản đang chạy).</summary>
    void RefreshBrand()
    {
        _brandSub.Text = Edition.IsAdmin ? "Quản trị cấu hình" : "Quản lý nguyên phụ liệu";
        _chip.Background = Edition.IsAdmin ? Brush.Parse("#33F5A524") : Brush.Parse("#2600B9A7");
        var t = (TextBlock)_chip.Child!;
        t.Text = Edition.ShortLabel; t.Foreground = Edition.IsAdmin ? Brush.Parse("#FFC978") : Brush.Parse("#5FE3D3");
    }

    readonly TextBlock _crumbMod = new() { Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center, FontSize = 13 };
    readonly TextBlock _crumbItem = new() { Foreground = Ui.Navy, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly ContentControl _content = new();
    readonly TextBlock _status = new() { Margin = new Thickness(20, 6), FontSize = 12.5, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly Panel _lockLayer = new()
    {
        Background = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Color.Parse("#092B50"), 0), new GradientStop(Color.Parse("#0B4A73"), 0.65), new GradientStop(Color.Parse("#0E7C86"), 1) }
        }
    };
    int _mod = 0, _item = 0;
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

        FontFamily = new FontFamily("fonts:Inter#Inter, Segoe UI");

        // Thanh trên: vị trí hiện tại + tra cứu + khóa
        var lockBtn = Ui.Btn("🔒  Khóa ngay", Lock);
        var topbar = new Border
        {
            Background = Ui.Surface, BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(24, 10),
            Child = new DockPanel
            {
                Children =
                {
                    Dock(lockBtn, Avalonia.Controls.Dock.Right),
                    Dock(_search, Avalonia.Controls.Dock.Right),
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center, Children = {
                        _crumbMod, new TextBlock { Text = "›", Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center }, _crumbItem } }
                }
            }
        };

        // Menu trái nền navy: logo, phân hệ (mở mục của phân hệ đang chọn), đường dẫn dữ liệu
        var logo = new Border
        {
            Background = Brushes.White, CornerRadius = new CornerRadius(10), Width = 38, Height = 38, Padding = new Thickness(4), VerticalAlignment = VerticalAlignment.Center,
            Child = LogoImage()
        };
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(18, 18, 12, 6), Children = {
            logo,
            new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = {
                new TextBlock { Inlines = new Avalonia.Controls.Documents.InlineCollection {
                    new Avalonia.Controls.Documents.Run("Garment") { Foreground = Brushes.White },
                    new Avalonia.Controls.Documents.Run("Stock") { Foreground = Ui.Teal } }, FontSize = 18, FontWeight = FontWeight.Bold },
                _brandSub } } } };
        var chip = _chip;
        var dataPath = new TextBlock
        {
            Text = "Dữ liệu: " + App.X.DbPath, Foreground = Brush.Parse("#7F95AE"), FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(18, 8, 12, 14)
        };
        ToolTip.SetTip(dataPath, App.X.DbPath);
        var side = new DockPanel { Children = { Dock(brand, Avalonia.Controls.Dock.Top), Dock(chip, Avalonia.Controls.Dock.Top), Dock(dataPath, Avalonia.Controls.Dock.Bottom),
            new ScrollViewer { Content = _nav } } };
        var left = new Border { Width = 248, Background = Ui.Navy, Child = side };
        _left = left;
        PropertyChanged += (_, e) => { if (e.Property == ClientSizeProperty) ApplyScale(); };
        var statusBar = new Border { Background = Ui.Surface, BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 1, 0, 0), Child = _status };
        var work = new DockPanel { Background = Ui.Bg };
        DockPanel.SetDock(topbar, Avalonia.Controls.Dock.Top); DockPanel.SetDock(_lockBar, Avalonia.Controls.Dock.Top); DockPanel.SetDock(statusBar, Avalonia.Controls.Dock.Bottom);
        work.Children.Add(topbar); work.Children.Add(_lockBar); work.Children.Add(statusBar); work.Children.Add(_content);
        var main = new DockPanel();
        DockPanel.SetDock(left, Avalonia.Controls.Dock.Left);
        main.Children.Add(left); main.Children.Add(work);

        _scaleHost.Child = new Panel { Children = { main, _lockLayer } };
        Content = _scaleHost;

        _autoLock = new AutoLock(TimeSpan.FromMinutes(App.X.Pin.IdleMinutes), () => DateTime.Now);
        AddHandler(PointerPressedEvent, (_, _) => _autoLock.Touch(), RoutingStrategies.Tunnel, true);
        AddHandler(PointerMovedEvent, (_, _) => _autoLock.Touch(), RoutingStrategies.Tunnel, true);
        AddHandler(KeyDownEvent, (_, _) => _autoLock.Touch(), RoutingStrategies.Tunnel, true);
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.K && e.KeyModifiers.HasFlag(KeyModifiers.Control) && !_lockLayer.IsVisible) { e.Handled = true; _search.Focus(); _search.SelectAll(); }
        }, RoutingStrategies.Tunnel);
        _search.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            var t = _search.Text ?? "";
            var hits = App.X.Q.Search(t);
            if (hits.Count == 1) Ui.Try(() => SearchScreen.Go(hits[0])); else Open("Tra cứu nhanh", new SearchScreen(t));
        };
        _timer.Tick += (_, _) => { if (!_lockLayer.IsVisible && _autoLock.Tick()) ShowLock(); };
        _timer.Start();

        Status("Sẵn sàng.", "muted");
        RefreshMachineLock();
        Navigate(_mod, _item);
        ShowLock();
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

    readonly TextBox _search = new() { Width = 340, Watermark = "🔍  Tra cứu (Ctrl+K): đơn, NPL, phiếu, hóa đơn…", Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
        Background = Ui.Surface2, CornerRadius = new CornerRadius(20), Padding = new Thickness(14, 7) };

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
        if (_left is not null) _left.Width = effective < 1200 ? 220 : effective >= 1600 ? 264 : 248;
    }

    /// <summary>Áp dụng thời gian tự khóa mới ngay (khi đang mở khóa).</summary>
    public void ResetIdle()
    {
        if (IsLocked) return;
        _autoLock = new AutoLock(TimeSpan.FromMinutes(App.X.Pin.IdleMinutes), () => DateTime.Now);
        _autoLock.Unlock();
    }

    public string StatusText => _status.Text ?? "";

    public void Status(string text, string kind)
    {
        _status.Text = text;
        _status.Foreground = kind switch { "ok" => Ui.Ok, "bad" => Ui.Bad, "warn" => Ui.Warn, _ => Ui.Muted };
    }

    public void Navigate(int module, int item, Screen? screen = null)
    {
        if (module != _mod || item != _item) Status("Sẵn sàng.", "muted");   // không để thông báo của màn trước nằm lại
        _mod = module; _item = item;
        RefreshBrand();
        _nav.Children.Clear();
        _nav.Children.Add(new TextBlock { Text = "MENU", Foreground = Brush.Parse("#6F86A0"), FontSize = 10.5, FontWeight = FontWeight.Bold, Margin = new Thickness(10, 4, 0, 6) });
        for (var i = 0; i < Modules.Length; i++)
        {
            var mi = i; var open = i == module;
            var mb = new Button
            {
                Content = new DockPanel { Children = {
                    Dock(new TextBlock { Text = open ? "▾" : "▸", Foreground = Brush.Parse(open ? "#5FE3D3" : "#7F95AE"), FontSize = 11, VerticalAlignment = VerticalAlignment.Center }, Avalonia.Controls.Dock.Right),
                    new TextBlock { Text = Modules[i].Title, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center } } },
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 9), CornerRadius = new CornerRadius(8),
                Margin = new Thickness(0, i == 0 ? 0 : 2, 0, 0)
            };
            mb.Classes.Add("nav"); mb.Classes.Add("mod");
            mb.Click += (_, _) => Navigate(mi, 0);
            _nav.Children.Add(mb);
            if (!open) continue;
            var items = new StackPanel { Spacing = 1, Margin = new Thickness(6, 2, 0, 8) };
            for (var j = 0; j < Modules[i].Items.Length; j++)
            {
                var idx = j; var active = j == item;
                var b = new Button
                {
                    Content = new TextBlock { Text = Modules[i].Items[j].Title, TextWrapping = TextWrapping.Wrap },
                    HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(12, 7), CornerRadius = new CornerRadius(8),
                    FontWeight = active ? FontWeight.SemiBold : FontWeight.Normal, FontSize = 13
                };
                b.Classes.Add("nav");
                if (active) b.Classes.Add("active");
                b.Click += (_, _) => Navigate(module, idx);
                var bar = new Border { Width = 3, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 6, 6, 6), Background = active ? Ui.Teal : Brushes.Transparent };
                items.Children.Add(new DockPanel { Children = { Dock(bar, Avalonia.Controls.Dock.Left), b } });
            }
            _nav.Children.Add(items);
        }
        _crumbMod.Text = Modules[module].Title;
        _crumbItem.Text = Modules[module].Items[item].Title;
        var s = screen ?? Modules[module].Items[item].Make();
        s.Reload();
        _content.Content = s;
    }

    /// <summary>Mở màn hình mặc định của một mục theo tên.</summary>
    public void Go(string itemTitle)
    {
        for (var m = 0; m < Modules.Length; m++)
            for (var i = 0; i < Modules[m].Items.Length; i++)
                if (Modules[m].Items[i].Title == itemTitle) { Navigate(m, i); return; }
    }

    /// <summary>Mở một màn hình theo tên mục (dùng khi chuyển từ màn này sang màn khác).</summary>
    public void Open(string itemTitle, Screen screen)
    {
        for (var m = 0; m < Modules.Length; m++)
            for (var i = 0; i < Modules[m].Items.Length; i++)
                if (Modules[m].Items[i].Title == itemTitle) { Navigate(m, i, screen); return; }
    }

    // ---------- Khóa PIN ----------
    void Lock() => ShowLock();

    int _wrong; DateTime _blockedUntil;

    void ShowLock()
    {
        _autoLock.Lock();
        _lockLayer.IsVisible = true;
        _lockLayer.Children.Clear();
        var hasPin = App.X.Pin.HasPin;
        var msg = new TextBlock { Foreground = Ui.Bad, TextWrapping = TextWrapping.Wrap, MinHeight = 18, HorizontalAlignment = HorizontalAlignment.Center };
        var pin = new TextBox { PasswordChar = '•', Width = 220, FontSize = 20, HorizontalContentAlignment = HorizontalAlignment.Center, Watermark = hasPin ? "Mã PIN" : "PIN mới (≥ 4 số)" };
        var pin2 = new TextBox { PasswordChar = '•', Width = 220, FontSize = 20, HorizontalContentAlignment = HorizontalAlignment.Center, Watermark = "Nhập lại PIN", IsVisible = !hasPin };
        void Submit()
        {
            if (DateTime.Now < _blockedUntil) { msg.Text = $"Nhập sai nhiều lần. Thử lại sau {(int)(_blockedUntil - DateTime.Now).TotalSeconds + 1} giây."; return; }
            if (!hasPin)
            {
                if (pin.Text != pin2.Text) { msg.Text = "Hai lần nhập PIN không khớp."; return; }
                try { App.X.Pin.SetPin(pin.Text ?? ""); } catch (Exception ex) { msg.Text = ex.Message; return; }
                Unlock(); Status("Đã tạo mã PIN.", "ok"); return;
            }
            if (App.X.Pin.Verify(pin.Text ?? "")) { _wrong = 0; Unlock(); return; }
            pin.Text = "";
            if (++_wrong >= 5) { _blockedUntil = DateTime.Now.AddSeconds(30); _wrong = 0; msg.Text = "Nhập sai 5 lần. Tạm khóa 30 giây."; }
            else msg.Text = "Mã PIN không đúng.";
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
                    new TextBlock { Text = Edition.IsAdmin ? "Quản trị cấu hình" : "Quản lý nguyên phụ liệu", Foreground = Ui.Muted, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, -8, 0, 4) },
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
        _autoLock = new AutoLock(TimeSpan.FromMinutes(App.X.Pin.IdleMinutes), () => DateTime.Now);
        _autoLock.Unlock();
    }

    public bool IsLocked => _lockLayer.IsVisible;

    /// <summary>Dùng cho kiểm thử tự động: mở khóa bằng PIN.</summary>
    public bool TryUnlock(string pin) { if (!App.X.Pin.Verify(pin)) return false; Unlock(); return true; }
}
