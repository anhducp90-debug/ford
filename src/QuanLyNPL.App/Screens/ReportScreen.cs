using Avalonia.Controls;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

public sealed class ReportScreen : Screen
{
    public static readonly (string Id, string Title)[] Kinds =
    {
        ("stock", "Tồn hiện tại"), ("inout", "Nhập – xuất – tồn"), ("norm", "Định mức một bộ"), ("demand", "Nhu cầu theo đơn"),
        ("short", "Cảnh báo thiếu"), ("max", "Số bộ tối đa sản xuất được"), ("settle", "Quyết toán NPL theo đơn"), ("progress", "Tiến độ cấp phát theo size"), ("loss", "Hao hụt vượt định mức"), ("fulfil", "Đáp ứng đơn hàng"), ("hist", "Lịch sử giao dịch"), ("card", "Thẻ kho"), ("cfg", "Lịch sử cấu hình"),
        ("receipt", "Báo cáo nhập kho"), ("issue", "Báo cáo xuất kho"), ("group", "Tồn theo nhóm NPL"), ("low", "Hàng sắp hết"), ("over", "Tồn vượt tối đa"), ("slow", "Tồn lâu ngày"), ("supplier", "Theo nhà cung cấp")
    };

    readonly string _kind;
    DateTime? _from, _to; long? _cust; long? _order; string? _mat; bool _onlyShort, _detail; string? _group; long? _supplier; int _slowDays = 90;
    public long? ProductId { get; set; }
    public long? OrderId { get => _order; set => _order = value; }
    public string? Material { get => _mat; set => _mat = value; }
    DateTime _asOf = DateTime.Today;

