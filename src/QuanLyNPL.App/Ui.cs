using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Microsoft.Data.Sqlite;
using QuanLyNPL.Data;

namespace QuanLyNPL.App;

/// <summary>Lựa chọn trong ComboBox: hiển thị Text, giữ Value.</summary>
public sealed record Opt<T>(string Text, T Value)
{
    public override string ToString() => Text;
}

/// <summary>Một dòng của bảng hiển thị: các ô đã định dạng + đối tượng gốc.</summary>
public sealed class GridRow(string[] c, object? tag = null)
{
    public string[] C { get; } = c;
    public object? Tag { get; } = tag;
}

public static class Ui
{
    // Ngôn ngữ thiết kế "Denim & Chalk" (vải denim – phấn may – sợi chỉ):
    //   mực denim #14213D cho chữ / nút chính, nền phấn ấm #F5F4F0, sợi chỉ teal #0FB5A3 (màu thương hiệu) chỉ dùng làm điểm nhấn
    //   (mục đang chọn, bước quy trình, tiến độ); màu trạng thái dịu, luôn kèm chữ.
    public static readonly IBrush Accent = Brush.Parse("#1F3F73"), AccentSoft = Brush.Parse("#EAF0FA"), Ink = Brush.Parse("#1A2233"),
        Muted = Brush.Parse("#667085"), Line = Brush.Parse("#E7E4DC"), LineStrong = Brush.Parse("#D6D1C4"), Surface = Brushes.White, Surface2 = Brush.Parse("#F8F7F3"),
        Bg = Brush.Parse("#F5F4F0"), Ok = Brush.Parse("#127A57"), OkSoft = Brush.Parse("#E3F4EC"), Warn = Brush.Parse("#A65A06"),
        WarnSoft = Brush.Parse("#FCF1E1"), Bad = Brush.Parse("#BE3228"), BadSoft = Brush.Parse("#FBE9E7"),
        Navy = Brush.Parse("#14213D"), Teal = Brush.Parse("#0FB5A3"), TealDark = Brush.Parse("#0B8C7F"), TealSoft = Brush.Parse("#E4F6F3"), Cyan = Brush.Parse("#39BDE5");

    static readonly NumberFormatInfo Vn = new() { NumberDecimalSeparator = ",", NumberGroupSeparator = "." };

    // ---------- Định dạng ----------
    public static string N(decimal d) => d.ToString("#,##0.####", Vn);
    public static string D(DateTime d) => d.ToString("dd/MM/yyyy");
    public static string DT(DateTime d) => d.ToString("dd/MM/yyyy HH:mm");
    public static string Cell(object? v) => v switch
    {
        null => "", decimal d => N(d), int n => N(n), long n => N(n), DateTime t => D(t), bool b => b ? "Có" : "", _ => v.ToString() ?? ""
    };

