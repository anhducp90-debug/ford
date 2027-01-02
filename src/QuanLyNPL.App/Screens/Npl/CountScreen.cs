using Avalonia;
using Avalonia.Media;
using Avalonia.Controls;
using Avalonia.Layout;
using QuanLyNPL.Core;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

public sealed class CountScreen : Screen
{
    public override bool Wider => true;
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
        var reason = Ui.Input(240, "Lý do kiểm kê", _reason); reason.TextChanged += (_, _) => _reason = reason.Text ?? "";
        var counts = X.Q.Counts();
        if (_sel is not null) _sel = counts.FirstOrDefault(c => c.Id == _sel.Id);
        var withBook = new CheckBox { Content = "In kèm tồn sổ", IsChecked = _withBook };
        withBook.IsCheckedChanged += (_, _) => _withBook = withBook.IsChecked == true;
        var summary = Ui.Text("", Ui.Navy, true);
        void Count()
        {   // dòng có số = đã đếm; dòng trống = chưa đếm, không điều chỉnh
            var n = _lines.Count(l => l.Mat is not null && !string.IsNullOrWhiteSpace(l.Qty)); var blank = _lines.Count(l => l.Mat is not null) - n;
            summary.Text = $"{n} dòng đã đếm" + (blank > 0 ? $"  ·  {blank} dòng chưa đếm (không điều chỉnh)" : "");
        }
        editor.Changed = Count; Count();
        var tools = Ui.Row(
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
            }));
        var date = DateBox();
        ToolTip.SetTip(date, $"Kiểm kê lùi ngày (tối đa {StockService.MaxBackDays} ngày): tồn sổ tính đến hết ngày đó, điều chỉnh ghi vào ngày đó.");
        var actions = Ui.ActionBar(summary,
            Ui.Btn("Lưu phiếu kiểm kê (nháp)", () => Ui.Try(() =>
            {
                using var tx = Db.Begin(X.C);   // phiếu + ngày kiểm kê một giao dịch: ngày sai thì không để phiếu nháp mang ngày hôm nay
                var blank = _lines.Count(l => l.Mat is not null && string.IsNullOrWhiteSpace(l.Qty));
                var id = X.Count.Create(X.Q.NextNo("KK"), LinesEditor.Read(_lines.Where(l => !string.IsNullOrWhiteSpace(l.Qty)), "thực đếm"), _reason, _cust);
                X.Count.SetDate(id, _date);
                tx.Commit();
                _lines.Clear(); _reason = ""; _date = null; _sel = X.Q.Counts().First(c => c.Id == id); Reload();
                if (blank > 0) App.Main.Status($"Đã lưu phiếu kiểm kê nháp. {blank} dòng để trống = chưa đếm, không điều chỉnh. Kiểm tra rồi bấm Chốt kiểm kê.", "ok");
            }, "Đã lưu phiếu kiểm kê nháp. Kiểm tra rồi bấm Chốt kiểm kê."), primary: true));
        var printHint = Ui.Hint("In danh sách cho người đếm ghi tay, rồi nhập số đếm vào bảng. Bỏ \"In kèm tồn sổ\" để đếm độc lập (người đếm không thấy số sổ).");
        withBook.MinHeight = 34;
        return new WorkPage(Title, null, "Đang lập", "muted", Subtitle, null,
            Ui.Row(Ui.Label("Khách hàng", true), Ui.Combo(custs, _cust, 260, v => { _cust = v; _lines.Clear(); Reload(); }), Ui.Label("Ngày kiểm kê"), date, Ui.Label("Lý do"), reason,
                Ui.Label("Phiếu đếm tại kho"), withBook,
                Ui.BtnAsync("In phiếu kiểm kê (PDF)", () => Ui.Export(X.Reports.CountSheet(_cust, _withBook), true)),
                Ui.BtnAsync("Xuất phiếu kiểm kê Excel", () => Ui.Export(X.Reports.CountSheet(_cust, _withBook), false))), actions,
            WorkPage.Panel("NPL kiểm kê", tools, printHint, editor.View),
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
