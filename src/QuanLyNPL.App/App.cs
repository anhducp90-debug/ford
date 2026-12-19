using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Markup.Xaml.Styling;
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
        RequestedThemeVariant = ThemeVariant.Light;
        Styles.Add(new FluentTheme());
        Styles.Add(new StyleInclude(new Uri("avares://QuanLyNPL")) { Source = new Uri("avares://Avalonia.Controls.DataGrid/Themes/Fluent.xaml") });
        Resources["DataGridSortIconMinWidth"] = 0.0;   // biểu tượng sắp xếp đã ẩn: không chừa 32 px mỗi tiêu đề cột
        Resources["SystemAccentColor"] = Color.Parse("#0A7FA0");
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

    static void Start(IClassicDesktopStyleApplicationLifetime desktop, string dir, QuanLyNPL.Data.DataVault? vault, bool show = false)
    {
        try
        {
            X = new Ctx(dir, vault);
            QuanLyNPL.Data.MachineLock.Check(X.C);   // bản Khách hàng: dữ liệu của máy khác → chỉ xem
            X.AutoBackup();
            try { X.Issue.ReconcileAllOnce(); } catch (Exception ex) { Log.Error("ReconcileOverOrder", ex); }
            try { QuanLyNPL.Data.IntegrityService.Refresh(X.C); } catch (Exception ex) { Log.Error("Integrity", ex); }
            Main = new MainWindow();
            desktop.MainWindow = Main;
            desktop.ShutdownRequested += (_, _) => { X.TryExternalBackup(); X.C.Dispose(); };
            if (show) Main.Show();
        }
        catch (Exception ex) { StartFailed(desktop, ex); if (show) desktop.MainWindow?.Show(); }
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
        var navy = B("#092B50"); var teal = B("#00B9A7");
        styles.Add(S<Button>(x => x.OfType<Button>(), (Button.CornerRadiusProperty, new CornerRadius(8)), (Button.MinHeightProperty, 34.0)));
        styles.Add(S<Button>(x => x.OfType<Button>().Class("primary"), (Button.BackgroundProperty, teal), (Button.ForegroundProperty, navy)));
        styles.Add(S<Button>(x => x.OfType<Button>().Class("primary").Class(":pointerover").Template().OfType<ContentPresenter>(),
            (ContentPresenter.BackgroundProperty, B("#1CC9B8")), (ContentPresenter.ForegroundProperty, navy)));
        styles.Add(S<Button>(x => x.OfType<Button>().Class("primary").Class(":pressed").Template().OfType<ContentPresenter>(),
            (ContentPresenter.BackgroundProperty, B("#00A594")), (ContentPresenter.ForegroundProperty, navy)));
        styles.Add(S<Button>(x => x.OfType<Button>().Class("primary").Class(":disabled").Template().OfType<ContentPresenter>(),
            (ContentPresenter.BackgroundProperty, B("#BFE9E4")), (ContentPresenter.ForegroundProperty, B("#5B6B82"))));

        // Thanh cuộn trong bảng: luôn hiện đủ dày, chiếm chỗ riêng (không vẽ đè lên dòng cuối)
        styles.Add(S<ScrollBar>(x => x.OfType<DataGrid>().Template().OfType<ScrollBar>(), (ScrollBar.AllowAutoHideProperty, false)));
        styles.Add(S<DataGridRowsPresenter>(x => x.OfType<DataGrid>().Template().OfType<DataGridRowsPresenter>(), (Grid.RowSpanProperty, 1)));

        // Nút phụ: nền trắng, viền mảnh
        styles.Add(S<Button>(x => x.OfType<Button>().Class("sec"), (Button.BackgroundProperty, Brushes.White), (Button.ForegroundProperty, navy),
            (Button.BorderBrushProperty, B("#D5DFEA")), (Button.BorderThicknessProperty, new Thickness(1))));
        styles.Add(S<Button>(x => x.OfType<Button>().Class("sec").Class(":pointerover").Template().OfType<ContentPresenter>(),
            (ContentPresenter.BackgroundProperty, B("#EEF4FA")), (ContentPresenter.BorderBrushProperty, B("#9FC3DE")), (ContentPresenter.ForegroundProperty, navy)));
        styles.Add(S<Button>(x => x.OfType<Button>().Class("sec").Class(":pressed").Template().OfType<ContentPresenter>(),
            (ContentPresenter.BackgroundProperty, B("#E1EBF5")), (ContentPresenter.ForegroundProperty, navy)));

        // Menu trái (nền navy)
        styles.Add(S<Button>(x => x.OfType<Button>().Class("nav"), (Button.BackgroundProperty, Brushes.Transparent), (Button.ForegroundProperty, B("#C3D0DF")),
            (Button.BorderThicknessProperty, new Thickness(0)), (Button.MinHeightProperty, 0.0)));
        styles.Add(S<Button>(x => x.OfType<Button>().Class("nav").Class("mod"), (Button.ForegroundProperty, Brushes.White)));
        styles.Add(S<Button>(x => x.OfType<Button>().Class("nav").Class("active"), (Button.BackgroundProperty, B("#2E00B9A7")), (Button.ForegroundProperty, Brushes.White)));
        styles.Add(S<Button>(x => x.OfType<Button>().Class("nav").Class(":pointerover").Template().OfType<ContentPresenter>(),
            (ContentPresenter.BackgroundProperty, B("#1FFFFFFF")), (ContentPresenter.ForegroundProperty, Brushes.White)));
        styles.Add(S<Button>(x => x.OfType<Button>().Class("nav").Class(":pressed").Template().OfType<ContentPresenter>(),
            (ContentPresenter.BackgroundProperty, B("#33FFFFFF")), (ContentPresenter.ForegroundProperty, Brushes.White)));

        // Ô nhập
        styles.Add(S<TextBox>(x => x.OfType<TextBox>(), (TextBox.CornerRadiusProperty, new CornerRadius(8)), (TextBox.MinHeightProperty, 34.0), (TextBox.FontFamilyProperty, Ui.AppFont)));
        styles.Add(S<ComboBox>(x => x.OfType<ComboBox>(), (ComboBox.CornerRadiusProperty, new CornerRadius(8)), (ComboBox.MinHeightProperty, 34.0)));
        styles.Add(S<CalendarDatePicker>(x => x.OfType<CalendarDatePicker>(), (CalendarDatePicker.CornerRadiusProperty, new CornerRadius(8))));
        styles.Add(S<Expander>(x => x.OfType<Expander>(), (Expander.CornerRadiusProperty, new CornerRadius(12))));

        // Tiêu đề cột bảng: bớt lề, ẩn chỗ biểu tượng sắp xếp (sắp xếp / lọc qua nút ▾ của từng cột) để bảng nhiều cột vừa màn hình
        styles.Add(S<Avalonia.Controls.DataGridColumnHeader>(x => x.OfType<Avalonia.Controls.DataGridColumnHeader>(),
            (Avalonia.Controls.DataGridColumnHeader.PaddingProperty, new Thickness(8, 4, 2, 4)), (Avalonia.Layout.Layoutable.MinWidthProperty, 0.0)));
        styles.Add(S<Avalonia.Controls.DataGridColumnHeader>(x => x.OfType<Avalonia.Controls.DataGridColumnHeader>().Template().Name("SortIcon"),
            (Visual.IsVisibleProperty, false)));
    }
}
