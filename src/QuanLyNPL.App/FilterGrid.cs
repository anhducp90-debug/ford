using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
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
    /// <summary>Phân trang (0 = tất cả) và cột đang ẩn – giữ theo bảng.</summary>
    public int PageSize = 100, Page;
    public readonly HashSet<int> Hidden = new();
    /// <summary>Cột người dùng đã tự bật / tắt ở "Cột ▾" – không tự ẩn / hiện lại theo dữ liệu nữa.</summary>
    public readonly HashSet<int> UserSet = new();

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
    readonly ComboBox _pageSize; readonly Button _prev, _next; readonly TextBlock _pageText = new() { Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center }; readonly Control _pager;
    public Control View { get; }

    /// <summary>Cột phụ ẩn sẵn ở bảng nhiều cột (bật lại ở "Cột ▾", vẫn có trong Excel / PDF) để cột kết quả không bị đẩy ra ngoài, không phải cuộn ngang.</summary>
    static readonly HashSet<string> DefaultHiddenHeaders = new(StringComparer.Ordinal) { "Giữ cho đơn", "Chờ nhập", "Chờ xuất", "Vị trí" };
    /// <summary>Cột thông tin đầu báo cáo (kho thành phẩm…): ẩn sẵn khi mọi dòng cùng một giá trị (bật lại ở "Cột ▾", vẫn có trong Excel / PDF).</summary>
    static readonly HashSet<string> SameEverywhere = new(StringComparer.Ordinal) { "Khách hàng", "Mã hàng", "Ngày đặt", "Hạn giao" };

    public FilterGrid(string key, IReadOnlyList<string> headers, IEnumerable<GridRow> rows, ISet<int>? numeric = null, double maxHeight = 460,
        Action<object?>? onSelect = null, Func<object?, bool>? isSelected = null, Func<List<GridRow>, ReportTable>? export = null, bool totals = false,
        bool alwaysToolbar = false, string searchHint = "Tìm (mã, tên, số phiếu…)", bool pdf = false)
    {
        _headers = headers; _all = rows.ToList(); _numeric = numeric ?? new HashSet<int>(); _export = export; _totals = totals; _isSelected = isSelected;
        _alwaysToolbar = alwaysToolbar;
        if (!States.TryGetValue(key, out var st))
        {
            States[key] = st = new FilterState();
            // Bảng nhiều cột: cột trống hoàn toàn (vd. Nhóm, Vị trí chưa khai báo) ẩn sẵn để cột kết quả không bị đẩy ra ngoài; bật lại ở "Cột ▾"
            if (headers.Count > 6 && _all.Count > 0)
                for (var i = 1; i < headers.Count; i++)
                    if (_all.All(r => i >= r.C.Length || string.IsNullOrWhiteSpace(r.C[i])) || DefaultHiddenHeaders.Contains(headers[i])) st.Hidden.Add(i);
        }
        // Cột thông tin đơn lặp lại cùng một giá trị ở mọi dòng (một khách, một mã hàng…): ẩn sẵn – đã có ở bộ lọc / khung thông tin.
        // Tính lại mỗi lần dựng (dữ liệu có thêm đơn khác thì cột hiện lại), trừ khi người dùng đã tự bật / tắt cột đó.
        if (headers.Count > 8 && _all.Count > 0)
            for (var i = 1; i < headers.Count; i++)
                if (SameEverywhere.Contains(headers[i]) && !st.UserSet.Contains(i))
                {
                    var same = _all.Select(r => i < r.C.Length ? r.C[i] : "").Distinct().Count() == 1;
                    var empty = _all.All(r => i >= r.C.Length || string.IsNullOrWhiteSpace(r.C[i]));
                    if (same || empty) st.Hidden.Add(i); else st.Hidden.Remove(i);
                }
        _st = st;
        _dg = new DataGrid
        {
            IsReadOnly = true, AutoGenerateColumns = false, FrozenColumnCount = 1, CanUserSortColumns = false, CanUserReorderColumns = false, CanUserResizeColumns = true,
            GridLinesVisibility = DataGridGridLinesVisibility.All, HeadersVisibility = DataGridHeadersVisibility.Column,
            MaxHeight = maxHeight, MinHeight = 60, SelectionMode = DataGridSelectionMode.Single, BorderBrush = Ui.Line, BorderThickness = new Thickness(1),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalGridLinesBrush = Ui.Line, VerticalGridLinesBrush = Brush.Parse("#F1EFE9"),
            Background = Ui.Surface, RowBackground = Ui.Surface, CornerRadius = new CornerRadius(10), RowHeight = 30   // dòng gọn: nhiều dữ liệu trên một màn, vẫn dễ đọc
        };
        ScrollViewer.SetAllowAutoHide(_dg, false);   // thanh cuộn ngang chiếm chỗ riêng, không vẽ đè lên dòng cuối
        for (var i = 0; i < headers.Count; i++)
        {
            var idx = i; var right = _numeric.Contains(i);
            _dg.Columns.Add(new DataGridTemplateColumn
            {
                Header = HeaderCell(idx),
                CellTemplate = IsStatusHeader(headers[idx]) ? BadgeTemplate(idx) : new FuncDataTemplate<GridRow>((_, _) =>
                {
                    var tb = new TextBlock
                    {
                        [!TextBlock.TextProperty] = new Binding($"C[{idx}]"),
                        HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                        VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 2), TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis
                    };
                    if (IsLongText(headers[idx]) || IsPlace(headers[idx])) tb[!ToolTip.TipProperty] = new Binding($"C[{idx}]");
                    if (right) tb[!TextBlock.ForegroundProperty] = new Binding($"C[{idx}]") { Converter = NegConv };   // số âm (thiếu, khả dụng âm) tô đỏ
                    return tb;
                }),
                IsVisible = !_st.Hidden.Contains(idx),
                // Cột số: rộng vừa số dài nhất (tiêu đề đã xuống dòng) – bảng nhiều cột (NXT) vừa màn hình 1366 px
                Width = right ? new DataGridLength(NumWidth(idx)) : DataGridLength.Auto,
                // Cột tên / diễn giải dài không chiếm hết bề ngang (kéo rộng được); chữ dài xem ở tooltip / xuất Excel
                MaxWidth = IsLongText(headers[idx]) ? 240 : IsPlace(headers[idx]) && headers.Count >= 10 ? 170 : double.PositiveInfinity
            });
        }
        _pageSize = Ui.Combo(new[] { 25, 50, 100, 200, 0 }.Select(n => new Opt<int>(n == 0 ? "Tất cả" : $"{n} dòng / trang", n)).ToList(), _st.PageSize, 150, v => { _st.PageSize = v; _st.Page = 0; Apply(); });
        _prev = Ui.Btn("‹ Trước", () => { _st.Page--; Apply(); }); _next = Ui.Btn("Sau ›", () => { _st.Page++; Apply(); });
        _pager = Ui.Row(_pageSize, _prev, _pageText, _next);
        if (onSelect is not null) _dg.SelectionChanged += (_, _) => onSelect((_dg.SelectedItem as GridRow)?.Tag);

        _search = Ui.Input(260, searchHint, _st.Search); _search.Classes.Add(KeyNav.Skip);
        _search.TextChanged += (_, _) => { _st.Search = _search.Text ?? ""; _st.Page = 0; Apply(); };
        _clear = Ui.Btn("Xóa mọi bộ lọc", () => { _st.Clear(); _search.Text = ""; Apply(); });
        // Một thanh công cụ duy nhất cho bảng: Tìm · số dòng · Xuất Excel · Xuất PDF (bảng báo cáo) · Cột – xuất đúng các dòng đang lọc
        var exportBtn = _export is null ? null : Ui.BtnAsync("Xuất Excel", () => Ui.Export(Titled(_export(Visible())), false), primary: pdf);
        var pdfBtn = _export is null || !pdf ? null : Ui.BtnAsync("Xuất PDF", () => Ui.Export(Titled(_export(Visible())), true));
        if (exportBtn is not null) ToolTip.SetTip(exportBtn, "Xuất đúng các dòng đang hiện (theo bộ lọc)");
        var colsBtn = Ui.Btn("Cột ▾", () => { });
        colsBtn.Click += (_, _) => OpenColumns(colsBtn);
        ToolTip.SetTip(colsBtn, "Ẩn / hiện cột");
        _toolbar = Ui.Row(_search, _count, _clear, exportBtn, pdfBtn, _headers.Count > 4 ? colsBtn : null, _active);
        View = Ui.Col(_toolbar, _dg, _pager, _totals ? _sum : null);
        Apply();
    }

    /// <summary>Độ rộng cột số: vừa số dài nhất và từ dài nhất của tiêu đề (tiêu đề xuống dòng theo từ).</summary>
    double NumWidth(int c)
    {
        var cell = _all.Select(r => c < r.C.Length ? (r.C[c] ?? "").Length : 0).DefaultIfEmpty(0).Max();
        // tiêu đề cột số tối đa 2 dòng: chia các chữ thành 2 dòng cân nhất, dòng dài nhất quyết định bề rộng (chữ 12 đậm vừa ~7,2 px + nút lọc / lề ~38 px)
        var words = _headers[c].Split(' ');
        var line = _headers[c].Length;   // một dòng; thử mọi cách ngắt 2 dòng, lấy cách có dòng dài nhất ngắn nhất
        for (var k = 1; k < words.Length; k++) line = Math.Min(line, Math.Max(string.Join(' ', words[..k]).Length, string.Join(' ', words[k..]).Length));
        return Math.Max(76, Math.Max(26 + 8.0 * cell, 38 + 7.2 * line));
    }

    /// <summary>Cột nơi nhận / nơi xuất của bảng nhiều cột: tên xưởng gia công dài không đẩy cột kết quả ra ngoài màn 1366 px (đủ tên ở chú thích khi rê chuột).</summary>
    static bool IsPlace(string h) => h is "Nơi nhận" or "Nơi xuất" or "Tổ / nơi nhận" or "Nơi giao";
    static bool IsLongText(string h) => h is "Tên" or "Tên NPL" or "Ghi chú" or "Nội dung" or "Diễn giải" or "Lý do" or "Lý do / ghi chú" or "Mã NPL thiếu" or "Trước" or "Sau";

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
    /// <summary>Các dòng của trang đang hiện (kiểm thử phân trang).</summary>
    public IReadOnlyList<GridRow> PageRows => (_dg.ItemsSource as IReadOnlyList<GridRow>) ?? Array.Empty<GridRow>();
    public string PageText => _pageText.Text ?? "";
    public bool ColumnVisible(int c) => _dg.Columns[c].IsVisible;
    /// <summary>Mở hộp ẩn / hiện cột (kiểm thử).</summary>
    public void OpenColumnsForTest() => OpenColumns(_toolbar);

    // ---------- Tiêu đề cột: chữ (bấm để sắp xếp) + nút lọc ----------
    Control HeaderCell(int c)
    {
        // Tiêu đề dài (từ 2 chữ trở lên, > 9 ký tự) xuống dòng để bảng nhiều cột bớt phải cuộn ngang
        var wrap = _headers[c].Length > 6 && _headers[c].Contains(' ');
        var maxW = _numeric.Contains(c) ? NumWidth(c) - 32 : 64;
        var text = new TextBlock { Text = _headers[c], FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, Foreground = Ui.Muted, FontSize = 12,
            TextWrapping = wrap ? TextWrapping.WrapWithOverflow : TextWrapping.NoWrap, MaxWidth = wrap ? maxW : double.PositiveInfinity };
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
        // cột số: tiêu đề căn phải thẳng mép số liệu (nút lọc sang trái); cột chữ: căn trái
        var num = _numeric.Contains(c);
        DockPanel.SetDock(btn, num ? Dock.Left : Dock.Right);
        if (num) { btn.Margin = new Thickness(0, 0, 2, 0); text.HorizontalAlignment = HorizontalAlignment.Right; text.TextAlignment = TextAlignment.Right; text.Margin = new Thickness(0, 0, 6, 0); }
        else text.HorizontalAlignment = HorizontalAlignment.Left;   // cột chữ rộng: tiêu đề sát mép trái (căn giữa thì trôi khỏi vùng nhìn)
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
        // Phân trang: dòng đang chọn nằm ở trang khác thì chuyển tới trang đó
        var size = _st.PageSize <= 0 ? Math.Max(1, rows.Count) : _st.PageSize;
        var pages = Math.Max(1, (rows.Count + size - 1) / size);
        var selIdx = _isSelected is not null ? rows.FindIndex(r => _isSelected(r.Tag)) : sel is null ? -1 : rows.IndexOf(sel);
        if (_pendingJump && selIdx >= 0) _st.Page = selIdx / size;   // lần vẽ đầu: mở đúng trang của dòng đang chọn
        _pendingJump = false;
        _st.Page = Math.Clamp(_st.Page, 0, pages - 1);
        var shown = pages == 1 ? rows : rows.Skip(_st.Page * size).Take(size).ToList();
        _dg.ItemsSource = shown;
        var keep = _isSelected is not null ? shown.FindIndex(r => _isSelected(r.Tag)) : sel is null ? -1 : shown.IndexOf(sel);
        if (keep >= 0) _dg.SelectedIndex = keep;
        _pager.IsVisible = rows.Count > 25;
        _prev.IsEnabled = _st.Page > 0; _next.IsEnabled = _st.Page < pages - 1;
        _pageText.Text = pages == 1 ? $"{rows.Count} dòng" : $"Trang {_st.Page + 1} / {pages} · dòng {_st.Page * size + 1}–{Math.Min(rows.Count, (_st.Page + 1) * size)}";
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
            // Cùng quy tắc với dòng Cộng của tệp xuất (ReportExporter): bỏ dòng tổng hợp sẵn, cột tồn lũy kế / % / tối đa / số ngày; không cộng lẫn ĐVT (hoặc cột khóa của báo cáo)
            _sum.Text = _export is null ? "" : ReportExporter.TotalText(_export(rows));
            _sum.IsVisible = _sum.Text.Length > 0;
        }
    }

    /// <summary>Bảng danh sách (chưa có tên): lấy tiêu đề khung chứa bảng, không có thì tên màn hình.</summary>
    ReportTable Titled(ReportTable t)
    {
        if (t.Title != Ui.ListTitle) return t;
        var title = Avalonia.VisualTree.VisualExtensions.GetVisualAncestors(View).OfType<StackPanel>()
            .Select(p => p.Children.OfType<TextBlock>().FirstOrDefault(b => b.Classes.Contains("card-title"))?.Text).FirstOrDefault(x => x is not null)
            ?? App.Main.CurrentScreen?.Title ?? t.Title;
        return t with { Title = title };
    }

    bool _pendingJump = true;

    // ---------- Ẩn / hiện cột ----------
    void OpenColumns(Control anchor)
    {
        var list = new StackPanel { Spacing = 2 };
        for (var c = 0; c < _headers.Count; c++)
        {
            var idx = c;
            var cb = new CheckBox { Content = _headers[c], IsChecked = !_st.Hidden.Contains(c), IsEnabled = c > 0 };   // cột đầu (mã) luôn hiện
            cb.IsCheckedChanged += (_, _) =>
            {
                if (cb.IsChecked == true) _st.Hidden.Remove(idx); else _st.Hidden.Add(idx);
                _st.UserSet.Add(idx);
                _dg.Columns[idx].IsVisible = cb.IsChecked == true;
            };
            list.Children.Add(cb);
        }
        var reset = Ui.Btn("Hiện tất cả cột", () => { _st.Hidden.Clear(); for (var c = 0; c < _headers.Count; c++) _st.UserSet.Add(c); for (var c = 0; c < _dg.Columns.Count; c++) _dg.Columns[c].IsVisible = true; foreach (var cb in list.Children.OfType<CheckBox>()) cb.IsChecked = true; });
        var fl = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft, Content = new StackPanel { Spacing = 8, Width = 260, Children = {
            Ui.Text("Ẩn / hiện cột", null, true), new ScrollViewer { MaxHeight = 360, Content = list }, reset } } };
        fl.ShowAt(anchor);
    }

    static readonly Avalonia.Data.Converters.FuncValueConverter<string?, IBrush> NegConv = new(t => t is { Length: > 1 } s && s[0] == '-' && char.IsDigit(s[1]) ? Ui.Bad : Ui.Ink);

    // ---------- Ô trạng thái dạng nhãn màu ----------
    static bool IsStatusHeader(string h) => h is "Trạng thái" or "Mức tồn" or "Tình trạng" or "Kết luận" || h.StartsWith("Trạng thái", StringComparison.Ordinal);

    /// <summary>Loại trạng thái theo chữ: bad (thiếu / hết / hủy), warn (nháp / thừa / vượt), ok (đủ / đã xác nhận / bình thường), muted.</summary>
    public static string StatusKind(string? t)
    {
        t = (t ?? "").Trim();
        if (t.Length == 0) return "";
        string[] bad = { "THIẾU", "Thiếu", "Hết hàng", "Cấp thiếu", "CHƯA ĐỦ", "Đã hủy", "Quá hạn", "Tổ đang thiếu", "Cần xử lý" };
        string[] warn = { "Sắp hết", "Sắp đến hạn", "Tổ đang dư", "Có hao hụt", "Nháp", "THỪA", "Dư", "Vượt", "Cấp thừa", "Chờ", "Lưu ý", "Đang cấp" };
        string[] ok = { "ĐỦ", "Đủ", "Đã xác nhận", "Bình thường", "Đang dùng", "Cân đối", "Hoàn thành", "Đã cấp đủ", "Sẵn sàng" };
        return bad.Any(x => t.StartsWith(x, StringComparison.Ordinal)) ? "bad" : warn.Any(x => t.StartsWith(x, StringComparison.Ordinal)) ? "warn" : ok.Any(x => t.StartsWith(x, StringComparison.Ordinal)) ? "ok" : "muted";
    }

    static FuncDataTemplate<GridRow> BadgeTemplate(int idx) => new((_, _) =>
    {
        var conv = new Avalonia.Data.Converters.FuncValueConverter<string?, IBrush>(t => StatusKind(t) switch { "bad" => Ui.BadSoft, "warn" => Ui.WarnSoft, "ok" => Ui.OkSoft, "muted" => Ui.Surface2, _ => Brushes.Transparent });
        var fg = new Avalonia.Data.Converters.FuncValueConverter<string?, IBrush>(t => StatusKind(t) switch { "bad" => Ui.Bad, "warn" => Ui.Warn, "ok" => Ui.Ok, _ => Ui.Muted });
        return new Border
        {
            [!Border.BackgroundProperty] = new Binding($"C[{idx}]") { Converter = conv },
            CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 2), Margin = new Thickness(6, 2), HorizontalAlignment = HorizontalAlignment.Left, MinHeight = 20, VerticalAlignment = VerticalAlignment.Center,
            [!ToolTip.TipProperty] = new Binding($"C[{idx}]"),
            Child = new TextBlock { [!TextBlock.TextProperty] = new Binding($"C[{idx}]"), [!TextBlock.ForegroundProperty] = new Binding($"C[{idx}]") { Converter = fg }, FontSize = 12, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis }
        };
    });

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
