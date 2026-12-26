using Avalonia.Controls;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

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
