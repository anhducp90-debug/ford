using Avalonia.Controls;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

public sealed class BackupScreen : Screen
{
    public override string Title => "Sao lưu / Phục hồi";
    public override string Subtitle => X.Vault is not null
        ? "Dữ liệu và mọi bản sao lưu được mã hóa theo máy này: chép sang máy khác không đọc được nếu không có mã khôi phục. Phần mềm tự sao lưu mỗi ngày khi mở (giữ 14 bản). Nên sao lưu ra USB / ổ khác định kỳ."
        : "Phần mềm tự sao lưu mỗi ngày khi mở (giữ 14 bản). Nên sao lưu ra USB / ổ khác định kỳ.";

    protected override Control Build()
    {
        var ver = Db.Scalar(X.C, "PRAGMA user_version");
        var size = new FileInfo(X.DbPath).Length;
        var autos = Directory.Exists(X.BackupDir) ? Directory.GetFiles(X.BackupDir, "*.db").OrderByDescending(f => f).ToList() : new List<string>();
        // Không hiện đường dẫn tệp dữ liệu / thư mục sao lưu trong máy
        return Ui.Col(
            Ui.Card("Thông tin dữ liệu",
                Ui.Text($"Phiên bản cấu trúc: {ver} · Dung lượng: {Ui.N(Math.Round((decimal)size / 1024))} KB · Bản sao lưu tự động trong máy: {autos.Count}"),
                X.Vault is not null ? Ui.Text("Mã hóa: AES-256 theo máy này (mở trên máy khác cần mã khôi phục – xem ở Hệ thống › Bảo mật & khóa PIN).", Ui.Ok) : null),
            Ui.Card("Sao lưu",
                Ui.Hint("Chọn nơi lưu bản sao (ví dụ ổ USB). Có thể sao lưu khi đang làm việc."),
                Ui.Row(Ui.BtnAsync("Sao lưu ngay…", async () =>
                {
                    var p = await Ui.SavePath("Sao lưu dữ liệu", BackupService.DefaultFileName(), "db", "Tệp dữ liệu");
                    if (p is null) return;
                    X.Backup.Backup(p);
                    App.Main.Status("Đã sao lưu: " + p, "ok");
                }, primary: true))),
            Ui.Card("Sao lưu ra ngoài (USB / ổ mạng / OneDrive) – chống mất dữ liệu khi hỏng máy",
                X.Company.ExternalBackupDir.Length == 0 ? Ui.Banner("Chưa chọn thư mục sao lưu ra ngoài. Bản sao lưu tự động hiện nằm CÙNG ổ đĩa với dữ liệu – hỏng ổ là mất cả hai.", "warn")
                    : Ui.Text($"Thư mục: {X.Company.ExternalBackupDir}" + (Directory.Exists(X.Company.ExternalBackupDir) ? "" : "  (KHÔNG truy cập được – cắm USB / kết nối ổ mạng)") +
                              $" · Lần gần nhất: {(X.Company.ExternalBackupAt is DateTime t ? Ui.DT(t) : "chưa có")}"),
                Ui.Row(
                    Ui.BtnAsync("Chọn thư mục…", async () =>
                    {
                        var p = await Ui.FolderPath("Chọn thư mục sao lưu ra ngoài");
                        if (p is null) return;
                        if (Path.GetPathRoot(Path.GetFullPath(p)) == Path.GetPathRoot(Path.GetFullPath(X.DbPath)))
                            if (!await Dialog.Confirm("Cùng ổ đĩa", "Thư mục này cùng ổ đĩa với dữ liệu – hỏng ổ vẫn mất cả hai. Nên chọn USB / ổ mạng / OneDrive. Vẫn dùng thư mục này?", "Vẫn dùng")) return;
                        X.Company.ExternalBackupDir = p; Reload();
                    }),
                    X.Company.ExternalBackupDir.Length == 0 ? null : Ui.Btn("Sao lưu ra ngoài ngay", () => Ui.Try(() => { var f = X.ExternalBackup(); App.Main.Status("Đã sao lưu: " + f, "ok"); Reload(); }), primary: true)),
                Ui.Hint("Tự sao lưu ra thư mục này mỗi khi mở và đóng phần mềm (giữ 30 bản). Trang chủ nhắc khi quá 1 ngày chưa sao lưu ra ngoài.")),
            Ui.Card("Phục hồi",
                Ui.Banner("Phục hồi sẽ ghi đè toàn bộ dữ liệu hiện tại. Phần mềm tự sao lưu dữ liệu hiện tại vào thư mục sao lưu trước khi ghi đè.", "warn"),
                Ui.Row(Ui.BtnAsync("Phục hồi từ tệp…", async () =>
                {
                    var p = await Ui.OpenPath("Chọn tệp sao lưu", "db", "Tệp dữ liệu");
                    if (p is null) return;
                    string? code = null;
                    while (true)
                    {
                        try { BackupService.Validate(p, X.Backup.SourceKey(p, code)); break; }
                        catch (RecoveryCodeNeededException ex)
                        {   // bản sao lưu của máy cũ / dữ liệu khác: nhập mã khôi phục của bản đó
                            if ((code = await Recovery.AskCode(ex.Message)) is null) return;
                        }
                    }
                    if (!await Dialog.Confirm("Phục hồi dữ liệu", $"Ghi đè dữ liệu hiện tại bằng tệp:\n{Path.GetFileName(p)}\n\nThao tác này không hoàn tác được (ngoài bản sao lưu an toàn tự động).", "Phục hồi", danger: true)) return;
                    var safety = X.Backup.Restore(p, X.BackupDir, code);
                    App.Main.Status("Đã phục hồi. Dữ liệu trước khi phục hồi được giữ ở bản sao lưu " + Path.GetFileName(safety) + (X.Vault is not null && code is not null ? " · dữ liệu đã mã hóa lại theo mã khôi phục của máy này." : "."), "ok");
                    App.Main.RefreshMachineLock();
                    X.RefreshFeatures();   // gói tính năng của dữ liệu vừa phục hồi
                    App.Main.Go("Sao lưu / Phục hồi");
                }, danger: true))),
            Ui.Card("Các bản sao lưu tự động",
                Ui.List(autos, new (string, Func<string, string>, bool)[] { ("Tệp", f => Path.GetFileName(f), false), ("Thời gian", f => Ui.DT(File.GetLastWriteTime(f)), false), ("KB", f => Ui.N(new FileInfo(f).Length / 1024), true) }, maxHeight: 240)));
    }
}

