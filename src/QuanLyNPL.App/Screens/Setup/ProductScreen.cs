using Avalonia.Controls;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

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
