using Avalonia.Controls;
using Avalonia.Layout;
using QuanLyNPL.Core;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

internal static class Keys
{
    /// <summary>Các nơi nhận đã có sổ cân đối (đã nhận NPL) của đơn.</summary>
    public static List<Opt<long?>> ForOrder(long orderId) =>
        App.X.Issue.LedgerKeys(orderId).Where(k => k.place is not null).GroupBy(k => k.place).Select(g => new Opt<long?>(g.First().placeName, g.Key)).ToList();
    public static List<Opt<long?>> Receivers() => App.X.Q.Places(forFrom: false, activeOnly: true).Select(p => new Opt<long?>($"{p.Code} – {p.Name}", p.Id)).ToList();
}

public sealed class IssueScreen : Screen
{
    public override string Title => "Cấp phát cho tổ";
    public override string Subtitle => "Chọn nơi nhận → loại BOM, chủng loại tự theo lần cấp trước, số bộ tự điền phần còn lại → Cấp ngay. Hệ thống tính NPL theo BOM, đề xuất = nhu cầu − số dư của đúng nơi nhận, và chặn cấp vượt đơn ở từng size.";
    long? _order; long? _place; DocRow? _sel;
    readonly HashSet<string> _types = new() { IssueScopes.ToCat };
    HashSet<string>? _vars;                                   // null = tất cả chủng loại (mặc định cấp theo bộ)
    readonly Dictionary<string, string> _actual = new();
    readonly Dictionary<string, string> _qty = new();

    public IssueScreen(long? orderId = null, long? docId = null)
    {
        _order = orderId;
        if (docId is long d) _sel = X.Q.Docs("OUT").FirstOrDefault(x => x.Id == d);
    }

    protected override Control Build()
    {
        var orders = Opts.Orders();
        if (_order is null || orders.All(o => o.Value != _order)) _order = Opts.DefaultOrder(orders);
        var orderCb = Ui.Combo(orders, _order, 380, v => { _order = v; Opts.WorkingOrder = v; _sel = null; _vars = null; _actual.Clear(); _qty.Clear(); Reload(); });
        if (_order is null) return Ui.Col(Ui.Row(Ui.Label("Đơn hàng"), orderCb), Ui.Banner("Không có đơn đang mở.", "warn"));
        var o = _order.Value;
        var places = Keys.Receivers();
        if (_place is null || places.All(p => p.Value != _place)) _place = places.FirstOrDefault()?.Value;
        var docs = X.Q.Docs("OUT", o).Where(d => d.Scope is not null && d.RefDocId is null).ToList();
        _sel = _sel is not null ? docs.FirstOrDefault(d => d.Id == _sel.Id) : docs.FirstOrDefault(d => d.Status == "DRAFT");
        // Phiếu nháp đang chọn hiện NGAY dưới ô đơn hàng (không phải cuộn tìm ô thực cấp)
        var draft = _sel is { Status: "DRAFT" } ? DraftCard(_sel) : null;
        return Ui.Col(
            Ui.Row(Ui.Label("Đơn hàng"), orderCb, Ui.Btn("Xem đơn & các chặng", () => OrderScreen.OpenDetail(o))),
            draft,
            places.Count == 0
                ? Ui.Banner("Chưa có nơi nhận. Khai báo ở Hệ thống › Nơi xuất / Nơi nhận (ví dụ Nhà cắt, Tổ may 1, Tổ hoàn thiện).", "warn")
                : NewCard(o, places),
            Ui.Card("Phiếu cấp phát của đơn", Ui.SearchList("issue-docs", docs, DocText.OrderCols, d => { if (d is not null && d.Id != _sel?.Id) { _sel = d; _actual.Clear(); Reload(); } }, 240, d => d.Id == _sel?.Id)),
            _sel is null || _sel.Status == "DRAFT" ? null
                : Ui.Card($"Phiếu {_sel.DocNo} – {_sel.IssuePlace} · {DocText.Scope(_sel.Scope)} – đã xác nhận", QtyLine(_sel.Id), DocText.PlacesAndPrint(_sel, Reload), SizeBox(_sel.Id), DocText.Lines(_sel.Id), CutBox(_sel.Id)));
    }

    /// <summary>Chi tiết cắt / cấp theo vị trí của phiếu (cũng in ở trang 2 của phiếu PDF).</summary>
    static Control? CutBox(long docId)
    {
        var cuts = App.X.Issue.CutList(docId);
        if (cuts.Count == 0) return null;
        var multi = cuts.Select(x => x.Variant).Distinct().Count() > 1;
        var rows = cuts.Select(r => new object?[] { r.Material, r.MaterialName, (multi ? r.Variant + " · " : "") + (r.Part.Length > 0 ? r.Part : "(chung)"), r.Spec, r.Products,
            r.PerQty is null ? "" : Ui.N(r.Pieces) + (r.Dim is decimal d ? $" × {Ui.N(d)} {r.DimUnit}" : ""), $"{Ui.N(r.Usage)} {r.Unit}", r.Sizes }).ToList();
        return new Expander
        {
            Header = $"Chi tiết cắt / cấp theo vị trí ({cuts.Count} dòng) – tổ cần cắt gì, bao nhiêu đoạn, dài bao nhiêu",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = Ui.Col(Ui.Table(new ReportTable("", Array.Empty<string>(), new[] { "Mã NPL", "Tên", "Vị trí", "Quy cách / SP", "Số SP", "Số đoạn / chiếc", "Tổng", "Theo size (số SP)" }, rows), maxHeight: 420),
                Ui.Hint("Theo định mức × số sản phẩm của phiếu, chưa gồm hao hụt. In phiếu (PDF) có trang 2 là bảng này để giao cho tổ."))
        };
    }

    /// <summary>Phạm vi cấp của phiếu (cả bộ / lẻ / gộp chủng loại).</summary>
    static Control? QtyLine(long docId)
    {
        var (scope, _) = IssueService.ScopeAndSets(App.X.C, docId);
        return scope.Length == 0 ? null : Ui.Row(Ui.Text("Phạm vi cấp:", Ui.Muted), Ui.Text(scope, Ui.Ink, true));
    }

    /// <summary>Khung riêng "Số bộ cấp theo size" của phiếu (không dồn một dòng chữ).</summary>
    static Control? SizeBox(long docId)
    {
        var (_, sets) = IssueService.ScopeAndSets(App.X.C, docId);
        return sets.Count == 0 ? null : Ui.Section("Số bộ cấp theo size", Ui.SizeGrid(sets));
    }

    bool _over, _cleared; string? _lastKey; long? _profileFor;
    string? _subFrom, _subTo; string _subQty = "", _subFactor = "1";

