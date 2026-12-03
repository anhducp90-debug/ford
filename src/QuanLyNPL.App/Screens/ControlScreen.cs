using Avalonia.Controls;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

/// <summary>Khóa sổ theo kỳ và tự kiểm tra toàn vẹn số liệu kho.</summary>
public sealed class ControlScreen : Screen
{
    public override string Title => "Khóa sổ & kiểm tra dữ liệu";
    public override string Subtitle => "Khóa sổ kỳ đã chốt để số liệu Nhập – xuất – tồn của kỳ đó cố định; kiểm tra toàn vẹn: tồn = tổng giao dịch, sổ cân đối liên tục, phiếu hủy khớp, kỳ đã khóa không đổi.";
    DateTime? _until; string _reason = "";

    protected override Control Build()
    {
        var lk = new PeriodLockService(X.C);
        var cur = lk.LockedUntil();
        _until ??= cur is DateTime c0 && c0 >= new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddDays(-1) ? DateTime.Today.AddDays(-1)
            : new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddDays(-1);   // mặc định: cuối tháng trước
        var date = Ui.DateBox(_until); date.SelectedDateChanged += (_, _) => _until = date.SelectedDate;
        var reason = Ui.Input(360, "Lý do (vd. chốt số liệu tháng 11/2026)", _reason); reason.TextChanged += (_, _) => _reason = reason.Text ?? "";
        var issues = IntegrityService.LastResult;
        return Ui.Col(
            Ui.Card("Khóa sổ theo kỳ",
                cur is DateTime c ? Ui.Banner($"Sổ đã khóa đến hết ngày {c:dd/MM/yyyy}: không lập, xác nhận, lùi ngày hay xóa phiếu vào kỳ này. Hủy phiếu cũ vẫn được (phiếu đảo ghi vào ngày hiện tại).", "ok")
                    : Ui.Banner("Chưa khóa sổ kỳ nào – mọi ngày trong giới hạn lùi 31 ngày vẫn ghi được.", "warn"),
                Ui.Row(Ui.Label("Khóa sổ đến hết ngày", true), date, Ui.Label("Lý do", true), reason,
                    Ui.BtnAsync("Khóa sổ…", async () =>
                    {
                        var until = _until ?? throw new BusinessException("Chọn ngày khóa sổ.");
                        if (string.IsNullOrWhiteSpace(_reason)) throw new BusinessException("Ghi lý do khóa sổ.");
                        var drafts = lk.DraftsUpTo(until);
                        var errs = IntegrityService.Refresh(X.C).Where(i => i.Level == "Lỗi").ToList();
                        var msg = $"Khóa sổ đến hết ngày {until:dd/MM/yyyy}? Sau khi khóa, số liệu kỳ này cố định." +
                                  (drafts.Count > 0 ? $"\n\nCó {drafts.Count} phiếu nháp ngày trong kỳ sẽ không xác nhận được: {string.Join(", ", drafts.Take(8))}" : "") +
                                  (errs.Count > 0 ? $"\n\nCẢNH BÁO: kiểm tra dữ liệu đang có {errs.Count} lỗi – nên xử lý trước khi khóa." : "");
                        if (await Dialog.ReasonAndPin("Khóa sổ", msg) is null) return;
                        lk.Lock(until, _reason); _reason = ""; _until = null; App.Main.Status($"Đã khóa sổ đến {until:dd/MM/yyyy}.", "ok"); Reload();
                    }, primary: true),
                    cur is null ? null : Ui.BtnAsync("Mở khóa sổ…", async () =>
                    {
                        var r = await Dialog.ReasonAndPin("Mở khóa sổ", $"Mở khóa sổ đang khóa đến {cur:dd/MM/yyyy}? Kỳ này sẽ lại sửa được. Nhập lý do và PIN quản lý.");
                        if (r is null) return;
                        lk.Unlock(r); _until = null; App.Main.Status("Đã mở khóa sổ.", "warn"); Reload();
                    }, danger: true)),
                Ui.Hint("Thường khóa sổ ngày cuối tháng sau khi đã kiểm kê và đối chiếu Nhập – xuất – tồn tháng đó. Mở khóa cần PIN quản lý và được ghi nhật ký."),
                Ui.List(lk.History(), new (string, Func<PeriodLockRow, string>, bool)[]
                {
                    ("Thời điểm", h => Ui.DT(h.CreatedAt), false), ("Thao tác", h => h.Action == "LOCK" ? "Khóa sổ" : "Mở khóa", false),
                    ("Khóa đến", h => h.LockedUntil is DateTime d ? Ui.D(d) : "—", false), ("Lý do", h => h.Reason ?? "", false)
                }, maxHeight: 200)),
            Ui.Card("Kiểm tra toàn vẹn dữ liệu",
                Ui.Row(Ui.Btn("Chạy kiểm tra ngay", () => Ui.Try(() => { IntegrityService.Refresh(X.C); Reload(); }), primary: true),
                    IntegrityService.LastRun is DateTime t ? Ui.Hint($"Lần kiểm tra gần nhất: {Ui.DT(t)} (tự chạy mỗi khi mở phần mềm).") : null),
                issues is null ? Ui.Hint("Chưa chạy kiểm tra.")
                    : issues.Count == 0 ? Ui.Banner("Dữ liệu toàn vẹn: tồn kho khớp tổng giao dịch, sổ cân đối liên tục, phiếu hủy khớp, kỳ đã khóa không đổi.", "ok")
                    : Ui.Col(Ui.Banner($"{issues.Count(i => i.Level == "Lỗi")} lỗi, {issues.Count(i => i.Level == "Cảnh báo")} cảnh báo.", issues.Any(i => i.Level == "Lỗi") ? "bad" : "warn"),
                        Ui.List(issues, new (string, Func<IntegrityIssue, string>, bool)[]
                        {
                            ("Mức", i => i.Level, false), ("Mảng", i => i.Area, false), ("Nội dung", i => i.Message, false), ("Phiếu / mã", i => i.Ref ?? "", false)
                        }, maxHeight: 360))));
    }
}
