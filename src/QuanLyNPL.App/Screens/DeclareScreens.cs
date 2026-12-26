using Avalonia.Controls;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

internal static class Opts
{
    public static List<Opt<long?>> Customers(bool activeOnly = true, string? all = null)
    {
        var l = App.X.Q.Customers(activeOnly).Select(c => new Opt<long?>($"{c.Code} – {c.Name}", c.Id)).ToList();
        if (all is not null) l.Insert(0, new Opt<long?>(all, null));
        return l;
    }

    public static List<Opt<long?>> Products(bool activeOnly = true, long? customerId = null) =>
        App.X.Q.Products(customerId, activeOnly).Select(p => new Opt<long?>($"{p.Code} – {p.Name} ({p.CustomerCode})", p.Id)).ToList();

    public static List<Opt<string>> Materials(long? customerId, bool activeOnly = true) =>
        App.X.Q.Materials(customerId, activeOnly).Where(m => customerId is null || m.CustomerId == customerId)
            .Select(m => new Opt<string>($"{m.Code} – {m.Name} ({m.Unit})", m.Code)).ToList();

    /// <summary>
    /// Đơn đang làm: chọn đơn ở màn nào thì các màn khác (nhập / đóng thùng / xuất thành phẩm, cấp phát, trả – bù, kiểm tra đáp ứng…) mở ra với đúng đơn đó,
    /// không phải chọn lại mỗi màn.
    /// </summary>
    public static long? WorkingOrder { get; set; }

    /// <summary>Đơn mặc định của ô chọn đơn: đơn đang làm nếu có trong danh sách, không thì đơn đầu tiên.</summary>
    public static long? DefaultOrder(List<Opt<long?>> orders) =>
        WorkingOrder is long w && orders.Any(o => o.Value == w) ? w : orders.FirstOrDefault(o => o.Value is not null)?.Value;

    public static List<Opt<long?>> Orders(bool openOnly = true) =>
        App.X.Q.Orders(status: openOnly ? "OPEN" : null).Select(o => new Opt<long?>($"{o.No} – {o.ProductCode} ({o.CustomerCode}){(o.Status == "OPEN" ? "" : " · đã đóng")}", o.Id)).ToList();
}

public sealed class CustomerScreen : Screen
{
    public override string Title => "Khách hàng";
    public override string Subtitle => "Mã khách hàng không trùng. Khách hàng đã phát sinh dữ liệu không xóa, chỉ chuyển ngừng sử dụng.";
    CustomerRow? _sel;

    protected override Control Build()
    {
        var code = Ui.Input(140, "Mã"); var name = Ui.Input(300, "Tên khách hàng");
        var addr = Ui.Input(380, "Địa chỉ", _sel?.Address); var phone = Ui.Input(180, "Điện thoại", _sel?.Phone);
        if (_sel is not null) { code.Text = _sel.Code; name.Text = _sel.Name; }
        return Ui.Col(
            ReadOnlyNote("Khách hàng"), AdminOnly(Ui.Col(
            Ui.Card("Khai báo khách hàng", Ui.Row(Ui.Label("Mã", true), code, Ui.Label("Tên", true), name,
                Ui.Btn("Lưu khách hàng", () => Ui.Try(() => { X.Cat.AddCustomer(Ui.Req(code, "mã"), Ui.Req(name, "tên"), addr.Text, phone.Text); Reload(); }, "Đã lưu khách hàng."), primary: true),
                Ui.Btn("Sửa tên khách hàng đang chọn", () => Ui.Try(() =>
                {
                    if (_sel is null) throw new BusinessException("Chọn một khách hàng trong danh sách.");
                    X.Cat.UpdateCustomer(_sel.Id, Ui.Req(name, "tên")); Reload();
                }, "Đã sửa tên khách hàng.")))),
            null)),
            // Liên hệ: thông tin vận hành (in trên phiếu), sửa được ở cả bản Khách hàng
            Ui.Card(_sel is null ? "Liên hệ khách hàng (địa chỉ, điện thoại in trên phiếu)" : $"Liên hệ {_sel.Code} – {_sel.Name}",
                Ui.Row(Ui.Label("Địa chỉ"), addr, Ui.Label("Điện thoại liên hệ"), phone,
                    Ui.Btn("Lưu liên hệ", () => Ui.Try(() =>
                    {
                        if (_sel is null) throw new BusinessException("Chọn một khách hàng trong danh sách (khách hàng mới: nhập địa chỉ, điện thoại rồi bấm Lưu khách hàng).");
                        X.Cat.UpdateCustomerContact(_sel.Id, addr.Text, phone.Text); var id = _sel.Id; Reload();
                    }, "Đã lưu liên hệ khách hàng."), primary: true))),
            Ui.Card("Danh sách khách hàng", AdminOnly(Ui.Row(Ui.Btn("Ngừng sử dụng / Dùng lại khách hàng đang chọn", () => Ui.Try(() =>
            {
                if (_sel is null) throw new BusinessException("Chọn một khách hàng trong danh sách.");
                X.Cat.SetCustomerActive(_sel.Id, !_sel.Active); Reload();
            }, "Đã cập nhật trạng thái.")),
                Dialog.DeleteBtn("Xóa khách hàng đang chọn", () => _sel is null ? null : $"khách hàng {_sel.Code}", () => X.Delete.DeleteCustomer(_sel!.Id), () => { _sel = null; Reload(); }))), Ui.SearchList("customers", X.Q.Customers(), new (string, Func<CustomerRow, string>, bool)[]
            {
                ("Mã", c => c.Code, false), ("Tên", c => c.Name, false), ("Địa chỉ", c => c.Address ?? "", false), ("Điện thoại", c => c.Phone ?? "", false),
                ("Mã hàng", c => X.Q.Products(c.Id).Count.ToString(), true), ("NPL", c => X.Q.Materials(c.Id).Count.ToString(), true),
                ("Trạng thái", c => c.Active ? "Đang dùng" : "Ngừng sử dụng", false)
            }.Where(col => !(Edition.IsLite && col.Item1 == "NPL")).ToArray(), c => { _sel = c; if (c is not null) { code.Text = c.Code; name.Text = c.Name; addr.Text = c.Address; phone.Text = c.Phone; } })));
    }
}