    /// <summary>Cấp NPL thay thế khi thiếu NPL gốc (vd. thiếu khóa 61 cm → cấp khóa 64 cm): sổ cân đối ghi vào NPL gốc theo hệ số.</summary>
    Control SubstBox(DocRow d, List<DocLineRow> lines)
    {
        var subs = X.Q.Substitutes(d.Id);
        var custId = X.Q.Customers().FirstOrDefault(c => c.Code == d.CustomerCode)?.Id;
        var from = Ui.Combo(lines.Select(l => new Opt<string>($"{l.Material} – {l.MaterialName}", l.Material)).ToList(), _subFrom, 260, v => _subFrom = v);
        var to = Ui.Combo(Opts.Materials(custId), _subTo, 260, v => _subTo = v);
        var qty = Ui.Input(90, "SL thay thế", _subQty); qty.TextChanged += (_, _) => _subQty = qty.Text ?? "";
        var factor = Ui.Input(70, "1", _subFactor); factor.TextChanged += (_, _) => _subFactor = factor.Text ?? "";
        var col = Ui.Col(
            Ui.Row(Ui.Label("NPL thiếu (gốc)"), from, Ui.Label("Cấp thay bằng"), to, Ui.Label("Số lượng"), qty, Ui.Label("1 đv thay thế = ? đv gốc"), factor,
                Ui.Btn("Thêm NPL thay thế", () => Ui.Try(() =>
                {
                    X.Issue.AddSubstitute(d.Id, _subFrom ?? throw new BusinessException("Chọn NPL gốc."), _subTo ?? throw new BusinessException("Chọn NPL thay thế."),
                        Ui.Dec(_subQty, "số lượng thay thế"), Ui.Dec(string.IsNullOrWhiteSpace(_subFactor) ? "1" : _subFactor, "hệ số"));
                    _subQty = ""; _subFactor = "1"; Reload();
                }, "Đã thêm NPL thay thế – nhớ giảm thực cấp của NPL gốc tương ứng."))),
            Ui.Hint("Thực cấp NPL gốc nhập riêng ở bảng trên (thường giảm đúng phần đã thay). Sổ cân đối của tổ ghi phần thay thế vào NPL gốc theo hệ số; tồn kho trừ NPL thay thế. Phiếu in ghi rõ dòng thay thế."));
        foreach (var s in subs)
            col.Children.Add(Ui.Row(Ui.Text("• " + s.Text), Ui.Btn("Bỏ", () => Ui.Try(() => { X.Issue.RemoveSubstitute(d.Id, s.LineId); Reload(); }))));
        return new Expander { Header = subs.Count == 0 ? "Cấp NPL thay thế (khi thiếu NPL gốc)…" : $"Cấp NPL thay thế ({subs.Count} dòng)", IsExpanded = subs.Count > 0, HorizontalAlignment = HorizontalAlignment.Stretch, Content = col };
    }

    /// <summary>Hồ sơ nơi nhận: tự tích loại BOM và chủng loại nơi đó đã cấp lần gần nhất.</summary>
    void ApplyProfile(long o)
    {
        if (_place is not long p || _profileFor == p) return;
        _profileFor = p;
        var (types, vars) = X.Issue.Profile(p);
        if (types.Count == 0) return;
        _types.Clear(); foreach (var t in types) _types.Add(t);
        var orderVars = X.Issue.Variants(o).Select(v => v.Code).ToHashSet();
        var keep = vars.Where(orderVars.Contains).ToHashSet();
        _vars = keep.Count == 0 || orderVars.All(keep.Contains) ? null : keep;
    }

