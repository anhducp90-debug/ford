using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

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
            case "Đơn hàng": OrderScreen.OpenDetail(h.Id); break;
            case "NPL": App.Main.Open("Thẻ kho", new ReportScreen("card") { Material = h.Title }); break;
            case "Mã hàng": App.Main.Open("BOM & định mức", new BomScreen(h.Id)); break;
            case "Nơi nhận": App.Main.Go("Cân đối tổ"); break;
            case "Khách hàng": App.Main.Go("Khách hàng"); break;
            default:
                var d = X.Q.Docs().First(x => x.Id == h.Id);
                if (d.Type == "IN") App.Main.Open("Phiếu nhập", new ReceiptScreen(d.Id));
                else if (h.Key == "OUT:issue") App.Main.Open("Cấp phát cho tổ", new IssueScreen(d.OrderId, d.Id));
                else if (d.OrderId is long oid && d.Type is "OUT" or "RETURN") App.Main.Open(ReturnScreen.ScreenTitle, new ReturnScreen(oid, docId: d.Id));
                else App.Main.Go("Kiểm kê & điều chỉnh tồn");
                break;
        }
    }
}
