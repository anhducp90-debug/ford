using Avalonia.Controls;

namespace QuanLyNPL.App.Screens;

/// <summary>Báo cáo ngày (in / xuất khi cần): phiếu NPL và thành phẩm trong ngày, phiếu NPL nháp còn treo.</summary>
public sealed class DailyScreen : Screen
{
    public const string ScreenTitle = "Báo cáo ngày";
    public override string Title => ScreenTitle;
    public override string Subtitle => Edition.IsLite ? "Mọi phiếu nhập / xuất thành phẩm trong ngày (đã xác nhận, đã hủy) – dùng khi bàn giao ca hoặc báo cáo. In / xuất bằng nút Xuất PDF / Xuất Excel của bảng."
        : "Mọi phiếu nhập / xuất NPL và thành phẩm trong ngày (đã xác nhận, đã hủy) và các phiếu NPL nháp còn treo – dùng khi bàn giao ca hoặc báo cáo. In / xuất bằng nút Xuất PDF / Xuất Excel của bảng.";
    DateTime _day = DateTime.Today;

    protected override Control Build()
    {
        var d = Ui.DateBox(_day);
        d.SelectedDateChanged += (_, _) => { if (d.SelectedDate is DateTime v && v.Date != _day) { _day = v.Date; Reload(); } };
        var t = X.Reports.Daily(_day, npl: !Edition.IsLite) with { Dept = Edition.IsLite ? QuanLyNPL.Data.FinishedGoodsService.ReportDept : "Kho NPL – Kho thành phẩm" };
        return Ui.Col(
            Ui.Row(Ui.Label("Ngày"), d, Ui.Btn("Hôm nay", () => { _day = DateTime.Today; Reload(); }), Ui.Btn("Hôm qua", () => { _day = DateTime.Today.AddDays(-1); Reload(); })),
            Ui.Card(t.Title, Ui.Hint(t.Filters[0]),
                t.Rows.Count == 0 ? Ui.Hint("Không có phiếu nào trong ngày.") : Ui.Table(t, maxHeight: 620)));
    }
}
