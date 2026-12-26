using Avalonia.Controls;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

public sealed class GridScreen : Screen
{
    public override string Title => "Lưới size";
    public override string Subtitle => "Khai báo một lần, dùng chung cho mọi khách hàng và mã hàng. Size quần áo trẻ em/đồng phục: chọn kiểu Vóc × Chiều cao, nhập dải vóc và dải chiều cao rồi tích các ô có size – mã size tự sinh đúng quy tắc Vóc/Chiều cao (vd. 110/56). Lưới đang dùng: chỉ THÊM được size mới (chọn lưới trong danh sách); size đã có không xóa, không đổi.";
    SizeGridRow? _sel;
    // UX-06 (mục 78): kiểu lưới mặc định theo lưới khai gần nhất; máy chưa có lưới nào thì Size chữ (S, M, L…) – kiểu phổ biến
    bool _matrix = App.X.Q.Grids().OrderByDescending(g => g.Id).FirstOrDefault() is { } last && App.X.Cat.GridItems(last.Id).Any(i => i.IsMatrix);
    string _code = "", _name = "", _vocText = "", _caoText = "", _list = "", _addVoc = "", _addCao = "", _addList = "";
    List<string> _vocs = new(), _caos = new();
    readonly HashSet<string> _on = new();

    protected override Control Build()
    {
        var code = Ui.Input(140, "Mã lưới", _code); code.TextChanged += (_, _) => _code = code.Text ?? "";
        var name = Ui.Input(220, "Tên lưới", _name); name.TextChanged += (_, _) => _name = name.Text ?? "";
        var modeRow = new WrapPanel();
        var grp_gm = Ui.Group("gm");
        foreach (var (m, label) in new[] { (true, "Vóc × Chiều cao (ma trận)"), (false, "Size chữ (S, M, L…)") })
        {
            var rb = new RadioButton { Content = label, GroupName = grp_gm, IsChecked = _matrix == m, Margin = new Avalonia.Thickness(0, 0, 16, 0) };
            rb.IsCheckedChanged += (_, _) => { if (rb.IsChecked == true && _matrix != m) { _matrix = m; Reload(); } };
            modeRow.Children.Add(rb);
        }
        List<SizeItem> Items() => _matrix
            ? SizeRules.Matrix(_vocs, _caos, (v, h) => _on.Contains(SizeRules.Code(v, h)))
            : SizeRules.ParseList(_list);
        Control body;
        if (_matrix)
        {
            var voc = Ui.Input(260, "vd. 100-150/10 hoặc 100; 110; 120", _vocText); voc.TextChanged += (_, _) => _vocText = voc.Text ?? "";
            var cao = Ui.Input(260, "vd. 52-68/4 hoặc 52; 56; 60", _caoText); cao.TextChanged += (_, _) => _caoText = cao.Text ?? "";
            body = Ui.Col(
                Ui.Row(Ui.Label("Dải vóc", true), voc, Ui.Label("Dải chiều cao", true), cao,
                    Ui.Btn("Tạo ma trận", () => Ui.Try(() =>
                    {
                        _vocs = SizeRules.ParseAxis(_vocText, "Vóc"); _caos = SizeRules.ParseAxis(_caoText, "Chiều cao");
                        _on.Clear(); foreach (var v in _vocs) foreach (var h in _caos) _on.Add(SizeRules.Code(v, h));
                        Reload();
                    }, "Đã tạo ma trận: bỏ tích các ô không có size."))),
                Ui.Hint("Dải viết từ-đến/bước (110-150/10 = 110, 120, 130, 140, 150) hoặc liệt kê cách nhau bằng dấu chấm phẩy. Vóc dạng khoảng ghi không có /bước, vd. 80-84; 88-92 (size 80-84/146). Sau khi tạo ma trận, bỏ tích ô nào không sản xuất; bấm tên hàng/cột để tích hoặc bỏ cả hàng/cột."),
                _vocs.Count == 0 ? null : MatrixPicker());
        }
        else
        {
            var sizes = Ui.Input(460, "Ví dụ: 110/56; 110/60; 120/60 hoặc S; M; L; XL", _list); sizes.TextChanged += (_, _) => _list = sizes.Text ?? "";
            body = Ui.Col(Ui.Row(Ui.Label("Các size", true), sizes),
                Ui.Hint("Phân cách size bằng dấu chấm phẩy, theo đúng thứ tự muốn hiển thị. Size dạng Vóc/Chiều cao (110/56) tự tách thành Vóc 110, Chiều cao 56 – nên dùng kiểu ma trận."));
        }
        string Preview() { try { var it = Items(); SizeRules.Validate(it); return $"{it.Count} size: {string.Join(", ", it.Select(i => i.Code))}"; } catch (BusinessException ex) { return ex.Message.Split('\n')[0]; } }
        return Ui.Col(
            ReadOnlyNote("Lưới size"), AdminOnly(Ui.Col(
            Ui.Card("Khai báo lưới size",
                Ui.Row(Ui.Label("Mã", true), code, Ui.Label("Tên", true), name),
                Ui.Row(Ui.Label("Kiểu size", true), modeRow),
                body,
                _matrix && _vocs.Count == 0 ? null : Ui.Text("Sẽ lưu " + Preview(), Ui.Muted),
                Ui.Row(
                    Ui.Btn("Lưu lưới mới", () => Ui.Try(() =>
                    {
                        X.Cat.AddGrid(_code.Trim(), _name.Trim(), Items().Select(i => (i.Code, i.Voc, i.Cao)));
                        _code = _name = _vocText = _caoText = _list = ""; _vocs.Clear(); _caos.Clear(); _on.Clear(); Reload();
                    }, "Đã lưu lưới size."), primary: true),
                    Ui.Btn("Sao chép lưới đang chọn thành lưới mới (mã, tên ở trên)", () => Ui.Try(() =>
                    {
                        if (_sel is null) throw new BusinessException("Chọn một lưới trong danh sách.");
                        X.Cat.CopyGrid(_sel.Id, Ui.Req(code, "mã lưới mới"), Ui.Req(name, "tên lưới mới")); Reload();
                    }, "Đã sao chép lưới.")),
                    Ui.Btn("Ngừng sử dụng / Dùng lại", () => Ui.Try(() =>
                    {
                        if (_sel is null) throw new BusinessException("Chọn một lưới trong danh sách.");
                        X.Cat.SetGridActive(_sel.Id, !_sel.Active); Reload();
                    }, "Đã cập nhật trạng thái.")),
                    Dialog.DeleteBtn("Xóa lưới đang chọn", () => _sel is null ? null : $"lưới size {_sel.Code}", () => X.Delete.DeleteGrid(_sel!.Id), () => { _sel = null; Reload(); }))))),
            Ui.Card("Danh sách lưới size (chọn để sửa / thêm size)", Ui.SearchList("grids", X.Q.Grids(), new (string, Func<SizeGridRow, string>, bool)[]
            {
                ("Mã", g => g.Code, false), ("Tên", g => g.Name, false), ("Các size", g => g.Sizes, false),
                ("Tình trạng", g => g.Used ? "Đã dùng – chỉ thêm size" : "Chưa dùng", false), ("Trạng thái", g => g.Active ? "Đang dùng" : "Ngừng sử dụng", false)
            }, g => { if (g is not null && g.Id != _sel?.Id) { _sel = g; Reload(); } }, 300, g => g.Id == _sel?.Id)),
            _sel is null ? null : Ui.Card($"Cấu trúc lưới {_sel.Code}", View(X.Cat.GridItems(_sel.Id))),
            _sel is null ? null : AdminOnly(AddCard(_sel)));
    }

