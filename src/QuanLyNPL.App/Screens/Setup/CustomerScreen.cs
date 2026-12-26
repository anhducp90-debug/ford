using Avalonia.Controls;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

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
