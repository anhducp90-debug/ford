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
            sameCust.Count == 0 ? null : Ui.Row(Ui.Label("Chép toàn bộ BOM từ mã hàng"), Ui.Combo(sameCust, _copyFrom, 300, v => _copyFrom = v),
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

    /// <summary>Một NPL trong bộ nhập BOM: cách khai (Nền / Vóc / Chiều cao / Size), hao hụt và các giá trị định mức.</summary>
    sealed class NplRow
    {
        public string? Mat; public string Mode = "*"; public string Waste = ""; public string Part = ""; public string DimUnit = "";
        public Dictionary<string, string> Vals = new();
    }
    readonly List<NplRow> _rows = new();
    NplRow? _open;          // BOM lớn: chỉ dòng đang sửa mới hiện ô nhập
    string? _viewSize;      // lưới lớn: xem định mức theo một size

    static readonly (string mode, string label)[] Modes = { ("*", "Chung (nền)"), ("V", "Theo vóc"), ("C", "Theo chiều cao"), ("S", "Theo size") };
    static readonly List<Opt<string>> DimUnits = new() { new("Không – nhập định mức", ""), new("SL × kích thước cm", "cm"), new("SL × kích thước mm", "mm"), new("SL × kích thước m", "m"), new("SL × kích thước inch", "inch") };
    static string Wm(NplRow r) => r.DimUnit.Length > 0 ? $"SL×{r.DimUnit}" : "định mức";

    Control BomBody(long bomId, ProductRow p, List<string> sizes)
    {
        var versions = X.Q.BomVersions(bomId);
        if (_version is null || versions.All(v => v.Id != _version)) _version = versions.FirstOrDefault()?.Id;
        var items = X.Cat.ProductSizeItems(p.Id);
        var vocs = items.Where(i => i.IsMatrix).Select(i => i.Voc!).Distinct().ToList();
        var caos = items.Where(i => i.IsMatrix).Select(i => i.Cao!).Distinct().OrderBy(x => decimal.TryParse(x, out var d) ? d : decimal.MaxValue).ToList();
        if (_editFor != bomId) { _rows.Clear(); _editFor = bomId; if (_version is long cur) CopyLines(cur, vocs, caos, sizes); }
        if (_rows.Count == 0) _rows.Add(new NplRow());
        var info = X.Bom.Info(bomId);
        var mats = Opts.Materials(p.CustomerId);
        var per = info.PerSet ? "bộ" : "SP";

        return Ui.Col(
            Ui.Card($"{info.Name}",
                versions.Count == 0 ? Ui.Banner("BOM chưa có phiên bản nào: nhập định mức ở dưới rồi lưu phiên bản.", "warn")
                : Ui.Row(Ui.Label("Phiên bản"), Ui.Combo(versions.Select(v => new Opt<long?>($"v{v.No} – {Ui.DT(v.CreatedAt)}", v.Id)), _version, 240, v => { _version = v; Reload(); }),
                    Dialog.DeleteBtn("Xóa phiên bản đang xem", () => _version is long vx ? $"phiên bản v{versions.First(v => v.Id == vx).No} của {info.Name}" : null,
                        () => X.Delete.DeleteBomVersion(_version!.Value), () => { _version = null; _editFor = null; Reload(); })),
                Ui.Row(Dialog.DeleteBtn("Xóa cả BOM này", () => $"BOM {info.Name} (mọi phiên bản)", () => X.Delete.DeleteBom(bomId), () => { _version = null; _editFor = null; Reload(); })),
                _version is long vv ? ResolvedView(vv, sizes, mats) : null),
            Ui.Card("Tạo phiên bản mới",
                Ui.Hint($"Mỗi NPL một dòng, chọn cách khai: Chung (một định mức cho mọi size) · Theo vóc · Theo chiều cao · Theo size. Định mức tính cho 1 {per}. " +
                        "Một NPL dùng ở nhiều VỊ TRÍ trên chủng loại (vd. khóa cuộn #5: túi sườn, túi tay, nách thông gió): mỗi vị trí một dòng cùng NPL, ghi Vị trí khác nhau – nhu cầu NPL = tổng các vị trí. " +
                        "Vị trí có số lượng và kích thước riêng: chọn \"SL × kích thước cm\" rồi nhập 2x28 (2 chiếc × 28 cm) – phần mềm tự quy về ĐVT tồn (0,56 m). " +
                        "Khi tính nhu cầu, hệ thống lấy theo thứ tự Size → Vóc → Chiều cao → Nền. Ô để trống = NPL không dùng ở size đó (tính 0), giống ô trống trên bảng định mức kỹ thuật. " +
                        $"Chỉ chọn được NPL của khách hàng {p.CustomerCode}. Có lỗi thì không lưu dòng nào."),
                Editor(mats, items, vocs, caos),
                Ui.Row(
                    Ui.Btn("+ Thêm NPL", () => { var nr = new NplRow(); _rows.Add(nr); _open = nr; Reload(); }),
                    Ui.Btn("Lưu phiên bản mới", () => Ui.Try(() => { _version = X.Bom.AddVersion(bomId, DateTime.Now, Lines(vocs, caos, sizes)); _editFor = null; Reload(); }, "Đã lưu phiên bản BOM mới."), primary: true),
                    _version is long v2 ? Ui.Btn("Chép từ phiên bản đang xem", () => { CopyLines(v2, vocs, caos, sizes); Reload(); }) : null,
                    Ui.BtnAsync("Tải file mẫu Excel", async () =>
                    {
                        var path = await Ui.SavePath("Lưu file mẫu BOM", $"Mau BOM {info.Name}", "xlsx", "Bảng tính Excel");
                        if (path is null) return;
                        await using (var fs = File.Create(path)) BomExcel.WriteTemplate(X.C, bomId, fs);
                        App.Main.Status("Đã lưu file mẫu: " + path, "ok");
                    }),
                    Ui.BtnAsync("Nhập từ Excel → phiên bản mới", async () =>
                    {
                        var path = await Ui.OpenPath("Chọn file BOM", "xlsx", "Bảng tính Excel");
                        if (path is null) return;
                        await using (var fs = File.OpenRead(path)) _version = BomExcel.Import(X.Bom, bomId, fs, DateTime.Now);
                        _editFor = null; Reload();
                        App.Main.Status("Đã nhập BOM từ Excel thành phiên bản mới.", "ok");
                    }))));
    }

    /// <summary>Phiên bản đang xem: ma trận NPL × size đã tra theo ưu tiên, kèm cách khai; ô thiếu tô đỏ.</summary>
    static Control Resolved(long versionId, List<string> sizes, List<Opt<string>> mats)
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
    Control ResolvedView(long versionId, List<string> sizes, List<Opt<string>> mats)
    {
        if (sizes.Count <= 20) return Resolved(versionId, sizes, mats);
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

    /// <summary>Số ô nhập nếu mở mọi dòng – BOM lớn thì chỉ mở dòng đang sửa.</summary>
    static int Cells(NplRow r, int vocs, int caos, int sizes) => r.Mode switch { "V" => vocs, "C" => caos, "S" => sizes, _ => 1 };

    Control Editor(List<Opt<string>> mats, List<SizeItem> items, List<string> vocs, List<string> caos)
    {
        var matrix = vocs.Count > 0 && items.All(i => i.IsMatrix);
        var modes = Modes.Where(m => matrix || m.mode is "*" or "S").Select(m => new Opt<string>(m.label, m.mode)).ToList();
        var col = new StackPanel { Spacing = 10 };
        var compact = _rows.Sum(r => Cells(r, vocs.Count, caos.Count, items.Count)) > 300;
        if (compact)
        {
            if (_open is not null && !_rows.Contains(_open)) _open = null;
            col.Children.Add(Ui.Hint($"BOM lớn ({_rows.Count} dòng NPL / vị trí): bấm \"Sửa\" để mở ô nhập của một dòng. Sửa nhiều dòng một lúc nhanh hơn bằng Excel (Tải file mẫu / Nhập từ Excel)."));
        }
        foreach (var r in _rows.ToList())
        {
            if (compact && r != _open && !string.IsNullOrEmpty(r.Mat))
            {
                var filled = r.Vals.Count(v => !string.IsNullOrWhiteSpace(v.Value));
                var summary = $"{r.Mat}{(r.Part.Trim().Length > 0 ? " · " + r.Part.Trim() : "")} · {Modes.First(m => m.mode == r.Mode).label}" +
                              $"{(r.DimUnit.Length > 0 ? " · SL × " + r.DimUnit : "")}{(r.Waste.Trim().Length > 0 ? " · HH " + r.Waste.Trim() + "%" : "")} · {filled} ô có số";
                var row = r;
                col.Children.Add(new Border
                {
                    BorderBrush = Ui.Line, BorderThickness = new Avalonia.Thickness(0, 0, 0, 1), Padding = new Avalonia.Thickness(0, 0, 0, 4),
                    Child = Ui.Row(Ui.Text(summary), Ui.Btn("Sửa", () => { _open = row; Reload(); }), Ui.Btn("✕", () => { _rows.Remove(row); Reload(); }, danger: true))
                });
                continue;
            }
            var mat = Ui.Combo(mats, r.Mat, double.NaN, v => r.Mat = v); mat.MinWidth = 240; mat.Classes.Add("bom-mat");
            var mode = Ui.Combo(modes, r.Mode, 160, v => { r.Mode = v; Reload(); });
            var waste = Ui.Input(80, "0", r.Waste); waste.HorizontalContentAlignment = HorizontalAlignment.Right; waste.TextChanged += (_, _) => r.Waste = waste.Text ?? "";
            var part = Ui.Input(150, "vd. Túi sườn", r.Part); part.TextChanged += (_, _) => r.Part = part.Text ?? "";
            var dimU = Ui.Combo(DimUnits, r.DimUnit, 190, v => { r.DimUnit = v; Reload(); }); dimU.Classes.Add("bom-dim");
            Control values = r.Mode switch
            {
                "V" => Axis(r, vocs, "Vóc ", BomScope.Voc),
                "C" => Axis(r, caos, "Cao ", BomScope.Cao),
                "S" => SizeMatrix.Build(items, r.Vals, unit: "", totals: false, watermark: Wm(r)),
                _ => Ui.Row(Single(r))
            };
            col.Children.Add(new Border
            {
                BorderBrush = Ui.Line, BorderThickness = new Avalonia.Thickness(0, 0, 0, 1), Padding = new Avalonia.Thickness(0, 0, 0, 8),
                Child = Ui.Col(Ui.Row(Ui.Label("NPL"), mat, Ui.Label("Vị trí"), part, Ui.Label("Cách khai"), mode, Ui.Label("Nhập"), dimU, Ui.Label("Hao hụt %"), waste,
                    compact ? Ui.Btn("✓ Thu gọn", () => { _open = null; Reload(); }, primary: true) : null,
                    Ui.Btn("✕ Bỏ NPL", () => { _rows.Remove(r); Reload(); }, danger: true)), values)
            });
        }
        return col;
    }

    static Control Single(NplRow r)
    {
        var tb = Ui.Input(110, r.DimUnit.Length > 0 ? $"SL×{r.DimUnit}, vd. 2x28" : "định mức chung", r.Vals.GetValueOrDefault("*", "")); tb.HorizontalContentAlignment = HorizontalAlignment.Right;
        tb.TextChanged += (_, _) => r.Vals["*"] = tb.Text ?? "";
        return tb;
    }

    static Control Axis(NplRow r, List<string> keys, string label, Func<string, string> code)
    {
        var w = new WrapPanel();
        foreach (var k in keys)
        {
            var c = code(k);
            var tb = Ui.Input(80, Wm(r), r.Vals.GetValueOrDefault(c, "")); tb.HorizontalContentAlignment = HorizontalAlignment.Right;
            tb.TextChanged += (_, _) => r.Vals[c] = tb.Text ?? "";
            w.Children.Add(new StackPanel { Margin = new Avalonia.Thickness(0, 0, 10, 4), Children = { Ui.Text(label + k, Ui.Muted), tb } });
        }
        return w;
    }

    /// <summary>Đổi bộ nhập thành dòng BOM: mỗi NPL ghi đủ giá trị theo cách khai đã chọn.</summary>
    List<BomLineInput> Lines(List<string> vocs, List<string> caos, List<string> sizes)
    {
        var res = new List<BomLineInput>();
        var units = X.Q.Materials().ToDictionary(m => m.Code, m => m.Unit);
        var dup = _rows.Where(r => !string.IsNullOrEmpty(r.Mat)).GroupBy(r => (r.Mat, Part: r.Part.Trim().ToUpperInvariant())).FirstOrDefault(g => g.Count() > 1);
        if (dup is not null)
            throw new BusinessException($"NPL {dup.Key.Mat} có {dup.Count()} dòng cùng vị trí \"{dup.First().Part.Trim()}\". " +
                "NPL dùng ở nhiều vị trí (vd. túi sườn, túi tay, nách) thì ghi Vị trí khác nhau cho từng dòng – các vị trí được cộng dồn; nếu là một vị trí thì gộp thành một dòng.");
        foreach (var (r, i) in _rows.Where(r => !string.IsNullOrEmpty(r.Mat)).Select((r, i) => (r, i + 1)))
        {
            var waste = string.IsNullOrWhiteSpace(r.Waste) ? 0m : Ui.Dec(r.Waste, $"hao hụt NPL {r.Mat}");
            var keys = r.Mode switch { "V" => vocs.Select(BomScope.Voc).ToList(), "C" => caos.Select(BomScope.Cao).ToList(), "S" => sizes, _ => new List<string> { "*" } };
            foreach (var k in keys)
                if (!string.IsNullOrWhiteSpace(r.Vals.GetValueOrDefault(k)))
                    res.Add(Parse(r, k, waste, !BomQty.IsLength(units.GetValueOrDefault(r.Mat!))));
        }
        if (res.Count == 0) throw new BusinessException("Chưa nhập định mức nào.");
        return res;
    }

    /// <summary>Ô nhập → dòng BOM. Chế độ SL × kích thước: "2x28" = 2 chiếc × 28; "28" = 1 chiếc × 28.</summary>
    static BomLineInput Parse(NplRow r, string k, decimal waste, bool countUnit = false)
    {
        var text = r.Vals[k].Trim(); var what = $"{r.Mat}{(r.Part.Trim().Length > 0 ? " / " + r.Part.Trim() : "")} ({BomScope.Label(k)})";
        if (r.DimUnit.Length == 0)
        {
            var v = Num.TryQty(text, out var q) ? q : Ui.Dec(text, $"định mức {what}");
            return new(r.Mat!, k, v, waste, r.Part.Trim(), countUnit ? v : null);   // NPL tính theo cái: số nhập cũng là số lượng
        }
        var parts = text.Replace('×', 'x').Replace('X', 'x').Replace('*', 'x').Split('x', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        decimal qty = 1, dim;
        if (parts.Length == 1) dim = Ui.Dec(parts[0], $"kích thước {what}");
        else if (parts.Length == 2) { qty = Ui.Dec(parts[0], $"số lượng {what}"); dim = Ui.Dec(parts[1], $"kích thước {what}"); }
        else throw new BusinessException($"{what}: nhập dạng số lượng x kích thước, vd. 2x28.");
        return new(r.Mat!, k, 0, waste, r.Part.Trim(), qty, dim, r.DimUnit);
    }

    static string QtyText(BomLineRow l) => l.Dim is decimal d ? $"{Ui.N(l.Qty ?? 1)}x{Ui.N(d)}" : Ui.N(l.Usage);

    /// <summary>Nạp phiên bản vào bộ nhập: chọn cách khai gọn nhất mô tả đúng định mức đã có.</summary>
    void CopyLines(long versionId, List<string> vocs, List<string> caos, List<string> sizes)
    {
        _rows.Clear();
        var res = X.Bom.Resolve(versionId).ToDictionary(x => (x.Material, x.Part, x.Size));
        foreach (var g in X.Q.BomLines(versionId).GroupBy(l => (l.Material, l.Part)))
        {
            var scopes = g.Select(l => l.Size).ToList();
            var r = new NplRow { Mat = g.Key.Material, Part = g.Key.Part, Waste = g.First().Waste == 0 ? "" : Ui.N(g.First().Waste), DimUnit = g.All(l => l.Dim is not null) ? g.First().DimUnit ?? "" : "" };
            string? Val(string size)
            {
                if (!res.TryGetValue((g.Key.Material, g.Key.Part, size), out var c) || c.Usage is null) return null;
                return g.FirstOrDefault(l => l.Size == c.Scope) is { } l ? QtyText(l) : Ui.N(c.Usage.Value);
            }
            if (scopes.All(x => x == "*")) { r.Mode = "*"; r.Vals["*"] = QtyText(g.First()); }
            else if (scopes.All(x => x == "*" || BomScope.IsVoc(x)) && vocs.Count > 0)
            { r.Mode = "V"; foreach (var v in vocs) if (Val(sizes.FirstOrDefault(z => z.Split('/')[0] == v) ?? "") is string s) r.Vals[BomScope.Voc(v)] = s; }
            else if (scopes.All(x => x == "*" || BomScope.IsCao(x)) && caos.Count > 0)
            { r.Mode = "C"; foreach (var c in caos) if (Val(sizes.FirstOrDefault(z => z.Split('/') is { Length: 2 } p && p[1] == c) ?? "") is string s) r.Vals[BomScope.Cao(c)] = s; }
            else { r.Mode = "S"; foreach (var z in sizes) if (Val(z) is string s) r.Vals[z] = s; }
            _rows.Add(r);
        }
    }
}

public sealed class OrderScreen : Screen
{
    public override string Title => "Đơn hàng";
    public override string Subtitle => "Chọn mã hàng (khách hàng tự lấy theo mã hàng), nhập số bộ theo size. Hệ thống tự phân rã theo chủng loại và chụp cấu hình + phiên bản BOM tại ngày lập đơn.";
    long? _prod; OrderRow? _sel; bool _openOnly = true;
    readonly Dictionary<string, string> _sets = new();

    public OrderScreen(long? orderId = null) { if (orderId is long id) _sel = X.Q.Orders().FirstOrDefault(o => o.Id == id); }

    protected override Control Build()
    {
        var prods = Opts.Products();
        _prod ??= prods.FirstOrDefault()?.Value;
        // Đơn đang chọn (các chặng + việc tiếp theo) lên trên; lập đơn mới ở dưới
        return Ui.Col(ListCard(), _sel is null ? null : DetailCard(_sel), NewOrderCard(prods));
    }

    Control NewOrderCard(List<Opt<long?>> prods)
    {
        var prodCb = Ui.Combo(prods, _prod, 340, v => { _prod = v; _sets.Clear(); Reload(); });
        if (_prod is null) return Ui.Card("Lập đơn hàng", Ui.Row(Ui.Label("Mã hàng", true), prodCb), Ui.Banner("Chưa có mã hàng.", "warn"));
        var p = X.Q.Products().Single(x => x.Id == _prod);
        var no = Ui.Input(140, null, X.Q.NextNo("DH"));
        var date = Ui.DateBox(DateTime.Today); var due = Ui.DateBox();
        var items = X.Cat.ProductSizeItems(p.Id);
        var sizes = items.Select(i => i.Code).ToList();
        var sizesPanel = SizeMatrix.Build(items, _sets);
        return Ui.Card("Lập đơn hàng",
            Ui.Row(Ui.Label("Mã hàng", true), prodCb, Ui.Chip("Khách hàng: " + p.CustomerCode, "muted")),
            Ui.Row(Ui.Label("Số đơn", true), no, Ui.Label("Ngày đặt", true), date, Ui.Label("Ngày giao dự kiến"), due),
            Ui.Text(items.All(i => i.IsMatrix) ? "Số bộ theo size (hàng = vóc, cột = chiều cao; ô — là size không có trong lưới):" : "Số bộ theo size:", Ui.Muted), sizesPanel,
            Ui.Row(Ui.BtnAsync("Lưu đơn", async () =>
            {
                var lines = sizes.Where(s => !string.IsNullOrWhiteSpace(_sets.GetValueOrDefault(s)))
                    .Select(s => new OrderLine(s, Ui.Dec(_sets[s], "số bộ size " + s))).Where(l => l.Sets != 0).ToList();
                var orderDate = date.SelectedDate ?? DateTime.Today;
                // Kiểm tra BOM TRƯỚC khi lưu: thiếu định mức thì hỏi lại (đơn thiếu dữ liệu sẽ không cấp phát được)
                var preview = OrderService.Calculate(X.Orders.BuildSnapshot(p.Id, orderDate), lines);
                if (lines.Count > 0 && !preview.IsComplete && !await Dialog.Confirm("BOM chưa đủ cho đơn này",
                        "Đơn sẽ ở trạng thái CHƯA ĐỦ DỮ LIỆU và chưa cấp phát được:\n" + string.Join("\n", preview.Issues.Select(i => "  • " + i.Message).Distinct().Take(12)) +
                        (preview.Issues.Count > 12 ? "\n  …" : "") + "\n\nNên khai báo đủ BOM trước. Vẫn lưu đơn?", "Vẫn lưu đơn")) return;
                var id = X.Orders.CreateOrder(p.Id, Ui.Req(no, "số đơn"), orderDate, lines, due.SelectedDate);
                _sets.Clear(); _sel = X.Q.Orders().First(o => o.Id == id); Reload();
                App.Main.Status("Đã lưu đơn hàng.", "ok");
            }, primary: true)));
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
            }, o => { if (o is not null && o.Id != _sel?.Id) { _sel = o; Reload(); } }, 300, o => o.Id == _sel?.Id));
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
            var b = new Border { Background = bg, BorderBrush = fg, BorderThickness = new Avalonia.Thickness(0, 3, 0, 0), Padding = new Avalonia.Thickness(8, 6), Margin = new Avalonia.Thickness(0, 0, 4, 0), Child = box };
            Grid.SetColumn(b, i); grid.Children.Add(b);
        }
        return grid;
    }

    Control DetailCard(OrderRow o)
    {
        o = X.Q.Orders().First(x => x.Id == o.Id);
        var d = X.Orders.CalculateDemand(o.Id);
        var lines = X.Orders.LoadLines(o.Id);
        var names = X.Q.Variants(o.ProductId).ToDictionary(v => v.Code, v => v.Name);
        return Ui.Card($"Đơn {o.No} – {o.ProductCode} ({o.CustomerCode})",
            Ui.Row(Ui.Chip(o.Status == "OPEN" ? "Đang mở" : "Đã đóng", o.Status == "OPEN" ? "ok" : "muted"),
                Ui.Text($"Ngày đặt {Ui.D(o.OrderDate)} · Số bộ: " + string.Join(", ", lines.Select(l => $"{l.DefaultSize}: {Ui.N(l.Sets)}"))),
                Ui.Btn("Kiểm tra đáp ứng", () => App.Main.Open("Kiểm tra đáp ứng", new CheckScreen(o.Id))),
                Ui.Btn("Điều chỉnh đơn", () => App.Main.Open("Điều chỉnh đơn", new AdjustScreen(o.Id))),
                Ui.Btn("Cấp phát", () => App.Main.Open("Cấp phát cho tổ", new IssueScreen(o.Id))),
                Ui.Btn("Quyết toán", () => App.Main.Open("Quyết toán & đóng đơn", new SettleScreen(o.Id))),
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
                    _sel = null; Reload(); App.Main.Status($"Đã xóa đơn {o.No}.", "ok");
                }, danger: true)),
            Stages(o),
            d.IsComplete ? null : Ui.Banner("CHƯA ĐỦ DỮ LIỆU: " + string.Join("; ", d.Issues.Select(i => i.Message).Distinct()), "warn"),
            Ui.Text("Phân rã theo chủng loại và size:", Ui.Muted),
            Ui.List(d.Breakdown, new (string, Func<BreakdownRow, string>, bool)[]
            {
                ("Chủng loại", b => $"{b.Variant} – {names.GetValueOrDefault(b.Variant, "")}", false), ("Size", b => b.VariantSize, false), ("Số lượng", b => Ui.N(b.Qty), true)
            }, maxHeight: 320));
    }
}

