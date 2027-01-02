using Avalonia;
using Avalonia.Media;
using Avalonia.Controls;
using Avalonia.Layout;
using QuanLyNPL.Core;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

public sealed class ReceiptScreen : Screen
{
    public override bool Wider => true;
    public override string Title => "Phiếu nhập kho";
    public override string Subtitle => "Chọn khách hàng giao NPL → danh sách NPL của khách hàng hiện sẵn → gõ số lượng thực nhận ở dòng có hàng (dòng để trống = 0, không vào phiếu; khách giao lệch chứng từ thì sửa ô Theo chứng từ) → Xác nhận nhập.";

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
            ? new LineState { Mat = l.Material, Qty = Ui.N(l.EntryQty ?? 0), Unit = l.EntryUnit, Factor = Ui.N(l.EntryFactor ?? 0), DocQty = DocText0(l, l.EntryFactor ?? 1), Note = l.LineNote ?? "" }
            : new LineState { Mat = l.Material, Qty = Ui.N(l.Qty), DocQty = DocText0(l, 1), Note = l.LineNote ?? "" }));
        _no = d.DocNo; _cust = X.Q.Customers().FirstOrDefault(c => c.Code == d.CustomerCode)?.Id ?? _cust;
        _date = d.DocDate; _toPlace = d.ToPlaceId ?? X.Places.DefaultInTo; _fromPlace = d.FromPlaceId; _invoice = d.InvoiceNo ?? ""; _order = d.OrderId;
        var note = d.Note ?? "";
        if (d.SubKind == StockService.OpeningKind) _reason = OpeningReason;
        else if (Reasons.Contains(note) && note != OtherReason) _reason = note;
        else if (note.Length == 0) _reason = Reasons[0];
        else { _reason = OtherReason; _other = note; }
        FillCustomer(keep: true);
    }

    /// <summary>Số theo chứng từ đã lưu (ĐVT tồn) đổi về đơn vị nhập; bằng số thực nhận thì để trống = tự theo thực nhận.</summary>
    static string DocText0(DocLineRow l, decimal factor) => l.DocQty is decimal q && q != l.Qty && factor > 0 ? Ui.N(Math.Round(q / factor, 2, MidpointRounding.AwayFromZero)) : "";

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
        opts.Insert(0, new Opt<long?>("(nhập chung)", null));
        var cb = Ui.Combo(opts, _order, 250, v => _order = v); cb.Classes.Add("rc-order");
        return cb;
    }

    /// <summary>Dòng có số theo chứng từ khác số thực nhận.</summary>
    static bool DocDiffers(LineState l)
    {
        if (string.IsNullOrWhiteSpace(l.DocQty)) return false;
        try { return Ui.Dec(l.DocQty, "số theo chứng từ") != (string.IsNullOrWhiteSpace(l.Qty) ? 0 : Ui.Dec(l.Qty, "số lượng")); } catch (BusinessException) { return true; }   // số sai → để Save báo lỗi
    }

    static bool HasQty(LineState l)
    {
        if (string.IsNullOrEmpty(l.Mat)) return false;
        if (DocDiffers(l)) return true;   // chứng từ có ghi mà không nhận được: vẫn vào phiếu (thực nhận 0)
        if (string.IsNullOrWhiteSpace(l.Qty)) return false;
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
        var custCb = Ui.Combo(custs, _cust, 240, v => { _cust = v; _order = null; FillCustomer(); Reload(); });
        custCb.IsEnabled = !editingDraft;

        // Bên nhận: kho mặc định (Hệ thống › Nơi xuất / Nơi nhận). Một kho → chỉ hiển thị, không phải chọn.
        var kho = X.Q.Places(forFrom: false).FirstOrDefault(p => p.Id == _toPlace);
        Control receiver = kho is not null ? Ui.Text($"{kho.Code} – {kho.Name}", Ui.Ink, true)
            : Ui.Row(Ui.Text("Kho (chưa đặt kho mặc định)", Ui.Muted), Ui.Btn("Đặt kho mặc định…", () => App.Main.Go("Nơi xuất / Nơi nhận")));
        receiver.VerticalAlignment = VerticalAlignment.Center;

        var reasonCb = Ui.Combo(Reasons.Select(r => new Opt<string>(r, r)), _reason, 200, v => { _reason = v; Reload(); });
        reasonCb.IsEnabled = !editingDraft || !Opening;
        var other = Ui.Input(200, "Ghi lý do nhập", _other); other.TextChanged += (_, _) => _other = other.Text ?? "";
        var no = Ui.Input(110, null, _no); no.TextChanged += (_, _) => _no = no.Text ?? ""; no.IsEnabled = !editingDraft;
        var date = Ui.DateBox(_date ?? DateTime.Today); date.SelectedDateChanged += (_, _) => _date = date.SelectedDate;
        ToolTip.SetTip(date, $"Ngày chứng từ. Lùi ngày tối đa {StockService.MaxBackDays} ngày (chứng từ về muộn); lùi ngày được ghi nhật ký.");

        var mats = X.Q.Materials(_cust).ToDictionary(m => m.Code);
        var counter = Ui.Text("", Ui.Muted, true);
        void Count()
        {
            var diff = _lines.Count(DocDiffers);
            counter.Text = $"{_lines.Count(HasQty)} / {_lines.Count} dòng có số lượng" + (diff > 0 ? $"  ·  {diff} dòng lệch chứng từ" : "");
            counter.Foreground = diff > 0 ? Ui.Bad : Ui.Navy;
        }
        Count();

        var actions = Ui.ActionBar(counter,
                Ui.BtnAsync("Xác nhận nhập", async () =>
                {
                    var id = Save();
                    var lines = X.Q.DocLines(id);
                    if (!await Dialog.Confirm("Xác nhận nhập kho", $"Xác nhận phiếu {X.Q.Docs("IN").First(d => d.Id == id).DocNo}?\n" +
                        string.Join("\n", lines.Select(l => $"  {l.Material}: +{Ui.N(l.Qty)} {l.Unit}" + (l.EntryUnit is null ? "" : $" ({l.EntryText})") + (l.DocQty is decimal dq && dq != l.Qty ? $" – chứng từ ghi {Ui.N(dq)}, {(l.Qty < dq ? "thiếu" : "thừa")} {Ui.N(Math.Abs(dq - l.Qty))}" : ""))) + "\n\nSau khi xác nhận, phiếu không sửa được.", "Xác nhận")) { Reload(); return; }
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
        var (tools, table) = Lines(mats, Count);
        var fields = Ui.Row(Ui.Label("Bên giao (khách hàng)", true), custCb, Ui.Label("Lý do nhập", true), reasonCb, _reason == OtherReason ? other : null, Ui.Label("Ngày"), date, Ui.Label("Số phiếu"), no,
            Opening ? null : Ui.Label("Số hóa đơn của khách"), Opening ? null : InvoiceBox(), Opening ? null : Ui.Label("Nhập cho đơn (không bắt buộc)"), Opening ? null : OrderBox());
        return new WorkPage(Title, editingDraft ? _sel!.DocNo : _no, editingDraft ? "Nháp – chưa ghi sổ" : "Đang lập", editingDraft ? "warn" : "muted", Subtitle + " Nhập cho đơn: ghi số đơn để lập bảng NPL cho khách theo đơn; tồn kho vẫn dùng chung.",
            kho is null ? null : Ui.Text($"Nhập vào: {kho.Code} – {kho.Name}", Ui.Muted), fields, actions,
            kho is null ? receiver : null,
            Opening ? Ui.Banner("Tồn đầu kỳ: dùng MỘT LẦN khi bắt đầu dùng phần mềm, cho NPL chưa có giao dịch. Báo cáo Nhập – xuất – tồn tính vào cột Tồn đầu kỳ, không tính là Nhập.", "info") : null,
            WorkPage.Panel("NPL nhập kho", tools, table),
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
    (Control? tools, Control table) Lines(Dictionary<string, MaterialRow> mats, Action count)
    {
        var anyAlt = _lines.Any(l => l.Mat is not null && mats.GetValueOrDefault(l.Mat)?.AltUnit is not null);
        // UX-11 (mục 77): mỗi dòng thấy các đơn mở còn cần bao nhiêu và sau phiếu này thừa (+) / thiếu (−) – không phải sang Kiểm tra đáp ứng
        var nb = X.Reports.OpenNeedBalance(); var excluded = X.Reports.ExcludedText(_cust);
        // thứ tự cột: số phải gõ (thực nhận) trước, đối chiếu chứng từ cạnh bên, rồi tới số để kiểm tra
        const int colQty = 3, colDoc = 4, colDiff = 5;
        var colConv = 6; var colNeed = anyAlt ? 7 : 6; var colAfter = colNeed + 1; var colNote = colNeed + 2;
        Grid NewGrid()
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions() };
            void C(double w) => g.ColumnDefinitions.Add(new ColumnDefinition(w, GridUnitType.Pixel));
            C(130);
            g.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star) { MinWidth = 90 });
            C(anyAlt ? 96 : 60); C(108); C(108); C(70); if (anyAlt) C(168); C(86); C(124); C(178);
            return g;
        }
        void Put(Grid g, Control c, int col) { c.Margin = new Thickness(0, 0, 10, 0); c.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(c, col); g.Children.Add(c); }
        TextBlock Head(string t, bool right = false) => new() { Text = t, Foreground = Ui.Muted, FontSize = 12, FontWeight = FontWeight.SemiBold, HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left };

        var head = NewGrid();
        Put(head, Head("Mã NPL"), 0); Put(head, Head("Tên NPL"), 1); Put(head, Head("ĐVT"), 2); Put(head, Head("Thực nhận", true), colQty); Put(head, Head("Theo chứng từ", true), colDoc); Put(head, Head("Lệch", true), colDiff);
        if (anyAlt) Put(head, Head("Quy ra đơn vị tồn"), colConv);
        Put(head, Head("Đơn mở cần", true), colNeed); Put(head, Head("Dư / thiếu sau", true), colAfter); Put(head, Head("Ghi chú phần lệch"), colNote);
        var rows = new StackPanel();
        var rowOf = new List<(LineState l, Control row)>();
        var opts = mats.Values.Select(m => new Opt<string>($"{m.Code} – {m.Name}", m.Code)).ToList();
        foreach (var l in _lines)
        {
            var m = l.Mat is null ? null : mats.GetValueOrDefault(l.Mat);
            var g = NewGrid();
            var row = new Border { Child = g, Padding = new Thickness(0, 1), BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 0, 0, 1) };
            Put(g, Ui.Text(l.Mat ?? "", Ui.Ink, true), 0);
            Put(g, new TextBlock { Text = m?.Name ?? "", Foreground = Ui.Ink, TextTrimming = TextTrimming.CharacterEllipsis }, 1);
            var q = Ui.Input(98, "0", l.Qty); q.HorizontalContentAlignment = HorizontalAlignment.Right; q.Classes.Add("rc-qty"); q.Tag = l.Mat;
            // Theo chứng từ: tự bằng thực nhận, chỉ sửa khi khách giao lệch; Tab đi thẳng qua các ô thực nhận
            var dq = Ui.Input(98, null, l.DocQty.Length > 0 ? l.DocQty : l.Qty); dq.HorizontalContentAlignment = HorizontalAlignment.Right; dq.Classes.Add("rc-docqty"); dq.Tag = l.Mat; dq.IsTabStop = false;
            ToolTip.SetTip(dq, "Số ghi trên chứng từ của khách. Tự bằng số thực nhận – chỉ sửa khi giao thiếu / thừa. Tồn kho chỉ tính theo thực nhận.");
            var note = Ui.Input(168, "Ghi chú phần lệch", l.Note); note.HorizontalAlignment = HorizontalAlignment.Left; note.Margin = default; note.Classes.Add("rc-note"); note.Tag = l.Mat; note.TextChanged += (_, _) => l.Note = note.Text ?? "";
            var diffTb = new TextBlock { FontWeight = FontWeight.SemiBold, Foreground = Ui.Bad, HorizontalAlignment = HorizontalAlignment.Right };
            void Differ()
            {   // lệch chứng từ: cả dòng có nền màu, số lệch ở cột riêng, mở ô ghi chú
                var on = DocDiffers(l); note.IsVisible = on; dq.Foreground = on ? Ui.Bad : Ui.Muted; row.Background = on ? Ui.WarnSoft : null; diffTb.Text = "";
                if (on) try { var x = (string.IsNullOrWhiteSpace(l.Qty) ? 0 : Ui.Dec(l.Qty, "số lượng")) - Ui.Dec(l.DocQty, "số theo chứng từ"); diffTb.Text = (x > 0 ? "+" : "") + Ui.N(x); } catch (BusinessException) { diffTb.Text = "sai số"; }
            }
            void Doc()
            {   // ô đang theo thực nhận thì cập nhật theo; lệch thì tô màu và mở ô ghi chú
                if (l.DocQty.Length == 0 && dq.Text != l.Qty) dq.Text = l.Qty;
                Differ();
            }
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
                var u = Ui.Combo(new[] { new Opt<string?>(m.Unit, null), new Opt<string?>(m.AltUnit, m.AltUnit) }, l.Unit, 86, v =>
                {
                    l.Unit = v; if (f is not null) f.IsVisible = v is not null;
                    if (v is not null && string.IsNullOrWhiteSpace(l.Factor) && m.AltFactor is decimal d0) { l.Factor = Ui.N(d0); if (f is not null) f.Text = l.Factor; }
                    Conv();
                });
                u.Classes.Add("rc-unit"); u.Tag = l.Mat; Put(g, u, 2);
                f = Ui.Input(66, "hệ số", l.Factor); f.HorizontalContentAlignment = HorizontalAlignment.Right; f.Classes.Add("rc-factor"); f.Tag = l.Mat; f.IsVisible = l.Unit is not null;
                f.TextChanged += (_, _) => { l.Factor = f.Text ?? ""; Conv(); };
                conv = Ui.Text("", Ui.Muted);
                Put(g, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { f, conv } }, colConv);
            }
            else Put(g, Ui.Text(m?.Unit ?? "", Ui.Muted), 2);
            Put(g, q, colQty); Put(g, dq, colDoc); Put(g, diffTb, colDiff);
            TextBlock N0() => new() { HorizontalAlignment = HorizontalAlignment.Right, TextAlignment = TextAlignment.Right, TextWrapping = TextWrapping.Wrap };
            TextBlock needTb = N0(), afterTb = N0();
            void Need()
            {
                needTb.Text = afterTb.Text = "";
                if (l.Mat is null || !nb.TryGetValue(l.Mat, out var x) || x.Need == 0 && x.Balance is null) return;
                needTb.Text = x.Need == 0 ? "–" : Ui.N(x.Need); needTb.Foreground = Ui.Ink;
                if (x.Balance is not decimal bal) { afterTb.Text = "thiếu BOM"; afterTb.Foreground = Ui.Warn; ToolTip.SetTip(afterTb, "Có đơn mở chưa đủ dữ liệu BOM cho mã này – chưa tính được dư / thiếu."); return; }
                decimal add = 0;
                try { if (!string.IsNullOrWhiteSpace(l.Qty)) add = Ui.Dec(l.Qty, "số lượng") * (l.Unit is not null && !string.IsNullOrWhiteSpace(l.Factor) ? Ui.Dec(l.Factor, "hệ số") : 1m); } catch (BusinessException) { }
                var after = bal + add;
                afterTb.Text = after < 0 ? "thiếu " + Ui.N(-after) : Ui.N(after); afterTb.Foreground = after < 0 ? Ui.Bad : Ui.Ok; afterTb.FontWeight = after < 0 ? FontWeight.SemiBold : FontWeight.Normal;
                ToolTip.SetTip(afterTb, "Tồn dùng được + phiếu này − phần các đơn mở còn cần" + (excluded.Length > 0 ? ". " + excluded : ""));
            }
            Need(); Doc(); Put(g, needTb, colNeed); Put(g, afterTb, colAfter); Put(g, note, colNote);
            q.TextChanged += (_, _) => { l.Qty = q.Text ?? ""; Doc(); Conv(); count(); Need(); };
            // TextChanged đến TRỄ (sau khi hàm Doc đã xong): nhận biết "ô tự theo thực nhận" bằng giá trị, không bằng cờ – cờ làm số chứng từ dừng ở chữ số đầu khi gõ 12
            dq.TextChanged += (_, _) => { if (l.DocQty.Length == 0 && (dq.Text ?? "") == l.Qty) return; l.DocQty = (dq.Text ?? "").Trim(); Differ(); count(); };
            dq.LostFocus += (_, _) => Doc();   // xóa trống = lại theo số thực nhận
            Paste.Hook(q, text =>
            {   // dán cột số / bảng "mã | số" từ Excel
                var (n, unknown) = LinesEditor.ApplyPaste(_lines, l, text, opts);
                Reload();
                App.Main?.Status($"Đã dán {n} dòng từ Excel." + (unknown.Count > 0 ? $" Không thấy NPL: {string.Join(", ", unknown.Take(8))}" : ""), unknown.Count > 0 ? "warn" : "ok");
                return true;
            });
            Conv();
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
        return (Ui.Row(_lines.Count > 8 ? filter : null, excel, tpl,
                nb.Values.Any(x => x.Balance < 0) ? Ui.Btn("Điền phần đơn mở đang thiếu", () =>
                {   // UX-11: số nhập = phần thiếu so với các đơn đang mở (dòng không thiếu để trống)
                    var n = 0;
                    foreach (var l in _lines.Where(l => l.Mat is not null))
                        if (nb.TryGetValue(l.Mat!, out var x) && x.Balance is decimal b && b < 0) { l.Qty = Ui.N(-b); l.Unit = null; n++; }
                    Reload(); App.Main.Status(n > 0 ? $"Đã điền {n} dòng = phần các đơn mở đang thiếu – sửa theo số khách giao thật." : "Không có NPL nào đang thiếu.", n > 0 ? "ok" : "muted");
                }) : null),
            Ui.Col(_lines.Count == 0 ? Ui.Hint("Khách hàng chưa có NPL. Khai báo / nhập config NPL trước.") : null,
                excluded.Length == 0 ? null : Ui.Hint(excluded + " (chọn ở Kiểm tra đáp ứng)."),
                WorkPage.Sticky(head, rows)));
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
            line.Qty = Ui.N(r.Qty); line.DocQty = ""; line.Unit = alt ? m.AltUnit : null; line.Factor = alt ? Ui.N(r.Factor ?? m.AltFactor ?? 0) : "";
        }
        App.Main.Status($"Đã nạp {rows.Count} dòng từ Excel – kiểm tra rồi Xác nhận nhập.", "ok");
    }

    long Save()
    {
        var reason = _reason == OtherReason ? _other.Trim() : _reason;
        if (reason.Length == 0) throw new BusinessException("Ghi lý do nhập.");
        if (_lines.FirstOrDefault(l => HasQty(l) && string.IsNullOrWhiteSpace(l.Qty)) is { } miss)
            throw new BusinessException($"{miss.Mat}: chứng từ ghi {miss.DocQty} nhưng chưa nhập số thực nhận (không nhận được thì ghi 0).");
        var rows = LinesEditor.ReadUnits(_lines.Where(HasQty));
        if (rows.Count == 0) throw new BusinessException("Chưa nhập số lượng ở dòng NPL nào.");
        var docQty = _lines.Where(HasQty).Zip(rows, (l, r) =>
        {   // theo chứng từ, đổi về ĐVT tồn như số thực nhận; không sửa = bằng thực nhận
            var x = string.IsNullOrWhiteSpace(l.DocQty) ? r.qty : Ui.Dec(l.DocQty, $"số theo chứng từ của {r.mat}");
            return (r.mat, r.unit is null ? x : Math.Round(x * r.factor!.Value, 2, MidpointRounding.AwayFromZero), DocDiffers(l) ? l.Note : null);
        }).ToList();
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
        if (!Opening) X.Stock.SetDocQuantities(id, docQty);
        tx.Commit();
        _sel = X.Q.Docs("IN").First(x => x.Id == id);
        return id;
    }

    TextBox InvoiceBox()
    {
        var tb = Ui.Input(140, "vd. 0001234", _invoice); tb.Classes.Add("receipt-invoice");
        tb.TextChanged += (_, _) => _invoice = tb.Text ?? "";
        return tb;
    }

    void New() { _sel = null; _lines.Clear(); _no = ""; _reason = Reasons[0]; _other = ""; _invoice = ""; _order = null; _fromPlace = null; _toPlace = X.Places.DefaultInTo; _date = null; FillCustomer(); }
}