public sealed class MaterialScreen : Screen
{
    public override string Title => "Nguyên phụ liệu";
    public override string Subtitle => "Mỗi NPL thuộc một khách hàng; mã NPL duy nhất toàn hệ thống. Mỗi loại/màu/quy cách cần tồn riêng là một mã riêng. Thông tin kho (nhóm, màu, quy cách, nhà cung cấp, tồn tối thiểu / tối đa, vị trí) sửa được ở mọi bản.";
    long? _filter; MaterialRow? _sel;

    protected override Control Build()
    {
        _st = null;
        var cust = Ui.Combo(Opts.Customers(), _filter);
        var code = Ui.Input(140, "Mã NPL", _sel?.Code); var name = Ui.Input(220, "Tên", _sel?.Name); var unit = Ui.Input(80, "ĐVT", _sel?.Unit); var note = Ui.Input(200, "Ghi chú", _sel?.Note);
        var unassigned = X.Cat.UnassignedMaterials();
        return Ui.Col(
            unassigned.Count > 0 ? Ui.Banner($"Có {unassigned.Count} NPL chưa gán khách hàng: {string.Join(", ", unassigned.Take(10))}. Chọn NPL, chọn khách hàng rồi bấm \"Gán khách hàng\".", "warn") : null,
            // UX-25 (mục 78): danh sách NPL lên đầu màn (trước: nằm dưới 4 khung khai báo / Excel / thông tin kho / quy đổi)
            Ui.Row(Ui.Label("Lọc theo khách hàng"), Ui.Combo(Opts.Customers(false, "Tất cả khách hàng"), _filter, 260, v => { _filter = v; Reload(); }),
                _filter is not long fk || !Edition.CanDeclareNpl ? null : Ui.BtnAsync("Xóa mọi NPL chưa dùng của khách hàng này", async () =>
                {
                    var kc = X.Q.Customers().First(k => k.Id == fk).Code;
                    if (!await Dialog.Confirm("Xóa NPL chưa dùng", $"Xóa hẳn mọi NPL của khách hàng {kc} CHƯA dùng ở BOM, phiếu kho, kiểm kê…?\nNPL đã dùng được giữ lại. Dùng khi nhập nhầm danh mục.", "Xóa", danger: true)) return;
                    var (n, kept) = X.Delete.DeleteUnusedMaterials(fk);
                    _sel = null; Reload();
                    await Dialog.Info("Đã xóa NPL chưa dùng", $"Đã xóa {n} NPL." + (kept.Count > 0 ? $"\nGiữ lại {kept.Count} NPL đang dùng: {string.Join(", ", kept.Take(20))}{(kept.Count > 20 ? " …" : "")}" : ""));
                }, danger: true)),
            Ui.Card("Danh sách nguyên phụ liệu (chọn để sửa)", Ui.SearchList("materials", X.Q.Materials(_filter), new (string, Func<MaterialRow, string>, bool)[]
            {
                ("Mã", m => m.Code, false), ("Tên", m => m.Name, false), ("Nhóm", m => m.Group ?? "", false), ("Màu", m => m.Color ?? "", false), ("Quy cách", m => m.Spec ?? "", false),
                ("Khách hàng", m => m.CustomerCode.Length > 0 ? m.CustomerCode : "(chưa gán)", false), ("ĐVT", m => m.Unit, false),
                ("Nhập theo", m => m.AltUnit is null ? "" : $"1 {m.AltUnit} = {Ui.N(m.AltFactor ?? 0)} {m.Unit}", false), ("NCC chính", m => m.SupplierCode, false),
                ("Tồn thực tế", m => Ui.N(St(m.Code).oh), true), ("Khả dụng", m => Ui.N(St(m.Code).av), true),
                ("Tối thiểu", m => m.MinQty is decimal v ? Ui.N(v) : "", true), ("Tối đa", m => m.MaxQty is decimal v ? Ui.N(v) : "", true), ("Mức tồn", m => St(m.Code).lv, false),
                ("Vị trí", m => m.Location ?? "", false), ("Trạng thái", m => m.Active ? "Đang dùng" : "Ngừng sử dụng", false), ("Ghi chú", m => m.Note ?? "", false)
            }, m => { if (m is not null && m.Code != _sel?.Code) { _sel = m; _alt = m.AltUnit ?? ""; _factor = m.AltFactor is decimal f ? Ui.N(f) : ""; Reload(); } }, isSelected: m => m.Code == _sel?.Code)),
            ReadOnlyNote("Danh mục NPL", true), NplOnly(Ui.Col(
            Ui.Card("Khai báo / sửa NPL",
                Ui.Row(Ui.Label("Khách hàng", true), cust, Ui.Label("Mã", true), code, Ui.Label("Tên", true), name, Ui.Label("ĐVT", true), unit, Ui.Label("Ghi chú"), note),
                Ui.Row(
                    Ui.Btn("Lưu NPL mới", () => Ui.Try(() =>
                    {
                        var k = Ui.Sel<long?>(cust) ?? throw new BusinessException("Phải chọn khách hàng cho NPL.");
                        var full = X.Cat.CodeWithPrefix(k, Ui.Req(code, "mã NPL"));
                        X.Cat.AddMaterial(full, Ui.Req(name, "tên"), Ui.Req(unit, "đơn vị tính"), k, note.Text);
                        _filter = k; _sel = null; Reload(); App.Main.Status($"Đã lưu NPL {full}.", "ok");
                    }), primary: true),
                    _sel is null ? null : Ui.Btn("Khai báo mới", () => { _sel = null; Reload(); }),
                    Ui.Btn("Cập nhật tên/ĐVT/ghi chú của NPL đang chọn", () => Ui.Try(() =>
                    {
                        if (_sel is null) throw new BusinessException("Chọn một NPL trong danh sách.");
                        X.Cat.UpdateMaterial(_sel.Code, Ui.Req(name, "tên"), Ui.Req(unit, "đơn vị tính"), note.Text); Reload();
                    }, "Đã cập nhật NPL.")),
                    Ui.Btn("Gán khách hàng", () => Ui.Try(() =>
                    {
                        if (_sel is null) throw new BusinessException("Chọn một NPL trong danh sách.");
                        X.Cat.AssignMaterialCustomer(_sel.Code, Ui.Sel<long?>(cust) ?? throw new BusinessException("Chọn khách hàng.")); Reload();
                    }, "Đã gán khách hàng.")),
                    Ui.Btn("Ngừng sử dụng / Dùng lại", () => Ui.Try(() =>
                    {
                        if (_sel is null) throw new BusinessException("Chọn một NPL trong danh sách.");
                        X.Cat.SetMaterialActive(_sel.Code, !_sel.Active); Reload();
                    }, "Đã cập nhật trạng thái.")),
                    Dialog.DeleteBtn("Xóa NPL đang chọn", () => _sel is null ? null : $"NPL {_sel.Code} – {_sel.Name}", () => X.Delete.DeleteMaterial(_sel!.Code), () => { _sel = null; Reload(); })),
                Ui.Hint("Quy ước mã NPL = <mã KH>-<mã>: gõ \"VAI-CHINH\" cho khách KH307 sẽ lưu thành \"KH307-VAI-CHINH\" (file Excel cũng vậy). Chọn một dòng để nạp vào ô nhập khi cần sửa. NPL đã có giao dịch thì không đổi đơn vị tính; đã dùng thì không đổi khách hàng."),
                Ui.Sel<long?>(cust) is long pk && X.Q.Materials(pk).Any(m => m.CustomerId == pk && !m.Code.StartsWith(X.Q.Customers().First(c => c.Id == pk).Code + "-", StringComparison.OrdinalIgnoreCase))
                    ? Ui.BtnAsync("Thêm tiền tố mã KH cho NPL cũ của khách hàng này…", async () =>
                    {
                        if (!await Dialog.Confirm("Đổi mã NPL", "Thêm tiền tố mã khách hàng cho mọi NPL chưa có? BOM, phiếu, tồn kho giữ nguyên (gắn theo NPL, không theo chữ mã). File Excel cũ vẫn nhập được (tự tra mã mới).", "Đổi mã")) return;
                        var (n, skip) = X.Cat.PrefixExistingCodes(pk); Reload();
                        await Dialog.Info("Đổi mã NPL", $"Đã đổi {n} mã." + (skip.Count > 0 ? "\nBỏ qua: " + string.Join(", ", skip) : ""));
                    }) : null),
            Ui.Card("Nhập danh mục NPL từ Excel",
                Ui.Row(
                    Ui.BtnAsync("Tải file mẫu (kèm NPL hiện có của khách hàng)", async () =>
                    {
                        var k = Ui.Sel<long?>(cust) ?? throw new BusinessException("Chọn khách hàng trước.");
                        var kc = X.Q.Customers().First(c => c.Id == k).Code;
                        var path = await Ui.SaveDoc(Ui.KMauExcel, null, null, $"Mau NPL {kc}", "xlsx");
                        if (path is null) return;
                        using (var fs = File.Create(path)) MaterialExcel.WriteTemplate(X.Q.Materials(k).Where(m => m.CustomerId == k), fs);
                        App.Main.Status("Đã lưu file mẫu: " + path, "ok");
                    }),
                    Ui.BtnAsync("Nhập từ Excel", async () =>
                    {
                        var k = Ui.Sel<long?>(cust) ?? throw new BusinessException("Chọn khách hàng trước.");
                        var path = await Ui.OpenPath("Chọn file danh mục NPL", "xlsx", "Bảng tính Excel");
                        if (path is null) return;
                        List<MaterialExcelLine> rows;
                        await using (var fs = ExcelFile.OpenRead(path)) rows = MaterialExcel.Read(fs);
                        var kc = X.Q.Customers().First(c => c.Id == k).Code;
                        if (!await Dialog.Confirm("Nhập NPL từ Excel", $"Nhập {rows.Count} dòng NPL cho khách hàng {kc}? Mã mới được thêm; mã đã có được cập nhật tên / ĐVT / ghi chú / quy đổi.", "Nhập")) return;
                        var (added, updated) = X.Cat.ImportMaterials(k, rows, prefix: true);
                        _filter = k; Reload();
                        await Dialog.Info("Đã nhập NPL", $"Thêm mới {added} mã, cập nhật {updated} mã cho khách hàng {kc}.");
                    }, primary: false)),
                Ui.Hint("Cột: Mã NPL, Tên, ĐVT tồn, Ghi chú, Đơn vị nhập phụ (vd. kg), Hệ số quy đổi. Kiểm tra toàn bộ file trước khi ghi: có lỗi ở dòng nào thì báo theo số dòng và không ghi dòng nào.")))),
            WarehouseCard(),
            NplOnly(ConversionCard()));

    }

