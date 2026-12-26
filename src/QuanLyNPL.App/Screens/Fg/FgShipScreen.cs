using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

/// <summary>Xuất thành phẩm cho khách hàng theo dòng: mỗi dòng một size và dãy số thùng / kiện đã đóng; xuất lẻ là ngoại lệ (lý do + PIN).</summary>
public sealed class FgShipScreen : Screen
{
    public override string Title => "Xuất thành phẩm";
    public override string Subtitle => "Nơi nhận là khách hàng của đơn. Gõ số thùng / kiện dạng 1-120 hoặc 1,4,9,11,99 (không cần chọn size; chọn size để đối chiếu nếu muốn). Xuất lẻ bộ chưa đóng thùng cần lý do và PIN. In phiếu PDF tiếng Việt / tiếng Nga.";
    long? _order; string _no = "", _note = ""; bool _loose;
    long? _dlv;   // đợt giao: null = tự động (đợt sớm nhất còn thiếu), 0 = đợt phần còn lại, khác = id đợt
    readonly List<Fg.Row> _rows = new();
    readonly Dictionary<string, string> _looseQ = new();

    public FgShipScreen(long? orderId = null) { _order = orderId; }

    /// <summary>Chọn đợt giao của phiếu xuất: mặc định tự trừ đợt sớm nhất còn thiếu; đơn không có lịch giao thì không hiện.</summary>
    internal static Control? DeliveryBox(long orderId, long? current, Action<long?> changed)
    {
        if (!App.X.Dlv.HasSchedule(orderId)) return null;
        var st = App.X.Dlv.Status(orderId);
        var next = App.X.Dlv.NextOpen(orderId);
        var opts = new List<Opt<long?>> { new("Tự động – " + (next is null ? "đã giao đủ mọi đợt" : $"{next.Plan.Label}, còn {Ui.N(next.Left)} bộ"), null) };
        opts.AddRange(st.Select(s => new Opt<long?>($"{s.Plan.Label} – còn {Ui.N(s.Left)} / {Ui.N(s.Plan.Total)} bộ", DeliveryService.ChoiceId(s.Plan))));
        var cb = Ui.Combo(opts, current, 420, changed); cb.Classes.Add("dlv-pick");
        return Ui.Row(Ui.Label("Đợt giao"), cb,
            Ui.Hint("Tự động: trừ vào đợt sớm nhất còn thiếu, phần vượt chuyển sang đợt kế tiếp. Chọn đợt khi khách nhận sớm / muộn theo đợt khác."));
    }

    internal static string PacksOf(FgDocRow d)
    {
        var packs = Fg.S.Packs(d.OrderId).Where(p => p.OutDocNo == d.DocNo).ToList();
        return packs.Count == 0 ? "" : " · " + string.Join("; ", packs.GroupBy(p => p.Kind).Select(g => $"{FinishedGoodsService.KindLabel(g.Key)} {FinishedGoodsService.Ranges(g.Select(p => p.No))}"));
    }