    Control NewCard(long o, List<Opt<long?>> places)
    {
        ApplyProfile(o);
        var types = IssueScopes.Types.Where(_types.Contains).ToList();
        var orderVars = X.Issue.Variants(o).Select(v => v.Code).ToList();
        var (variants, setOnly) = X.Issue.VariantsFor(o, types);              // mọi chủng loại + loại BOM còn thiếu
        var shown = variants.Select(v => v.Variant.Code).ToHashSet();
        var all = _vars is null || setOnly || shown.All(_vars.Contains);
        var vars = all ? shown : _vars!.Where(shown.Contains).ToHashSet();
        var typeRow = new WrapPanel();
        foreach (var t in IssueScopes.Types)
        {
            var cb = new CheckBox { Content = new TextBlock { Text = "BOM " + IssueScopes.Label(t) }, IsChecked = _types.Contains(t), Margin = new Avalonia.Thickness(0, 0, 18, 0) };
            cb.IsCheckedChanged += (_, _) => { if (cb.IsChecked == true) _types.Add(t); else _types.Remove(t); Reload(); };
            typeRow.Children.Add(cb);
        }
        var varRow = new WrapPanel();
        var allCb = new CheckBox { Content = new TextBlock { Text = "Cả bộ (tất cả)" }, IsChecked = all, IsEnabled = !setOnly, FontWeight = Avalonia.Media.FontWeight.SemiBold, Margin = new Avalonia.Thickness(0, 0, 18, 0) };
        allCb.IsCheckedChanged += (_, _) => { _vars = allCb.IsChecked == true ? null : new HashSet<string>(); Reload(); };
        varRow.Children.Add(allCb);
        foreach (var (v, missing) in variants)
        {
            var text = $"{v.Code} – {v.Name}" + (missing.Count > 0 ? $" ⚠ chưa có BOM {string.Join(", ", missing.Select(IssueScopes.Label))}" : "");
            var tbk = new TextBlock { Text = text }; if (missing.Count > 0) tbk.Foreground = Ui.Bad;
            var cb = new CheckBox { Content = tbk, IsChecked = vars.Contains(v.Code), IsEnabled = !setOnly, Margin = new Avalonia.Thickness(0, 0, 18, 0) };
            cb.IsCheckedChanged += (_, _) =>
            {
                var set = new HashSet<string>(vars);
                if (cb.IsChecked == true) set.Add(v.Code); else set.Remove(v.Code);
                _vars = shown.All(set.Contains) ? null : set; Reload();
            };
            varRow.Children.Add(cb);
        }
        var chosen = variants.Select(v => v.Variant.Code).Where(vars.Contains).ToList();
        var noBom = false;
        var mode = types.Count == 0 ? "Chưa tích loại BOM." : chosen.Count == 0 ? "Chưa tích chủng loại."
            : (types.Count == IssueScopes.Types.Length ? "Trọn gói A–Z (Tổ cắt + Sản xuất + Đóng gói)" : "BOM " + string.Join(" + ", types.Select(IssueScopes.Label)))
              + " · " + (all ? "cấp cả bộ" : chosen.Count == 1 ? "cấp lẻ chủng loại " + chosen[0] : $"cấp gộp {chosen.Count} chủng loại");
        var (cap, errs) = types.Count == 0 || chosen.Count == 0 || noBom ? (new List<SizeCapacity>(), new List<string>()) : X.Issue.Capacity(o, types, chosen);

        var capBy = cap.ToDictionary(c => c.Size);
        // Size thiếu dữ liệu BOM cho lựa chọn này: không tự điền; gõ số vào size đó thì cảnh báo ngay. Size không cấp thì không cảnh báo.
        var bomMissing = cap.Count == 0 ? new Dictionary<string, List<string>>() : X.Issue.MissingBySize(o, types, chosen);
        var (warnView, warnUpdate) = SizeMatrix.BomWarning(_qty, bomMissing, action: "Phiếu không lập được khi còn số bộ ở size này – bỏ số bộ size đó, hoặc khai báo BOM rồi cập nhật cấu hình đơn (Điều chỉnh đơn → áp dụng BOM mới nhất).");
        string CapHint(string sz) => bomMissing.ContainsKey(sz) ? "chưa có BOM" : $"còn {Ui.N(capBy[sz].MaxSets)}/{Ui.N(capBy[sz].OrderedSets)}";
        var orderItems = X.Cat.ProductSizeItems(X.Q.Orders().First(x => x.Id == o).ProductId).Where(i => capBy.ContainsKey(i.Code)).ToList();
        var grid = SizeMatrix.Build(orderItems, _qty, hint: CapHint, bad: sz => capBy[sz].MaxSets <= 0, changed: () => warnUpdate());
        List<OrderLine> Read() => _qty.Where(kv => !string.IsNullOrWhiteSpace(kv.Value) && cap.Any(c => c.Size == kv.Key))
            .Select(kv => new OrderLine(kv.Key, Ui.Dec(kv.Value, "số bộ size " + kv.Key))).Where(x => x.Sets != 0).ToList();
        // Đổi lựa chọn (nơi nhận / loại BOM / chủng loại) → tự điền số bộ = phần còn lại
        var key = $"{o}|{_place}|{string.Join(",", types)}|{string.Join(",", chosen)}";
        if (key != _lastKey) { _lastKey = key; _qty.Clear(); _cleared = false; }
        if (_qty.Count == 0 && !_cleared && cap.Count > 0) { foreach (var c0 in cap) _qty[c0.Size] = c0.MaxSets > 0 && !bomMissing.ContainsKey(c0.Size) ? Ui.N(c0.MaxSets) : ""; grid = Grid2(); warnUpdate(); }
        Control Grid2() => SizeMatrix.Build(orderItems, _qty, hint: CapHint, bad: sz => capBy[sz].MaxSets <= 0, changed: () => warnUpdate());
        var overCb = new CheckBox { Content = new TextBlock { Text = "Cấp vượt số lượng đơn (cần lý do + PIN quản lý)" }, IsChecked = _over };
        overCb.IsCheckedChanged += (_, _) => _over = overCb.IsChecked == true;
        async Task<string?> OverReason() => !_over ? null : await Dialog.ReasonAndPin("Cấp vượt số lượng đơn", "Phiếu này được phép cấp vượt số lượng còn lại của đơn. Nhập lý do và PIN quản lý.") is string r ? r : throw new OperationCanceledException();
        string Summary() => $"{X.Q.Places().First(x => x.Id == _place).Name} · {mode} · {Ui.N(Read().Sum(x => x.Sets))} bộ";
        string SummaryText() { try { return Summary(); } catch (BusinessException) { return mode; } }
        var summaryText = new TextBlock { Text = SummaryText(), Foreground = Ui.Navy, FontWeight = Avalonia.Media.FontWeight.SemiBold, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 520 };
        var actions = cap.Count == 0 ? null : Ui.ActionBar(summaryText,
                Ui.BtnAsync("Cấp ngay", async () =>
                {
                    var place = _place ?? throw new BusinessException("Chọn nơi nhận.");
                    string? over; try { over = await OverReason(); } catch (OperationCanceledException) { return; }
                    if (!await Dialog.Confirm("Cấp ngay", $"Cấp cho {Summary()}?\nHệ thống tính NPL theo BOM, thực cấp = đề xuất và xác nhận xuất kho luôn.\nCần cấp khác đề xuất thì dùng \"Lập phiếu nháp\".", "Cấp ngay")) return;
                    var no = X.Q.NextNo("PX");
                    try
                    {
                        var id = X.Issue.IssueNow(o, place, types, chosen, Read(), no, over,
                            d => X.Places.SetDocPlaces(d, X.Places.DefaultOutFrom == place ? null : X.Places.DefaultOutFrom, place));
                        _sel = X.Q.Docs("OUT", o).First(d => d.Id == id);
                        App.Main.StatusAction($"Đã cấp và xác nhận phiếu {no}.", ("In phiếu vừa cấp", () => DocText.Print(id)));
                    }
                    finally
                    {   // không xác nhận được thì mở luôn phiếu nháp vừa lập để sửa thực cấp
                        _qty.Clear(); _lastKey = null; _actual.Clear();
                        if (X.Q.Docs("OUT", o).FirstOrDefault(d => d.DocNo == no) is { } made) _sel = made;
                        Reload();
                    }
                }, primary: true),
                Ui.BtnAsync("Lập phiếu nháp", async () =>
                {
                    var place = _place ?? throw new BusinessException("Chọn nơi nhận.");
                    string? over; try { over = await OverReason(); } catch (OperationCanceledException) { return; }
                    var id = X.Issue.CreateIssueDraft(o, place, types, chosen, Read(), X.Q.NextNo("PX"), over);
                    X.Issue.SaveProfile(place, types, chosen);
                    X.Issue.FillActualFromSuggested(id);
                    X.Places.SetDocPlaces(id, X.Places.DefaultOutFrom == place ? null : X.Places.DefaultOutFrom, place);
                    _sel = X.Q.Docs("OUT", o).First(d => d.Id == id); _actual.Clear(); _qty.Clear(); _lastKey = null; Reload();
                    App.Main.Status("Đã lập phiếu nháp, thực cấp đã điền = đề xuất – sửa dòng cấp khác rồi Xác nhận xuất.", "ok");
                }),
                Ui.Btn("Xóa số lượng", () => { _qty.Clear(); _cleared = true; Reload(); }));
        return Ui.Form("Lập phiếu cấp", "Mới", "muted", actions,
            Ui.Section("Nơi nhận & phạm vi cấp",
            Ui.Row(Ui.Label("Nơi nhận", true), Ui.Combo(places, _place, 300, v => { _place = v; ApplyProfile(o); Reload(); }),
                _place is long pp && X.Issue.Profile(pp).types.Count > 0 ? Ui.Hint("Đã tự chọn loại BOM / chủng loại theo lần cấp trước của nơi này.") : null),
            Ui.Row(Ui.Label("Loại BOM", true), typeRow),
            Ui.Row(Ui.Label("Chủng loại", true), varRow),
            setOnly ? Ui.Hint("Có loại BOM khai báo theo bộ (ví dụ Đóng gói) nên phiếu này cấp cả bộ.") : null,
            types.Where(IssueScopes.Optional).Where(t => X.Issue.Objects(o, t).Count == 0).ToList() is { Count: > 0 } skip
                ? Ui.Hint($"Đơn không có BOM {string.Join(", ", skip.Select(IssueScopes.Label))} – bỏ qua (BOM Tổ cắt / Đóng gói không bắt buộc).") : null,
            Ui.Banner(mode, errs.Count > 0 || types.Count == 0 || chosen.Count == 0 || noBom ? "warn" : "ok"),
            errs.Count > 0 ? Ui.Banner("Không lập được phiếu:\n" + string.Join("\n", errs), "bad") : null),
            cap.Count == 0 ? null : Ui.Section("Số bộ cấp theo size",
            cap.Count == 0 ? null : Ui.Text(all ? "Số bộ cấp theo size:" : "Số lượng cấp theo size (tính theo bộ – mỗi chủng loại đã tích = số này × SL chủng loại/bộ):", Ui.Muted),
            cap.Count == 0 ? null : warnView,
            cap.Count == 0 ? null : grid,
            cap.Count == 0 ? null : overCb,
            Ui.Hint("Số bộ đã điền sẵn = phần còn lại; sửa ô nào cấp ít hơn. \"Cấp ngay\" lập + xác nhận trong một bước; \"Lập phiếu nháp\" khi cần sửa thực cấp. Chủng loại ⚠ chưa có BOM Sản xuất. BOM Tổ cắt / Đóng gói không bắt buộc: đơn không có thì bỏ qua. Size \"chưa có BOM\" không tự điền. Tích cả ba loại BOM = trọn gói A–Z.")));
    }

