using Avalonia;
using Avalonia.Media;
using Avalonia.Controls;
using Avalonia.Layout;
using QuanLyNPL.Core;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

internal static class DocText
{
    public static string Type(DocRow d) => d.ReversalOf is not null ? "Hủy phiếu" : d.Kind == TransferService.Kind ? (d.Type == "OUT" ? "Chuyển sang KH khác" : "Nhận từ KH khác") : d.Type switch
    {
        "IN" => d.SubKind == StockService.OpeningKind ? "Tồn đầu kỳ" : "Nhập", "OUT" when StockService.OtherOutKinds.Any(k => k.Code == d.SubKind) => "Xuất khác – " + StockService.OtherOutLabel(d.SubKind), "OUT" => d.RefDocId is not null ? (d.SubKind == "BU_HAO_HUT" ? "Cấp thêm ngoài ĐM" : "Bù thiếu") : d.Scope is not null ? "Cấp phát" : "Xuất", "RETURN" => d.Note?.StartsWith("Thu hồi việc") == true ? "Thu hồi việc" : "Trả",
        "ADJUST_UP" => "Điều chỉnh tăng", "ADJUST_DOWN" => "Điều chỉnh giảm", _ => d.Type
    };
    public static string Status(string s) => s == "DRAFT" ? "Nháp" : "Đã xác nhận";
    public static string Status(DocRow d) => d.CancelledBy is not null ? "Đã hủy" : Status(d.Status);

    /// <summary>Hủy phiếu ĐÃ XÁC NHẬN bằng phiếu đảo – cần lý do + PIN quản lý.</summary>
    public static Control? ReverseButton(DocRow d, Action reload) =>
        d.Status != "CONFIRMED" || d.CancelledBy is not null || d.ReversalOf is not null || d.Kind == TransferService.Kind ? null :
        Ui.BtnAsync("Hủy phiếu đã xác nhận…", async () =>
        {
            var reason = await Dialog.ReasonAndPin("Hủy phiếu " + d.DocNo,
                $"Hệ thống lập phiếu đảo để hoàn lại tồn kho, sổ cân đối và số lượng đã cấp của phiếu {d.DocNo}. Phiếu gốc được giữ lại, ghi \"Đã hủy\".");
            if (reason is null) return;
            App.X.Stock.Reverse(d.Id, reason, App.X.Q.NextNo("HUY"));
            App.Main.Status($"Đã hủy phiếu {d.DocNo}.", "ok"); reload();
        }, danger: true);
    public static string Scope(string? s) => IssueScopes.Label(s);

    public static List<Opt<long?>> PlaceOpts(bool fromSide) =>
        new[] { new Opt<long?>("(chưa chọn)", null) }.Concat(App.X.Q.Places(fromSide, activeOnly: true).Select(p => new Opt<long?>($"{p.Code} – {p.Name}", p.Id))).ToList();

    /// <summary>Nơi xuất / nơi nhận (sửa được khi phiếu còn nháp) + in phiếu PDF.</summary>
    public static Control PlacesAndPrint(DocRow d, Action reload)
    {
        if (d.Status != "DRAFT" || d.Kind == TransferService.Kind)
            return Ui.Row(Ui.Text($"Nơi xuất: {(d.FromPlace.Length > 0 ? d.FromPlace : "—")}   ·   Nơi nhận: {(d.ToPlace.Length > 0 ? d.ToPlace : "—")}", Ui.Muted), PrintButton(d.Id), ReverseButton(d, reload), HardDeleteButton(d, reload));
        var from = Ui.Combo(PlaceOpts(true), d.FromPlaceId, 240);
        var to = Ui.Combo(PlaceOpts(false), d.ToPlaceId, 240);
        return Ui.Row(Ui.Label("Nơi xuất"), from, Ui.Label("Nơi nhận"), to,
            Ui.NoShortcut(Ui.Btn("Lưu nơi xuất/nhận", () => Ui.Try(() => { App.X.Places.SetDocPlaces(d.Id, Ui.Sel<long?>(from), Ui.Sel<long?>(to)); reload(); }, "Đã lưu nơi xuất / nơi nhận."))),
            PrintButton(d.Id));
    }

    /// <summary>Xóa hẳn phiếu đã xác nhận không thuộc luồng đơn (nhập, điều chỉnh, chuyển NPL): lý do + PIN, sao lưu trước, tồn hoàn lại.</summary>
    public static Control? HardDeleteButton(DocRow d, Action reload) =>
        d.Status != "CONFIRMED" || (d.OrderId is not null && d.Type is "OUT" or "RETURN") ? null :
        Ui.BtnAsync("Xóa hẳn phiếu…", async () =>
        {
            if (!await Dialog.GuardedDelete("Xóa hẳn phiếu " + d.DocNo,
                    $"Xóa hẳn phiếu {d.DocNo} đã xác nhận: tồn kho hoàn lại như chưa có phiếu{(d.Kind == TransferService.Kind ? " (xóa cả cặp phiếu chuyển NPL giữa khách hàng)" : "")}. Chỉ dùng cho phiếu nhập nhầm / dữ liệu chạy thử.",
                    r => App.X.Delete.DeleteDoc(d.Id, r))) return;
            App.Main.Status($"Đã xóa hẳn phiếu {d.DocNo}.", "ok"); reload();
        }, danger: true);

    public static Button PrintButton(long docId) => Ui.BtnAsync("In phiếu (PDF)", () => Print(docId));

