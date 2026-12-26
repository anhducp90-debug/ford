using Avalonia.Controls;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

/// <summary>Danh mục nhà cung cấp: thông tin liên hệ, nhóm NPL cung cấp, đánh giá chất lượng; lịch sử nhập hàng và tình trạng giao (đủ / thiếu / thừa so với chứng từ).</summary>
public sealed class SupplierScreen : Screen
{
    public override string Title => "Nhà cung cấp";
    public override string Subtitle => "Mã nhà cung cấp không trùng. Chọn nhà cung cấp ở phiếu nhập để theo dõi lịch sử nhập hàng và tỷ lệ giao đủ so với chứng từ. Đã dùng thì không xóa, chỉ ngừng sử dụng.";
    SupplierRow? _sel;

    protected override Control Build()
    {
        var s = _sel;
        TextBox I(double w, string wm, string? v) => Ui.Input(w, wm, v);
        var code = I(120, "Mã NCC", s?.Code); code.IsEnabled = s is null;
        var name = I(300, "Tên nhà cung cấp", s?.Name); var contact = I(180, "Người liên hệ", s?.Contact); var phone = I(140, "Điện thoại", s?.Phone);
        var email = I(220, "Email", s?.Email); var addr = I(360, "Địa chỉ", s?.Address); var groups = I(260, "vd. Vải, Chỉ, Nhãn", s?.Groups); var note = I(300, "Ghi chú", s?.Note);
        var rating = Ui.Combo(new[] { new Opt<int?>("(chưa đánh giá)", null) }.Concat(Enumerable.Range(1, 5).Select(i => new Opt<int?>(new string('★', i) + $"  ({i}/5)", i))).ToList(), s?.Rating, 170);
        SupplierRow Read() => new(0, Ui.Req(code, "mã nhà cung cấp"), Ui.Req(name, "tên nhà cung cấp"), contact.Text, phone.Text, email.Text, addr.Text, groups.Text, Ui.Sel<int?>(rating), note.Text, true);
        var form = Ui.Card(s is null ? "Thêm nhà cung cấp" : $"Sửa nhà cung cấp {s.Code}",
            Ui.Row(Ui.Label("Mã", true), code, Ui.Label("Tên", true), name),
            Ui.Row(Ui.Label("Người liên hệ"), contact, Ui.Label("Điện thoại"), phone, Ui.Label("Email"), email),
            Ui.Row(Ui.Label("Địa chỉ"), addr, Ui.Label("Nhóm NPL cung cấp"), groups),
            Ui.Row(Ui.Label("Đánh giá chất lượng"), rating, Ui.Label("Ghi chú"), note),
            Ui.Row(
                Ui.Btn(s is null ? "Lưu nhà cung cấp" : "Lưu thay đổi", () => Ui.Try(() =>
                {
                    if (s is null) X.Wh.AddSupplier(Read()); else X.Wh.UpdateSupplier(s.Id, Read());
                    _sel = null; Reload();
                }, "Đã lưu nhà cung cấp."), primary: true),
                s is null ? null : Ui.Btn("Thêm mới", () => { _sel = null; Reload(); }),
                s is null ? null : Ui.Btn(s.Active ? "Ngừng sử dụng" : "Dùng lại", () => Ui.Try(() => { X.Wh.SetSupplierActive(s.Id, !s.Active); _sel = null; Reload(); }, "Đã cập nhật trạng thái.")),
                s is null ? null : Dialog.DeleteBtn("Xóa nhà cung cấp", () => $"nhà cung cấp {s.Code} – {s.Name}", () => X.Wh.DeleteSupplier(s.Id), () => { _sel = null; Reload(); })));
        var list = X.Wh.Suppliers();
        var stats = X.Reports.SupplierReport(new ReportFilter()).Rows.ToDictionary(r => (string)r[0]!);
        return Ui.Col(form,
            Ui.Card("Danh sách nhà cung cấp (chọn để sửa)", Ui.SearchList("suppliers", list, new (string, Func<SupplierRow, string>, bool)[]
            {
                ("Mã", x => x.Code, false), ("Tên", x => x.Name, false), ("Liên hệ", x => string.Join(" · ", new[] { x.Contact, x.Phone }.Where(v => !string.IsNullOrWhiteSpace(v))), false),
                ("Nhóm NPL", x => x.Groups ?? "", false), ("Số phiếu nhập", x => stats.TryGetValue(x.Code, out var r) ? r[3]!.ToString()! : "0", true),
                ("Tỷ lệ giao đủ %", x => stats.TryGetValue(x.Code, out var r) && r[7] is decimal p ? Ui.N(p) : "", true),
                ("Nhập gần nhất", x => stats.TryGetValue(x.Code, out var r) ? (string)r[8]! : "", false),
                ("Đánh giá", x => x.Rating is int r ? new string('★', r) : "", false), ("Trạng thái", x => x.Active ? "Đang dùng" : "Ngừng sử dụng", false)
            }, x => { if (x is not null && x.Id != _sel?.Id) { _sel = x; Reload(); } }, isSelected: x => x.Id == _sel?.Id)),
            s is null ? null : Ui.Card($"Lịch sử nhập hàng – {s.Code}",
                X.Reports.ReceiptReport(new ReportFilter(SupplierId: s.Id)) is { Rows.Count: > 0 } t ? Ui.Table(t, maxHeight: 360) : Ui.Hint("Chưa có phiếu nhập nào ghi nhà cung cấp này.")));
    }
}