    /// <summary>Đọc số kiểu Việt Nam, khớp cách hiển thị: "1,5", "1.5", "1.234,5", "1.000" (= 1000). Xem Num.TryDec.</summary>
    public static decimal Dec(string? text, string field)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new BusinessException($"Chưa nhập {field}.");
        if (!Num.TryDec(text, out var v)) throw new BusinessException($"{field} không phải số: \"{text}\".");
        return v;
    }

    static int _group;
    /// <summary>Tên nhóm nút chọn (RadioButton) duy nhất cho mỗi lần dựng màn hình: nút cũ chưa gỡ cùng tên nhóm sẽ làm nút mới mất dấu chọn.</summary>
    public static string Group(string name) => $"{name}#{++_group}";

    public static string Req(TextBox tb, string field) =>
        string.IsNullOrWhiteSpace(tb.Text) ? throw new BusinessException($"Chưa nhập {field}.") : tb.Text.Trim();

    // ---------- Khối giao diện ----------
    public static TextBlock H1(string t) => new() { Text = t, FontSize = 22, FontWeight = FontWeight.Bold, Foreground = Navy, TextWrapping = TextWrapping.Wrap, LetterSpacing = -0.3 };
    public static TextBlock H3(string t) => new() { Text = t, FontSize = 14.5, FontWeight = FontWeight.SemiBold, Foreground = Navy, Margin = new Thickness(0, 0, 0, 8), TextWrapping = TextWrapping.Wrap };
    /// <summary>Nhãn nhóm: chữ nhỏ in hoa, giãn chữ (tiêu đề nhóm thẻ, nhóm menu).</summary>
    public static TextBlock Overline(string t, IBrush? fg = null) => new() { Text = t.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = fg ?? Muted, LetterSpacing = 0.6 };
    /// <summary>Đường "chỉ may" nét đứt – dấu ấn của bộ giao diện (nối các bước quy trình, ngăn nhóm).</summary>
    public static Control Stitch(IBrush? color = null, double thickness = 1.4) => new Avalonia.Controls.Shapes.Line
    {
        StartPoint = new Point(0, 0), EndPoint = new Point(1, 0), Stretch = Stretch.Fill, Stroke = color ?? LineStrong, StrokeThickness = thickness,
        StrokeDashArray = new Avalonia.Collections.AvaloniaList<double> { 3, 2.5 }, StrokeLineCap = PenLineCap.Round, VerticalAlignment = VerticalAlignment.Center, Height = thickness
    };
    /// <summary>Ô số liệu nhanh: nhãn nhỏ, số lớn, ghi chú; màu theo trạng thái.</summary>
    public static Border Stat(string label, string value, string kind = "", string? note = null, double width = 190)
    {
        var fg = kind switch { "bad" => Bad, "warn" => Warn, "ok" => Ok, "teal" => TealDark, _ => Navy };
        return new Border
        {
            Background = Surface, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 12), Width = width,
            Margin = new Thickness(0, 0, 12, 12), BoxShadow = CardShadow,
            Child = new StackPanel { Spacing = 2, Children = {
                Overline(label),
                new TextBlock { Text = value, FontSize = 24, FontWeight = FontWeight.Bold, Foreground = fg, LetterSpacing = -0.4 },
                note is null ? new Control() : new TextBlock { Text = note, FontSize = 12, Foreground = Muted, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis } } }
        };
    }
    public static TextBlock Hint(string t) => new() { Text = t, Foreground = Muted, FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
    public static TextBlock Text(string t, IBrush? fg = null, bool bold = false) =>
        new() { Text = t, Foreground = fg ?? Ink, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };

    /// <summary>Ô bộ lọc / ô nhập có nhãn phía trên (cùng cỡ chữ, màu với nhãn biểu mẫu) – dùng chung cho bộ lọc báo cáo, Tổng quan, Hệ thống.</summary>
    public static Control Field(string label, Control c) => new StackPanel { Spacing = 3, Margin = new Thickness(0, 0, 12, 8), VerticalAlignment = VerticalAlignment.Bottom,
        Children = { new TextBlock { Text = label, Foreground = Muted, FontSize = 12.5 }, c } };

    /// <summary>Nhãn của một ô nhập. Trong Ui.Row nhãn được ghép với điều khiển ngay sau nó thành một ô (nhãn ở trên) để không bị tách khi xuống dòng.</summary>
    public static Control Label(string t, bool required = false)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
        p.Classes.Add("field-label");
        p.Children.Add(new TextBlock { Text = t, Foreground = Muted, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center });
        if (required) p.Children.Add(new TextBlock { Text = " *", Foreground = Warn, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center });
        return p;
    }

    /// <summary>Phông của ứng dụng: chỉ Inter nhúng sẵn (đủ Latin, tiếng Việt, Cyrillic) – không ghép phông dự phòng.</summary>
    public static readonly FontFamily AppFont = new("fonts:Inter#Inter");

    public static TextBox Input(double width = 160, string? watermark = null, string? text = null) =>
        new() { Width = width, Watermark = watermark, Text = text, VerticalAlignment = VerticalAlignment.Center };

    public static Button Btn(string text, Action onClick, bool primary = false, bool danger = false)
    {
        var b = new Button { Content = text, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(14, 7) };
        b.Classes.Add(primary ? "primary" : "sec");   // màu: style trong App.Theme (chính = teal, phụ = trắng viền, có hover)
        if (primary) b.FontWeight = FontWeight.SemiBold;
        if (danger) { b.Foreground = Bad; b.Classes.Add("danger"); }   // giữ chữ đỏ cả khi rê chuột / nhấn (style trong App.Theme)
        b.Click += (_, _) => Try(onClick);   // lỗi bất ngờ: báo hộp thoại + ghi nhật ký, không làm tắt phần mềm
        return b;
    }

    /// <summary>Nút phụ không nhận phím tắt Ctrl+S khi khung còn nút Lưu chính (vd. "Lưu nơi xuất/nhận" đứng trước "Lưu thực cấp").</summary>
    public static Button NoShortcut(Button b) { b.Classes.Add("no-shortcut"); return b; }

    public static Button BtnAsync(string text, Func<Task> onClick, bool primary = false, bool danger = false)
    {
        var b = Btn(text, () => { }, primary, danger);
        b.Click += async (_, _) =>
        {   // đang xử lý (xuất file, lưu, xác nhận…): khóa nút đến khi xong – không bấm hai lần tạo hai phiếu; con trỏ chờ + mờ nhẹ
            if (b.Classes.Contains("busy")) return;
            b.Classes.Add("busy"); b.IsEnabled = false; var cur = b.Cursor; b.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Wait);
            try { await TryAsync(onClick); } finally { b.Classes.Remove("busy"); b.IsEnabled = true; b.Cursor = cur; }
        };
        return b;
    }

    /// <summary>
    /// Hàng điều khiển tự xuống dòng theo bề rộng màn hình. Nhãn + điều khiển ngay sau thành một ô (nhãn ở trên),
    /// mọi phần tử căn đáy để ô nhập và nút thẳng hàng.
    /// </summary>
    public static WrapPanel Row(params Control?[] items)
    {
        var w = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        w.Classes.Add("ui-row");   // hàng ô nhập (kiểm thử căn hàng)
        var list = items.Where(i => i is not null).Cast<Control>().ToList();
        for (var k = 0; k < list.Count; k++)
        {
            var i = list[k];
            if (i.Classes.Contains("field-label") && k + 1 < list.Count && !list[k + 1].Classes.Contains("field-label"))
            {
                var input = list[++k];
                i.Margin = new Thickness(0, 0, 0, 3); input.Margin = new Thickness(0);
                input.VerticalAlignment = VerticalAlignment.Top; input.HorizontalAlignment = HorizontalAlignment.Left;
                i = new StackPanel { Children = { Detach(i), Detach(input) } };
            }
            // chữ đơn (số dòng, ghi chú ngắn) căn giữa theo chiều cao ô nhập 34 px bên cạnh
            i.Margin = i is TextBlock && !i.Classes.Contains("field-label") ? new Thickness(0, 0, 12, 16) : new Thickness(0, 0, 12, 8);
            i.VerticalAlignment = VerticalAlignment.Bottom;
            w.Children.Add(Detach(i));
        }
        return w;
    }

    public static StackPanel Col(params Control?[] items)
    {
        var s = new StackPanel { Spacing = 6 };
        foreach (var i in items) if (i is not null) s.Children.Add(Detach(i));
        return s;
    }

    /// <summary>
    /// Gỡ điều khiển khỏi cha hiện tại (nếu có) để gắn sang chỗ khác. Avalonia không cho một điều khiển có hai cha:
    /// điều khiển / màn hình được giữ lại rồi gắn vào bố cục mới (dựng lại màn, quay lại thẻ) phải gỡ trước.
    /// </summary>
    public static T Detach<T>(T c) where T : Control
    {
        switch (c.Parent)
        {
            case Panel p: p.Children.Remove(c); break;
            case ContentControl cc when ReferenceEquals(cc.Content, c): cc.Content = null; break;
            case Decorator d when ReferenceEquals(d.Child, c): d.Child = null; break;
            case Avalonia.Controls.Presenters.ContentPresenter cp when ReferenceEquals(cp.Content, c): cp.Content = null; break;
        }
        return c;
    }

    public static Border Card(string? title, params Control?[] items)
    {
        var s = Col(items);
        if (title is not null) { var h = H3(title); h.Classes.Add("card-title"); s.Children.Insert(0, h); }
        var card = new Border { Classes = { "card" }, Child = s, Background = Surface, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(22, 18), Margin = new Thickness(0, 0, 0, 16),
            BoxShadow = CardShadow };
        // Enter trong ô nhập = bấm nút chính của khung (Lưu / Tạo phiếu…)
        card.AddHandler(Avalonia.Input.InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key != Avalonia.Input.Key.Enter || e.Handled || e.Source is not TextBox { AcceptsReturn: false }) return;
            var primary = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(card).OfType<Button>().FirstOrDefault(b => b.Classes.Contains("primary") && b.IsEffectivelyEnabled);
            if (primary is null) return;
            e.Handled = true;
            primary.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        }, Avalonia.Interactivity.RoutingStrategies.Bubble);
        return card;
    }

    /// <summary>
    /// Khung phiếu nghiệp vụ: đầu khung (tên phiếu + nhãn trạng thái), các khu nội dung, thanh thao tác ở đáy khung
    /// (tóm tắt bên trái – nút bên phải, nút chính ngoài cùng bên phải). Vẫn là một "card" (Enter = nút chính, phím tắt theo khung).
    /// </summary>
    public static Border Form(string title, string? chip, string chipKind, Control? actions, params Control?[] sections)
    {
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        var h = H3(title); h.Margin = new Thickness(0); h.Classes.Add("card-title"); h.VerticalAlignment = VerticalAlignment.Center;
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Children = { h } };
        if (chip is not null) { var c = Chip(chip, chipKind); c.Margin = new Thickness(10, 0, 0, 0); titleRow.Children.Add(c); }
        head.Children.Add(titleRow);
        var items = new List<Control?> { head };
        items.AddRange(sections);
        if (actions is not null) items.Add(actions);
        var card = Card(null, items.ToArray());
        card.Classes.Add("form");
        return card;
    }

    /// <summary>
    /// Khung phiếu từ danh sách hàng như Card: hàng nút cuối cùng (Ui.Row chỉ có nút, có thể kèm một dòng chú thích sau) chuyển xuống
    /// thanh thao tác ở đáy khung (nút chính ngoài cùng bên phải). Dùng cho các màn lập phiếu còn lại – cùng bố cục với màn nghiệp vụ chính.
    /// </summary>
    public static Border Sheet(string title, string? chip, string chipKind, params Control?[] items)
    {
        var list = items.Where(i => i is not null).Cast<Control>().ToList();
        static bool IsButtons(Control c) => c is WrapPanel wp && wp.Children.Count > 0 && wp.Children.All(x => x is Button);
        var at = list.FindLastIndex(IsButtons);
        Control? bar = null;
        if (at >= 0 && at >= list.Count - 2 && (at == list.Count - 1 || list[^1] is TextBlock))
        {
            var wp = (WrapPanel)list[at];
            var btns = wp.Children.ToList(); wp.Children.Clear();
            list.RemoveAt(at);
            TextBlock? note = null;
            if (at < list.Count && list[at] is TextBlock tb) { note = tb; list.RemoveAt(at); }
            if (note is not null) { note.MaxWidth = 560; note.Margin = new Thickness(0); }
            bar = ActionBar(note, btns.ToArray());
        }
        return Form(title, chip, chipKind, bar, list.ToArray());
    }

    /// <summary>Một khu trong khung phiếu: nhãn nhóm in hoa + nội dung; cách khu trước bằng đường kẻ mảnh.</summary>
    public static Control Section(string label, params Control?[] items)
    {
        var col = Col(items);
        var o = Overline(label); o.Margin = new Thickness(0, 0, 0, 4);
        col.Children.Insert(0, o);
        return new Border { BorderBrush = Line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 14, 0, 0), Margin = new Thickness(0, 8, 0, 0), Child = col };
    }

    /// <summary>
    /// Thanh thao tác ở đáy khung phiếu: tóm tắt bên trái; bên phải: nút nguy hiểm (hủy / xóa) → nút phụ → nút chính (ngoài cùng bên phải).
    /// Nền phấn, tràn hết bề ngang khung.
    /// </summary>
    public static Control ActionBar(Control? summary, params Control?[] buttons)
    {
        var bs = buttons.Where(b => b is not null).Cast<Control>().ToList();
        bool Primary(Control c) => c.Classes.Contains("primary");
        bool Danger(Control c) => c is Button b && ReferenceEquals(b.Foreground, Bad);
        var ordered = bs.Where(Danger).Concat(bs.Where(c => !Danger(c) && !Primary(c))).Concat(bs.Where(Primary)).ToList();
        var right = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        foreach (var c in ordered) { c.Margin = new Thickness(8, 3, 0, 3); right.Children.Add(c); }
        var dock = new DockPanel();
        DockPanel.SetDock(right, Dock.Right); dock.Children.Add(right);
        if (summary is not null) { summary.VerticalAlignment = VerticalAlignment.Center; summary.HorizontalAlignment = HorizontalAlignment.Left; summary.Margin = new Thickness(0, 0, 16, 0); dock.Children.Add(summary); }
        var bar = new Border
        {
            Background = Surface2, BorderBrush = Line, BorderThickness = new Thickness(0, 1, 0, 0), CornerRadius = new CornerRadius(0, 0, 12, 12),
            Margin = new Thickness(-22, 14, -22, -18), Padding = new Thickness(22, 10), Child = dock
        };
        bar.Classes.Add("action-bar");
        return bar;
    }

    public static readonly BoxShadows CardShadow = BoxShadows.Parse("0 1 2 0 #0A14213D, 0 4 14 0 #0614213D");

    /// <summary>Cuộn tới khung khi màn hình vừa vẽ xong (vd. phiếu nháp vừa tạo).</summary>
    public static void FocusLater(Control c) => Avalonia.Threading.Dispatcher.UIThread.Post(() => c.BringIntoView(), Avalonia.Threading.DispatcherPriority.Background);

    public static Border Banner(string text, string kind)
    {
        var (bg, fg) = kind switch { "ok" => (OkSoft, Ok), "bad" => (BadSoft, Bad), "warn" => (WarnSoft, Warn), _ => (AccentSoft, Accent) };
        var mark = kind switch { "ok" => "✓", "bad" => "!", "warn" => "!", _ => "i" };
        return new Border
        {
            Background = bg, CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 10, 14, 10), Margin = new Thickness(0, 0, 0, 12),
            Child = new DockPanel { Children = {
                Docked(new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Background = fg, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 10, 0),
                    Child = new TextBlock { Text = mark, Foreground = Brushes.White, FontSize = 12, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } }, Dock.Left),
                new TextBlock { Text = text, Foreground = fg, FontWeight = FontWeight.Medium, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center } } }
        };
    }

    /// <summary>
    /// Trạng thái trống (chưa có dữ liệu để làm việc): khung nhạt, biểu tượng, câu hướng dẫn, nút đi tiếp – căn giữa, không để màn trơ một dòng thông báo.
    /// Chỉ trình bày lại thông báo và nút sẵn có.
    /// </summary>
    public static Border Empty(string text, string icon, params Control?[] actions)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var a in actions) if (a is not null) row.Children.Add(a);
        var e = new Border
        {
            Background = Surface, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(32, 28), Margin = new Thickness(0, 0, 0, 14),
            Child = new StackPanel { Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 640, Children = {
                new Border { Width = 48, Height = 48, CornerRadius = new CornerRadius(24), Background = Surface2, HorizontalAlignment = HorizontalAlignment.Center,
                    Child = MainWindow.NavIcon(icon, Muted, 22) },
                new TextBlock { Text = text, Foreground = Ink, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center },
                row } }
        };
        e.Classes.Add("empty-state");
        return e;
    }

    /// <summary>
    /// Khung số lượng theo size (màn hình): mỗi size một ô (size phía trên, số phía dưới), rộng đều, xuống hàng khi nhiều size; ô Tổng cuối nổi nhẹ.
    /// Dùng thay cho dòng chữ "110/56=40, 110/60=30…" để đọc và đối chiếu thẳng cột.
    /// </summary>
    public static Control SizeGrid(IReadOnlyList<(string Size, decimal Qty)> items, string totalLabel = "Tổng")
    {
        var w = new WrapPanel();
        w.Classes.Add("size-grid");
        Border Tile(string head, string val, bool total)
        {
            var b = new Border
            {
                Width = 76, Margin = new Thickness(0, 0, 6, 6), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
                BorderBrush = total ? Teal : Line, Background = total ? TealSoft : Surface, ClipToBounds = true,
                Child = new StackPanel { Children = {
                    new Border { Background = total ? TealSoft : Surface2, Padding = new Thickness(6, 3), BorderBrush = Line, BorderThickness = new Thickness(0, 0, 0, 1),
                        Child = new TextBlock { Text = head, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = total ? TealDark : Muted, HorizontalAlignment = HorizontalAlignment.Center } },
                    new TextBlock { Text = val, FontWeight = total ? FontWeight.Bold : FontWeight.SemiBold, Foreground = Navy, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(8, 4) } } }
            };
            b.Classes.Add(total ? "size-total" : "size-cell");
            return b;
        }
        foreach (var (z, q) in items) w.Children.Add(Tile(z, N(q), false));
        if (items.Count > 0) w.Children.Add(Tile(totalLabel, N(items.Sum(x => x.Qty)), true));
        return w;
    }

    static Control Docked(Control c, Dock d) { DockPanel.SetDock(c, d); return c; }

    public static Border Chip(string text, string kind)
    {
        var (bg, fg) = kind switch { "ok" => (OkSoft, Ok), "bad" => (BadSoft, Bad), "warn" => (WarnSoft, Warn), _ => (Surface2, Muted) };
        // nhãn trạng thái: một kích thước cho cả bảng, đầu khung, danh sách việc (cỡ 12, đậm vừa, đệm 8 × 2, bo 10)
        return new Border { Background = bg, CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 2), VerticalAlignment = VerticalAlignment.Center, MinHeight = 20,
            Child = new TextBlock { Text = text, Foreground = fg, FontSize = 12, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center } };
    }

    // ---------- Chọn ----------
    public static ComboBox Combo<T>(IEnumerable<Opt<T>> items, T? selected = default, double width = 220, Action<T>? onChange = null)
    {
        var list = items.ToList();
        var cb = new ComboBox { ItemsSource = list, Width = width, VerticalAlignment = VerticalAlignment.Center, MaxDropDownHeight = 420 };
        var sel = list.FirstOrDefault(o => EqualityComparer<T>.Default.Equals(o.Value, selected!));
        if (sel is not null) cb.SelectedItem = sel;
        var last = sel is null ? default : sel.Value;
        // Chỉ báo khi giá trị thực sự đổi (tránh vẽ lại lặp khi điều khiển tự đặt lại lựa chọn).
        if (onChange is not null) cb.SelectionChanged += (_, _) =>
        {
            if (cb.SelectedItem is Opt<T> o && !EqualityComparer<T>.Default.Equals(o.Value, last!)) { last = o.Value; onChange(o.Value); }
        };
        return cb;
    }

    public static T? Sel<T>(ComboBox cb) => cb.SelectedItem is Opt<T> o ? o.Value : default;

    public static CalendarDatePicker DateBox(DateTime? value = null)
    {
        var d = new CalendarDatePicker { SelectedDate = value, Width = 156, MinWidth = 156, SelectedDateFormat = CalendarDatePickerFormat.Custom, CustomDateFormatString = "dd/MM/yyyy", VerticalAlignment = VerticalAlignment.Center,
            Watermark = "dd/mm/yyyy" };
        // nút lịch: biểu tượng lịch rõ ràng (mẫu mặc định vẽ thiếu nét trên một số máy)
        d.TemplateApplied += (_, e) =>
        {
            if (e.NameScope.Find<Button>("PART_Button") is not { } b) return;
            b.Template = new Avalonia.Controls.Templates.FuncControlTemplate<Button>((btn, _) => new Avalonia.Controls.Presenters.ContentPresenter
            {
                Background = Brushes.Transparent, Padding = new Thickness(6, 0), VerticalContentAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center,
                [!Avalonia.Controls.Presenters.ContentPresenter.ContentProperty] = btn[!ContentControl.ContentProperty]
            });
            b.Content = MainWindow.NavIcon("calendar", Muted, 17); b.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand);
            ToolTip.SetTip(b, "Chọn ngày");
        };
        return d;
    }

    // ---------- Bảng (lọc kiểu Excel: xem FilterGrid) ----------
    public static Control Table(IReadOnlyList<string> headers, IEnumerable<GridRow> rows, ISet<int>? numeric = null, double maxHeight = 460, Action<object?>? onSelect = null,
        Func<object?, bool>? isSelected = null, string? key = null, Func<List<GridRow>, ReportTable>? export = null, bool totals = false, bool alwaysToolbar = false, bool pdf = false) =>
        new FilterGrid(key ?? "t|" + string.Join("|", headers), headers, rows, numeric, maxHeight, onSelect, isSelected,
            export ?? (vis => new ReportTable(ListTitle, Array.Empty<string>(), headers,
                vis.Select(r => r.C.Select((v, i) => numeric?.Contains(i) == true && Num.TryDec(v, out var d) ? (object?)d : v).ToArray()).ToList())), totals, alwaysToolbar, pdf: pdf).View;

    /// <summary>
    /// Mẫu báo cáo đầy đủ khi xuất file (thông tin đơn vị, bộ phận, ngày lập, STT, dòng Cộng, chữ ký). Báo cáo chưa gắn bộ phận lấy bộ phận của bản đang chạy
    /// (Kho NPL; bản Lite: Kho thành phẩm). Có đơn / khách thì thêm khung thông tin (khách hàng, mã hàng, đơn, ngày đặt, hạn giao) và bỏ dòng lọc trùng.
    /// </summary>
    public static ReportTable Form(ReportTable t, long? orderId = null, long? customerId = null, string? dept = null)
    {
        var info = t.Info ?? FinishedGoodsService.ReportInfo(App.X.C, customerId, orderId);
        var labels = info?.Select(i => i.Label + ":").ToList() ?? new();
        return t with
        {
            Dept = t.Dept ?? dept ?? (Edition.IsLite ? FinishedGoodsService.ReportDept : "Kho NPL"),
            Signers = t.Signers ?? Signatures.Report, Info = info,
            Filters = t.Filters.Where(f => !labels.Any(l => f.StartsWith(l))).ToList()
        };
    }

    /// <summary>Khung thông tin đầu báo cáo trên màn hình (giống file xuất).</summary>
    public static Control? InfoLine(ReportTable t) => t.Info is not { Count: > 0 } info ? null
        : new TextBlock { Text = string.Join("   ·   ", info.Select(x => $"{x.Label}: {x.Value}")), TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold, Foreground = Navy };

    /// <summary>Bảng báo cáo: lọc kiểu Excel, dòng tổng các cột số theo dòng đang lọc, xuất Excel đúng các dòng đang lọc (giữ kiểu số).</summary>
    public static Control Table(ReportTable t, Action<object?[]?>? onSelect = null, double maxHeight = 460)
    {
        var numeric = new HashSet<int>();
        for (var i = 0; i < t.Headers.Count; i++) if (t.Rows.Count > 0 && t.Rows.All(r => r[i] is decimal or int or long or null) && t.Rows.Any(r => r[i] is decimal or int or long)) numeric.Add(i);   // số đếm (int) cũng là cột số: căn phải, lọc khoảng
        return Table(t.Headers, t.Rows.Select(r => new GridRow(r.Select(Cell).ToArray(), r)), numeric, maxHeight,
            onSelect is null ? null : o => onSelect(o as object?[]), key: "r|" + t.Title + "|" + string.Join("|", t.Headers),
            export: vis => { var ft = t; return ft with { Filters = ft.Filters.Concat(vis.Count == t.Rows.Count ? Array.Empty<string>() : new[] { $"Đang lọc: {vis.Count}/{t.Rows.Count} dòng" }).ToList(),
                Rows = vis.Select(r => (object?[])r.Tag!).ToList() }; },
            totals: true, alwaysToolbar: true, pdf: true);
    }

    /// <param name="isSelected">Dòng được chọn sẵn (giữ lựa chọn khi màn hình vẽ lại).</param>
    public static Control List<T>(IEnumerable<T> items, (string header, Func<T, string> get, bool num)[] cols, Action<T?>? onSelect = null, double maxHeight = 420, Func<T, bool>? isSelected = null, string? key = null, bool alwaysToolbar = false)
    {
        var list = items.ToList();
        return Table(cols.Select(c => c.header).ToList(), list.Select(i => new GridRow(cols.Select(c => c.get(i)).ToArray(), i)),
            cols.Select((c, i) => (c, i)).Where(x => x.c.num).Select(x => x.i).ToHashSet(), maxHeight,
            onSelect is null ? null : o => onSelect(o is T t ? t : default), isSelected is null ? null : o => o is T t && isSelected(t), key, alwaysToolbar: alwaysToolbar);
    }

    /// <summary>Danh sách có ô tìm nhanh luôn hiện + lọc kiểu Excel từng cột (giữ trạng thái khi màn hình vẽ lại).</summary>
    public static Control SearchList<T>(string key, IEnumerable<T> items, (string header, Func<T, string> get, bool num)[] cols, Action<T?>? onSelect = null, double maxHeight = 420, Func<T, bool>? isSelected = null) =>
        List(items, cols, onSelect, maxHeight, isSelected, "s|" + key, alwaysToolbar: true);

    // ---------- Thông báo / xử lý lỗi ----------
    public static void Try(Action a, string? success = null)
    {
        try { a(); if (success is not null) App.Main.Status(success, "ok"); }
        catch (Exception ex) { ShowError(ex); }
    }

    public static async Task TryAsync(Func<Task> a)
    {
        try { await a(); }
        catch (Exception ex) { ShowError(ex); }
    }

    public static void ShowError(Exception ex, bool log = true)
    {
        var msg = ex switch
        {
            BusinessException b => b.Message,
            SqliteException { SqliteErrorCode: 19 } s when s.Message.Contains("UNIQUE") => "Mã hoặc số phiếu đã tồn tại.",
            SqliteException { SqliteErrorCode: 5 or 6 } => "Dữ liệu đang bận, vui lòng thử lại.",
            _ => "Lỗi không mong muốn: " + ex.Message
        };
        if (log && ex is not BusinessException) Log.Error("UI", ex);
        App.Main.Status(msg.Split('\n')[0] + (msg.Contains('\n') ? " …" : ""), "bad");
        _ = Dialog.Info("Không thực hiện được", msg);   // lỗi chặn luôn hiện hộp thoại, không chỉ ở thanh trạng thái
    }

    // ---------- Tệp ----------
    static string? _nextPath;
    /// <summary>Kiểm thử tự động: đường dẫn trả về cho lần chọn tệp kế tiếp (một lần). Chỉ có hiệu lực khi QLNPL_UITEST=1.</summary>
    public static string? NextPath { get => _nextPath; set => _nextPath = Environment.GetEnvironmentVariable("QLNPL_UITEST") == "1" ? value : null; }
    static string? TakeNext() { var p = _nextPath; _nextPath = null; return p; }

    public static async Task<string?> SavePath(string title, string suggested, string ext, string typeName)
    {
        if (TakeNext() is string tp) return tp;
        var f = await App.Main.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title, SuggestedFileName = suggested, DefaultExtension = ext,
            FileTypeChoices = new[] { new FilePickerFileType(typeName) { Patterns = new[] { "*." + ext } } }
        });
        return f?.TryGetLocalPath();
    }

    public static async Task<string?> FolderPath(string title)
    {
        var fs = await App.Main.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
        return fs.Count > 0 ? fs[0].TryGetLocalPath() : null;
    }

    public static async Task<string?> OpenPath(string title, string ext, string typeName)
    {
        if (TakeNext() is string tp) return tp;
        var fs = await App.Main.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title, AllowMultiple = false, FileTypeFilter = new[] { new FilePickerFileType(typeName) { Patterns = new[] { "*." + ext } } }
        });
        return fs.Count > 0 ? fs[0].TryGetLocalPath() : null;
    }

    // ---------- Thư mục lưu tài liệu: tự xếp theo khách hàng › mã hàng › đơn hàng › loại tài liệu ----------
    public const string KPhieuNhapNpl = "Phiếu nhập NPL", KPhieuXuatNpl = "Phiếu xuất NPL", KPhieuTraNpl = "Phiếu trả - điều chỉnh NPL",
        KPhieuNhapTp = "Phiếu nhập thành phẩm", KPhieuXuatTp = "Phiếu xuất thành phẩm", KPacking = "Packing list", KChecklist = "Checklist đóng gói",
        KBaoCao = "Báo cáo", KKiemKe = "Kiểm kê", KMauExcel = "Mẫu Excel", KGoi = "Gói cấu hình";

    /// <summary>Thư mục gốc lưu tài liệu: chọn lần đầu mở phần mềm (Hệ thống › Thông tin đơn vị); chưa chọn thì Tài liệu\GarmentStock.</summary>
    public static string ExportRoot => App.X.Company.ExportRoot is { Length: > 0 } r ? r
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "GarmentStock");

    static string Safe(string s)
    {
        var bad = Path.GetInvalidFileNameChars().Concat(new[] { '/', '\\', ':', '*', '?', '"', '<', '>', '|' }).ToHashSet();
        var t = new string(s.Select(ch => bad.Contains(ch) ? '-' : ch).ToArray()).Trim().TrimEnd('.');
        return t.Length == 0 ? "_" : t.Length > 80 ? t[..80].Trim() : t;
    }

    /// <summary>
    /// Đường dẫn lưu một tài liệu: gốc / [khách hàng] / [mã hàng] / [đơn hàng] / loại tài liệu / tên tệp. Tự tạo thư mục; trùng tên thì thêm (2), (3)…
    /// </summary>
    public static string DocPath(string kind, long? orderId, string? customerCode, string fileName, string ext)
    {
        var parts = new List<string> { ExportRoot };
        var o = orderId is long oid ? App.X.Q.Orders().FirstOrDefault(x => x.Id == oid) : null;
        var code = o?.CustomerCode ?? customerCode;
        if (code is { Length: > 0 })
        {
            var k = App.X.Q.Customers().FirstOrDefault(c => c.Code == code);
            parts.Add(Safe(k is null ? code : $"{k.Code} - {k.Name}"));
        }
        if (o is not null) { parts.Add(Safe(o.ProductCode)); parts.Add(Safe(o.No)); }
        parts.Add(kind);
        var dir = Path.Combine(parts.ToArray());
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, Safe(fileName) + "." + ext);
        for (var i = 2; File.Exists(path); i++) path = Path.Combine(dir, $"{Safe(fileName)} ({i}).{ext}");
        return path;
    }

    /// <summary>Lưu tài liệu vào thư mục tự xếp (không hỏi nơi lưu); kiểm thử tự động dùng đường dẫn đặt sẵn.</summary>
    public static Task<string> SaveDoc(string kind, long? orderId, string? customerCode, string fileName, string ext) =>
        Task.FromResult(TakeNext() ?? DocPath(kind, orderId, customerCode, fileName, ext));

    /// <summary>Tên tạm của bảng danh sách; khi xuất thay bằng tiêu đề khung chứa bảng (hoặc tên màn hình).</summary>
    public const string ListTitle = "Danh sách";

    /// <summary>Bộ phận in trên báo cáo theo phân hệ đang mở: Kho NPL, Kho thành phẩm, Kế hoạch (đơn hàng, danh mục), Quản trị hệ thống.</summary>
    public static string DeptOf(string? feature) => Edition.IsLite ? QuanLyNPL.Data.FinishedGoodsService.ReportDept : feature switch
    {
        QuanLyNPL.Data.Features.Npl => "Kho NPL", QuanLyNPL.Data.Features.Tp => QuanLyNPL.Data.FinishedGoodsService.ReportDept,
        QuanLyNPL.Data.Features.Core => "Kế hoạch", _ => "Quản trị hệ thống"
    };

    /// <summary>Thông tin đơn vị in trên báo cáo (kèm người vận hành).</summary>
    public static ReportOrg Org => new(App.X.Company.Name, App.X.Company.Address, App.X.Company.Phone, App.X.Company.Operator);

    /// <summary>Mọi bảng xuất Excel / PDF theo cùng một mẫu: thông tin đơn vị, bộ phận, ngày lập, tên báo cáo, STT, dòng Cộng, chữ ký.</summary>
    public static async Task Export(ReportTable t, bool pdf)
    {
        t = Form(t, dept: DeptOf(App.Main.CurrentScreen?.Feature));
        var name = System.Text.RegularExpressions.Regex.Replace($"{new string(t.Title.Where(ch => char.IsLetterOrDigit(ch) || ch is ' ' or '-').ToArray()).Trim()} {DateTime.Now:yyyy-MM-dd}", @"\s+", " ");
        var kind = t.Title.StartsWith("Phiếu kiểm kê") ? KKiemKe : t.Title.StartsWith("Checklist đóng gói") ? KChecklist : KBaoCao;
        var cust = t.CustomerId is long cid ? App.X.Q.Customers().FirstOrDefault(c => c.Id == cid)?.Code : null;
        var path = await SaveDoc(kind, t.OrderId, cust, name, pdf ? "pdf" : "xlsx");
        using (var fs = File.Create(path)) ReportExporter.Write(t, fs, Org, pdf);
        App.Main.StatusFile((pdf ? "Đã xuất PDF: " : "Đã xuất Excel: ") + path, path);
    }
}

