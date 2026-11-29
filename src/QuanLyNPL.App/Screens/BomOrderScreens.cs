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
    // Nhập bảng định mức kỹ thuật
    TechSheet.Parsed? _tech; Dictionary<string, TechSheet.Mapping> _techMap = new(); long? _techFor;
    byte[]? _techData; TechSheet.Analysis? _ana; TechSheet.Layout? _layout; string? _techErr;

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
        foreach (var (t, label) in Types)
        {
            var rb = new RadioButton { Content = label, GroupName = "bt", IsChecked = _type == t, Margin = new Avalonia.Thickness(6, 0, 10, 0) };
            rb.IsCheckedChanged += (_, _) => { if (rb.IsChecked == true && _type != t) { _type = t; _version = null; Reload(); } };
            typeRow.Children.Add(rb);
        }
        var scopeRow = new WrapPanel();
        scopeRow.Children.Add(Ui.Label("Phạm vi", true));
        var rbSet = new RadioButton { Content = "Theo bộ", GroupName = "sc", IsChecked = _perSet, Margin = new Avalonia.Thickness(6, 0, 10, 0) };
        var rbVar = new RadioButton { Content = "Theo chủng loại", GroupName = "sc", IsChecked = !_perSet, IsEnabled = _type != BomType.DongGoi, Margin = new Avalonia.Thickness(6, 0, 10, 0) };
        rbSet.IsCheckedChanged += (_, _) => { if (rbSet.IsChecked == true && !_perSet) { _perSet = true; _version = null; Reload(); } };
        rbVar.IsCheckedChanged += (_, _) => { if (rbVar.IsChecked == true && _perSet) { _perSet = false; _version = null; Reload(); } };
        scopeRow.Children.Add(rbSet); scopeRow.Children.Add(rbVar);
        if (!_perSet) scopeRow.Children.Add(Ui.Combo(variants.Select(v => new Opt<long?>($"{v.Code} – {v.Name}", v.Id)), _variant, 240, v => { _variant = v; _version = null; Reload(); }));
        if (_type == BomType.DongGoi) scopeRow.Children.Add(Ui.Hint("BOM đóng gói luôn tính theo bộ."));

        var sameCust = X.Q.Products(p.CustomerId).Where(x => x.Id != p.Id && x.VariantCount > 0).Select(x => new Opt<long?>($"{x.Code} – {x.Name}", x.Id)).ToList();
        _copyFrom ??= sameCust.FirstOrDefault()?.Value;
        var head = Ui.Card(null,
            Ui.Row(Ui.Label("Mã hàng", true), prodCb, Ui.Chip("Khách hàng: " + p.CustomerCode, "muted"), Ui.Chip("Size: " + string.Join(", ", sizes), "muted"),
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
        public string? Mat; public string Mode = "*"; public string Waste = ""; public string Part = "";
        public Dictionary<string, string> Vals = new();
    }
    readonly List<NplRow> _rows = new();

    static readonly (string mode, string label)[] Modes = { ("*", "Chung (nền)"), ("V", "Theo vóc"), ("C", "Theo chiều cao"), ("S", "Theo size") };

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
            TechCard(bomId, p, items),
            Ui.Card($"{info.Name}",
                versions.Count == 0 ? Ui.Banner("BOM chưa có phiên bản nào: nhập định mức ở dưới rồi lưu phiên bản.", "warn")
                : Ui.Row(Ui.Label("Phiên bản"), Ui.Combo(versions.Select(v => new Opt<long?>($"v{v.No} – {Ui.DT(v.CreatedAt)}", v.Id)), _version, 240, v => { _version = v; Reload(); })),
                _version is long vv ? Resolved(vv, sizes, mats) : null),
            Ui.Card("Tạo phiên bản mới",
                Ui.Hint($"Mỗi NPL một dòng, chọn cách khai: Chung (một định mức cho mọi size) · Theo vóc · Theo chiều cao · Theo size. Định mức tính cho 1 {per}. " +
                        "Cùng một NPL dùng cho nhiều phần, mỗi phần thay đổi khác nhau (vd. thân theo chiều cao, tay theo vóc, túi dùng chung): thêm nhiều dòng cùng NPL, ghi Hạng mục khác nhau – nhu cầu NPL = tổng các hạng mục. " +
                        "Khi tính nhu cầu, hệ thống lấy theo thứ tự Size → Vóc → Chiều cao → Nền. Ô để trống = NPL không dùng ở size đó (tính 0), giống ô trống trên bảng định mức kỹ thuật. " +
                        $"Chỉ chọn được NPL của khách hàng {p.CustomerCode}. Có lỗi thì không lưu dòng nào."),
                Editor(mats, items, vocs, caos),
                Ui.Row(
                    Ui.Btn("+ Thêm NPL", () => { _rows.Add(new NplRow()); Reload(); }),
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

    /// <summary>
    /// Nhập BOM thẳng từ bảng định mức kỹ thuật (Tên NPL | Vị trí | ĐVT | Chiều cao | các cột vóc):
    /// ghép tên NPL với mã (nhớ theo khách hàng), hệ số ĐVT, mã theo chiều dài; xem trước rồi lưu phiên bản mới.
    /// </summary>
    Control TechCard(long bomId, ProductRow p, List<SizeItem> items)
    {
        if (_techFor != bomId) { _tech = null; _techData = null; _techFor = bomId; }
        var pick = Ui.BtnAsync(_techData is null ? "Chọn file bảng định mức kỹ thuật…" : "Chọn file khác…", async () =>
        {
            var path = await Ui.OpenPath("Chọn bảng định mức kỹ thuật", "xlsx", "Bảng tính Excel");
            if (path is null) return;
            LoadTech(path, p, items);
        }, primary: _techData is null);
        var tpl = Ui.BtnAsync("Tải mẫu", async () =>
        {
            var path = await Ui.SavePath("Lưu mẫu bảng định mức kỹ thuật", $"Mau bang dinh muc {p.Code}", "xlsx", "Bảng tính Excel");
            if (path is null) return;
            await using (var fs = File.Create(path)) TechSheet.WriteTemplate(fs, items);
            App.Main.Status("Đã lưu mẫu: " + path, "ok");
        });
        if (_techData is null)
            return Ui.Card("Nhập nhanh từ bảng định mức Excel (bố cục bất kỳ)", Ui.Row(pick, tpl),
                Ui.Hint("Dùng thẳng bảng định mức đang có, bố cục nào cũng được: bảng ngang (cột là vóc / chiều cao / size, tiêu đề size 1 hoặc 2 dòng) hoặc bảng dọc (mỗi dòng một NPL + size + định mức). " +
                        "Phần mềm tự đoán vai trò từng cột (mã / tên NPL, vị trí, ĐVT, định mức, chiều cao, các cột size…); đoán sai thì chọn lại – phần mềm nhớ cho lần sau. " +
                        "Ô gộp, khoảng 164-170, giá trị 2x28 đều đọc được; ô trống = không dùng."));
        var head = Ui.Row(pick, Ui.Btn("Hủy", () => { _tech = null; _techData = null; Reload(); }));
        var layoutBox = LayoutBox(p, items);
        if (_tech is null)
            return Ui.Card("Nhập bảng định mức Excel – ghép cột", head, layoutBox, Ui.Banner(_techErr ?? "Chưa đọc được bảng.", "warn"));

        var mats = App.X.Q.Materials(p.CustomerId).Where(m => m.CustomerId == p.CustomerId && m.Active).ToList();
        var opts = Opts.Materials(p.CustomerId);
        var map = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,Auto,Auto"), Margin = new Avalonia.Thickness(0, 4) };
        void Cell(Control c, int r, int col) { Grid.SetRow(c, r); Grid.SetColumn(c, col); c.Margin = new Avalonia.Thickness(0, 2, 12, 2); map.Children.Add(c); }
        map.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        string[] heads = { "Tên trên bảng (ĐVT)", "Mã NPL", "Hệ số → ĐVT tồn", "Mã theo chiều dài", "Mẫu mã ({L} = chiều dài)" };
        for (var i = 0; i < heads.Length; i++) Cell(Ui.Text(heads[i], Ui.Muted, true), 0, i);
        var row = 1;
        foreach (var n in _tech.Names)
        {
            var m = _techMap.GetValueOrDefault(n.Key) ?? new(null, null, null);
            map.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var key = n.Key; var byLen = m.Pattern is not null;
            Cell(Ui.Text($"{n.Name} ({n.Unit})"), row, 0);
            var cb = Ui.Combo(opts, m.Code, 300, v =>
            {
                var mat = mats.FirstOrDefault(x => x.Code == v);
                _techMap[key] = _techMap[key] with { Code = v, Factor = mat is null ? null : TechSheet.AutoFactor(n.Unit, mat.Unit) };
                Reload();
            });
            cb.Classes.Add("tech-mat"); cb.IsEnabled = !byLen;
            Cell(cb, row, 1);
            var auto = m.Code is { } code && mats.FirstOrDefault(x => x.Code == code) is { } mm ? TechSheet.AutoFactor(n.Unit, mm.Unit) : null;
            var f = Ui.Input(90, byLen ? "1 cái" : auto is null ? "cần nhập" : "tự", m.Factor is decimal fv && fv != auto ? Ui.N(fv) : null);
            f.IsEnabled = !byLen; f.Classes.Add("tech-factor");
            f.LostFocus += (_, _) =>
            {
                var t = (f.Text ?? "").Trim();
                _techMap[key] = _techMap[key] with { Factor = t.Length == 0 ? auto : TechSheet.TryQty(t, out var x) ? x : _techMap[key].Factor };
                Reload();
            };
            Cell(f, row, 2);
            var chk = new CheckBox { IsChecked = byLen, Content = new TextBlock { Text = "theo chiều dài" } };
            chk.IsCheckedChanged += (_, _) =>
            {
                _techMap[key] = chk.IsChecked == true ? _techMap[key] with { Pattern = _techMap[key].Pattern ?? Suggest(n.Name) } : _techMap[key] with { Pattern = null };
                Reload();
            };
            Cell(chk, row, 3);
            var pat = Ui.Input(140, "vd. K2C5-{L}", m.Pattern); pat.IsEnabled = byLen; pat.Classes.Add("tech-pattern");
            pat.LostFocus += (_, _) => { _techMap[key] = _techMap[key] with { Pattern = string.IsNullOrWhiteSpace(pat.Text) ? null : pat.Text.Trim() }; Reload(); };
            Cell(pat, row, 4);
            row++;
        }
        var plan = TechSheet.Build(_tech, items, _techMap, mats);
        var notes = new TextBlock { Text = string.Join("\n", plan.Notes), TextWrapping = Avalonia.Media.TextWrapping.Wrap, Foreground = Ui.Muted, FontSize = 12 };
        return Ui.Card($"Nhập bảng định mức Excel → {X.Bom.Info(bomId).Name}",
            head, layoutBox,
            Ui.Text("Ghép NPL trên bảng với danh mục", null, true),
            new ScrollViewer { Content = map, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto },
            Ui.Hint("Ghép mỗi tên NPL trên bảng với mã NPL (phần mềm nhớ cho khách hàng này). Hệ số để trống = tự (cùng ĐVT = 1, cm → m = 0,01). " +
                    "Khóa 2 chiều tồn theo chiều dài: tích \"theo chiều dài\", mẫu mã vd. K2C5-{L} → ô 61 = 1 cái K2C5-61."),
            plan.Errors.Count > 0 ? Ui.Banner(string.Join("\n", plan.Errors), "warn") : Ui.Banner($"Sẵn sàng: {plan.Lines.Count} dòng định mức cho {plan.Lines.Select(l => (l.MaterialCode, l.Part)).Distinct().Count()} NPL / vị trí.", "ok"),
            plan.MissingLengthCodes.Count == 0 ? null : Ui.Btn($"Tạo {plan.MissingLengthCodes.Count} mã theo chiều dài còn thiếu", () => Ui.Try(() =>
            {
                foreach (var (code, name) in plan.MissingLengthCodes) X.Cat.AddMaterial(code, name, "cái", p.CustomerId);
                Reload();
            }, $"Đã tạo {plan.MissingLengthCodes.Count} mã NPL (ĐVT cái).")),
            new Expander { Header = "Cách khai phần mềm tự chọn cho từng NPL / vị trí", Content = notes },
            Ui.Row(Ui.Btn("Lưu phiên bản BOM mới", () => Ui.Try(() =>
            {
                if (plan.Errors.Count > 0) throw new BusinessException(string.Join("\n", plan.Errors));
                _version = X.Bom.AddVersion(bomId, DateTime.Now, plan.Lines);
                TechSheet.SaveMappings(X.C, p.CustomerId, _techMap);
                if (_ana is not null && _layout is not null) TechSheet.SaveRoles(X.C, p.CustomerId, _ana, _layout);
                _tech = null; _techData = null; _editFor = null; Reload();
            }, "Đã lưu phiên bản BOM từ bảng định mức kỹ thuật."), primary: true)));
    }

    static string Suggest(string name)
    {
        var k = TechSheet.Key(name).Replace("KHOA", "K").Replace("CHIEU", "C").Replace("#", "").Replace(" ", "");
        return (k.Length > 8 ? k[..8] : k) + "-{L}";
    }

    /// <summary>Đọc file bảng định mức kỹ thuật (dùng cả cho kiểm thử tự động).</summary>
    public void LoadTech(string path, ProductRow p, List<SizeItem> items)
    {
        _techData = File.ReadAllBytes(path);
        Analyze(p, items, null, null, null);
    }

    void Analyze(ProductRow p, List<SizeItem> items, int? sheet, int? header, int? header2)
    {
        var remembered = TechSheet.LoadRoles(X.C, p.CustomerId);
        try { _ana = TechSheet.Analyze(_techData!, items, sheet, header, header2, remembered); }
        catch (BusinessException ex)
        {   // không tự tìm được tiêu đề: mở bố cục để người dùng chọn tay
            _ana = TechSheet.Analyze(_techData!, items, sheet ?? 1, header ?? 1, header2 ?? 0, remembered);
            _techErr = ex.Message;
        }
        _layout = _ana.Layout with { Roles = new Dictionary<int, TechSheet.Role>(_ana.Layout.Roles) };
        Reparse(p, items);
    }

    void Reparse(ProductRow p, List<SizeItem> items)
    {
        try
        {
            _tech = TechSheet.Read(_techData!, items, _layout!);
            var fresh = TechSheet.LoadMappings(X.C, p.CustomerId, _tech.Names);
            foreach (var k in fresh.Keys.ToList()) if (_techMap.TryGetValue(k, out var mine)) fresh[k] = mine;   // giữ lựa chọn đang làm dở
            _techMap = fresh; _techErr = null;
        }
        catch (BusinessException ex) { _tech = null; _techErr = ex.Message; }
        Reload();
    }

    /// <summary>Bố cục bảng: trang, dòng tiêu đề, vai trò từng cột (tự đoán, sửa được).</summary>
    Control LayoutBox(ProductRow p, List<SizeItem> items)
    {
        var a = _ana!; var L = _layout!;
        var sheet = Ui.Combo(a.Sheets.Select((n, i) => new Opt<int>(n, i + 1)), L.Sheet, 200, v => Analyze(p, items, v, null, null));
        var hr = Ui.Input(60, null, L.HeaderRow.ToString()); var h2 = Ui.Input(60, "0", L.Header2Row == 0 ? "" : L.Header2Row.ToString());
        var roleOpts = TechSheet.Roles.Select(r => new Opt<TechSheet.Role>(r.Label, r.Role)).ToList();
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto") };
        var sizeGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto") };
        int row = 0, srow = 0;
        void Add(Grid g, ref int r, params Control[] cs)
        {
            g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (var i = 0; i < cs.Length; i++) { Grid.SetRow(cs[i], r); Grid.SetColumn(cs[i], i); cs[i].Margin = new Avalonia.Thickness(0, 2, 12, 2); g.Children.Add(cs[i]); }
            r++;
        }
        Add(grid, ref row, Ui.Text("Cột", Ui.Muted, true), Ui.Text("Tiêu đề", Ui.Muted, true), Ui.Text("Dữ liệu mẫu", Ui.Muted, true), Ui.Text("Vai trò", Ui.Muted, true));
        var sizeCols = 0;
        foreach (var c in a.Columns)
        {
            var role = L.Roles.GetValueOrDefault(c.Col);
            var col = c.Col;
            var cb = Ui.Combo(roleOpts, role, 280, v => { _layout!.Roles[col] = v; Reparse(p, items); });
            cb.Classes.Add("tech-role");
            var letter = ClosedXML.Excel.XLHelper.GetColumnLetterFromNumber(c.Col);
            if (TechSheet.IsSizeCol(c.Guess)) { sizeCols++; Add(sizeGrid, ref srow, Ui.Text(letter, Ui.Muted), Ui.Text(c.Header), cb); }
            else Add(grid, ref row, Ui.Text(letter, Ui.Muted), Ui.Text(c.Header.Length > 0 ? c.Header : "(trống)"), new TextBlock { Text = c.Samples, Foreground = Ui.Muted, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis, MaxWidth = 420, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }, cb);
        }
        var sizeHeads = a.Columns.Where(c => TechSheet.IsSizeCol(c.Guess)).Select(c => c.Header).ToList();
        return new Expander
        {
            Header = $"Bố cục bảng: trang \"{a.Sheets[L.Sheet - 1]}\", tiêu đề dòng {L.HeaderRow}{(L.Header2Row > 0 ? $" + {L.Header2Row}" : "")}, {a.Columns.Count(c => !TechSheet.IsSizeCol(c.Guess))} cột thông tin, {sizeCols} cột size" +
                     (sizeHeads.Count > 0 ? $" ({sizeHeads.First()} … {sizeHeads.Last()})" : ""),
            IsExpanded = _tech is null, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
            Content = Ui.Col(
                Ui.Row(Ui.Label("Trang"), sheet, Ui.Label("Dòng tiêu đề"), hr, Ui.Label("Dòng tiêu đề size thứ 2 (nếu có)"), h2,
                    Ui.Btn("Đọc lại", () => Ui.Try(() => Analyze(p, items, L.Sheet, int.Parse(hr.Text ?? "1"), string.IsNullOrWhiteSpace(h2.Text) ? 0 : int.Parse(h2.Text))))),
                new ScrollViewer { Content = grid, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto },
                sizeCols == 0 ? null : new Expander { Header = $"{sizeCols} cột size (tự nhận theo lưới size)", Content = sizeGrid },
                Ui.Hint("Vai trò: Mã / Tên NPL, Vị trí (hạng mục), ĐVT, Hao hụt %, Định mức (bảng dọc: một cột giá trị), Chiều cao / Vóc / Size của dòng (trống = mọi size; nhận 158, 164-170, S;M, V:110, C:56, *), " +
                        "Cột vóc / chiều cao / size (bảng ngang: tiêu đề cột là size). Phần mềm nhớ vai trò theo tiêu đề cột cho khách hàng này."))
        };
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
        var headers = new List<string> { "Mã NPL", "Hạng mục", "Cách khai", "Hao hụt %" }.Concat(sizes).ToList();
        var rows = new List<object?[]>();
        foreach (var g in keys.GroupBy(k => k.m))
        {
            foreach (var k in g)
            {
                var cells = new List<object?> { k.m, k.part, How(k), res.First(r => r.Material == k.m && r.Part == k.part).Waste };
                cells.AddRange(sizes.Select(z => { var c = res.First(r => r.Material == k.m && r.Part == k.part && r.Size == z); return (object?)(c.Usage is decimal u ? Ui.N(u) : "–"); }));
                rows.Add(cells.ToArray());
            }
            if (multi.Contains(g.Key))
            {   // tổng định mức trước hao hụt của NPL (cộng các hạng mục)
                var cells = new List<object?> { g.Key, "= Tổng", "cộng các hạng mục", "" };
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
            gaps > 0 ? Ui.Hint($"Ô \"–\": NPL / hạng mục không dùng ở size đó (ô trống khi khai = không dùng, tính 0) – {gaps} ô. Kiểm tra lại nếu ô nào thật ra là quên nhập.") : null,
            Ui.Table(new ReportTable("", Array.Empty<string>(), headers, rows), maxHeight: 340),
            Ui.Hint("Bảng hiện định mức đã tra cho từng size theo ưu tiên Size → Vóc → Chiều cao → Nền (trong từng hạng mục). NPL có nhiều hạng mục có thêm dòng \"= Tổng\" (chưa gồm hao hụt)."));
    }

    Control Editor(List<Opt<string>> mats, List<SizeItem> items, List<string> vocs, List<string> caos)
    {
        var matrix = vocs.Count > 0 && items.All(i => i.IsMatrix);
        var modes = Modes.Where(m => matrix || m.mode is "*" or "S").Select(m => new Opt<string>(m.label, m.mode)).ToList();
        var col = new StackPanel { Spacing = 10 };
        foreach (var r in _rows.ToList())
        {
            var mat = Ui.Combo(mats, r.Mat, double.NaN, v => r.Mat = v); mat.MinWidth = 240; mat.Classes.Add("bom-mat");
            var mode = Ui.Combo(modes, r.Mode, 160, v => { r.Mode = v; Reload(); });
            var waste = Ui.Input(80, "0", r.Waste); waste.HorizontalContentAlignment = HorizontalAlignment.Right; waste.TextChanged += (_, _) => r.Waste = waste.Text ?? "";
            var part = Ui.Input(130, "vd. Thân, Tay", r.Part); part.TextChanged += (_, _) => r.Part = part.Text ?? "";
            Control values = r.Mode switch
            {
                "V" => Axis(r, vocs, "Vóc ", BomScope.Voc),
                "C" => Axis(r, caos, "Cao ", BomScope.Cao),
                "S" => SizeMatrix.Build(items, r.Vals, unit: "", totals: false, watermark: "định mức"),
                _ => Ui.Row(Single(r))
            };
            col.Children.Add(new Border
            {
                BorderBrush = Ui.Line, BorderThickness = new Avalonia.Thickness(0, 0, 0, 1), Padding = new Avalonia.Thickness(0, 0, 0, 8),
                Child = Ui.Col(Ui.Row(Ui.Label("NPL"), mat, Ui.Label("Hạng mục"), part, Ui.Label("Cách khai"), mode, Ui.Label("Hao hụt %"), waste,
                    Ui.Btn("✕ Bỏ NPL", () => { _rows.Remove(r); Reload(); }, danger: true)), values)
            });
        }
        return col;
    }

    static Control Single(NplRow r)
    {
        var tb = Ui.Input(110, "định mức chung", r.Vals.GetValueOrDefault("*", "")); tb.HorizontalContentAlignment = HorizontalAlignment.Right;
        tb.TextChanged += (_, _) => r.Vals["*"] = tb.Text ?? "";
        return tb;
    }

    static Control Axis(NplRow r, List<string> keys, string label, Func<string, string> code)
    {
        var w = new WrapPanel();
        foreach (var k in keys)
        {
            var c = code(k);
            var tb = Ui.Input(80, "định mức", r.Vals.GetValueOrDefault(c, "")); tb.HorizontalContentAlignment = HorizontalAlignment.Right;
            tb.TextChanged += (_, _) => r.Vals[c] = tb.Text ?? "";
            w.Children.Add(new StackPanel { Margin = new Avalonia.Thickness(0, 0, 10, 4), Children = { Ui.Text(label + k, Ui.Muted), tb } });
        }
        return w;
    }

    /// <summary>Đổi bộ nhập thành dòng BOM: mỗi NPL ghi đủ giá trị theo cách khai đã chọn.</summary>
    List<BomLineInput> Lines(List<string> vocs, List<string> caos, List<string> sizes)
    {
        var res = new List<BomLineInput>();
        var dup = _rows.Where(r => !string.IsNullOrEmpty(r.Mat)).GroupBy(r => (r.Mat, Part: r.Part.Trim().ToUpperInvariant())).FirstOrDefault(g => g.Count() > 1);
        if (dup is not null)
            throw new BusinessException($"NPL {dup.Key.Mat} có {dup.Count()} dòng cùng hạng mục \"{dup.First().Part.Trim()}\". " +
                "Nếu NPL dùng cho nhiều phần (vd. thân theo chiều cao, tay theo vóc, túi dùng chung) hãy ghi Hạng mục khác nhau cho từng dòng – các hạng mục được cộng dồn; nếu là một phần thì gộp thành một dòng.");
        foreach (var (r, i) in _rows.Where(r => !string.IsNullOrEmpty(r.Mat)).Select((r, i) => (r, i + 1)))
        {
            var waste = string.IsNullOrWhiteSpace(r.Waste) ? 0m : Ui.Dec(r.Waste, $"hao hụt NPL {r.Mat}");
            var keys = r.Mode switch { "V" => vocs.Select(BomScope.Voc).ToList(), "C" => caos.Select(BomScope.Cao).ToList(), "S" => sizes, _ => new List<string> { "*" } };
            foreach (var k in keys)
                if (!string.IsNullOrWhiteSpace(r.Vals.GetValueOrDefault(k)))
                    res.Add(new BomLineInput(r.Mat!, k, TechSheet.TryQty(r.Vals[k], out var q) ? q : Ui.Dec(r.Vals[k], $"định mức {r.Mat} ({BomScope.Label(k)})"), waste, r.Part.Trim()));
        }
        if (res.Count == 0) throw new BusinessException("Chưa nhập định mức nào.");
        return res;
    }

    /// <summary>Nạp phiên bản vào bộ nhập: chọn cách khai gọn nhất mô tả đúng định mức đã có.</summary>
    void CopyLines(long versionId, List<string> vocs, List<string> caos, List<string> sizes)
    {
        _rows.Clear();
        var res = X.Bom.Resolve(versionId);
        foreach (var g in X.Q.BomLines(versionId).GroupBy(l => (l.Material, l.Part)))
        {
            var scopes = g.Select(l => l.Size).ToList();
            var r = new NplRow { Mat = g.Key.Material, Part = g.Key.Part, Waste = g.First().Waste == 0 ? "" : Ui.N(g.First().Waste) };
            string? Val(string size) => res.FirstOrDefault(x => x.Material == g.Key.Material && x.Part == g.Key.Part && x.Size == size).Usage is decimal u ? Ui.N(u) : null;
            if (scopes.All(x => x == "*")) { r.Mode = "*"; r.Vals["*"] = Ui.N(g.First().Usage); }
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
                    : Ui.Btn("Mở lại đơn", () => Ui.Try(() => { X.Orders.SetStatus(o.Id, true); Reload(); }, "Đã mở lại đơn."))),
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