    /// <summary>In phiếu kho NPL ra PDF (tự lưu vào thư mục tài liệu, mở để in).</summary>
    public static async Task Print(long docId)
    {
        var d = App.X.Q.Docs().First(x => x.Id == docId);
        var kind = d.Type switch { "IN" => Ui.KPhieuNhapNpl, "OUT" => Ui.KPhieuXuatNpl, _ => Ui.KPhieuTraNpl };
        var path = await Ui.SaveDoc(kind, d.OrderId, d.CustomerCode, $"{d.DocNo} {VoucherPdf.Title(d)}", "pdf");
        using (var fs = File.Create(path)) VoucherPdf.Generate(App.X.C, docId, fs);
        App.Main.StatusFile("Đã lưu phiếu: " + path, path);
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); } catch { /* không có trình xem PDF thì bỏ qua */ }
    }

    public static Control Lines(long docId)
    {
        var order = App.X.Issue.MaterialOrder(docId);   // phiếu cấp: theo thứ tự BOM; phiếu khác: theo mã
        var lines = App.X.Q.DocLines(docId).OrderBy(l => order.IndexOf(l.Material) is var i && i >= 0 ? i : int.MaxValue).ThenBy(l => l.Material, StringComparer.Ordinal).ToList();
        var cols = new List<(string, Func<DocLineRow, string>, bool)>
        {
            ("Mã NPL", l => l.Material, false), ("Tên", l => l.MaterialName, false), ("ĐVT", l => l.Unit, false),
            ("Đề xuất", l => l.Suggested is decimal s ? Ui.N(s) : "", true), ("Số lượng", l => l.Entered ? Ui.N(l.Qty) : "(chưa nhập)", true)
        };
        if (lines.Any(l => l.EntryUnit is not null)) cols.Add(("Nhập theo / quy đổi", l => l.EntryText, false));
        var subs = App.X.Q.Substitutes(docId);
        var list = Ui.List(lines, cols.ToArray(), maxHeight: 300);
        return subs.Count == 0 ? list : Ui.Col(list, Ui.Text("Cấp NPL thay thế: " + string.Join(" · ", subs.Select(x => x.Text)), Ui.Muted));
    }

    /// <summary>Cột danh sách phiếu trong một đơn (bỏ cột khách hàng / đơn trùng lặp).</summary>
    public static (string, Func<DocRow, string>, bool)[] OrderCols => new (string, Func<DocRow, string>, bool)[]
    {
        ("Số phiếu", d => d.DocNo, false), ("Loại", Type, false), ("Nơi nhận cấp", d => d.IssuePlace, false), ("Loại BOM", d => Scope(d.Scope), false),
        ("Trạng thái", d => Status(d), false), ("Đã in (lần)", d => PrintLog.Count(App.X.C, "NPL", d.Id) is int k && k > 0 ? k.ToString() : "", true), ("Tạo lúc", d => Ui.DT(d.CreatedAt), false), ("Xác nhận lúc", d => d.ConfirmedAt is DateTime t ? Ui.DT(t) : "", false), ("Ghi chú", d => d.Note ?? "", false)
    };

    /// <summary>Cột danh sách phiếu nhập (không có cột cấp phát).</summary>
    public static (string, Func<DocRow, string>, bool)[] InCols => new (string, Func<DocRow, string>, bool)[]
    {
        ("Số phiếu", d => d.DocNo, false), ("Ngày CT", d => Ui.D(d.Date), false), ("Loại", Type, false), ("Khách hàng", d => d.CustomerCode, false), ("Đơn", d => d.OrderNo, false), ("Số hóa đơn", d => d.InvoiceNo ?? "", false),
        ("Nơi xuất (bên giao)", d => d.FromPlace, false), ("Nơi nhận", d => d.ToPlace, false), ("Trạng thái", d => Status(d), false), ("Đã in (lần)", d => PrintLog.Count(App.X.C, "NPL", d.Id) is int k && k > 0 ? k.ToString() : "", true),
        ("Tạo lúc", d => Ui.DT(d.CreatedAt), false), ("Xác nhận lúc", d => d.ConfirmedAt is DateTime t ? Ui.DT(t) : "", false), ("Ghi chú", d => d.Note ?? "", false)
    };
}

public sealed class ReceiptScreen : Screen
{
    public override string Title => "Phiếu nhập kho";
    public override string Subtitle => "Chọn khách hàng giao NPL → danh sách NPL của khách hàng hiện sẵn → gõ số lượng thực nhận ở dòng có hàng (dòng để trống = 0, không vào phiếu) → Xác nhận nhập.";

    /// <summary>Lý do nhập (lưu vào ghi chú phiếu). "Tồn đầu kỳ" tạo phiếu khởi tạo số liệu; "Khác" cho gõ lý do.</summary>
    public static readonly string[] Reasons = { "Khách hàng giao NPL", "Khách hàng giao bổ sung", OpeningReason, OtherReason };
    const string OpeningReason = "Tồn đầu kỳ (khởi tạo số liệu)", OtherReason = "Khác (ghi rõ)";

    DocRow? _sel; long? _cust; string _no = "", _reason = Reasons[0], _other = "", _filter = "", _invoice = ""; DateTime? _date; long? _order;
    long? _toPlace = App.X.Places.DefaultInTo, _fromPlace;
    readonly List<LineState> _lines = new();
    bool Opening => _reason == OpeningReason;

    public ReceiptScreen(long? docId = null, long? shortForOrder = null)
    {
        if (docId is long d && X.Q.Docs("IN").FirstOrDefault(x => x.Id == d) is { } doc) Load(doc);
        if (shortForOrder is long o) { _cust = X.Q.Orders().FirstOrDefault(x => x.Id == o)?.CustomerId; FillCustomer(); LoadShortage(o); _order = o; }
    }

    void Load(DocRow d)
    {
        _sel = d;
        if (d is not { Status: "DRAFT", Kind: null }) return;
        _lines.Clear();
        _lines.AddRange(X.Q.DocLines(d.Id).Select(l => l.EntryUnit is not null
            ? new LineState { Mat = l.Material, Qty = Ui.N(l.EntryQty ?? 0), Unit = l.EntryUnit, Factor = Ui.N(l.EntryFactor ?? 0) }
            : new LineState { Mat = l.Material, Qty = Ui.N(l.Qty) }));
        _no = d.DocNo; _cust = X.Q.Customers().FirstOrDefault(c => c.Code == d.CustomerCode)?.Id ?? _cust;
        _date = d.DocDate; _toPlace = d.ToPlaceId ?? X.Places.DefaultInTo; _fromPlace = d.FromPlaceId; _invoice = d.InvoiceNo ?? ""; _order = d.OrderId;
        var note = d.Note ?? "";
        if (d.SubKind == StockService.OpeningKind) _reason = OpeningReason;
        else if (Reasons.Contains(note) && note != OtherReason) _reason = note;
        else if (note.Length == 0) _reason = Reasons[0];
        else { _reason = OtherReason; _other = note; }
        FillCustomer(keep: true);
    }

