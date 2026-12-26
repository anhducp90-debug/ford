using Avalonia.Controls;
using Avalonia.Layout;
using QuanLyNPL.Core;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

public sealed class BomScreen : Screen
{
    public override string Title => "BOM & định mức";
    public override string Subtitle => "Chọn mã hàng, loại BOM và phạm vi. Tổ cắt, Sản xuất: theo bộ hoặc theo chủng loại; Đóng gói: luôn theo bộ. Đổi định mức thì tạo phiên bản mới; đơn hàng dùng phiên bản hiệu lực tại ngày lập đơn.";

    long? _prod; BomType _type = BomType.ToCat; bool _perSet; long? _variant; long? _version; long? _copyFrom;
    long? _editFor;
    
    static readonly (BomType t, string label)[] Types = { (BomType.ToCat, "Tổ cắt"), (BomType.SanXuat, "Sản xuất"), (BomType.DongGoi, "Đóng gói") };

    public BomScreen(long? productId = null) { _prod = productId; }

    protected override Control Build()
    {
        var prods = Opts.Products();
        _prod ??= prods.FirstOrDefault()?.Value;
        var prodCb = Ui.Combo(prods, _prod, 340, v => { _prod = v; _variant = null; _version = null; _copyFrom = null; Reload(); });
        if (_prod is null) return Ui.Col(Ui.Row(Ui.Label("Mã hàng", true), prodCb), Ui.Banner("Chưa có mã hàng. Khai báo mã hàng và chủng loại trước.", "warn"));
        var p = X.Q.Products().Single(x => x.Id == _prod);
        var variants = X.Q.Variants(p.Id);
        if (_type == BomType.DongGoi) _perSet = true;
        if (!_perSet && (_variant is null || variants.All(v => v.Id != _variant))) _variant = variants.FirstOrDefault()?.Id;
        var sizes = X.Q.ProductSizes(p.Id);
        var allBoms = X.Q.Boms(p.Id);
        var code = BomTypes.Code(_type);

        // Loại BOM / phạm vi
        var typeRow = new WrapPanel();
        typeRow.Children.Add(Ui.Label("Loại BOM", true));
        var grp_bt = Ui.Group("bt");
        foreach (var (t, label) in Types)
        {
            var rb = new RadioButton { Content = label, GroupName = grp_bt, IsChecked = _type == t, Margin = new Avalonia.Thickness(6, 0, 10, 0) };
            rb.IsCheckedChanged += (_, _) => { if (rb.IsChecked == true && _type != t) { _type = t; _version = null; Reload(); } };
            typeRow.Children.Add(rb);
        }
        var scopeRow = new WrapPanel();
        scopeRow.Children.Add(Ui.Label("Phạm vi", true));
        var scGroup = Ui.Group("sc");
        var rbSet = new RadioButton { Content = "Theo bộ", GroupName = scGroup, IsChecked = _perSet, Margin = new Avalonia.Thickness(6, 0, 10, 0) };
        var rbVar = new RadioButton { Content = "Theo chủng loại", GroupName = scGroup, IsChecked = !_perSet, IsEnabled = _type != BomType.DongGoi, Margin = new Avalonia.Thickness(6, 0, 10, 0) };
        rbSet.IsCheckedChanged += (_, _) => { if (rbSet.IsChecked == true && !_perSet) { _perSet = true; _version = null; Reload(); } };
        rbVar.IsCheckedChanged += (_, _) => { if (rbVar.IsChecked == true && _perSet) { _perSet = false; _version = null; Reload(); } };
        scopeRow.Children.Add(rbSet); scopeRow.Children.Add(rbVar);
        if (!_perSet) scopeRow.Children.Add(Ui.Combo(variants.Select(v => new Opt<long?>($"{v.Code} – {v.Name}", v.Id)), _variant, 240, v => { _variant = v; _version = null; Reload(); }));
        if (_type == BomType.DongGoi) scopeRow.Children.Add(Ui.Hint("BOM đóng gói luôn tính theo bộ."));

        var sameCust = X.Q.Products(p.CustomerId).Where(x => x.Id != p.Id && x.VariantCount > 0).Select(x => new Opt<long?>($"{x.Code} – {x.Name}", x.Id)).ToList();
        _copyFrom ??= sameCust.FirstOrDefault()?.Value;
        var head = Ui.Card(null,
            Ui.Row(Ui.Label("Mã hàng", true), prodCb, Ui.Chip("Khách hàng: " + p.CustomerCode, "muted"), Ui.Chip(sizes.Count <= 12 ? "Size: " + string.Join(", ", sizes) : $"{sizes.Count} size: {sizes.First()} … {sizes.Last()}", "muted"),
                Ui.Btn("Xem định mức một bộ", () => App.Main.Open("Định mức một bộ", new ReportScreen("norm") { ProductId = p.Id }))),
            sameCust.Count == 0 || !Edition.CanDeclareNpl ? null : Ui.Row(Ui.Label("Chép toàn bộ BOM từ mã hàng"), Ui.Combo(sameCust, _copyFrom, 300, v => _copyFrom = v),
                Ui.BtnAsync("Chép BOM", async () =>
                {
                    var from = _copyFrom ?? throw new BusinessException("Chọn mã hàng nguồn.");
                    if (!await Dialog.Confirm("Chép BOM", $"Chép phiên bản mới nhất của mọi BOM từ mã hàng nguồn sang {p.Code}? BOM theo chủng loại ghép theo MÃ chủng loại; mỗi BOM đích có thêm một phiên bản mới (không xóa phiên bản cũ).", "Chép BOM")) return;
                    var (n, notes) = X.Bom.CopyFromProduct(from, p.Id, DateTime.Now);
                    _version = null; _editFor = null; Reload();
                    if (notes.Count > 0) await Dialog.Info("Đã chép BOM", $"Đã chép {n} BOM.\n" + string.Join("\n", notes));
                    App.Main.Status($"Đã chép {n} BOM sang {p.Code}.", "ok");
                }), Ui.Hint("Cùng khách hàng; size không có ở lưới đích được bỏ và báo lại.")),
            typeRow, scopeRow,
            Ui.Hint(_perSet ? "Số lượng tính theo số bộ; định mức nhập cho 1 bộ." : "Số lượng tính theo số sản phẩm của chủng loại; định mức nhập cho 1 sản phẩm."));

        // BOM hiện tại hoặc xung đột
        long? bomId = _perSet ? X.Bom.FindSet(p.Id, _type) : _variant is long vid ? X.Bom.Find(vid, _type) : null;
        string? conflict = null;
        if (_perSet && allBoms.Any(b => b.Type == code && !b.PerSet)) conflict = $"Mã hàng đã có BOM {BomTypes.Label(_type)} theo chủng loại.";
        if (!_perSet && allBoms.Any(b => b.Type == code && b.PerSet)) conflict = $"Mã hàng đã có BOM {BomTypes.Label(_type)} theo bộ.";

        Control body;
        if (conflict is not null) body = Ui.Banner(conflict + " Một loại BOM chỉ khai báo theo bộ hoặc theo chủng loại để không tính trùng.", "warn");
        else if (!_perSet && _variant is null) body = Ui.Banner("Mã hàng chưa có chủng loại. Khai báo chủng loại trước.", "warn");
        else if (bomId is null && !Edition.CanDeclareNpl)
            body = Ui.Banner($"Mã hàng chưa có BOM {BomTypes.Label(_type)} {(_perSet ? "theo bộ" : "cho chủng loại này")} – BOM nhận từ gói cấu hình của nhà cung cấp.", "info");
        else if (bomId is null)
            body = Ui.Card(null, Ui.Banner($"Chưa có BOM {BomTypes.Label(_type)} {(_perSet ? "theo bộ" : "cho chủng loại " + variants.First(v => v.Id == _variant).Code)}.", "warn"),
                Ui.Row(Ui.Btn("Tạo BOM", () => Ui.Try(() =>
                {
                    if (_perSet) X.Bom.CreateSetBom(p.Id, _type); else X.Bom.CreateBom(_variant!.Value, _type);
                    Reload();
                }, "Đã tạo BOM. Nhập định mức rồi lưu phiên bản đầu tiên."), primary: true)));
        else body = BomBody(bomId.Value, p, sizes);

        var overview = Ui.Card("Các BOM của mã hàng",
            Ui.List(allBoms, new (string, Func<BomRow, string>, bool)[]
            {
                ("BOM", b => b.Name, false), ("Loại", b => b.Type switch { "TO_CAT" => "Tổ cắt", "SAN_XUAT" => "Sản xuất", "DONG_GOI" => "Đóng gói", _ => b.Type }, false),
                ("Phạm vi", b => b.PerSet ? "Theo bộ" : b.VariantCode.Length > 0 ? "Chủng loại " + b.VariantCode : "Cả mã hàng (cũ)", false), ("Số phiên bản", b => b.VersionCount.ToString(), true)
            }, maxHeight: 260));
        return Ui.Col(head, body, overview);
    }

