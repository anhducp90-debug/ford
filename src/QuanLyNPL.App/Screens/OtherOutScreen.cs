using Avalonia.Controls;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

/// <summary>
/// Xuất khác – không theo đơn hàng: trả NPL thừa cho khách hàng, trả nhà cung cấp hàng lỗi, thanh lý / hủy, xuất mẫu, khác.
/// Vào báo cáo Nhập – xuất – tồn ở cột "Xuất khác" (tách khỏi xuất cấp phát).
/// </summary>
public sealed class OtherOutScreen : Screen
{
    public override string Title => "Xuất khác";
    public override string Subtitle => "Xuất kho không theo đơn: trả NPL thừa cho khách hàng, trả nhà cung cấp hàng lỗi, thanh lý / hủy, xuất mẫu. Không dùng kiểm kê để trừ tồn cho các trường hợp này.";
    DocRow? _sel; long? _cust; string _no = "", _note = "", _kind = "TRA_KH"; DateTime? _date; long? _toPlace;
    readonly List<LineState> _lines = new();

    static bool IsOther(DocRow d) => d.Type == "OUT" && d.OrderId is null && d.Scope is null && StockService.OtherOutKinds.Any(k => k.Code == d.SubKind);
    static bool NeedsReason(string kind) => kind is "KHAC" or "THANH_LY";

    public OtherOutScreen(long? docId = null)
    {
        if (docId is long id && X.Q.Docs("OUT").FirstOrDefault(d => d.Id == id) is { } d) Load(d);
    }

    void Load(DocRow d)
    {
        _sel = d;
        if (d.Status != "DRAFT" || d.ReversalOf is not null) return;
        _lines.Clear(); _lines.AddRange(X.Q.DocLines(d.Id).Select(l => new LineState { Mat = l.Material, Qty = Ui.N(l.Qty) }));
        _no = d.DocNo; _note = d.Note ?? ""; _kind = d.SubKind ?? "TRA_KH"; _date = d.DocDate; _toPlace = d.ToPlaceId;
        _cust = X.Q.Customers().FirstOrDefault(c => c.Code == d.CustomerCode)?.Id ?? _cust;
    }

