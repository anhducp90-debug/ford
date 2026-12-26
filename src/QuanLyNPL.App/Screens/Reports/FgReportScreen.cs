using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

/// <summary>Báo cáo kho thành phẩm: nhập – xuất theo kỳ, tổng hợp theo đơn, giao hàng theo khách; packing list PDF.</summary>
public sealed class FgReportScreen : Screen
{
    public override string Title => "Báo cáo thành phẩm";
    public override string Subtitle => "Nhập – xuất thành phẩm theo khoảng ngày (nhập theo chiếc, xuất theo bộ), tổng hợp theo đơn, giao hàng theo khách: đã giao / còn lại so với đơn và các đợt giao. Không tính phiếu đã hủy.";
    DateTime? _from = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1), _to = DateTime.Today;
    long? _cust, _order; string _view = "move", _type = "";

    public static readonly (string Id, string Label)[] Views = { ("move", "Nhập – xuất theo kỳ"), ("sum", "Tổng hợp theo đơn"), ("ship", "Giao hàng theo khách") };

    protected override Control Build()
    {
        var f = Ui.DateBox(_from); f.SelectedDateChanged += (_, _) => { if (f.SelectedDate?.Date != _from?.Date) { _from = f.SelectedDate?.Date; Reload(); } };
        var t = Ui.DateBox(_to); t.SelectedDateChanged += (_, _) => { if (t.SelectedDate?.Date != _to?.Date) { _to = t.SelectedDate?.Date; Reload(); } };
        var orders = X.Q.Orders(_cust).Select(o => new Opt<long?>($"{o.No} – {o.ProductCode} ({o.CustomerCode}){(o.Status == "OPEN" ? "" : " · đã đóng")}", o.Id)).Prepend(new Opt<long?>("Tất cả đơn", null)).ToList();
        if (_order is long oid && orders.All(o => o.Value != oid)) _order = null;
        var seg = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var (k, label) in Views) { var vb = Ui.Btn(label, () => { _view = k; Reload(); }, primary: _view == k); vb.Classes.Add("view-toggle"); seg.Children.Add(vb); }
        var filters = Ui.Row(Ui.Label("Từ ngày"), f, Ui.Label("Đến ngày"), t,
            Ui.Label("Khách hàng"), Ui.Combo(Opts.Customers(false, "Tất cả"), _cust, 240, v => { _cust = v; Reload(); }),
            Ui.Label("Đơn hàng"), Ui.Combo(orders, _order, 300, v => { _order = v; Reload(); }),
            _view != "move" ? null : Ui.Label("Loại phiếu"),
            _view != "move" ? null : Ui.Combo(new[] { new Opt<string>("Nhập và xuất", ""), new("Chỉ nhập", "IN"), new("Chỉ xuất", "OUT") }, _type, 160, v => { _type = v ?? ""; Reload(); }));
        var table = _view switch
        {
            "sum" => X.FgRep.Summary(_from, _to, _cust, _order),
            "ship" => X.FgRep.Deliveries(_from, _to, _cust, _order),
            _ => X.FgRep.Movements(_from, _to, _cust, _order, _type.Length == 0 ? null : _type)
        };
        return Ui.Col(seg, filters,
            Ui.Card(table.Title, Fg.InfoLine(table), Ui.Col(table.Filters.Select(x => (Control)Ui.Hint(x)).ToArray()),
                table.Rows.Count == 0 ? Ui.Hint("Không có dữ liệu trong phạm vi đã chọn.") : Ui.Table(table)),
            _order is long o2 ? Ui.Card("Packing list của đơn", Fg.PackingButtons(o2),
                Ui.Hint("Mọi thùng / kiện đã đóng của đơn (kể cả đã xuất). Packing list của từng lần giao: Xuất thành phẩm › chọn phiếu › Packing list (phiếu đã chọn).")) : null);
    }
}
