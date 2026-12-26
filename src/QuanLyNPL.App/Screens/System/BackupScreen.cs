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
