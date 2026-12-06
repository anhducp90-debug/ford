using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using QuanLyNPL.Data;

namespace QuanLyNPL.App;

/// <summary>Trạng thái lọc / sắp xếp của một bảng – giữ qua các lần màn hình vẽ lại (theo khóa bảng).</summary>
public sealed class FilterState
{
    public string Search = "";
    /// <summary>Giá trị bị BỎ CHỌN theo cột (lưu loại trừ, nên dòng mới phát sinh vẫn hiện).</summary>
    public readonly Dictionary<int, HashSet<string>> Excluded = new();
    /// <summary>Khoảng số Từ / Đến cho cột số.</summary>
    public readonly Dictionary<int, (decimal? min, decimal? max)> Range = new();
    /// <summary>Khoảng ngày Từ / Đến cho cột ngày (dd/MM/yyyy).</summary>
    public readonly Dictionary<int, (DateTime? from, DateTime? to)> DateRange = new();
    /// <summary>Lọc chữ "có chứa" theo cột.</summary>
    public readonly Dictionary<int, string> Contains = new();
    public int? SortCol; public bool SortDesc;

    public bool ColumnActive(int c) => Excluded.ContainsKey(c) || Range.ContainsKey(c) || Contains.ContainsKey(c) || DateRange.ContainsKey(c);
    public bool Any => Search.Trim().Length > 0 || Excluded.Count + Range.Count + Contains.Count + DateRange.Count > 0;
    public void Clear() { Search = ""; Excluded.Clear(); Range.Clear(); Contains.Clear(); DateRange.Clear(); }
}

/// <summary>
/// Bảng có lọc kiểu Excel: mỗi cột có nút ▾ (sắp xếp tăng / giảm, tìm trong danh sách giá trị, chọn / bỏ chọn giá trị kèm số dòng,
/// khoảng Từ – Đến cho cột số, có chứa chữ); ô tìm nhanh mọi cột; "Xóa mọi bộ lọc"; số dòng đang hiện; dòng tổng cột số (báo cáo);
/// xuất Excel đúng các dòng đang lọc. Trạng thái lọc giữ nguyên khi màn hình vẽ lại.
/// </summary>
public sealed class FilterGrid
{
    static readonly Dictionary<string, FilterState> States = new();
    static readonly CultureInfo Vn = CultureInfo.GetCultureInfo("vi-VN");
    static readonly Regex NumPrefix = new(@"^\s*[−\-+]?\d[\d.,]*", RegexOptions.Compiled);
    const string Empty = "(Trống)";

    readonly IReadOnlyList<string> _headers;
    readonly List<GridRow> _all;
    readonly ISet<int> _numeric;
    readonly FilterState _st;
    readonly Func<List<GridRow>, ReportTable>? _export;
    readonly bool _totals, _alwaysToolbar;
    readonly DataGrid _dg;
    readonly TextBlock _count = new() { Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _active = new() { Foreground = Ui.Warn, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 520 };
    readonly TextBlock _sum = new() { Foreground = Ui.Ink, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 2, 0, 0) };
    readonly Button _clear;
    readonly TextBox _search;
    readonly Control _toolbar;
    readonly List<Button> _filterBtns = new();
    readonly List<TextBlock> _headerTexts = new();
    readonly Func<object?, bool>? _isSelected;
    public Control View { get; }

    public FilterGrid(string key, IReadOnlyList<string> headers, IEnumerable<GridRow> rows, ISet<int>? numeric = null, double maxHeight = 460,
        Action<object?>? onSelect = null, Func<object?, bool>? isSelected = null, Func<List<GridRow>, ReportTable>? export = null, bool totals = false,
        bool alwaysToolbar = false, string searchHint = "Tìm (mã, tên, số phiếu…)")
    {
        _headers = headers; _all = rows.ToList(); _numeric = numeric ?? new HashSet<int>(); _export = export; _totals = totals; _isSelected = isSelected;
        _alwaysToolbar = alwaysToolbar;
        if (!States.TryGetValue(key, out var st)) States[key] = st = new FilterState();
        _st = st;
        _dg = new DataGrid
        {
            IsReadOnly = true, AutoGenerateColumns = false, FrozenColumnCount = 1, CanUserSortColumns = false, CanUserReorderColumns = false, CanUserResizeColumns = true,
            GridLinesVisibility = DataGridGridLinesVisibility.All, HeadersVisibility = DataGridHeadersVisibility.Column,
            MaxHeight = maxHeight, MinHeight = 60, SelectionMode = DataGridSelectionMode.Single, BorderBrush = Ui.Line, BorderThickness = new Thickness(1),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalGridLinesBrush = Ui.Line, VerticalGridLinesBrush = Ui.Line
        };
        for (var i = 0; i < headers.Count; i++)
        {
            var idx = i; var right = _numeric.Contains(i);
            _dg.Columns.Add(new DataGridTemplateColumn
            {
                Header = HeaderCell(idx),
                CellTemplate = new FuncDataTemplate<GridRow>((_, _) => new TextBlock
                {
                    [!TextBlock.TextProperty] = new Binding($"C[{idx}]"),
                    HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 3), TextWrapping = TextWrapping.NoWrap
                })
            });
        }
        if (onSelect is not null) _dg.SelectionChanged += (_, _) => onSelect((_dg.SelectedItem as GridRow)?.Tag);

