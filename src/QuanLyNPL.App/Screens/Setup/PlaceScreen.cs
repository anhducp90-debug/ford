using Avalonia.Controls;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

public sealed class PlaceScreen : Screen
{
    public override string Title => "Nơi xuất / Nơi nhận";
    public override string Subtitle => Edition.IsLite ? "Nơi giao thành phẩm cho kho (chuyền may, xưởng gia công…) – chọn khi lập phiếu nhập thành phẩm; địa chỉ, điện thoại in trên phiếu."
        : "Danh mục dùng để hoàn thiện chứng từ: phiếu nhập ghi nơi xuất (bên giao: nhà cung cấp, khách hàng…) và nơi nhận (kho); phiếu xuất ghi nơi xuất (kho) và nơi nhận (tổ cắt, chuyền may…).";
    PlaceRow? _sel;

    // mục 76 (UX-03/04): khai báo theo KHÂU (Tổ cắt / May / Đóng gói / Gia công / Kho / Nhà cung cấp) thay cho "Loại: nơi xuất / nơi nhận" khó hiểu.
    // Khâu quyết định loại BOM tích sẵn ở lần cấp đầu; loại nơi (xuất / nhận) tự suy ra. Bản Lite: nơi giao thành phẩm, không cần khâu.
    static readonly Opt<PlaceStage>[] StageOpts = PlaceService.Stages.Select(x => new Opt<PlaceStage>(x.Label, x.Stage)).ToArray();

