using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using QuanLyNPL.Data;

namespace QuanLyNPL.App;

/// <summary>
/// Dải quy trình kho: Nhận NPL → Cấp phát → Nhập thành phẩm → Đóng thùng → Xuất hàng, nối bằng đường "chỉ may".
/// Mỗi bước: số việc đang chờ (nháp chưa xác nhận, thùng chờ đóng, thùng chờ xuất) và số phiếu hôm nay; bấm để mở màn của bước.
/// Hiện ở đầu các màn nghiệp vụ và ở Bàn làm việc – luôn biết mình đang ở bước nào, bước nào đang ùn việc.
/// </summary>
public static class Flow
{
    /// <summary>Bước: tên hiển thị, mục menu mở ra, tính năng (gói), mô tả ngắn.</summary>
    public sealed record Step(int No, string Label, string NavTitle, string Feature, string What);

    public static readonly Step[] Steps =
    {
        new(1, "Nhận NPL", "Phiếu nhập", Features.Npl, "Khách hàng giao nguyên phụ liệu"),
        new(2, "Cấp phát", "Cấp phát cho tổ", Features.Npl, "Cấp NPL cho tổ cắt / chuyền may"),
        new(3, "Nhập thành phẩm", "Nhập thành phẩm", Features.Tp, "Nhận hàng may xong vào kho"),
        new(4, "Đóng thùng", "Đóng thùng / kiện", Features.Tp, "Đóng thùng / kiện theo size"),
        new(5, "Xuất hàng", "Xuất thành phẩm", Features.Tp, "Giao hàng cho khách"),
    };

    /// <summary>Các bước của bản đang chạy (Lite: chỉ thành phẩm; gói chưa có: ẩn bước của gói đó).</summary>
    public static List<Step> Visible() => Steps.Where(s => (!Edition.IsLite || s.Feature == Features.Tp) && (!Features.Enforced || Features.Has(s.Feature))).ToList();

    public static bool IsFlowScreen(string? navTitle) => navTitle is not null && Steps.Any(s => s.NavTitle == navTitle);

    /// <summary>Số liệu từng bước: (việc đang chờ, chữ mô tả việc chờ, phiếu hôm nay).</summary>
    public sealed record StepLoad(int Pending, string PendingText, int Today);

    static long N(string sql, params (string, object?)[] p) => Convert.ToInt64(Db.Scalar(App.X.C, sql, null, p) ?? 0L);

    public static Dictionary<int, StepLoad> Loads()
    {
        var c = App.X.C;
        var d0 = Db.Date(DateTime.Today); var d1 = Db.Date(DateTime.Today.AddDays(1));
        var open = "SELECT id FROM \"order\" WHERE status='OPEN'";
        int I(long v) => (int)v;
        var res = new Dictionary<int, StepLoad>();
        try
        {
            res[1] = new(I(N("SELECT COUNT(*) FROM stock_doc WHERE type='IN' AND status='DRAFT'")), "phiếu nháp",
                I(N("SELECT COUNT(*) FROM stock_doc WHERE type='IN' AND status='CONFIRMED' AND confirmed_at>=$a AND confirmed_at<$b", ("$a", d0), ("$b", d1))));
            res[2] = new(I(N("SELECT COUNT(*) FROM stock_doc WHERE type='OUT' AND status='DRAFT' AND order_id IS NOT NULL")), "phiếu nháp",
                I(N("SELECT COUNT(*) FROM stock_doc WHERE type='OUT' AND status='CONFIRMED' AND order_id IS NOT NULL AND confirmed_at>=$a AND confirmed_at<$b", ("$a", d0), ("$b", d1))));
            res[3] = new(0, "", I(N("SELECT COUNT(*) FROM fg_doc WHERE type='IN' AND cancelled_at IS NULL AND created_at>=$a AND created_at<$b", ("$a", d0), ("$b", d1))));
            res[4] = new(I(N($"SELECT COUNT(*) FROM fg_pack WHERE packed_at IS NULL AND order_id IN ({open})")), "chờ đóng",
                I(N("SELECT COUNT(*) FROM fg_pack WHERE packed_at>=$a AND packed_at<$b", ("$a", d0), ("$b", d1))));
            res[5] = new(I(N($"SELECT COUNT(*) FROM fg_pack WHERE packed_at IS NOT NULL AND out_doc_id IS NULL AND order_id IN ({open})")), "thùng chờ xuất",
                I(N("SELECT COUNT(*) FROM fg_doc WHERE type='OUT' AND cancelled_at IS NULL AND created_at>=$a AND created_at<$b", ("$a", d0), ("$b", d1))));
        }
        catch (Exception ex) { Log.Error("Flow.Loads", ex); }
        return res;
    }

