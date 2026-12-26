using Avalonia.Controls;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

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
