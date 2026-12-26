using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace QuanLyNPL.App.Screens;

/// <summary>
/// Màn gom nhiều màn cùng chủ đề thành thẻ con (vd. Mã hàng | Chủng loại | Lưới size) – menu chỉ còn một mục.
/// Mỗi thẻ là màn gốc (giữ nguyên chức năng, quyền, khóa tính năng), nhúng không tiêu đề; trạng thái từng thẻ được giữ khi chuyển qua lại.
/// </summary>
public sealed class TabsScreen : Screen
{
    readonly string _title, _subtitle;
    readonly string[] _tabs;
    readonly Dictionary<string, Screen> _made = new();
    string _cur;

    public TabsScreen(string title, string subtitle, params string[] tabs) { _title = title; _subtitle = subtitle; _tabs = tabs; _cur = tabs[0]; }

    public override string Title => _title;
    public override string Subtitle => _subtitle;
    public IReadOnlyList<string> Tabs => _tabs;
    public string Current => _cur;
    /// <summary>Màn của thẻ đang mở (kiểm thử).</summary>
    public Screen? CurrentChild => _made.GetValueOrDefault(_cur);

    /// <summary>Chọn thẻ (và màn cụ thể đã dựng sẵn dữ liệu, vd. mở từ nút liên kết).</summary>
    public TabsScreen Select(string tab, Screen? screen = null)
    {
        if (!_tabs.Contains(tab)) return this;
        _cur = tab;
        if (screen is not null) _made[tab] = screen;
        return this;
    }

    protected override Control Build()
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        var track = new Border { Background = Brush.Parse("#EFEDE6"), CornerRadius = new CornerRadius(10), Padding = new Thickness(4), HorizontalAlignment = HorizontalAlignment.Left, Child = bar,
            Margin = new Thickness(0, 0, 0, 14) };
        foreach (var t in _tabs)
        {
            var on = t == _cur;
            // thẻ đang mở: nền navy chữ trắng (như nút chính); thẻ khác: nền trắng viền mảnh, chữ navy – rê chuột nền teal nhạt
            var b = new Button
            {
                Content = t, Padding = new Thickness(18, 7), CornerRadius = new CornerRadius(8), FontWeight = FontWeight.SemiBold,
            };
            b.Classes.Add("view-toggle"); b.Classes.Add("tab");
            if (on) { b.Classes.Add("primary"); b.Classes.Add("active"); b.Effect = new DropShadowEffect { BlurRadius = 6, OffsetX = 0, OffsetY = 2, Opacity = 0.22, Color = Color.Parse("#14213D") }; }
            else b.Classes.Add("sec");
            var tab = t;
            b.Click += (_, _) => { if (_cur != tab) { _cur = tab; Reload(); } };
            bar.Children.Add(b);
        }
        if (!_made.TryGetValue(_cur, out var child))
        {
            var item = MainWindow.FindItem(_cur);
            child = item?.Item.Make() ?? throw new InvalidOperationException("Không có màn " + _cur);
            _made[_cur] = child;
        }
        var (mi, it) = MainWindow.FindItem(_cur) is { } f ? (f.Module, f.Item) : (null, null);
        child.Embedded = true;
        child.NavTitle = _cur;
        if (mi is not null && it is not null) child.Feature = mi.FeatureOf(it);
        child.Reload();
        // màn con được giữ lại giữa các lần dựng: gỡ khỏi khung cũ trước khi gắn vào khung mới
        // (không gỡ thì Avalonia báo "already has a visual parent" khi quay lại thẻ đã mở hoặc khi dựng lại thẻ đang mở)
        return Ui.Col(track, Ui.Detach(child));
    }
}

/// <summary>
/// Thư viện báo cáo: mọi báo cáo ít dùng hằng ngày gom theo nhóm, mỗi báo cáo một thẻ có mô tả ngắn – bấm để mở.
/// Menu chỉ giữ báo cáo dùng hằng ngày (Tồn hiện tại, Nhập – xuất – tồn, Thẻ kho).
/// </summary>
public sealed class ReportLibraryScreen : Screen
{
    public const string ScreenTitle = "Thư viện báo cáo";
    public override string Title => ScreenTitle;
    public override string Subtitle => "Tất cả báo cáo theo nhóm. Bấm một báo cáo để mở – mọi báo cáo có lọc, xuất Excel / PDF theo mẫu thống nhất.";