/// <summary>Hộp thoại xác nhận / thông báo (modal).</summary>
public static class Dialog
{
    /// <summary>
    /// Chỉ dùng cho kiểm thử tự động: trả lời sẵn thay vì hiện hộp thoại (bỏ qua cả PIN quản lý).
    /// Chỉ có hiệu lực khi công cụ kiểm thử đặt biến môi trường QLNPL_UITEST=1; bản chạy thật không có biến này nên không bật được.
    /// </summary>
    public static bool? AutoAnswer
    {
        get => _auto;
        set => _auto = Environment.GetEnvironmentVariable("QLNPL_UITEST") == "1" ? value : null;
    }
    static bool? _auto;
    public static string? LastMessage { get; internal set; }

    /// <summary>Nút xóa: hỏi xác nhận (nút đỏ), xóa, báo kết quả; lỗi (đang được dùng) hiện rõ lý do.</summary>
    public static Button DeleteBtn(string text, Func<string?> what, Action delete, Action after) =>
        Ui.BtnAsync(text, async () =>
        {
            var w = what() ?? throw new BusinessException("Chọn một dòng trong danh sách trước.");
            if (!await Dialog.Confirm("Xóa", $"Xóa hẳn {w}?\nChỉ xóa được khi chưa phát sinh dữ liệu (phiếu, đơn hàng, BOM…). Không hoàn tác được (có sao lưu tự động hằng ngày).", "Xóa", danger: true)) return;
            delete(); after();
            App.Main.Status($"Đã xóa {w}.", "ok");
        }, danger: true);