    /// <summary>Thêm size vào lưới đang chọn (kể cả lưới đang dùng): lưới ma trận nhập vóc × chiều cao, lưới size chữ nhập danh sách.</summary>
    Control AddCard(SizeGridRow g)
    {
        var have = X.Cat.GridItems(g.Id);
        var matrix = have.Count > 0 && have.All(i => i.IsMatrix);
        List<string> New()
        {
            if (!matrix) return SizeRules.ParseList(_addList).Select(i => i.Code).ToList();
            var vs = SizeRules.ParseAxis(_addVoc, "Vóc"); var hs = SizeRules.ParseAxis(_addCao, "Chiều cao");
            return vs.SelectMany(v => hs.Select(h => SizeRules.Code(v, h))).Where(code => have.All(i => !string.Equals(i.Code, code, StringComparison.OrdinalIgnoreCase))).ToList();
        }
        var preview = new TextBlock { Foreground = Ui.Muted, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        void Show() { try { var n = New(); preview.Text = n.Count == 0 ? "Không có size mới (đã có trong lưới)." : $"Sẽ thêm {n.Count} size: {string.Join(", ", n)}"; } catch (BusinessException ex) { preview.Text = ex.Message; } }
        Control inputs;
        if (matrix)
        {
            var v = Ui.Input(260, "vd. 112-116 hoặc 140; 150", _addVoc); v.TextChanged += (_, _) => { _addVoc = v.Text ?? ""; Show(); };
            var h = Ui.Input(260, "vd. 146-152; 158-164", _addCao); h.TextChanged += (_, _) => { _addCao = h.Text ?? ""; Show(); };
            inputs = Ui.Row(Ui.Label("Vóc", true), v, Ui.Label("Chiều cao", true), h);
        }
        else
        {
            var l = Ui.Input(360, "vd. XS; 3XL", _addList); l.TextChanged += (_, _) => { _addList = l.Text ?? ""; Show(); };
            inputs = Ui.Row(Ui.Label("Size thêm", true), l);
        }
        if (matrix ? _addVoc.Length + _addCao.Length > 0 : _addList.Length > 0) Show();
        return Ui.Card($"Thêm size vào lưới {g.Code}",
            g.Used ? Ui.Banner("Lưới đang dùng: chỉ thêm được size mới. Size đã có không xóa, không đổi. Đơn đã lập muốn đặt size mới: Điều chỉnh đơn.", "info") : null,
            inputs,
            matrix ? Ui.Hint("Sinh mọi tổ hợp vóc × chiều cao chưa có trong lưới (vd. thêm vóc mới cho mọi chiều cao đang có: ghi đủ các chiều cao). Dải số viết 110-150/10; vóc dạng khoảng ghi 80-84.") : null,
            preview,
            Ui.Row(Ui.Btn("Thêm size", () => Ui.Try(() =>
            {
                var n = New();
                if (n.Count == 0) throw new BusinessException("Không có size mới để thêm.");
                X.Cat.AddGridItems(g.Id, n);
                _addVoc = _addCao = _addList = ""; Reload();
                App.Main.Status($"Đã thêm {n.Count} size vào lưới {g.Code}.", "ok");
            }), primary: true)));
    }

    /// <summary>Ma trận tích chọn: hàng = vóc, cột = chiều cao. Bấm tiêu đề hàng/cột để đảo cả hàng/cột.</summary>
    Control MatrixPicker()
    {
        var g = new Grid();
        for (var i = 0; i <= _caos.Count; i++) g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        for (var i = 0; i <= _vocs.Count; i++) g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        void Put(Control c, int r, int col) { c.Margin = new Avalonia.Thickness(0, 1, 6, 1); Grid.SetRow(c, r); Grid.SetColumn(c, col); g.Children.Add(c); }
        void Toggle(IEnumerable<string> codes) { var l = codes.ToList(); var all = l.All(_on.Contains); foreach (var x in l) { if (all) _on.Remove(x); else _on.Add(x); } Reload(); }
        Put(Ui.Text("Vóc \\ Cao", Ui.Muted, true), 0, 0);
        for (var c = 0; c < _caos.Count; c++) { var h = _caos[c]; Put(Ui.Btn(h, () => Toggle(_vocs.Select(v => SizeRules.Code(v, h)))), 0, c + 1); }
        for (var r = 0; r < _vocs.Count; r++)
        {
            var v = _vocs[r];
            Put(Ui.Btn(v, () => Toggle(_caos.Select(h => SizeRules.Code(v, h)))), r + 1, 0);
            for (var c = 0; c < _caos.Count; c++)
            {
                var code = SizeRules.Code(v, _caos[c]);
                var cb = new CheckBox { Content = new TextBlock { Text = code, FontSize = 12 }, IsChecked = _on.Contains(code), MinWidth = 86 };
                cb.IsCheckedChanged += (_, _) => { if (cb.IsChecked == true) _on.Add(code); else _on.Remove(code); Reload(); };
                Put(cb, r + 1, c + 1);
            }
        }
        return Ui.Col(new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, Content = g },
            Ui.Row(Ui.Btn("Chọn tất cả", () => { foreach (var v in _vocs) foreach (var h in _caos) _on.Add(SizeRules.Code(v, h)); Reload(); }),
                Ui.Btn("Bỏ chọn tất cả", () => { _on.Clear(); Reload(); })));
    }

    /// <summary>Xem cấu trúc lưới: ma trận nếu là Vóc/Chiều cao, ngược lại là danh sách.</summary>
    static Control View(List<SizeItem> items)
    {
        if (!items.All(i => i.IsMatrix)) return Ui.Text(string.Join(", ", items.Select(i => i.Code)));
        var vocs = items.Select(i => i.Voc!).Distinct().ToList(); var caos = items.Select(i => i.Cao!).Distinct().OrderBy(x => decimal.TryParse(x, out var d) ? d : decimal.MaxValue).ToList();
        var t = new ReportTable("", Array.Empty<string>(), new[] { "Vóc \\ Cao" }.Concat(caos).ToList(),
            vocs.Select(v => new object?[] { v }.Concat(caos.Select(h => (object?)(items.Any(i => i.Voc == v && i.Cao == h) ? SizeRules.Code(v, h) : "—"))).ToArray()).ToList());
        return Ui.Col(Ui.Table(t, maxHeight: 360), Ui.Hint($"{items.Count} size."));
    }
}