    /// <summary>Một dòng định mức trên màn khai báo – đúng các cột của file mẫu.</summary>
    public sealed class LineEdit
    {
        public string? Mat; public string Sizes = "*"; public string Qty = ""; public string Dim = ""; public string Unit = ""; public string Part = ""; public string Waste = "";
        public bool Empty => string.IsNullOrEmpty(Mat) && Qty.Trim().Length == 0 && Dim.Trim().Length == 0 && Part.Trim().Length == 0;
    }
    readonly List<LineEdit> _lines = new();
    string _flt = ""; int _page; bool _showResolved;
    string? _viewSize;      // lưới lớn: xem định mức theo một size
    const int PageSize = 20;
    /// <summary>
    /// Dán nhiều dòng từ Excel vào bảng BOM (cột như file mẫu: Mã NPL | Size code | Số lượng | Kích thước | Đơn vị KT | Vị trí | Hao hụt %),
    /// ghi đè từ dòng đang đứng, thiếu dòng thì thêm. Bỏ dòng tiêu đề; mã ngắn tự khớp mã có tiền tố khách hàng. Trả về số dòng và mã không tìm thấy.
    /// </summary>
    public static (int filled, List<string> unknown) ApplyPaste(List<LineEdit> lines, int start, string text, IList<Opt<string>> mats)
    {
        var rows = Paste.Parse(text); var unknown = new List<string>(); var n = 0; var at = Math.Max(0, start);
        foreach (var r in rows)
        {
            var o = r.Length >= 9 ? 2 : 0;   // dán từ file mẫu mới: cột 2, 3 = Tên NPL, ĐVT tồn (chỉ đối chiếu)
            string C(int i) => (i == 0 ? 0 : i + o) is var k && k < r.Length ? r[k].Trim() : "";
            if (C(0).StartsWith("Mã", StringComparison.OrdinalIgnoreCase) || C(0).Length == 0) continue;   // tiêu đề / dòng trống
            var m = mats.FirstOrDefault(o => string.Equals(o.Value, C(0), StringComparison.OrdinalIgnoreCase))
                    ?? mats.FirstOrDefault(o => o.Value.EndsWith("-" + C(0), StringComparison.OrdinalIgnoreCase));
            if (m is null) unknown.Add(C(0));
            while (at >= lines.Count) lines.Add(new LineEdit());
            var l = lines[at++];
            l.Mat = m?.Value; l.Sizes = C(1).Length > 0 ? C(1) : "*"; l.Qty = C(2); l.Dim = C(3);
            var u = C(4).ToLowerInvariant(); l.Unit = BomFlat.DimUnits.Contains(u) ? u : "";
            l.Part = C(5); l.Waste = C(6); n++;
        }
        return (n, unknown);
    }

    static readonly List<Opt<string>> UnitOpts = new[] { "" }.Concat(BomFlat.DimUnits).Select(u => new Opt<string>(u.Length == 0 ? "(không)" : u, u)).ToList();

    void LoadLines(long? versionId)
    {
        _lines.Clear(); _flt = ""; _page = 0;
        if (versionId is long v)
            foreach (var r in BomFlat.FromVersion(X.C, v))
                _lines.Add(new LineEdit { Mat = r.Material, Sizes = r.Sizes, Qty = Ui.N(r.Qty), Dim = r.Dim is decimal d ? Ui.N(d) : "", Unit = r.DimUnit ?? "", Part = r.Part, Waste = r.Waste == 0 ? "" : Ui.N(r.Waste) });
    }

    Control BomBody(long bomId, ProductRow p, List<string> sizes)
    {
        var versions = X.Q.BomVersions(bomId);
        if (_version is null || versions.All(v => v.Id != _version)) _version = versions.FirstOrDefault()?.Id;
        if (_editFor != bomId) { LoadLines(_version); _editFor = bomId; }
        if (_lines.Count == 0) _lines.Add(new LineEdit());
        var info = X.Bom.Info(bomId);
        var mats = Opts.Materials(p.CustomerId);
        var per = info.PerSet ? "bộ" : "sản phẩm";

        Control? resolved = null;
        if (_version is long vv)
        {
            var exp = new Expander { Header = "Xem định mức đã tra theo size (ưu tiên size → V:vóc → C:chiều cao → *)", IsExpanded = _showResolved, HorizontalAlignment = HorizontalAlignment.Stretch };
            if (_showResolved) exp.Content = ResolvedView(vv, sizes);
            exp.PropertyChanged += (_, e) =>
            {
                if (e.Property != Expander.IsExpandedProperty) return;
                _showResolved = exp.IsExpanded;
                if (exp.IsExpanded && exp.Content is null) exp.Content = ResolvedView(vv, sizes);
            };
            resolved = exp;
        }
        return Ui.Col(
            Ui.Card($"{info.Name}",
                versions.Count == 0 ? Ui.Banner("BOM chưa có phiên bản nào: khai báo định mức ở dưới (hoặc nhập Excel) rồi lưu phiên bản.", "warn")
                : Ui.Row(Ui.Label("Phiên bản"), Ui.Combo(versions.Select(v => new Opt<long?>($"v{v.No} – {Ui.DT(v.CreatedAt)}", v.Id)), _version, 240, v => { _version = v; LoadLines(v); Reload(); }),
                    NplOnly(Dialog.DeleteBtn("Xóa phiên bản đang xem", () => _version is long vx ? $"phiên bản v{versions.First(v => v.Id == vx).No} của {info.Name}" : null,
                        () => X.Delete.DeleteBomVersion(_version!.Value), () => { _version = null; _editFor = null; Reload(); })),
                    NplOnly(Dialog.DeleteBtn("Xóa cả BOM này", () => $"BOM {info.Name} (mọi phiên bản)", () => X.Delete.DeleteBom(bomId), () => { _version = null; _editFor = null; Reload(); }))),
                resolved),
            !Edition.CanDeclareNpl ? ReadOnlyLines(bomId, info.Name) : Ui.Card("Khai báo định mức → lưu thành phiên bản mới",
                Ui.Hint($"Mỗi dòng một định mức, đúng như file mẫu: Mã NPL | Size code | Số lượng | Kích thước | Đơn vị kích thước | Vị trí sử dụng | Hao hụt %. Định mức tính cho 1 {per}. " +
                        "Size code: một size (52/182), nhiều size cách nhau bằng ; (50/182;52/182), * = mọi size, V:52 = theo vóc, C:182 = theo chiều cao. " +
                        "Có kích thước: định mức = số lượng × kích thước quy về ĐVT tồn (2 × 29 cm = 0,58 m); không có kích thước: số lượng là định mức theo ĐVT tồn (ke viền 12,97 m; mắt mèo 2 cái). " +
                        $"Một NPL dùng ở nhiều vị trí: mỗi vị trí một dòng. Size không có dòng nào = không dùng. Chỉ chọn NPL của khách hàng {p.CustomerCode}."),
                LinesTable(mats, sizes),
                Ui.Row(
                    Ui.Btn("+ Thêm dòng", () => { _lines.Add(new LineEdit()); _flt = ""; _page = Math.Max(0, (_lines.Count - 1) / PageSize); Reload(); }),
                    Ui.Btn("Lưu phiên bản mới", () => Ui.Try(() =>
                    {
                        var (lines, rows) = Collect();
                        _version = X.Bom.AddVersion(bomId, DateTime.Now, lines, rows);
                        _editFor = null; Reload();
                    }, "Đã lưu phiên bản BOM mới."), primary: true),
                    _version is long v2 ? Ui.Btn("Nạp lại từ phiên bản đang xem", () => { LoadLines(v2); Reload(); App.Main.Status("Đã nạp lại dòng định mức từ phiên bản đang xem (bỏ phần sửa chưa lưu).", "muted"); }) : null,
                    Ui.BtnAsync("Tải file mẫu Excel (kèm định mức hiện có)", async () =>
                    {
                        var path = await Ui.SaveDoc(Ui.KMauExcel, null, null, $"Mau BOM {info.Name}", "xlsx");
                        if (path is null) return;
                        using (var fs = File.Create(path)) BomExcel.WriteTemplate(X.C, bomId, fs);
                        App.Main.Status("Đã lưu file mẫu: " + path, "ok");
                    }),
                    Ui.BtnAsync("Nhập từ Excel → phiên bản mới", async () =>
                    {
                        var path = await Ui.OpenPath("Chọn file BOM", "xlsx", "Bảng tính Excel");
                        if (path is null) return;
                        await using (var fs = ExcelFile.OpenRead(path)) _version = BomExcel.Import(X.Bom, bomId, fs, DateTime.Now);
                        _editFor = null; Reload();
                        App.Main.Status("Đã nhập BOM từ Excel thành phiên bản mới.", "ok");
                    }))));
    }

    /// <summary>Bản Khách hàng: định mức của phiên bản đang xem dạng bảng (lọc kiểu Excel), xuất Excel – không sửa.</summary>
    Control ReadOnlyLines(long bomId, string name)
    {
        var rows = _lines.Where(l => !l.Empty).Select(l => new object?[] { l.Mat, l.Sizes, l.Qty, l.Dim, l.Unit, l.Part, l.Waste }).ToList();
        var t = new ReportTable($"Định mức {name}", Array.Empty<string>(), BomFlat.Headers, rows);
        return Ui.Card("Định mức (chỉ xem – nhận từ gói cấu hình)", ReadOnlyNote("BOM", true),
            Ui.Table(t, maxHeight: 460),
            Ui.Row(Ui.BtnAsync("Xuất Excel định mức (kèm danh sách size, NPL)", async () =>
            {
                var path = await Ui.SaveDoc(Ui.KBaoCao, null, null, $"Dinh muc {name}", "xlsx");
                if (path is null) return;
                using (var fs = File.Create(path)) BomExcel.WriteTemplate(X.C, bomId, fs);
                App.Main.Status("Đã lưu: " + path, "ok");
            })));
    }

