using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using QuanLyNPL.Data;

namespace QuanLyNPL.App;

/// <summary>Một dòng của lưới chủng loại × size: mã, nhãn, số chiếc / bộ, ghi chú lỗi (vd. thiếu BOM).</summary>
public sealed record MatrixRow(string Code, string Label, decimal QtyPerSet = 1m, string? Missing = null);

/// <summary>
/// Lưới số lượng chủng loại × size (đơn vị chiếc) – dùng chung cho cấp phát, chi tiết đơn, tiến độ, phiếu:
/// dòng = chủng loại, cột = size, cột Tổng mỗi chủng loại, dòng "Tổng sản phẩm" mỗi size; dòng bộ tách riêng.
/// Ô nhập hiện "còn X"; gõ vượt thì ô đỏ "vượt +n" (khi lập phiếu hỏi lý do + PIN).
/// </summary>
public static class CellMatrix
{
    public static string Key(string variant, string size) => variant + "|" + size;

    static TextBlock Head(string t, bool right = true) => new()
    {
        Text = t, Foreground = Ui.Muted, FontWeight = FontWeight.SemiBold, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 2)
    };
    static TextBlock RowLabel(string t, IBrush? fg = null) => new()
    {
        Text = t, Foreground = fg ?? Ui.Navy, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0),
        TextWrapping = TextWrapping.NoWrap
    };
    static TextBlock Num(string t, bool bold = false, IBrush? fg = null) => new()
    {
        Text = t, FontWeight = bold ? FontWeight.Bold : FontWeight.Normal, Foreground = fg ?? Ui.Ink, HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Center
    };

    static Grid NewGrid(int sizeCount)
    {
        var g = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        for (var i = 0; i < sizeCount + 1; i++) g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        g.Classes.Add("cell-matrix");
        return g;
    }
    static void Put(Grid g, Control c, int r, int col, double right = 10)
    {
        c.Margin = new Thickness(c.Margin.Left, 3, right, 3);
        while (g.RowDefinitions.Count <= r) g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        Grid.SetRow(c, r); Grid.SetColumn(c, col); g.Children.Add(c);
    }
    static Control Scroll(Control g) => new ScrollViewer { Content = g, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, HorizontalAlignment = HorizontalAlignment.Left };

    /// <summary>
    /// Lưới nhập. <paramref name="values"/>: Key(chủng loại, size) → chữ đang gõ (giữ qua các lần dựng lại màn).
    /// <paramref name="cap"/>: (chủng loại, size) → (số đơn, còn lại); ô không có trong cap = khóa (size không đặt / không cấp được).
    /// <paramref name="setRow"/>: dòng bộ cho BOM khai theo bộ (giá trị trống = tự tính đồng bộ của các ô).
    /// </summary>
    public static Control Input(IReadOnlyList<MatrixRow> rows, IReadOnlyList<string> sizes, Dictionary<string, string> values,
        IReadOnlyDictionary<(string v, string s), (decimal ordered, decimal remaining)> cap,
        Dictionary<string, string>? setValues = null, IReadOnlyDictionary<string, (decimal ordered, decimal remaining)>? setCap = null,
        Action? changed = null, bool quickSets = true)
    {
        var g = NewGrid(sizes.Count);
        Put(g, Head("Chủng loại (chiếc)", false), 0, 0);
        for (var i = 0; i < sizes.Count; i++) Put(g, Head(sizes[i]), 0, i + 1);
        Put(g, Head("Tổng"), 0, sizes.Count + 1, 0);

        var boxes = new Dictionary<string, TextBox>();
        var rowTotals = new Dictionary<string, TextBlock>();
        var colTotals = new Dictionary<string, TextBlock>();
        var grand = Num("", true, Ui.Navy);
        var autoSet = new Dictionary<string, TextBlock>();
        static decimal P(string? t) { if (string.IsNullOrWhiteSpace(t)) return 0m; try { return Ui.Dec(t, "số lượng"); } catch (BusinessException) { return 0m; } }
        decimal V(string key) => P(values.GetValueOrDefault(key, ""));
        decimal SetAuto(string s)
        {   // đồng bộ: min(chiếc ÷ SL/bộ) các chủng loại có đặt ở size này
            var vs = rows.Where(r => cap.TryGetValue((r.Code, s), out var c0) && c0.ordered > 0).ToList();
            return vs.Count == 0 ? 0 : vs.Min(r => Math.Floor(V(Key(r.Code, s)) / r.QtyPerSet));
        }
        void Totals()
        {
            foreach (var r in rows) rowTotals[r.Code].Text = Ui.N(sizes.Sum(s => V(Key(r.Code, s))));
            foreach (var s in sizes) colTotals[s].Text = Ui.N(rows.Sum(r => V(Key(r.Code, s))));
            grand.Text = Ui.N(rows.Sum(r => sizes.Sum(s => V(Key(r.Code, s)))));
            foreach (var (s, tb) in autoSet) tb.Text = string.IsNullOrWhiteSpace(setValues?.GetValueOrDefault(s, "")) ? "tự tính " + Ui.N(SetAuto(s)) : "";
        }
        void Mark(TextBox tb, TextBlock hint, decimal remaining)
        {
            var v = P(tb.Text);
            var over = v > remaining;
            tb.Classes.Set("over", over);
            if (over) { tb.BorderBrush = Ui.Bad; tb.Background = Ui.BadSoft; }
            else { tb.ClearValue(TextBox.BorderBrushProperty); tb.ClearValue(TextBox.BackgroundProperty); }   // trả về viền / nền của giao diện
            hint.Text = over ? $"vượt +{Ui.N(v - remaining)}" : $"còn {Ui.N(remaining)}";
            hint.Foreground = over ? Ui.Bad : Ui.Muted;
        }
        Control CellBox(string key, decimal remaining, decimal ordered, Dictionary<string, string> store, string tip)
        {
            var tb = Ui.Input(78, "", store.GetValueOrDefault(key, "")); tb.HorizontalContentAlignment = HorizontalAlignment.Right; tb.Tag = key;
            tb.Classes.Add("cell-input");
            ToolTip.SetTip(tb, $"{tip} – đơn {Ui.N(ordered)}, còn cấp được {Ui.N(remaining)}");
            var hint = new TextBlock { FontSize = 11, Foreground = Ui.Muted, HorizontalAlignment = HorizontalAlignment.Right };
            hint.Classes.Add("cell-remain");
            Mark(tb, hint, remaining);
            tb.TextChanged += (_, _) => { store[key] = tb.Text ?? ""; Mark(tb, hint, remaining); Totals(); changed?.Invoke(); };
            boxes[key] = tb;
            return new StackPanel { Spacing = 1, Children = { tb, hint } };
        }

        var row = 1;
        foreach (var r in rows)
        {
            var lbl = RowLabel($"{r.Code} – {r.Label}" + (r.QtyPerSet != 1 ? $" ({Ui.N(r.QtyPerSet)}/bộ)" : ""), r.Missing is null ? null : Ui.Bad);
            if (r.Missing is not null) { lbl.Text += " ⚠"; ToolTip.SetTip(lbl, r.Missing); }
            Put(g, lbl, row, 0);
            for (var i = 0; i < sizes.Count; i++)
            {
                var s = sizes[i];
                if (cap.TryGetValue((r.Code, s), out var c) && c.ordered + c.remaining > 0 && r.Missing is null)
                    Put(g, CellBox(Key(r.Code, s), c.remaining, c.ordered, values, $"{r.Code} size {s}"), row, i + 1);
                else Put(g, Num("–", false, Ui.Muted), row, i + 1);
            }
            rowTotals[r.Code] = Num("", true, Ui.Navy);
            Put(g, rowTotals[r.Code], row, sizes.Count + 1, 0);
            row++;
        }
        for (var i = 0; i < sizes.Count; i++) colTotals[sizes[i]] = Num("", true, Ui.Navy);
        if (rows.Count > 0)
        {   // chỉ BOM theo bộ (Đóng gói): không có dòng chủng loại → không hiện dòng "Tổng sản phẩm 0" (BUG-07)
            var sep = new Border { Height = 1.5, Background = Ui.LineStrong, Margin = new Thickness(0, 2, 0, 2) };
            Grid.SetColumnSpan(sep, sizes.Count + 2); Put(g, sep, row++, 0, 0);
            Put(g, RowLabel("Tổng sản phẩm"), row, 0);
            for (var i = 0; i < sizes.Count; i++) Put(g, colTotals[sizes[i]], row, i + 1);
            Put(g, grand, row, sizes.Count + 1, 0);
            row++;
        }

        if (setValues is not null && setCap is not null && setCap.Count > 0)
        {   // dòng bộ: BOM khai theo bộ (Đóng gói…) – trống = tự tính đồng bộ của các ô
            Put(g, RowLabel("Bộ (BOM theo bộ)", Ui.TealDark), row, 0);
            for (var i = 0; i < sizes.Count; i++)
            {
                var s = sizes[i];
                if (!setCap.TryGetValue(s, out var c) || c.ordered + c.remaining <= 0) { Put(g, Num("–", false, Ui.Muted), row, i + 1); continue; }
                var box = CellBox(s, c.remaining, c.ordered, setValues, $"Bộ size {s}");
                var auto = new TextBlock { FontSize = 11, Foreground = Ui.TealDark, HorizontalAlignment = HorizontalAlignment.Right };
                autoSet[s] = auto;
                Put(g, new StackPanel { Children = { box, auto } }, row, i + 1);
            }
            row++;
        }
        if (quickSets && rows.Count > 0)
        {   // điền nhanh theo bộ: gõ số bộ một size → điền mọi chủng loại = bộ × SL/bộ
            Put(g, RowLabel("Điền nhanh theo bộ", Ui.TealDark), row, 0);
            for (var i = 0; i < sizes.Count; i++)
            {
                var s = sizes[i];
                if (!rows.Any(r => r.Missing is null && cap.TryGetValue((r.Code, s), out var c0) && c0.ordered + c0.remaining > 0)) { Put(g, new Control(), row, i + 1); continue; }
                var q = Ui.Input(78, "bộ", ""); q.HorizontalContentAlignment = HorizontalAlignment.Right; q.Classes.Add("quick-sets"); q.Classes.Add(KeyNav.Skip);
                ToolTip.SetTip(q, $"Gõ số bộ size {s}: điền mọi chủng loại = số bộ × SL/bộ");
                q.LostFocus += (_, _) =>
                {
                    if (string.IsNullOrWhiteSpace(q.Text)) return;
                    var sets = P(q.Text);
                    foreach (var r in rows.Where(r => r.Missing is null))
                        if (boxes.TryGetValue(Key(r.Code, s), out var b)) b.Text = Ui.N(sets * r.QtyPerSet);
                    q.Text = "";
                };
                Put(g, q, row, i + 1);
            }
        }
        Totals();
        return Scroll(g);
    }

    /// <summary>
    /// Bảng chỉ xem cùng bố cục: <paramref name="cell"/> trả chữ của ô (null = "–"), <paramref name="num"/> trả số để cộng tổng (null = không có tổng).
    /// <paramref name="setRow"/>: dòng bộ đồng bộ (chữ theo size + tổng).
    /// </summary>
    public static Control View(IReadOnlyList<MatrixRow> rows, IReadOnlyList<string> sizes, Func<string, string, decimal?> num,
        Func<string, string, string?>? cell = null, (string Label, Func<string, decimal?> Value, string Unit)? setRow = null, string totalLabel = "Tổng sản phẩm",
        Func<string, string, decimal?>? progressOf = null)
    {
        var g = NewGrid(sizes.Count);
        Put(g, Head("Chủng loại (chiếc)", false), 0, 0);
        for (var i = 0; i < sizes.Count; i++) Put(g, Head(sizes[i]), 0, i + 1, 16);
        Put(g, Head("Tổng"), 0, sizes.Count + 1, 0);
        var row = 1;
        foreach (var r in rows)
        {
            Put(g, RowLabel($"{r.Code} – {r.Label}"), row, 0);
            for (var i = 0; i < sizes.Count; i++)
            {
                var s = sizes[i]; var text = cell?.Invoke(r.Code, s) ?? (num(r.Code, s) is decimal d ? Ui.N(d) : "–");
                Control c = Num(text, false, text == "–" ? Ui.Muted : null);
                if (progressOf?.Invoke(r.Code, s) is decimal p)
                {
                    var bar = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Ui.Line, MinWidth = 64, HorizontalAlignment = HorizontalAlignment.Stretch,
                        Child = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = p > 1 ? Ui.Warn : Ui.Teal, HorizontalAlignment = HorizontalAlignment.Left, Width = 64 * (double)Math.Min(1m, Math.Max(0m, p)) } };
                    c = new StackPanel { Spacing = 2, Children = { c, bar } };
                }
                Put(g, c, row, i + 1, 16);
            }
            var tot = sizes.Select(s => num(r.Code, s)).Where(x => x is not null).Sum(x => x!.Value);
            Put(g, Num(Ui.N(tot), true, Ui.Navy), row, sizes.Count + 1, 0);
            row++;
        }
        var sep = new Border { Height = 1.5, Background = Ui.LineStrong, Margin = new Thickness(0, 2, 0, 2) };
        Grid.SetColumnSpan(sep, sizes.Count + 2); Put(g, sep, row++, 0, 0);
        Put(g, RowLabel(totalLabel), row, 0);
        for (var i = 0; i < sizes.Count; i++)
            Put(g, Num(Ui.N(rows.Select(r => num(r.Code, sizes[i])).Where(x => x is not null).Sum(x => x!.Value)), true, Ui.Navy), row, i + 1, 16);
        var grand = Num(Ui.N(rows.Sum(r => sizes.Select(s => num(r.Code, s)).Where(x => x is not null).Sum(x => x!.Value))), true, Ui.Navy);
        grand.Classes.Add("matrix-grand");
        Put(g, grand, row, sizes.Count + 1, 0);
        row++;
        if (setRow is { } sr)
        {
            Put(g, RowLabel(sr.Label, Ui.TealDark), row, 0);
            for (var i = 0; i < sizes.Count; i++) Put(g, Num(sr.Value(sizes[i]) is decimal d ? Ui.N(d) : "–", false, Ui.TealDark), row, i + 1, 16);
            Put(g, Num(Ui.N(sizes.Select(sr.Value).Where(x => x is not null).Sum(x => x!.Value)) + " " + sr.Unit, true, Ui.TealDark), row, sizes.Count + 1, 0);
        }
        return Scroll(g);
    }

    /// <summary>Đọc lưới nhập thành ô cấp phát (bỏ ô trống / 0). Chữ không phải số → báo lỗi rõ ô nào.</summary>
    public static List<IssueCell> Read(Dictionary<string, string> values) =>
        values.Where(kv => !string.IsNullOrWhiteSpace(kv.Value)).Select(kv =>
        {
            var p = kv.Key.Split('|'); return new IssueCell(p[0], p[1], Ui.Dec(kv.Value, $"số lượng {p[0]} size {p[1]}"));
        }).Where(x => x.Qty != 0).ToList();
}
