using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

/// <summary>Nhập thành phẩm từ nơi nhận NPL: lưới chủng loại × size, không vượt số đã cấp.</summary>
public sealed class FgReceiptScreen : Screen
{
    public override bool Wider => true;
    public override string Title => "Nhập thành phẩm";
    public override string Subtitle => Edition.IsLite ? "Nhập theo nơi giao, chủng loại, size. Lũy kế cả đơn không vượt số lượng đơn của từng chủng loại × size; nhập vượt cần lý do + PIN quản lý. Phần còn thiếu hiện ở Tiến độ đóng gói."
        : "Nhập theo nơi xuất (nơi đã nhận NPL của đơn), chủng loại, size. Mỗi ô hiện số còn phải nộp theo NPL đã cấp; nộp vượt số đã cấp, hoặc nhập từ nơi chưa nhận NPL của đơn (nguồn khác: làm hộ, gia công), cần lý do + PIN quản lý.";
    long? _order, _place; string _no = "", _note = "";
    readonly Dictionary<(string, string), string> _q = new();

    public FgReceiptScreen(long? orderId = null) { _order = orderId; }

    protected override Control Build()
    {
        var (orderBox, oid) = Fg.OrderBox(_order, v => { _order = v; _place = null; _q.Clear(); Reload(); });
        _order = oid;
        if (_order is not long o) return new WorkPage(Title, null, null, "", Subtitle, null, null, null, Ui.Banner("Không có đơn đang mở.", "warn"));
        var lite = Edition.IsLite;
        var sources = lite ? X.Q.Places(forFrom: true, activeOnly: true).Select(x => new FgSource(x.Id, x.Name, 0, 0)).Prepend(new FgSource(0, "(không ghi nơi giao)", 0, 0)).ToList() : Fg.S.Sources(o);
        var otherIds = new HashSet<long>();
        if (!lite && sources.Count > 0)
        {   // nơi chưa nhận NPL của đơn (làm hộ, gia công…): nhập được, cần quản lý duyệt
            var others = X.Q.Places(forFrom: false, activeOnly: true).Where(x => sources.All(sx => sx.PlaceId != x.Id)).ToList();
            foreach (var x in others) otherIds.Add(x.Id);
            sources = sources.Concat(others.Select(x => new FgSource(x.Id, x.Name, 0, 0))).ToList();
        }
        if (sources.Count == 0)
            return new WorkPage(Title, null, null, "", Subtitle, null, Ui.Row(Ui.Label("Đơn hàng"), orderBox), null,
                Ui.Empty("Đơn chưa cấp NPL khâu Sản xuất (hoặc Cắt) cho nơi nhận nào – chưa có thành phẩm để nhập.", "box"));
        if (_place is null || sources.All(s => s.PlaceId != _place)) _place = lite ? sources.Skip(1).FirstOrDefault()?.PlaceId ?? 0 : (sources.FirstOrDefault(s => s.Remaining > 0) ?? sources[0]).PlaceId;
        var p = _place!.Value;
        long? placeArg = lite && p == 0 ? null : p;
        if (_no.Length == 0) _no = X.Q.NextNo("NTP");
        var placeBox = Ui.Combo(sources.Select(s => new Opt<long?>(lite ? s.Place : otherIds.Contains(s.PlaceId) ? $"{s.Place} (nguồn khác – cần duyệt)" : $"{s.Place} – còn {Ui.N(s.Remaining)} / {Ui.N(s.Issued)} chiếc", s.PlaceId)), _place, 320, v => { _place = v; if (!lite) _q.Clear(); Reload(); });
        var no = Ui.Input(120, "Số phiếu", _no); no.TextChanged += (_, _) => _no = no.Text ?? "";
        var note = Ui.Input(210, "Ghi chú (không bắt buộc)", _note); note.TextChanged += (_, _) => _note = note.Text ?? "";

        var otherSrc = !lite && otherIds.Contains(p);
        var cells = otherSrc
            ? Fg.S.OrderedPieces(o).Where(kv => kv.Value > 0).Select(kv => new FgReceiptCell(kv.Key.v, kv.Key.s, 0, 0)).ToList()   // nguồn khác: mọi ô của đơn
            : Fg.S.ReceiptCells(o, placeArg);
        // Chỉ chủng loại và size kho NPL đã cấp cho nơi này (đang hoạt động); trần = số đã cấp
        var vars = Fg.S.Variants(o).Where(v => cells.Any(c => c.Variant == v.Code && (c.Issued > 0 || otherSrc))).ToList();
        var sizes = Fg.S.Sizes(o).Select(s => s.Size).Where(z => cells.Any(c => c.Size == z && (c.Issued > 0 || otherSrc))).ToList();
        var vsz = Fg.S.VariantSizes(o);
        var grid = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        foreach (var _ in sizes) grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        void Put(Control c, int r, int col) { c.Margin = new Thickness(0, 3, 10, 3); while (grid.RowDefinitions.Count <= r) grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto)); Grid.SetRow(c, r); Grid.SetColumn(c, col); grid.Children.Add(c); }
        TextBlock H(string t) => new() { Text = t, Foreground = Ui.Muted, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        Put(H("Chủng loại \\ Size"), 0, 0);
        for (var j = 0; j < sizes.Count; j++) Put(H(sizes[j]), 0, j + 1);
        Put(H("Cộng (chiếc)"), 0, sizes.Count + 1);
        var totals = new List<TextBlock>();
        var grand = new TextBlock { FontWeight = FontWeight.Bold, Foreground = Ui.Navy };
        decimal V((string, string) k) => Num.TryDec(_q.GetValueOrDefault(k, ""), out var d) ? d : 0;
        // dòng "Tổng sản phẩm" theo size (như lưới cấp phát) – thấy ngay mỗi size nhập bao nhiêu chiếc
        TextBlock Tot() => new() { FontWeight = FontWeight.Bold, Foreground = Ui.Navy, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        var sizeTotals = sizes.Select(_ => Tot()).ToList(); var allTotal = Tot();
        void Sum()
        {
            for (var i = 0; i < vars.Count; i++) totals[i].Text = Ui.N(sizes.Sum(z => V((vars[i].Code, z))));
            for (var j = 0; j < sizes.Count; j++) sizeTotals[j].Text = Ui.N(vars.Sum(v => V((v.Code, sizes[j]))));
            allTotal.Text = Ui.N(_q.Keys.Sum(V));
            grand.Text = $"Tổng nhập: {Ui.N(_q.Keys.Sum(V))} chiếc";
        }
        for (var i = 0; i < vars.Count; i++)
        {
            var v = vars[i];
            Put(new TextBlock { Text = $"{v.Code} – {v.Name}", VerticalAlignment = VerticalAlignment.Center, Foreground = Ui.Ink }, i + 1, 0);
            for (var j = 0; j < sizes.Count; j++)
            {
                var c = cells.FirstOrDefault(x => x.Variant == v.Code && x.Size == sizes[j]);
                var k = (v.Code, sizes[j]);
                if (c is null || (c.Issued == 0 && !otherSrc)) { Put(new TextBlock { Text = "–", Foreground = Ui.Muted, HorizontalAlignment = HorizontalAlignment.Center }, i + 1, j + 1); continue; }
                var tb = Ui.Input(84, "0", _q.GetValueOrDefault(k, "")); tb.HorizontalContentAlignment = HorizontalAlignment.Right;
                var hint = new TextBlock { FontSize = 11.5 };
                void Hint()
                {
                    var over = V(k) > c.Remaining;
                    hint.Text = otherSrc ? "nguồn khác" : over ? (lite ? $"vượt đơn! còn {Ui.N(Math.Max(0, c.Remaining))}" : $"vượt! còn {Ui.N(c.Remaining)}") : c.Remaining > 0 ? $"còn {Ui.N(c.Remaining)}/{Ui.N(c.Issued)}" : "đã đủ";
                    hint.Foreground = over ? Ui.Bad : c.Remaining > 0 ? Ui.Muted : Ui.Ok;
                }
                Hint();
                tb.TextChanged += (_, _) => { _q[k] = tb.Text ?? ""; Sum(); Hint(); };
                ToolTip.SetTip(tb, $"{v.Code} size {sizes[j]}" + (vsz.TryGetValue(k, out var s1) ? $" (size chủng loại {s1})" : "") + (lite ? $": đơn {Ui.N(c.Issued)}, đã nhập (cả đơn) {Ui.N(c.Received)}" : $": đã cấp {Ui.N(c.Issued)}, đã nhập {Ui.N(c.Received)}"));
                var head = vsz.TryGetValue(k, out var s2) ? new TextBlock { Text = $"({s2})", FontSize = 11, Foreground = Ui.Muted } : null;
                var cell = new StackPanel(); if (head is not null) cell.Children.Add(head); cell.Children.Add(tb); cell.Children.Add(hint);
                Put(cell, i + 1, j + 1);
            }
            var t = new TextBlock { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            totals.Add(t); Put(t, i + 1, sizes.Count + 1);
        }
        if (vars.Count > 1)
        {
            Put(new TextBlock { Text = "Tổng sản phẩm", FontWeight = FontWeight.SemiBold, Foreground = Ui.Navy, VerticalAlignment = VerticalAlignment.Center }, vars.Count + 1, 0);
            for (var j = 0; j < sizes.Count; j++) { sizeTotals[j].Margin = new Thickness(0, 0, 6, 0); Put(sizeTotals[j], vars.Count + 1, j + 1); }
            Put(allTotal, vars.Count + 1, sizes.Count + 1);
        }
        Sum();
        var left = cells.Sum(c => c.Remaining);
        var actions = Ui.ActionBar(grand,
                Ui.Btn("Điền đủ phần còn lại", () =>
                {
                    var rest = cells.Where(c => c.Remaining > 0).ToList();
                    foreach (var c in rest) _q[(c.Variant, c.Size)] = Ui.N(c.Remaining);
                    Reload();
                    App.Main.Status(rest.Count > 0 ? $"Đã điền phần còn lại: {Ui.N(rest.Sum(c => c.Remaining))} chiếc – kiểm tra rồi bấm Nhập kho."
                        : lite ? "Đơn đã nhập đủ số lượng đặt – không còn phần nào để điền." : "Nơi này đã nhập đủ số tương ứng NPL đã cấp – không còn phần nào để điền.", rest.Count > 0 ? "ok" : "muted");
                }),
                Ui.BtnAsync("Nhập kho", async () =>
                {
                    var lines = _q.Where(kv => !string.IsNullOrWhiteSpace(kv.Value)).Select(kv => new FgLineInput(kv.Key.Item1, kv.Key.Item2, Ui.Dec(kv.Value, $"số lượng {kv.Key.Item1} size {kv.Key.Item2}"))).ToList();
                    long rid;
                    try { rid = Fg.S.Receive(o, placeArg, lines, _no, _note); }
                    catch (FgOverOrderException ex)
                    {   // nhập vượt số lượng đơn (Lite) / vượt số NPL đã cấp, nguồn khác (bản đầy đủ) – quản lý duyệt
                        if (await Dialog.ReasonAndPin(lite ? "Nhập vượt số lượng đơn" : otherSrc ? "Nhập thành phẩm từ nguồn khác" : "Nhập vượt số NPL đã cấp", ex.Message + "\n\nVẫn nhập: nhập lý do và PIN quản lý.") is not string r) return;
                        rid = Fg.S.Receive(o, placeArg, lines, _no, _note, r);
                    }
                    var rno = _no;
                    _q.Clear(); _no = ""; _note = "";
                    if (!lite && !otherSrc && Fg.S.ReceiptCells(o, placeArg).All(c => c.Remaining <= 0)) _place = null;   // nơi này đã nộp đủ → chuyển sang nơi còn phải nộp
                    Reload();
                    App.Main.StatusAction($"Đã nhập thành phẩm phiếu {rno}.", ("In phiếu vừa nhập", () => Fg.Pdf(Fg.S.Docs(o, "IN").First(d => d.Id == rid), FgVoucherPdf.Vi)));
                }, primary: true));
        return new WorkPage(Title, _no, "Đang lập", "muted", Subtitle, null,
            Ui.Row(Ui.Label("Đơn hàng", true), orderBox, Ui.Label(lite ? "Nơi giao" : "Nơi xuất (nơi đã nhận NPL)", true), placeBox, Ui.Label("Số phiếu", true), no, Ui.Label("Ghi chú"), note), actions,
            WorkPage.Panel("Số lượng nhập theo chủng loại × size", Ui.Hint("ô trống = không nhập"),
                left <= 0 ? Ui.Banner(lite ? "Đơn đã nhập đủ số lượng đặt (nhập thêm là vượt đơn: cần lý do + PIN quản lý)." : "Nơi này đã nhập đủ số thành phẩm tương ứng số NPL đã cấp.", "ok") : null,
                new ScrollViewer { Content = grid, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled }),
            Ui.Card("Phiếu nhập thành phẩm của đơn", Fg.DocList(o, "IN", Reload)));
    }
}