    string _alt = "", _factor = "", _gsm = "", _width = "";
    Dictionary<string, (decimal oh, decimal av, string lv)>? _st;
    (decimal oh, decimal av, string lv) St(string code)
    {
        _st ??= X.Reports.CurrentStock().Rows.ToDictionary(r => (string)r[0]!, r => ((decimal)r[5]!, (decimal)r[7]!, (string)r[10]!));
        return _st.GetValueOrDefault(code);
    }

    /// <summary>Thông tin kho của NPL đang chọn: nhóm, màu, quy cách, nhà cung cấp chính, tồn tối thiểu / tối đa, vị trí lưu kho.</summary>
    Control WarehouseCard()
    {
        if (_sel is null) return Ui.Card("Thông tin kho", Ui.Hint("Chọn một NPL trong danh sách để khai báo nhóm, màu, quy cách, nhà cung cấp, tồn tối thiểu / tối đa và vị trí lưu kho."));
        var m = _sel;
        var groups = X.Wh.Groups();
        var grp = new AutoCompleteBox { Width = 180, Text = m.Group, ItemsSource = groups, FilterMode = AutoCompleteFilterMode.ContainsOrdinal, Watermark = "vd. Vải, Chỉ, Nhãn", MinimumPrefixLength = 0 };
        var color = Ui.Input(140, "Màu", m.Color); var spec = Ui.Input(200, "Quy cách / khổ", m.Spec); var loc = Ui.Input(160, "vd. K1-T2-03", m.Location);
        var min = Ui.Input(110, "Tối thiểu", m.MinQty is decimal a ? Ui.N(a) : ""); var max = Ui.Input(110, "Tối đa", m.MaxQty is decimal b ? Ui.N(b) : "");
        var sups = X.Wh.Suppliers().Where(x => x.Active || x.Id == m.SupplierId).Select(x => new Opt<long?>($"{x.Code} – {x.Name}", x.Id)).ToList(); sups.Insert(0, new Opt<long?>("(chưa chọn)", null));
        var sup = Ui.Combo(sups, m.SupplierId, 260);
        decimal? Opt(TextBox t, string f) => string.IsNullOrWhiteSpace(t.Text) ? null : Ui.Dec(t.Text, f);
        return Ui.Card($"Thông tin kho – {m.Code} ({m.Name}), ĐVT {m.Unit}",
            Ui.Row(Ui.Label("Nhóm NPL"), grp, Ui.Label("Màu"), color, Ui.Label("Quy cách"), spec),
            Ui.Row(Ui.Label("Nhà cung cấp chính"), sup, Ui.Label("Tồn tối thiểu"), min, Ui.Label("Tồn tối đa"), max, Ui.Label("Vị trí lưu kho"), loc),
            Ui.Row(Ui.Btn("Lưu thông tin kho", () => Ui.Try(() =>
            {
                X.Wh.SetMaterialInfo(m.Code, new MaterialInfo(grp.Text, color.Text, spec.Text, Ui.Sel<long?>(sup), Opt(min, "tồn tối thiểu"), Opt(max, "tồn tối đa"), loc.Text));
                _sel = X.Q.Materials().First(x => x.Code == m.Code); Reload();
            }, "Đã lưu thông tin kho."), primary: true),
                Ui.Hint("Tồn tối thiểu: khả dụng ≤ mức này thì báo Sắp hết – chỉ khi NPL có trong BOM của đơn đang mở (Tổng quan › Tình hình kho chung, báo cáo Hàng sắp hết). Tồn tối đa: tồn vượt mức này thì báo Vượt tối đa. Để trống = không cảnh báo.")));
    }