    /// <summary>Bảng dòng định mức (lọc + phân trang để màn nhẹ với BOM lớn).</summary>
    Control LinesTable(List<Opt<string>> mats, List<string> sizes)
    {
        var flt = _flt.Trim();
        var shown = _lines.Select((l, i) => (l, i)).Where(x => flt.Length == 0 || (x.l.Mat ?? "").Contains(flt, StringComparison.CurrentCultureIgnoreCase)
            || x.l.Part.Contains(flt, StringComparison.CurrentCultureIgnoreCase) || x.l.Sizes.Contains(flt, StringComparison.CurrentCultureIgnoreCase)).ToList();
        var pages = Math.Max(1, (shown.Count + PageSize - 1) / PageSize);
        _page = Math.Clamp(_page, 0, pages - 1);
        var box = Ui.Input(240, "Lọc: mã NPL, vị trí, size…", _flt);
        box.KeyUp += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) { _flt = box.Text ?? ""; _page = 0; Reload(); } };
        box.LostFocus += (_, _) => { if ((box.Text ?? "") != _flt) { _flt = box.Text ?? ""; _page = 0; Reload(); } };
        var bar = Ui.Row(box, Ui.Text($"{_lines.Count(l => !l.Empty)} dòng định mức" + (flt.Length > 0 ? $" · lọc còn {shown.Count}" : ""), Ui.Muted),
            pages <= 1 ? null : Ui.Btn("◀", () => { _page--; Reload(); }),
            pages <= 1 ? null : Ui.Text($"Trang {_page + 1}/{pages}", Ui.Muted),
            pages <= 1 ? null : Ui.Btn("▶", () => { _page++; Reload(); }));

        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,Auto,Auto,Auto,Auto,Auto,Auto") };
        void Put(Control c, int r, int col) { Grid.SetRow(c, r); Grid.SetColumn(c, col); c.Margin = new Avalonia.Thickness(0, 2, 6, 2); g.Children.Add(c); }
        g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        string[] heads = { "#", "Mã NPL", "Size code", "Số lượng", "Kích thước", "Đơn vị KT", "Vị trí sử dụng", "Hao hụt %", "" };
        for (var i = 0; i < heads.Length; i++) Put(Ui.Text(heads[i], Ui.Muted, true), 0, i);
        var row = 1;
        foreach (var (l, idx) in shown.Skip(_page * PageSize).Take(PageSize))
        {
            g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var line = l;
            TextBox In(double w, string wm, string val, Action<string> set, string cls, bool right = false)
            {
                var t = Ui.Input(w, wm, val); t.Classes.Add(cls);
                if (right) t.HorizontalContentAlignment = HorizontalAlignment.Right;
                t.TextChanged += (_, _) => set(t.Text ?? "");
                Paste.Hook(t, text =>
                {   // dán nhiều dòng BOM từ Excel (đủ cột như file mẫu) từ dòng này trở xuống
                    if (Paste.Parse(text).All(r => r.Length < 2)) return false;
                    var (n, unk) = ApplyPaste(_lines, idx, text, mats);
                    Reload();
                    App.Main.Status($"Đã dán {n} dòng định mức từ Excel – kiểm tra rồi Lưu phiên bản mới." + (unk.Count > 0 ? $" Không thấy NPL: {string.Join(", ", unk.Take(8))}" : ""), unk.Count > 0 ? "warn" : "ok");
                    return true;
                });
                return t;
            }
            var mat = Ui.Combo(mats, line.Mat, 230, v => line.Mat = v); mat.Classes.Add("bom-mat");
            var unit = Ui.Combo(UnitOpts, line.Unit, 90, v => line.Unit = v); unit.Classes.Add("bom-unit");
            Put(Ui.Text((idx + 1).ToString(), Ui.Muted), row, 0);
            Put(mat, row, 1);
            Put(In(230, "* hoặc 52/182;54/182", line.Sizes, v => line.Sizes = v, "bom-size"), row, 2);
            Put(In(80, "số lượng", line.Qty, v => line.Qty = v, "bom-qty", true), row, 3);
            Put(In(80, "kích thước", line.Dim, v => line.Dim = v, "bom-dim", true), row, 4);
            Put(unit, row, 5);
            Put(In(170, "vị trí", line.Part, v => line.Part = v, "bom-part"), row, 6);
            Put(In(60, "0", line.Waste, v => line.Waste = v, "bom-waste", true), row, 7);
            Put(Ui.Btn("✕", () => { _lines.Remove(line); Reload(); }, danger: true), row, 8);
            row++;
        }
        return Ui.Col(bar, new ScrollViewer { Content = g, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto },
            Ui.Hint($"Lưới size của mã hàng: {sizes.Count} size ({(sizes.Count <= 12 ? string.Join(", ", sizes) : $"{sizes.First()} … {sizes.Last()}")}); Tải file mẫu có sheet DANH SÁCH SIZE."));
    }

    /// <summary>Đọc bảng dòng → dòng BOM (mỗi size một dòng). Lỗi báo theo số thứ tự dòng (#).</summary>
    (List<BomLineInput> lines, List<int> rows) Collect()
    {
        var errs = new List<string>(); var flat = new List<(int, BomFlatRow)>();
        for (var i = 0; i < _lines.Count; i++)
        {
            var l = _lines[i]; var n = i + 1;
            if (l.Empty) continue;
            if (string.IsNullOrEmpty(l.Mat)) { errs.Add($"Dòng {n}: chưa chọn mã NPL."); continue; }
            if (!Num.TryQty(l.Qty, out var q)) { errs.Add($"Dòng {n} ({l.Mat}): số lượng không phải số."); continue; }
            decimal? d = null;
            if (l.Dim.Trim().Length > 0) { if (Num.TryQty(l.Dim, out var dd)) d = dd; else { errs.Add($"Dòng {n} ({l.Mat}): kích thước không phải số."); continue; } }
            var w = 0m;
            if (l.Waste.Trim().Length > 0 && !Num.TryQty(l.Waste.Replace("%", ""), out w)) { errs.Add($"Dòng {n} ({l.Mat}): hao hụt không phải số."); continue; }
            flat.Add((n, new BomFlatRow(l.Mat!, l.Sizes, q, d, l.Unit.Length > 0 ? l.Unit : null, l.Part, w)));
        }
        var (lines, rows, e2) = BomFlat.ToLines(flat);
        errs.AddRange(e2);
        if (errs.Count > 0) throw new BusinessException(string.Join("\n", errs.Take(30)) + (errs.Count > 30 ? $"\n… và {errs.Count - 30} lỗi khác" : ""));
        return (lines, rows);
    }

    /// <summary>Phiên bản đang xem: ma trận NPL × size đã tra theo ưu tiên, kèm cách khai; ô thiếu tô đỏ.</summary>
    static Control Resolved(long versionId, List<string> sizes)
    {
        var res = App.X.Bom.Resolve(versionId);
        var lines = App.X.Q.BomLines(versionId);
        string How((string m, string part) k)
        {
            var sc = lines.Where(l => l.Material == k.m && l.Part == k.part).Select(l => l.Size).ToList();
            var parts = new List<string>();
            if (sc.Contains("*")) parts.Add("nền");
            if (sc.Any(BomScope.IsVoc)) parts.Add("vóc");
            if (sc.Any(BomScope.IsCao)) parts.Add("chiều cao");
            if (sc.Any(x => x != "*" && !BomScope.IsVoc(x) && !BomScope.IsCao(x))) parts.Add("size");
            return string.Join(" + ", parts);
        }
        var keys = res.Select(r => (m: r.Material, part: r.Part)).Distinct().ToList();
        var multi = keys.GroupBy(k => k.m).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        var headers = new List<string> { "Mã NPL", "Vị trí", "Cách khai", "Hao hụt %" }.Concat(sizes).ToList();
        string Cell((string Material, string Size, decimal? Usage, decimal Waste, string Scope, string Part) c)
        {
            if (c.Usage is not decimal u) return "–";
            var l = lines.FirstOrDefault(x => x.Material == c.Material && x.Part == c.Part && x.Size == c.Scope);
            return l is { Dim: not null } || l is { Qty: not null } ? $"{BomQty.Text(l.Qty, l.Dim, l.DimUnit)} = {Ui.N(u)}" : Ui.N(u);
        }
        var rows = new List<object?[]>();
        foreach (var g in keys.GroupBy(k => k.m))
        {
            foreach (var k in g)
            {
                var cells = new List<object?> { k.m, k.part, How(k), res.First(r => r.Material == k.m && r.Part == k.part).Waste };
                cells.AddRange(sizes.Select(z => (object?)Cell(res.First(r => r.Material == k.m && r.Part == k.part && r.Size == z))));
                rows.Add(cells.ToArray());
            }
            if (multi.Contains(g.Key))
            {   // tổng định mức trước hao hụt của NPL (cộng các vị trí)
                var cells = new List<object?> { g.Key, "= Tổng", "cộng các vị trí", "" };
                cells.AddRange(sizes.Select(z =>
                {
                    var cs = res.Where(r => r.Material == g.Key && r.Size == z).ToList();
                    return (object?)Ui.N(cs.Sum(c => c.Usage ?? 0));
                }));
                rows.Add(cells.ToArray());
            }
        }
        var gaps = res.Count(r => r.Usage is null);
        return Ui.Col(
            gaps > 0 ? Ui.Hint($"Ô \"–\": NPL / vị trí không dùng ở size đó (ô trống khi khai = không dùng, tính 0) – {gaps} ô. Kiểm tra lại nếu ô nào thật ra là quên nhập.") : null,
            Ui.Table(new ReportTable("", Array.Empty<string>(), headers, rows), maxHeight: 340),
            Ui.Hint("Bảng hiện định mức đã tra cho từng size theo ưu tiên Size → Vóc → Chiều cao → Nền (trong từng vị trí); vị trí khai SL × kích thước hiện \"2 × 28 cm = 0,56\" (theo ĐVT tồn). NPL dùng ở nhiều vị trí có thêm dòng \"= Tổng\" (chưa gồm hao hụt)."));
    }

    /// <summary>Lưới lớn (&gt; 20 size): xem định mức theo từng size + xuất Excel ma trận đầy đủ (bảng 100+ cột làm màn hình rất chậm).</summary>
    Control ResolvedView(long versionId, List<string> sizes)
    {
        if (sizes.Count <= 20) return Resolved(versionId, sizes);
        if (_viewSize is null || !sizes.Contains(_viewSize)) _viewSize = sizes.FirstOrDefault();
        var res = X.Bom.Resolve(versionId).ToDictionary(r => (r.Material, r.Part, r.Size));
        var lines = X.Q.BomLines(versionId).GroupBy(l => (l.Material, l.Part, l.Size)).ToDictionary(g => g.Key, g => g.First());
        string Cell((string Material, string Size, decimal? Usage, decimal Waste, string Scope, string Part) c)
        {
            if (c.Usage is not decimal u) return "–";
            var l = lines.GetValueOrDefault((c.Material, c.Part, c.Scope));
            return l is { Dim: not null } ? $"{BomQty.Text(l.Qty, l.Dim, l.DimUnit)} = {Ui.N(u)}" : Ui.N(u);
        }
        var keys = res.Keys.Select(k => (m: k.Material, part: k.Part)).Distinct().ToList();
        var used = keys.Where(k => res[(k.m, k.part, _viewSize!)].Usage is not null).ToList();
        var rows = used.Select(k =>
        {
            var c = res[(k.m, k.part, _viewSize!)];
            return new object?[] { k.m, k.part, BomScope.Label(c.Scope), c.Waste, Cell(c) };
        }).ToList();
        ReportTable Full() => new($"BOM phiên bản – ma trận đầy đủ", Array.Empty<string>(), new[] { "Mã NPL", "Vị trí" }.Concat(sizes).ToList(),
            keys.Select(k => new object?[] { k.m, k.part }.Concat(sizes.Select(z => (object?)Cell(res[(k.m, k.part, z)]))).ToArray()).ToList());
        return Ui.Col(
            Ui.Row(Ui.Label("Xem định mức ở size"), Ui.Combo(sizes.Select(z => new Opt<string>(z, z)), _viewSize, 160, v => { _viewSize = v; Reload(); }),
                Ui.BtnAsync("Xuất Excel ma trận đầy đủ (mọi size)", () => Ui.Export(Full(), false))),
            Ui.Table(new ReportTable("", Array.Empty<string>(), new[] { "Mã NPL", "Vị trí", "Lấy từ dòng", "Hao hụt %", $"Định mức size {_viewSize}" }, rows), maxHeight: 420),
            Ui.Hint($"Size {_viewSize}: {used.Count} dòng NPL / vị trí có định mức" + (keys.Count > used.Count ? $"; ẩn {keys.Count - used.Count} dòng không dùng ở size này (vd. khóa theo chiều dài khác)" : "") +
                    $". Lưới có {sizes.Count} size nên xem từng size cho nhanh; xuất Excel để xem toàn bộ ma trận NPL × size."));
    }

}

