using Avalonia.Controls;
using Avalonia.Layout;
using QuanLyNPL.Core;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

public sealed class OrderScreen : Screen
{
    public override string Title => "Đơn hàng";
    public override string Subtitle => Edition.IsLite ? "Chọn mã hàng (khách hàng tự lấy theo mã hàng), nhập số bộ theo size; chủng loại đặt số lượng khác thì bật \"" + VariantQty.Toggle + "\". Số lượng đơn là giới hạn nhập thành phẩm."
        : "Chọn mã hàng (khách hàng tự lấy theo mã hàng), nhập số bộ theo size. Hệ thống tự phân rã theo chủng loại và chụp cấu hình + phiên bản BOM tại ngày lập đơn.";
    long? _prod; bool _openOnly = true; bool _byVariant;
    readonly Dictionary<string, string> _sets = new();
    readonly Dictionary<(string v, string s), string> _pieces = new();
    OrderImport? _imp; string _impFile = "";

    /// <summary>Mở chi tiết một đơn (màn riêng).</summary>
    public static void OpenDetail(long orderId) => App.Main.Open(OrderDetailScreen.ScreenTitle, new OrderDetailScreen(orderId));

    protected override Control Build()
    {
        var prods = Opts.Products();
        _prod ??= prods.FirstOrDefault()?.Value;
        // Danh sách (chọn một đơn → màn Chi tiết đơn hàng riêng), lập đơn mới, nhập hàng loạt
        return Ui.Col(NewOrderCard(prods), ListCard(), ImportCard());   // UX-12 (mục 77): mở màn là thấy chỗ lập đơn, không phải cuộn qua danh sách
    }

    Control NewOrderCard(List<Opt<long?>> prods)
    {
        var prodCb = Ui.Combo(prods, _prod, 340, v => { _prod = v; _sets.Clear(); _pieces.Clear(); Reload(); });
        if (_prod is null) return Ui.Card("Lập đơn hàng", Ui.Row(Ui.Label("Mã hàng", true), prodCb), Ui.Banner("Chưa có mã hàng.", "warn"));
        var p = X.Q.Products().Single(x => x.Id == _prod);
        var no = Ui.Input(140, null, X.Q.NextNo("DH"));
        var date = Ui.DateBox(DateTime.Today); var due = Ui.DateBox();
        var items = X.Cat.ProductSizeItems(p.Id);
        var sizes = items.Select(i => i.Code).ToList();
        // Size đặt mà BOM thiếu dữ liệu → cảnh báo ngay khi gõ số bộ (size không đặt thì không cảnh báo)
        var snapNow = X.Orders.BuildSnapshot(p.Id, DateTime.Today);
        var (warnView, warnUpdate) = Edition.IsLite ? SizeMatrix.BomWarning(_sets, new Dictionary<string, List<string>>(), null, "")
            : SizeMatrix.BomWarning(_sets, OrderService.MissingBySize(snapNow, sizes), OrderService.GlobalBomIssues(snapNow),
            "Khai báo BOM cho size đó trước khi cấp phát (lưu đơn vẫn được, nhưng size này chưa cấp phát được).", OrderService.GapsBySize(snapNow, sizes));
        var vars = X.Q.Variants(p.Id);
        var (vqView, vqRefresh) = VariantQty.Panel(vars, sizes, _sets, _pieces, () => _byVariant, on => _byVariant = on);
        var sizesPanel = SizeMatrix.Build(items, _sets, changed: () => { warnUpdate(); vqRefresh(); });
        return Ui.Sheet("Lập đơn hàng", "Đơn mới", "muted",
            Ui.Row(Ui.Label("Mã hàng", true), prodCb, Ui.Chip("Khách hàng: " + p.CustomerCode, "muted")),
            Ui.Row(Ui.Label("Số đơn", true), no, Ui.Label("Ngày đặt", true), date, Ui.Label("Ngày giao dự kiến"), due),
            Ui.Text(items.All(i => i.IsMatrix) ? "Số bộ theo size (hàng = vóc, cột = chiều cao; ô — là size không có trong lưới):" : "Số bộ theo size:", Ui.Muted), warnView, sizesPanel,
            vars.Count > 1 || _byVariant ? vqView : null,
            Ui.Row(Ui.BtnAsync("Lưu đơn", async () =>
            {
                var lines = VariantQty.Lines(sizes, _sets, _pieces, _byVariant);
                var orderDate = date.SelectedDate ?? DateTime.Today;
                // Kiểm tra BOM TRƯỚC khi lưu: thiếu định mức thì hỏi lại (đơn thiếu dữ liệu sẽ không cấp phát được)
                var snapAt = X.Orders.BuildSnapshot(p.Id, orderDate);
                var preview = OrderService.Calculate(snapAt, lines);
                var notes = OrderService.PieceNotes(snapAt, lines);
                if (!Edition.IsLite && notes.Count > 0 && !await Dialog.Confirm("Số chiếc lệch số bộ", string.Join("\n", notes) + "\n\nVẫn lưu đơn?", "Vẫn lưu đơn")) return;
                if (!Edition.IsLite && lines.Count > 0 && !preview.IsComplete && !await Dialog.Confirm("BOM chưa đủ cho đơn này",
                        "Đơn sẽ ở trạng thái CHƯA ĐỦ DỮ LIỆU và chưa cấp phát được:\n" + string.Join("\n", preview.Issues.Select(i => "  • " + i.Message).Distinct().Take(12)) +
                        (preview.Issues.Count > 12 ? "\n  …" : "") + "\n\nNên khai báo đủ BOM trước. Vẫn lưu đơn?", "Vẫn lưu đơn")) return;
                var id = X.Orders.CreateOrder(p.Id, Ui.Req(no, "số đơn"), orderDate, lines, due.SelectedDate);
                _sets.Clear(); _pieces.Clear(); _byVariant = false;
                OpenDetail(id);
                App.Main.Status("Đã lưu đơn hàng.", "ok");
            }, primary: true)));
    }