    /// <summary>Quy đổi đơn vị nhập (vd. vải nhập theo kg, tồn/cấp theo m) – hệ số mặc định, sửa được theo từng lô khi nhập kho.</summary>
    Control ConversionCard()
    {
        if (_sel is null) return Ui.Card("Quy đổi đơn vị nhập (vd. kg → m)", Ui.Hint("Chọn một NPL trong danh sách để khai báo đơn vị nhập phụ và hệ số quy đổi."));
        var alt = Ui.Input(80, "kg", _alt); alt.TextChanged += (_, _) => _alt = alt.Text ?? "";
        var factor = Ui.Input(110, "hệ số", _factor); factor.TextChanged += (_, _) => _factor = factor.Text ?? "";
        var gsm = Ui.Input(90, "g/m²", _gsm); gsm.TextChanged += (_, _) => _gsm = gsm.Text ?? "";
        var width = Ui.Input(90, "cm", _width); width.TextChanged += (_, _) => _width = width.Text ?? "";
        return Ui.Card($"Quy đổi đơn vị nhập – {_sel.Code} ({_sel.Name}), đơn vị tồn: {_sel.Unit}",
            Ui.Row(Ui.Text("1"), alt, Ui.Text("="), factor, Ui.Text(_sel.Unit),
                Ui.Btn("Lưu quy đổi", () => Ui.Try(() =>
                {
                    X.Cat.SetMaterialConversion(_sel.Code, _alt, string.IsNullOrWhiteSpace(_alt) ? null : Ui.Dec(_factor, "hệ số quy đổi")); Reload();
                }, "Đã lưu quy đổi đơn vị."), primary: true),
                Ui.Btn("Bỏ quy đổi", () => Ui.Try(() => { X.Cat.SetMaterialConversion(_sel.Code, null, null); _alt = ""; _factor = ""; Reload(); }, "Đã bỏ quy đổi."))),
            Ui.Row(Ui.Label("Định lượng (g/m²)"), gsm, Ui.Label("Khổ vải (cm)"), width,
                Ui.Btn("Tính hệ số m/kg", () => Ui.Try(() =>
                {
                    _factor = Ui.N(CatalogRepository.MetersPerKg(Ui.Dec(_gsm, "định lượng"), Ui.Dec(_width, "khổ vải")));
                    if (string.IsNullOrWhiteSpace(_alt)) _alt = "kg";
                    Reload();
                }, "Đã tính hệ số m/kg = 1000 / (định lượng × khổ m). Kiểm tra rồi bấm Lưu quy đổi."))),
            Ui.Hint("Khi nhập kho chọn đơn vị kg ở dòng phiếu, hệ thống quy ra " + _sel.Unit + " = số kg × hệ số (làm tròn 2 số lẻ) và lưu lại số kg, hệ số đã dùng để đối chiếu. Hệ số mỗi lô vải khác nhau thì sửa ngay trên dòng phiếu nhập."));
    }
}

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