    public ReportScreen(string kind)
    {
        _kind = kind;
        if (kind is "inout" or "hist" or "card" or "loss" or "receipt" or "issue" or "supplier") { _from = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1); _to = DateTime.Today; }
    }

    public override string Title => Kinds.First(k => k.Id == _kind).Title;
    public override string Subtitle => _kind switch
    {
        "norm" => "Lượng NPL cho 1 bộ theo từng size = Σ (SL chủng loại trong bộ × định mức × (1 + hao hụt)) + định mức BOM theo bộ. Chọn \"Chi tiết nguồn\" để xem từng chủng loại/BOM.",
        "inout" => "Tồn cuối kỳ = Tồn đầu kỳ + Nhập − Xuất cấp phát − Xuất khác + Trả về kho + Điều chỉnh (chỉ giao dịch đã xác nhận). Chờ nhập / Chờ xuất là phiếu nháp; Khả dụng hiện tại = Tồn hiện tại − Chờ xuất − Đã giữ cho đơn.",
        "stock" => "Khả dụng = Tồn thực tế − Đã giữ (giữ kho cho đơn + phiếu xuất nháp). Thừa / thiếu so với đơn mở = đáp ứng các đơn đang mở: Tồn thực tế − phần các đơn mở còn phải cấp (+ thừa, − thiếu; trống = đơn chưa đủ dữ liệu BOM). Mức tồn: khả dụng ≤ tồn tối thiểu → Sắp hết (chỉ NPL có trong BOM của đơn đang mở); tồn thực tế > tồn tối đa → Vượt tối đa. Đặt ngưỡng ở Thiết lập › Nguyên phụ liệu.",
        "receipt" => "Từng dòng phiếu nhập theo ngày chứng từ: bên giao, bên nhận, lý do nhập và số lượng thực nhập. Chỉ phiếu đã xác nhận mới được ghi vào tồn.",
        "issue" => "Từng dòng phiếu xuất theo ngày chứng từ: loại xuất, đơn hàng, mã hàng, nơi nhận, đề xuất theo định mức và thực xuất. Vượt đề xuất = thực xuất − đề xuất (khi lớn hơn).",
        "group" => "Tồn theo nhóm NPL, tách theo đơn vị tính (không cộng lẫn m / cái / cuộn). Nhóm khai báo ở Thiết lập › Nguyên phụ liệu.",
        "low" => "Mã có tồn tối thiểu và khả dụng (tồn − chờ xuất − đã giữ) ≤ tối thiểu. Đề xuất nhập thêm = (tồn tối đa nếu có, không thì tối thiểu) − khả dụng − chờ nhập.",
        "over" => "Mã có tồn thực tế lớn hơn tồn tối đa: cân nhắc dừng đặt hàng, điều chuyển hoặc dùng cho đơn khác.",
        "slow" => "Mã còn tồn nhưng không có phiếu xuất đã xác nhận trong số ngày đã chọn (tính từ lần xuất gần nhất; chưa xuất bao giờ thì từ lần nhập đầu tiên).",
        "supplier" => "Theo phiếu nhập đã xác nhận trong kỳ có ghi nhà cung cấp: số phiếu, số dòng, dòng giao thiếu / thừa so với chứng từ, tỷ lệ giao đủ (trên các dòng có số lượng chứng từ).",
        "hist" => "Mọi biến động tồn đã xác nhận (nhập, xuất cấp phát, xuất bù / cấp thêm, trả, điều chỉnh kiểm kê, chuyển NPL) kèm khách hàng, đơn, phạm vi, nơi xuất, nơi nhận, ghi chú.",
        "card" => "Thẻ kho của một mã NPL: tồn đầu kỳ, từng phiếu nhập/xuất trong kỳ với tồn sau mỗi giao dịch, cộng phát sinh và tồn cuối kỳ.",
        "short" => "Cân đối = Đã cấp cho đơn + Tồn thực tế − Giữ cho đơn khác − Nhu cầu: dương là thừa, âm là thiếu. Các cột bên phải tự cân: Tồn thực tế = Đã nhập − Đã cấp cho đơn − Cấp thêm ngoài ĐM − Xuất khác / điều chỉnh. Tồn khả dụng = Tồn thực tế − Giữ cho đơn (phiếu cấp nháp) − Giữ cho đơn khác.",
        "settle" => "Theo nơi nhận / loại BOM / mã NPL: nhu cầu (định mức × số lượng đã cấp), đã cấp, cấp thêm ngoài định mức (hỏng, mất…), trả/chuyển đi, số dư (dư – thiếu – đủ).",
        "progress" => "Theo loại BOM / chủng loại / size: số lượng đơn, đã cấp, đang nháp, còn lại (chủng loại tính chiếc, \"Cả bộ\" tính bộ) – kiểm soát tổng số lượng cấp không vượt đơn hàng. Lọc một loại BOM để có dòng tổng.",
        "fulfil" => "Mỗi đơn đang mở: đủ / thiếu NPL, mã thiếu kèm số lượng thiếu (để báo khách giao bù), hạn giao, số bộ may được tối đa với NPL đã cấp + tồn khả dụng (cùng công thức màn Số bộ tối đa).",
        "loss" => "Phần cấp thêm ngoài định mức (hỏng, mất…) theo đơn / nơi nhận / mã NPL, so với nhu cầu theo định mức đã cấp, kèm lý do.",
        "max" => "Theo cơ cấu size của đơn: số bộ tối đa = tổng số bộ × min(tồn khả dụng / nhu cầu) của mọi mã NPL. Riêng từng size: số bộ tối đa nếu chỉ sản xuất size đó (các size không cộng với nhau).",
        _ => ""
    };

    protected override Control Build()
    {
        var filters = Ui.Row();
        Control F(string label, Control c) => Ui.Field(label, c);
        DatePickerFilter();
        void DatePickerFilter()
        {
            if (_kind is not ("inout" or "hist" or "fulfil" or "card" or "loss" or "receipt" or "issue" or "supplier")) return;
            var f = Ui.DateBox(_from); f.SelectedDateChanged += (_, _) => { if (f.SelectedDate?.Date != _from?.Date) { _from = f.SelectedDate?.Date; Reload(); } };
            var t = Ui.DateBox(_to); t.SelectedDateChanged += (_, _) => { if (t.SelectedDate?.Date != _to?.Date) { _to = t.SelectedDate?.Date; Reload(); } };
            filters.Children.Add(F("Từ ngày", f)); filters.Children.Add(F("Đến ngày", t));
        }
        if (_kind is "stock" or "inout" or "fulfil" or "hist" or "card" or "loss" or "receipt" or "issue" or "group" or "low" or "over" or "slow" or "supplier")
            filters.Children.Add(F("Khách hàng", Ui.Combo(Opts.Customers(false, "Tất cả"), _cust, 220, v => { _cust = v; _mat = null; Reload(); })));
        if (_kind == "card")
        {
            var mats = Opts.Materials(_cust, false);
            if (_mat is null || mats.All(m => m.Value != _mat)) _mat = mats.FirstOrDefault()?.Value;
            filters.Children.Add(F("Mã NPL", Ui.Combo(mats, _mat, 300, v => { _mat = v; Reload(); })));
        }
        if (_kind is "stock" or "inout" or "hist")
        {
            var mats = Opts.Materials(_cust, false); mats.Insert(0, new Opt<string>("Tất cả NPL", ""));
            filters.Children.Add(F("Mã NPL", Ui.Combo(mats, _mat ?? "", 260, v => { _mat = v == "" ? null : v; Reload(); })));
        }
        if (_kind is "stock" or "inout" or "receipt" or "issue" or "group" or "low" or "over" or "slow")
        {
            var groups = X.Wh.Groups().Select(g => new Opt<string>(g, g)).ToList(); groups.Insert(0, new Opt<string>("Tất cả nhóm", ""));
            filters.Children.Add(F("Nhóm NPL", Ui.Combo(groups, _group ?? "", 180, v => { _group = v == "" ? null : v; Reload(); })));
        }
        if (_kind is "supplier" or "low")
        {
            var sups = X.Wh.Suppliers().Select(x => new Opt<long?>($"{x.Code} – {x.Name}", x.Id)).ToList(); sups.Insert(0, new Opt<long?>("Tất cả nhà cung cấp", null));
            filters.Children.Add(F("Nhà cung cấp", Ui.Combo(sups, _supplier, 240, v => { _supplier = v; Reload(); })));
        }
        if (_kind == "slow")
            filters.Children.Add(F("Không xuất từ (ngày)", Ui.Combo(new[] { 30, 60, 90, 180, 365 }.Select(d => new Opt<int>(d + " ngày", d)).ToList(), _slowDays, 140, v => { _slowDays = v; Reload(); })));
        if (_kind is "demand" or "short" or "cfg" or "hist" or "max" or "settle" or "progress" or "loss")
        {
            var orders = Opts.Orders(openOnly: false);
            if (_kind is "hist" or "loss") orders.Insert(0, new Opt<long?>("Tất cả đơn", null));
            else _order ??= Opts.DefaultOrder(orders);
            filters.Children.Add(F("Đơn hàng", Ui.Combo(orders, _order, 320, v => { _order = v; Opts.WorkingOrder = v; Reload(); })));
        }
        if (_kind == "norm")
        {
            var prods = Opts.Products(false);
            ProductId ??= prods.FirstOrDefault()?.Value;
            filters.Children.Add(F("Mã hàng", Ui.Combo(prods, ProductId, 320, v => { ProductId = v; Reload(); })));
            var d = Ui.DateBox(_asOf); d.SelectedDateChanged += (_, _) => { var v = (d.SelectedDate ?? DateTime.Today).Date; if (v != _asOf.Date) { _asOf = v; Reload(); } };
            filters.Children.Add(F("BOM hiệu lực ngày", d));
        }
        if (_kind is "short" or "fulfil")
        {
            var cb = new CheckBox { Content = _kind == "short" ? "Chỉ mã thiếu" : "Chỉ đơn thiếu", IsChecked = _onlyShort };
            cb.IsCheckedChanged += (_, _) => { _onlyShort = cb.IsChecked == true; Reload(); };
            filters.Children.Add(F(" ", cb));
        }
        if (_kind is "norm" or "demand" or "max")
        {
            var cb = new CheckBox { Content = _kind == "max" ? "Riêng từng size" : "Chi tiết nguồn", IsChecked = _detail };
            cb.IsCheckedChanged += (_, _) => { _detail = cb.IsChecked == true; Reload(); };
            filters.Children.Add(F(" ", cb));
        }

        ReportTable? t = null; string? empty = null;
        var f = new ReportFilter(_from, _to, _cust, null, _order, _mat, _onlyShort, _group, _supplier, _slowDays);
        switch (_kind)
        {
            case "stock": t = X.Reports.CurrentStock(f); break;
            case "inout": t = X.Reports.InOutStock(f); break;
            case "fulfil": t = X.Reports.Fulfillment(f with { OrderId = null }); break;
            case "receipt": t = X.Reports.ReceiptReport(f); break;
            case "issue": t = X.Reports.IssueReport(f with { OrderId = null }); break;
            case "group": t = X.Reports.StockByGroup(f); break;
            case "low": t = X.Reports.LowStock(f); break;
            case "over": t = X.Reports.OverStock(f); break;
            case "slow": t = X.Reports.SlowMoving(f); break;
            case "supplier": t = X.Reports.SupplierReport(f); break;
            case "hist": t = X.Reports.TransactionHistory(f); break;
            case "settle": if (_order is long o5) t = X.Reports.SettlementReport(o5); else empty = "Chưa có đơn hàng."; break;
            case "progress": if (_order is long o6) t = X.Reports.IssueProgress(o6); else empty = "Chưa có đơn hàng."; break;
            case "loss": t = X.Reports.LossReport(f); break;
            case "card": if (_mat is string mc) t = X.Reports.StockCard(mc, _from, _to); else empty = "Chưa có NPL."; break;
            case "demand": if (_order is long o1) t = _detail ? X.Reports.OrderDemandDetail(o1) : X.Reports.OrderDemand(o1); else empty = "Chưa có đơn hàng."; break;
            case "short": if (_order is long o2) t = X.Reports.OrderAvailability(o2, _onlyShort); else empty = "Chưa có đơn hàng."; break;
            case "max":
                if (_order is long o4) { var (mix, bySize, _) = X.Reports.MaxSets(o4); t = _detail ? bySize : mix; } else empty = "Chưa có đơn hàng."; break;
            case "cfg": if (_order is long o3) t = X.Reports.ConfigHistory(o3); else empty = "Chưa có đơn hàng."; break;
            case "norm":
                if (ProductId is long p) { var (sum, det, _) = X.Reports.PerSetNorm(p, _asOf.Date.AddDays(1).AddSeconds(-1)); t = _detail ? det : sum; }
                else empty = "Chưa có mã hàng."; break;
        }
        if (t is null) return Ui.Col(filters, Ui.Banner(empty ?? "Không có dữ liệu.", "warn"));
        // khung thông tin đầu báo cáo: báo cáo theo một đơn → thông tin đơn; lọc khách hàng → khách hàng
        var byOrder = _kind is "settle" or "progress" or "demand" or "short" or "max" or "cfg" || (_kind is "hist" or "loss" && _order is not null);
        t = Ui.Form(t, byOrder ? _order : null, byOrder || _kind is "norm" or "card" ? null : _cust);
        var notes = t.Filters.Where(x => x.StartsWith("CHƯA ĐỦ") || x.StartsWith("Trạng thái") || x.StartsWith("Theo cơ cấu") || x.StartsWith("Kết luận") || x.StartsWith("Chưa giao")).ToList();
        return Ui.Col(filters,
            notes.Count > 0 ? Ui.Banner(string.Join("\n", notes), notes.Any(n => n.Contains("THIẾU") || n.StartsWith("CHƯA")) ? "warn" : "muted") : null,
            Ui.InfoLine(t),
            t.Rows.Count == 0 ? Ui.Hint("Không có dòng nào.") : Ui.Table(t, maxHeight: 600));
    }
}
