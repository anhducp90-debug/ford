using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace QuanLyNPL.App;

/// <summary>
/// Khung màn nhập liệu (mục 86): đầu phiếu gọn một hàng ghim trên, bảng số cuộn ở giữa, thanh tổng kết + nút ghim ở đáy.
/// Cả khung là một "card": Enter, Ctrl+Enter, Ctrl+S tính trong khung này; khung Ui.Card lồng bên trong là khung riêng.
/// </summary>
public sealed class WorkPage : Border
{
    protected override Type StyleKeyOverride => typeof(Border);
    public ScrollViewer Scroll { get; }
    readonly StackPanel _top = new() { Spacing = 8 };

    /// <param name="help">Giải thích đầy đủ của màn (rê chuột vào dấu ? cạnh tên màn).</param>
    /// <param name="right">Góc phải hàng tên màn: nút liên kết, phiếu nháp khác…</param>
    public WorkPage(string title, string? sub, string? chip, string chipKind, string help, Control? right, Control? fields, Control? actions, params Control?[] body)
    {
        Classes.Add("card"); Classes.Add("work"); Background = Brushes.Transparent;
        var name = new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeight.Bold, Foreground = Ui.Navy, VerticalAlignment = VerticalAlignment.Center };
        name.Classes.Add("card-title");
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center, Children = { name } };
        if (sub is not null) row.Children.Add(new TextBlock { Text = sub, FontSize = 14, Foreground = Ui.Ink, VerticalAlignment = VerticalAlignment.Center });
        if (chip is not null) row.Children.Add(Ui.Chip(chip, chipKind));
        if (help.Length > 0)
        {
            var q = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(10), BorderBrush = Ui.LineStrong, BorderThickness = new Thickness(1), Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center,
                Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Help), Child = new TextBlock { Text = "?", FontSize = 12, Foreground = Ui.Muted, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            ToolTip.SetTip(q, new TextBlock { Text = help, MaxWidth = 520, TextWrapping = TextWrapping.Wrap }); row.Children.Add(q);
        }
        var titleRow = new DockPanel { MinHeight = 32 };
        if (right is not null) { DockPanel.SetDock(right, Dock.Right); right.VerticalAlignment = VerticalAlignment.Center; titleRow.Children.Add(right); }
        titleRow.Children.Add(row);
        var head = new StackPanel { Spacing = 4, Children = { titleRow } };
        if (fields is WrapPanel fw) fw.Margin = default;
        if (fields is not null) head.Children.Add(fields);
        var headBox = new Border { Background = Ui.Surface, BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(20, 6, 20, 4), Child = head };

        var col = new StackPanel { Spacing = 12, Margin = new Thickness(20, 12, 20, 16), MaxWidth = 1500 };
        col.Children.Add(_top); _top.IsVisible = false;
        foreach (var b in body) if (b is not null) { if (b.Classes.Contains("card")) b.Margin = default; col.Children.Add(Ui.Detach(b)); }
        Scroll = new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = new Panel { Children = { col } } };

        var dock = new DockPanel();
        DockPanel.SetDock(headBox, Dock.Top); dock.Children.Add(headBox);
        if (actions is not null)
        {
            if (actions is Border bar) { bar.Margin = default; bar.CornerRadius = default; bar.Background = Ui.Surface; bar.BorderBrush = Ui.LineStrong; bar.Padding = new Thickness(20, 7); }
            DockPanel.SetDock(actions, Dock.Bottom); dock.Children.Add(actions);
        }
        dock.Children.Add(Scroll);
        Child = dock;
    }

    /// <summary>Thông báo trên đầu vùng làm việc (khóa tính năng…).</summary>
    public void Notice(Control c) { _top.Children.Add(c); _top.IsVisible = true; }

    /// <summary>Khung nội dung trong màn (không phải "card" riêng – phím tắt vẫn tính theo cả phiếu).</summary>
    public static Border Panel(string? title, Control? tools, params Control?[] items)
    {
        var col = Ui.Col(items);
        if (title is not null || tools is not null)
        {
            var h = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
            if (title is not null) { var t = Ui.H3(title); t.Margin = new Thickness(0, 0, 14, 0); t.VerticalAlignment = VerticalAlignment.Center; t.Classes.Add("card-title"); DockPanel.SetDock(t, Dock.Left); h.Children.Add(t); }
            if (tools is WrapPanel wp) { wp.Margin = default; foreach (var c in wp.Children) c.Margin = new Thickness(10, 2, 0, 2); }   // ngang hàng với tên khung
            if (tools is not null) { tools.HorizontalAlignment = HorizontalAlignment.Right; tools.VerticalAlignment = VerticalAlignment.Center; h.Children.Add(tools); }
            col.Children.Insert(0, h);
        }
        return new Border { Background = Ui.Surface, BorderBrush = Ui.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 8, 14, 10), Child = col };
    }

    /// <summary>Tiêu đề cột đứng yên trên đầu khi cuộn qua bảng dài – luôn biết cột nào là số gì.</summary>
    public static Control Sticky(Control head, Control rows)
    {
        var h = new Border { Background = Ui.Surface2, BorderBrush = Ui.LineStrong, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 5), Child = head, ZIndex = 5 };
        h.Classes.Add("sticky-head");
        var p = new StackPanel { Children = { h, rows } };
        ScrollViewer? sv = null;
        void Move(object? s, EventArgs e)
        {
            if (sv is null || p.TranslatePoint(default, sv) is not { } at) return;
            var y = Math.Clamp(-at.Y, 0, Math.Max(0, p.Bounds.Height - h.Bounds.Height));
            h.RenderTransform = y <= 0 ? null : new TranslateTransform(0, y);
        }
        p.AttachedToVisualTree += (_, _) => { sv = p.FindAncestorOfType<ScrollViewer>(); if (sv is not null) sv.ScrollChanged += Move; };
        p.DetachedFromVisualTree += (_, _) => { if (sv is not null) sv.ScrollChanged -= Move; sv = null; };
        return p;
    }

    public enum Tone { None, Warn, Muted }

    /// <summary>Bảng xem gọn (không lọc, không xuất): dòng cần chú ý có nền màu, số căn phải.</summary>
    public static Control Table((string head, bool num)[] cols, IEnumerable<(Tone tone, (string text, IBrush? fg, bool bold)[] cells)> rows)
    {
        var g = new Grid();
        for (var i = 0; i < cols.Length; i++) g.ColumnDefinitions.Add(new ColumnDefinition(i == 1 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto));
        void Put(Control c, int r, int col, int span = 1) { Grid.SetRow(c, r); Grid.SetColumn(c, col); Grid.SetColumnSpan(c, span); g.Children.Add(c); }
        TextBlock T(string t, bool num, IBrush fg, bool bold, bool wrap) => new() { Text = t, Foreground = fg, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, Margin = new Thickness(6, 6, 8, 6), VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, HorizontalAlignment = num ? HorizontalAlignment.Right : HorizontalAlignment.Left };
        var r = 0;
        g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        Put(new Border { Background = Ui.Surface2, BorderBrush = Ui.LineStrong, BorderThickness = new Thickness(0, 0, 0, 1) }, 0, 0, cols.Length);
        for (var i = 0; i < cols.Length; i++) { var h = T(cols[i].head, cols[i].num, Ui.Muted, true, false); h.FontSize = 12; Put(h, 0, i); }
        foreach (var (tone, cells) in rows)
        {
            g.RowDefinitions.Add(new RowDefinition(GridLength.Auto)); r++;
            Put(new Border { Background = tone == Tone.Warn ? Ui.WarnSoft : Brushes.Transparent, BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 0, 0, 1) }, r, 0, cols.Length);
            for (var i = 0; i < cols.Length; i++) Put(T(cells[i].text, cols[i].num, cells[i].fg ?? Ui.Ink, cells[i].bold, i == 1), r, i);
        }
        return g;
    }
}

