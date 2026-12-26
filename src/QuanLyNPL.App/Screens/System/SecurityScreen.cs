using Avalonia.Controls;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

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
