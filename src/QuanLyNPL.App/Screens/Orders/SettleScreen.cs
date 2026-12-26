using Avalonia.Controls;
using Avalonia.Layout;
using QuanLyNPL.Core;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

public sealed class SettleScreen : Screen
{
    public override string Title => "Quyết toán & đóng đơn";
    public override string Subtitle => "Đối chiếu NPL đã cấp với định mức của từng nơi nhận; xử lý hết phần dư rồi đóng đơn.";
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
            Ui.Row(Ui.Label("Đơn hàng"), orderCb, Ui.Chip(o.Status == "OPEN" ? "Đang mở" : "Đã đóng", o.Status == "OPEN" ? "ok" : "muted"),
                o.Status != "OPEN" ? null : Ui.BtnAsync("Đóng đơn", async () => await CloseFlow(o.Id, o.No, Reload), primary: true),
                Ui.Btn("Bảng NPL cho khách hàng", () => App.Main.Open("Bảng NPL cho khách hàng", new ReportScreen("cust", o.CustomerId, o.Id)))),
            Ui.Banner(string.Join("\n", t.Filters.Where(f => f.StartsWith("Kết luận") || f.StartsWith("Chưa cấp") || f.StartsWith("Cấp vượt"))), dư > 0 ? "bad" : thiếu > 0 || chưaCấp ? "warn" : "ok"),
            // thứ tự = thứ tự việc phải làm: kết luận → xử lý dư / thiếu → đối chiếu bảng quyết toán → tiến độ theo size
            o.Status != "OPEN" ? null : PlaceBalance.Card("Xử lý dư / thiếu theo nơi nhận", o.Id, Reload),
            t.Rows.Count == 0 ? Ui.Hint("Đơn chưa cấp phát.") : Ui.Table(t, maxHeight: 520),
            WriteOffBox(o),
            Ui.Card("Tiến độ cấp theo size", Ui.Table(Ui.Form(X.Reports.IssueProgress(o.Id), o.Id), maxHeight: 360)));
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