    /// <summary>
    /// Điền sẵn toàn bộ NPL đang dùng của khách hàng (số lượng để trống = 0). Thủ kho chỉ nhập số lượng thực nhận;
    /// dòng trống / 0 không đưa vào phiếu. keep = giữ các dòng đã có (phiếu nháp, số đã nhập).
    /// </summary>
    void FillCustomer(bool keep = false)
    {
        if (_cust is null) return;
        if (!keep) _lines.Clear();
        _lines.RemoveAll(l => string.IsNullOrEmpty(l.Mat));
        var have = _lines.Select(l => l.Mat).ToHashSet();
        _lines.AddRange(X.Q.Materials(_cust, true).Where(m => m.CustomerId == _cust && !have.Contains(m.Code)).Select(m => new LineState { Mat = m.Code }));
        _lines.Sort((a, b) => string.CompareOrdinal(a.Mat, b.Mat));
    }

    /// <summary>Đơn đang mở của khách hàng; "(nhập chung)" = không ghi đơn. Đơn của phiếu nháp đã đóng thì vẫn hiện để không mất.</summary>
    Control OrderBox()
    {
        var opts = X.Q.Orders(_cust).Where(o => o.Status == "OPEN" || o.Id == _order).Select(o => new Opt<long?>($"{o.No} · {o.ProductCode}", o.Id)).ToList();
        opts.Insert(0, new Opt<long?>("(nhập chung – không ghi đơn)", null));
        var cb = Ui.Combo(opts, _order, 300, v => _order = v); cb.Classes.Add("rc-order");
        return cb;
    }

    static bool HasQty(LineState l)
    {
        if (string.IsNullOrEmpty(l.Mat) || string.IsNullOrWhiteSpace(l.Qty)) return false;
        try { return Ui.Dec(l.Qty, "số lượng") != 0; } catch (BusinessException) { return true; }   // số sai → để Save báo lỗi
    }

    /// <summary>Nạp phần đang thiếu của đơn (nhu cầu còn lại − tồn khả dụng) – mở từ cảnh báo "Đơn đang thiếu NPL".</summary>
    void LoadShortage(long orderId)
    {
        var shortage = X.Stock.CheckOrder(orderId, X.Orders).Lines.Where(l => l.Shortage > 0).ToList();
        foreach (var l in shortage)
        {
            var ex = _lines.FirstOrDefault(x => x.Mat == l.MaterialCode);
            if (ex is null) _lines.Add(ex = new LineState { Mat = l.MaterialCode });
            ex.Qty = Ui.N(Math.Ceiling(l.Shortage * 100) / 100); ex.Unit = null; ex.Factor = "";
        }
        var o = X.Q.Orders().First(x => x.Id == orderId);
        App.Main?.Status(shortage.Count == 0 ? $"Đơn {o.No} không thiếu NPL." : $"Đã điền {shortage.Count} mã đang thiếu của đơn {o.No}. Sửa theo số thực nhận.", shortage.Count == 0 ? "ok" : "warn");
    }

    protected override Control Build()
    {
        var docs = X.Q.Docs("IN");
        if (_sel is not null) _sel = docs.FirstOrDefault(d => d.Id == _sel.Id);
        var editingDraft = _sel is { Status: "DRAFT", Kind: null };
        if (X.Places.EnsureWarehouse()) _toPlace ??= X.Places.DefaultInTo;   // máy trống: tự có KHO – Kho NPL (mục 76 UX-04)
        if (_no.Length == 0) _no = X.Q.NextNo("NK");
        var custs = Opts.Customers();
        if (_cust is null) { _cust = custs.FirstOrDefault()?.Value; FillCustomer(); }
        else if (_lines.Count == 0) FillCustomer();
        var custCb = Ui.Combo(custs, _cust, 300, v => { _cust = v; _order = null; FillCustomer(); Reload(); });
        custCb.IsEnabled = !editingDraft;

        // Bên nhận: kho mặc định (Hệ thống › Nơi xuất / Nơi nhận). Một kho → chỉ hiển thị, không phải chọn.
        var kho = X.Q.Places(forFrom: false).FirstOrDefault(p => p.Id == _toPlace);
        Control receiver = kho is not null ? Ui.Text($"{kho.Code} – {kho.Name}", Ui.Ink, true)
            : Ui.Row(Ui.Text("Kho (chưa đặt kho mặc định)", Ui.Muted), Ui.Btn("Đặt kho mặc định…", () => App.Main.Go("Nơi xuất / Nơi nhận")));
        receiver.VerticalAlignment = VerticalAlignment.Center;

        var reasonCb = Ui.Combo(Reasons.Select(r => new Opt<string>(r, r)), _reason, 300, v => { _reason = v; Reload(); });
        reasonCb.IsEnabled = !editingDraft || !Opening;
        var other = Ui.Input(300, "Ghi lý do nhập", _other); other.TextChanged += (_, _) => _other = other.Text ?? "";
        var no = Ui.Input(130, null, _no); no.TextChanged += (_, _) => _no = no.Text ?? ""; no.IsEnabled = !editingDraft;
        var date = Ui.DateBox(_date ?? DateTime.Today); date.SelectedDateChanged += (_, _) => _date = date.SelectedDate;
        ToolTip.SetTip(date, $"Ngày chứng từ. Lùi ngày tối đa {StockService.MaxBackDays} ngày (chứng từ về muộn); lùi ngày được ghi nhật ký.");

        var mats = X.Q.Materials(_cust).ToDictionary(m => m.Code);
        var counter = Ui.Text("", Ui.Muted, true);
        void Count() => counter.Text = $"{_lines.Count(HasQty)} / {_lines.Count} dòng có số lượng";
        Count();

        var actions = Ui.ActionBar(counter,
                Ui.BtnAsync("Xác nhận nhập", async () =>
                {
                    var id = Save();
                    var lines = X.Q.DocLines(id);
                    if (!await Dialog.Confirm("Xác nhận nhập kho", $"Xác nhận phiếu {X.Q.Docs("IN").First(d => d.Id == id).DocNo}?\n" +
                        string.Join("\n", lines.Select(l => $"  {l.Material}: +{Ui.N(l.Qty)} {l.Unit}" + (l.EntryUnit is null ? "" : $" ({l.EntryText})"))) + "\n\nSau khi xác nhận, phiếu không sửa được.", "Xác nhận")) { Reload(); return; }
                    X.Stock.Confirm(id);
                    var no = X.Q.Docs("IN").First(d => d.Id == id).DocNo;
                    New(); Reload(); App.Main.StatusAction($"Đã xác nhận nhập kho phiếu {no}.", ("In phiếu vừa nhập", () => DocText.Print(id)));
                }, primary: true),
                Ui.Btn("Lưu nháp", () => Ui.Try(() => { Save(); Reload(); }, "Đã lưu phiếu nháp.")),
                editingDraft ? DocText.PrintButton(_sel!.Id) : null,
                editingDraft ? Ui.BtnAsync("Hủy phiếu nháp", async () =>
                {
                    if (!await Dialog.Confirm("Hủy phiếu nháp", $"Hủy phiếu nháp {_sel!.DocNo}?", "Hủy phiếu", danger: true)) return;
                    X.Stock.DeleteDraft(_sel.Id, "Hủy phiếu nhập nháp"); New(); Reload();
                }, danger: true) : null,
                editingDraft ? Ui.Btn("Phiếu mới", () => { New(); Reload(); }) : null);
        var form = Ui.Form(editingDraft ? $"Phiếu nháp {_sel!.DocNo}" : $"Phiếu nhập mới · {_no}", editingDraft ? "Nháp – chưa ghi sổ" : "Đang lập", editingDraft ? "warn" : "muted", actions,
            Ui.Section("Thông tin phiếu",
                Ui.Row(Ui.Label("Bên giao (khách hàng)", true), custCb, Ui.Label("Bên nhận"), receiver),
                Ui.Row(Ui.Label("Lý do nhập", true), reasonCb, _reason == OtherReason ? other : null, Ui.Label("Số phiếu"), no, Ui.Label("Ngày"), date),
                Opening ? null : Ui.Row(Ui.Label("Nhập cho đơn"), OrderBox(), Ui.Hint("Không bắt buộc. Ghi số đơn để lập bảng NPL cho khách theo đơn; tồn kho vẫn dùng chung.")),
                Opening ? null : Ui.Row(Ui.Label("Số hóa đơn (của khách hàng)"), InvoiceBox(), Ui.Hint("Không có hóa đơn thì để trống. In trên phiếu nhập, tra cứu nhanh tìm được."))),
            Opening ? Ui.Banner("Tồn đầu kỳ: dùng MỘT LẦN khi bắt đầu dùng phần mềm, cho NPL chưa có giao dịch. Báo cáo Nhập – xuất – tồn tính vào cột Tồn đầu kỳ, không tính là Nhập.", "info") : null,
            Ui.Section("Danh sách NPL nhập kho", Lines(mats, Count)));

        return Ui.Col(form,
            Ui.Card("Danh sách phiếu nhập (chọn để xem / sửa phiếu nháp)",
                Ui.SearchList("receipts", docs, DocText.InCols, d =>
                {
                    if (d is null || d.Id == _sel?.Id) return;
                    Load(d); Reload();
                }, 300, d => d.Id == _sel?.Id)),
            _sel is { } s && !(s is { Status: "DRAFT", Kind: null }) ? Ui.Card($"Chi tiết {s.DocNo} ({DocText.Type(s)} – {DocText.Status(s.Status)})", DocText.PlacesAndPrint(s, Reload), DocText.Lines(s.Id)) : null);
    }

