using Avalonia;
using Avalonia.Media;
using Avalonia.Controls;
using Avalonia.Layout;
using QuanLyNPL.Core;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

public sealed partial class CheckScreen : Screen
{
    /// <summary>"THIẾU NPL khâu Cắt: VAI thiếu 242,6 m · khâu Đóng gói: THE thiếu 400 cái" – thiếu NPL của BOM khâu nào báo đúng khâu đó.</summary>
    static string ShortBanner(List<AvailabilityLine> shortL, IReadOnlyDictionary<string, List<string>> byMat, Func<string, string> unit, MaxSetsSummary? max)
    {
        string Item(AvailabilityLine l) => $"{l.MaterialCode} thiếu {Ui.N(-l.Balance)} {unit(l.MaterialCode)}".TrimEnd();
        string Pct(string t) => OrderStages.PctText(t, max) is { Length: > 0 } p ? $" ({p})" : "";
        var parts = OrderStages.Order.Select(t => (t, ls: shortL.Where(l => byMat.TryGetValue(l.MaterialCode, out var st) && st.Contains(t)).ToList()))
            .Where(x => x.ls.Count > 0).Select(x => $"khâu {OrderStages.Name(x.t)}{Pct(x.t)}: {string.Join("; ", x.ls.Select(Item))}").ToList();
        return $"THIẾU NPL – {shortL.Count} mã thiếu" + (parts.Count > 0 ? " · " + string.Join(" · ", parts) : ": " + string.Join("; ", shortL.Select(Item)));
    }

    public override string Title => "Kiểm tra khả năng đáp ứng";
    public override string Subtitle => _many ? "Tích các đơn cần sản xuất, phần mềm cộng NPL còn phải cấp của các đơn đó rồi so với tồn kho." : "Cân đối = Đã cấp cho đơn + Tồn thực tế − Giữ cho đơn khác − Nhu cầu (dương = thừa, âm = thiếu). Các cột bên phải tự cân: Tồn thực tế = Đã nhập − Đã cấp cho đơn − Cấp thêm ngoài ĐM − Xuất khác / điều chỉnh. Thiếu BOM/định mức thì báo CHƯA ĐỦ DỮ LIỆU, không kết luận đủ.";
    long? _order; bool _onlyShort; string? _mat; string _resQty = "";

    /// <summary>Chế độ và khách đang xem (nhớ trong phiên làm việc); mở màn cho một đơn cụ thể thì luôn ở chế độ Một đơn.</summary>
    static bool _manyLast; bool _many { get => _manyLast; set => _manyLast = value; }
    static long? _cust;

    public CheckScreen(long? orderId = null) { _order = orderId; if (orderId is not null) _many = false; }

