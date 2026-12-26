using Avalonia.Controls;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

/// <summary>Dọn dữ liệu: xóa một lần toàn bộ dữ liệu của một mã hàng hoặc một khách hàng (vd. dữ liệu chạy thử).</summary>
public sealed class PurgeScreen : Screen
{
    public override string Title => "Dọn dữ liệu";
    public override string Subtitle => "Xóa một lần toàn bộ dữ liệu của một mã hàng hoặc một khách hàng – dùng khi dọn dữ liệu chạy thử / khai báo nhầm. Cần lý do + PIN quản lý; phần mềm tự sao lưu trước khi xóa, ghi nhật ký. Không hoàn tác được (khôi phục từ bản sao lưu nếu cần).";
    long? _prod, _cust;

    protected override Control Build()
    {
        var prods = Opts.Products(false);
        var custs = Opts.Customers(false);
        if (_prod is null || prods.All(p => p.Value != _prod)) _prod = prods.FirstOrDefault()?.Value;
        if (_cust is null || custs.All(c => c.Value != _cust)) _cust = custs.FirstOrDefault()?.Value;
        return Ui.Col(ProductCard(prods), CustomerCard(custs));
    }

    static Control Summary(DeleteService.PurgeInfo i, bool customer) => Ui.Col(
        Ui.Text(Edition.IsLite   // bản Lite: không có NPL, BOM, phiếu cấp
            ? customer ? $"Sẽ xóa: {i.Orders} đơn hàng (kèm phiếu nhập / xuất thành phẩm, thùng / kiện), {i.Products} mã hàng (kèm chủng loại) và khách hàng."
                       : $"Sẽ xóa: {i.Orders} đơn hàng (kèm phiếu nhập / xuất thành phẩm, thùng / kiện), mã hàng cùng chủng loại. Lưới size giữ nguyên."
            : customer
            ? $"Sẽ xóa: {i.Orders} đơn hàng (kèm {i.OrderDocs} phiếu cấp / bù / trả), {i.OtherDocs} phiếu nhập / điều chỉnh / chuyển, {i.Counts} phiếu kiểm kê, {i.Products} mã hàng (kèm chủng loại, BOM), {i.Materials} NPL và khách hàng."
            : $"Sẽ xóa: {i.Orders} đơn hàng (kèm {i.OrderDocs} phiếu cấp / bù / trả; tồn kho hoàn lại), mã hàng cùng chủng loại và mọi BOM. Phiếu nhập, NPL, lưới size giữ nguyên."),
        i.Blocks.Count == 0 ? null : Ui.Banner("Chưa xóa được vì:\n" + string.Join("\n", i.Blocks.Select(b => "• " + b)), "bad"));

    Control ProductCard(List<Opt<long?>> prods)
    {
        if (_prod is not long p) return Ui.Card("Xóa mã hàng kèm đơn hàng", Ui.Hint("Chưa có mã hàng."));
        var info = X.Delete.ProductPurgeInfo(p);
        return Ui.Card("Xóa mã hàng kèm đơn hàng",
            Ui.Row(Ui.Label("Mã hàng"), Ui.Combo(prods, _prod, 380, v => { _prod = v; Reload(); })),
            Summary(info, false),
            info.Blocks.Count > 0 ? null : Ui.Row(Ui.BtnAsync("Xóa mã hàng và toàn bộ đơn của mã hàng…", async () =>
            {
                if (!await Dialog.GuardedDelete("Xóa " + info.Title, $"Xóa hẳn {info.Title}: {info.Orders} đơn hàng, {info.OrderDocs} phiếu của đơn, chủng loại và BOM.", r => X.Delete.PurgeProduct(p, r))) return;
                _prod = null; Reload(); App.Main.Status($"Đã xóa {info.Title}.", "ok");
            }, danger: true)));
    }

    Control CustomerCard(List<Opt<long?>> custs)
    {
        if (_cust is not long k) return Ui.Card("Xóa toàn bộ dữ liệu của khách hàng", Ui.Hint("Chưa có khách hàng."));
        var info = X.Delete.CustomerPurgeInfo(k);
        return Ui.Card("Xóa toàn bộ dữ liệu của khách hàng",
            Ui.Row(Ui.Label("Khách hàng"), Ui.Combo(custs, _cust, 380, v => { _cust = v; Reload(); })),
            Summary(info, true),
            info.Blocks.Count > 0 ? null : Ui.Row(Ui.BtnAsync("Xóa toàn bộ dữ liệu của khách hàng…", async () =>
            {
                if (!await Dialog.GuardedDelete("Xóa toàn bộ " + info.Title,
                        $"Xóa hẳn TOÀN BỘ dữ liệu của {info.Title}: {info.Orders} đơn, {info.OrderDocs + info.OtherDocs} phiếu, {info.Counts} kiểm kê, {info.Products} mã hàng, {info.Materials} NPL và khách hàng.",
                        r => X.Delete.PurgeCustomer(k, r))) return;
                _cust = null; Reload(); App.Main.Status($"Đã xóa toàn bộ dữ liệu của {info.Title}.", "ok");
            }, danger: true)));
    }
}