    /// <summary>
    /// Danh sách NPL của khách hàng: Mã NPL | Tên | ĐVT | Số lượng nhập. Chỉ gõ số lượng; dán cột số từ Excel vào ô đầu được.
    /// NPL có khai báo đơn vị phụ (vd. vải nhập theo kg) thì cột ĐVT cho chọn đơn vị + hệ số quy ra đơn vị tồn.
    /// </summary>
    Control Lines(Dictionary<string, MaterialRow> mats, Action count)
    {
        var anyAlt = _lines.Any(l => l.Mat is not null && mats.GetValueOrDefault(l.Mat)?.AltUnit is not null);
        // UX-11 (mục 77): mỗi dòng thấy các đơn mở còn cần bao nhiêu và sau phiếu này thừa (+) / thiếu (−) – không phải sang Kiểm tra đáp ứng
        var nb = X.Reports.OpenNeedBalance();
        var colNeed = anyAlt ? 5 : 4;
        Grid NewGrid()
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions() };
            g.ColumnDefinitions.Add(new ColumnDefinition(150, GridUnitType.Pixel));
            g.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star) { MinWidth = 200 });
            g.ColumnDefinitions.Add(new ColumnDefinition(anyAlt ? 100 : 80, GridUnitType.Pixel));
            g.ColumnDefinitions.Add(new ColumnDefinition(140, GridUnitType.Pixel));
            if (anyAlt) g.ColumnDefinitions.Add(new ColumnDefinition(220, GridUnitType.Pixel));
            g.ColumnDefinitions.Add(new ColumnDefinition(230, GridUnitType.Pixel));
            return g;
        }
        void Put(Grid g, Control c, int col) { c.Margin = new Thickness(0, 0, 10, 0); c.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(c, col); g.Children.Add(c); }
        TextBlock Head(string t, bool right = false) => new() { Text = t, Foreground = Ui.Muted, FontSize = 12, FontWeight = FontWeight.SemiBold, HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left };

        var head = NewGrid();
        Put(head, Head("Mã NPL"), 0); Put(head, Head("Tên NPL"), 1); Put(head, Head("ĐVT"), 2); Put(head, Head("Số lượng nhập", true), 3);
        if (anyAlt) Put(head, Head("Quy ra đơn vị tồn"), 4);
        Put(head, Head("Đơn mở còn cần → sau phiếu"), colNeed);
        var rows = new StackPanel { Spacing = 2 };
        var rowOf = new List<(LineState l, Control row)>();
        var opts = mats.Values.Select(m => new Opt<string>($"{m.Code} – {m.Name}", m.Code)).ToList();
        foreach (var l in _lines)
        {
            var m = l.Mat is null ? null : mats.GetValueOrDefault(l.Mat);
            var g = NewGrid();
            Put(g, Ui.Text(l.Mat ?? "", Ui.Ink, true), 0);
            Put(g, new TextBlock { Text = m?.Name ?? "", Foreground = Ui.Ink, TextTrimming = TextTrimming.CharacterEllipsis }, 1);
            var q = Ui.Input(130, "0", l.Qty); q.HorizontalContentAlignment = HorizontalAlignment.Right; q.Classes.Add("rc-qty"); q.Tag = l.Mat;
            TextBlock? conv = null; TextBox? f = null;
            void Conv()
            {
                if (conv is null) return;
                if (m?.AltUnit is null || l.Unit is null) { conv.Text = ""; return; }
                try { conv.Text = $"= {Ui.N(Math.Round(Ui.Dec(l.Qty, "số lượng") * Ui.Dec(l.Factor, "hệ số"), 2, MidpointRounding.AwayFromZero))} {m.Unit}"; }
                catch (BusinessException) { conv.Text = "(nhập số lượng, hệ số)"; }
            }
            if (m?.AltUnit is not null)
            {
                var u = Ui.Combo(new[] { new Opt<string?>(m.Unit, null), new Opt<string?>(m.AltUnit, m.AltUnit) }, l.Unit, 90, v =>
                {
                    l.Unit = v; if (f is not null) f.IsVisible = v is not null;
                    if (v is not null && string.IsNullOrWhiteSpace(l.Factor) && m.AltFactor is decimal d0) { l.Factor = Ui.N(d0); if (f is not null) f.Text = l.Factor; }
                    Conv();
                });
                u.Classes.Add("rc-unit"); u.Tag = l.Mat; Put(g, u, 2);
                f = Ui.Input(80, "hệ số", l.Factor); f.HorizontalContentAlignment = HorizontalAlignment.Right; f.Classes.Add("rc-factor"); f.Tag = l.Mat; f.IsVisible = l.Unit is not null;
                f.TextChanged += (_, _) => { l.Factor = f.Text ?? ""; Conv(); };
                conv = Ui.Text("", Ui.Muted);
                Put(g, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { f, conv } }, 4);
            }
            else Put(g, Ui.Text(m?.Unit ?? "", Ui.Muted), 2);
            Put(g, q, 3);
            var needTb = new TextBlock { FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
            void Need()
            {
                if (l.Mat is null || !nb.TryGetValue(l.Mat, out var x) || x.Need == 0 && x.Balance is null) { needTb.Text = ""; return; }
                if (x.Balance is not decimal bal) { needTb.Text = $"cần {Ui.N(x.Need)} · chưa đủ dữ liệu BOM"; needTb.Foreground = Ui.Muted; return; }
                decimal add = 0;
                try { if (!string.IsNullOrWhiteSpace(l.Qty)) add = Ui.Dec(l.Qty, "số lượng") * (l.Unit is not null && !string.IsNullOrWhiteSpace(l.Factor) ? Ui.Dec(l.Factor, "hệ số") : 1m); } catch (BusinessException) { }
                var after = bal + add;
                needTb.Text = x.Need == 0 ? (after > 0 ? $"không đơn nào cần · sau phiếu tồn {Ui.N(after)}" : "") : $"cần {Ui.N(x.Need)} · sau phiếu {(after >= 0 ? "+" : "")}{Ui.N(after)}";
                needTb.Foreground = after < 0 ? Ui.Bad : Ui.Muted;
            }
            Need(); Put(g, needTb, colNeed);
            q.TextChanged += (_, _) => { l.Qty = q.Text ?? ""; Conv(); count(); Need(); };
            Paste.Hook(q, text =>
            {   // dán cột số / bảng "mã | số" từ Excel
                var (n, unknown) = LinesEditor.ApplyPaste(_lines, l, text, opts);
                Reload();
                App.Main?.Status($"Đã dán {n} dòng từ Excel." + (unknown.Count > 0 ? $" Không thấy NPL: {string.Join(", ", unknown.Take(8))}" : ""), unknown.Count > 0 ? "warn" : "ok");
                return true;
            });
            Conv();
            var row = new Border { Child = g, Padding = new Thickness(0, 2), BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 0, 0, 1) };
            rows.Children.Add(row); rowOf.Add((l, row));
        }
        void ApplyFilter()
        {
            foreach (var (l, row) in rowOf)
                row.IsVisible = _filter.Length == 0 || (l.Mat ?? "").Contains(_filter, StringComparison.CurrentCultureIgnoreCase)
                    || (l.Mat is not null && (mats.GetValueOrDefault(l.Mat)?.Name ?? "").Contains(_filter, StringComparison.CurrentCultureIgnoreCase));
        }
        ApplyFilter();
        var filter = Ui.Input(240, "Lọc NPL theo mã / tên", _filter);
        filter.TextChanged += (_, _) => { _filter = (filter.Text ?? "").Trim(); ApplyFilter(); };
        var excel = Ui.BtnAsync("Nhập số lượng từ Excel…", async () =>
        {
            var path = await Ui.OpenPath("Chọn file phiếu nhập", "xlsx", "Bảng tính Excel");
            if (path is null) return;
            List<ReceiptExcelLine> xs;
            await using (var fs = ExcelFile.OpenRead(path)) xs = ReceiptExcel.Read(fs);
            ImportRows(xs, mats); Reload();
        });
        var tpl = Ui.BtnAsync("Tải mẫu Excel", async () =>
        {
            var path = await Ui.SaveDoc(Ui.KMauExcel, null, null, "Mau phieu nhap", "xlsx");
            if (path is null) return;
            using (var fs = File.Create(path)) ReceiptExcel.WriteTemplate(mats.Values.Where(x => x.Active), fs);
            App.Main.Status("Đã lưu mẫu: " + path, "ok");
        });
        return Ui.Col(
            Ui.Row(_lines.Count > 8 ? filter : null, excel, tpl,
                nb.Values.Any(x => x.Balance < 0) ? Ui.Btn("Điền phần các đơn mở đang thiếu", () =>
                {   // UX-11: số nhập = phần thiếu so với các đơn đang mở (dòng không thiếu để trống)
                    var n = 0;
                    foreach (var l in _lines.Where(l => l.Mat is not null))
                        if (nb.TryGetValue(l.Mat!, out var x) && x.Balance is decimal b && b < 0) { l.Qty = Ui.N(-b); l.Unit = null; n++; }
                    Reload(); App.Main.Status(n > 0 ? $"Đã điền {n} dòng = phần các đơn mở đang thiếu – sửa theo số khách giao thật." : "Không có NPL nào đang thiếu.", n > 0 ? "ok" : "muted");
                }) : null),
            _lines.Count == 0 ? Ui.Hint("Khách hàng chưa có NPL. Khai báo / nhập config NPL trước.") : null,
            head, rows);
    }

    void ImportRows(List<ReceiptExcelLine> rows, Dictionary<string, MaterialRow> mats)
    {
        if (_cust is long ck) rows = rows.Select(r => r with { Material = X.Cat.ResolveCode(ck, r.Material) }).ToList();   // mã chưa có tiền tố KH
        var errs = rows.Where(r => !mats.ContainsKey(r.Material)).Select(r => $"{r.Material}: không phải NPL của khách hàng đang chọn.").ToList();
        errs.AddRange(rows.Where(r => mats.TryGetValue(r.Material, out var m) && r.Unit is not null && !string.Equals(r.Unit, m.Unit, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(r.Unit, m.AltUnit, StringComparison.OrdinalIgnoreCase)).Select(r => $"{r.Material}: đơn vị {r.Unit} chưa khai báo quy đổi."));
        if (errs.Count > 0) throw new BusinessException(string.Join("\n", errs));
        foreach (var r in rows)
        {
            var m = mats[r.Material];
            var alt = r.Unit is not null && string.Equals(r.Unit, m.AltUnit, StringComparison.OrdinalIgnoreCase);
            var line = _lines.FirstOrDefault(l => l.Mat == r.Material);
            if (line is null) _lines.Add(line = new LineState { Mat = r.Material });
            line.Qty = Ui.N(r.Qty); line.Unit = alt ? m.AltUnit : null; line.Factor = alt ? Ui.N(r.Factor ?? m.AltFactor ?? 0) : "";
        }
        App.Main.Status($"Đã nạp {rows.Count} dòng từ Excel – kiểm tra rồi Xác nhận nhập.", "ok");
    }

    long Save()
    {
        var reason = _reason == OtherReason ? _other.Trim() : _reason;
        if (reason.Length == 0) throw new BusinessException("Ghi lý do nhập.");
        var rows = LinesEditor.ReadUnits(_lines.Where(HasQty));
        if (rows.Count == 0) throw new BusinessException("Chưa nhập số lượng ở dòng NPL nào.");
        var lines = rows.Select(r => (r.mat, r.unit is null ? r.qty : Math.Round(r.qty * r.factor!.Value, 2, MidpointRounding.AwayFromZero))).ToList();
        var entries = rows.Where(r => r.unit is not null).Select(r => (r.mat, r.qty, r.unit!, r.factor!.Value)).ToList();
        long id;
        using var tx = Db.Begin(X.C);   // tạo nháp + nơi nhận + lý do + ngày + quy đổi: một giao dịch, lỗi giữa chừng không để phiếu lưu dở
        if (_sel is { Status: "DRAFT", Kind: null } d) { X.Stock.ReplaceDraftLines(d.Id, lines); id = d.Id; }
        else
        {
            var k = _cust ?? throw new BusinessException("Chọn khách hàng giao NPL.");
            id = Opening ? X.Stock.CreateOpening(_no.Trim(), lines, k) : X.Stock.CreateDraft("IN", _no.Trim(), lines, null, reason, k);
        }
        X.Places.SetDocPlaces(id, _fromPlace, _toPlace);
        if (!Opening) X.Stock.SetNote(id, reason);
        X.Stock.SetDocDate(id, _date);
        X.Stock.SetInvoice(id, Opening ? null : _invoice);
        X.Stock.SetReceiptOrder(id, Opening ? null : _order);
        X.Stock.ApplyEntries(id, entries);
        tx.Commit();
        _sel = X.Q.Docs("IN").First(x => x.Id == id);
        return id;
    }

    TextBox InvoiceBox()
    {
        var tb = Ui.Input(220, "vd. 0001234", _invoice); tb.Classes.Add("receipt-invoice");
        tb.TextChanged += (_, _) => _invoice = tb.Text ?? "";
        return tb;
    }

    void New() { _sel = null; _lines.Clear(); _no = ""; _reason = Reasons[0]; _other = ""; _invoice = ""; _order = null; _fromPlace = null; _toPlace = X.Places.DefaultInTo; _date = null; FillCustomer(); }
}