    Control DraftCard(DocRow d)
    {
        var order = X.Issue.MaterialOrder(d.Id);
        var lines = X.Q.DocLines(d.Id).OrderBy(l => order.IndexOf(l.Material) is var i && i >= 0 ? i : int.MaxValue).ThenBy(l => l.Material, StringComparer.Ordinal).ToList();   // theo thứ tự BOM
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("150,220,100,110,100,110,130,*"), RowDefinitions = new RowDefinitions() };
        var carry = X.Issue.CarryInfo(d.Id);
        // cột số (nhu cầu, dư / thiếu, đề xuất, tồn khả dụng): căn phải cả tiêu đề lẫn số liệu – dễ đối chiếu với ô thực cấp
        void Cell(Control c, int row, int col)
        {
            c.Margin = new Avalonia.Thickness(0, 2, 14, 2); Grid.SetRow(c, row); Grid.SetColumn(c, col); grid.Children.Add(c);
            if (col is >= 2 and <= 5) { c.HorizontalAlignment = HorizontalAlignment.Right; if (c is TextBlock tb) tb.TextAlignment = Avalonia.Media.TextAlignment.Right; }
        }
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        var hdr = new[] { "Mã NPL", "Tên", "Nhu cầu phiếu", "Dư / thiếu phiếu cũ", "Đề xuất", "Tồn khả dụng", "Thực cấp", "" };
        for (var i = 0; i < hdr.Length; i++) Cell(Ui.Text(hdr[i], Ui.Muted, true), 0, i);
        var r = 1;
        foreach (var l in lines)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            if (!_actual.ContainsKey(l.Material)) _actual[l.Material] = l.Entered ? Ui.N(l.Qty) : "";
            var avail = X.Stock.OnHand(l.Material) - X.Stock.ReservedForOthers(l.Material, d.OrderId);
            var tb = Ui.Input(110, "", _actual[l.Material]); tb.Classes.Add("issue-actual"); tb.HorizontalContentAlignment = HorizontalAlignment.Right;
            var mat = l.Material; tb.TextChanged += (_, _) => _actual[mat] = tb.Text ?? "";
            var ci = carry.GetValueOrDefault(l.Material);
            Cell(Ui.Text(l.Material), r, 0); Cell(Ui.Text(l.MaterialName), r, 1); Cell(Ui.Text(Ui.N(Math.Round(ci.demand, 2))), r, 2);
            Cell(Ui.Text(ci.previous == 0 ? "–" : (ci.previous > 0 ? "dư " : "thiếu ") + Ui.N(Math.Abs(Math.Round(ci.previous, 2))), ci.previous < 0 ? Ui.Warn : Ui.Muted), r, 3);
            Cell(Ui.Text(Ui.N(l.Suggested ?? 0)), r, 4);
            Cell(Ui.Text(Ui.N(avail), avail < (l.Suggested ?? 0) ? Ui.Bad : null), r, 5); Cell(tb, r, 6);
            var note = Ui.Text("", Ui.Warn);
            void Note()
            {
                var t = _actual.GetValueOrDefault(mat, "");
                decimal? v = null; try { if (!string.IsNullOrWhiteSpace(t)) v = Ui.Dec(t, "thực cấp"); } catch (BusinessException) { }
                note.Text = string.IsNullOrWhiteSpace(t) ? "chưa nhập" : v is null ? "không phải số" : v != (l.Suggested ?? 0) ? $"khác đề xuất {(v > l.Suggested ? "+" : "")}{Ui.N(v.Value - (l.Suggested ?? 0))}" : "";
            }
            tb.TextChanged += (_, _) => Note(); Note();
            Cell(note, r, 7);
            r++;
        }
        List<string> SaveActual()
        {
            var warns = new List<string>();
            foreach (var (m, v) in _actual.Where(kv => !string.IsNullOrWhiteSpace(kv.Value)))
                warns.AddRange(X.Issue.SetActual(d.Id, m, Ui.Dec(v, "thực cấp " + m)));
            return warns;
        }
        var draftSummary = new TextBlock { Text = $"{lines.Count} mã NPL · nơi nhận {d.IssuePlace} – nhập thực cấp rồi Xác nhận xuất", Foreground = Ui.Navy, FontWeight = Avalonia.Media.FontWeight.SemiBold, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 460 };
        var card = Ui.Form($"Phiếu nháp {d.DocNo} · {d.IssuePlace} · {DocText.Scope(d.Scope)}", "Nháp – chưa ghi sổ", "warn", Ui.ActionBar(draftSummary,
                Ui.Btn("Thực cấp = đề xuất", () =>
                {
                    foreach (var l in lines) _actual[l.Material] = Ui.N(l.Suggested ?? 0);
                    Reload(); App.Main.Status("Đã điền thực cấp bằng đề xuất – sửa dòng nào cấp khác rồi Xác nhận xuất.", "ok");
                }),
                Ui.BtnAsync("Lưu thực cấp", async () =>
                {
                    var w = SaveActual(); Reload();
                    if (w.Count > 0) await Dialog.Info("Cảnh báo", string.Join("\n", w)); else App.Main.Status("Đã lưu thực cấp.", "ok");
                }),
                Ui.BtnAsync("Xác nhận xuất", async () =>
                {
                    var w = SaveActual();
                    var msg = $"Xác nhận phiếu {d.DocNo} cho {d.IssuePlace}? Hệ thống trừ tồn, ghi số lượng đã cấp theo size và ghi sổ cân đối của nơi nhận này. Không sửa được sau khi xác nhận." + (w.Count > 0 ? "\n\nCảnh báo:\n" + string.Join("\n", w) : "");
                    if (!await Dialog.Confirm("Xác nhận xuất", msg, "Xác nhận")) { Reload(); return; }
                    X.Stock.Confirm(d.Id); _actual.Clear(); Reload();
                    var did = d.Id; App.Main.StatusAction($"Đã xác nhận xuất kho phiếu {d.DocNo}.", ("In phiếu vừa xuất", () => DocText.Print(did)));
                }, primary: true),
                Ui.BtnAsync("Hủy phiếu nháp", async () =>
                {
                    if (!await Dialog.Confirm("Hủy phiếu nháp", $"Hủy phiếu nháp {d.DocNo}? Số lượng trên phiếu được trả lại phần còn cấp.", "Hủy phiếu", danger: true)) return;
                    X.Stock.DeleteDraft(d.Id, "Hủy phiếu xuất nháp"); _sel = null; _actual.Clear(); Reload();
                }, danger: true)),
            Ui.Section("Thông tin phiếu", QtyLine(d.Id), DocText.PlacesAndPrint(d, Reload)), SizeBox(d.Id),
            Ui.Section("NPL cấp – nhập thực cấp", grid), SubstBox(d, lines), CutBox(d.Id));
        card.BorderBrush = Ui.Teal; card.BorderThickness = new Avalonia.Thickness(1.5);   // phiếu đang làm dở: viền chỉ teal
        return card;
    }
}