public sealed class SecurityScreen : Screen
{
    public override string Title => "Bảo mật & khóa PIN";
    public override string Subtitle => "Phần mềm dùng cho một người, chạy offline. Mã PIN lưu dạng băm (PBKDF2 + salt), không lưu PIN gốc." +
        (X.Vault is not null ? " Dữ liệu mã hóa theo máy; mã khôi phục dùng khi chuyển máy." : "");

    protected override Control Build()
    {
        var idle = Ui.Input(80, null, X.Pin.IdleMinutes.ToString());
        var oldPin = new TextBox { PasswordChar = '•', Width = 140, Watermark = "PIN hiện tại" };
        var newPin = new TextBox { PasswordChar = '•', Width = 140, Watermark = "PIN mới (≥ 4 số)" };
        var newPin2 = new TextBox { PasswordChar = '•', Width = 140, Watermark = "Nhập lại PIN mới" };
        return Ui.Col(
            X.Vault is null ? null : Ui.Card("Mã khôi phục dữ liệu",
                Ui.Text(X.Vault.CodeConfirmed ? "Chủ dữ liệu đã xác nhận ghi lại mã khôi phục." : "CHƯA xác nhận ghi lại mã khôi phục.", X.Vault.CodeConfirmed ? Ui.Ok : Ui.Bad, true),
                Ui.Hint("Dữ liệu chỉ dùng được trên máy này. Mã khôi phục là cách DUY NHẤT để mở dữ liệu / bản sao lưu ở máy khác (máy hỏng, cài lại Windows, máy mới). " +
                    "Mã chỉ hiện một lần khi cấp; phần mềm không cho xem lại – biết PIN cũng không lấy được mã, nên không mang dữ liệu sang máy khác được."),
                Ui.Row(Ui.BtnAsync("Đổi mã khôi phục…", async () =>
                {
                    var cur = await Recovery.AskCode("Đổi mã khôi phục (vd. nghi mã cũ bị lộ): nhập mã khôi phục HIỆN TẠI. Dữ liệu và bản sao lưu trong máy được mã hóa lại bằng mã mới; mã mới hiện một lần để ghi lại.");
                    if (cur is null) return;
                    if (DataVault.Normalize(cur) != X.Vault.RecoveryCode) throw new BusinessException("Mã khôi phục hiện tại không đúng.");
                    if (await Dialog.ReasonAndPin("Đổi mã khôi phục", "Nhập lý do và PIN quản lý.") is not string r) return;
                    X.Vault.Rotate(X.C, MachineIdentity.Current, cur, new[] { X.BackupDir, X.Company.ExternalBackupDir }.Where(d => d.Length > 0));
                    AuditLog.Write(X.C, "security", "Đổi mã khôi phục", null, null, null, r);
                    await Recovery.ShowCode(firstTime: true);
                    Reload();
                }))),
            Ui.Card("Tự khóa", Ui.Row(Ui.Label("Tự khóa sau"), idle, Ui.Text("phút không thao tác", Ui.Muted),
                Ui.Btn("Lưu", () => Ui.Try(() =>
                {
                    var m = (int)Ui.Dec(idle.Text, "số phút");
                    if (m < 1 || m > 240) throw new BusinessException("Số phút từ 1 đến 240.");
                    X.Pin.IdleMinutes = m; App.Main.ResetIdle();
                }, "Đã lưu thời gian tự khóa."), primary: true))),
            Ui.Card("Tỉ lệ hiển thị",
                Ui.Row(Ui.Label("Cỡ giao diện"), Ui.Combo(new[] { new Opt<string>("Tự động theo màn hình", "auto"), new("90%", "90"), new("100%", "100"), new("110%", "110"), new("125%", "125"), new("150%", "150") },
                    X.Company.UiScale, 240, v => { X.Company.UiScale = v; App.Main.ApplyScale(); App.Main.Status($"Đã đổi tỉ lệ hiển thị ({Math.Round(App.Main.Scale * 100)}%).", "ok"); })),
                Ui.Hint("Tự động: màn hình rộng từ khoảng 1450 điểm ảnh trở lên được phóng to 110–140% cho dễ đọc; máy nhỏ giữ 100%. Chọn mức cố định nếu muốn chữ to / nhỏ hơn.")),
            Ui.Card("Đổi mã PIN", Ui.Row(oldPin, newPin, newPin2,
                Ui.Btn("Đổi mã PIN", () => Ui.Try(() =>
                {
                    if (!X.Pin.Verify(oldPin.Text ?? "")) throw new BusinessException("PIN hiện tại không đúng.");
                    if (newPin.Text != newPin2.Text) throw new BusinessException("Hai lần nhập PIN mới không khớp.");
                    X.Pin.SetPin(newPin.Text ?? "");
                    oldPin.Text = newPin.Text = newPin2.Text = "";
                }, "Đã đổi mã PIN."), primary: true))),
            ManagerCard());
    }

