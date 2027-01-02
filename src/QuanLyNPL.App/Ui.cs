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
    public static string N(decimal d) => AuditLog.N(d);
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
        return card;
    }

    /// <summary>
    /// Khung phiếu nghiệp vụ: đầu khung (tên phiếu + nhãn trạng thái), các khu nội dung, thanh thao tác ở đáy khung
    /// (tóm tắt bên trái – nút bên phải, nút chính ngoài cùng bên phải). Vẫn là một "card" (phím tắt theo khung).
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
        if (KeyHint(ordered) is { } keys) summary = summary is null ? keys : new StackPanel { Spacing = 3, Children = { summary, keys } };
        if (summary is not null) { summary.VerticalAlignment = VerticalAlignment.Center; summary.HorizontalAlignment = HorizontalAlignment.Left; summary.Margin = new Thickness(0, 0, 16, 0); dock.Children.Add(summary); }
        var bar = new Border
        {
            Background = Surface2, BorderBrush = Line, BorderThickness = new Thickness(0, 1, 0, 0), CornerRadius = new CornerRadius(0, 0, 12, 12),
            Margin = new Thickness(-22, 14, -22, -18), Padding = new Thickness(22, 10), Child = dock
        };
        bar.Classes.Add("action-bar");
        return bar;
    }

    /// <summary>Dòng nhắc phím tắt của thanh thao tác, lấy từ chính các nút trên thanh (nút nào phím nào bấm đúng nút đó).</summary>
    static TextBlock? KeyHint(List<Control> bar)
    {
        var bs = bar.OfType<Button>().Where(b => b.Content is string).Select(b => (b, t: (string)b.Content!)).ToList();
        var parts = new List<string>();
        void Add(string key, string? t) { if (t is not null) parts.Add($"{key} {t.TrimEnd('…')}"); }
        Add("Ctrl+D", bs.FirstOrDefault(x => MainWindow.IsFill(x.t)).t);
        Add("Ctrl+S", bs.FirstOrDefault(x => x.t.StartsWith("Lưu") && !x.b.Classes.Contains("no-shortcut")).t);
        var main = bs.FirstOrDefault(x => x.t.StartsWith("Xác nhận")).t ?? bs.FirstOrDefault(x => x.b.Classes.Contains("primary")).t;
        if (main is not null && !main.StartsWith("Lưu")) Add("Ctrl+Enter", main);
        if (parts.Count == 0) return null;
        var h = new TextBlock { Text = "Phím tắt:  Enter ô kế tiếp  ·  " + string.Join("  ·  ", parts), FontSize = 11.5, Foreground = Muted, TextWrapping = TextWrapping.Wrap };
        h.Classes.Add("key-hint");
        return h;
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
        KeyNav.TypeToFind(cb);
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
