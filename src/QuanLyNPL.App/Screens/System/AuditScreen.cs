using Avalonia.Controls;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

public sealed class AuditScreen : Screen
{
    public override string Title => "Nhật ký thay đổi";
    public override string Subtitle => Edition.IsLite
        ? "Mọi thao tác ghi dữ liệu: thêm/sửa/ngừng danh mục, lập/điều chỉnh/đóng đơn, nhập / đóng thùng / xuất / hủy phiếu thành phẩm, nơi xuất/nhận, cài đặt, mã PIN, sao lưu/phục hồi. Không ghi giá trị mã PIN."
        : "Mọi thao tác ghi dữ liệu: thêm/sửa/ngừng danh mục, BOM, lập/điều chỉnh/đóng đơn, lập/sửa/xác nhận/hủy phiếu, giữ kho, kiểm kê, chuyển NPL, nơi xuất/nhận, cài đặt, mã PIN, sao lưu/phục hồi. Không ghi giá trị mã PIN.";
    DateTime? _from = DateTime.Today.AddDays(-30), _to = DateTime.Today; string? _group; string _kw = "";

    protected override Control Build()
    {
        var from = Ui.DateBox(_from); from.SelectedDateChanged += (_, _) => { if (from.SelectedDate?.Date != _from?.Date) { _from = from.SelectedDate?.Date; Reload(); } };
        var to = Ui.DateBox(_to); to.SelectedDateChanged += (_, _) => { if (to.SelectedDate?.Date != _to?.Date) { _to = to.SelectedDate?.Date; Reload(); } };
        var groups = new List<Opt<string>> { new("Tất cả nhóm", "") };
        groups.AddRange(AuditLog.Groups.Where(g => !g.Key.EndsWith("_draft")).Select(g => new Opt<string>(g.Value, g.Key)));
        var kw = Ui.Input(260, Edition.IsLite ? "Từ khóa: số phiếu, số đơn, lý do…" : "Từ khóa: số phiếu, mã NPL, lý do…", _kw);
        kw.Classes.Add(KeyNav.OwnEnter); kw.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) { _kw = kw.Text ?? ""; Reload(); } };
        var f = new AuditFilter(_from, _to, _group, _kw);
        var t = Ui.Form(X.Reports.AuditReport(f), dept: "Quản trị hệ thống");
        Control F(string label, Control c) => Ui.Field(label, c);
        return Ui.Col(
            Ui.Row(F("Từ ngày", from), F("Đến ngày", to), F("Nhóm", Ui.Combo(groups, _group ?? "", 200, v => { _group = v == "" ? null : v; Reload(); })),
                F("Tìm", kw), F(" ", Ui.Btn("Lọc", () => { _kw = kw.Text ?? ""; Reload(); }, primary: true)),
                F(" ", Ui.Btn("Xóa lọc", () => { _from = null; _to = null; _group = null; _kw = ""; Reload(); }))),
            t.Rows.Count == 0 ? Ui.Hint("Không có dòng nào phù hợp.") : Ui.Table(t, maxHeight: 640));
    }
}