/// <summary>Hai khung cạnh nhau (trái vừa nội dung, phải lấy phần còn lại); không đủ chỗ thì tự xếp dọc – không tràn, không cuộn ngang.</summary>
public sealed class SplitPanel : Panel
{
    readonly Control _a, _b; readonly double _minRight, _gap; bool _side;
    public SplitPanel(Control left, Control right, double minRight = 560, double gap = 12) { _a = left; _b = right; _minRight = minRight; _gap = gap; Children.Add(left); Children.Add(right); }
    public bool SideBySide => _side;

    protected override Size MeasureOverride(Size avail)
    {
        _a.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var w = double.IsInfinity(avail.Width) ? 1200 : avail.Width;
        _side = _a.DesiredSize.Width + _gap + _minRight <= w;
        if (_side)
        {
            _b.Measure(new Size(w - _a.DesiredSize.Width - _gap, double.PositiveInfinity));
            return new Size(w, Math.Max(_a.DesiredSize.Height, _b.DesiredSize.Height));
        }
        _a.Measure(new Size(w, double.PositiveInfinity)); _b.Measure(new Size(w, double.PositiveInfinity));
        return new Size(w, _a.DesiredSize.Height + _gap + _b.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size s)
    {
        if (_side)
        {
            var l = _a.DesiredSize.Width;
            _a.Arrange(new Rect(0, 0, l, s.Height)); _b.Arrange(new Rect(l + _gap, 0, Math.Max(0, s.Width - l - _gap), s.Height));
        }
        else
        {
            _a.Arrange(new Rect(0, 0, s.Width, _a.DesiredSize.Height)); _b.Arrange(new Rect(0, _a.DesiredSize.Height + _gap, s.Width, _b.DesiredSize.Height));
        }
        return s;
    }
}
