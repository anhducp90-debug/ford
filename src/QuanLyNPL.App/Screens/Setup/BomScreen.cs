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
                    await BomNotice.Ask(p.Id, $"Đã chép {n} BOM sang {p.Code}.");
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
                    Ui.BtnAsync("Lưu phiên bản mới", async () =>
                    {
                        var (lines, rows) = Collect();
                        _version = X.Bom.AddVersion(bomId, DateTime.Now, lines, rows);
                        _editFor = null; Reload();
                        await BomNotice.Ask(p.Id, "Đã lưu phiên bản BOM mới."); Reload();
                    }, primary: true),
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
                        await BomNotice.Ask(p.Id, "Đã nhập BOM từ Excel thành phiên bản mới.");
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
        box.Classes.Add(KeyNav.OwnEnter); box.KeyUp += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) { _flt = box.Text ?? ""; _page = 0; Reload(); } };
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