public sealed class ReturnScreen : Screen
{
    public enum Prefill { None, Surplus, Shortage }
    public const string ScreenTitle = "Trả NPL & cấp bổ sung";
    public override string Title => ScreenTitle;
    public override string Subtitle => "Trả: nơi nhận trả NPL về kho – tăng tồn và giảm lượng đã cấp của ĐÚNG nơi nhận đó. Cấp bổ sung chỉ cần chọn tổ / nơi nhận: Bù thiếu tính vào cân đối; Cấp thêm ngoài định mức (hỏng, mất…) cần lý do + PIN quản lý, được cộng vào quyết toán của tổ nhưng không làm tổ dư / thiếu. Dùng nút \"Nạp phần đang dư / đang thiếu\" để lấy số từ sổ cân đối, không phải gõ lại.";
    long? _order; long? _key; long? _supPlace; SupplementKind _kind = SupplementKind.BuThieu; DocRow? _sel;
    readonly List<LineState> _ret = new(), _sup = new();

    public ReturnScreen(long? orderId = null, long? placeId = null, Prefill prefill = Prefill.None, long? docId = null)
    {
        _order = orderId; _key = placeId;
        if (docId is long d) _sel = X.Q.Docs().FirstOrDefault(x => x.Id == d);
        if (orderId is long o && placeId is long p)
        {
            if (prefill == Prefill.Surplus) LoadBalance(_ret, o, p, surplus: true);
            if (prefill == Prefill.Shortage)
            {
                _supPlace = p;
                _kind = SupplementKind.BuThieu;
                LoadBalance(_sup, o, p, surplus: false);
            }
        }
    }

    /// <summary>Nạp số dư dương (phần dư) hoặc âm (phần thiếu) của nơi nhận từ sổ cân đối vào bảng dòng.</summary>
    static void LoadBalance(List<LineState> lines, long orderId, long placeId, bool surplus)
    {
        lines.Clear();
        lines.AddRange(App.X.Issue.Settlement(orderId).Where(s => s.PlaceId == placeId && (surplus ? s.Due > 0 : s.Due < 0))
            .Select(s => new LineState { Mat = s.Material, Qty = Ui.N(Math.Abs(s.Due)) }));
    }

    Control Balances(long orderId, long? placeId)
    {
        if (placeId is null) return Ui.Hint("Chọn nơi nhận để xem số dư.");
        var rows = X.Issue.Settlement(orderId).Where(s => s.PlaceId == placeId && s.Due != 0).ToList();
        return rows.Count == 0 ? Ui.Text("Nơi nhận này đang cân đối (không dư, không thiếu).", Ui.Ok)
            : Ui.Text("Số dư hiện tại: " + string.Join(" · ", rows.Select(s => $"{s.Material} {(s.Due > 0 ? "dư" : "thiếu")} {Ui.N(Math.Abs(s.Due))} {s.Unit}")), Ui.Warn, true);
    }