    /// <summary>Nhập đơn hàng loạt từ Excel theo lưới size: tải file mẫu (mỗi mã hàng một sheet), đọc file, xem trước, tạo tất cả trong một lần.</summary>
    Control ImportCard()
    {
        var p = _prod is long pid ? X.Q.Products().FirstOrDefault(x => x.Id == pid) : null;
        async Task Tpl(IEnumerable<long> ids, string name)
        {
            var path = await Ui.SaveDoc(Ui.KMauExcel, null, null, name, "xlsx");
            if (path is null) return;
            using (var fs = File.Create(path)) OrderExcel.WriteTemplate(X.C, fs, ids);
            App.Main.Status("Đã lưu file mẫu: " + Path.GetFileName(path), "ok");
        }
        Control? preview = null;
        if (_imp is not null)
        {
            var bomNote = Edition.IsLite ? null : _imp.Orders.ToDictionary(o => o.No, o =>
            {
                var d = OrderService.Calculate(X.Orders.BuildSnapshot(o.ProductId, o.OrderDate), o.Lines);
                return d.IsComplete ? "" : "BOM chưa đủ – chưa cấp phát được";
            });
            var t = new ReportTable($"Đơn đọc từ {_impFile}", Array.Empty<string>(),
                new[] { "Sheet", "Dòng", "Số đơn", "Mã hàng", "Khách hàng", "Ngày đặt", "Ngày giao", "Số size", "Tổng bộ", "Số chiếc riêng theo chủng loại", "Ghi chú" },
                _imp.Orders.Select(o => new object?[] { o.Sheet, o.Row.ToString(), o.No, o.ProductCode, o.CustomerCode, o.OrderDate, o.DueDate, o.Lines.Count.ToString(), o.TotalSets,
                    o.CustomPieces ? "Có" : "", bomNote?.GetValueOrDefault(o.No) ?? "" }).ToList());
            preview = Ui.Col(
                _imp.Errors.Count > 0 ? Ui.Banner($"File có {_imp.Errors.Count} lỗi – chưa tạo đơn nào. Sửa file rồi chọn lại:\n" + string.Join("\n", _imp.Errors.Take(25)) + (_imp.Errors.Count > 25 ? $"\n… và {_imp.Errors.Count - 25} lỗi khác" : ""), "bad")
                    : Ui.Banner($"Đọc được {_imp.Orders.Count} đơn, tổng {Ui.N(_imp.Orders.Sum(o => o.TotalSets))} bộ. Kiểm tra rồi bấm Tạo đơn.", "ok"),
                _imp.Orders.Count == 0 ? null : Ui.Table(t, maxHeight: 360),
                Ui.Row(_imp.Ok ? Ui.Btn($"Tạo {_imp.Orders.Count} đơn", () => Ui.Try(() =>
                    {
                        var ids = OrderExcel.Create(X.C, X.Orders, _imp);
                        App.Main.Status($"Đã tạo {ids.Count} đơn từ {_impFile}.", "ok");
                        _imp = null; Reload();
                    }), primary: true) : null,
                    Ui.Btn("Bỏ file này", () => { _imp = null; Reload(); })));
        }
        return Ui.Card("Nhập đơn hàng loạt từ Excel",
            Ui.Hint("Tải file mẫu: mỗi mã hàng một sheet. Mỗi size của đơn một dòng (Số đơn | Ngày đặt | Ngày giao | Size | Số bộ) – chỉ ghi size có trong đơn, ô Size chọn từ danh sách. Cột chủng loại (chiếc) để trống = số bộ × SL/bộ, chỉ ghi khi đặt số chiếc riêng. File kiểu cũ (size dàn ngang) vẫn đọc được. Có lỗi thì không tạo đơn nào."),
            Ui.Row(
                p is null ? null : Ui.BtnAsync($"Tải file mẫu ({p.Code})", () => Tpl(new[] { p.Id }, $"Mau don hang {p.Code}")),
                p is null ? null : Ui.BtnAsync($"Tải file mẫu (mọi mã hàng của {p.CustomerCode})", () => Tpl(X.Q.Products(p.CustomerId).Where(x => x.Active).Select(x => x.Id), $"Mau don hang {p.CustomerCode}")),
                Ui.BtnAsync("Chọn file Excel…", async () =>
                {
                    var path = await Ui.OpenPath("Chọn file đơn hàng", "xlsx", "Bảng tính Excel");
                    if (path is null) return;
                    await using (var fs = ExcelFile.OpenRead(path)) _imp = OrderExcel.Read(X.C, fs);
                    _impFile = Path.GetFileName(path); Reload();
                }, primary: _imp is null)),
            preview);
    }

    Control ListCard()
    {
        var cb = new CheckBox { Content = "Chỉ đơn đang mở", IsChecked = _openOnly };
        cb.IsCheckedChanged += (_, _) => { _openOnly = cb.IsChecked == true; Reload(); };
        return Ui.Card("Danh sách đơn hàng", cb,
            Ui.SearchList("orders", X.Q.Orders(status: _openOnly ? "OPEN" : null), new (string, Func<OrderRow, string>, bool)[]
            {
                ("Số đơn", o => o.No, false), ("Khách hàng", o => o.CustomerCode, false), ("Mã hàng", o => o.ProductCode, false), ("Ngày đặt", o => Ui.D(o.OrderDate), false),
                ("Ngày giao", o => o.DueDate is DateTime d ? Ui.D(d) : "", false), ("Tổng số bộ", o => Ui.N(o.TotalSets), true), ("Trạng thái", o => o.Status == "OPEN" ? "Đang mở" : "Đã đóng", false)
            }, o => { if (o is not null) OpenDetail(o.Id); }, 300),
            Ui.Hint("Bấm một đơn để xem chi tiết (hạn giao, số lượng theo size / chủng loại, các chặng, giao hàng) và điều chỉnh."));
    }

}