public sealed class OrderScreen : Screen
{
    public override string Title => "Đơn hàng";
    public override string Subtitle => Edition.IsLite ? "Chọn mã hàng (khách hàng tự lấy theo mã hàng), nhập số bộ theo size; chủng loại đặt số lượng khác thì bật \"" + VariantQty.Toggle + "\". Số lượng đơn là giới hạn nhập thành phẩm."
        : "Chọn mã hàng (khách hàng tự lấy theo mã hàng), nhập số bộ theo size. Hệ thống tự phân rã theo chủng loại và chụp cấu hình + phiên bản BOM tại ngày lập đơn.";
    long? _prod; bool _openOnly = true; bool _byVariant;
    readonly Dictionary<string, string> _sets = new();
    readonly Dictionary<(string v, string s), string> _pieces = new();
    OrderImport? _imp; string _impFile = "";

    /// <summary>Mở chi tiết một đơn (màn riêng).</summary>
    public static void OpenDetail(long orderId) => App.Main.Open(OrderDetailScreen.ScreenTitle, new OrderDetailScreen(orderId));

    protected override Control Build()
    {
        var prods = Opts.Products();
        _prod ??= prods.FirstOrDefault()?.Value;
        // Danh sách (chọn một đơn → màn Chi tiết đơn hàng riêng), lập đơn mới, nhập hàng loạt
        return Ui.Col(ListCard(), NewOrderCard(prods), ImportCard());
    }

    Control NewOrderCard(List<Opt<long?>> prods)
    {
        var prodCb = Ui.Combo(prods, _prod, 340, v => { _prod = v; _sets.Clear(); _pieces.Clear(); Reload(); });
        if (_prod is null) return Ui.Card("Lập đơn hàng", Ui.Row(Ui.Label("Mã hàng", true), prodCb), Ui.Banner("Chưa có mã hàng.", "warn"));
        var p = X.Q.Products().Single(x => x.Id == _prod);
        var no = Ui.Input(140, null, X.Q.NextNo("DH"));
        var date = Ui.DateBox(DateTime.Today); var due = Ui.DateBox();
        var items = X.Cat.ProductSizeItems(p.Id);
        var sizes = items.Select(i => i.Code).ToList();
        // Size đặt mà BOM thiếu dữ liệu → cảnh báo ngay khi gõ số bộ (size không đặt thì không cảnh báo)
        var snapNow = X.Orders.BuildSnapshot(p.Id, DateTime.Today);
        var (warnView, warnUpdate) = Edition.IsLite ? SizeMatrix.BomWarning(_sets, new Dictionary<string, List<string>>(), null, "")
            : SizeMatrix.BomWarning(_sets, OrderService.MissingBySize(snapNow, sizes), OrderService.GlobalBomIssues(snapNow),
            "Khai báo BOM cho size đó trước khi cấp phát (lưu đơn vẫn được, nhưng size này chưa cấp phát được).");
        var vars = X.Q.Variants(p.Id);
        var (vqView, vqRefresh) = VariantQty.Panel(vars, sizes, _sets, _pieces, () => _byVariant, on => _byVariant = on);
        var sizesPanel = SizeMatrix.Build(items, _sets, changed: () => { warnUpdate(); vqRefresh(); });
        return Ui.Sheet("Lập đơn hàng", "Đơn mới", "muted",
            Ui.Row(Ui.Label("Mã hàng", true), prodCb, Ui.Chip("Khách hàng: " + p.CustomerCode, "muted")),
            Ui.Row(Ui.Label("Số đơn", true), no, Ui.Label("Ngày đặt", true), date, Ui.Label("Ngày giao dự kiến"), due),
            Ui.Text(items.All(i => i.IsMatrix) ? "Số bộ theo size (hàng = vóc, cột = chiều cao; ô — là size không có trong lưới):" : "Số bộ theo size:", Ui.Muted), warnView, sizesPanel,
            vars.Count > 1 || _byVariant ? vqView : null,
            Ui.Row(Ui.BtnAsync("Lưu đơn", async () =>
            {
                var lines = VariantQty.Lines(sizes, _sets, _pieces, _byVariant);
                var orderDate = date.SelectedDate ?? DateTime.Today;
                // Kiểm tra BOM TRƯỚC khi lưu: thiếu định mức thì hỏi lại (đơn thiếu dữ liệu sẽ không cấp phát được)
                var snapAt = X.Orders.BuildSnapshot(p.Id, orderDate);
                var preview = OrderService.Calculate(snapAt, lines);
                var notes = OrderService.PieceNotes(snapAt, lines);
                if (!Edition.IsLite && notes.Count > 0 && !await Dialog.Confirm("Số chiếc lệch số bộ", string.Join("\n", notes) + "\n\nVẫn lưu đơn?", "Vẫn lưu đơn")) return;
                if (!Edition.IsLite && lines.Count > 0 && !preview.IsComplete && !await Dialog.Confirm("BOM chưa đủ cho đơn này",
                        "Đơn sẽ ở trạng thái CHƯA ĐỦ DỮ LIỆU và chưa cấp phát được:\n" + string.Join("\n", preview.Issues.Select(i => "  • " + i.Message).Distinct().Take(12)) +
                        (preview.Issues.Count > 12 ? "\n  …" : "") + "\n\nNên khai báo đủ BOM trước. Vẫn lưu đơn?", "Vẫn lưu đơn")) return;
                var id = X.Orders.CreateOrder(p.Id, Ui.Req(no, "số đơn"), orderDate, lines, due.SelectedDate);
                _sets.Clear(); _pieces.Clear(); _byVariant = false;
                OpenDetail(id);
                App.Main.Status("Đã lưu đơn hàng.", "ok");
            }, primary: true)));
    }