    /// <summary>Dải quy trình. <paramref name="current"/> = mục menu đang mở (bước đang đứng); large = bản lớn ở Bàn làm việc.</summary>
    public static Control Ribbon(string? current, bool large = false)
    {
        var steps = Visible();
        if (steps.Count == 0) return new Control();
        if (large && App.Main is { ContentWidth: > 0 and < 880 }) large = false;   // cửa sổ hẹp (≈1024 px): bản gọn, đủ 5 bước trên một dòng
        var loads = Loads();
        var g = new Grid { Classes = { "flow-ribbon" } };
        for (var i = 0; i < steps.Count; i++)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            if (i < steps.Count - 1) g.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star) { MinWidth = 18 });
        }
        var curIdx = steps.FindIndex(s => s.NavTitle == current);
        for (var i = 0; i < steps.Count; i++)
        {
            var st = steps[i];
            var ld = loads.GetValueOrDefault(st.No) ?? new StepLoad(0, "", 0);
            var isCur = i == curIdx;
            var dotBg = isCur ? Ui.Navy : ld.Pending > 0 ? Ui.WarnSoft : Ui.Surface2;
            var dotFg = isCur ? Brushes.White : ld.Pending > 0 ? Ui.Warn : Ui.Muted;
            var size = large ? 34 : 26;
            var dot = new Border
            {
                Width = size, Height = size, CornerRadius = new CornerRadius(size / 2.0), Background = dotBg, VerticalAlignment = VerticalAlignment.Center,
                BorderBrush = isCur ? Ui.Teal : ld.Pending > 0 ? Ui.Warn : Ui.LineStrong, BorderThickness = new Thickness(isCur ? 2 : 1),
                Child = new TextBlock { Text = (i + 1).ToString(), Foreground = dotFg, FontWeight = FontWeight.Bold, FontSize = large ? 14 : 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            var sub = ld.Pending > 0 ? $"{ld.Pending} {ld.PendingText}" : ld.Today > 0 ? $"hôm nay {ld.Today}" : large ? st.What : "";
            var text = new StackPanel { Spacing = 0, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 4, 0), Children = {
                new TextBlock { Text = st.Label, FontWeight = isCur ? FontWeight.Bold : FontWeight.SemiBold, Foreground = isCur ? Ui.Navy : Ui.Ink, FontSize = large ? 14 : 13 },
                new TextBlock { Text = sub, FontSize = 11.5, Foreground = ld.Pending > 0 ? Ui.Warn : Ui.Muted, IsVisible = sub.Length > 0, FontWeight = ld.Pending > 0 ? FontWeight.SemiBold : FontWeight.Normal,
                    MaxWidth = large ? 170 : 130, TextTrimming = TextTrimming.CharacterEllipsis } } };
            var b = new Button { Classes = { "flow-step" }, Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { dot, text } }, CornerRadius = new CornerRadius(10) };
            if (isCur) b.Classes.Add("current");
            ToolTip.SetTip(b, $"Bước {i + 1}: {st.Label} – {st.What}" + (ld.Pending > 0 ? $"\nĐang chờ: {ld.Pending} {ld.PendingText}" : "") + (ld.Today > 0 ? $"\nHôm nay: {ld.Today}" : "") + (isCur ? "" : "\nBấm để mở"));
            var nav = st.NavTitle;
            b.Click += (_, _) => { if (!isCur) App.Main.Go(nav); };
            Grid.SetColumn(b, i * 2); g.Children.Add(b);
            if (i < steps.Count - 1)
            {
                var done = curIdx > i;
                var line = Ui.Stitch(done ? Ui.Teal : Ui.LineStrong, done ? 1.8 : 1.4); line.Margin = new Thickness(2, 0);
                Grid.SetColumn(line, i * 2 + 1); g.Children.Add(line);
            }
        }
        return new Border
        {
            Background = Ui.Surface, BorderBrush = Ui.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
            Padding = large ? new Thickness(16, 14) : new Thickness(10, 6), Margin = new Thickness(0, 0, 0, 16), Child = g
        };
    }
}