    /// <summary>Xóa dữ liệu đã phát sinh: hỏi lý do + PIN quản lý, tự sao lưu trước rồi mới xóa. Trả về false nếu người dùng bỏ.</summary>
    public static async Task<bool> GuardedDelete(string title, string message, Action<string> delete)
    {
        var reason = await ReasonAndPin(title, message + "\n\nPhần mềm sẽ tự sao lưu dữ liệu trước khi xóa (thư mục backups).");
        if (reason is null) return false;
        Directory.CreateDirectory(App.X.BackupDir);
        App.X.Backup.Backup(Path.Combine(App.X.BackupDir, $"TruocXoa_{DateTime.Now:yyyy-MM-dd_HHmmss}.db"));
        delete(reason);
        return true;
    }

    public static async Task<bool> Confirm(string title, string message, string ok = "Đồng ý", bool danger = false)
    {
        LastMessage = message;
        if (AutoAnswer is bool auto) return auto;
        var result = false;
        var w = Make(title, message);
        var okBtn = Ui.Btn(ok, () => { result = true; w.Close(); }, primary: !danger, danger: danger);
        var cancel = Ui.Btn("Hủy", () => w.Close());
        ((StackPanel)w.Content!).Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { cancel, okBtn } });
        await w.ShowDialog(App.Main);
        return result;
    }

    /// <summary>Hỏi chọn một trong các phương án (nút xếp dọc theo thứ tự). Trả chỉ số phương án, null nếu Hủy. Bộ kiểm thử tự trả lời: phương án đầu.</summary>
    public static async Task<int?> Choose(string title, string message, params string[] options)
    {
        LastMessage = message;
        if (AutoAnswer is bool auto) return auto ? 0 : null;
        int? result = null;
        var w = Make(title, message);
        var panel = (StackPanel)w.Content!;
        for (var i = 0; i < options.Length; i++)
        {
            var k = i;
            var b = Ui.Btn(options[i], () => { result = k; w.Close(); }, primary: i == 0); b.HorizontalAlignment = HorizontalAlignment.Stretch;
            panel.Children.Add(b);
        }
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { Ui.Btn("Hủy", () => w.Close()) } });
        await w.ShowDialog(App.Main);
        return result;
    }

    public static async Task Info(string title, string message)
    {
        LastMessage = message;
        if (AutoAnswer is not null) return;
        var w = Make(title, message);
        ((StackPanel)w.Content!).Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { Ui.Btn("Đóng", () => w.Close(), primary: true) } });
        await w.ShowDialog(App.Main);
    }

    /// <summary>Duyệt ngoại lệ: nhập lý do + PIN quản lý. Trả lý do nếu PIN đúng, null nếu hủy.</summary>
    public static async Task<string?> ReasonAndPin(string title, string message)
    {
        LastMessage = message;
        if (AutoAnswer is not null) return AutoAnswer == true ? "Kiểm thử tự động" : null;
        string? result = null;
        var w = Make(title, message);
        var reason = new TextBox { Watermark = "Lý do (bắt buộc)", AcceptsReturn = false };
        var pin = new TextBox { Watermark = "PIN quản lý", PasswordChar = '•', Width = 160, HorizontalAlignment = HorizontalAlignment.Left };
        var err = new TextBlock { Foreground = Ui.Bad };
        var ok = Ui.Btn("Đồng ý", () =>
        {
            if (string.IsNullOrWhiteSpace(reason.Text)) { err.Text = "Chưa nhập lý do."; return; }
            try { if (!App.X.Pin.VerifyManager(pin.Text ?? "")) { err.Text = App.X.Pin.BlockedSeconds > 0 ? $"Nhập sai nhiều lần. Tạm khóa {App.X.Pin.BlockedSeconds} giây." : "PIN quản lý không đúng."; pin.Text = ""; return; } }
            catch (BusinessException ex) { err.Text = ex.Message; pin.Text = ""; return; }
            result = reason.Text!.Trim(); w.Close();
        }, primary: true);
        var panel = (StackPanel)w.Content!;
        panel.Children.Add(reason); panel.Children.Add(pin); panel.Children.Add(err);
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { Ui.Btn("Hủy", () => w.Close()), ok } });
        await w.ShowDialog(App.Main);
        return result;
    }

    /// <summary>Cấp thêm ngoài định mức: chọn nhóm lý do (hỏng hóc, mất mát, lỗi NPL, khác – ghi rõ) + PIN quản lý. Trả lý do đã ghép, null nếu hủy.</summary>
    public static async Task<string?> ExtraIssueReason(string message)
    {
        LastMessage = message;
        if (AutoAnswer is not null) return AutoAnswer == true ? "Hỏng hóc: Kiểm thử tự động" : null;
        string? result = null;
        var w = Make(ExtraIssue.Label, message);
        var group = new ComboBox { ItemsSource = ExtraIssue.Reasons, SelectedIndex = 0, Width = 200, HorizontalAlignment = HorizontalAlignment.Left };
        var detail = new TextBox { Watermark = "Chi tiết (bắt buộc khi chọn \"Khác\")", AcceptsReturn = false };
        var pin = new TextBox { Watermark = "PIN quản lý", PasswordChar = '•', Width = 160, HorizontalAlignment = HorizontalAlignment.Left };
        var err = new TextBlock { Foreground = Ui.Bad };
        var ok = Ui.Btn("Đồng ý", () =>
        {
            string why;
            try { why = ExtraIssue.Reason(group.SelectedItem as string, detail.Text); } catch (BusinessException ex) { err.Text = ex.Message; return; }
            try { if (!App.X.Pin.VerifyManager(pin.Text ?? "")) { err.Text = App.X.Pin.BlockedSeconds > 0 ? $"Nhập sai nhiều lần. Tạm khóa {App.X.Pin.BlockedSeconds} giây." : "PIN quản lý không đúng."; pin.Text = ""; return; } }
            catch (BusinessException ex) { err.Text = ex.Message; pin.Text = ""; return; }
            result = why; w.Close();
        }, primary: true);
        var panel = (StackPanel)w.Content!;
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { new TextBlock { Text = "Lý do", VerticalAlignment = VerticalAlignment.Center, Foreground = Ui.Ink }, group } });
        panel.Children.Add(detail); panel.Children.Add(pin); panel.Children.Add(err);
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { Ui.Btn("Hủy", () => w.Close()), ok } });
        await w.ShowDialog(App.Main);
        return result;
    }

    static Window Make(string title, string message) { var w = MakeWindow(title, message); MainWindow.TrackIdle(w); return w; }

    static Window MakeWindow(string title, string message) => new()
    {
        Title = title, Width = 520, SizeToContent = SizeToContent.Height, MaxHeight = 640, CanResize = false,
        WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Ui.Surface, FontFamily = Ui.AppFont, FontSize = 13.5,
        Content = new StackPanel
        {
            Margin = new Thickness(24, 20, 24, 18), Spacing = 14,
            Children =
            {
                new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeight.Bold, Foreground = Ui.Navy },
                new ScrollViewer { MaxHeight = 440, Content = new SelectableTextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Foreground = Ui.Ink, LineHeight = 20 } }
            }
        }
    };
}