    /// <summary>Nhập đơn hàng loạt từ Excel theo lưới size: tải file mẫu (mỗi mã hàng một sheet), đọc file, xem trước, tạo tất cả trong một lần.</summary>
    Control ImportCard()
    {
        var p = _prod is long pid ? X.Q.Products().FirstOrDefault(x => x.Id == pid) : null;
        async Task Tpl(IEnumerable<long> ids, string name)
        {
            var path = await Ui.SaveDoc(Ui.KMauExcel, null, null, name, "xlsx");
            if (path is null) return;
            using (var fs = File.Create(path)) OrderExcel.WriteTemplate(X.C, fs, ids);
            App.Main.Status("Đã lưu file mẫu: " + Path.GetFileName(path), "ok");
        }
        Control? preview = null;
        if (_imp is not null)
        {
            var bomNote = Edition.IsLite ? null : _imp.Orders.ToDictionary(o => o.No, o =>
            {
                var d = OrderService.Calculate(X.Orders.BuildSnapshot(o.ProductId, o.OrderDate), o.Lines);
                return d.IsComplete ? "" : "BOM chưa đủ – chưa cấp phát được";
            });
            var t = new ReportTable($"Đơn đọc từ {_impFile}", Array.Empty<string>(),
                new[] { "Sheet", "Dòng", "Số đơn", "Mã hàng", "Khách hàng", "Ngày đặt", "Ngày giao", "Số size", "Tổng bộ", "Số chiếc riêng theo chủng loại", "Ghi chú" },
                _imp.Orders.Select(o => new object?[] { o.Sheet, o.Row.ToString(), o.No, o.ProductCode, o.CustomerCode, o.OrderDate, o.DueDate, o.Lines.Count.ToString(), o.TotalSets,
                    o.CustomPieces ? "Có" : "", bomNote?.GetValueOrDefault(o.No) ?? "" }).ToList());
            preview = Ui.Col(
                _imp.Errors.Count > 0 ? Ui.Banner($"File có {_imp.Errors.Count} lỗi – chưa tạo đơn nào. Sửa file rồi chọn lại:\n" + string.Join("\n", _imp.Errors.Take(25)) + (_imp.Errors.Count > 25 ? $"\n… và {_imp.Errors.Count - 25} lỗi khác" : ""), "bad")
                    : Ui.Banner($"Đọc được {_imp.Orders.Count} đơn, tổng {Ui.N(_imp.Orders.Sum(o => o.TotalSets))} bộ. Kiểm tra rồi bấm Tạo đơn.", "ok"),
                _imp.Orders.Count == 0 ? null : Ui.Table(t, maxHeight: 360),
                Ui.Row(_imp.Ok ? Ui.Btn($"Tạo {_imp.Orders.Count} đơn", () => Ui.Try(() =>
                    {
                        var ids = OrderExcel.Create(X.C, X.Orders, _imp);
                        App.Main.Status($"Đã tạo {ids.Count} đơn từ {_impFile}.", "ok");
                        _imp = null; Reload();
                    }), primary: true) : null,
                    Ui.Btn("Bỏ file này", () => { _imp = null; Reload(); })));
        }
        return Ui.Card("Nhập đơn hàng loạt từ Excel",
            Ui.Hint("Tải file mẫu: mỗi mã hàng một sheet. Mỗi size của đơn một dòng (Số đơn | Ngày đặt | Ngày giao | Size | Số bộ) – chỉ ghi size có trong đơn, ô Size chọn từ danh sách. Cột chủng loại (chiếc) để trống = số bộ × SL/bộ, chỉ ghi khi đặt số chiếc riêng. File kiểu cũ (size dàn ngang) vẫn đọc được. Có lỗi thì không tạo đơn nào."),
            Ui.Row(
                p is null ? null : Ui.BtnAsync($"Tải file mẫu ({p.Code})", () => Tpl(new[] { p.Id }, $"Mau don hang {p.Code}")),
                p is null ? null : Ui.BtnAsync($"Tải file mẫu (mọi mã hàng của {p.CustomerCode})", () => Tpl(X.Q.Products(p.CustomerId).Where(x => x.Active).Select(x => x.Id), $"Mau don hang {p.CustomerCode}")),
                Ui.BtnAsync("Chọn file Excel…", async () =>
                {
                    var path = await Ui.OpenPath("Chọn file đơn hàng", "xlsx", "Bảng tính Excel");
                    if (path is null) return;
                    await using (var fs = ExcelFile.OpenRead(path)) _imp = OrderExcel.Read(X.C, fs);
                    _impFile = Path.GetFileName(path); Reload();
                }, primary: _imp is null)),
            preview);
    }

    Control ListCard()
    {
        var cb = new CheckBox { Content = "Chỉ đơn đang mở", IsChecked = _openOnly };
        cb.IsCheckedChanged += (_, _) => { _openOnly = cb.IsChecked == true; Reload(); };
        return Ui.Card("Danh sách đơn hàng", cb,
            Ui.SearchList("orders", X.Q.Orders(status: _openOnly ? "OPEN" : null), new (string, Func<OrderRow, string>, bool)[]
            {
                ("Số đơn", o => o.No, false), ("Khách hàng", o => o.CustomerCode, false), ("Mã hàng", o => o.ProductCode, false), ("Ngày đặt", o => Ui.D(o.OrderDate), false),
                ("Ngày giao", o => o.DueDate is DateTime d ? Ui.D(d) : "", false), ("Tổng số bộ", o => Ui.N(o.TotalSets), true), ("Trạng thái", o => o.Status == "OPEN" ? "Đang mở" : "Đã đóng", false)
            }, o => { if (o is not null) OpenDetail(o.Id); }, 300),
            Ui.Hint("Bấm một đơn để xem chi tiết (hạn giao, số lượng theo size / chủng loại, các chặng, giao hàng) và điều chỉnh."));
    }

}

/// <summary>
/// Chi tiết một đơn hàng (màn riêng): thông tin đơn (ngày đặt, hạn giao, trạng thái, khách hàng, mã hàng), số lượng theo size / chủng loại,
/// tình hình giao hàng, các chặng và thao tác. Sửa thông tin / số lượng ở màn Điều chỉnh đơn.
/// </summary>
public sealed class OrderDetailScreen : Screen
{
    public const string ScreenTitle = "Chi tiết đơn hàng";
    public override string Title => ScreenTitle;
    public override string Subtitle => "Xem đầy đủ một đơn. Sửa hạn giao, ngày đặt, số lượng: bấm Điều chỉnh đơn.";
    readonly long? _id; ReportTable? _cmp; long? _cmpOrder;
    DateTime? _dDue; string _dNote = ""; readonly Dictionary<string, string> _dSets = new(); long? _dSel;

    public OrderDetailScreen(long? orderId = null) { _id = orderId; if (orderId is not null) Opts.WorkingOrder = orderId; }

    protected override Control Build()
    {
        var o = _id is long id ? X.Q.Orders().FirstOrDefault(x => x.Id == id) : null;
        if (o is null) return Ui.Empty("Chưa chọn đơn hàng – chọn một đơn trong danh sách đơn hàng.", "orders", Ui.Btn("Danh sách đơn hàng", () => App.Main.Go("Đơn hàng"), primary: true));
        return DetailCard(o);
    }

    string _prog = "IN";

    /// <summary>
    /// Tiến độ theo ô chủng loại × size: đã cấp NPL từng khâu (Tổ cắt / Sản xuất / Đóng gói), đã nhập thành phẩm, đã xuất – mỗi ô "đã / đơn" + thanh;
    /// kèm bảng theo nơi nhận (đã cấp, đã nộp thành phẩm, còn phải nộp).
    /// </summary>
    Control ProgressBox(OrderRow o, List<OrderLine> lines, List<VariantRow> vars)
    {
        var views = new List<(string Key, string Label)>();
        if (!Edition.IsLite)
            foreach (var t in IssueScopes.Types)
                if (X.Issue.Objects(o.Id, t).Count > 0) views.Add((t, "Đã cấp " + IssueScopes.Label(t)));
        views.Add(("IN", "Đã nhập TP")); views.Add(("OUT", "Đã xuất"));
        if (views.All(v => v.Key != _prog)) _prog = views[0].Key;
        var sizes = lines.Select(l => l.DefaultSize).ToList();
        var byS = lines.ToDictionary(l => l.DefaultSize);
        decimal Ordered(string v, string sz) => byS[sz].PiecesOf(v, vars.First(x => x.Code == v).QtyPerSet);
        Func<string, string, decimal> done; Func<string, string, decimal> draft = (_, _) => 0m;
        if (_prog == "IN") { var rec = X.Fg.ReceivedPieces(o.Id); done = (v, sz) => rec.GetValueOrDefault((v, sz)); }
        else if (_prog == "OUT") { var sh = X.Fg.SizeStock(o.Id).ToDictionary(z => z.Size, z => z.Shipped); done = (v, sz) => sh.GetValueOrDefault(sz) * vars.First(x => x.Code == v).QtyPerSet; }
        else
        {
            var objs = X.Issue.Objects(o.Id, _prog).ToDictionary(ob => ob.Code);
            decimal Iss(string obj, string sz) => objs.TryGetValue(obj, out var ob) ? ob.Sizes.FirstOrDefault(p => p.Size == sz)?.Issued ?? 0 : 0;
            done = (v, sz) => objs.ContainsKey(v) ? Iss(v, sz) : Iss(IssueScopes.SetObject, sz) * vars.First(x => x.Code == v).QtyPerSet;   // khâu khai theo bộ: quy ra chiếc
            decimal Dr(string obj, string sz) => objs.TryGetValue(obj, out var ob) ? ob.Sizes.FirstOrDefault(p => p.Size == sz)?.Draft ?? 0 : 0;
            draft = (v, sz) => objs.ContainsKey(v) ? Dr(v, sz) : Dr(IssueScopes.SetObject, sz) * vars.First(x => x.Code == v).QtyPerSet;
        }
        var toggles = new WrapPanel();
        foreach (var (k, label) in views)
        {
            var b = Ui.Btn(label, () => { _prog = k; Reload(); }, primary: _prog == k); b.Classes.Add("view-toggle"); b.Margin = new Avalonia.Thickness(0, 0, 6, 6);
            toggles.Children.Add(b);
        }
        var view = CellMatrix.View(vars.Select(v => new MatrixRow(v.Code, v.Name, v.QtyPerSet)).ToList(), sizes, (v, sz) => done(v, sz),
            cell: (v, sz) => Ordered(v, sz) == 0 && done(v, sz) == 0 ? "–" : $"{Ui.N(done(v, sz))}/{Ui.N(Ordered(v, sz))}",
            totalLabel: "Tổng sản phẩm", progressOf: (v, sz) => Ordered(v, sz) == 0 ? null : done(v, sz) / Ordered(v, sz));
        view.Classes.Add("order-progress");
        var total = vars.Sum(v => sizes.Sum(sz => Ordered(v.Code, sz))); var did = vars.Sum(v => sizes.Sum(sz => done(v.Code, sz)));
        Control? places = null;
        if (!Edition.IsLite)
        {
            var src = X.Fg.Sources(o.Id);
            if (src.Count > 0)
                places = Ui.Table(new ReportTable("Theo nơi nhận", Array.Empty<string>(), new[] { "Nơi nhận", "Đã cấp NPL (SP)", "Đã nộp thành phẩm (SP)", "Còn phải nộp (SP)" },
                    src.Select(sx => new object?[] { sx.Place, sx.Issued, sx.Received, Math.Max(0, sx.Issued - sx.Received) }).ToList()), maxHeight: 220);
        }
        return Ui.Section("Tiến độ theo chủng loại × size", toggles,
            Ui.Text($"{views.First(v => v.Key == _prog).Label}: {Ui.N(did)} / {Ui.N(total)} sản phẩm ({Ui.N(Num.PctDone(did, total, 0))}%)" +
                (vars.Sum(v => sizes.Sum(sz => draft(v.Code, sz))) is var dr && dr > 0 ? $" · đang ở phiếu nháp: {Ui.N(dr)}" : ""), Ui.Navy, true),
            view, places is null ? null : Ui.Text("Theo nơi nhận (khâu ra thành phẩm):", Ui.Muted), places);
    }

