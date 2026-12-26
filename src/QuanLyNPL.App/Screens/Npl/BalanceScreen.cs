using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

/// <summary>
/// Cân đối tổ: mọi đơn đang mở, mỗi nơi nhận đang dư / thiếu gì – xử lý bằng một nút
/// (trả hết phần dư, bù đủ phần thiếu) hoặc chuyển phần dư sang đơn/nơi khác.
/// </summary>
public sealed class BalanceScreen : Screen
{
    public override string Title => "Cân đối tổ";
    public override string Subtitle => "Mọi nơi nhận đang dư hoặc thiếu NPL so với định mức × số sản phẩm đã cấp, trên tất cả đơn đang mở. Một nút để trả hết phần dư về kho hoặc bù đủ phần thiếu (lập + xác nhận phiếu luôn).";

    protected override Control Build()
    {
        var col = Ui.Col();
        var any = false;
        foreach (var o in X.Q.Orders().Where(o => o.Status == "OPEN"))
        {
            var s = X.Issue.Settlement(o.Id).Where(x => x.PlaceId is not null && x.Due != 0).ToList();
            if (s.Count == 0) continue;
            any = true;
            var card = Ui.Card($"Đơn {o.No} · {o.ProductCode} · {o.CustomerCode}");
            var body = (StackPanel)card.Child!;
            foreach (var g in s.GroupBy(x => (Id: x.PlaceId!.Value, x.Place)))
            {
                var dư = g.Where(x => x.Due > 0).ToList(); var thiếu = g.Where(x => x.Due < 0).ToList();
                var place = g.Key.Id; var order = o;
                body.Children.Add(Ui.Row(Ui.Text(g.Key.Place, null, true),
                    dư.Count == 0 ? null : Ui.Text("dư " + string.Join(", ", dư.Select(x => $"{x.Material} {Ui.N(x.Due)} {x.Unit}")), Ui.Warn),
                    thiếu.Count == 0 ? null : Ui.Text("thiếu " + string.Join(", ", thiếu.Select(x => $"{x.Material} {Ui.N(-x.Due)} {x.Unit}")), Ui.Bad)));
                body.Children.Add(Ui.Row(
                    dư.Count == 0 ? null : Ui.BtnAsync("Trả hết phần dư", async () =>
                    {
                        if (!await Dialog.Confirm("Trả phần dư", $"{g.Key.Place} trả về kho:\n" + string.Join("\n", dư.Select(x => $"  {x.Material}: {Ui.N(x.Due)} {x.Unit}")) + "\nLập và xác nhận phiếu trả luôn?", "Trả về kho")) return;
                        var no = X.Q.NextNo("TR"); X.Issue.ReturnSurplus(order.Id, place, no);
                        App.Main.Status($"Đã trả phần dư của {g.Key.Place} (phiếu {no}).", "ok"); Reload();
                    }, primary: true),
                    dư.Count == 0 ? null : Ui.Btn("Chuyển phần dư sang đơn khác…", () => App.Main.Open("Điều chuyển NPL dư", new SurplusScreen(order.Id))),
                    thiếu.Count == 0 ? null : Ui.BtnAsync("Bù đủ phần thiếu", async () =>
                    {
                        if (!await Dialog.Confirm("Bù phần thiếu", $"Xuất bù cho {g.Key.Place}:\n" + string.Join("\n", thiếu.Select(x => $"  {x.Material}: {Ui.N(-x.Due)} {x.Unit}")) + "\nLập và xác nhận phiếu xuất bù luôn?", "Xuất bù")) return;
                        var no = X.Q.NextNo("XB"); X.Issue.SupplementShortage(order.Id, place, no);
                        App.Main.Status($"Đã xuất bù cho {g.Key.Place} (phiếu {no}).", "ok"); Reload();
                    }, primary: dư.Count == 0),
                    Ui.Btn("Sửa số lượng…", () => App.Main.Open(ReturnScreen.ScreenTitle, new ReturnScreen(order.Id, place, dư.Count > 0 ? ReturnScreen.Prefill.Surplus : ReturnScreen.Prefill.Shortage)))));
            }
            col.Children.Add(card);
        }
        if (!any) col.Children.Add(Ui.Banner("Mọi nơi nhận của các đơn đang mở đều cân đối – không dư, không thiếu.", "ok"));
        return col;
    }
}