/// <summary>Trạng thái một dòng nhập liệu (giữ lại khi màn hình vẽ lại).</summary>
public sealed class LineState
{
    public string? Mat { get; set; }
    public string? Mat2 { get; set; }
    public string? Size { get; set; }
    public string Qty { get; set; } = "";
    public string Waste { get; set; } = "";
    /// <summary>Đơn vị nhập (null = đơn vị tồn) và hệ số quy đổi (vd. m/kg) khi nhập theo đơn vị phụ.</summary>
    public string? Unit { get; set; }
    public string Factor { get; set; } = "";
    /// <summary>Kiểm nhận phiếu nhập: số lượng theo chứng từ và ghi chú chênh lệch (lỗi / thiếu / thừa).</summary>
    public string DocQty { get; set; } = "";
    public string Note { get; set; } = "";
}

/// <summary>Bảng nhập dòng: NPL (+ NPL đích / size) + số lượng (+ hao hụt), thêm/xóa dòng.</summary>
public sealed class LinesEditor
{
    readonly List<LineState> _lines;
    readonly IList<Opt<string>> _mats;
    readonly IList<Opt<string>>? _mats2, _sizes;
    readonly bool _waste;
    readonly string _qtyLabel, _matLabel, _mat2Label;
    readonly StackPanel _rows = new() { Spacing = 4 };
    readonly Func<string, MaterialRow?>? _units;
    readonly bool _check;
    string _filter = "";