    /// <summary>Thông tin đơn: các trường chính (có hạn giao, còn / quá bao nhiêu ngày), số bộ theo size và số chiếc từng chủng loại, tình hình giao.</summary>
    Control InfoCard(OrderRow o, List<OrderLine> lines, bool custom)
    {
        var prod = X.Q.Products().FirstOrDefault(p => p.Id == o.ProductId);
        var cust = X.Q.Customers().FirstOrDefault(k => k.Id == o.CustomerId);
        var vars = X.Q.Variants(o.ProductId);
        var today = DateTime.Today;
        string DueText() => o.DueDate is not DateTime d ? "chưa có" : Ui.D(d) + (o.Status != "OPEN" ? "" : d.Date < today ? $" – QUÁ HẠN {(today - d.Date).Days} ngày" : d.Date == today ? " – hôm nay" : $" – còn {(d.Date - today).Days} ngày");
        var dueKind = o.DueDate is DateTime dd && o.Status == "OPEN" ? (dd.Date < today ? "bad" : (dd.Date - today).TotalDays <= 7 ? "warn" : "ok") : "muted";
        var g = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto)); g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        g.ColumnDefinitions.Add(new ColumnDefinition(40, GridUnitType.Pixel));
        g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto)); g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        var fields = new (string k, Control v)[]
        {
            ("Số đơn", Ui.Text(o.No, Ui.Navy, true)), ("Trạng thái", Ui.Chip(o.Status == "OPEN" ? "Đang mở" : "Đã đóng", o.Status == "OPEN" ? "ok" : "muted")),
            ("Khách hàng", Ui.Text(cust is null ? o.CustomerCode : $"{cust.Code} – {cust.Name}")), ("Mã hàng", Ui.Text(prod is null ? o.ProductCode : $"{prod.Code} – {prod.Name}")),
            ("Ngày đặt", Ui.Text(Ui.D(o.OrderDate))), ("Hạn giao", Ui.Chip(DueText(), dueKind)),
            ("Tổng sản phẩm", Ui.Text($"{Ui.N(vars.Sum(v => lines.Sum(l => l.PiecesOf(v.Code, v.QtyPerSet))))} sản phẩm ({vars.Count} chủng loại × {lines.Count} size)", Ui.Ink, true)),
            ("Số bộ đồng bộ", Ui.Text(Ui.N(o.TotalSets) + " bộ" + (custom ? " · số chiếc đặt riêng theo chủng loại" : ""), Ui.Ink)),
        };
        for (var i = 0; i < fields.Length; i++)
        {
            var r = i / 2; var col = i % 2 == 0 ? 0 : 3;
            while (g.RowDefinitions.Count <= r) g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var k = new TextBlock { Text = fields[i].k, Foreground = Ui.Muted, Margin = new Avalonia.Thickness(0, 4, 14, 4), VerticalAlignment = VerticalAlignment.Center };
            var v = fields[i].v; v.Margin = new Avalonia.Thickness(0, 4, 0, 4); v.HorizontalAlignment = HorizontalAlignment.Left;
            Grid.SetRow(k, r); Grid.SetColumn(k, col); Grid.SetRow(v, r); Grid.SetColumn(v, col + 1); g.Children.Add(k); g.Children.Add(v);
        }
        // Bảng số lượng chuẩn: chủng loại × size (chiếc), tổng theo chủng loại, tổng sản phẩm theo size; số bộ đồng bộ dòng riêng
        var sizes = lines.Select(l => l.DefaultSize).ToList();
        var byS = lines.ToDictionary(l => l.DefaultSize);
        var mrows = vars.Select(v => new MatrixRow(v.Code, v.Name, v.QtyPerSet)).ToList();
        var products = vars.Sum(v => lines.Sum(l => l.PiecesOf(v.Code, v.QtyPerSet)));
        var matrix = CellMatrix.View(mrows, sizes, (v, sz) => byS[sz].PiecesOf(v, vars.First(x => x.Code == v).QtyPerSet),
            setRow: ("Số bộ đồng bộ", sz => byS[sz].Sets, "bộ"));
        matrix.Classes.Add("order-matrix");
        var heads = new[] { "Chủng loại" }.Concat(sizes).Append("Tổng").ToList();
        var qty = new ReportTable($"Số lượng đơn {o.No} – chủng loại × size (chiếc)", Array.Empty<string>(), heads,
            vars.Select(v => new object?[] { $"{v.Code} – {v.Name}" }.Concat(sizes.Select(sz => (object?)byS[sz].PiecesOf(v.Code, v.QtyPerSet)))
                .Append(lines.Sum(l => l.PiecesOf(v.Code, v.QtyPerSet))).ToArray())
            .Append(new object?[] { "Tổng sản phẩm" }.Concat(sizes.Select(sz => (object?)vars.Sum(v => byS[sz].PiecesOf(v.Code, v.QtyPerSet)))).Append(products).ToArray())
            .Append(new object?[] { "Số bộ đồng bộ" }.Concat(sizes.Select(sz => (object?)byS[sz].Sets)).Append(o.TotalSets).ToArray()).ToList());
        var dt = X.FgRep.Deliveries(orderId: o.Id); var dl = dt.Rows.FirstOrDefault();
        return Ui.Card($"Đơn {o.No} – {o.ProductCode} ({o.CustomerCode})",
            g,
            Ui.Row(Ui.Btn("Điều chỉnh đơn (hạn giao, số lượng)", () => App.Main.Open("Điều chỉnh đơn", new AdjustScreen(o.Id)), primary: o.Status == "OPEN"),
                Ui.Btn("Danh sách đơn hàng", () => App.Main.Go("Đơn hàng"))),
            Ui.Section("Số lượng đơn – chủng loại × size (chiếc)", matrix,
                Ui.Row(Ui.BtnAsync("Xuất Excel", () => Ui.Export(qty, false)), Ui.BtnAsync("Xuất PDF", () => Ui.Export(qty, true)))),
            ProgressBox(o, lines, vars),
            dl is null ? null : Ui.Text($"Giao hàng (kho thành phẩm): {dt.Val(dl, "Tình trạng")} · đã giao {Ui.Cell(dt.Val(dl, "Đã giao (bộ)"))} / {Ui.N(o.TotalSets)} bộ · còn {Ui.Cell(dt.Val(dl, "Còn lại (bộ)"))} bộ" + (dt.Val(dl, "Các đợt giao") is string sh && sh.Length > 0 ? " · các đợt: " + sh : ""), Ui.Ink));
    }

    /// <summary>Lịch giao: chia đơn thành các đợt giao (ngày + số bộ theo size); phần chưa chia là đợt cuối theo hạn giao của đơn. Xuất thành phẩm tự trừ đợt sớm nhất còn thiếu.</summary>
    Control? ScheduleCard(OrderRow o)
    {
        var open = o.Status == "OPEN";
        var has = X.Dlv.HasSchedule(o.Id);
        if (!open && !has) return null;
        var today = DateTime.Today;
        var st = X.Dlv.Status(o.Id);
        var t = new ReportTable($"Lịch giao đơn {o.No}", Array.Empty<string>(),
            new[] { "Đợt", "Ngày giao", "Số bộ theo size", "Tổng (bộ)", "Đã giao", "Còn lại", "Tình trạng", "Ghi chú" },
            st.Select(s => new object?[] { $"Đợt {s.Plan.No}" + (s.Plan.Remainder ? " (phần còn lại)" : ""), s.Plan.Due is DateTime d ? Ui.D(d) : "chưa có hạn giao",
                string.Join(", ", s.Plan.Sets.Select(z => $"{z.Size}: {Ui.N(z.Sets)}")), s.Plan.Total, s.ShippedTotal, s.Left, s.State(today), s.Plan.Note ?? "" }).ToList());
        var plans = st.Select(s => s.Plan).ToList();
        var selText = new TextBlock { Foreground = Ui.Muted, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
        var table = Ui.Table(t, r =>
        {
            var p = r is null ? null : plans.FirstOrDefault(x => r[0] is string s0 && s0.StartsWith($"Đợt {x.No}") && (s0.Length == $"Đợt {x.No}".Length || x.Remainder));
            _dSel = p?.Id;
            selText.Text = p is null ? "" : p.Remainder ? "Đợt phần còn lại tự tính – không xóa được." : $"Đã chọn {p.Label}.";
        }, 260);
        var help = has ? "Xuất thành phẩm tự trừ đợt sớm nhất còn thiếu; ở phiếu xuất có thể chọn đợt khác. Đợt cuối là phần chưa chia, theo hạn giao của đơn."
            : "Đơn chưa chia đợt: cả đơn giao theo hạn giao. Khi khách muốn nhận sớm một phần, thêm đợt giao bên dưới – phần còn lại tự thành đợt cuối.";
        if (!open) return Ui.Card("Lịch giao (đợt giao)", Ui.Hint(help), table);

        var rest = plans.FirstOrDefault(p => p.Remainder)?.Sets.ToDictionary(s => s.Size, s => s.Sets) ?? new();
        var date = Ui.DateBox(_dDue); date.Classes.Add("dlv-date");
        date.SelectedDateChanged += (_, _) => _dDue = date.SelectedDate;
        var w = new WrapPanel();
        foreach (var l in X.Orders.LoadLines(o.Id))
        {
            var z = l.DefaultSize; var left = rest.GetValueOrDefault(z);
            var tb = Ui.Input(70, "0", _dSets.GetValueOrDefault(z, "")); tb.HorizontalContentAlignment = HorizontalAlignment.Right; tb.Classes.Add("dlv-q"); tb.Tag = z;
            tb.IsEnabled = left > 0;
            tb.TextChanged += (_, _) => _dSets[z] = tb.Text ?? "";
            w.Children.Add(new StackPanel { Margin = new Avalonia.Thickness(0, 0, 10, 6), Children = { new TextBlock { Text = z, Foreground = Ui.Muted, FontSize = 12.5 }, tb,
                new TextBlock { Text = $"còn chia {Ui.N(left)}", FontSize = 11.5, Foreground = left > 0 ? Ui.Muted : Ui.Warn } } });
        }
        var note = Ui.Input(260, "Ghi chú (vd. khách nhận sớm)", _dNote); note.TextChanged += (_, _) => _dNote = note.Text ?? "";
        return Ui.Card("Lịch giao (đợt giao)",
            Ui.Hint(help),
            table,
            has ? Ui.Row(Ui.BtnAsync("Xóa đợt đã chọn…", async () =>
            {
                if (_dSel is not long sid) throw new BusinessException("Chọn một đợt khai báo trong bảng (đợt phần còn lại không xóa được).");
                var p = plans.First(x => x.Id == sid);
                if (!await Dialog.Confirm("Xóa đợt giao", $"Xóa {p.Label}? Số bộ của đợt trở về phần còn lại; phiếu xuất đã chọn đợt này chuyển sang tự trừ.", "Xóa", danger: true)) return;
                X.Dlv.Delete(sid); _dSel = null;
                App.Main.Status($"Đã xóa {p.Label}.", "ok"); Reload();
            }, danger: true), selText) : null,
            Ui.Text("Thêm đợt giao:", Ui.Muted),
            Ui.Row(Ui.Label("Ngày giao", true), date, Ui.Label("Ghi chú"), note),
            rest.Count == 0 ? Ui.Hint("Đã chia hết số bộ của đơn vào các đợt.") : w,
            Ui.Row(
                Ui.Btn("Thêm đợt giao", () => Ui.Try(() =>
                {
                    if (_dDue is not DateTime due) throw new BusinessException("Chọn ngày giao của đợt.");
                    var sets = _dSets.Where(kv => !string.IsNullOrWhiteSpace(kv.Value)).Select(kv => new FgSizeSets(kv.Key, Ui.Dec(kv.Value, "số bộ size " + kv.Key))).ToList();
                    X.Dlv.Add(o.Id, due, sets, _dNote);
                    _dDue = null; _dNote = ""; _dSets.Clear(); Reload();
                }, "Đã thêm đợt giao."), primary: true),
                rest.Count == 0 ? null : Ui.Btn("Điền toàn bộ phần còn lại", () => { foreach (var kv in rest) _dSets[kv.Key] = Ui.N(kv.Value); Reload(); })));
    }

    /// <summary>Vòng đời đơn: 7 chặng, trạng thái từng chặng và nút việc tiếp theo (mở phiếu điền sẵn).</summary>
    Control Stages(OrderRow o)
    {
        var stages = X.Flow.Stages(o.Id);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(string.Join(",", stages.Select(_ => "*"))), Margin = new Avalonia.Thickness(0, 4, 0, 8) };
        for (var i = 0; i < stages.Count; i++)
        {
            var st = stages[i];
            var (bg, fg, mark) = st.State switch
            {
                "done" => (Ui.OkSoft, Ui.Ok, "✓"), "bad" => (Ui.BadSoft, Ui.Bad, "!"), "warn" => (Ui.WarnSoft, Ui.Warn, "!"),
                "active" => (Ui.AccentSoft, Ui.Accent, "→"), _ => (Ui.Surface2, Ui.Muted, "·")
            };
            var box = new StackPanel { Spacing = 2, Children = {
                new TextBlock { Text = $"{mark} {i + 1}. {st.Name}", Foreground = fg, FontWeight = Avalonia.Media.FontWeight.SemiBold },
                new TextBlock { Text = st.Detail, Foreground = Ui.Ink, FontSize = 12, TextWrapping = Avalonia.Media.TextWrapping.Wrap } } };
            var target = o; var action = st.Action;
            if (action is not null && o.Status == "OPEN")
                box.Children.Add(Ui.Btn(action switch { "bom" => "Khai báo BOM", "check" => "Kiểm tra", "receipt-short" => "Nhập phần thiếu", "issue" => "Cấp phát", "settle" => "Quyết toán", "close" => "Đóng đơn", _ => "Mở" }, () =>
                {
                    switch (action)
                    {
                        case "bom": App.Main.Open("BOM & định mức", new BomScreen(target.ProductId)); break;
                        case "check": App.Main.Open("Kiểm tra đáp ứng", new CheckScreen(target.Id)); break;
                        case "receipt-short": App.Main.Open("Phiếu nhập", new ReceiptScreen(shortForOrder: target.Id)); break;
                        case "issue": App.Main.Open("Cấp phát cho tổ", new IssueScreen(target.Id)); break;
                        case "settle": App.Main.Open("Quyết toán & đóng đơn", new SettleScreen(target.Id)); break;
                        case "close": _ = SettleScreen.CloseFlow(target.Id, target.No, Reload); break;
                    }
                }, primary: st.State is "active" or "bad"));
            if (box.Children.Count > 2 && box.Children[2] is Button sb) { sb.Padding = new Avalonia.Thickness(8, 5); sb.FontSize = 12.5; }   // 7 chặng ở 1366: nút gọn, không cắt chữ "Nhập phần thiếu" (BUG-03)
            var b = new Border { Background = bg, BorderBrush = fg, BorderThickness = new Avalonia.Thickness(0, 3, 0, 0), Padding = new Avalonia.Thickness(8, 6), Margin = new Avalonia.Thickness(0, 0, 4, 0), Child = box };
            Grid.SetColumn(b, i); grid.Children.Add(b);
        }
        return grid;
    }

    Control DetailCard(OrderRow o)
    {
        var d = X.Orders.CalculateDemand(o.Id);
        var lines = X.Orders.LoadLines(o.Id);
        var names = X.Q.Variants(o.ProductId).ToDictionary(v => v.Code, v => v.Name);
        var gridSizes = X.Cat.ProductSizeItems(o.ProductId).Select(i => i.Code).ToList();
        int SizeIdx(string z) => gridSizes.IndexOf(z) is var i && i >= 0 ? i : int.MaxValue;   // phân rã xếp size theo lưới, không theo chữ cái (BUG-05)
        var custom = OrderService.HasCustomPieces(X.Orders.LoadSnapshot(o.Id), lines);
        return Ui.Col(InfoCard(o, lines, custom), ScheduleCard(o), Ui.Card("Thao tác & tiến trình",
            Ui.Row(
                Edition.IsLite ? null : Ui.Btn("Kiểm tra đáp ứng", () => App.Main.Open("Kiểm tra đáp ứng", new CheckScreen(o.Id))),
                Ui.Btn("Điều chỉnh đơn", () => App.Main.Open("Điều chỉnh đơn", new AdjustScreen(o.Id))),
                Edition.IsLite ? Ui.Btn("Nhập thành phẩm", () => App.Main.Open("Nhập thành phẩm", new FgReceiptScreen(o.Id))) : Ui.Btn("Cấp phát", () => App.Main.Open("Cấp phát cho tổ", new IssueScreen(o.Id))),
                Edition.IsLite ? Ui.Btn("Tồn thành phẩm", () => App.Main.Go("Tồn thành phẩm")) : Ui.Btn("Quyết toán", () => App.Main.Open("Quyết toán & đóng đơn", new SettleScreen(o.Id))),
                o.Status == "OPEN"
                    ? Ui.BtnAsync("Đóng đơn", () => SettleScreen.CloseFlow(o.Id, o.No, Reload))
                    : Ui.Btn("Mở lại đơn", () => Ui.Try(() => { X.Orders.SetStatus(o.Id, true); Reload(); }, "Đã mở lại đơn.")),
                Ui.BtnAsync("Xóa đơn hàng…", async () =>
                {
                    try
                    {
                        if (!await Dialog.Confirm("Xóa đơn hàng", $"Xóa hẳn đơn {o.No}? Xóa kèm phiếu nháp, dòng đơn, giữ kho. Không hoàn tác được.", "Xóa", danger: true)) return;
                        X.Delete.DeleteOrder(o.Id);
                    }
                    catch (ConfirmedDocsException ex)
                    {
                        if (!await Dialog.GuardedDelete("Xóa đơn kèm phiếu đã xác nhận", ex.Message + " Phiếu nhập gắn với đơn được giữ lại.", r => X.Delete.DeleteOrder(o.Id, true, r))) return;
                    }
                    App.Main.Status($"Đã xóa đơn {o.No}.", "ok"); App.Main.Go("Đơn hàng");
                }, danger: true)),
            Edition.IsLite ? null : Stages(o),
            Edition.IsLite ? null : Ui.Row(
                Ui.BtnAsync("Đối chiếu với bảng tổng vật tư của khách (Excel)…", async () =>
                {
                    var path = await Ui.OpenPath("Chọn file tổng vật tư của khách hàng", "xlsx", "Bảng tính Excel");
                    if (path is null) return;
                    List<CustomerTotalRow> rows;
                    await using (var fs = ExcelFile.OpenRead(path)) rows = CustomerTotalsCompare.Read(fs);
                    _cmp = CustomerTotalsCompare.Compare(X.C, o.Id, rows); _cmpOrder = o.Id; Reload();
                }),
                Ui.BtnAsync("Tải mẫu file tổng vật tư", async () =>
                {
                    var path = await Ui.SaveDoc(Ui.KMauExcel, null, null, "Mau tong vat tu", "xlsx");
                    if (path is null) return;
                    using (var fs = File.Create(path)) CustomerTotalsCompare.WriteTemplate(fs);
                    App.Main.Status("Đã lưu mẫu: " + path, "ok");
                }),
                Ui.Hint("Dùng thẳng file của khách (STT · Tên NPL · Định mức · Đơn vị · SL hàng · Tổng vật tư): phần mềm tự tìm cột, khớp theo mã hoặc tên NPL.")),
            _cmp is not null && _cmpOrder == o.Id ? Ui.Col(
                Ui.Banner(_cmp.Filters.Last(), _cmp.Rows.All(r => (string)r[8]! == "KHỚP") ? "ok" : "warn"),
                Ui.Table(_cmp, maxHeight: 360),
                Ui.Row(Ui.BtnAsync("Xuất Excel kết quả đối chiếu", () => Ui.Export(_cmp, false)), Ui.Btn("Đóng kết quả", () => { _cmp = null; Reload(); }))) : null,
            d.IsComplete || Edition.IsLite ? null : Ui.Banner("CHƯA ĐỦ DỮ LIỆU: " + string.Join("; ", d.Issues.Select(i => i.Message).Distinct()), "warn"),
            Ui.Text(Edition.IsLite ? "Số lượng theo chủng loại và size (giới hạn nhập thành phẩm):" : "Phân rã theo chủng loại và size:", Ui.Muted),
            Ui.List(d.Breakdown.OrderBy(b => names.Keys.ToList().IndexOf(b.Variant)).ThenBy(b => SizeIdx(b.VariantSize)), new (string, Func<BreakdownRow, string>, bool)[]
            {
                ("Chủng loại", b => $"{b.Variant} – {names.GetValueOrDefault(b.Variant, "")}", false), ("Size", b => b.VariantSize, false), ("Số lượng", b => Ui.N(b.Qty), true)
            }, maxHeight: 320)));
    }
}

