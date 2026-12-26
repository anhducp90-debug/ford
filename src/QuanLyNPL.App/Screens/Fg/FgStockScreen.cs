using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

/// <summary>Tồn thành phẩm: theo chủng loại, đồng bộ, đóng gói (thùng / kiện).</summary>
public sealed class FgStockScreen : Screen
{
    public override string Title => "Tồn thành phẩm";
    public override string Subtitle => "Ba góc nhìn: theo chủng loại × size (chiếc chưa đóng thùng), tồn đồng bộ (bộ ghép được theo size), tồn đóng gói (thùng / kiện trong kho, số thứ tự, số bộ theo size).";
    long? _order; string _view = "sync";

    protected override Control Build()
    {
        var orders = Fg.S.ActiveOrders();
        var opts = new List<Opt<long?>> { new("Tất cả đơn", null) }.Concat(orders.Select(o => new Opt<long?>($"{o.No} – {o.ProductCode} ({o.CustomerCode})", o.Id))).ToList();
        if (_order is long id && orders.All(o => o.Id != id)) _order = null;
        var seg = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var (k, t) in new[] { ("variant", "Theo chủng loại"), ("sync", "Đồng bộ"), ("pack", "Đóng gói") })
        {
            var b = Ui.Btn(t, () => { _view = k; Reload(); }, primary: _view == k); b.Classes.Add("view-toggle");
            seg.Children.Add(b);
        }
        var head = Ui.Row(Ui.Label("Đơn hàng"), Ui.Combo(opts, _order, 380, v => { _order = v; Reload(); }), seg);
        if (orders.Count == 0) return Ui.Col(head, Ui.Empty("Chưa có thành phẩm nhập kho.", "box"));
        var table = _view switch { "variant" => Fg.S.StockByVariant(_order), "pack" => Fg.S.StockPacked(_order), _ => Fg.S.StockSynced(_order) };
        return Ui.Col(head, Ui.Card(table.Title, Fg.InfoLine(table), table.Rows.Count == 0 ? Ui.Hint("Không có dòng tồn.") : Ui.Table(table),
            _view == "pack" && _order is long oid ? Ui.Col(Ui.H3("Từng thùng / kiện"), Ui.Table(Fg.S.PackList(oid))) : null));
    }
}