public sealed class ProductScreen : Screen
{
    public override string Title => "Mã hàng";
    public override string Subtitle => Edition.IsLite ? "Chọn khách hàng sở hữu và lưới size. Lưới size dùng chung cho đơn hàng và mọi chủng loại của mã hàng. Tiếp theo: khai báo chủng loại (số chiếc trong 1 bộ)."
        : "Chọn khách hàng sở hữu và lưới size. Lưới size dùng chung cho đơn hàng, mọi chủng loại và BOM của mã hàng (hệ thống không quy đổi size).";
    long? _cust; ProductRow? _sel;

    protected override Control Build()
    {
        var cust = Ui.Combo(Opts.Customers(), _cust, onChange: v => _cust = v);
        var code = Ui.Input(140, "Mã hàng"); var name = Ui.Input(240, "Tên");
        var grids = X.Q.Grids().Where(g => g.Active).ToList();
        var grid = Ui.Combo(grids.Select(g => new Opt<long?>($"{g.Code} – {g.Name} ({g.Sizes})", g.Id)), grids.Count == 1 ? grids[0].Id : null, 360);   // UX-06: chỉ một lưới thì chọn sẵn
        return Ui.Col(
            Edition.IsLite ? null : Ui.Row(Ui.Btn("Cài gói cấu hình mã hàng (.qlnpl)…", () => App.Main.Go("Gói cấu hình mã hàng")),
                Ui.Hint("Đã mua gói cấu hình: cài là có ngay khách hàng, NPL, lưới size, mã hàng, chủng loại và BOM.")),
            ReadOnlyNote("Mã hàng"), AdminOnly(Ui.Col(
            Ui.Card("Khai báo mã hàng",
                Ui.Row(Ui.Label("Khách hàng", true), cust, Ui.Label("Mã", true), code, Ui.Label("Tên", true), name),
                Ui.Row(Ui.Label("Lưới size", true), grid,
                    Ui.Btn("Lưu mã hàng", () => Ui.Try(() =>
                    {
                        X.Cat.AddProduct(Ui.Sel<long?>(cust) ?? throw new BusinessException("Phải chọn khách hàng cho mã hàng."),
                            Ui.Req(code, "mã hàng"), Ui.Req(name, "tên"), Ui.Sel<long?>(grid) ?? throw new BusinessException("Phải chọn lưới size."));
                        Reload();
                        App.Main.StatusAction("Đã lưu mã hàng. Tiếp theo: khai báo chủng loại (áo, quần… trong 1 bộ).", ("Khai báo chủng loại ›", () => { App.Main.Go("Chủng loại"); return Task.CompletedTask; }));
                    }), primary: true),
                    Ui.Btn("Sửa tên mã hàng đang chọn", () => Ui.Try(() =>
                    {
                        if (_sel is null) throw new BusinessException("Chọn một mã hàng trong danh sách.");
                        X.Cat.UpdateProduct(_sel.Id, Ui.Req(name, "tên")); Reload();
                    }, "Đã sửa tên mã hàng.")))),
            Edition.IsLite ? null : Ui.Card("Khai báo cả mã hàng từ một file Excel (chủng loại + mọi BOM)",
                Ui.Row(
                    Ui.BtnAsync("Tải file mẫu", async () =>
                    {
                        var k = Ui.Sel<long?>(cust) ?? throw new BusinessException("Chọn khách hàng trước.");
                        var g = Ui.Sel<long?>(grid) ?? throw new BusinessException("Chọn lưới size trước (file mẫu liệt kê size của lưới).");
                        var path = await Ui.SaveDoc(Ui.KMauExcel, null, null, $"Mau ma hang {(code.Text ?? "").Trim()}".Trim(), "xlsx");
                        if (path is null) return;
                        using (var fs = File.Create(path)) ProductExcel.WriteTemplate(fs, X.Cat.GridItems(g), X.Q.Materials(k).Where(m => m.CustomerId == k && m.Active));
                        App.Main.Status("Đã lưu file mẫu: " + path, "ok");
                    }),
                    Ui.BtnAsync("Tạo / bổ sung từ file Excel", async () =>
                    {
                        var k = Ui.Sel<long?>(cust) ?? throw new BusinessException("Chọn khách hàng.");
                        var g = Ui.Sel<long?>(grid) ?? throw new BusinessException("Chọn lưới size.");
                        var mc = Ui.Req(code, "mã hàng"); var mn = string.IsNullOrWhiteSpace(name.Text) ? mc : name.Text.Trim();
                        var path = await Ui.OpenPath("Chọn file khai báo mã hàng", "xlsx", "Bảng tính Excel");
                        if (path is null) return;
                        ProductExcel.Result r;
                        await using (var fs = ExcelFile.OpenRead(path)) r = ProductExcel.Import(X.C, k, mc, mn, g, fs, DateTime.Now);
                        Reload();
                        await Dialog.Info("Đã khai báo mã hàng", $"{(r.ProductCreated ? "Tạo mới" : "Bổ sung")} mã hàng {mc}: thêm {r.VariantsAdded} chủng loại, {r.BomVersions} phiên bản BOM." +
                            (r.Notes.Count > 0 ? "\n\n" + string.Join("\n", r.Notes) : ""));
                    }, primary: true)),
                Ui.Hint("Điền khách hàng, mã, tên, lưới size ở trên → Tải file mẫu → điền sheet \"Chủng loại\" và sheet \"BOM\" dạng BẢNG PHẲNG: mỗi dòng một định mức (phạm vi size: * = nền, V:<vóc>, C:<cao>, mã size, hoặc nhiều size cách nhau bằng ;). Bảng định mức dạng ma trận phải chuyển sang bảng phẳng trước → Tạo từ file. Kiểm tra toàn bộ file trước khi ghi; lỗi dòng nào báo dòng đó, không ghi gì.")),
            null)),
            Ui.Card("Danh sách mã hàng", AdminOnly(Ui.Row(Ui.Btn("Ngừng sử dụng / Dùng lại mã hàng đang chọn", () => Ui.Try(() =>
            {
                if (_sel is null) throw new BusinessException("Chọn một mã hàng trong danh sách.");
                X.Cat.SetProductActive(_sel.Id, !_sel.Active); Reload();
            }, "Đã cập nhật trạng thái.")),
                Dialog.DeleteBtn("Xóa mã hàng đang chọn", () => _sel is null ? null : $"mã hàng {_sel.Code} (kèm chủng loại{(Edition.IsLite ? "" : " và mọi BOM")})", () => X.Delete.DeleteProduct(_sel!.Id), () => { _sel = null; Reload(); }))), Ui.SearchList("products", X.Q.Products(), new (string, Func<ProductRow, string>, bool)[]
            {
                ("Mã hàng", p => p.Code, false), ("Tên", p => p.Name, false), ("Khách hàng", p => p.CustomerCode, false), ("Lưới size", p => p.GridCode, false),
                ("Chủng loại", p => p.VariantCount.ToString(), true), ("Trạng thái", p => p.Active ? "Đang dùng" : "Ngừng sử dụng", false)
            }, p => { _sel = p; if (p is not null) { code.Text = p.Code; name.Text = p.Name; } })));
    }
}

