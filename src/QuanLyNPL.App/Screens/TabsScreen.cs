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
            b.Click += (_, _) => { if (_cur != tab) { _cur = tab; _made.GetValueOrDefault(tab)?.OnTabShown(); Reload(); } };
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