    protected override Control Build()
    {
        if (!Edition.IsLite && X.Places.EnsureWarehouse()) App.Main.Status("Máy mới: đã tạo sẵn \"KHO – Kho NPL\" làm kho mặc định – đổi tên / địa chỉ ở danh sách bên dưới nếu cần.", "ok");
        var code = Ui.Input(120, "Mã"); var name = Ui.Input(240, "Tên"); var addr = Ui.Input(360, "Địa chỉ"); var phone = Ui.Input(180, "Điện thoại");
        var stage = Ui.Combo(StageOpts, _sel is null ? PlaceStage.May : X.Places.Stage(_sel.Id), 220);
        stage.Classes.Add("place-stage");
        if (_sel is not null) { code.Text = _sel.Code; code.IsEnabled = false; name.Text = _sel.Name; addr.Text = _sel.Address; phone.Text = _sel.Phone; }
        var inTo = Ui.Combo(DocText.PlaceOpts(false), X.Places.DefaultInTo, 260);
        var outFrom = Ui.Combo(DocText.PlaceOpts(true), X.Places.DefaultOutFrom, 260);
        var tol = Ui.Input(80, null, X.Company.CloseTolerancePct.ToString(System.Globalization.CultureInfo.CurrentCulture));
        var cName = Ui.Input(320, "Tên đơn vị", X.Company.Name); var cAddr = Ui.Input(420, "Địa chỉ", X.Company.Address); var cPhone = Ui.Input(180, "Điện thoại", X.Company.Phone);
        var cOp = Ui.Input(260, "Họ tên người vận hành phần mềm", X.Company.Operator); cOp.Classes.Add("company-operator");
        return Ui.Col(
            Ui.Card(_sel is null ? "Khai báo nơi xuất / nơi nhận" : $"Sửa {_sel.Code}",
                Ui.Row(Ui.Label("Mã", true), code, Ui.Label("Tên", true), name, Edition.IsLite ? null : Ui.Label("Khâu", true), Edition.IsLite ? null : stage),
                Edition.IsLite ? null : Ui.Hint("Khâu: nơi này làm việc gì – lần cấp đầu tự tích đúng loại BOM (Tổ cắt → BOM Tổ cắt, May / Gia công → BOM Sản xuất, Hoàn thiện → BOM Đóng gói)."),
                Ui.Row(Ui.Label("Địa chỉ"), addr, Ui.Label("Điện thoại liên hệ"), phone),
                Ui.Hint("Địa chỉ và điện thoại in trên phiếu nhập / xuất ở mục nơi xuất, nơi nhận."),
                Ui.Row(
                    _sel is null
                        ? Ui.Btn("Lưu", () => Ui.Try(() => { X.Places.AddStage(Ui.Req(code, "mã"), Ui.Req(name, "tên"), Edition.IsLite ? PlaceStage.Khac : Ui.Sel<PlaceStage>(stage), addr.Text, phone.Text); Reload(); }, "Đã lưu nơi xuất / nơi nhận."), primary: true)
                        : Ui.Btn("Lưu thay đổi", () => Ui.Try(() => { X.Places.UpdateStage(_sel.Id, Ui.Req(name, "tên"), Edition.IsLite ? X.Places.Stage(_sel.Id) : Ui.Sel<PlaceStage>(stage), addr.Text, phone.Text); _sel = null; Reload(); }, "Đã cập nhật."), primary: true),
                    _sel is null ? null : Ui.Btn(_sel.Active ? "Ngừng sử dụng" : "Dùng lại", () => Ui.Try(() => { X.Places.SetActive(_sel.Id, !_sel.Active); _sel = null; Reload(); }, "Đã cập nhật trạng thái.")),
                    _sel is null ? null : Ui.Btn("Khai báo mới", () => { _sel = null; Reload(); }),
                    _sel is null ? null : Dialog.DeleteBtn("Xóa", () => $"nơi {_sel.Code} – {_sel.Name}", () => X.Delete.DeletePlace(_sel!.Id), () => { _sel = null; Reload(); }))),
            Ui.Card("Danh sách nơi xuất / nơi nhận (chọn để sửa)", Ui.List(X.Q.Places(), new (string, Func<PlaceRow, string>, bool)[]
            {
                ("Mã", p => p.Code, false), ("Tên", p => p.Name, false), (Edition.IsLite ? "Loại" : "Khâu", p => Edition.IsLite ? PlaceService.Label(p.Kind) : PlaceService.StageLabel(X.Places.Stage(p.Id)), false),
                ("Địa chỉ", p => p.Address ?? "", false), ("Điện thoại", p => p.Phone ?? "", false), ("Trạng thái", p => p.Active ? "Đang dùng" : "Ngừng sử dụng", false)
            }, p => { if (p is not null && p.Id != _sel?.Id) { _sel = p; Reload(); } }, 300, p => p.Id == _sel?.Id)),
            Edition.IsLite ? null : Ui.Card("Mặc định khi lập phiếu",
                Ui.Row(Ui.Label("Nơi nhận của phiếu nhập / phiếu trả"), inTo),
                Ui.Row(Ui.Label("Nơi xuất của phiếu xuất / cấp phát"), outFrom),
                Ui.Row(Ui.Label("Dư nhỏ khi đóng đơn coi là hao hụt, tới"), tol, Ui.Text("% nhu cầu (0 = tắt)", Ui.Muted),
                    Ui.Btn("Lưu mặc định", () => Ui.Try(() => { X.Places.DefaultInTo = Ui.Sel<long?>(inTo); X.Places.DefaultOutFrom = Ui.Sel<long?>(outFrom); X.Company.CloseTolerancePct = Ui.Dec(tol.Text, "dung sai"); }, "Đã lưu mặc định."), primary: true)),
                Ui.Hint("Dung sai: dòng dư nhỏ hơn mức này không chặn đóng đơn (vd. 0,5 → dư 0,4 m trên 100 m nhu cầu). Đơn đóng sẽ ghi nhật ký các dòng dư được bỏ qua.")),
            Ui.Card("Thông tin đơn vị (in trên đầu chứng từ)",
                Ui.Row(Ui.Label("Tên đơn vị"), cName), Ui.Row(Ui.Label("Địa chỉ"), cAddr, Ui.Label("Điện thoại"), cPhone),
                Ui.Row(Ui.Label("Người vận hành"), cOp, Ui.Hint("in tên dưới chữ ký \"Người lập\" trên phiếu và báo cáo")),
                Ui.Row(Ui.Btn("Lưu", () => Ui.Try(() =>
                {
                    X.Company.Name = cName.Text ?? ""; X.Company.Address = cAddr.Text ?? ""; X.Company.Phone = Contacts.Phone(cPhone.Text) ?? ""; X.Company.Operator = (cOp.Text ?? "").Trim();
                    App.Main.RefreshBrand();   // chân menu trái đổi ngay tên người vận hành / đơn vị (BUG-06)
                }, "Đã lưu thông tin đơn vị."), primary: true)),
                Ui.Row(Ui.Label("Thư mục lưu tài liệu"), Ui.Text(Ui.ExportRoot, X.Company.ExportRoot.Length == 0 ? Ui.Warn : null),
                    Ui.BtnAsync("Chọn thư mục…", async () => { if (await Ui.FolderPath("Chọn thư mục lưu tài liệu (phiếu, báo cáo)") is string d) { X.Company.ExportRoot = d; Reload(); } })),
                Ui.Hint("Phiếu, báo cáo, packing list, checklist, mẫu Excel xuất ra được lưu tự động vào thư mục này, chia theo Khách hàng › Mã hàng › Đơn hàng › loại tài liệu (" +
                    (Edition.IsLite ? "Phiếu nhập thành phẩm, Phiếu xuất thành phẩm, Báo cáo…" : "Phiếu nhập NPL, Phiếu xuất NPL, Phiếu xuất thành phẩm, Báo cáo…") + ").")));
    }
}