public sealed class VariantScreen : Screen
{
    public override string Title => "Chủng loại";
    public override string Subtitle => "Chọn mã hàng; chủng loại thuộc khách hàng và dùng lưới size của mã hàng. Nhóm Áo/Quần chỉ để phân loại, không gộp chủng loại.";
    long? _prod; VariantRow? _selV;

    protected override Control Build()
    {
        var prods = Opts.Products();
        _prod ??= prods.FirstOrDefault()?.Value;
        var prodCb = Ui.Combo(prods, _prod, 320, v => { _prod = v; _selV = null; Reload(); });
        if (_prod is null) return Ui.Col(Ui.Row(Ui.Label("Mã hàng", true), prodCb), Ui.Banner("Chưa có mã hàng. Khai báo mã hàng trước.", "warn"));
        var p = X.Q.Products().Single(x => x.Id == _prod);
        var code = Ui.Input(120, "Mã", _selV?.Code); var name = Ui.Input(200, "Tên", _selV?.Name);
        var group = Ui.Combo(new[] { "Áo", "Quần", "Khác" }.Select(g => new Opt<string>(g, g)), _selV?.Group is { Length: > 0 } gg ? gg : "Áo", 100);
        var qty = Ui.Input(70, null, _selV is null ? "1" : Ui.N(_selV.QtyPerSet));
        return Ui.Col(
            Ui.Row(Ui.Label("Mã hàng", true), prodCb, Ui.Chip($"Khách hàng: {p.CustomerCode}", "muted"), Ui.Chip($"Lưới size: {p.GridCode} ({string.Join(", ", X.Q.ProductSizes(p.Id))})", "muted")),
            ReadOnlyNote("Chủng loại"), AdminOnly(Ui.Col(
            Ui.Card("Khai báo chủng loại",
                Ui.Row(Ui.Label("Mã", true), code, Ui.Label("Tên", true), name, Ui.Label("Nhóm"), group, Ui.Label("SL/bộ", true), qty,
                    Ui.Btn("Lưu chủng loại", () => Ui.Try(() =>
                    {
                        X.Cat.AddVariant(p.Id, Ui.Req(code, "mã chủng loại"), Ui.Req(name, "tên"), Ui.Sel<string>(group) ?? "Khác", Ui.Dec(qty.Text, "SL/bộ")); Reload();
                    }, "Đã lưu chủng loại."), primary: _selV is null),
                    _selV is null ? null : Ui.Btn("Sửa chủng loại đang chọn", () => Ui.Try(() =>
                    {
                        X.Cat.UpdateVariant(_selV.Id, Ui.Req(name, "tên"), Ui.Sel<string>(group) ?? "Khác", Ui.Dec(qty.Text, "SL/bộ")); _selV = null; Reload();
                    }, "Đã sửa chủng loại."), primary: true),
                    _selV is null ? null : Ui.Btn("Khai báo mới", () => { _selV = null; Reload(); }),
                    _selV is null ? null : Dialog.DeleteBtn("Xóa chủng loại đang chọn", () => $"chủng loại {_selV.Code}{(Edition.IsLite ? "" : " (kèm các BOM của chủng loại)")}", () => X.Delete.DeleteVariant(_selV!.Id), () => { _selV = null; Reload(); })),
                Edition.IsLite ? null : Ui.Hint("Định mức theo quy ước size khác (ví dụ áo S, M, L) phải được quy đổi sang size của mã hàng ngoài hệ thống trước khi khai báo BOM.")))),
            Ui.Card($"Cấu thành một bộ – {p.Code}",
                Ui.List(X.Q.Variants(p.Id), new (string, Func<VariantRow, string>, bool)[]
                {
                    ("Mã", v => v.Code, false), ("Chủng loại", v => v.Name, false), ("Nhóm", v => v.Group, false), ("SL trong 1 bộ", v => Ui.N(v.QtyPerSet), true)
                }, v => { if (v is not null && v.Id != _selV?.Id) { _selV = v; Reload(); } }, 300, v => v.Id == _selV?.Id),
                Ui.Hint("Chọn một dòng để sửa tên / nhóm / SL trong bộ. SL trong bộ chỉ sửa được khi mã hàng chưa có đơn.")));
    }
}