    protected override Control Build()
    {
        var (orderBox, oid) = Fg.OrderBox(_order, v => { _order = v; _dlv = null; _rows.Clear(); _looseQ.Clear(); Reload(); });
        _order = oid;
        if (_order is not long o) return Ui.Col(Ui.Banner("Không có đơn đang mở.", "warn"));
        if (_no.Length == 0) _no = X.Q.NextNo("XTP");
        var dlvBox = DeliveryBox(o, _dlv, v => { _dlv = v; Reload(); });
        var packs = Fg.S.Packs(o);
        var ready = packs.Where(p => p.Status == "Đã đóng").ToList();
        var sizes = Fg.S.SizeStock(o);
        var readySizes = ready.SelectMany(p => p.Lines).Select(l => l.Size).Distinct().OrderBy(z => sizes.FindIndex(s => s.Size == z)).ToList();
        var no = Ui.Input(140, "Số phiếu", _no); no.TextChanged += (_, _) => _no = no.Text ?? "";
        var note = Ui.Input(260, "Ghi chú (không bắt buộc)", _note); note.TextChanged += (_, _) => _note = note.Text ?? "";
        var ct = Contacts.OfCustomer(X.C, Fg.S.CustomerOf(o));
        var customer = new StackPanel { MinWidth = 220, VerticalAlignment = VerticalAlignment.Center, Children = {
            new TextBlock { Text = Fg.S.CustomerName(o), FontWeight = FontWeight.SemiBold, Foreground = Ui.Navy },
            new TextBlock { Text = ct.address is null && ct.phone is null ? "chưa có địa chỉ, điện thoại – khai báo ở Thiết lập › Khách hàng" : Contacts.Text(ct.address, ct.phone),
                FontSize = 12, Foreground = ct.address is null || ct.phone is null ? Ui.Warn : Ui.Muted, TextWrapping = TextWrapping.Wrap, MaxWidth = 360 } } };
        var preview = new TextBlock { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold, MaxWidth = 620 };
        List<FgShipRow> Rows() => _rows.Where(r => !string.IsNullOrWhiteSpace(r.Nums)).Select(r => new FgShipRow(r.Kind, r.Size ?? "", r.Nums)).ToList();
        void Preview()
        {
            try
            {
                var sel = Fg.S.ResolveShipRows(o, Rows());
                if (sel.Count == 0) { preview.Text = "Chưa chọn thùng / kiện."; preview.Foreground = Ui.Muted; return; }
                var bySize = sel.SelectMany(p => p.Lines).GroupBy(l => l.Size).Select(g => new FgSizeSets(g.Key, g.Sum(l => l.Sets)));
                var bad = sel.Where(p => p.Status != "Đã đóng").ToList();
                preview.Text = $"{sel.Count(p => p.Kind == FinishedGoodsService.Thung)} thùng, {sel.Count(p => p.Kind == FinishedGoodsService.Kien)} kiện · {Ui.N(sel.Sum(p => p.Sets))} bộ ({Fg.SetsText(bySize)})"
                    + (bad.Count > 0 ? " · KHÔNG XUẤT ĐƯỢC: " + string.Join("; ", bad.GroupBy(p => (p.Kind, p.Status)).Select(g => $"{FinishedGoodsService.KindLabel(g.Key.Kind)} {FinishedGoodsService.Ranges(g.Select(p => p.No))} {g.Key.Status.ToLowerInvariant()}")) : "");
                preview.Foreground = bad.Count > 0 ? Ui.Bad : Ui.Navy;
            }
            catch (BusinessException ex) { preview.Text = ex.Message; preview.Foreground = Ui.Bad; }
        }
        var rowsUi = Fg.Rows(_rows, readySizes, null, Preview, Reload, "vd. 1-120 hoặc 1,4,9,11,99", anySize: true);
        Preview();
        var readyText = ready.Count == 0 ? "Chưa có thùng / kiện đã đóng chờ xuất."
            : "Đã đóng, chờ xuất: " + string.Join(" · ", ready.GroupBy(p => (p.Kind, Size: p.Lines.Count == 1 ? p.Lines[0].Size : "nhiều size"))
                .Select(g => $"{FinishedGoodsService.KindLabel(g.Key.Kind)} {g.Key.Size}: {FinishedGoodsService.Ranges(g.Select(p => p.No))} ({Ui.N(g.Sum(p => p.Sets))} bộ)"));

        Control? looseBox = null;
        if (_loose)
        {
            var w = new WrapPanel();
            foreach (var s in sizes.Where(s => s.Synced > 0 || _looseQ.ContainsKey(s.Size)))
            {
                var tb = Ui.Input(70, "0", _looseQ.GetValueOrDefault(s.Size, "")); tb.HorizontalContentAlignment = HorizontalAlignment.Right;
                var z = s.Size; tb.TextChanged += (_, _) => _looseQ[z] = tb.Text ?? "";
                w.Children.Add(new StackPanel { Margin = new Thickness(0, 0, 10, 6), Children = { new TextBlock { Text = s.Size, Foreground = Ui.Muted, FontSize = 12.5 }, tb,
                    new TextBlock { Text = $"tồn {Ui.N(s.Synced)}", FontSize = 11.5, Foreground = Ui.Muted } } });
            }
            looseBox = Ui.Col(Ui.Banner("Xuất lẻ bộ chưa đóng thùng (ngoại lệ): khi bấm Xuất kho sẽ hỏi lý do và PIN quản lý.", "warn"),
                w.Children.Count == 0 ? Ui.Hint("Không có tồn đồng bộ để xuất lẻ.") : w);
        }

        var actions = Ui.ActionBar(preview,
                Ui.BtnAsync("Xuất kho", async () =>
                {
                    var rows = Rows();
                    var loose = _loose ? _looseQ.Where(kv => !string.IsNullOrWhiteSpace(kv.Value)).Select(kv => new FgSizeSets(kv.Key, Ui.Dec(kv.Value, "số bộ size " + kv.Key))).Where(x => x.Sets != 0).ToList() : new();
                    Fg.S.ResolveShipRows(o, rows);   // kiểm tra trước khi hỏi PIN
                    string? reason = null;
                    if (loose.Count > 0 && (reason = await Dialog.ReasonAndPin("Xuất lẻ bộ chưa đóng thùng", $"Xuất lẻ {Fg.SetsText(loose)} bộ. Nhập lý do (vd. hàng mẫu) và PIN quản lý.")) is null) return;
                    var docNo = _no;
                    var sid = Fg.S.ShipRows(o, docNo, rows, loose, reason, _note, deliveryId: _dlv);
                    _rows.Clear(); _no = _note = ""; _looseQ.Clear(); _loose = false; _dlv = null; Reload();
                    FgDocRow Doc() => Fg.S.Docs(o, "OUT").First(d => d.Id == sid);
                    App.Main.StatusAction($"Đã xuất thành phẩm phiếu {docNo} cho {Fg.S.CustomerName(o)}.",
                        ("In phiếu (tiếng Việt)", () => Fg.Pdf(Doc(), FgVoucherPdf.Vi)), ("In phiếu (tiếng Nga)", () => Fg.Pdf(Doc(), FgVoucherPdf.Ru)),
                        ("Packing list", () => Fg.Packing(o, FgVoucherPdf.Vi, Doc())));
                }, primary: true),
                Ui.Btn(_loose ? "Bỏ xuất lẻ" : "Xuất lẻ bộ chưa đóng thùng…", () => { _loose = !_loose; _looseQ.Clear(); Reload(); }));
        var form = Ui.Form($"Phiếu xuất thành phẩm · {_no}", "Đang lập", "muted", actions,
            Ui.Section("Thông tin phiếu",
            Ui.Row(Ui.Label("Đơn hàng", true), orderBox, Ui.Label("Nơi nhận (khách hàng)"), customer, Ui.Label("Số phiếu", true), no, Ui.Label("Ghi chú"), note),
            dlvBox),
            Ui.Section("Thùng / kiện xuất",
            Ui.Hint(readyText),
            ready.Count == 0 ? null : rowsUi,
            looseBox));
        return Ui.Col(form, Ui.Card("Phiếu xuất thành phẩm của đơn", Fg.DocList(o, "OUT", Reload)));
    }
}