    protected override Control Build()
    {
        var orders = Opts.Orders();
        if (_order is null || orders.All(o => o.Value != _order)) _order = Opts.DefaultOrder(orders);
        var orderCb = Ui.Combo(orders, _order, 380, v => { _order = v; Opts.WorkingOrder = v; _sel = null; _supPlace = null; _key = null; _ret.Clear(); _sup.Clear(); Reload(); });
        if (_order is null) return Ui.Col(Ui.Row(Ui.Label("Đơn hàng"), orderCb), Ui.Banner("Không có đơn đang mở.", "warn"));
        var o = X.Q.Orders().First(x => x.Id == _order);
        var mats = Opts.Materials(o.CustomerId);
        var keys = Keys.ForOrder(o.Id);
        if (_key is null || keys.All(k => k.Value != _key)) _key = keys.FirstOrDefault()?.Value;
        var supPlaces = X.Issue.IssuedPlaces(o.Id);
        if (_supPlace is null || supPlaces.All(p => p.Id != _supPlace)) _supPlace = supPlaces.Select(p => (long?)p.Id).FirstOrDefault();
        var docs = X.Q.Docs(null, o.Id).Where(d => d.Type == "RETURN" || (d.Type == "OUT" && d.RefDocId is not null)).ToList();
        if (_sel is not null) _sel = docs.FirstOrDefault(d => d.Id == _sel.Id);
        var kindRow = new WrapPanel();
        var grp_bk = Ui.Group("bk");
        foreach (var (k, label) in new[] { (SupplementKind.BuThieu, "Bù thiếu (tính vào cân đối)"), (SupplementKind.BuHaoHut, "Cấp thêm ngoài định mức (hỏng, mất…)") })
        {
            var rb = new RadioButton { Content = label, GroupName = grp_bk, IsChecked = _kind == k, Margin = new Avalonia.Thickness(0, 0, 16, 0) };
            rb.IsCheckedChanged += (_, _) => { if (rb.IsChecked == true) _kind = k; };
            kindRow.Children.Add(rb);
        }
        var selCard = _sel is null ? null : Ui.Card($"{DocText.Type(_sel)} {_sel.DocNo} – {_sel.IssuePlace} · {DocText.Status(_sel.Status)}", DocText.PlacesAndPrint(_sel, Reload), DocText.Lines(_sel.Id),
                _sel.Status != "DRAFT" ? null : Ui.Row(
                    Ui.BtnAsync("Xác nhận", async () =>
                    {
                        if (!await Dialog.Confirm("Xác nhận phiếu", $"Xác nhận {DocText.Type(_sel)} {_sel.DocNo}? Không sửa được sau khi xác nhận.", "Xác nhận")) return;
                        X.Stock.Confirm(_sel.Id); App.Main.Status("Đã xác nhận phiếu.", "ok"); Reload();
                    }, primary: true),
                    Ui.BtnAsync("Hủy phiếu nháp", async () =>
                    {
                        if (!await Dialog.Confirm("Hủy phiếu nháp", $"Hủy phiếu nháp {_sel.DocNo}?", "Hủy phiếu", danger: true)) return;
                        X.Stock.DeleteDraft(_sel.Id, "Hủy phiếu nháp"); _sel = null; Reload();
                    }, danger: true)));
        if (selCard is not null) Ui.FocusLater(selCard);
        return Ui.Col(
            Ui.Row(Ui.Label("Đơn hàng"), orderCb),
            selCard is not null && _sel!.Status == "DRAFT" ? selCard : null,
            Ui.Sheet("Phiếu trả NPL", "Trả về kho", "muted",
                keys.Count == 0 ? Ui.Hint("Chưa có nơi nhận nào nhận NPL của đơn.") : Ui.Row(Ui.Label("Nơi nhận trả"), Ui.Combo(keys, _key, 420, v => { _key = v; _ret.Clear(); Reload(); }),
                    Ui.Btn("Nạp phần đang dư của nơi nhận", () => { if (_key is long p) { LoadBalance(_ret, o.Id, p, true); Reload(); } })),
                keys.Count == 0 ? null : Balances(o.Id, _key),
                new LinesEditor(_ret, mats, "Số lượng trả").View,
                Ui.Row(Ui.Btn("Tạo phiếu trả nháp", () => Ui.Try(() =>
                {
                    var place = _key ?? throw new BusinessException("Chọn nơi nhận.");
                    var id = X.Issue.CreateReturn(o.Id, place, X.Q.NextNo("TR"), LinesEditor.Read(_ret, "số lượng trả"));
                    X.Places.SetDocPlaces(id, place, X.Places.DefaultInTo == place ? null : X.Places.DefaultInTo);
                    _ret.Clear(); _sel = X.Q.Docs(null, o.Id).First(d => d.Id == id); Reload();
                }, "Đã tạo phiếu trả nháp – kiểm tra rồi bấm Xác nhận."), primary: true))),
            Ui.Sheet("Phiếu cấp bổ sung", "Bù thiếu / thay hỏng", "warn",
                supPlaces.Count == 0 ? Ui.Hint("Đơn chưa có tổ / nơi nhận nào nhận cấp phát (đã xác nhận) để cấp bổ sung.") :
                Ui.Row(Ui.Label("Tổ / nơi nhận"), Ui.Combo(supPlaces.Select(p => new Opt<long?>(p.Name, p.Id)), _supPlace, 380, v => { _supPlace = v; _sup.Clear(); Reload(); }),
                    Ui.Btn("Nạp phần đang thiếu của nơi nhận", () => { if (_supPlace is long p) { _kind = SupplementKind.BuThieu; LoadBalance(_sup, o.Id, p, false); Reload(); } })),
                supPlaces.Count == 0 ? null : Balances(o.Id, _supPlace),
                supPlaces.Count == 0 ? null : kindRow,
                supPlaces.Count == 0 ? null : new LinesEditor(_sup, mats, "Số lượng").View,
                supPlaces.Count == 0 ? null : Ui.Row(Ui.BtnAsync("Tạo phiếu cấp bổ sung nháp", async () =>
                {
                    var place = _supPlace ?? throw new BusinessException("Chọn tổ / nơi nhận.");
                    var lines = LinesEditor.Read(_sup, "số lượng");
                    var w = X.Issue.SupplementWarningsForPlace(o.Id, place, lines, _kind);
                    if (w.Count > 0 && !await Dialog.Confirm("Cảnh báo cấp bổ sung", string.Join("\n", w) + "\n\nVẫn lập phiếu?", "Vẫn lập phiếu")) return;
                    string? reason = null;
                    if (_kind == SupplementKind.BuHaoHut && (reason = await Dialog.ExtraIssueReason(
                        "Cấp thêm ngoài định mức: được cộng vào quyết toán của tổ nhưng KHÔNG làm tổ dư / thiếu so với định mức. Chọn lý do và nhập PIN quản lý.")) is null) return;
                    var src = X.Issue.LatestIssueDoc(o.Id, place)!.Value;
                    var id = X.Issue.CreateSupplementForPlace(o.Id, place, X.Q.NextNo("XB"), lines, _kind, reason);
                    var srcD = X.Q.Docs().First(x => x.Id == src);
                    X.Places.SetDocPlaces(id, srcD.FromPlaceId ?? X.Places.DefaultOutFrom, srcD.ToPlaceId ?? srcD.IssuePlaceId);
                    _sup.Clear(); _sel = X.Q.Docs(null, o.Id).First(d => d.Id == id); Reload();
                    App.Main.Status("Đã tạo phiếu cấp bổ sung nháp – kiểm tra rồi bấm Xác nhận.", "ok");
                }, primary: true))),
            Ui.Card("Phiếu trả / cấp bổ sung của đơn", Ui.SearchList("return-docs", docs, DocText.OrderCols, d => { if (d is not null && d.Id != _sel?.Id) { _sel = d; Reload(); } }, 240, d => d.Id == _sel?.Id)),
            selCard is not null && _sel!.Status != "DRAFT" ? selCard : null);
    }
}

public sealed class SurplusScreen : Screen
{
    public override string Title => "Điều chuyển NPL dư";
    public override string Subtitle => "Chuyển NPL đang DƯ ở một nơi nhận sang nơi nhận khác hoặc đơn khác cùng khách hàng (NPL đã ở xưởng, không qua kho). Chỉ chuyển trong phạm vi số dư; ghi sổ cân đối cả hai phía. Đây là cách duy nhất để dùng phần dư của tổ này cho tổ khác.";
    long? _order; int _row = -1; long? _toOrder; long? _toPlace; string _qty = "", _reason = "";