        _search = Ui.Input(260, searchHint, _st.Search);
        _search.TextChanged += (_, _) => { _st.Search = _search.Text ?? ""; Apply(); };
        _clear = Ui.Btn("Xóa mọi bộ lọc", () => { _st.Clear(); _search.Text = ""; Apply(); });
        var exportBtn = _export is null ? null : Ui.BtnAsync("Xuất Excel (dòng đang lọc)", () => Ui.Export(_export(Visible()), false));
        _toolbar = Ui.Row(_search, _count, _clear, exportBtn, _active);
        View = Ui.Col(_toolbar, _dg, _totals ? _sum : null);
        Apply();
    }

    List<GridRow> _visible = new();
    List<GridRow> Visible() => _visible;
    /// <summary>Các dòng đang hiện (sau lọc + sắp xếp) – dùng cho kiểm thử và xuất.</summary>
    public IReadOnlyList<GridRow> VisibleRows => _visible;
    public FilterState State => _st;
    /// <summary>Áp lại bộ lọc sau khi đổi State bằng mã (kiểm thử).</summary>
    public void Refresh() => Apply();
    /// <summary>Mở hộp lọc của cột (kiểm thử: đảm bảo dựng được giao diện lọc).</summary>
    public void OpenFilterForTest(int c) => OpenFilter(c, _filterBtns[c]);
    public static void ResetAll() => States.Clear();

    // ---------- Tiêu đề cột: chữ (bấm để sắp xếp) + nút lọc ----------
    Control HeaderCell(int c)
    {
        // Tiêu đề dài (từ 2 chữ trở lên, > 9 ký tự) xuống dòng để bảng nhiều cột bớt phải cuộn ngang
        var wrap = _headers[c].Length > 9 && _headers[c].Contains(' ');
        var text = new TextBlock { Text = _headers[c], FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, MaxWidth = wrap ? 70 : double.PositiveInfinity };
        _headerTexts.Add(text);
        var btn = new Button
        {
            Content = "▾", Padding = new Thickness(3, 0), MinWidth = 0, Height = 22, FontSize = 12, Background = Brushes.Transparent, BorderThickness = new Thickness(1),
            BorderBrush = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0), Focusable = true
        };
        ToolTip.SetTip(btn, "Lọc / sắp xếp cột " + _headers[c]);
        btn.Classes.Add("col-filter");
        btn.Click += (_, _) => OpenFilter(c, btn);
        _filterBtns.Add(btn);
        var panel = new DockPanel { LastChildFill = true, Background = Brushes.Transparent };
        DockPanel.SetDock(btn, Dock.Right);
        panel.Children.Add(btn); panel.Children.Add(text);
        text.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(text).Properties.IsLeftButtonPressed) return;
            if (_st.SortCol == c) _st.SortDesc = !_st.SortDesc; else { _st.SortCol = c; _st.SortDesc = false; }
            Apply();
        };
        return panel;
    }

    // ---------- So sánh / chuyển kiểu ----------
    static decimal? Num(string s)
    {
        var m = NumPrefix.Match(s ?? "");
        if (!m.Success) return null;
        var t = m.Value.Trim().Replace('−', '-');
        return QuanLyNPL.Data.Num.TryDec(t, out var v) ? v : null;
    }
    static DateTime? Date(string s) =>
        DateTime.TryParseExact((s ?? "").Trim(), new[] { "dd/MM/yyyy", "dd/MM/yyyy HH:mm", "dd/MM/yyyy HH:mm:ss" }, Vn, DateTimeStyles.None, out var d) ? d : null;

    int Compare(int c, string a, string b)
    {
        if (_numeric.Contains(c) || (Num(a) is not null && Num(b) is not null && IsMostlyNumeric(c)))
        {
            var x = Num(a); var y = Num(b);
            if (x is not null || y is not null) return Nullable.Compare(x, y);
        }
        var da = Date(a); var db = Date(b);
        if (da is not null && db is not null) return da.Value.CompareTo(db.Value);
        return string.Compare(a, b, Vn, CompareOptions.IgnoreCase);
    }
    readonly Dictionary<int, bool> _mostlyNum = new();
    bool IsMostlyNumeric(int c)
    {
        if (_mostlyNum.TryGetValue(c, out var v)) return v;
        var vals = _all.Select(r => r.C[c]).Where(x => !string.IsNullOrWhiteSpace(x)).Take(200).ToList();
        return _mostlyNum[c] = vals.Count > 0 && vals.Count(x => Num(x) is not null && NumPrefix.Match(x).Length == x.Trim().Length) >= vals.Count * 0.9;
    }
    bool IsNumCol(int c) => _numeric.Contains(c) || IsMostlyNumeric(c);
    readonly Dictionary<int, bool> _mostlyDate = new();
    bool IsDateCol(int c)
    {
        if (_mostlyDate.TryGetValue(c, out var v)) return v;
        var vals = _all.Select(r => r.C[c]).Where(x => !string.IsNullOrWhiteSpace(x)).Take(200).ToList();
        return _mostlyDate[c] = vals.Count > 0 && vals.Count(x => Date(x) is not null) >= vals.Count * 0.9;
    }
    static string Key(string v) => string.IsNullOrWhiteSpace(v) ? Empty : v.Trim();

    // ---------- Lọc ----------
    bool Pass(GridRow r, int? except = null)
    {
        var q = _st.Search.Trim();
        if (q.Length > 0 && !r.C.Any(x => x?.Contains(q, StringComparison.CurrentCultureIgnoreCase) == true)) return false;
        foreach (var (c, ex) in _st.Excluded) if (c != except && c < r.C.Length && ex.Contains(Key(r.C[c]))) return false;
        foreach (var (c, rg) in _st.Range)
        {
            if (c == except || c >= r.C.Length) continue;
            var v = Num(r.C[c]);
            if (v is null || (rg.min is decimal mn && v < mn) || (rg.max is decimal mx && v > mx)) return false;
        }
        foreach (var (c, dr) in _st.DateRange)
        {
            if (c == except || c >= r.C.Length) continue;
            var v = Date(r.C[c]);
            if (v is null || (dr.from is DateTime f && v.Value.Date < f.Date) || (dr.to is DateTime t2 && v.Value.Date > t2.Date)) return false;
        }
        foreach (var (c, t) in _st.Contains) if (c != except && c < r.C.Length && !(r.C[c] ?? "").Contains(t, StringComparison.CurrentCultureIgnoreCase)) return false;
        return true;
    }

    void Apply()
    {
        var rows = _all.Where(r => Pass(r)).ToList();
        if (_st.SortCol is int sc && sc < _headers.Count)
        {
            var cmp = Comparer<GridRow>.Create((a, b) => Compare(sc, a.C[sc], b.C[sc]));
            rows = (_st.SortDesc ? rows.OrderByDescending(r => r, cmp) : rows.OrderBy(r => r, cmp)).ToList();
        }
        _visible = rows;
        var sel = _dg.SelectedItem as GridRow;
        _dg.ItemsSource = rows;
        var keep = _isSelected is not null ? rows.FindIndex(r => _isSelected(r.Tag)) : sel is null ? -1 : rows.IndexOf(sel);
        if (keep >= 0) _dg.SelectedIndex = keep;
        _count.Text = rows.Count == _all.Count ? $"{_all.Count} dòng" : $"{rows.Count} / {_all.Count} dòng";
        var act = Enumerable.Range(0, _headers.Count).Where(_st.ColumnActive).Select(c => _headers[c]).ToList();
        _active.Text = act.Count == 0 ? "" : "Đang lọc: " + string.Join(", ", act);
        _clear.IsVisible = _st.Any;
        _toolbar.IsVisible = _alwaysToolbar || _all.Count > 8 || _st.Any;
        for (var c = 0; c < _filterBtns.Count; c++)
        {
            var on = _st.ColumnActive(c);
            _filterBtns[c].Content = on ? "▼" : "▾";
            _filterBtns[c].Foreground = on ? Ui.Accent : Ui.Muted;
            _filterBtns[c].BorderBrush = on ? Ui.Accent : Brushes.Transparent;
            _headerTexts[c].Text = _headers[c] + (_st.SortCol == c ? (_st.SortDesc ? " ↓" : " ↑") : "");
        }
        if (_totals)
        {
            // Bỏ dòng tổng hợp sẵn của báo cáo (Tồn đầu kỳ, Cộng phát sinh…) và cột tồn lũy kế; chỉ cộng khi cùng một ĐVT
            var data = rows.Where(r => !r.C.Any(x => x is not null && (x.StartsWith("Cộng", StringComparison.Ordinal) || x == "Tồn đầu kỳ"))).ToList();
            var unitCol = _headers.ToList().FindIndex(h => h == "ĐVT");
            var units = unitCol < 0 ? new List<string>() : data.Select(r => r.C[unitCol]).Where(u => !string.IsNullOrWhiteSpace(u)).Distinct().ToList();
            // Không cộng cột tồn lũy kế, tỷ lệ %, số bộ tối đa (mỗi dòng là một giới hạn riêng, cộng lại vô nghĩa)
            var cols = _numeric.Where(c => _headers[c] != "Tồn" && !_headers[c].Contains('%') && !_headers[c].Contains("tối đa", StringComparison.OrdinalIgnoreCase)).OrderBy(c => c).ToList();
            if (data.Count < 2 || cols.Count == 0) _sum.Text = "";
            else if (units.Count > 1) _sum.Text = $"Tổng: các dòng đang hiện có {units.Count} ĐVT khác nhau – lọc cột ĐVT (hoặc một mã NPL) để xem tổng.";
            else
                _sum.Text = $"Tổng {data.Count} dòng đang hiện{(units.Count == 1 ? $" ({units[0]})" : "")} – " +
                    string.Join(" · ", cols.Select(c => $"{_headers[c]}: {AuditLog.N(data.Select(r => Num(r.C[c])).Where(v => v is not null).Sum(v => v!.Value))}"));
            _sum.IsVisible = _sum.Text.Length > 0;
        }
    }

    // ---------- Hộp lọc của một cột ----------
    void OpenFilter(int c, Control anchor)
    {
        var isNum = IsNumCol(c); var isDate = !isNum && IsDateCol(c);
        // Như Excel: danh sách giá trị tính trên các dòng đã qua bộ lọc của CÁC CỘT KHÁC
        var pool = _all.Where(r => Pass(r, except: c)).ToList();
        var groups = pool.GroupBy(r => Key(r.C[c])).Select(g => (val: g.Key, n: g.Count())).ToList();
        groups.Sort((a, b) => a.val == Empty ? 1 : b.val == Empty ? -1 : Compare(c, a.val, b.val));
        var excluded = new HashSet<string>(_st.Excluded.GetValueOrDefault(c) ?? new HashSet<string>());
        const int MaxShown = 1000;

        var list = new StackPanel { Spacing = 1 };
        var boxes = new List<(CheckBox cb, string val)>();
        var all = new CheckBox { Content = new TextBlock { Text = "(Chọn tất cả)", FontWeight = FontWeight.SemiBold } };
        var find = Ui.Input(250, "Tìm giá trị…");
        bool syncing = false;
        void SyncAll() { syncing = true; all.IsChecked = boxes.Where(b => b.cb.IsVisible).All(b => b.cb.IsChecked == true) ? true : boxes.Where(b => b.cb.IsVisible).Any(b => b.cb.IsChecked == true) ? null : false; syncing = false; }
        foreach (var (val, n) in groups.Take(MaxShown))
        {
            var cb = new CheckBox { Content = new TextBlock { Text = $"{val}  ({n})", TextWrapping = TextWrapping.NoWrap }, IsChecked = !excluded.Contains(val) };
            cb.IsCheckedChanged += (_, _) => { if (!syncing) SyncAll(); };
            boxes.Add((cb, val)); list.Children.Add(cb);
        }
        all.IsCheckedChanged += (_, _) =>
        {
            if (syncing || all.IsChecked is null) return;
            syncing = true; foreach (var b in boxes.Where(b => b.cb.IsVisible)) b.cb.IsChecked = all.IsChecked; syncing = false;
        };
        find.TextChanged += (_, _) =>
        {
            var q = (find.Text ?? "").Trim();
            foreach (var b in boxes) b.cb.IsVisible = q.Length == 0 || b.val.Contains(q, StringComparison.CurrentCultureIgnoreCase);
            SyncAll();
        };
        SyncAll();

        var rg = _st.Range.GetValueOrDefault(c);
        var from = Ui.Input(110, "Từ", rg.min is decimal a ? Ui.N(a) : null);
        var to = Ui.Input(110, "Đến", rg.max is decimal b ? Ui.N(b) : null);
        var contains = Ui.Input(250, "Có chứa chữ…", _st.Contains.GetValueOrDefault(c));
        var dr = _st.DateRange.GetValueOrDefault(c);
        var dFrom = Ui.DateBox(dr.from); dFrom.Width = 125; var dTo = Ui.DateBox(dr.to); dTo.Width = 125;
        var flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        void Sort(bool desc) { _st.SortCol = c; _st.SortDesc = desc; flyout.Hide(); Apply(); }
        var err = new TextBlock { Foreground = Ui.Bad, FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxWidth = 260 };
        void Ok()
        {
            decimal? P(TextBox t)
            {
                var s = (t.Text ?? "").Trim();
                if (s.Length == 0) return null;
                if (!QuanLyNPL.Data.Num.TryDec(s, out var v)) throw new BusinessException($"\"{s}\" không phải số.");
                return v;
            }
            try
            {
                var mn = isNum ? P(from) : null; var mx = isNum ? P(to) : null;
                if (mn is not null || mx is not null) _st.Range[c] = (mn, mx); else _st.Range.Remove(c);
            }
            catch (BusinessException ex) { err.Text = ex.Message; return; }
            var ex2 = boxes.Where(b => b.cb.IsChecked != true).Select(b => b.val).ToHashSet();
            // giá trị bị ẩn do vượt giới hạn hiển thị giữ nguyên trạng thái cũ
            foreach (var v in excluded.Where(v => boxes.All(b => b.val != v))) ex2.Add(v);
            if (ex2.Count > 0) _st.Excluded[c] = ex2; else _st.Excluded.Remove(c);
            if (isDate)
            {
                if (dFrom.SelectedDate is not null || dTo.SelectedDate is not null) _st.DateRange[c] = (dFrom.SelectedDate, dTo.SelectedDate); else _st.DateRange.Remove(c);
            }
            var ct = (contains.Text ?? "").Trim();
            if (ct.Length > 0) _st.Contains[c] = ct; else _st.Contains.Remove(c);
            flyout.Hide(); Apply();
        }
        find.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) Ok(); };
        var body = new StackPanel
        {
            Spacing = 6, Width = 280, Children =
            {
                new TextBlock { Text = _headers[c], FontWeight = FontWeight.Bold },
                Ui.Row(Ui.Btn(isNum ? "Nhỏ → lớn ↑" : "A → Z ↑", () => Sort(false)), Ui.Btn(isNum ? "Lớn → nhỏ ↓" : "Z → A ↓", () => Sort(true))),
            }
        };
        if (isNum) body.Children.Add(Ui.Row(new TextBlock { Text = "Khoảng", VerticalAlignment = VerticalAlignment.Center }, from, to));
        else if (isDate) body.Children.Add(Ui.Row(new TextBlock { Text = "Từ", VerticalAlignment = VerticalAlignment.Center }, dFrom, new TextBlock { Text = "đến", VerticalAlignment = VerticalAlignment.Center }, dTo));
        else body.Children.Add(contains);
        body.Children.Add(find);
        body.Children.Add(all);
        body.Children.Add(new ScrollViewer { MaxHeight = 260, Content = list, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto });
        if (groups.Count > MaxShown) body.Children.Add(Ui.Hint($"Hiện {MaxShown}/{groups.Count} giá trị – gõ ô tìm để thu hẹp."));
        body.Children.Add(err);
        body.Children.Add(Ui.Row(Ui.Btn("Áp dụng", Ok, primary: true),
            Ui.Btn("Xóa lọc cột", () => { _st.Excluded.Remove(c); _st.Range.Remove(c); _st.Contains.Remove(c); _st.DateRange.Remove(c); flyout.Hide(); Apply(); })));
        flyout.Content = body;
        flyout.ShowAt(anchor);
    }
}