public sealed class CountScreen : Screen
{
    public override string Title => "Kiểm kê & điều chỉnh tồn";
    public override string Subtitle => "Mỗi phiếu kiểm kê thuộc một khách hàng. Chênh lệch = thực đếm − tồn sổ tại lúc chốt; dương tạo điều chỉnh tăng, âm tạo điều chỉnh giảm, có lưu số trước/sau và lý do.";
    long? _cust; CountRow? _sel; string _reason = ""; DateTime? _date; bool _withBook;
    readonly List<LineState> _lines = new();

    protected override Control Build()
    {
        var custs = Opts.Customers();
        _cust ??= custs.FirstOrDefault()?.Value;
        var mats = X.Q.Materials(_cust, true).Where(m => m.CustomerId == _cust)
            .Select(m => new Opt<string>($"{m.Code} – {m.Name} ({m.Unit}) · tồn sổ {Ui.N(X.Stock.OnHand(m.Code))}", m.Code)).ToList();
        var editor = new LinesEditor(_lines, mats, "Thực đếm");
        var reason = Ui.Input(320, "Lý do kiểm kê", _reason); reason.TextChanged += (_, _) => _reason = reason.Text ?? "";
        var counts = X.Q.Counts();
        if (_sel is not null) _sel = counts.FirstOrDefault(c => c.Id == _sel.Id);
        var withBook = new CheckBox { Content = "In kèm tồn sổ", IsChecked = _withBook };
        withBook.IsCheckedChanged += (_, _) => _withBook = withBook.IsChecked == true;
        return Ui.Col(
            Ui.Sheet("Lập phiếu kiểm kê", "Đang lập", "muted",
                Ui.Row(Ui.Label("Khách hàng", true), Ui.Combo(custs, _cust, 260, v => { _cust = v; _lines.Clear(); Reload(); })),
                Ui.Row(Ui.Label("Phiếu đếm tại kho"), withBook,
                    Ui.BtnAsync("In phiếu kiểm kê (PDF)", () => Ui.Export(X.Reports.CountSheet(_cust, _withBook), true)),
                    Ui.BtnAsync("Xuất phiếu kiểm kê Excel", () => Ui.Export(X.Reports.CountSheet(_cust, _withBook), false))),
                Ui.Hint("In danh sách NPL của khách hàng, cột \"Số đếm thực tế\" để trống cho người đếm ghi tay, rồi nhập số đếm vào phiếu bên dưới. Bỏ \"In kèm tồn sổ\" để đếm độc lập (người đếm không thấy số sổ)."),
                Ui.Row(
                    // UX-24 (mục 77): nạp danh sách để ô Thực đếm TRỐNG – dòng chưa đếm không bị coi là khớp; số đếm nhập tay hoặc từ chính file phiếu kiểm kê đã xuất
                    Ui.Btn("Nạp toàn bộ NPL của khách hàng (ô thực đếm để trống)", () =>
                    {
                        _lines.Clear();
                        _lines.AddRange(X.Q.Materials(_cust, true).Where(m => m.CustomerId == _cust).Select(m => new LineState { Mat = m.Code, Qty = "" }));
                        Reload();
                    }),
                    Ui.BtnAsync("Nhập số đếm từ Excel…", async () =>
                    {
                        var path = await Ui.OpenPath("Chọn file phiếu kiểm kê đã ghi số đếm", "xlsx", "Bảng tính Excel");
                        if (path is null) return;
                        List<(string Material, decimal Counted)> xs;
                        await using (var fs = ExcelFile.OpenRead(path)) xs = StockCountService.ReadCountSheet(fs);
                        foreach (var (m, q) in xs)
                        {
                            var l = _lines.FirstOrDefault(x => x.Mat == m);
                            if (l is null) _lines.Add(new LineState { Mat = m, Qty = Ui.N(q) }); else l.Qty = Ui.N(q);
                        }
                        Reload(); App.Main.Status($"Đã nhập {xs.Count} dòng số đếm từ file. Dòng để trống = chưa đếm (không điều chỉnh).", "ok");
                    })),
                editor.View,
                Ui.Row(Ui.Label("Ngày kiểm kê"), DateBox(),
                    Ui.Hint($"Kiểm kê lùi ngày (tối đa {StockService.MaxBackDays} ngày): tồn sổ tính đến hết ngày đó, điều chỉnh ghi vào ngày đó.")),
                Ui.Row(Ui.Label("Lý do"), reason),
                Ui.Row(
                    Ui.Btn("Lưu phiếu kiểm kê (nháp)", () => Ui.Try(() =>
                    {
                        using var tx = Db.Begin(X.C);   // phiếu + ngày kiểm kê một giao dịch: ngày sai thì không để phiếu nháp mang ngày hôm nay
                        var blank = _lines.Count(l => l.Mat is not null && string.IsNullOrWhiteSpace(l.Qty));
                        var id = X.Count.Create(X.Q.NextNo("KK"), LinesEditor.Read(_lines.Where(l => !string.IsNullOrWhiteSpace(l.Qty)), "thực đếm"), _reason, _cust);
                        X.Count.SetDate(id, _date);
                        tx.Commit();
                        _lines.Clear(); _reason = ""; _date = null; _sel = X.Q.Counts().First(c => c.Id == id); Reload();
                        if (blank > 0) App.Main.Status($"Đã lưu phiếu kiểm kê nháp. {blank} dòng để trống = chưa đếm, không điều chỉnh. Kiểm tra rồi bấm Chốt kiểm kê.", "ok");
                    }, "Đã lưu phiếu kiểm kê nháp. Kiểm tra rồi bấm Chốt kiểm kê."), primary: true))),
            Ui.Card("Danh sách phiếu kiểm kê",
                Ui.List(counts, new (string, Func<CountRow, string>, bool)[]
                {
                    ("Số phiếu", c => c.DocNo, false), ("Khách hàng", c => c.CustomerCode, false), ("Trạng thái", c => DocText.Status(c.Status), false),
                    ("Lý do", c => c.Reason ?? "", false), ("Tạo lúc", c => Ui.DT(c.CreatedAt), false)
                }, c => { if (c is not null && c.Id != _sel?.Id) { _sel = c; Reload(); } }, 260, c => c.Id == _sel?.Id)),
            _sel is null ? null : Detail(_sel));
    }

