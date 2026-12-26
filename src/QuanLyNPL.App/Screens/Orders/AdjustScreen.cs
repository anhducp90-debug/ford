using Avalonia.Controls;
using Avalonia.Layout;
using QuanLyNPL.Core;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

public sealed class AdjustScreen : Screen
{
    public override string Title => "Điều chỉnh đơn";
    public override string Subtitle => Edition.IsLite ? "Sửa ngày đặt, hạn giao và số bộ / số chiếc theo chủng loại của đơn; bắt buộc có lý do, ghi nhật ký. Số lượng mới là giới hạn nhập thành phẩm."
        : "Sửa ngày đặt, hạn giao; sửa số lượng thì xem chênh lệch nhu cầu trước khi lưu. Bắt buộc có lý do. Phiếu đã xác nhận không bị thay đổi, chỉ nhu cầu còn lại thay đổi (phiếu cấp sau tự bù theo sổ cân đối).";
    long? _order; bool _rebind; AdjustmentPreview? _preview; string _reason = ""; bool _byVariant; long? _loadedFor;
    readonly Dictionary<string, string> _sets = new();
    readonly Dictionary<(string v, string s), string> _pieces = new();

    public AdjustScreen(long? orderId = null) { _order = orderId; }

    protected override Control Build()
    {
        var orders = Opts.Orders();
        if (_order is null || orders.All(o => o.Value != _order)) { _order = Opts.DefaultOrder(orders); _sets.Clear(); _loadedFor = null; _preview = null; }
        var orderCb = Ui.Combo(orders, _order, 360, v => { _order = v; Opts.WorkingOrder = v; _sets.Clear(); _loadedFor = null; _preview = null; Reload(); });
        if (_order is null) return Ui.Col(Ui.Row(Ui.Label("Đơn hàng", true), orderCb), Ui.Banner("Không có đơn đang mở.", "warn"));
        var o = X.Q.Orders().First(x => x.Id == _order);
        var curLines = X.Orders.LoadLines(o.Id);
        var cur = curLines.ToDictionary(l => l.DefaultSize, l => l.Sets);
        var sizes = X.Q.ProductSizes(o.ProductId);
        foreach (var s in sizes) if (!_sets.ContainsKey(s)) _sets[s] = cur.TryGetValue(s, out var q) ? Ui.N(q) : "";
        var vars = X.Q.Variants(o.ProductId);
        if (_loadedFor != o.Id) { _byVariant = VariantQty.Load(curLines, vars, _pieces); _loadedFor = o.Id; }
        var (vqView, vqRefresh) = VariantQty.Panel(vars, sizes, _sets, _pieces, () => _byVariant, on => { _byVariant = on; _preview = null; });
        var snapA = X.Orders.LoadSnapshot(o.Id);
        var (warnView, warnUpdate) = SizeMatrix.BomWarning(_sets, OrderService.MissingBySize(snapA, sizes), null,
            "Khai báo BOM cho size đó rồi tích \"Áp dụng phiên bản BOM mới nhất\", hoặc bỏ số bộ size này.", OrderService.GapsBySize(snapA, sizes));
        var grid = SizeMatrix.Build(X.Cat.ProductSizeItems(o.ProductId), _sets, hint: s => $"hiện {Ui.N(cur.GetValueOrDefault(s))}", changed: () => { warnUpdate(); vqRefresh(); });
        var rebind = new CheckBox { Content = "Áp dụng phiên bản BOM mới nhất cho phần chưa cấp", IsChecked = _rebind };
        rebind.IsCheckedChanged += (_, _) => { _rebind = rebind.IsChecked == true; _preview = null; };
        var reason = Ui.Input(420, "Lý do điều chỉnh (bắt buộc)", _reason); reason.TextChanged += (_, _) => _reason = reason.Text ?? "";
        List<OrderLine> NewLines() => VariantQty.Lines(sizes, _sets, _pieces, _byVariant);

        var od = Ui.DateBox(o.OrderDate); var du = Ui.DateBox(o.DueDate);
        // UX-28 (mục 78): một ô Lý do, một nút Lưu điều chỉnh – lưu cả ngày đặt / hạn giao và số lượng (trước: 2 ô lý do, 2 nút lưu trên cùng màn)
        static bool SameLines(IReadOnlyList<OrderLine> a, IReadOnlyList<OrderLine> b) =>
            a.Where(l => l.Sets != 0 || l.Pieces is not null).OrderBy(l => l.DefaultSize).Select(Key).SequenceEqual(b.Where(l => l.Sets != 0 || l.Pieces is not null).OrderBy(l => l.DefaultSize).Select(Key));
        static string Key(OrderLine l) => $"{l.DefaultSize}|{l.Sets}|" + string.Join(",", (l.Pieces ?? new Dictionary<string, decimal>()).OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}={kv.Value}"));
        var info = Ui.Section("Ngày đặt, hạn giao",
            Ui.Row(Ui.Label("Ngày đặt", true), od, Ui.Label("Hạn giao"), du),
            Ui.Hint("Đổi ngày đặt không đổi phiên bản BOM đã chụp của đơn. Hạn giao để trống = chưa có hạn."));
        return Ui.Col(
            Ui.Row(Ui.Label("Đơn hàng", true), orderCb, Ui.Btn("Xem chi tiết đơn", () => OrderScreen.OpenDetail(o.Id))),
            Ui.Sheet("Điều chỉnh đơn", "Điều chỉnh", "warn", info, warnView, grid, vars.Count > 1 || _byVariant ? vqView : null, Edition.IsLite ? null : rebind, Ui.Row(Ui.Label("Lý do", true), reason),
                Ui.Row(Edition.IsLite ? null : Ui.Btn("Xem chênh lệch", () => Ui.Try(() => { _preview = X.Adjust.Preview(o.Id, NewLines(), _rebind); Reload(); })),
                    Ui.Btn("Lưu điều chỉnh", () => Ui.Try(() =>
                    {
                        var dates = (od.SelectedDate ?? o.OrderDate).Date != o.OrderDate.Date || du.SelectedDate?.Date != o.DueDate?.Date;
                        var lines = NewLines();
                        using var tx = Db.Begin(X.C);
                        if (dates) X.Orders.UpdateInfo(o.Id, od.SelectedDate ?? o.OrderDate, du.SelectedDate, _reason);
                        if (!dates || !SameLines(lines, curLines) || _rebind) X.Adjust.Apply(o.Id, lines, _reason, _rebind);
                        tx.Commit();
                        _preview = null; _reason = ""; _sets.Clear(); _loadedFor = null; Reload();
                    }, "Đã lưu điều chỉnh và ghi nhật ký."), primary: true))),
            _preview is null ? null : Ui.Card("Chênh lệch nhu cầu theo mã NPL",
                _preview.Issues.Count > 0 ? Ui.Banner(string.Join("\n", _preview.Issues.Select(i => i.Message)), "warn") : null,
                _preview.Warnings.Count > 0 ? Ui.Banner(string.Join("\n", _preview.Warnings), "warn") : null,
                Ui.List(_preview.Deltas, new (string, Func<MaterialDelta, string>, bool)[]
                {
                    ("Mã NPL", d => d.Material, false), ("Trước", d => Ui.N(d.Before), true), ("Sau", d => Ui.N(d.After), true),
                    ("Chênh lệch", d => (d.Diff > 0 ? "+" : "") + Ui.N(d.Diff), true), ("Đã cấp", d => Ui.N(d.Issued), true)
                }, maxHeight: 320)),
            Edition.IsLite ? null : Ui.Card("Lịch sử cấu hình của đơn",
                Ui.List(X.Adjust.History(o.Id), new (string, Func<OrderVersionInfo, string>, bool)[]
                {
                    ("Phiên bản", v => v.No.ToString(), true), ("Thời điểm", v => Ui.DT(v.At), false), ("Lý do", v => v.Reason ?? "", false), ("BOM áp dụng", v => v.BomSummary, false)
                }, maxHeight: 240)));
    }
}