public sealed class AdjustScreen : Screen
{
    public override string Title => "Điều chỉnh đơn";
    public override string Subtitle => "Xem chênh lệch nhu cầu trước khi lưu; bắt buộc có lý do. Phiếu đã xác nhận không bị thay đổi, chỉ nhu cầu còn lại thay đổi (phiếu cấp sau tự bù theo sổ cân đối).";
    long? _order; bool _rebind; AdjustmentPreview? _preview; string _reason = "";
    readonly Dictionary<string, string> _sets = new();

    public AdjustScreen(long? orderId = null) { _order = orderId; }

    protected override Control Build()
    {
        var orders = Opts.Orders();
        if (_order is null || orders.All(o => o.Value != _order)) { _order = orders.FirstOrDefault()?.Value; _sets.Clear(); _preview = null; }
        var orderCb = Ui.Combo(orders, _order, 360, v => { _order = v; _sets.Clear(); _preview = null; Reload(); });
        if (_order is null) return Ui.Col(Ui.Row(Ui.Label("Đơn hàng", true), orderCb), Ui.Banner("Không có đơn đang mở.", "warn"));
        var o = X.Q.Orders().First(x => x.Id == _order);
        var cur = X.Orders.LoadLines(o.Id).ToDictionary(l => l.DefaultSize, l => l.Sets);
        var sizes = X.Q.ProductSizes(o.ProductId);
        foreach (var s in sizes) if (!_sets.ContainsKey(s)) _sets[s] = cur.TryGetValue(s, out var q) ? Ui.N(q) : "";
        var grid = SizeMatrix.Build(X.Cat.ProductSizeItems(o.ProductId), _sets, hint: s => $"hiện {Ui.N(cur.GetValueOrDefault(s))}");
        var rebind = new CheckBox { Content = "Áp dụng phiên bản BOM mới nhất cho phần chưa cấp", IsChecked = _rebind };
        rebind.IsCheckedChanged += (_, _) => { _rebind = rebind.IsChecked == true; _preview = null; };
        var reason = Ui.Input(420, "Lý do điều chỉnh (bắt buộc)", _reason); reason.TextChanged += (_, _) => _reason = reason.Text ?? "";
        List<OrderLine> NewLines() => sizes.Where(s => !string.IsNullOrWhiteSpace(_sets.GetValueOrDefault(s)))
            .Select(s => new OrderLine(s, Ui.Dec(_sets[s], "số bộ size " + s))).Where(l => l.Sets != 0).ToList();

        return Ui.Col(
            Ui.Row(Ui.Label("Đơn hàng", true), orderCb),
            Ui.Card("Số bộ mới", grid, rebind, Ui.Row(Ui.Label("Lý do", true), reason),
                Ui.Row(Ui.Btn("Xem chênh lệch", () => Ui.Try(() => { _preview = X.Adjust.Preview(o.Id, NewLines(), _rebind); Reload(); })),
                    Ui.Btn("Lưu điều chỉnh", () => Ui.Try(() =>
                    {
                        X.Adjust.Apply(o.Id, NewLines(), _reason, _rebind);
                        _preview = null; _reason = ""; _sets.Clear(); Reload();
                    }, "Đã lưu điều chỉnh, tạo phiên bản cấu hình mới và ghi nhật ký."), primary: true))),
            _preview is null ? null : Ui.Card("Chênh lệch nhu cầu theo mã NPL",
                _preview.Issues.Count > 0 ? Ui.Banner(string.Join("\n", _preview.Issues.Select(i => i.Message)), "warn") : null,
                _preview.Warnings.Count > 0 ? Ui.Banner(string.Join("\n", _preview.Warnings), "warn") : null,
                Ui.List(_preview.Deltas, new (string, Func<MaterialDelta, string>, bool)[]
                {
                    ("Mã NPL", d => d.Material, false), ("Trước", d => Ui.N(d.Before), true), ("Sau", d => Ui.N(d.After), true),
                    ("Chênh lệch", d => (d.Diff > 0 ? "+" : "") + Ui.N(d.Diff), true), ("Đã cấp", d => Ui.N(d.Issued), true)
                }, maxHeight: 320)),
            Ui.Card("Lịch sử cấu hình của đơn",
                Ui.List(X.Adjust.History(o.Id), new (string, Func<OrderVersionInfo, string>, bool)[]
                {
                    ("Phiên bản", v => v.No.ToString(), true), ("Thời điểm", v => Ui.DT(v.At), false), ("Lý do", v => v.Reason ?? "", false), ("BOM áp dụng", v => v.BomSummary, false)
                }, maxHeight: 240)));
    }
}