    public SurplusScreen(long? orderId = null) { _order = orderId; }

    protected override Control Build()
    {
        var orders = Opts.Orders();
        if (_order is null || orders.All(o => o.Value != _order)) _order = Opts.DefaultOrder(orders);
        var orderCb = Ui.Combo(orders, _order, 380, v => { _order = v; Opts.WorkingOrder = v; _row = -1; _toOrder = null; _toPlace = null; Reload(); });
        if (_order is null) return Ui.Col(Ui.Row(Ui.Label("Đơn hàng"), orderCb), Ui.Banner("Không có đơn đang mở.", "warn"));
        var o = X.Q.Orders().First(x => x.Id == _order);
        var surplus = X.Issue.Surpluses(o.Id);
        var rows = surplus.Select((s, i) => (s, i)).ToList();
        var sameCust = X.Q.Orders(o.CustomerId, "OPEN").Select(x => new Opt<long?>($"{x.No} – {x.ProductCode}", x.Id)).ToList();
        if (_toOrder is null || sameCust.All(x => x.Value != _toOrder)) _toOrder = o.Id;   // đơn nhận phải cùng khách hàng với đơn nguồn
        var from = _row >= 0 && _row < surplus.Count ? surplus[_row] : default;
        var places = Keys.Receivers();
        if (_toPlace is null || places.All(p => p.Value != _toPlace)) _toPlace = places.FirstOrDefault(p => p.Value != from.PlaceId)?.Value;
        var qty = Ui.Input(110, "Số lượng", _qty); qty.TextChanged += (_, _) => _qty = qty.Text ?? "";
        var reason = Ui.Input(300, "Lý do", _reason); reason.TextChanged += (_, _) => _reason = reason.Text ?? "";
        return Ui.Col(
            Ui.Row(Ui.Label("Đơn hàng (nơi chuyển)"), orderCb),
            Ui.Card("Số dư đang DƯ theo nơi nhận (chọn một dòng)",
                surplus.Count == 0 ? Ui.Hint("Đơn không có NPL dư ở nơi nhận nào.") :
                Ui.List(rows, new (string, Func<(( long PlaceId, string Place, string Scope, string Material, decimal Surplus) s, int i), string>, bool)[]
                {
                    ("Nơi nhận", r => r.s.Place, false), ("Mã NPL", r => r.s.Material, false), ("Dư", r => Ui.N(r.s.Surplus), true)
                }, r => { if (r.i != _row) { _row = r.i; _qty = Ui.N(surplus[r.i].Surplus); _toPlace = null; Reload(); } }, 240, r => r.i == _row)),
            from.Material is null ? null : Ui.Sheet($"Điều chuyển {from.Material} từ {from.Place}", $"dư {Ui.N(from.Surplus)}", "warn",
                Ui.Row(Ui.Label("Sang đơn"), Ui.Combo(sameCust, _toOrder, 300, v => { _toOrder = v; Reload(); }),
                    Ui.Label("Nơi nhận"), Ui.Combo(places, _toPlace, 260, v => _toPlace = v)),
                Ui.Hint("NPL chuyển phải có trong BOM của đơn nhận. Số dư chuyển sang được trừ vào đề xuất của các phiếu cấp sau cho nơi nhận đó."),
                Ui.Row(Ui.Label("Số lượng", true), qty, Ui.Label("Lý do"), reason,
                    Ui.BtnAsync("Điều chuyển", async () =>
                    {
                        var tp = _toPlace ?? throw new BusinessException("Chọn nơi nhận.");
                        var q = Ui.Dec(_qty, "số lượng");
                        if (!await Dialog.Confirm("Điều chuyển NPL dư", $"Chuyển {Ui.N(q)} {from.Material} từ {from.Place} sang nơi nhận đã chọn? Ghi sổ cân đối cả hai phía, không đổi tồn kho.", "Điều chuyển")) return;
                        X.Issue.TransferSurplus(X.Q.NextNo("DC"), o.Id, from.PlaceId, _toOrder!.Value, tp, new[] { new SurplusLine(from.Material, q) }, _reason);
                        _row = -1; _qty = ""; _reason = ""; App.Main.Status("Đã điều chuyển NPL dư.", "ok"); Reload();
                    }, primary: true))),
            Ui.Card("Lịch sử điều chuyển của đơn",
                Ui.List(X.Q.SurplusTransfers(o.Id), new (string, Func<(long Id, string DocNo, string From, string To, string Reason, DateTime At), string>, bool)[]
                {
                    ("Số phiếu", t => t.DocNo, false), ("Từ (đơn / nơi nhận)", t => t.From, false), ("Sang", t => t.To, false), ("Lý do", t => t.Reason, false), ("Thời điểm", t => Ui.DT(t.At), false)
                }, maxHeight: 240)));
    }
}

public sealed class CarryScreen : Screen
{
    public override string Title => "Cân đối cấp phát";
    public override string Subtitle => "Sổ theo đơn + nơi nhận + mã NPL. Nhu cầu kỳ = định mức × số lượng sản phẩm của phiếu cấp. Số dư cuối = số dư đầu + thực cấp − nhu cầu kỳ − hao hụt (cấp thêm ngoài định mức). Dương: cấp thừa; âm: cấp thiếu. Đọc số dư cuối mới nhất của đúng nơi nhận, không cộng dồn và không dùng chéo giữa các nơi nhận.";
    long? _order; long? _place;

    protected override Control Build()
    {
        var orders = Opts.Orders(openOnly: false); orders.Insert(0, new Opt<long?>("Tất cả đơn", null));
        var places = X.Q.Places(forFrom: false).Select(p => new Opt<long?>($"{p.Code} – {p.Name}", p.Id)).ToList(); places.Insert(0, new Opt<long?>("Tất cả nơi nhận", null));
        return Ui.Col(Ui.Row(Ui.Label("Đơn hàng"), Ui.Combo(orders, _order, 360, v => { _order = v; Opts.WorkingOrder = v; Reload(); }), Ui.Label("Nơi nhận"), Ui.Combo(places, _place, 260, v => { _place = v; Reload(); })),
            Ui.List(X.Q.Carry(_order, _place), new (string, Func<CarryRow, string>, bool)[]
            {
                ("Đơn", r => r.OrderNo, false), ("Nơi nhận", r => r.Place.Length > 0 ? r.Place : "(cũ)", false), ("Mã NPL", r => r.Material, false),
                ("Số dư đầu", r => Ui.N(r.Opening), true), ("Thực cấp", r => Ui.N(r.Issued), true), ("Nhu cầu kỳ", r => Ui.N(r.Demand), true), ("Hao hụt", r => r.Loss == 0 ? "" : Ui.N(r.Loss), true),
                ("Số dư cuối", r => Ui.N(r.Closing), true), ("Tình trạng", r => r.Closing > 0 ? "Cấp thừa" : r.Closing < 0 ? "Cấp thiếu" : "Cân đối", false),
                ("Phiếu", r => r.DocNo, false), ("Thời điểm", r => Ui.DT(r.At), false)
            }, maxHeight: 620));
    }
}