    CalendarDatePicker DateBox() { var d = Ui.DateBox(_date ?? DateTime.Today); d.SelectedDateChanged += (_, _) => _date = d.SelectedDate; return d; }

    Control Detail(CountRow s)
    {
        var lines = X.Q.CountLines(s.Id);
        return Ui.Card($"Phiếu {s.DocNo} – {DocText.Status(s.Status)}",
            Ui.List(lines, new (string, Func<CountLineRow, string>, bool)[]
            {
                ("Mã NPL", l => l.Material, false), ("Tên", l => l.MaterialName, false),
                ("Tồn sổ", l => l.Book is decimal b ? Ui.N(b) : Ui.N(X.Stock.OnHand(l.Material)) + " (hiện tại)", true),
                ("Thực đếm", l => Ui.N(l.Counted), true),
                ("Chênh lệch", l => Ui.N(l.Diff ?? l.Counted - X.Stock.OnHand(l.Material)), true)
            }, maxHeight: 300),
            Ui.Row(Dialog.DeleteBtn("Xóa phiếu kiểm kê", () => $"phiếu kiểm kê {s.DocNo}{(s.Status == "DRAFT" ? "" : " (phiếu điều chỉnh tồn đã tạo được giữ – xóa riêng nếu cần)")}", () => X.Delete.DeleteCount(s.Id), () => { _sel = null; Reload(); })),
            s.Status != "DRAFT" ? null : Ui.Row(
                Ui.BtnAsync("Chốt kiểm kê", async () =>
                {
                    if (!await Dialog.Confirm("Chốt kiểm kê", $"Chốt phiếu {s.DocNo}? Hệ thống tạo phiếu điều chỉnh theo chênh lệch tại thời điểm chốt. Không hoàn tác được.", "Chốt")) return;
                    X.Count.Confirm(s.Id); App.Main.Status("Đã chốt kiểm kê và điều chỉnh tồn.", "ok"); Reload();
                }, primary: true),
                Ui.BtnAsync("Hủy phiếu nháp", async () =>
                {
                    if (!await Dialog.Confirm("Hủy phiếu kiểm kê", $"Hủy phiếu nháp {s.DocNo}?", "Hủy phiếu", danger: true)) return;
                    X.Count.DeleteDraft(s.Id, "Hủy phiếu kiểm kê nháp"); _sel = null; Reload();
                }, danger: true)));
    }
}

