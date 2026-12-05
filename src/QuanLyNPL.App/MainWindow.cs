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
    public static readonly Module[] Modules =
    {
        new("Trang chủ", new NavItem[] { new("Việc cần làm", () => new HomeScreen()), new("Tra cứu nhanh", () => new SearchScreen()) }),
        new("Đơn hàng", new NavItem[] { new("Đơn hàng", () => new OrderScreen()), new("Kiểm tra đáp ứng", () => new CheckScreen()), new("Điều chỉnh đơn", () => new AdjustScreen()),
            new("Quyết toán & đóng đơn", () => new SettleScreen()) }),
        new("Kho", new NavItem[] { new("Phiếu nhập", () => new ReceiptScreen()), new("Cấp phát cho tổ", () => new IssueScreen()), new("Cân đối tổ", () => new BalanceScreen()),
            new("Xuất khác", () => new OtherOutScreen()), new("Kiểm kê & điều chỉnh tồn", () => new CountScreen()), new("Chuyển NPL giữa khách hàng", () => new TransferScreen()) }),
        new("Báo cáo", ReportScreen.Kinds.Select(k => new NavItem(k.Title, () => new ReportScreen(k.Id))).ToArray()),
        new("Danh mục", new NavItem[] { new("Khách hàng", () => new CustomerScreen()), new("Nguyên phụ liệu", () => new MaterialScreen()), new("Lưới size", () => new GridScreen()),
            new("Mã hàng", () => new ProductScreen()), new("Chủng loại", () => new VariantScreen()), new("BOM & định mức", () => new BomScreen()), new("Nơi xuất / Nơi nhận", () => new PlaceScreen()) }),
        new("Quản trị", new NavItem[] { new("Sao lưu / Phục hồi", () => new BackupScreen()), new("Khóa sổ & kiểm tra dữ liệu", () => new ControlScreen()), new("Bảo mật & khóa PIN", () => new SecurityScreen()), new("Nhật ký thay đổi", () => new AuditScreen()), new("Gói cấu hình mã hàng", () => new ConfigScreen()), new("Dọn dữ liệu", () => new PurgeScreen()),
            new("Trả NPL & xuất bù", () => new ReturnScreen()), new("Điều chuyển NPL dư", () => new SurplusScreen()), new("Cân đối cấp phát", () => new CarryScreen()) }),
    };

    readonly StackPanel _modBar = new() { Orientation = Orientation.Horizontal, Spacing = 2, Margin = new Thickness(10, 0) };
    readonly StackPanel _nav = new() { Spacing = 2, Margin = new Thickness(8, 10) };
    readonly ContentControl _content = new();
    readonly TextBlock _status = new() { Margin = new Thickness(16, 6), TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly Panel _lockLayer = new() { Background = Ui.Bg };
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

        var header = new Border
        {
            Background = Ui.Surface2, BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(16, 8),
            Child = new DockPanel
            {
                Children =
                {
                    Dock(Ui.Btn("Khóa ngay", Lock), Avalonia.Controls.Dock.Right),
                    Dock(_search, Avalonia.Controls.Dock.Right),
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = {
                        new TextBlock { Text = Edition.Name, FontWeight = FontWeight.Bold, FontSize = 15, Foreground = Ui.Ink, VerticalAlignment = VerticalAlignment.Center },
                        new Border { Background = Edition.IsAdmin ? Ui.WarnSoft : Ui.AccentSoft, CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 1), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                            Child = new TextBlock { Text = Edition.ShortLabel, FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Edition.IsAdmin ? Ui.Warn : Ui.Accent } },
                        new TextBlock { Text = "Dữ liệu: " + App.X.DbPath, Foreground = Ui.Muted, FontSize = 12, VerticalAlignment = VerticalAlignment.Center } } }
                }
            }
        };
        var mods = new Border { Background = Ui.Surface, BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 0, 0, 1), Child = _modBar };
        var left = new Border { Width = 230, Background = Ui.Surface2, BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 0, 1, 0), Child = new ScrollViewer { Content = _nav } };
        _left = left;
        PropertyChanged += (_, e) => { if (e.Property == ClientSizeProperty) ApplyScale(); };
        var statusBar = new Border { Background = Ui.Surface, BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 1, 0, 0), Child = _status };
        var main = new DockPanel { Background = Ui.Surface };
        DockPanel.SetDock(header, Avalonia.Controls.Dock.Top); DockPanel.SetDock(mods, Avalonia.Controls.Dock.Top); DockPanel.SetDock(_lockBar, Avalonia.Controls.Dock.Top);
        DockPanel.SetDock(statusBar, Avalonia.Controls.Dock.Bottom); DockPanel.SetDock(left, Avalonia.Controls.Dock.Left);
        main.Children.Add(header); main.Children.Add(_lockBar); main.Children.Add(mods); main.Children.Add(statusBar); main.Children.Add(left); main.Children.Add(_content);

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

    readonly TextBox _search = new() { Width = 300, Watermark = "Tra cứu (Ctrl+K): đơn, NPL, phiếu, hóa đơn…", Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };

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
        if (_left is not null) _left.Width = effective < 1200 ? 190 : effective >= 1600 ? 250 : 230;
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
        _modBar.Children.Clear();
        for (var i = 0; i < Modules.Length; i++)
        {
            var idx = i; var active = i == module;
            var b = new Button
            {
                Content = Modules[i].Title, Background = Brushes.Transparent, Padding = new Thickness(18, 11), FontWeight = FontWeight.SemiBold, CornerRadius = new CornerRadius(0),
                Foreground = active ? Ui.Accent : Ui.Muted, BorderBrush = active ? Ui.Accent : Brushes.Transparent, BorderThickness = new Thickness(0, 0, 0, 3)
            };
            b.Click += (_, _) => Navigate(idx, 0);
            _modBar.Children.Add(b);
        }
        _nav.Children.Clear();
        _nav.Children.Add(new TextBlock { Text = Modules[module].Title.ToUpperInvariant(), Foreground = Ui.Muted, FontSize = 11, FontWeight = FontWeight.SemiBold, Margin = new Thickness(8, 4, 0, 6) });
        for (var i = 0; i < Modules[module].Items.Length; i++)
        {
            var idx = i; var active = i == item;
            var b = new Button
            {
                Content = new TextBlock { Text = Modules[module].Items[i].Title, TextWrapping = TextWrapping.Wrap }, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
                Background = active ? Ui.Accent : Brushes.Transparent, Foreground = active ? Brushes.White : Ui.Ink, Padding = new Thickness(10, 7),
                FontWeight = active ? FontWeight.SemiBold : FontWeight.Normal
            };
            b.Click += (_, _) => Navigate(module, idx);
            _nav.Children.Add(b);
        }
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
            var b = new Button { Content = k, Height = 44, Margin = new Thickness(3), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, FontSize = 17 };
            if (k == "OK") { b.Background = Ui.Accent; b.Foreground = Brushes.White; }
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
            Background = Ui.Surface, BorderBrush = Ui.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(28, 24), Width = 320,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Child = new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    new TextBlock { Text = Edition.Name, FontSize = 18, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center, Foreground = Ui.Ink },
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