public sealed class SettleScreen : Screen
{
    public override string Title => "Quyết toán & đóng đơn";
    public override string Subtitle => "Quyết toán NPL theo nơi nhận / mã NPL: nhu cầu (định mức × số lượng đã cấp), đã cấp, cấp thêm ngoài định mức, trả/chuyển đi, số dư; kèm tiến độ số lượng cấp theo size so với đơn. Còn DƯ thì phải trả kho hoặc điều chuyển trước khi đóng; còn THIẾU NPL hoặc chưa cấp hết số lượng đơn thì phải xác nhận khi đóng.";
    long? _order;

    public SettleScreen(long? orderId = null) { _order = orderId; }

    protected override Control Build()
    {
        var orders = Opts.Orders(openOnly: false);
        if (_order is null || orders.All(o => o.Value != _order)) _order = Opts.DefaultOrder(orders);
        var orderCb = Ui.Combo(orders, _order, 380, v => { _order = v; Opts.WorkingOrder = v; Reload(); });
        if (_order is null) return Ui.Col(Ui.Row(Ui.Label("Đơn hàng"), orderCb), Ui.Banner("Chưa có đơn hàng.", "warn"));
        var o = X.Q.Orders().First(x => x.Id == _order);
        var t = Ui.Form(X.Reports.SettlementReport(o.Id), o.Id);
        var dư = t.Rows.Count(r => ((string)r[9]!).StartsWith("Dư")); var thiếu = t.Rows.Count(r => (string)r[9]! == "Thiếu");
        return Ui.Col(
            Ui.Row(Ui.Label("Đơn hàng"), orderCb, Ui.Chip(o.Status == "OPEN" ? "Đang mở" : "Đã đóng", o.Status == "OPEN" ? "ok" : "muted")),
            Ui.Banner(string.Join("\n", t.Filters.Where(f => f.StartsWith("Kết luận") || f.StartsWith("Chưa cấp") || f.StartsWith("Cấp vượt"))), dư > 0 ? "bad" : thiếu > 0 ? "warn" : "ok"),
            t.Rows.Count == 0 ? Ui.Hint("Đơn chưa cấp phát.") : Ui.Table(t, maxHeight: 520),
            Ui.Card("Tiến độ cấp theo size", Ui.Table(Ui.Form(X.Reports.IssueProgress(o.Id), o.Id), maxHeight: 360)),
            o.Status != "OPEN" ? null : Actions(o.Id),
            o.Status != "OPEN" ? null : Ui.Row(Ui.BtnAsync("Đóng đơn", async () => await CloseFlow(o.Id, o.No, Reload), primary: true)));
    }

    /// <summary>Việc xử lý theo từng nơi nhận: trả phần dư / bù phần thiếu, mở phiếu đã điền sẵn từ sổ cân đối.</summary>
    static Control? Actions(long orderId)
    {
        var s = App.X.Issue.Settlement(orderId).Where(x => x.PlaceId is not null && x.Due != 0).ToList();
        if (s.Count == 0) return null;
        var card = Ui.Card("Xử lý dư / thiếu theo nơi nhận");
        var col = (StackPanel)card.Child!;
        foreach (var g in s.GroupBy(x => (x.PlaceId!.Value, x.Place)))
        {
            var dư = g.Where(x => x.Due > 0).ToList(); var thiếu = g.Where(x => x.Due < 0).ToList();
            col.Children.Add(Ui.Row(Ui.Text(g.Key.Place, null, true),
                dư.Count == 0 ? null : Ui.Text("dư " + string.Join(", ", dư.Select(x => $"{x.Material} {Ui.N(x.Due)} {x.Unit}")), Ui.Warn),
                thiếu.Count == 0 ? null : Ui.Text("thiếu " + string.Join(", ", thiếu.Select(x => $"{x.Material} {Ui.N(-x.Due)} {x.Unit}")), Ui.Bad),
                dư.Count == 0 ? null : Ui.Btn("Trả phần dư về kho", () => App.Main.Open(ReturnScreen.ScreenTitle, new ReturnScreen(orderId, g.Key.Item1, ReturnScreen.Prefill.Surplus))),
                dư.Count == 0 ? null : Ui.Btn("Điều chuyển phần dư", () => App.Main.Open("Điều chuyển NPL dư", new SurplusScreen(orderId))),
                thiếu.Count == 0 ? null : Ui.Btn("Bù phần thiếu", () => App.Main.Open(ReturnScreen.ScreenTitle, new ReturnScreen(orderId, g.Key.Item1, ReturnScreen.Prefill.Shortage)))));
        }
        return card;
    }

    /// <summary>Đóng đơn có quyết toán: dư → báo lỗi; thiếu → hỏi xác nhận; đủ → hỏi xác nhận đóng.</summary>
    public static async Task CloseFlow(long orderId, string orderNo, Action reload)
    {
        if (!await Dialog.Confirm("Đóng đơn", Edition.IsLite ? $"Đóng đơn {orderNo}? Đơn đã đóng không nhập / đóng thùng / xuất thành phẩm tiếp (mở lại được)."
            : $"Đóng đơn {orderNo}? Đơn đã đóng không cấp phát, điều chỉnh tiếp; lượng giữ kho của đơn được nhả.")) return;
        bool allowShortage = false; string? fgReason = null;
        while (true)
        {
            try { App.X.Fg.CloseOrder(orderId, allowShortage, fgReason); break; }
            catch (FgStockOnCloseException ex) when (fgReason is null)
            {   // kho thành phẩm còn hàng: vẫn đóng được nhưng quản lý phải duyệt
                if (await Dialog.ReasonAndPin("Đóng đơn khi kho thành phẩm còn hàng", ex.Message + "\n\nQuản lý duyệt đóng đơn: nhập lý do và PIN.") is not string r) return;
                fgReason = r;
            }
            catch (ShortageOnCloseException ex) when (!allowShortage)
            {
                if (!await Dialog.Confirm("Đóng đơn khi còn thiếu", ex.Message + "\n\nXác nhận đóng đơn khi còn thiếu NPL?", "Đóng đơn", danger: true)) return;
                allowShortage = true;
            }
        }
        App.Main.Status("Đã đóng đơn " + orderNo + ".", "ok");
        reload();
    }
}