    Control ManagerCard()
    {
        var cur = new TextBox { PasswordChar = '•', Width = 160, Watermark = X.Pin.HasManagerPin ? "PIN quản lý hiện tại" : "PIN đăng nhập" };
        var p1 = new TextBox { PasswordChar = '•', Width = 160, Watermark = "PIN quản lý mới" };
        var p2 = new TextBox { PasswordChar = '•', Width = 160, Watermark = "Nhập lại" };
        return Ui.Card("PIN quản lý (duyệt ngoại lệ)", Ui.Row(cur, p1, p2,
                Ui.Btn(X.Pin.HasManagerPin ? "Đổi PIN quản lý" : "Đặt PIN quản lý", () => Ui.Try(() =>
                {
                    if (!X.Pin.VerifyManager(cur.Text ?? "")) throw new BusinessException("PIN hiện tại không đúng.");
                    if (p1.Text != p2.Text) throw new BusinessException("Hai lần nhập không khớp.");
                    X.Pin.SetManagerPin(p1.Text ?? ""); Reload();
                }, "Đã lưu PIN quản lý."), primary: true)),
            Ui.Hint("Cấp vượt số lượng đơn và hủy phiếu đã xác nhận phải nhập lý do + PIN quản lý; mọi lần duyệt ghi vào nhật ký. Chưa đặt PIN quản lý thì dùng PIN đăng nhập."));
    }
}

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
        kw.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) { _kw = kw.Text ?? ""; Reload(); } };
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