    public Control View { get; }
    /// <summary>Báo khi số lượng một dòng thay đổi (để cập nhật tổng, đếm dòng…).</summary>
    public Action? Changed { get; set; }

    /// <param name="units">Có giá trị: thêm cột đơn vị nhập + hệ số (nhập theo kg, quy ra đơn vị tồn).</param>
    public LinesEditor(List<LineState> lines, IList<Opt<string>> mats, string qtyLabel = "Số lượng", IList<Opt<string>>? sizes = null, bool waste = false,
        IList<Opt<string>>? mats2 = null, string matLabel = "Mã NPL", string mat2Label = "Mã NPL đích", Func<string, MaterialRow?>? units = null, bool check = false)
    {
        _lines = lines; _mats = mats; _mats2 = mats2; _sizes = sizes; _waste = waste; _qtyLabel = qtyLabel; _matLabel = matLabel; _mat2Label = mat2Label; _units = units; _check = check;
        if (_lines.Count == 0) _lines.Add(new LineState { Size = sizes is null ? null : "*" });
        Render();
        var filter = Ui.Input(240, "Lọc NPL theo mã / tên");
        filter.TextChanged += (_, _) => { _filter = (filter.Text ?? "").Trim(); Render(); };
        // Bảng dòng có cuộn ngang riêng khi màn hình hẹp (không đẩy cả màn hình rộng ra)
        var table = new StackPanel { Spacing = 4, Children = { Header(), _rows } };
        View = Ui.Col(_mats.Count > 8 || _lines.Count > 8 ? Ui.Row(filter, Ui.Hint("Lọc các dòng và danh sách chọn NPL theo mã / tên.")) : null, table,
            Ui.Row(Ui.Btn("+ Thêm dòng", () => { _lines.Add(new LineState { Size = _sizes is null ? null : "*" }); Render(); }), Ui.Hint("Enter ở ô số lượng dòng cuối: thêm dòng mới.")));
    }