    protected override Control Build()
    {
        var docs = X.Q.Docs("OUT").Where(IsOther).ToList();
        if (_sel is not null) _sel = X.Q.Docs("OUT").FirstOrDefault(d => d.Id == _sel.Id);
        var editing = _sel is { Status: "DRAFT", ReversalOf: null };
        if (_no.Length == 0) _no = X.Q.NextNo("XK");
        var custs = Opts.Customers();
        _cust ??= custs.FirstOrDefault()?.Value;
        var custCb = Ui.Combo(custs, _cust, 260, v => { _cust = v; _lines.Clear(); Reload(); }); custCb.IsEnabled = !editing;
        var kind = Ui.Combo(StockService.OtherOutKinds.Select(k => new Opt<string>(k.Label, k.Code)).ToList(), _kind, 260, v => { _kind = v; Reload(); });
        var no = Ui.Input(140, null, _no); no.TextChanged += (_, _) => _no = no.Text ?? ""; no.IsEnabled = !editing;
        var note = Ui.Input(360, NeedsReason(_kind) ? "Lý do (bắt buộc)" : "Lý do / ghi chú", _note); note.TextChanged += (_, _) => _note = note.Text ?? "";
        var date = Ui.DateBox(_date ?? DateTime.Today); date.SelectedDateChanged += (_, _) => _date = date.SelectedDate;
        var mats = X.Q.Materials(_cust, true).Where(m => m.CustomerId == _cust)
            .Select(m => new Opt<string>($"{m.Code} – {m.Name} ({m.Unit}) · tồn {Ui.N(X.Stock.OnHand(m.Code))}", m.Code)).ToList();
        var editor = new LinesEditor(_lines, mats, "Số lượng xuất");
        return Ui.Col(
            Ui.Sheet(editing ? $"Phiếu nháp {_sel!.DocNo}" : "Phiếu xuất khác mới", editing ? "Nháp – chưa ghi sổ" : "Đang lập", editing ? "warn" : "muted",
                Ui.Row(Ui.Label("Loại xuất", true), kind, Ui.Label("Khách hàng", true), custCb, Ui.Label("Số phiếu", true), no, Ui.Label("Ngày chứng từ", true), date),
                Ui.Row(Ui.Label(NeedsReason(_kind) ? "Lý do" : "Ghi chú", NeedsReason(_kind)), note,
                    Ui.Label("Nơi nhận"), Ui.Combo(ToOpts(), _toPlace, 240, v => _toPlace = v)),
                Ui.Row(Ui.Btn("Nạp toàn bộ tồn khả dụng của khách hàng", () =>
                {
                    _lines.Clear();
                    foreach (var m in X.Q.Materials(_cust, true).Where(m => m.CustomerId == _cust))
                    {
                        var avail = X.Stock.OnHand(m.Code) - X.Stock.ReservedForOthers(m.Code, null, exceptDocId: _sel?.Id);
                        if (avail > 0) _lines.Add(new LineState { Mat = m.Code, Qty = Ui.N(avail) });
                    }
                    Reload();
                }), Ui.Hint("Trả hết NPL thừa cho khách hàng cuối mùa: nạp tồn khả dụng, sửa / xóa dòng không trả.")),
                editor.View,
                Ui.Row(
                    Ui.Btn("Lưu nháp", () => Ui.Try(() => { Save(); Reload(); }, "Đã lưu phiếu nháp."), primary: !editing),
                    Ui.BtnAsync("Xác nhận xuất", async () =>
                    {
                        var id = Save();
                        var lines = X.Q.DocLines(id);
                        if (!await Dialog.Confirm("Xác nhận xuất khác", $"{StockService.OtherOutLabel(_kind)} – phiếu {_sel!.DocNo}:\n" +
                            string.Join("\n", lines.Select(l => $"  {l.Material}: −{Ui.N(l.Qty)} {l.Unit}")) + "\n\nSau khi xác nhận, phiếu không sửa được (hủy bằng phiếu đảo).", "Xác nhận")) { Reload(); return; }
                        X.Stock.Confirm(id); New(); App.Main.Status("Đã xác nhận xuất kho.", "ok"); Reload();
                    }, primary: true),
                    editing ? Ui.BtnAsync("Hủy phiếu nháp", async () =>
                    {
                        if (!await Dialog.Confirm("Hủy phiếu nháp", $"Hủy phiếu nháp {_sel!.DocNo}?", "Hủy phiếu", danger: true)) return;
                        X.Stock.DeleteDraft(_sel.Id, "Hủy phiếu xuất khác nháp"); New(); Reload();
                    }, danger: true) : null,
                    Ui.Btn("Phiếu mới", () => { New(); Reload(); }))),
            Ui.Card("Danh sách phiếu xuất khác",
                Ui.SearchList("otherout", docs, new (string, Func<DocRow, string>, bool)[]
                {
                    ("Số phiếu", d => d.DocNo, false), ("Ngày CT", d => Ui.D(d.Date), false), ("Loại", d => StockService.OtherOutLabel(d.SubKind), false),
                    ("Khách hàng", d => d.CustomerCode, false), ("Trạng thái", d => DocText.Status(d), false), ("Lý do / ghi chú", d => d.Note ?? "", false)
                }, d => { if (d is null || d.Id == _sel?.Id) return; Load(d); Reload(); }, 280, d => d.Id == _sel?.Id)),
            _sel is { } s && !editing ? Ui.Card($"Chi tiết {s.DocNo} ({DocText.Type(s)} – {DocText.Status(s)})", DocText.PlacesAndPrint(s, Reload), DocText.Lines(s.Id)) : null);
    }

    long Save()
    {
        var lines = LinesEditor.Read(_lines.Where(l => !string.IsNullOrWhiteSpace(l.Qty)), "số lượng").Where(l => l.qty != 0).ToList();
        var k = _cust ?? throw new BusinessException("Chọn khách hàng.");
        long id;
        using var tx = Db.Begin(X.C);   // phiếu + loại xuất + ngày + nơi nhận: một giao dịch – ngày sai / nơi nhận sai thì không để phiếu nháp ghi dở
        if (_sel is { Status: "DRAFT", ReversalOf: null } d)
        {
            if (NeedsReason(_kind) && string.IsNullOrWhiteSpace(_note)) throw new BusinessException("Phải ghi lý do.");
            X.Stock.ReplaceDraftLines(d.Id, lines); id = d.Id;
            X.Stock.SetOtherOutKind(id, _kind, _note);
        }
        else id = X.Stock.CreateOtherOut(_no.Trim(), _kind, lines, _note, k);
        X.Stock.SetDocDate(id, _date);
        X.Places.SetDocPlaces(id, X.Places.DefaultOutFrom, _toPlace);
        tx.Commit();
        _sel = X.Q.Docs("OUT").First(x => x.Id == id);
        return id;
    }

    /// <summary>Trả khách hàng: để trống nơi nhận = khách hàng của phiếu (phiếu in, sổ kho ghi tên khách) – không hiện "(chưa chọn)".</summary>
    List<Opt<long?>> ToOpts()
    {
        var opts = DocText.PlaceOpts(false);
        if (_kind == "TRA_KH") opts[0] = new Opt<long?>("Khách hàng của phiếu" + (X.Q.Customers().FirstOrDefault(c => c.Id == _cust) is { } k ? $" – {k.Name}" : ""), null);
        return opts;
    }

    void New() { _sel = null; _lines.Clear(); _no = ""; _note = ""; _date = null; _toPlace = null; }
}