public sealed class CheckScreen : Screen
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
    public override string Subtitle => "Cân đối = Đã cấp cho đơn + Tồn thực tế − Giữ cho đơn khác − Nhu cầu (dương = thừa, âm = thiếu). Các cột bên phải tự cân: Tồn thực tế = Đã nhập − Đã cấp cho đơn − Cấp thêm ngoài ĐM − Xuất khác / điều chỉnh. Thiếu BOM/định mức thì báo CHƯA ĐỦ DỮ LIỆU, không kết luận đủ.";
    long? _order; bool _onlyShort; string? _mat; string _resQty = "";

    public CheckScreen(long? orderId = null) { _order = orderId; }

    protected override Control Build()
    {
        var orders = Opts.Orders();
        if (_order is null || orders.All(o => o.Value != _order)) _order = Opts.DefaultOrder(orders);
        var orderCb = Ui.Combo(orders, _order, 380, v => { _order = v; Opts.WorkingOrder = v; _mat = null; Reload(); });
        if (_order is null) return Ui.Col(Ui.Row(Ui.Label("Đơn hàng"), orderCb), Ui.Banner("Không có đơn đang mở.", "warn"));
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
                " – báo khách giao bù trước khi cấp, kẻo đơn cấp sau bị thiếu.", "warn"));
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
            Ui.Row(Ui.Label("Đơn hàng"), orderCb, only,
                Ui.Btn("Lập phiếu cấp cho đơn", () => App.Main.Open("Cấp phát cho tổ", new IssueScreen(o)))),
            banner, maxLine,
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

