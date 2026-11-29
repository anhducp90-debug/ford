using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using QuanLyNPL.Core;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

/// <summary>
/// Cân đối tổ: mọi đơn đang mở, mỗi nơi nhận đang dư / thiếu gì – xử lý bằng một nút
/// (trả hết phần dư, bù đủ phần thiếu) hoặc chuyển phần dư sang đơn/nơi khác.
/// </summary>
public sealed class BalanceScreen : Screen
{
    public override string Title => "Cân đối tổ";
    public override string Subtitle => "Mọi nơi nhận đang dư hoặc thiếu NPL so với định mức × số bộ đã cấp, trên tất cả đơn đang mở. Một nút để trả hết phần dư về kho hoặc bù đủ phần thiếu (lập + xác nhận phiếu luôn).";

    protected override Control Build()
    {
        var col = Ui.Col();
        var any = false;
        foreach (var o in X.Q.Orders().Where(o => o.Status == "OPEN"))
        {
            var s = X.Issue.Settlement(o.Id).Where(x => x.PlaceId is not null && Math.Round(x.Balance, 2) != 0).ToList();
            if (s.Count == 0) continue;
            any = true;
            var card = Ui.Card($"Đơn {o.No} · {o.ProductCode} · {o.CustomerCode}");
            var body = (StackPanel)card.Child!;
            foreach (var g in s.GroupBy(x => (Id: x.PlaceId!.Value, x.Place)))
            {
                var dư = g.Where(x => x.Balance > 0).ToList(); var thiếu = g.Where(x => x.Balance < 0).ToList();
                var place = g.Key.Id; var order = o;
                body.Children.Add(Ui.Row(Ui.Text(g.Key.Place, null, true),
                    dư.Count == 0 ? null : Ui.Text("dư " + string.Join(", ", dư.Select(x => $"{x.Material} {Ui.N(x.Balance)} {x.Unit}")), Ui.Warn),
                    thiếu.Count == 0 ? null : Ui.Text("thiếu " + string.Join(", ", thiếu.Select(x => $"{x.Material} {Ui.N(-x.Balance)} {x.Unit}")), Ui.Bad)));
                body.Children.Add(Ui.Row(
                    dư.Count == 0 ? null : Ui.BtnAsync("Trả hết phần dư", async () =>
                    {
                        if (!await Dialog.Confirm("Trả phần dư", $"{g.Key.Place} trả về kho:\n" + string.Join("\n", dư.Select(x => $"  {x.Material}: {Ui.N(x.Balance)} {x.Unit}")) + "\nLập và xác nhận phiếu trả luôn?", "Trả về kho")) return;
                        var no = X.Q.NextNo("TR"); X.Issue.ReturnSurplus(order.Id, place, no);
                        App.Main.Status($"Đã trả phần dư của {g.Key.Place} (phiếu {no}).", "ok"); Reload();
                    }, primary: true),
                    dư.Count == 0 ? null : Ui.Btn("Chuyển phần dư sang đơn khác…", () => App.Main.Open("Điều chuyển NPL dư", new SurplusScreen(order.Id))),
                    thiếu.Count == 0 ? null : Ui.BtnAsync("Bù đủ phần thiếu", async () =>
                    {
                        if (!await Dialog.Confirm("Bù phần thiếu", $"Xuất bù cho {g.Key.Place}:\n" + string.Join("\n", thiếu.Select(x => $"  {x.Material}: {Ui.N(-x.Balance)} {x.Unit}")) + "\nLập và xác nhận phiếu xuất bù luôn?", "Xuất bù")) return;
                        var no = X.Q.NextNo("XB"); X.Issue.SupplementShortage(order.Id, place, no);
                        App.Main.Status($"Đã xuất bù cho {g.Key.Place} (phiếu {no}).", "ok"); Reload();
                    }, primary: dư.Count == 0),
                    Ui.Btn("Sửa số lượng…", () => App.Main.Open("Trả NPL & xuất bù", new ReturnScreen(order.Id, place, dư.Count > 0 ? ReturnScreen.Prefill.Surplus : ReturnScreen.Prefill.Shortage)))));
            }
            col.Children.Add(card);
        }
        if (!any) col.Children.Add(Ui.Banner("Mọi nơi nhận của các đơn đang mở đều cân đối – không dư, không thiếu.", "ok"));
        return col;
    }
}

/// <summary>Tra cứu nhanh: gõ số đơn, mã NPL, số phiếu / hóa đơn, mã hàng, nơi nhận, khách hàng → mở đúng màn hình.</summary>
public sealed class SearchScreen : Screen
{
    public override string Title => "Tra cứu nhanh";
    public override string Subtitle => "Gõ một phần số đơn, mã/tên NPL, số phiếu hoặc số hóa đơn, mã hàng, nơi nhận, khách hàng. Bấm kết quả (hoặc Enter để mở kết quả đầu) – mở thẳng màn hình liên quan. Phím tắt: Ctrl+K từ bất kỳ đâu.";
    public static string Text = "";

    public SearchScreen(string? text = null) { if (text is not null) Text = text; }

    protected override Control Build()
    {
        var box = Ui.Input(420, "Số đơn, mã NPL, số phiếu, hóa đơn, mã hàng…", Text);
        var results = new StackPanel { Spacing = 4 };
        List<SearchHit> hits = new();
        void Fill()
        {
            results.Children.Clear();
            hits = X.Q.Search(Text);
            if (Text.Trim().Length == 0) { results.Children.Add(Ui.Hint("Nhập từ khóa để tra cứu.")); return; }
            if (hits.Count == 0) { results.Children.Add(Ui.Banner($"Không tìm thấy \"{Text}\".", "warn")); return; }
            foreach (var h in hits)
            {
                var b = new Button { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Avalonia.Thickness(10, 6),
                    Content = Ui.Row(Ui.Chip(h.Kind, "muted"), Ui.Text(h.Title, null, true), Ui.Text(h.Detail, Ui.Muted)) };
                var hit = h; b.Click += (_, _) => Ui.Try(() => Go(hit));
                results.Children.Add(b);
            }
        }
        box.TextChanged += (_, _) => { Text = box.Text ?? ""; Fill(); };
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter && hits.Count > 0) { e.Handled = true; Ui.Try(() => Go(hits[0])); } };
        Fill();
        Ui.FocusLater(box);
        return Ui.Col(box, results);
    }

    public static void Go(SearchHit h)
    {
        var X = App.X;
        switch (h.Kind)
        {
            case "Đơn hàng": App.Main.Open("Đơn hàng", new OrderScreen(h.Id)); break;
            case "NPL": App.Main.Open("Thẻ kho", new ReportScreen("card") { Material = h.Title }); break;
            case "Mã hàng": App.Main.Open("BOM & định mức", new BomScreen(h.Id)); break;
            case "Nơi nhận": App.Main.Go("Cân đối tổ"); break;
            case "Khách hàng": App.Main.Go("Khách hàng"); break;
            default:
                var d = X.Q.Docs().First(x => x.Id == h.Id);
                if (d.Type == "IN") App.Main.Open("Phiếu nhập", new ReceiptScreen(d.Id));
                else if (h.Key == "OUT:issue") App.Main.Open("Cấp phát cho tổ", new IssueScreen(d.OrderId, d.Id));
                else if (d.OrderId is long oid && d.Type is "OUT" or "RETURN") App.Main.Open("Trả NPL & xuất bù", new ReturnScreen(oid, docId: d.Id));
                else App.Main.Go("Kiểm kê & điều chỉnh tồn");
                break;
        }
    }
}