    /// <summary>(nhóm, [(mục menu, mô tả)]). Chỉ hiện mục có trong bản đang chạy và được phép theo gói tính năng.</summary>
    public static readonly (string Group, (string Nav, string What)[] Items)[] Groups =
    {
        ("Kho NPL", new[] {
            ("Tồn hiện tại", "Tồn thực tế, đã giữ, khả dụng từng NPL"),
            ("Nhập – xuất – tồn", "Tồn đầu kỳ, nhập, xuất, tồn cuối theo kỳ"),
            ("Thẻ kho", "Từng giao dịch và tồn sau mỗi lần của một NPL"),
            ("Lịch sử giao dịch", "Mọi phiếu nhập / xuất / điều chỉnh theo kỳ"),
            ("Báo cáo nhập kho", "Phiếu nhập theo khách hàng, nhà cung cấp, kỳ"),
            ("Báo cáo xuất kho", "Phiếu cấp phát, xuất khác theo kỳ"),
            ("Hàng sắp hết", "Khả dụng dưới tồn tối thiểu"),
            ("Tồn theo nhóm NPL", "Tổng hợp tồn theo nhóm vải, chỉ, nhãn…"),
            ("Tồn vượt tối đa", "Tồn thực tế trên mức tối đa"),
            ("Tồn lâu ngày", "NPL lâu chưa xuất"),
            ("Theo nhà cung cấp", "Nhập kho theo nhà cung cấp"),
        }),
        ("Tổ / chuyền", new[] {
            ("Cân đối tổ", "Đã cấp – nhu cầu – dư / thiếu từng nơi nhận"),
            ("Báo cáo theo tổ", "Một tổ qua nhiều đơn: đã nhận, định mức, đã trả, còn giữ, hao hụt, lý do"),
            ("Tiến độ cấp phát theo size", "Đơn – đã cấp – còn lại theo loại BOM, chủng loại, size"),
            ("Hao hụt vượt định mức", "Cấp thêm ngoài định mức (hỏng, mất…) theo tổ, đơn"),
            ("Sổ dư thiếu theo phiếu cấp", "Sổ dư / thiếu của từng nơi nhận chuyển qua các phiếu cấp"),
        }),
        ("Đơn hàng", new[] {
            ("Đáp ứng đơn hàng", "Đơn nào thiếu NPL, thiếu bao nhiêu, may được tối đa mấy bộ"),
            ("Bảng NPL cho khách hàng", "Một hoặc nhiều đơn của khách: đã nhận, đã dùng, còn lại"),
            ("Nhu cầu theo đơn", "NPL cần cho từng đơn theo BOM"),
            ("Số bộ tối đa sản xuất được", "Với tồn hiện tại may được tối đa bao nhiêu bộ"),
            ("Định mức một bộ", "Lượng NPL cho một bộ theo size"),
        }),
        ("Thành phẩm", new[] {
            ("Báo cáo thành phẩm", "Nhập – xuất theo kỳ, giao hàng theo khách, theo đơn"),
            ("Tiến độ đóng gói", "Đã nhập, đã đóng, đã xuất từng đơn"),
        }),
        ("Hệ thống", new[] {
            ("Lịch sử cấu hình", "Các lần điều chỉnh đơn: lý do, BOM áp dụng"),
            ("Nhật ký thay đổi", "Sửa gì, lúc nào, lý do"),
        }),
    };

    protected override Control Build()
    {
        var col = new StackPanel { Spacing = 4 };
        foreach (var (group, items) in Groups)
        {
            var shown = items.Where(i => MainWindow.FindItem(i.Nav) is { } f && QuanLyNPL.Data.Features.Has(f.Module.FeatureOf(f.Item))).ToList();
            if (shown.Count == 0) continue;
            var h = Ui.Overline(group); h.Margin = new Thickness(2, 10, 0, 8); col.Children.Add(h);
            var wrap = new WrapPanel();
            foreach (var (nav, what) in shown)
            {
                var b = new Button
                {
                    Padding = new Thickness(0), Margin = new Thickness(0, 0, 12, 12), Background = Brushes.Transparent, BorderThickness = new Thickness(0), Classes = { "report-tile" },
                    Content = new Border
                    {
                        Width = 280, Height = 78, Background = Ui.Surface, BorderBrush = Ui.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 12),
                        BoxShadow = Ui.CardShadow,
                        Child = new DockPanel { Children = {
                            Dock(new TextBlock { Text = "›", FontSize = 20, Foreground = Ui.LineStrong, VerticalAlignment = VerticalAlignment.Center }, Avalonia.Controls.Dock.Right),
                            new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0), Children = {
                                new TextBlock { Text = nav, FontWeight = FontWeight.SemiBold, Foreground = Ui.Navy, TextTrimming = TextTrimming.CharacterEllipsis },
                                new TextBlock { Text = what, FontSize = 12, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis } } } } }
                    }
                };
                ToolTip.SetTip(b, nav + " – " + what);
                var t = nav; b.Click += (_, _) => App.Main.Go(t);
                wrap.Children.Add(b);
            }
            col.Children.Add(wrap);
        }
        return col;
    }

    static Control Dock(Control c, Avalonia.Controls.Dock d) { DockPanel.SetDock(c, d); return c; }
}
