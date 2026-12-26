using Avalonia.Controls;
using Avalonia.Layout;
using QuanLyNPL.Core;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

public sealed class SettleScreen : Screen
{
    public override string Title => "Quyết toán & đóng đơn";
    public override string Subtitle => "Quyết toán NPL theo nơi nhận / mã NPL: nhu cầu (định mức × số lượng đã cấp), đã cấp, cấp thêm ngoài định mức, trả/chuyển đi, số dư; kèm tiến độ số lượng cấp theo size so với đơn. Còn DƯ thì phải trả kho hoặc điều chuyển trước khi đóng; còn THIẾU NPL hoặc chưa cấp hết số lượng đơn thì phải xác nhận khi đóng.";
    long? _order;

    public SettleScreen(long? orderId = null) { _order = orderId; }

    protected override Control Build()
    {
        var orders = Opts.Orders(openOnly: false);
        if (_order is null || orders.All(o => o.Value != _order)) _order = Opts.DefaultOrder(orders);
        var orderCb = Ui.Combo(orders, _order, 380, v => { _order = v; Opts.WorkingOrder = v; Reload(); });
        if (_order is null) return Ui.Col(Ui.Row(Ui.Label("Đơn hàng"), orderCb), Ui.Banner("Chưa có đơn hàng.", "warn"));
        var o = X.Q.Orders().First(x => x.Id == _order);
        var t = Ui.Form(X.Reports.SettlementReport(o.Id), o.Id);
        var dư = t.Rows.Count(r => ((string)t.Val(r, "Kết luận")!).StartsWith("Dư")); var thiếu = t.Rows.Count(r => (string)t.Val(r, "Kết luận")! == "Thiếu");
        var chưaCấp = t.Filters.Any(f => f.StartsWith("Chưa cấp"));
        return Ui.Col(
            Ui.Row(Ui.Label("Đơn hàng"), orderCb, Ui.Chip(o.Status == "OPEN" ? "Đang mở" : "Đã đóng", o.Status == "OPEN" ? "ok" : "muted")),
            Ui.Banner(string.Join("\n", t.Filters.Where(f => f.StartsWith("Kết luận") || f.StartsWith("Chưa cấp") || f.StartsWith("Cấp vượt"))), dư > 0 ? "bad" : thiếu > 0 || chưaCấp ? "warn" : "ok"),
            t.Rows.Count == 0 ? Ui.Hint("Đơn chưa cấp phát.") : Ui.Table(t, maxHeight: 520),
            Ui.Card("Tiến độ cấp theo size", Ui.Table(Ui.Form(X.Reports.IssueProgress(o.Id), o.Id), maxHeight: 360)),
            o.Status != "OPEN" ? null : Actions(o.Id, Reload),
            WriteOffBox(o),
            Ui.Row(o.Status != "OPEN" ? null : Ui.BtnAsync("Đóng đơn", async () => await CloseFlow(o.Id, o.No, Reload), primary: true),
                Ui.Btn("Bảng NPL cho khách hàng", () => App.Main.Open("Bảng NPL cho khách hàng", new ReportScreen("cust", o.CustomerId, o.Id)))));
    }

