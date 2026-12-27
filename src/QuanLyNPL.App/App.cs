using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace QuanLyNPL.App;

public sealed class App : Application
{
    public static Ctx X { get; set; } = null!;
    public static MainWindow Main { get; set; } = null!;

    public override void Initialize()
    {
        // Lưới an toàn: lỗi bất ngờ trong mọi thao tác giao diện (bấm nút, chọn danh sách, gõ ô…) không làm tắt phần mềm –
        // ghi nhật ký, báo hộp thoại, người dùng làm tiếp được.
        Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            e.Handled = true;
            Log.Error("UI (chưa bắt)", e.Exception);
            try { if (Main is not null) Ui.ShowError(e.Exception, log: false); } catch { }
        };
        RequestedThemeVariant = ThemeVariant.Light;
        Styles.Add(new FluentTheme());
        Styles.Add(new StyleInclude(new Uri("avares://QuanLyNPL")) { Source = new Uri("avares://Avalonia.Controls.DataGrid/Themes/Fluent.xaml") });
        Resources["DataGridSortIconMinWidth"] = 0.0;   // biểu tượng sắp xếp đã ẩn: không chừa 32 px mỗi tiêu đề cột
        Resources["SystemAccentColor"] = Color.Parse("#0FB5A3");   // viền ô đang nhập, ô đánh dấu: sợi chỉ teal
        // Một phông duy nhất (Inter đã có đủ chữ Việt, Nga): không dùng phông ghép "Inter, Segoe UI" – trên Windows ô nhập
        // vẽ chữ Cyrillic bằng mã ký tự của phông dự phòng nên ra chữ lạ (vd. "Республика" thành "Pecny6n,,a").
        Resources["ContentControlThemeFontFamily"] = Ui.AppFont;   // viền ô đang nhập, ô đánh dấu, dòng chọn (teal–cyan)
        Theme.Add(Styles);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            try
            {
                Edition.Apply();
                var dir = Ctx.DefaultDataDir();
                // một dữ liệu chỉ mở ở một cửa sổ (mở 2 cửa sổ cùng lúc ghi chồng nhau dễ lệch số liệu)
                if ((_instance = QuanLyNPL.Data.InstanceLock.TryAcquire(dir)) is null)
                {
                    desktop.MainWindow = new Window
                    {
                        Title = "GarmentStock", Width = 560, Height = 200, WindowStartupLocation = WindowStartupLocation.CenterScreen,
                        Content = new TextBlock { Text = QuanLyNPL.Data.InstanceLock.Message, Margin = new Thickness(24), TextWrapping = Avalonia.Media.TextWrapping.Wrap }
                    };
                    base.OnFrameworkInitializationCompleted();
                    return;
                }
                if (!Ctx.EncryptData) Start(desktop, dir, null);
                else
                    try { Start(desktop, dir, QuanLyNPL.Data.DataVault.Prepare(dir, QuanLyNPL.Data.MachineIdentity.Current)); }
                    catch (QuanLyNPL.Data.RecoveryCodeNeededException ex)
                    {   // dữ liệu chép từ máy khác / Windows cài lại: cần mã khôi phục
                        desktop.MainWindow = new VaultWindow(dir, ex.Message, v => Start(desktop, dir, v, show: true));
                    }
            }
            catch (Exception ex) { StartFailed(desktop, ex); }
        }
        base.OnFrameworkInitializationCompleted();
    }

    static QuanLyNPL.Data.InstanceLock? _instance;   // giữ suốt phiên làm việc

    static void Start(IClassicDesktopStyleApplicationLifetime desktop, string dir, QuanLyNPL.Data.DataVault? vault, bool show = false)
    {
        try
        {
            X = OpenData(dir, vault);
            Main = new MainWindow();
            desktop.MainWindow = Main;
            PhoneLink.StartIfPaired();
            desktop.ShutdownRequested += (_, _) => { PhoneLink.Stop(); X.TryExternalBackup(); X.C.Dispose(); };
            if (show) Main.Show();
        }
        catch (Exception ex) { StartFailed(desktop, ex); if (show) desktop.MainWindow?.Show(); }
    }

    /// <summary>
    /// Mở dữ liệu đúng như khi khởi động phần mềm: nâng cấp cấu trúc (sao lưu trước), kiểm tra khóa máy, sao lưu tự động,
    /// đối chiếu cấp vượt đơn, tự kiểm tra toàn vẹn số liệu. Kiểm thử nâng cấp dữ liệu cũ dùng chính hàm này.
    /// </summary>
    public static Ctx OpenData(string dir, QuanLyNPL.Data.DataVault? vault)
    {
        var x = new Ctx(dir, vault);
        QuanLyNPL.Data.MachineLock.Check(x.C);   // bản Khách hàng: dữ liệu của máy khác → chỉ xem
        x.AutoBackup();
        try { x.Issue.ReconcileAllOnce(); } catch (Exception ex) { Log.Error("ReconcileOverOrder", ex); }
        try { QuanLyNPL.Data.IntegrityService.Refresh(x.C); } catch (Exception ex) { Log.Error("Integrity", ex); }
        return x;
    }

    static void StartFailed(IClassicDesktopStyleApplicationLifetime desktop, Exception ex)
    {
        Log.Error("Startup", ex);
        desktop.MainWindow = new Window
        {
            Title = "GarmentStock – lỗi khởi động", Width = 560, Height = 240,
            Content = new TextBlock { Text = "Không mở được dữ liệu:\n" + ex.Message + "\n\nChi tiết đã ghi trong nhật ký lỗi của phần mềm.", Margin = new Thickness(20), TextWrapping = TextWrapping.Wrap }
        };
    }
}