public sealed class TransferScreen : Screen
{
    public override string Title => "Chuyển NPL giữa khách hàng";
    public override string Subtitle => "Dùng NPL của khách hàng A cho khách hàng B: A xuất theo mã NPL của A, B nhập theo mã NPL của B; hai phiếu xác nhận cùng một giao dịch. Hoàn lại thì lập phiếu chuyển ngược.";
    long? _from, _to; string _reason = ""; TransferRow? _sel;
    readonly List<LineState> _lines = new();

    protected override Control Build()
    {
        var custs = Opts.Customers();
        _from ??= custs.FirstOrDefault()?.Value; _to ??= custs.Skip(1).FirstOrDefault()?.Value ?? _from;
        var reason = Ui.Input(320, "Lý do", _reason); reason.TextChanged += (_, _) => _reason = reason.Text ?? "";
        var transfers = X.Q.Transfers();
        if (_sel is not null) _sel = transfers.FirstOrDefault(t => t.Id == _sel.Id);
        return Ui.Col(
            Ui.Sheet("Lập phiếu chuyển NPL giữa khách hàng", "Đang lập", "muted",
                Ui.Row(Ui.Label("Từ khách hàng (A)", true), Ui.Combo(custs, _from, 240, v => { _from = v; _lines.Clear(); Reload(); }),
                    Ui.Label("Sang khách hàng (B)", true), Ui.Combo(custs, _to, 240, v => { _to = v; _lines.Clear(); Reload(); })),
                new LinesEditor(_lines, Opts.Materials(_from), "Số lượng", mats2: Opts.Materials(_to), matLabel: "Mã NPL của A (xuất)", mat2Label: "Mã NPL của B (nhập)").View,
                Ui.Row(Ui.Label("Lý do"), reason),
                Ui.Row(Ui.Btn("Tạo phiếu chuyển nháp", () => Ui.Try(() =>
                {
                    var lines = _lines.Where(l => !string.IsNullOrEmpty(l.Mat)).Select((l, i) => new TransferLine(l.Mat!,
                        l.Mat2 ?? throw new BusinessException($"Dòng {i + 1}: chưa chọn mã NPL của B."), Ui.Dec(l.Qty, $"số lượng dòng {i + 1}"))).ToList();
                    var id = X.Transfer.Create(X.Q.NextNo("CH"), _from ?? 0, _to ?? 0, lines, _reason);
                    _lines.Clear(); _reason = ""; _sel = X.Q.Transfers().First(t => t.Id == id); Reload();
                }, "Đã tạo phiếu chuyển nháp."), primary: true))),
            Ui.Card("Danh sách phiếu chuyển",
                Ui.List(transfers, new (string, Func<TransferRow, string>, bool)[]
                {
                    ("Số phiếu", t => t.DocNo, false), ("Từ", t => t.FromCustomer, false), ("Sang", t => t.ToCustomer, false), ("Trạng thái", t => DocText.Status(t.Status), false),
                    ("Lý do", t => t.Reason ?? "", false), ("Tạo lúc", t => Ui.DT(t.CreatedAt), false)
                }, t => { if (t is not null && t.Id != _sel?.Id) { _sel = t; Reload(); } }, 240, t => t.Id == _sel?.Id)),
            _sel is null ? null : Ui.Card($"Phiếu {_sel.DocNo}: {_sel.FromCustomer} → {_sel.ToCustomer} – {DocText.Status(_sel.Status)}",
                Ui.List(X.Q.TransferLines(_sel.Id), new (string, Func<TransferLineRow, string>, bool)[]
                {
                    ("A xuất (mã của A)", l => l.From, false), ("B nhập (mã của B)", l => l.To, false), ("Số lượng", l => Ui.N(l.Qty), true),
                    ("Tồn khả dụng của A", l => Ui.N(X.Stock.OnHand(l.From) - X.Stock.ReservedForOthers(l.From, null)), true)
                }, maxHeight: 240),
                _sel.Status != "DRAFT" ? null : Ui.Row(
                    Ui.BtnAsync("Xác nhận chuyển", async () =>
                    {
                        if (!await Dialog.Confirm("Xác nhận chuyển NPL", $"Xác nhận phiếu {_sel.DocNo}: {_sel.FromCustomer} xuất, {_sel.ToCustomer} nhập trong cùng một giao dịch?", "Xác nhận")) return;
                        X.Transfer.Confirm(_sel.Id); App.Main.Status("Đã xác nhận chuyển NPL.", "ok"); Reload();
                    }, primary: true),
                    Ui.BtnAsync("Hủy phiếu nháp", async () =>
                    {
                        if (!await Dialog.Confirm("Hủy phiếu chuyển", $"Hủy phiếu nháp {_sel.DocNo}?", "Hủy phiếu", danger: true)) return;
                        X.Transfer.DeleteDraft(_sel.Id, "Hủy phiếu chuyển nháp"); _sel = null; Reload();
                    }, danger: true))));
    }
}