    protected override Control Build()
    {
        if (_many) return BuildMany();
        var orders = Opts.Orders();
        if (_order is null || orders.All(o => o.Value != _order)) _order = Opts.DefaultOrder(orders);
        var orderCb = Ui.Combo(orders, _order, 380, v => { _order = v; Opts.WorkingOrder = v; _mat = null; Reload(); });
        if (_order is null) return Ui.Col(Ui.Row(Modes()), Ui.Row(Ui.Label("Đơn hàng"), orderCb), Ui.Banner("Không có đơn đang mở.", "warn"));
        var o = _order.Value;
        var r = X.Stock.CheckOrder(o, X.Orders);
        var d = X.Orders.CalculateDemand(o);
        var table = Ui.Form(X.Reports.OrderAvailability(o, _onlyShort), o);
        var only = new CheckBox { Content = "Chỉ mã thiếu", IsChecked = _onlyShort };
        only.IsCheckedChanged += (_, _) => { _onlyShort = only.IsChecked == true; Reload(); };
        var shortL = r.Lines.Where(l => !l.Incomplete && l.Shortage > 0).ToList();
        var incL = r.Lines.Where(l => l.Incomplete).ToList();
        var cross = X.Reports.CrossOrderShortage(o);   // UX-01: từng đơn đủ nhưng các đơn mở cộng lại thiếu
        var max = X.Reports.MaxSets(o).Summary;
        var byMat = X.Reports.StagesByMaterial(o);
        // Màu: thiếu NPL đóng gói vàng; Cắt / Sản xuất theo % số bộ làm được / tổng đơn (OrderStages.Severity)
        var shortTypes = shortL.SelectMany(l => byMat.TryGetValue(l.MaterialCode, out var st) ? st : new List<string>()).Distinct().ToList();
        var shortSev = max.Complete && shortTypes.Count > 0 ? max.SeverityOf(shortTypes) : "bad";
        var banner = Ui.Col(
            !d.OrderComplete ? Ui.Banner("CHƯA ĐỦ DỮ LIỆU: " + string.Join("; ", d.Issues.Where(i => i.Material is null).Select(i => i.Message).Distinct()), "warn") : null,
            d.OrderComplete && shortL.Count > 0 ? Ui.Banner(ShortBanner(shortL, byMat, m => table.Rows.FirstOrDefault(rw => (string?)rw[0] == m)?[2] as string ?? "", max.Complete ? max : null), shortSev) : null,
            d.OrderComplete && incL.Count > 0 ? Ui.Banner($"CHƯA ĐỦ DỮ LIỆU cho {incL.Count} mã NPL (thiếu định mức ở size có trong đơn – nhu cầu chỉ tạm tính): " +
                string.Join("; ", d.Issues.Where(i => i.Material is not null).Select(i => i.Message).Distinct()), "warn") : null,
            r.Status == FulfillStatus.Enough && cross.Count == 0 ? Ui.Banner("ĐỦ NPL – tồn khả dụng đáp ứng toàn bộ nhu cầu.", "ok") : null,
            d.Gaps.Count == 0 || Edition.IsLite ? null : Ui.Banner(OrderService.GapText(d.Gaps), "warn"),   // UX-02: NPL theo size thiếu định mức ở size của đơn
            cross.Count == 0 ? null : Ui.Banner((r.Status == FulfillStatus.Enough ? "ĐỦ cho đơn này nhưng " : "") + "THIẾU KHI TÍNH CHUNG các đơn đang mở: " +
                string.Join(" · ", cross.Select(x => $"{x.Material} thiếu {Ui.N(x.Short)} {x.Unit} (cùng cần với {string.Join(", ", x.OtherOrders)}" +
                    (x.ShortByDue is decimal sd ? (sd == 0 ? "; ưu tiên theo hạn giao: đơn này ĐỦ" : $"; ưu tiên theo hạn giao: đơn này THIẾU {Ui.N(sd)}") : "") + ")")) +
                " – báo khách giao bù trước khi cấp, kẻo đơn cấp sau bị thiếu.", "warn"),
            X.Reports.ExcludedText() is { Length: > 0 } ex ? Ui.Banner(ex + " (chọn ở Nhiều đơn của khách).", "info") : null);
        var maxLine = max.Complete
            ? Ui.Banner(max.Stages is { Count: > 0 }
                ? $"Theo cơ cấu size của đơn: {max.StageText}" + (max.ShortStagesText.Length > 0 ? $" – thiếu NPL {max.ShortStagesText}." : " – đủ NPL mọi khâu.")
                : $"Có thể sản xuất tối đa {Ui.N(max.MaxSets)} / {Ui.N(max.OrderedSets)} bộ theo cơ cấu size của đơn ({Ui.N(Num.PctDone(max.Ratio, 1m))}%)" +
                  (max.MaxSets < max.OrderedSets ? $" – giới hạn bởi {string.Join(", ", max.Limiting)}." : "."), max.MaxSets < max.OrderedSets ? "muted" : "ok")
            : null;
        var res = X.Q.Reservations(o);
        ReservationRow? selRes = null;
        var resQty = Ui.Input(100, "Số lượng", _resQty); resQty.TextChanged += (_, _) => _resQty = resQty.Text ?? "";
        return Ui.Col(
            Ui.Row(Modes().Concat(new Control?[] { Ui.Label("Đơn hàng"), orderCb, only,
                Ui.Btn("Lập phiếu cấp cho đơn", () => App.Main.Open("Cấp phát cho tổ", new IssueScreen(o))) }).ToArray()),
            BomNotice.For(o, Reload), banner, maxLine,
            Ui.Row(Ui.Btn("Xem số bộ tối đa theo từng size", () => App.Main.Open("Số bộ tối đa sản xuất được", new ReportScreen("max") { OrderId = o }))),
            Ui.Table(table, row => { var m = row?[0] as string; if (m is not null && m != _mat) { _mat = m; Reload(); } }),
            _mat is null ? Ui.Hint("Chọn một mã NPL để xem nhu cầu đến từ BOM / chủng loại / size nào và để giữ kho.") :
            Ui.Card($"Nguồn nhu cầu {_mat}",
                Ui.Table(new ReportTable("", Array.Empty<string>(), new[] { "BOM", "Chủng loại", "Size", "Nhu cầu" },
                    d.Sources.Where(s => s.MaterialCode == _mat).Select(s => new object?[] {
                        X.Orders.LoadSnapshot(o).Boms.FirstOrDefault(b => b.Id == s.BomId)?.Name ?? s.BomId,
                        s.Variant == DemandCalculator.SetScope ? "Cả bộ" : s.Variant, s.VariantSize, Math.Round(s.Qty, 4) }).ToList()), maxHeight: 260),
                Ui.Row(Ui.Label("Giữ kho cho đơn"), resQty, Ui.Btn("Giữ kho", () => Ui.Try(() =>
                {
                    X.Stock.Reserve(o, _mat, Ui.Dec(_resQty, "số lượng giữ")); _resQty = ""; Reload();
                }, "Đã giữ kho cho đơn.")), Ui.Hint("Lượng giữ trừ vào tồn khả dụng của các đơn khác; tự giảm khi xác nhận xuất cho đơn này."))),
            Ui.Card("Đang giữ kho cho đơn",
                Ui.List(res, new (string, Func<ReservationRow, string>, bool)[] { ("Mã NPL", x => x.Material, false), ("Số lượng giữ", x => Ui.N(x.Qty), true) }, x => selRes = x, 200),
                Ui.Row(Ui.Btn("Nhả giữ kho dòng đang chọn", () => Ui.Try(() =>
                {
                    if (selRes is null) throw new BusinessException("Chọn một dòng giữ kho.");
                    X.Stock.ReleaseReservation(selRes.Id); Reload();
                }, "Đã nhả giữ kho.")))));
    }
}
