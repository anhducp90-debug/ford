using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using QuanLyNPL.Data;

namespace QuanLyNPL.App;

/// <summary>
/// Ô nhập số lượng theo size. Lưới Vóc/Chiều cao: ma trận (hàng = vóc, cột = chiều cao), ô không có size để trống;
/// size chữ: một hàng. Có tổng theo hàng, theo cột và tổng chung, cập nhật khi gõ.
/// </summary>
public static class SizeMatrix
{
    /// <param name="hint">Dòng chú thích dưới ô (vd. "còn 30/40"); trả null nếu không có.</param>
    /// <param name="bad">Tô đỏ chú thích (vd. hết số lượng).</param>
    public static Control Build(IReadOnlyList<SizeItem> items, Dictionary<string, string> values, string unit = "bộ",
        Func<string, string?>? hint = null, Func<string, bool>? bad = null, Action? changed = null, bool totals = true, string watermark = "0")
    {
        var matrix = items.Count > 0 && items.All(i => i.IsMatrix);
        var rows = matrix ? items.Select(i => i.Voc!).Distinct().OrderBy(Num).ThenBy(x => x).ToList() : new List<string> { "" };
        var cols = matrix ? items.Select(i => i.Cao!).Distinct().OrderBy(Num).ThenBy(x => x).ToList() : items.Select(i => i.Code).ToList();
        string? CodeAt(string r, string c) => matrix ? items.FirstOrDefault(i => i.Voc == r && i.Cao == c)?.Code : c;

        var g = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        foreach (var _ in cols) g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        for (var i = 0; i < rows.Count + 2; i++) g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        void Put(Control c, int r, int col) { c.Margin = new Thickness(0, 2, 8, 2); Grid.SetRow(c, r); Grid.SetColumn(c, col); g.Children.Add(c); }
        TextBlock Head(string t, bool right = false) => new() { Text = t, Foreground = Ui.Muted, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left };

        Put(Head(matrix ? "Vóc \\ Cao" : "Size"), 0, 0);
        for (var c = 0; c < cols.Count; c++) { var h = Head(cols[c]); h.HorizontalAlignment = HorizontalAlignment.Center; Put(h, 0, c + 1); }
        if (totals) Put(Head("Cộng", true), 0, cols.Count + 1);

        var rowTotals = new List<TextBlock>(); var colTotals = new List<TextBlock>();
        var grand = new TextBlock { FontWeight = FontWeight.Bold, Foreground = Ui.Ink, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        decimal V(string? code) { if (code is null) return 0; try { var t = values.GetValueOrDefault(code, ""); return string.IsNullOrWhiteSpace(t) ? 0 : Ui.Dec(t, "số lượng"); } catch (BusinessException) { return 0; } }
        void Totals()
        {
            for (var r = 0; r < rows.Count; r++) rowTotals[r].Text = Ui.N(cols.Sum(c => V(CodeAt(rows[r], c))));
            for (var c = 0; c < cols.Count; c++) colTotals[c].Text = Ui.N(rows.Sum(r => V(CodeAt(r, cols[c]))));
            grand.Text = Ui.N(items.Sum(i => V(i.Code))) + " " + unit;
        }
        for (var r = 0; r < rows.Count; r++)
        {
            Put(matrix ? Head(rows[r]) : Head(unit == "bộ" ? "Số bộ" : "Số lượng"), r + 1, 0);
            for (var c = 0; c < cols.Count; c++)
            {
                var code = CodeAt(rows[r], cols[c]);
                if (code is null) { Put(new TextBlock { Text = "—", Foreground = Ui.Line, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, r + 1, c + 1); continue; }
                var tb = Ui.Input(80, watermark, values.GetValueOrDefault(code, "")); tb.HorizontalContentAlignment = HorizontalAlignment.Right;
                ToolTip.SetTip(tb, "Size " + code);
                tb.TextChanged += (_, _) => { values[code] = tb.Text ?? ""; if (totals) Totals(); changed?.Invoke(); };
                var cell = new StackPanel { Children = { tb } };
                if (hint?.Invoke(code) is string h) cell.Children.Add(new TextBlock { Text = h, FontSize = 11.5, Foreground = bad?.Invoke(code) == true ? Ui.Bad : Ui.Muted });
                Put(cell, r + 1, c + 1);
            }
            var rt = new TextBlock { FontWeight = FontWeight.SemiBold, Foreground = Ui.Ink, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            rowTotals.Add(rt); if (totals) Put(rt, r + 1, cols.Count + 1);
        }
        if (totals)
        {
            Put(Head("Cộng"), rows.Count + 1, 0);
            for (var c = 0; c < cols.Count; c++)
            {
                var ct = new TextBlock { FontWeight = FontWeight.SemiBold, Foreground = Ui.Ink, HorizontalAlignment = HorizontalAlignment.Right };
                colTotals.Add(ct); Put(ct, rows.Count + 1, c + 1);
            }
            Put(grand, rows.Count + 1, cols.Count + 1);
            Totals();
        }
        return new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = g };
    }

    /// <summary>
    /// Cảnh báo ngay khi gõ số lượng vào size thiếu dữ liệu BOM. Size không nhập số lượng thì không cảnh báo.
    /// Trả về control hiển thị và hàm cập nhật (gắn vào tham số changed của Build).
    /// </summary>
    public static (ContentControl view, Action update) BomWarning(Dictionary<string, string> values, IReadOnlyDictionary<string, List<string>> missing,
        IReadOnlyList<string>? global = null, string action = "Bỏ số lượng size này, hoặc khai báo BOM cho size đó.")
    {
        var host = new ContentControl();
        void Update()
        {
            bool Has(string s) { var t = values.GetValueOrDefault(s, ""); try { return !string.IsNullOrWhiteSpace(t) && Ui.Dec(t, "số lượng") != 0; } catch (BusinessException) { return true; } }
            var hit = missing.Where(kv => Has(kv.Key)).ToList();
            var any = values.Keys.Any(Has);
            var msgs = new List<string>();
            if (any && global is { Count: > 0 }) msgs.AddRange(global);
            if (hit.Count > 0)
            {
                msgs.Add($"Size {string.Join(", ", hit.Select(h => h.Key))} thiếu dữ liệu BOM. {action}");
                msgs.AddRange(hit.SelectMany(h => h.Value).Distinct().Take(8).Select(m => "  • " + m));
                if (hit.SelectMany(h => h.Value).Distinct().Count() > 8) msgs.Add("  …");
            }
            host.Content = msgs.Count == 0 ? null : Ui.Banner(string.Join("\n", msgs), "bad");
        }
        Update();
        return (host, Update);
    }

    static decimal Num(string s) => decimal.TryParse(s, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : decimal.MaxValue;
}