    /// <summary>Việc xử lý theo từng nơi nhận: trả phần dư / bù phần thiếu, mở phiếu đã điền sẵn từ sổ cân đối.</summary>
    static Control? Actions(long orderId, Action reload)
    {
        var s = App.X.Issue.Settlement(orderId).Where(x => x.PlaceId is not null && x.Due != 0).ToList();
        if (s.Count == 0) return null;
        var card = Ui.Card("Xử lý dư / thiếu theo nơi nhận");
        var col = (StackPanel)card.Child!;
        foreach (var g in s.GroupBy(x => (x.PlaceId!.Value, x.Place)))
        {
            var dư = g.Where(x => x.Due > 0).ToList(); var thiếu = g.Where(x => x.Due < 0).ToList();
            col.Children.Add(Ui.Row(Ui.Text(g.Key.Place, null, true),
                dư.Count == 0 ? null : Ui.Text("dư " + string.Join(", ", dư.Select(x => $"{x.Material} {Ui.N(x.Due)} {x.Unit}")), Ui.Warn),
                thiếu.Count == 0 ? null : Ui.Text("thiếu " + string.Join(", ", thiếu.Select(x => $"{x.Material} {Ui.N(-x.Due)} {x.Unit}")), Ui.Bad),
                dư.Count == 0 ? null : Ui.Btn("Trả phần dư về kho", () => App.Main.Open(ReturnScreen.ScreenTitle, new ReturnScreen(orderId, g.Key.Item1, ReturnScreen.Prefill.Surplus))),
                dư.Count == 0 ? null : Ui.Btn("Điều chuyển phần dư", () => App.Main.Open("Điều chuyển NPL dư", new SurplusScreen(orderId))),
                dư.Count == 0 ? null : Ui.BtnAsync("Duyệt hao hụt…", async () =>
                {
                    var what = string.Join("\n", dư.Select(x => $"  {x.Material}: {Ui.N(x.Due)} {x.Unit}"));
                    if (await Dialog.ReasonAndPin("Duyệt hao hụt – " + g.Key.Place, $"Phần {g.Key.Place} không trả lại được (đã nhập phiếu trả phần còn dùng được):\n{what}\n\nGhi hao hụt của {g.Key.Place}, không đổi tồn kho. Còn vải / phụ liệu trả được thì bấm \"Trả phần dư về kho\" trước.") is not string why) return;
                    App.X.Issue.WriteOff(orderId, g.Key.Item1, dư.Select(x => (x.Material, x.Due)).ToList(), App.X.Q.NextNo("HH"), why);
                    App.Main.Status($"Đã duyệt hao hụt của {g.Key.Place}.", "ok"); reload();
                }),
                thiếu.Count == 0 ? null : Ui.Btn("Bù phần thiếu", () => App.Main.Open(ReturnScreen.ScreenTitle, new ReturnScreen(orderId, g.Key.Item1, ReturnScreen.Prefill.Shortage)))));
        }
        return card;
    }

    /// <summary>Các dòng hao hụt đã duyệt của đơn: lý do, ngày; đơn còn mở thì hủy được (lý do + PIN) – phần đó trở lại là dư.</summary>
    Control? WriteOffBox(OrderRow o)
    {
        var rows = X.Issue.WriteOffs(o.Id);
        if (rows.Count == 0) return null;
        var card = Ui.Card("Hao hụt đã duyệt"); var col = (StackPanel)card.Child!;
        foreach (var w in rows)
            col.Children.Add(Ui.Row(Ui.Text($"{w.DocNo} · {w.Place} · {w.Material} {Ui.N(w.Qty)} {w.Unit}", null, true), Ui.Text($"{w.Reason} · {Ui.D(w.At)}", Ui.Muted),
                o.Status != "OPEN" ? null : Ui.BtnAsync("Hủy duyệt…", async () =>
                {
                    if (await Dialog.ReasonAndPin("Hủy duyệt hao hụt " + w.DocNo, $"{w.Material} {Ui.N(w.Qty)} {w.Unit} trở lại là dư của {w.Place} (phải trả kho, điều chuyển hoặc duyệt lại).") is not string why) return;
                    X.Issue.CancelWriteOff(w.Id, X.Q.NextNo("HH"), why); App.Main.Status("Đã hủy duyệt hao hụt.", "ok"); Reload();
                })));
        return card;
    }

    /// <summary>Đóng đơn có quyết toán: dư → báo lỗi; thiếu → hỏi xác nhận; đủ → hỏi xác nhận đóng.</summary>
    public static async Task CloseFlow(long orderId, string orderNo, Action reload)
    {
        if (!await Dialog.Confirm("Đóng đơn", Edition.IsLite ? $"Đóng đơn {orderNo}? Đơn đã đóng không nhập / đóng thùng / xuất thành phẩm tiếp (mở lại được)."
            : $"Đóng đơn {orderNo}? Đơn đã đóng không cấp phát, điều chỉnh tiếp; lượng giữ kho của đơn được nhả.")) return;
        bool allowShortage = false; string? fgReason = null;
        while (true)
        {
            try { App.X.Fg.CloseOrder(orderId, allowShortage, fgReason); break; }
            catch (FgStockOnCloseException ex) when (fgReason is null)
            {   // kho thành phẩm còn hàng: vẫn đóng được nhưng quản lý phải duyệt
                if (await Dialog.ReasonAndPin("Đóng đơn khi kho thành phẩm còn hàng", ex.Message + "\n\nQuản lý duyệt đóng đơn: nhập lý do và PIN.") is not string r) return;
                fgReason = r;
            }
            catch (ShortageOnCloseException ex) when (!allowShortage)
            {
                if (!await Dialog.Confirm("Đóng đơn khi còn thiếu", ex.Message + "\n\nXác nhận đóng đơn khi còn thiếu NPL?", "Đóng đơn", danger: true)) return;
                allowShortage = true;
            }
        }
        App.Main.Status("Đã đóng đơn " + orderNo + ".", "ok");
        reload();
    }
}