/// <summary>Giao diện kiểu SaaS đồng bộ website: nút bo tròn, nút chính teal, ô nhập bo 8, menu trái nền navy.</summary>
static class Theme
{
    static Style S<T>(Func<Selector?, Selector> sel, params (AvaloniaProperty p, object v)[] setters)
    {
        var st = new Style(sel);
        foreach (var (p, v) in setters) st.Setters.Add(new Setter(p, v));
        return st;
    }

    public static void Add(Styles styles)
    {
        IBrush B(string c) => Brush.Parse(c);
        // Denim & Chalk: nút chính mực denim chữ trắng; sợi chỉ teal chỉ làm điểm nhấn
        var navy = B("#14213D"); var white = Brushes.White;
        styles.Add(S<Button>(x => x.OfType<Button>(), (Button.CornerRadiusProperty, new CornerRadius(8)), (Button.MinHeightProperty, 34.0)));
        styles.Add(S<Button>(x => x.OfType<Button>().Class("primary"), (Button.BackgroundProperty, navy), (Button.ForegroundProperty, white)));
        styles.Add(S<Button>(x => x.OfType<Button>().Class("primary").Class(":pointerover").Template().OfType<ContentPresenter>(),
            (ContentPresenter.BackgroundProperty, B("#253A63")), (ContentPresenter.ForegroundProperty, white)));
        styles.Add(S<Button>(x => x.OfType<Button>().Class("primary").Class(":pressed").Template().OfType<ContentPresenter>(),
            (ContentPresenter.BackgroundProperty, B("#0D1729")), (ContentPresenter.ForegroundProperty, white)));
        styles.Add(S<Button>(x => x.OfType<Button>().Class("primary").Class(":disabled").Template().OfType<ContentPresenter>(),
            (ContentPresenter.BackgroundProperty, B("#C9CED8")), (ContentPresenter.ForegroundProperty, B("#5B6475"))));
        // nút phụ bị tắt: nền phấn, chữ xám (không dùng màu mặc định của Fluent)
        styles.Add(S<Button>(x => x.OfType<Button>().Class("sec").Class(":disabled").Template().OfType<ContentPresenter>(),
            (ContentPresenter.BackgroundProperty, B("#F5F4F0")), (ContentPresenter.BorderBrushProperty, B("#E7E4DC")), (ContentPresenter.ForegroundProperty, B("#98A2B3"))));
        // nút nguy hiểm: giữ chữ đỏ khi rê chuột / nhấn, nền đỏ nhạt khi rê chuột
        styles.Add(S<Button>(x => x.OfType<Button>().Class("danger").Class(":pointerover").Template().OfType<ContentPresenter>(),
            (ContentPresenter.BackgroundProperty, B("#FBE9E7")), (ContentPresenter.BorderBrushProperty, B("#E8B4AE")), (ContentPresenter.ForegroundProperty, B("#BE3228"))));
        styles.Add(S<Button>(x => x.OfType<Button>().Class("danger").Class(":pressed").Template().OfType<ContentPresenter>(),
            (ContentPresenter.BackgroundProperty, B("#F6D5D1")), (ContentPresenter.ForegroundProperty, B("#BE3228"))));
        // thẻ con (màn gom): thẻ chưa chọn rê chuột nền teal nhạt, chữ teal đậm
        styles.Add(S<Button>(x => x.OfType<Button>().Class("tab").Class("sec").Class(":pointerover").Template().OfType<ContentPresenter>(),
            (ContentPresenter.BackgroundProperty, B("#E4F6F3")), (ContentPresenter.BorderBrushProperty, B("#0FB5A3")), (ContentPresenter.ForegroundProperty, B("#0B8C7F"))));
        // đang xử lý (BtnAsync): mờ nhẹ
        styles.Add(S<Button>(x => x.OfType<Button>().Class("busy"), (Visual.OpacityProperty, 0.7)));
        // nút trong suốt (biểu tượng trên thanh trên)
        styles.Add(S<Button>(x => x.OfType<Button>().Class("ghost"), (Button.BackgroundProperty, Brushes.Transparent), (Button.BorderThicknessProperty, new Thickness(0)), (Button.ForegroundProperty, navy)));
        styles.Add(S<Button>(x => x.OfType<Button>().Class("ghost").Class(":pointerover").Template().OfType<ContentPresenter>(),
            (ContentPresenter.BackgroundProperty, B("#EFEDE6")), (ContentPresenter.ForegroundProperty, navy)));

        // Thanh cuộn trong bảng: luôn hiện đủ dày, chiếm chỗ riêng (không vẽ đè lên dòng cuối)
        styles.Add(S<ScrollBar>(x => x.OfType<DataGrid>().Template().OfType<ScrollBar>(), (ScrollBar.AllowAutoHideProperty, false)));
        styles.Add(S<DataGridRowsPresenter>(x => x.OfType<DataGrid>().Template().OfType<DataGridRowsPresenter>(), (Grid.RowSpanProperty, 1)));

        // Nút phụ: nền trắng, viền mảnh
        styles.Add(S<Button>(x => x.OfType<Button>().Class("sec"), (Button.BackgroundProperty, Brushes.White), (Button.ForegroundProperty, navy),
            (Button.BorderBrushProperty, B("#D6D1C4")), (Button.BorderThicknessProperty, new Thickness(1))));
        styles.Add(S<Button>(x => x.OfType<Button>().Class("sec").Class(":pointerover").Template().OfType<ContentPresenter>(),
            (ContentPresenter.BackgroundProperty, B("#F5F4F0")), (ContentPresenter.BorderBrushProperty, B("#B9B2A1")), (ContentPresenter.ForegroundProperty, navy)));
        styles.Add(S<Button>(x => x.OfType<Button>().Class("sec").Class(":pressed").Template().OfType<ContentPresenter>(),
            (ContentPresenter.BackgroundProperty, B("#ECEAE3")), (ContentPresenter.ForegroundProperty, navy)));

        // Menu trái (nền sáng màu phấn, mục đang mở có vạch chỉ teal)
        styles.Add(S<Button>(x => x.OfType<Button>().Class("nav"), (Button.BackgroundProperty, Brushes.Transparent), (Button.ForegroundProperty, B("#475467")),
            (Button.BorderThicknessProperty, new Thickness(0)), (Button.MinHeightProperty, 0.0)));
        styles.Add(S<Button>(x => x.OfType<Button>().Class("nav").Class("mod"), (Button.ForegroundProperty, navy)));
        styles.Add(S<Button>(x => x.OfType<Button>().Class("nav").Class("active"), (Button.BackgroundProperty, B("#E4F6F3")), (Button.ForegroundProperty, navy)));
        styles.Add(S<Button>(x => x.OfType<Button>().Class("nav").Class(":pointerover").Template().OfType<ContentPresenter>(),
            (ContentPresenter.BackgroundProperty, B("#EFEDE6")), (ContentPresenter.ForegroundProperty, navy)));
        styles.Add(S<Button>(x => x.OfType<Button>().Class("nav").Class(":pressed").Template().OfType<ContentPresenter>(),
            (ContentPresenter.BackgroundProperty, B("#E6E3DA")), (ContentPresenter.ForegroundProperty, navy)));
        // bước quy trình (dải quy trình)
        styles.Add(S<Button>(x => x.OfType<Button>().Class("flow-step"), (Button.BackgroundProperty, Brushes.Transparent), (Button.BorderThicknessProperty, new Thickness(0)),
            (Button.PaddingProperty, new Thickness(6, 4)), (Button.MinHeightProperty, 0.0)));
        styles.Add(S<Button>(x => x.OfType<Button>().Class("flow-step").Class(":pointerover").Template().OfType<ContentPresenter>(),
            (ContentPresenter.BackgroundProperty, B("#F5F4F0"))));

        // Ô nhập
        var field = B("#D6D1C4");
        styles.Add(S<TextBox>(x => x.OfType<TextBox>(), (TextBox.CornerRadiusProperty, new CornerRadius(8)), (TextBox.MinHeightProperty, 34.0), (TextBox.FontFamilyProperty, Ui.AppFont),
            (TextBox.BorderBrushProperty, field), (TextBox.BackgroundProperty, Brushes.White)));
        styles.Add(S<ComboBox>(x => x.OfType<ComboBox>(), (ComboBox.CornerRadiusProperty, new CornerRadius(8)), (ComboBox.MinHeightProperty, 34.0),
            (ComboBox.BorderBrushProperty, field), (ComboBox.BackgroundProperty, Brushes.White)));
        styles.Add(S<CalendarDatePicker>(x => x.OfType<CalendarDatePicker>(), (CalendarDatePicker.CornerRadiusProperty, new CornerRadius(8)),
            (CalendarDatePicker.BorderBrushProperty, field), (CalendarDatePicker.BackgroundProperty, Brushes.White)));
        // Căn hàng: mọi điều khiển một dòng cao đúng 34 px – ô ngày (ô chữ bên trong không cộng thêm viền), ô đánh dấu / nút chọn trong hàng ô nhập
        styles.Add(S<CalendarDatePicker>(x => x.OfType<CalendarDatePicker>(), (Layoutable.HeightProperty, 34.0), (CalendarDatePicker.PaddingProperty, new Thickness(10, 0, 4, 0))));
        styles.Add(S<TextBox>(x => x.OfType<CalendarDatePicker>().Template().OfType<TextBox>(), (TextBox.MinHeightProperty, 32.0), (TextBox.PaddingProperty, new Thickness(0, 6))));
        styles.Add(S<CheckBox>(x => x.OfType<WrapPanel>().Class("ui-row").Descendant().OfType<CheckBox>(), (Layoutable.MinHeightProperty, 34.0)));
        styles.Add(S<RadioButton>(x => x.OfType<WrapPanel>().Class("ui-row").Descendant().OfType<RadioButton>(), (Layoutable.MinHeightProperty, 34.0)));
        styles.Add(S<Expander>(x => x.OfType<Expander>(), (Expander.CornerRadiusProperty, new CornerRadius(10)), (Expander.BorderBrushProperty, B("#E7E4DC")),
            (Expander.BackgroundProperty, B("#FBFAF7"))));

        // Tiêu đề cột bảng: bớt lề, ẩn chỗ biểu tượng sắp xếp (sắp xếp / lọc qua nút ▾ của từng cột) để bảng nhiều cột vừa màn hình
        styles.Add(S<Avalonia.Controls.DataGridColumnHeader>(x => x.OfType<Avalonia.Controls.DataGridColumnHeader>(),
            (Avalonia.Controls.DataGridColumnHeader.PaddingProperty, new Thickness(8, 4, 2, 4)), (Avalonia.Layout.Layoutable.MinWidthProperty, 0.0),
            (Avalonia.Controls.DataGridColumnHeader.BackgroundProperty, B("#F8F7F3")), (Avalonia.Controls.DataGridColumnHeader.ForegroundProperty, B("#667085")),
            (Avalonia.Controls.DataGridColumnHeader.FontSizeProperty, 12.0), (Avalonia.Controls.DataGridColumnHeader.FontWeightProperty, FontWeight.SemiBold),
            (Avalonia.Controls.DataGridColumnHeader.HorizontalContentAlignmentProperty, Avalonia.Layout.HorizontalAlignment.Stretch)));
        styles.Add(S<Avalonia.Controls.DataGridColumnHeader>(x => x.OfType<Avalonia.Controls.DataGridColumnHeader>().Template().Name("SortIcon"),
            (Visual.IsVisibleProperty, false)));
    }
}
