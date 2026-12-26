using Avalonia;
using Avalonia.Media;
using Avalonia.Controls;
using Avalonia.Layout;
using QuanLyNPL.Core;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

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