    IList<Opt<string>> Filtered(string? selected) => _filter.Length == 0 ? _mats
        : _mats.Where(o => o.Value == selected || o.Text.Contains(_filter, StringComparison.CurrentCultureIgnoreCase)).ToList();

    Grid NewGrid()
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions(), Margin = new Thickness(0) };
        // Cột NPL co giãn theo bề rộng màn hình (tối thiểu 200, tối đa 360); các cột số cố định
        g.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star) { MinWidth = 200, MaxWidth = 360 });
        if (_mats2 is not null) g.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star) { MinWidth = 200, MaxWidth = 360 });
        if (_sizes is not null) g.ColumnDefinitions.Add(new ColumnDefinition(120, GridUnitType.Pixel));
        if (_check) g.ColumnDefinitions.Add(new ColumnDefinition(120, GridUnitType.Pixel));
        g.ColumnDefinitions.Add(new ColumnDefinition(120, GridUnitType.Pixel));
        if (_waste) g.ColumnDefinitions.Add(new ColumnDefinition(110, GridUnitType.Pixel));
        if (_units is not null) { g.ColumnDefinitions.Add(new ColumnDefinition(100, GridUnitType.Pixel)); g.ColumnDefinitions.Add(new ColumnDefinition(110, GridUnitType.Pixel)); g.ColumnDefinitions.Add(new ColumnDefinition(120, GridUnitType.Pixel)); }
        if (_check) g.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star) { MinWidth = 160, MaxWidth = 300 });
        g.ColumnDefinitions.Add(new ColumnDefinition(60, GridUnitType.Pixel));
        return g;
    }

    Control Header()
    {
        var g = NewGrid(); var col = 0;
        void H(string t) { var tb = new TextBlock { Text = t, Foreground = Ui.Muted, FontSize = 12, FontWeight = FontWeight.SemiBold }; Grid.SetColumn(tb, col++); g.Children.Add(tb); }
        H(_matLabel); if (_mats2 is not null) H(_mat2Label); if (_sizes is not null) H("Size"); if (_check) H("SL chứng từ"); H(_qtyLabel); if (_waste) H("Hao hụt %");
        if (_units is not null) { H("Đơn vị nhập"); H("Hệ số quy đổi"); H("Quy ra tồn"); }
        if (_check) H("Ghi chú kiểm nhận (thiếu / thừa / lỗi)");
        return g;
    }

    void Render()
    {
        _rows.Children.Clear();
        foreach (var l in _lines.ToList())
        {
            // Ô lọc: ẩn dòng đã chọn NPL không khớp mã/tên (dòng trống luôn hiện)
            if (_filter.Length > 0 && l.Mat is not null && !(_mats.FirstOrDefault(o => o.Value == l.Mat)?.Text ?? l.Mat).Contains(_filter, StringComparison.CurrentCultureIgnoreCase)) continue;
            var g = NewGrid(); var col = 0;
            void Add(Control c) { c.Margin = new Thickness(0, 0, 8, 0); Grid.SetColumn(c, col++); g.Children.Add(c); }
            var m = Ui.Combo(Filtered(l.Mat), l.Mat, double.NaN, v => { l.Mat = v; l.Unit = null; l.Factor = ""; if (_units is not null) Render(); });
            m.HorizontalAlignment = HorizontalAlignment.Stretch; m.Classes.Add("line-mat"); Add(m);
            if (_mats2 is not null) { var m2 = Ui.Combo(_mats2, l.Mat2, double.NaN, v => l.Mat2 = v); m2.HorizontalAlignment = HorizontalAlignment.Stretch; m2.Classes.Add("line-mat2"); Add(m2); }
            if (_sizes is not null) Add(Ui.Combo(_sizes, l.Size, 110, v => l.Size = v));
            TextBox? dq = null;
            if (_check) { dq = Ui.Input(110, "0", l.DocQty); dq.HorizontalContentAlignment = HorizontalAlignment.Right; dq.Classes.Add("line-docqty"); Add(dq); }
            var q = Ui.Input(110, "0", l.Qty); q.HorizontalContentAlignment = HorizontalAlignment.Right; Add(q);
            if (dq is not null)   // gõ SL chứng từ: thực nhập để trống / đang bằng chứng từ cũ thì điền theo (chỉ sửa dòng chênh lệch)
                dq.TextChanged += (_, _) => { var old = l.DocQty; l.DocQty = dq.Text ?? ""; if (string.IsNullOrWhiteSpace(q.Text) || q.Text == old) q.Text = l.DocQty; };
            q.Classes.Add("line-qty");
            Paste.Hook(q, text =>
            {
                var (n, unknown) = ApplyPaste(_lines, l, text, _mats);
                Render(); Changed?.Invoke();
                App.Main?.Status($"Đã dán {n} dòng từ Excel." + (unknown.Count > 0 ? $" Không thấy NPL: {string.Join(", ", unknown.Take(8))}" : ""), unknown.Count > 0 ? "warn" : "ok");
                return true;
            });
            q.KeyDown += (_, e) =>
            {   // Enter ở dòng cuối: thêm dòng mới
                if (e.Key != Avalonia.Input.Key.Enter || _lines.LastOrDefault() != l) return;
                e.Handled = true; _lines.Add(new LineState { Size = _sizes is null ? null : "*" }); Render();
            };
            if (_waste) { var w = Ui.Input(100, "0", l.Waste); w.TextChanged += (_, _) => l.Waste = w.Text ?? ""; w.HorizontalContentAlignment = HorizontalAlignment.Right; Add(w); }
            TextBlock? conv = null;
            void Conv()
            {
                if (conv is null) return;
                var mr = l.Mat is null ? null : _units!(l.Mat);
                if (mr?.AltUnit is null || l.Unit is null) { conv.Text = ""; return; }
                try { conv.Text = $"= {Ui.N(Math.Round(Ui.Dec(l.Qty, "số lượng") * Ui.Dec(l.Factor, "hệ số"), 2, MidpointRounding.AwayFromZero))} {mr.Unit}"; }
                catch (BusinessException) { conv.Text = "(nhập số lượng, hệ số)"; }
            }
            q.TextChanged += (_, _) => { l.Qty = q.Text ?? ""; Conv(); Changed?.Invoke(); };
            if (_units is not null)
            {
                var mr = l.Mat is null ? null : _units(l.Mat);
                var opts = mr is null ? new List<Opt<string?>>() : new List<Opt<string?>> { new(mr.Unit, null) };
                if (mr?.AltUnit is not null) opts.Add(new(mr.AltUnit, mr.AltUnit));
                var f = Ui.Input(100, mr?.AltFactor is decimal df ? Ui.N(df) : "hệ số", l.Factor); f.HorizontalContentAlignment = HorizontalAlignment.Right;
                f.IsEnabled = l.Unit is not null;
                f.TextChanged += (_, _) => { l.Factor = f.Text ?? ""; Conv(); };
                var u = Ui.Combo(opts, l.Unit, 90, v =>
                {
                    l.Unit = v; f.IsEnabled = v is not null;
                    if (v is not null && string.IsNullOrWhiteSpace(l.Factor) && mr?.AltFactor is decimal d0) { l.Factor = Ui.N(d0); f.Text = l.Factor; }
                    Conv();
                });
                u.IsEnabled = mr?.AltUnit is not null;
                Add(u); Add(f);
                conv = Ui.Text("", Ui.Muted); Add(conv); Conv();
            }
            if (_check) { var nt = Ui.Input(double.NaN, "", l.Note); nt.HorizontalAlignment = HorizontalAlignment.Stretch; nt.Classes.Add("line-note"); nt.TextChanged += (_, _) => l.Note = nt.Text ?? ""; Add(nt); }
            Add(Ui.Btn("✕", () => { _lines.Remove(l); Render(); }, danger: true));
            _rows.Children.Add(g);
        }
    }

    /// <summary>
    /// Dán từ Excel vào bảng dòng: (1) 2 cột "mã NPL | số lượng" → điền số lượng đúng dòng NPL (thêm dòng nếu chưa có;
    /// mã ngắn tự khớp mã có tiền tố khách hàng); (2) một cột số → điền lần lượt từ dòng đang đứng xuống dưới.
    /// Trả về số dòng đã điền và các mã không tìm thấy.
    /// </summary>
    public static (int filled, List<string> unknown) ApplyPaste(List<LineState> lines, LineState at, string text, IList<Opt<string>> mats)
    {
        var rows = Paste.Parse(text); var unknown = new List<string>(); var n = 0;
        if (rows.Count == 0) return (0, unknown);
        bool IsNum(string s) => s.Trim().Length == 0 || QuanLyNPL.Data.Num.TryDec(s, out _);
        if (rows.All(r => r.Length >= 2) && rows.Any(r => !IsNum(r[0])))
        {
            foreach (var r in rows)
            {
                var code = r[0].Trim(); if (code.Length == 0) continue;
                var m = mats.FirstOrDefault(o => string.Equals(o.Value, code, StringComparison.OrdinalIgnoreCase))
                        ?? mats.FirstOrDefault(o => o.Value.EndsWith("-" + code, StringComparison.OrdinalIgnoreCase));
                if (m is null) { if (!code.StartsWith("Mã", StringComparison.OrdinalIgnoreCase)) unknown.Add(code); continue; }   // bỏ dòng tiêu đề
                var line = lines.FirstOrDefault(x => x.Mat == m.Value);
                if (line is null) { line = lines.FirstOrDefault(x => string.IsNullOrEmpty(x.Mat)) ?? new LineState(); if (!lines.Contains(line)) lines.Add(line); line.Mat = m.Value; }
                line.Qty = r[1].Trim(); line.Unit = null; line.Factor = ""; n++;
            }
            return (n, unknown);
        }
        var idx = Math.Max(0, lines.IndexOf(at));
        foreach (var r in rows)
        {
            if (idx >= lines.Count) break;
            lines[idx].Qty = r[0].Trim(); idx++; n++;
        }
        return (n, unknown);
    }

    /// <summary>Đọc dòng kèm đơn vị nhập: số lượng theo đơn vị đã chọn; unit/factor null khi nhập theo đơn vị tồn.</summary>
    public static List<(string mat, decimal qty, string? unit, decimal? factor)> ReadUnits(IEnumerable<LineState> lines) =>
        lines.Where(l => !string.IsNullOrEmpty(l.Mat)).Select((l, i) => (l.Mat!, Ui.Dec(l.Qty, $"số lượng dòng {i + 1}"), l.Unit,
            l.Unit is null ? (decimal?)null : Ui.Dec(l.Factor, $"hệ số quy đổi dòng {i + 1}"))).ToList();

    /// <summary>Đọc các dòng đã chọn NPL; dòng trống bị bỏ qua.</summary>
    public static List<(string mat, decimal qty)> Read(IEnumerable<LineState> lines, string qtyField = "số lượng") =>
        lines.Where(l => !string.IsNullOrEmpty(l.Mat)).Select((l, i) => (l.Mat!, Ui.Dec(l.Qty, $"{qtyField} dòng {i + 1}"))).ToList();
}
