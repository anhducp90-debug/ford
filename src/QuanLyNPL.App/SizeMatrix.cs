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

        // Size chữ nhiều (vd. 10–20 size): xuống dòng mỗi 8 size để vừa khung 1366, tổng luôn nhìn thấy (BUG-02: 10 size cắt cột Cộng)
        var wrapN = !matrix && cols.Count > 8 ? 8 : int.MaxValue;
        var chunks = wrapN == int.MaxValue ? new List<List<string>> { cols } : cols.Chunk(wrapN).Select(x => x.ToList()).ToList();
        var width = chunks.Max(x => x.Count);

        var g = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        for (var i = 0; i < width; i++) g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        void Put(Control c, int r, int col)
        {
            c.Margin = new Thickness(0, 2, 8, 2);
            while (g.RowDefinitions.Count <= r) g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Grid.SetRow(c, r); Grid.SetColumn(c, col); g.Children.Add(c);
        }
        TextBlock Head(string t, bool right = false) => new() { Text = t, Foreground = Ui.Muted, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left };

        var rowTotals = new List<TextBlock>(); var colTotals = new Dictionary<string, TextBlock>();
        var boxes = new Dictionary<string, TextBox>();
        var grand = new TextBlock { FontWeight = FontWeight.Bold, Foreground = Ui.Ink, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        decimal V(string? code) { if (code is null) return 0; try { var t = values.GetValueOrDefault(code, ""); return string.IsNullOrWhiteSpace(t) ? 0 : Ui.Dec(t, "số lượng"); } catch (BusinessException) { return 0; } }
        void Totals()
        {
            for (var r = 0; r < rowTotals.Count; r++) rowTotals[r].Text = Ui.N(cols.Sum(c => V(CodeAt(rows[r], c))));
            foreach (var (c, t) in colTotals) t.Text = Ui.N(rows.Sum(r => V(CodeAt(r, c))));
            grand.Text = Ui.N(items.Sum(i => V(i.Code))) + " " + unit;
        }
        Control Cell(string code)
        {
            var tb = Ui.Input(80, watermark, values.GetValueOrDefault(code, "")); tb.HorizontalContentAlignment = HorizontalAlignment.Right;
            ToolTip.SetTip(tb, "Size " + code);
            tb.TextChanged += (_, _) => { values[code] = tb.Text ?? ""; if (totals) Totals(); changed?.Invoke(); };
            boxes[code] = tb;
            Paste.Hook(tb, text =>
            {   // dán vùng ô từ Excel: phân bổ theo lưới từ ô này (hoặc theo cột mã size nếu dán 2 cột "size | số")
                var n = ApplyPaste(items, values, code, text);
                foreach (var (k, b) in boxes) if (b.Text != values.GetValueOrDefault(k, "")) b.Text = values.GetValueOrDefault(k, "");
                App.Main?.Status($"Đã dán {n} ô từ Excel.", "ok");
                return true;
            });
            var cell = new StackPanel { Children = { tb } };
            if (hint?.Invoke(code) is string h) cell.Children.Add(new TextBlock { Text = h, FontSize = 11.5, Foreground = bad?.Invoke(code) == true ? Ui.Bad : Ui.Muted });
            return cell;
        }
        TextBlock Total(bool bold = false) => new() { FontWeight = bold ? FontWeight.Bold : FontWeight.SemiBold, Foreground = Ui.Ink, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };

        if (matrix || chunks.Count == 1)
        {
            Put(Head(matrix ? "Vóc \\ Cao" : "Size"), 0, 0);
            for (var c = 0; c < cols.Count; c++) { var h = Head(cols[c]); h.HorizontalAlignment = HorizontalAlignment.Center; Put(h, 0, c + 1); }
            if (totals) Put(Head($"Cộng ({unit})", true), 0, cols.Count + 1);
            for (var r = 0; r < rows.Count; r++)
            {
                Put(matrix ? Head(rows[r]) : Head(unit == "bộ" ? "Số bộ" : "Số lượng"), r + 1, 0);
                for (var c = 0; c < cols.Count; c++)
                {
                    var code = CodeAt(rows[r], cols[c]);
                    if (code is null) { Put(new TextBlock { Text = "—", Foreground = Ui.Line, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, r + 1, c + 1); continue; }
                    Put(Cell(code), r + 1, c + 1);
                }
                var rt = Total(); rowTotals.Add(rt); if (totals) Put(rt, r + 1, cols.Count + 1);
            }
            if (totals && matrix)   // size chữ một dòng: dòng "Cộng" trùng đúng dòng số lượng → không hiện (UX-12), tổng ở cột Cộng
            {
                Put(Head($"Cộng ({unit})"), rows.Count + 1, 0);
                for (var c = 0; c < cols.Count; c++) { var ct = Total(); colTotals[cols[c]] = ct; Put(ct, rows.Count + 1, c + 1); }
                Put(grand, rows.Count + 1, cols.Count + 1);
            }
        }
        else
        {   // nhiều dòng size: mỗi khối = tiêu đề size / ô nhập; tổng chung ở cuối khối cuối
            var r0 = 0;
            foreach (var ch in chunks)
            {
                Put(Head("Size"), r0, 0);
                Put(Head(unit == "bộ" ? "Số bộ" : "Số lượng"), r0 + 1, 0);
                for (var c = 0; c < ch.Count; c++)
                {
                    var h = Head(ch[c]); h.HorizontalAlignment = HorizontalAlignment.Center; Put(h, r0, c + 1);
                    Put(Cell(ch[c]), r0 + 1, c + 1);
                }
                r0 += 2;
            }
            if (totals) { var lbl = Head("Tổng cộng"); Put(lbl, r0, 0); Grid.SetColumnSpan(grand, 2); grand.HorizontalAlignment = HorizontalAlignment.Left; Put(grand, r0, 1); }
        }
        if (totals) Totals();
        return new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = g };
    }

    /// <summary>
    /// Cảnh báo ngay khi gõ số lượng vào size thiếu dữ liệu BOM. Size không nhập số lượng thì không cảnh báo.
    /// Trả về control hiển thị và hàm cập nhật (gắn vào tham số changed của Build).
    /// </summary>
    public static (ContentControl view, Action update) BomWarning(Dictionary<string, string> values, IReadOnlyDictionary<string, List<string>> missing,
        IReadOnlyList<string>? global = null, string action = "Bỏ số lượng size này, hoặc khai báo BOM cho size đó.", IReadOnlyDictionary<string, List<string>>? gaps = null)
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
            // UX-02 (mục 77): NPL khai theo size chưa có định mức ở size đang đặt → tính 0, cảnh báo vàng (không chặn)
            var gapHit = (gaps ?? new Dictionary<string, List<string>>()).Where(kv => Has(kv.Key)).ToList();
            var gapText = gapHit.Count == 0 ? null : string.Join(" · ", gapHit.Select(g => $"size {g.Key}: {string.Join(", ", g.Value)}")) +
                " chưa có định mức trong BOM – tính 0 ở size đó. Size đó không dùng NPL này thì ghi 0 trong BOM; có dùng thì khai định mức trước khi cấp.";
            host.Content = msgs.Count == 0 && gapText is null ? null
                : Ui.Col(msgs.Count == 0 ? null : Ui.Banner(string.Join("\n", msgs), "bad"), gapText is null ? null : Ui.Banner(gapText, "warn"));
        }
        Update();
        return (host, Update);
    }

    /// <summary>
    /// Dán từ Excel vào lưới size. Hai kiểu: (1) bảng 2 cột "mã size | số lượng" (cột đầu là mã size của lưới) → điền theo mã size;
    /// (2) vùng ô → điền từ ô bắt đầu sang phải (chiều cao / size) và xuống dưới (vóc) như trên lưới; ô "—" (không có size) bỏ qua.
    /// Trả về số ô đã điền.
    /// </summary>
    public static int ApplyPaste(IReadOnlyList<SizeItem> items, Dictionary<string, string> values, string startCode, string text)
    {
        var rows = Paste.Parse(text);
        if (rows.Count == 0) return 0;
        var codes = items.Select(i => i.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var n = 0;
        string Clean(string v) => v.Trim();
        if (rows.All(r => r.Length >= 2) && rows.Count(r => codes.Contains(r[0].Trim())) >= Math.Max(1, rows.Count / 2))
        {
            foreach (var r in rows)
            {
                var code = items.FirstOrDefault(i => string.Equals(i.Code, r[0].Trim(), StringComparison.OrdinalIgnoreCase))?.Code;
                if (code is null) continue;
                values[code] = Clean(r[1]); n++;
            }
            return n;
        }
        var matrix = items.Count > 0 && items.All(i => i.IsMatrix);
        var rws = matrix ? items.Select(i => i.Voc!).Distinct().OrderBy(Num).ThenBy(x => x).ToList() : new List<string> { "" };
        var cols = matrix ? items.Select(i => i.Cao!).Distinct().OrderBy(Num).ThenBy(x => x).ToList() : items.Select(i => i.Code).ToList();
        string? CodeAt(int r, int c) => r < 0 || c < 0 || r >= rws.Count || c >= cols.Count ? null : matrix ? items.FirstOrDefault(i => i.Voc == rws[r] && i.Cao == cols[c])?.Code : cols[c];
        var st = items.FirstOrDefault(i => i.Code == startCode);
        var r0 = matrix && st is not null ? rws.IndexOf(st.Voc!) : 0;
        var c0 = matrix && st is not null ? cols.IndexOf(st.Cao!) : Math.Max(0, cols.IndexOf(startCode));
        // Size chữ (một hàng) mà dán một CỘT số: điền lần lượt sang phải
        if (!matrix && rows.All(r => r.Length == 1) && rows.Count > 1) rows = new List<string[]> { rows.Select(r => r[0]).ToArray() };
        for (var i = 0; i < rows.Count; i++)
            for (var j = 0; j < rows[i].Length; j++)
                if (CodeAt(r0 + i, c0 + j) is string code) { values[code] = Clean(rows[i][j]); n++; }
        return n;
    }

    static decimal Num(string s) => decimal.TryParse(s, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : decimal.MaxValue;
}