public sealed class AdjustScreen : Screen
{
    public override string Title => "Điều chỉnh đơn";
    public override string Subtitle => Edition.IsLite ? "Sửa ngày đặt, hạn giao và số bộ / số chiếc theo chủng loại của đơn; bắt buộc có lý do, ghi nhật ký. Số lượng mới là giới hạn nhập thành phẩm."
        : "Sửa ngày đặt, hạn giao; sửa số lượng thì xem chênh lệch nhu cầu trước khi lưu. Bắt buộc có lý do. Phiếu đã xác nhận không bị thay đổi, chỉ nhu cầu còn lại thay đổi (phiếu cấp sau tự bù theo sổ cân đối).";
    long? _order; bool _rebind; AdjustmentPreview? _preview; string _reason = "", _infoReason = ""; bool _byVariant; long? _loadedFor;
    readonly Dictionary<string, string> _sets = new();
    readonly Dictionary<(string v, string s), string> _pieces = new();

    public AdjustScreen(long? orderId = null) { _order = orderId; }

    protected override Control Build()
    {
        var orders = Opts.Orders();
        if (_order is null || orders.All(o => o.Value != _order)) { _order = Opts.DefaultOrder(orders); _sets.Clear(); _loadedFor = null; _preview = null; }
        var orderCb = Ui.Combo(orders, _order, 360, v => { _order = v; Opts.WorkingOrder = v; _sets.Clear(); _loadedFor = null; _preview = null; Reload(); });
        if (_order is null) return Ui.Col(Ui.Row(Ui.Label("Đơn hàng", true), orderCb), Ui.Banner("Không có đơn đang mở.", "warn"));
        var o = X.Q.Orders().First(x => x.Id == _order);
        var curLines = X.Orders.LoadLines(o.Id);
        var cur = curLines.ToDictionary(l => l.DefaultSize, l => l.Sets);
        var sizes = X.Q.ProductSizes(o.ProductId);
        foreach (var s in sizes) if (!_sets.ContainsKey(s)) _sets[s] = cur.TryGetValue(s, out var q) ? Ui.N(q) : "";
        var vars = X.Q.Variants(o.ProductId);
        if (_loadedFor != o.Id) { _byVariant = VariantQty.Load(curLines, vars, _pieces); _loadedFor = o.Id; }
        var (vqView, vqRefresh) = VariantQty.Panel(vars, sizes, _sets, _pieces, () => _byVariant, on => { _byVariant = on; _preview = null; });
        var snapA = X.Orders.LoadSnapshot(o.Id);
        var (warnView, warnUpdate) = SizeMatrix.BomWarning(_sets, OrderService.MissingBySize(snapA, sizes), null,
            "Khai báo BOM cho size đó rồi tích \"Áp dụng phiên bản BOM mới nhất\", hoặc bỏ số bộ size này.");
        var grid = SizeMatrix.Build(X.Cat.ProductSizeItems(o.ProductId), _sets, hint: s => $"hiện {Ui.N(cur.GetValueOrDefault(s))}", changed: () => { warnUpdate(); vqRefresh(); });
        var rebind = new CheckBox { Content = "Áp dụng phiên bản BOM mới nhất cho phần chưa cấp", IsChecked = _rebind };
        rebind.IsCheckedChanged += (_, _) => { _rebind = rebind.IsChecked == true; _preview = null; };
        var reason = Ui.Input(420, "Lý do điều chỉnh (bắt buộc)", _reason); reason.TextChanged += (_, _) => _reason = reason.Text ?? "";
        List<OrderLine> NewLines() => VariantQty.Lines(sizes, _sets, _pieces, _byVariant);

        var od = Ui.DateBox(o.OrderDate); var du = Ui.DateBox(o.DueDate);
        var ir = Ui.Input(360, "Lý do (vd. khách đổi lịch giao)", _infoReason); ir.TextChanged += (_, _) => _infoReason = ir.Text ?? "";
        var info = Ui.Card("Thông tin đơn: ngày đặt, hạn giao",
            Ui.Row(Ui.Label("Ngày đặt", true), od, Ui.Label("Hạn giao"), du, Ui.Label("Lý do", true), ir,
                Ui.Btn("Lưu thông tin đơn", () => Ui.Try(() =>
                {
                    X.Orders.UpdateInfo(o.Id, od.SelectedDate ?? o.OrderDate, du.SelectedDate, _infoReason);
                    _infoReason = ""; Reload();
                }, "Đã lưu thông tin đơn và ghi nhật ký."), primary: true)),
            Ui.Hint("Đổi ngày đặt không đổi phiên bản BOM đã chụp của đơn. Hạn giao để trống = chưa có hạn."));
        return Ui.Col(
            Ui.Row(Ui.Label("Đơn hàng", true), orderCb, Ui.Btn("Xem chi tiết đơn", () => OrderScreen.OpenDetail(o.Id))),
            info,
            Ui.Sheet("Số bộ mới", "Điều chỉnh", "warn", warnView, grid, vars.Count > 1 || _byVariant ? vqView : null, Edition.IsLite ? null : rebind, Ui.Row(Ui.Label("Lý do", true), reason),
                Ui.Row(Edition.IsLite ? null : Ui.Btn("Xem chênh lệch", () => Ui.Try(() => { _preview = X.Adjust.Preview(o.Id, NewLines(), _rebind); Reload(); })),
                    Ui.Btn("Lưu điều chỉnh", () => Ui.Try(() =>
                    {
                        X.Adjust.Apply(o.Id, NewLines(), _reason, _rebind);
                        _preview = null; _reason = ""; _sets.Clear(); _loadedFor = null; Reload();
                    }, "Đã lưu điều chỉnh, tạo phiên bản cấu hình mới và ghi nhật ký."), primary: true))),
            _preview is null ? null : Ui.Card("Chênh lệch nhu cầu theo mã NPL",
                _preview.Issues.Count > 0 ? Ui.Banner(string.Join("\n", _preview.Issues.Select(i => i.Message)), "warn") : null,
                _preview.Warnings.Count > 0 ? Ui.Banner(string.Join("\n", _preview.Warnings), "warn") : null,
                Ui.List(_preview.Deltas, new (string, Func<MaterialDelta, string>, bool)[]
                {
                    ("Mã NPL", d => d.Material, false), ("Trước", d => Ui.N(d.Before), true), ("Sau", d => Ui.N(d.After), true),
                    ("Chênh lệch", d => (d.Diff > 0 ? "+" : "") + Ui.N(d.Diff), true), ("Đã cấp", d => Ui.N(d.Issued), true)
                }, maxHeight: 320)),
            Edition.IsLite ? null : Ui.Card("Lịch sử cấu hình của đơn",
                Ui.List(X.Adjust.History(o.Id), new (string, Func<OrderVersionInfo, string>, bool)[]
                {
                    ("Phiên bản", v => v.No.ToString(), true), ("Thời điểm", v => Ui.DT(v.At), false), ("Lý do", v => v.Reason ?? "", false), ("BOM áp dụng", v => v.BomSummary, false)
                }, maxHeight: 240)));
    }
}
