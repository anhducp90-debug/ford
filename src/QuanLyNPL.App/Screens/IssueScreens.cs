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
    public override string Subtitle => "Chọn nơi nhận → loại BOM, chủng loại tự theo lần cấp trước, lưới chủng loại × size tự điền phần còn lại → Lập phiếu nháp → soạn hàng → nhập thực cấp → Xác nhận xuất (lúc này mới trừ tồn). Hệ thống tính NPL theo BOM, đề xuất = nhu cầu − số dư của đúng nơi nhận; ô cấp vượt số lượng đơn cần lý do + PIN quản lý.";
    long? _order; long? _place; DocRow? _sel;
    readonly HashSet<string> _types = new() { IssueScopes.ToCat };
    readonly Dictionary<string, string> _actual = new();

    public IssueScreen(long? orderId = null, long? docId = null)
    {
        _order = orderId;
        if (docId is long d) _sel = X.Q.Docs("OUT").FirstOrDefault(x => x.Id == d);
    }

    protected override Control Build()
    {
        var orders = Opts.Orders();
        if (_order is null || orders.All(o => o.Value != _order)) _order = Opts.DefaultOrder(orders);
        var orderCb = Ui.Combo(orders, _order, 380, v => { _order = v; Opts.WorkingOrder = v; _sel = null; _actual.Clear(); _lastKey = null; Reload(); });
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
                : Ui.Card($"Phiếu {_sel.DocNo} – {_sel.IssuePlace} · {DocText.Scope(_sel.Scope)} – đã xác nhận", QtyLine(_sel.Id), DocText.PlacesAndPrint(_sel, Reload), _sel.OrderId is long so ? MatrixBox(_sel.Id, so) : null, DocText.Lines(_sel.Id), CutBox(_sel.Id)));
    }

    /// <summary>Chi tiết kèm phiếu, tách như phiếu in (mục 74): Phiếu Cắt NPL (dòng BOM có cắt dài) và Phiếu cấp NPL theo định mức (NPL không cắt).</summary>
    static Control? CutBox(long docId)
    {
        var pages = VoucherPdf.DetailPages(App.X.C, docId);
        if (pages.Count == 0) return null;
        Control One(VoucherPdf.DetailPage pg)
        {
            var cuts = pg.Rows;
            var multi = cuts.Select(x => x.Variant).Distinct().Count() > 1;
            var rows = cuts.Select(r => new object?[] { r.Material, r.MaterialName, (multi ? r.Variant + " · " : "") + (r.Part.Length > 0 ? r.Part : "(chung)"), r.Spec, r.Products,
                r.PerQty is null ? "" : Ui.N(r.Pieces) + (r.Dim is decimal d ? $" × {Ui.N(d)} {r.DimUnit}" : ""), $"{Ui.N(r.Usage)} {r.Unit}", r.Sizes }).ToList();
            return new Expander
            {
                Header = pg.Cutting ? $"Phiếu Cắt NPL ({cuts.Count} dòng) – NPL có cắt dài: cắt bao nhiêu đoạn, dài bao nhiêu" : $"Phiếu cấp NPL theo định mức ({cuts.Count} dòng) – NPL không cắt: cấp cho vị trí nào, bao nhiêu",
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Content = Ui.Col(Ui.Table(new ReportTable(pg.Cutting ? "Phiếu Cắt NPL" : "Phiếu cấp NPL theo định mức", Array.Empty<string>(), new[] { "Mã NPL", "Tên", "Vị trí", "Quy cách / SP", "Số SP", pg.Cutting ? "Số đoạn" : "Số chiếc", "Tổng", "Theo size (số SP)" }, rows), maxHeight: 420),
                    Ui.Hint("Theo định mức × số sản phẩm của phiếu, chưa gồm hao hụt. Phiếu in (PDF) có trang riêng cho bảng này để giao cho tổ."))
            };
        }
        return Ui.Col(pages.Select(One).ToArray());
    }

    /// <summary>Phạm vi cấp của phiếu (cả bộ / lẻ / gộp chủng loại).</summary>
    static Control? QtyLine(long docId)
    {
        var (scope, _) = IssueService.ScopeAndSets(App.X.C, docId);
        return scope.Length == 0 ? null : Ui.Row(Ui.Text("Phạm vi cấp:", Ui.Muted), Ui.Text(scope, Ui.Ink, true));
    }

    string? _lastKey; long? _profileFor;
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
        _lastKey = null;   // điền lại lưới theo chủng loại nơi này nhận lần trước
    }

    readonly Dictionary<string, string> _cells = new();      // lưới đang nhập: Key(chủng loại, size) → số chiếc
    readonly Dictionary<string, string> _setVals = new();    // dòng bộ (BOM theo bộ): size → số bộ (trống = tự tính)

    /// <summary>Sizes của đơn theo thứ tự lưới size.</summary>
    static List<string> OrderSizes(long o) => App.X.Orders.LoadLines(o).Select(l => l.DefaultSize).ToList();

    /// <summary>Có ô nào / dòng bộ nào gõ vượt phần còn lại không (lập phiếu thì hỏi lý do + PIN).</summary>
    static bool AnyOver(IEnumerable<IssueCell> cells, IReadOnlyList<OrderLine>? sets, IReadOnlyDictionary<(string v, string s), (decimal ordered, decimal remaining)> cap,
        IReadOnlyDictionary<string, (decimal ordered, decimal remaining)> setCap) =>
        cells.Any(c => cap.TryGetValue((c.Variant, c.Size), out var x) && c.Qty > x.remaining)
        || (sets ?? Array.Empty<OrderLine>()).Any(l => setCap.TryGetValue(l.DefaultSize, out var x) && l.Sets > x.remaining);

    static List<OrderLine>? ReadSets(Dictionary<string, string> vals)
    {
        var l = vals.Where(kv => !string.IsNullOrWhiteSpace(kv.Value)).Select(kv => new OrderLine(kv.Key, Ui.Dec(kv.Value, "số bộ size " + kv.Key))).ToList();
        return l.Count == 0 ? null : l;   // trống hết = tự tính đồng bộ của các ô
    }

    Control NewCard(long o, List<Opt<long?>> places)
    {
        // UX-15 (mục 76): nơi đang có phiếu nháp → không hiện khung lập phiếu mới điền sẵn cho chính nơi đó (dễ lập trùng); nhắc xử lý phiếu nháp
        if (_place is long dp && X.Q.Docs("OUT", o).FirstOrDefault(d => d.Status == "DRAFT" && d.Scope is not null && d.RefDocId is null && d.IssuePlaceId == dp) is { } pend)
            return Ui.Card("Lập phiếu cấp",
                Ui.Row(Ui.Label("Nơi nhận", true), Ui.Combo(places, _place, 300, v => { _place = v; _profileFor = null; ApplyProfile(o); Reload(); })),
                Ui.Banner($"{pend.IssuePlace} đang có phiếu nháp {pend.DocNo} – nhập thực cấp rồi Xác nhận xuất (hoặc Hủy phiếu nháp) trước khi lập phiếu mới cho nơi này. Chọn nơi nhận khác để lập phiếu cho nơi khác.", "warn"),
                _sel?.Id == pend.Id ? null : Ui.Row(Ui.Btn($"Mở phiếu nháp {pend.DocNo}", () => { _sel = pend; _actual.Clear(); Reload(); }, primary: true)));
        ApplyProfile(o);
        var types = IssueScopes.Types.Where(_types.Contains).ToList();
        var typeRow = new WrapPanel();
        foreach (var t in IssueScopes.Types)
        {
            var cb = new CheckBox { Content = new TextBlock { Text = "BOM " + IssueScopes.Label(t) }, IsChecked = _types.Contains(t), Margin = new Avalonia.Thickness(0, 0, 18, 0) };
            cb.IsCheckedChanged += (_, _) => { if (cb.IsChecked == true) _types.Add(t); else _types.Remove(t); Reload(); };
            typeRow.Children.Add(cb);
        }
        var (cells, setCells, errs) = X.Issue.CellCapacity(o, types);
        var vars = X.Issue.Variants(o);
        var sizes = OrderSizes(o);
        var cap = cells.ToDictionary(c => (c.Variant, c.Size), c => (c.Ordered, c.Remaining));
        var setCap = setCells.ToDictionary(c => c.Size, c => (c.Ordered, c.Remaining));
        var rows = vars.Where(v => cells.Any(c => c.Variant == v.Code))
            .Select(v => new MatrixRow(v.Code, v.Name, v.QtyPerSet, cells.First(c => c.Variant == v.Code).Missing)).ToList();
        // Đổi đơn / nơi nhận / loại BOM → tự điền phần còn lại cho các chủng loại nơi này nhận lần trước (chưa có hồ sơ: mọi chủng loại)
        var key = $"{o}|{_place}|{string.Join(",", types)}";
        if (key != _lastKey)
        {
            _lastKey = key; _cells.Clear(); _setVals.Clear();
            var prof = _place is long pp0 ? X.Issue.Profile(pp0).variants.ToHashSet() : new HashSet<string>();
            var fillVars = rows.Where(r => r.Missing is null && (prof.Count == 0 || prof.Contains(r.Code) || !rows.Any(x => prof.Contains(x.Code)))).Select(r => r.Code).ToHashSet();
            foreach (var c in cells.Where(c => fillVars.Contains(c.Variant) && c.Remaining > 0)) _cells[CellMatrix.Key(c.Variant, c.Size)] = Ui.N(c.Remaining);
            if (rows.Count == 0) foreach (var c in setCells.Where(c => c.Remaining > 0)) _setVals[c.Size] = Ui.N(c.Remaining);   // chỉ BOM theo bộ (Đóng gói)
        }
        List<IssueCell> Cells() => CellMatrix.Read(_cells).Where(c => cap.ContainsKey((c.Variant, c.Size))).ToList();
        string Summary()
        {
            var cs = Cells(); var st = ReadSets(_setVals);
            var bySize = cs.GroupBy(c => c.Size).OrderBy(g => sizes.IndexOf(g.Key)).Select(g => $"size {g.Key}: {Ui.N(g.Sum(x => x.Qty))}").ToList();
            var place = _place is long p1 ? X.Q.Places().First(x => x.Id == p1).Name : "";
            var what = new List<string>();   // chỉ BOM theo bộ (Đóng gói): ghi số bộ, không ghi "0 chủng loại · 0 sản phẩm" (BUG-07)
            if (cs.Count > 0 || st is null) what.Add($"{cs.Select(c => c.Variant).Distinct().Count()} chủng loại · {Ui.N(cs.Sum(c => c.Qty))} sản phẩm" + (bySize.Count is > 0 and <= 4 ? $" ({string.Join(" · ", bySize)})" : ""));
            if (st is not null) what.Add($"{Ui.N(st.Sum(x => x.Sets))} bộ" + (cs.Count == 0 ? " (đóng gói theo bộ)" : ""));
            return $"{place} · {(types.Count == IssueScopes.Types.Length ? "Trọn gói A–Z" : "BOM " + string.Join(" + ", types.Select(IssueScopes.Label)))} · " + string.Join(" · ", what);
        }
        string SummaryText() { try { return Summary(); } catch (BusinessException) { return "Số lượng chưa hợp lệ."; } }
        var summaryText = new TextBlock { Text = SummaryText(), Foreground = Ui.Navy, FontWeight = Avalonia.Media.FontWeight.SemiBold, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 560 };
        summaryText.Classes.Add("issue-summary");
        // UX-14 (mục 77): "NPL sẽ cấp" ngay dưới lưới – cập nhật khi gõ, không phải lập phiếu nháp chỉ để xem; dòng thiếu tồn tô đỏ
        var previewHost = new ContentControl();
        void UpdatePreview()
        {
            if (_place is not long pl) { previewHost.Content = null; return; }
            List<IssuePreviewLine> pv;
            try { pv = X.Issue.PreviewCells(o, pl, types, Cells(), ReadSets(_setVals)); } catch (BusinessException) { previewHost.Content = Ui.Hint("Số lượng chưa hợp lệ – chưa tính được NPL."); return; }
            if (pv.Count == 0) { previewHost.Content = Ui.Hint("Chưa có số lượng cấp."); return; }
            var t = new ReportTable("NPL sẽ cấp", Array.Empty<string>(), new[] { "Mã NPL", "Tên", "ĐVT", "Nhu cầu", "Tổ đang dư (+) / thiếu (−)", "Đề xuất cấp", "Tồn khả dụng", "Đủ / thiếu" },
                pv.Select(x => new object?[] { x.Material, x.Name, x.Unit, x.Demand, x.Previous == 0 ? null : x.Previous, x.Suggested, x.Available,
                    x.Short ? $"THIẾU {Ui.N(x.Suggested - x.Available)}" : "Đủ" }).ToList());
            var nShort = pv.Count(x => x.Short);
            previewHost.Content = Ui.Col(Ui.Table(t, maxHeight: 300),
                nShort == 0 ? Ui.Hint($"{pv.Count} mã NPL – đủ tồn cho phiếu này.") : Ui.Banner($"{nShort} mã NPL thiếu tồn – lập phiếu nháp được, chưa xác nhận xuất được; nhập thêm NPL hoặc sửa thực cấp ở phiếu nháp.", "warn"));
        }
        UpdatePreview();
        var grid = rows.Count == 0 && setCells.Count == 0 ? null
            : CellMatrix.Input(rows, sizes, _cells, cap, setCells.Count == 0 ? null : _setVals, setCells.Count == 0 ? null : setCap, () => { summaryText.Text = SummaryText(); UpdatePreview(); }, quickSets: rows.Count > 0);
        var gaps = X.Orders.CalculateDemand(o).Gaps;   // UX-02: NPL theo size thiếu định mức ở size của đơn
        async Task<string?> OverReason()
        {   // ô gõ vượt phần còn lại → quản lý duyệt
            if (!AnyOver(Cells(), ReadSets(_setVals), cap, setCap)) return null;
            return await Dialog.ReasonAndPin("Cấp vượt số lượng đơn", "Có ô cấp vượt số lượng còn lại của đơn (ô đỏ \"vượt +n\"). Nhập lý do và PIN quản lý.") is string r ? r : throw new OperationCanceledException();
        }
        void FillRemaining(Func<CellCap, bool> which)
        {
            var pick = cells.Where(c => c.Missing is null && which(c)).ToList();
            foreach (var c in pick) _cells[CellMatrix.Key(c.Variant, c.Size)] = c.Remaining > 0 ? Ui.N(c.Remaining) : "";
            Reload();
            var n = pick.Where(c => c.Remaining > 0).Sum(c => c.Remaining);
            App.Main.Status(n > 0 ? $"Đã điền phần còn lại: {Ui.N(n)} sản phẩm – kiểm tra rồi lập phiếu." : "Không còn phần nào để cấp ở các ô này (đã cấp đủ số lượng đơn).", n > 0 ? "ok" : "muted");
        }
        var byVariant = Ui.Combo(rows.Where(r => r.Missing is null).Select(r => new Opt<string>("Điền phần còn lại của chủng loại " + r.Code, r.Code)).ToList(), null, 300,
            v => { if (v is not null) FillRemaining(c => c.Variant == v); });
        byVariant.PlaceholderText = "Điền phần còn lại của chủng loại…";
        var bySize = Ui.Combo(sizes.Select(sz => new Opt<string>("Điền phần còn lại của size " + sz, sz)).ToList(), null, 260,
            v => { if (v is not null) FillRemaining(c => c.Size == v); });
        bySize.PlaceholderText = "Điền phần còn lại của size…";
        var fillButtons = grid is null || rows.Count == 0 ? null : Ui.Row(Ui.Btn("Điền tất cả phần còn lại", () => FillRemaining(_ => true)), byVariant, bySize);
        var actions = grid is null ? null : Ui.ActionBar(summaryText,
                Ui.BtnAsync("Lập phiếu nháp", async () =>
                {
                    var place = _place ?? throw new BusinessException("Chọn nơi nhận.");
                    var cs = Cells(); var st = ReadSets(_setVals);
                    string? over; try { over = await OverReason(); } catch (OperationCanceledException) { return; }
                    var id = X.Issue.CreateIssueDraftCells(o, place, types, cs, st, X.Q.NextNo("PX"), over);
                    X.Issue.SaveProfile(place, types, cs.Select(c => c.Variant).Distinct());   // thực cấp để trống: kho nhập số cấp thật (mục 74)
                    X.Places.SetDocPlaces(id, X.Places.DefaultOutFrom == place ? null : X.Places.DefaultOutFrom, place);
                    _sel = X.Q.Docs("OUT", o).First(d => d.Id == id); _actual.Clear(); _lastKey = null; Reload();
                    App.Main.Status("Đã lập phiếu nháp – nhập thực cấp (hoặc bấm \"Thực cấp = đề xuất\") rồi Xác nhận xuất.", "ok");
                }, primary: true),
                Ui.BtnAsync("Cấp ngay", async () =>
                {
                    var place = _place ?? throw new BusinessException("Chọn nơi nhận.");
                    var cs = Cells(); var st = ReadSets(_setVals);
                    string? over; try { over = await OverReason(); } catch (OperationCanceledException) { return; }
                    if (!await Dialog.Confirm("Cấp ngay", $"Cấp cho {Summary()}?\nHệ thống tính NPL theo BOM, thực cấp = đề xuất và xác nhận xuất kho luôn.\nCần cấp khác đề xuất thì dùng \"Lập phiếu nháp\".", "Cấp ngay")) return;
                    var no = X.Q.NextNo("PX");
                    try
                    {
                        var id = X.Issue.IssueNowCells(o, place, types, cs, st, no, over,
                            d => X.Places.SetDocPlaces(d, X.Places.DefaultOutFrom == place ? null : X.Places.DefaultOutFrom, place));
                        _sel = X.Q.Docs("OUT", o).First(d => d.Id == id);
                        App.Main.StatusAction($"Đã cấp và xác nhận phiếu {no}.", ("In phiếu vừa cấp", () => DocText.Print(id)));
                    }
                    finally
                    {   // không xác nhận được thì mở luôn phiếu nháp vừa lập để sửa thực cấp
                        _lastKey = null; _actual.Clear();
                        if (X.Q.Docs("OUT", o).FirstOrDefault(d => d.DocNo == no) is { } made) _sel = made;
                        Reload();
                    }
                }),
                Ui.Btn("Xóa số lượng", () => { _cells.Clear(); _setVals.Clear(); Reload(); }));
        var missing = rows.Where(r => r.Missing is not null).Select(r => r.Missing!).ToList();
        return Ui.Form("Lập phiếu cấp", "Mới", "muted", actions,
            Ui.Section("Nơi nhận & loại BOM",
            Ui.Row(Ui.Label("Nơi nhận", true), Ui.Combo(places, _place, 300, v => { _place = v; ApplyProfile(o); Reload(); }),
                _place is long pp && X.Issue.Profile(pp).types.Count > 0 ? Ui.Hint("Đã tự chọn loại BOM và điền sẵn chủng loại theo lần cấp trước của nơi này.") : null),
            Ui.Row(Ui.Label("Loại BOM", true), typeRow),
            types.Where(IssueScopes.Optional).Where(t => X.Issue.Objects(o, t).Count == 0).ToList() is { Count: > 0 } skip
                ? Ui.Hint($"Đơn không có BOM {string.Join(", ", skip.Select(IssueScopes.Label))} – bỏ qua (BOM Tổ cắt / Đóng gói không bắt buộc).") : null,
            missing.Count > 0 ? Ui.Banner(string.Join("\n", missing) + "\nDòng ⚠ không nhập được: khai báo BOM rồi cập nhật cấu hình đơn (Điều chỉnh đơn), hoặc bỏ tích loại BOM đó.", "warn") : null,
            errs.Count > 0 ? Ui.Banner(string.Join("\n", errs), "bad") : null),
            grid is null ? null : Ui.Section("Số lượng cấp – chủng loại × size (chiếc)",
                grid, fillButtons,
                Ui.Hint("Gõ số sản phẩm vào ô cần cấp; ô trống = không cấp. Mỗi ô hiện phần còn cấp được; gõ vượt thì ô đỏ \"vượt +n\" và khi cấp cần lý do + PIN quản lý. " +
                        "\"Điền nhanh theo bộ\": gõ số bộ một size → điền mọi chủng loại (bộ × SL/bộ)." +
                        (setCells.Count > 0 ? " Dòng \"Bộ\": số bộ cấp NPL khai theo bộ (Đóng gói…); để trống = tự tính số bộ đồng bộ của các ô." : ""))),
            grid is null ? null : Ui.Section("NPL sẽ cấp (theo định mức × số lượng trên)",
                gaps.Count == 0 ? null : Ui.Banner(OrderService.GapText(gaps), "warn"), previewHost));
    }

    /// <summary>Khung số lượng của phiếu: chủng loại × size (chiếc) + tổng; dòng bộ nếu phiếu có BOM theo bộ.</summary>
    static Control? MatrixBox(long docId, long orderId)
    {
        var cells = IssueService.DocCells(App.X.C, docId);
        if (cells.Count == 0) return null;
        var by = cells.ToDictionary(c => (c.Variant, c.Size), c => c.Qty);
        var setBy = cells.Where(c => c.Variant == IssueScopes.SetObject).ToDictionary(c => c.Size, c => c.Qty);
        var sizes = OrderSizes(orderId).Where(sz => cells.Any(c => c.Size == sz)).ToList();
        var rows = App.X.Issue.Variants(orderId).Where(v => cells.Any(c => c.Variant == v.Code)).Select(v => new MatrixRow(v.Code, v.Name, v.QtyPerSet)).ToList();
        var view = CellMatrix.View(rows, sizes, (v, sz) => by.TryGetValue((v, sz), out var q) ? q : null,
            setRow: setBy.Count == 0 ? null : ("Bộ (BOM theo bộ)", sz => setBy.TryGetValue(sz, out var q) ? q : null, "bộ"));
        view.Classes.Add("issue-matrix");
        return Ui.Section("Số lượng cấp – chủng loại × size", view);
    }

    readonly Dictionary<string, string> _editCells = new(), _editSets = new(); long? _editFor;

    /// <summary>Sửa số lượng phiếu nháp (lưới chủng loại × size): tính lại NPL, thực cấp đặt lại = đề xuất.</summary>
    Control EditBox(DocRow d)
    {
        if (_editFor != d.Id)
        {
            _editFor = d.Id; _editCells.Clear(); _editSets.Clear();
            foreach (var c in IssueService.DocCells(X.C, d.Id))
                if (c.Variant == IssueScopes.SetObject) _editSets[c.Size] = Ui.N(c.Qty); else _editCells[CellMatrix.Key(c.Variant, c.Size)] = Ui.N(c.Qty);
        }
        var types = IssueScopes.Split(d.Scope);
        var oid = d.OrderId!.Value;
        var (cells, setCells, _) = X.Issue.CellCapacity(oid, types);
        var own = IssueService.DocCells(X.C, d.Id).ToDictionary(c => (c.Variant, c.Size), c => c.Qty);
        var cap = cells.ToDictionary(c => (c.Variant, c.Size), c => (c.Ordered, c.Remaining + own.GetValueOrDefault((c.Variant, c.Size))));
        var setCap = setCells.ToDictionary(c => c.Size, c => (c.Ordered, c.Remaining + own.GetValueOrDefault((IssueScopes.SetObject, c.Size))));
        var rows = X.Issue.Variants(oid).Where(v => cells.Any(c => c.Variant == v.Code))
            .Select(v => new MatrixRow(v.Code, v.Name, v.QtyPerSet, cells.First(c => c.Variant == v.Code).Missing)).ToList();
        var grid = CellMatrix.Input(rows, OrderSizes(oid), _editCells, cap, setCells.Count == 0 ? null : _editSets, setCells.Count == 0 ? null : setCap);
        var save = Ui.BtnAsync("Lưu số lượng", async () =>
        {
            var cs = CellMatrix.Read(_editCells); var st = ReadSets(_editSets);
            string? over = null;
            if (AnyOver(cs, st, cap, setCap))
            {
                over = await Dialog.ReasonAndPin("Cấp vượt số lượng đơn", "Có ô vượt số lượng còn lại của đơn. Nhập lý do và PIN quản lý.");
                if (over is null) return;
            }
            X.Issue.UpdateIssueDraftCells(d.Id, cs, st, over);   // dòng NPL tính lại, thực cấp để trống (mục 74)
            _actual.Clear(); _editFor = null; Reload();
            App.Main.Status($"Đã sửa số lượng phiếu {d.DocNo}: NPL tính lại – nhập lại thực cấp.", "ok");
        }, primary: true);
        save.Classes.Add("draft-save-qty");
        return new Expander
        {
            Header = "Sửa số lượng phiếu nháp (chủng loại × size)…", HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = Ui.Col(grid, Ui.Row(save), Ui.Hint("Lưu: NPL theo định mức tính lại, thực cấp để trống để nhập lại (dòng NPL thay thế giữ nguyên)."))
        };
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
        var hdr = new[] { "Mã NPL", "Tên", "Nhu cầu phiếu", "Tổ đang dư / thiếu", "Đề xuất", "Tồn khả dụng", "Thực cấp", "" };
        for (var i = 0; i < hdr.Length; i++) Cell(Ui.Text(hdr[i], Ui.Muted, true), 0, i);
        var r = 1;
        foreach (var l in lines)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            if (!_actual.ContainsKey(l.Material)) _actual[l.Material] = l.Entered ? Ui.N(l.Qty) : "";
            var avail = X.Stock.OnHand(l.Material) - X.Stock.ReservedForOthers(l.Material, d.OrderId, exceptDocId: d.Id);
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
        var card = Ui.Form($"Phiếu nháp {d.DocNo} · {d.IssuePlace} · BOM {DocText.Scope(d.Scope)}", "Nháp – chưa ghi sổ", "warn", Ui.ActionBar(draftSummary,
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
                    // Cấp nguyên cây / nguyên cuộn: phần vượt luôn là dư của nơi nhận, phiếu sau của đơn tự trừ (mục 79) – chỉ báo, không hỏi
                    var excess = X.Q.DocLines(d.Id).Where(l => l.Entered && l.Suggested is decimal sg && l.Qty > sg).Select(l => $"{l.Material} +{Ui.N(l.Qty - l.Suggested!.Value)} {l.Unit}").ToList();
                    if (excess.Count > 0) msg += $"\n\nThực cấp vượt đề xuất: {string.Join(", ", excess)}. Phần vượt ghi là DƯ của {d.IssuePlace}: phiếu cấp sau của đơn này tự trừ, xong đơn thì trả kho.";
                    if (!await Dialog.Confirm("Xác nhận xuất", msg, "Xác nhận")) { Reload(); return; }
                    X.Stock.Confirm(d.Id); _actual.Clear(); Reload();
                    var did = d.Id; App.Main.StatusAction($"Đã xác nhận xuất kho phiếu {d.DocNo}.", ("In phiếu vừa xuất", () => DocText.Print(did)));
                }, primary: true),
                Ui.BtnAsync("Hủy phiếu nháp", async () =>
                {
                    if (!await Dialog.Confirm("Hủy phiếu nháp", $"Hủy phiếu nháp {d.DocNo}? Số lượng trên phiếu được trả lại phần còn cấp.", "Hủy phiếu", danger: true)) return;
                    X.Stock.DeleteDraft(d.Id, "Hủy phiếu xuất nháp"); _sel = null; _actual.Clear(); Reload();
                }, danger: true)),
            Ui.Section("Thông tin phiếu", QtyLine(d.Id), DocText.PlacesAndPrint(d, Reload)), d.OrderId is long od ? MatrixBox(d.Id, od) : null, d.OrderId is null ? null : EditBox(d),
            Ui.Section("NPL cấp – nhập thực cấp", new ScrollViewer { Content = grid, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled }),   // cửa sổ hẹp: cuộn ngang, không tràn khung
            SubstBox(d, lines), CutBox(d.Id));
        card.BorderBrush = Ui.Teal; card.BorderThickness = new Avalonia.Thickness(1.5);   // phiếu đang làm dở: viền chỉ teal
        return card;
    }
}

public sealed class ReturnScreen : Screen
{
    public enum Prefill { None, Surplus, Shortage }
    public const string ScreenTitle = "Trả NPL & cấp bổ sung";
    public override string Title => ScreenTitle;
    public override string Subtitle => "Ba thẻ: Trả NPL về kho · Cấp bổ sung · Thu hồi việc. Trả: nơi nhận trả NPL về kho – tăng tồn và giảm lượng đã cấp của ĐÚNG nơi nhận đó. Cấp bổ sung chỉ cần chọn tổ / nơi nhận: Bù thiếu tính vào cân đối; Cấp thêm ngoài định mức (hỏng, mất…) cần lý do + PIN quản lý, được cộng vào quyết toán của tổ nhưng không làm tổ dư / thiếu. Dùng nút \"Nạp phần đang dư / đang thiếu\" để lấy số từ sổ cân đối, không phải gõ lại.";
    long? _order; long? _key; long? _supPlace; SupplementKind _kind = SupplementKind.BuThieu; DocRow? _sel;
    // mục 76 (UX-17): một màn ba việc tách 3 thẻ – mỗi lần chỉ một biểu mẫu, ô nơi nhận mặc định là nơi đang DƯ (Trả) / đang THIẾU (Cấp bổ sung) / còn việc (Thu hồi)
    public enum Tab { Tra, BoSung, ThuHoi }
    Tab _tab = Tab.Tra; long? _defaultsFor;
    public const string TabTra = "Trả NPL về kho", TabBoSung = "Cấp bổ sung", TabThuHoi = "Thu hồi việc";
    readonly List<LineState> _ret = new(), _sup = new();
    long? _recPlace; string _recReason = ""; long? _recNplFor;
    readonly Dictionary<string, string> _recCells = new(), _recNpl = new();   // _recNpl: NPL thực trả đang sửa của phiếu thu hồi _recNplFor

    /// <summary>Thu hồi việc về kho: nơi nhận trả số sản phẩm chưa làm + NPL tương ứng; đơn có lại phần đó để cấp cho nơi khác.</summary>
    Control RecallSheet(long orderId, IReadOnlyList<(long Id, string Name)> places)
    {
        if (places.Count == 0) return Ui.Sheet("Thu hồi việc về kho", "Gia công → chuyền nội bộ", "muted", Ui.Hint("Đơn chưa có nơi nhận nào nhận cấp phát (đã xác nhận)."));
        if (_recPlace is null || places.All(p => p.Id != _recPlace)) _recPlace = places[0].Id;
        var (types, caps) = X.Issue.RecallCapacity(orderId, _recPlace.Value);
        var vars = X.Issue.Variants(orderId).Where(v => caps.Keys.Any(k => k.Variant == v.Code)).Select(v => new MatrixRow(v.Code, v.Name, v.QtyPerSet)).ToList();
        var cap = caps.ToDictionary(kv => (kv.Key.Variant, kv.Key.Size), kv => (kv.Value, kv.Value));
        var reason = Ui.Input(360, "vd. Gia công chậm, chuyển chuyền nội bộ", _recReason); reason.TextChanged += (_, _) => _recReason = reason.Text ?? "";
        return Ui.Sheet("Thu hồi việc về kho", "Gia công → chuyền nội bộ", "muted",
            Ui.Row(Ui.Label("Thu hồi từ"), Ui.Combo(places.Select(p => new Opt<long?>(p.Name, p.Id)), _recPlace, 380, v => { _recPlace = v; _recCells.Clear(); Reload(); })),
            Ui.Hint("Gõ số sản phẩm CHƯA LÀM mà nơi này trả lại (mỗi ô hiện số còn thu hồi được = đã cấp − đã nộp thành phẩm). " +
                    "Phần mềm điền sẵn NPL phải trả theo định mức; khi xác nhận NPL vào kho, đơn có lại số sản phẩm đó để cấp cho chuyền khác."),
            vars.Count == 0 ? Ui.Text("Nơi này không còn sản phẩm nào để thu hồi.", Ui.Muted)
                : CellMatrix.Input(vars, X.Orders.LoadLines(orderId).Select(l => l.DefaultSize).ToList(), _recCells, cap, quickSets: false),
            vars.Count == 0 ? null : Ui.Row(Ui.Label("Lý do", true), reason),
            vars.Count == 0 ? null : Ui.Row(Ui.Btn("Tạo phiếu thu hồi nháp", () => Ui.Try(() =>
            {
                var id = X.Issue.CreateRecall(orderId, _recPlace!.Value, types, CellMatrix.Read(_recCells), X.Q.NextNo("TH"), _recReason);
                _recCells.Clear(); _recReason = ""; _recNpl.Clear(); _sel = X.Q.Docs(null, orderId).First(d => d.Id == id); Reload();
            }, "Đã tạo phiếu thu hồi nháp – kiểm tra NPL thực trả rồi bấm Xác nhận."), primary: true)));
    }

    /// <summary>Phiếu thu hồi nháp: sửa NPL thực trả (mặc định = định mức của số sản phẩm thu hồi).</summary>
    Control RecallActual(DocRow d)
    {
        var lines = X.Q.DocLines(d.Id);
        if (_recNplFor != d.Id) { _recNpl.Clear(); _recNplFor = d.Id; }   // đổi phiếu đang chọn: bỏ số sửa dở của phiếu trước
        var rows = new List<Control> { Ui.Text("Sản phẩm thu hồi: " + X.Issue.RecallText(d.Id), Ui.Navy, true) };
        // bảng NPL thực trả: cột thẳng hàng, số căn phải, có đơn vị tính
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("150,220,70,120,130"), HorizontalAlignment = HorizontalAlignment.Left };
        void Cell(Control c, int row, int col)
        {
            c.Margin = new Avalonia.Thickness(0, 2, 14, 2); c.VerticalAlignment = VerticalAlignment.Center; Grid.SetRow(c, row); Grid.SetColumn(c, col); grid.Children.Add(c);
            if (col >= 3) { c.HorizontalAlignment = HorizontalAlignment.Right; if (c is TextBlock tb) tb.TextAlignment = Avalonia.Media.TextAlignment.Right; }
        }
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        var hdr = new[] { "Mã NPL", "Tên", "ĐVT", "Theo định mức", "Thực trả" };
        for (var i = 0; i < hdr.Length; i++) Cell(Ui.Text(hdr[i], Ui.Muted, true), 0, i);
        var r = 1;
        foreach (var l in lines)
        {
            if (!_recNpl.ContainsKey(l.Material)) _recNpl[l.Material] = Ui.N(l.Qty);
            var tb = Ui.Input(110, "", _recNpl[l.Material]); tb.Classes.Add("recall-actual"); tb.HorizontalContentAlignment = HorizontalAlignment.Right;
            var m = l.Material; tb.TextChanged += (_, _) => _recNpl[m] = tb.Text ?? "";
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Cell(Ui.Text(l.Material), r, 0); Cell(Ui.Text(l.MaterialName), r, 1); Cell(Ui.Text(l.Unit, Ui.Muted), r, 2); Cell(Ui.Text(Ui.N(l.Suggested ?? 0)), r, 3); Cell(tb, r, 4);
            r++;
        }
        rows.Add(new ScrollViewer { Content = grid, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        rows.Add(Ui.Row(Ui.Btn("Lưu NPL thực trả", () => Ui.Try(() =>
        {
            foreach (var (m, v) in _recNpl) X.Issue.SetActual(d.Id, m, Ui.Dec(v, "thực trả " + m));
            _recNpl.Clear(); Reload();
        }, "Đã lưu. Trả thiếu so với định mức thì phần còn thiếu hiện là NPL DƯ của nơi đó (phải trả tiếp)."))));
        return Ui.Col(rows.ToArray());
    }

    public ReturnScreen(long? orderId = null, long? placeId = null, Prefill prefill = Prefill.None, long? docId = null)
    {
        _order = orderId; _key = placeId;
        if (placeId is not null) _defaultsFor = orderId;   // mở từ Việc cần làm / Cân đối: giữ đúng nơi nhận được chọn
        if (prefill == Prefill.Shortage) _tab = Tab.BoSung;
        if (docId is long d) { _sel = X.Q.Docs().FirstOrDefault(x => x.Id == d); if (_sel is not null && DocText.Type(_sel) == "Thu hồi việc") _tab = Tab.ThuHoi; else if (_sel?.Type == "OUT") _tab = Tab.BoSung; }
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
        if (surplus) { lines.AddRange(App.X.Issue.SurplusToReturn(orderId, placeId).Select(x => new LineState { Mat = x.Material, Qty = Ui.N(x.Qty) })); return; }
        lines.AddRange(App.X.Issue.Settlement(orderId).Where(s => s.PlaceId == placeId && s.Due < 0)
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
        var orderCb = Ui.Combo(orders, _order, 380, v => { _order = v; Opts.WorkingOrder = v; _sel = null; _supPlace = null; _key = null; _defaultsFor = null; _ret.Clear(); _sup.Clear(); _recPlace = null; _recCells.Clear(); _recReason = ""; _recNpl.Clear(); Reload(); });
        if (_order is null) return Ui.Col(Ui.Row(Ui.Label("Đơn hàng"), orderCb), Ui.Banner("Không có đơn đang mở.", "warn"));
        var o = X.Q.Orders().First(x => x.Id == _order);
        var mats = Opts.Materials(o.CustomerId);
        var keys = Keys.ForOrder(o.Id);

        var supPlaces = X.Issue.IssuedPlaces(o.Id);
        if (_defaultsFor != o.Id)
        {   // lần đầu mở đơn: chọn sẵn nơi đang dư / đang thiếu / còn việc thu hồi được; không có thì để trống (không mặc định "mục đầu danh sách" dễ nhầm)
            _defaultsFor = o.Id;
            var settle = X.Issue.Settlement(o.Id).Where(x => x.PlaceId is not null).ToList();
            _key = settle.Where(x => x.Due > 0).Select(x => x.PlaceId).FirstOrDefault(pid => keys.Any(k => k.Value == pid));
            _supPlace = settle.Where(x => x.Due < 0).Select(x => x.PlaceId).FirstOrDefault(pid => supPlaces.Any(p => p.Id == pid));
            _recPlace = supPlaces.Select(p => (long?)p.Id).FirstOrDefault(pid => X.Issue.RecallCapacity(o.Id, pid!.Value).Cells.Values.Any(v => v > 0));
        }
        if (_key is not null && keys.All(k => k.Value != _key)) _key = null;
        if (_supPlace is not null && supPlaces.All(p => p.Id != _supPlace)) _supPlace = null;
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
        var isRecall = _sel is not null && DocText.Type(_sel) == "Thu hồi việc";
        var selCard = _sel is null ? null : Ui.Card($"{DocText.Type(_sel)} {_sel.DocNo} – {_sel.IssuePlace} · {DocText.Status(_sel.Status)}", DocText.PlacesAndPrint(_sel, Reload),
                isRecall && _sel.Status != "DRAFT" ? Ui.Text("Sản phẩm thu hồi: " + X.Issue.RecallText(_sel.Id), Ui.Navy, true) : null,
                isRecall && _sel.Status == "DRAFT" ? RecallActual(_sel) : DocText.Lines(_sel.Id),
                _sel.Status != "DRAFT" ? null : Ui.Row(
                    Ui.BtnAsync("Xác nhận", async () =>
                    {
                        if (!await Dialog.Confirm("Xác nhận phiếu", $"Xác nhận {DocText.Type(_sel)} {_sel.DocNo}? Không sửa được sau khi xác nhận.", "Xác nhận")) return;
                        if (isRecall) foreach (var (m, v) in _recNpl) X.Issue.SetActual(_sel.Id, m, Ui.Dec(v, "thực trả " + m));
                        X.Stock.Confirm(_sel.Id); _recNpl.Clear();
                        if (isRecall)
                        {   // việc tiếp theo của thu hồi: cấp lại phần vừa thu hồi cho chuyền / nơi khác (đơn có lại phần đó để cấp)
                            var (rNo, rText, rOrder) = (_sel.DocNo, X.Issue.RecallText(_sel.Id), o.Id);
                            App.Main.StatusAction($"Đã xác nhận phiếu thu hồi {rNo} – đơn có lại {rText} để cấp.",
                                ("Cấp lại cho nơi khác", () => { App.Main.Open("Cấp phát cho tổ", new IssueScreen(rOrder)); return Task.CompletedTask; }));
                        }
                        else App.Main.Status("Đã xác nhận phiếu.", "ok");
                        Reload();
                    }, primary: true),
                    Ui.BtnAsync("Hủy phiếu nháp", async () =>
                    {
                        if (!await Dialog.Confirm("Hủy phiếu nháp", $"Hủy phiếu nháp {_sel.DocNo}?", "Hủy phiếu", danger: true)) return;
                        X.Stock.DeleteDraft(_sel.Id, "Hủy phiếu nháp"); _sel = null; _recNpl.Clear(); Reload();
                    }, danger: true)));
        if (selCard is not null) Ui.FocusLater(selCard);
        // cùng kiểu thẻ với các màn gom thẻ (HubScreen): thẻ đang mở nền navy chữ trắng
        var bar = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 4 };
        var tabs = new Border { Background = Avalonia.Media.Brush.Parse("#EFEDE6"), CornerRadius = new Avalonia.CornerRadius(10), Padding = new Avalonia.Thickness(4), HorizontalAlignment = HorizontalAlignment.Left, Child = bar };
        foreach (var (t, label) in new[] { (Tab.Tra, TabTra), (Tab.BoSung, TabBoSung), (Tab.ThuHoi, TabThuHoi) })
        {
            var tb = new Button { Content = label, Padding = new Avalonia.Thickness(18, 7), CornerRadius = new Avalonia.CornerRadius(8), FontWeight = Avalonia.Media.FontWeight.SemiBold };
            tb.Classes.Add("view-toggle"); tb.Classes.Add("tab"); tb.Classes.Add("ret-tab"); tb.Classes.Add(_tab == t ? "primary" : "sec");
            if (_tab == t) tb.Classes.Add("active");
            var tt = t; tb.Click += (_, _) => { if (_tab != tt) { _tab = tt; Reload(); } };
            bar.Children.Add(tb);
        }
        return Ui.Col(
            Ui.Row(Ui.Label("Đơn hàng"), orderCb),
            selCard is not null && _sel!.Status == "DRAFT" ? selCard : null,
            tabs,
            _tab != Tab.Tra ? null : Ui.Sheet("Phiếu trả NPL", "Trả về kho", "muted",
                keys.Count == 0 ? Ui.Hint("Chưa có nơi nhận nào nhận NPL của đơn.") : Ui.Row(Ui.Label("Nơi nhận trả"), Ui.Combo(keys, _key, 420, v => { _key = v; _ret.Clear(); Reload(); }),
                    Ui.Btn("Nạp phần đang dư của nơi nhận", () =>
                    {
                        if (_key is not long p) { App.Main.Status("Chọn nơi nhận trả trước.", "warn"); return; }
                        LoadBalance(_ret, o.Id, p, true); Reload();
                        App.Main.Status(_ret.Count == 0 ? "Nơi nhận này không có NPL dư." : $"Đã nạp {_ret.Count} dòng đang dư.", _ret.Count == 0 ? "warn" : "ok");
                    })),
                keys.Count == 0 ? null : Balances(o.Id, _key),
                new LinesEditor(_ret, mats, "Số lượng trả").View,
                Ui.Row(Ui.Btn("Tạo phiếu trả nháp", () => Ui.Try(() =>
                {
                    var place = _key ?? throw new BusinessException("Chọn nơi nhận.");
                    var id = X.Issue.CreateReturn(o.Id, place, X.Q.NextNo("TR"), LinesEditor.Read(_ret, "số lượng trả"));
                    X.Places.SetDocPlaces(id, place, X.Places.DefaultInTo == place ? null : X.Places.DefaultInTo);
                    _ret.Clear(); _sel = X.Q.Docs(null, o.Id).First(d => d.Id == id); Reload();
                }, "Đã tạo phiếu trả nháp – kiểm tra rồi bấm Xác nhận."), primary: true))),
            _tab != Tab.BoSung ? null : Ui.Sheet("Phiếu cấp bổ sung", "Bù thiếu / thay hỏng", "warn",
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
            _tab != Tab.ThuHoi ? null : RecallSheet(o.Id, supPlaces.Select(p => (p.Id, p.Name)).ToList()),
            Ui.Card("Phiếu trả / thu hồi / cấp bổ sung của đơn", Ui.SearchList("return-docs", docs, DocText.OrderCols, d => { if (d is not null && d.Id != _sel?.Id) { _sel = d; _recNpl.Clear(); Reload(); } }, 240, d => d.Id == _sel?.Id)),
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
    public override string Title => "Sổ dư thiếu theo phiếu cấp";   // UX-22 (mục 78): trước "Cân đối cấp phát" – dễ nhầm với "Cân đối tổ"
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
        var dư = t.Rows.Count(r => ((string)t.Val(r, "Kết luận")!).StartsWith("Dư")); var thiếu = t.Rows.Count(r => (string)t.Val(r, "Kết luận")! == "Thiếu");
        var chưaCấp = t.Filters.Any(f => f.StartsWith("Chưa cấp"));
        return Ui.Col(
            Ui.Row(Ui.Label("Đơn hàng"), orderCb, Ui.Chip(o.Status == "OPEN" ? "Đang mở" : "Đã đóng", o.Status == "OPEN" ? "ok" : "muted")),
            Ui.Banner(string.Join("\n", t.Filters.Where(f => f.StartsWith("Kết luận") || f.StartsWith("Chưa cấp") || f.StartsWith("Cấp vượt"))), dư > 0 ? "bad" : thiếu > 0 || chưaCấp ? "warn" : "ok"),
            t.Rows.Count == 0 ? Ui.Hint("Đơn chưa cấp phát.") : Ui.Table(t, maxHeight: 520),
            Ui.Card("Tiến độ cấp theo size", Ui.Table(Ui.Form(X.Reports.IssueProgress(o.Id), o.Id), maxHeight: 360)),
            o.Status != "OPEN" ? null : Actions(o.Id, Reload),
            WriteOffBox(o),
            Ui.Row(o.Status != "OPEN" ? null : Ui.BtnAsync("Đóng đơn", async () => await CloseFlow(o.Id, o.No, Reload), primary: true),
                Ui.Btn("Bảng NPL cho khách hàng", () => App.Main.Open("Bảng NPL cho khách hàng", new ReportScreen("cust", o.CustomerId, o.Id)))));
    }

    /// <summary>Việc xử lý theo từng nơi nhận: trả phần dư / bù phần thiếu, mở phiếu đã điền sẵn từ sổ cân đối.</summary>
    static Control? Actions(long orderId, Action reload)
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
                dư.Count == 0 ? null : Ui.BtnAsync("Duyệt hao hụt…", async () =>
                {
                    var what = string.Join("\n", dư.Select(x => $"  {x.Material}: {Ui.N(x.Due)} {x.Unit}"));
                    if (await Dialog.ReasonAndPin("Duyệt hao hụt – " + g.Key.Place, $"Phần {g.Key.Place} không trả lại được (đã nhập phiếu trả phần còn dùng được):\n{what}\n\nGhi hao hụt của {g.Key.Place}, không đổi tồn kho. Còn vải / phụ liệu trả được thì bấm \"Trả phần dư về kho\" trước.") is not string why) return;
                    App.X.Issue.WriteOff(orderId, g.Key.Item1, dư.Select(x => (x.Material, x.Due)).ToList(), App.X.Q.NextNo("HH"), why);
                    App.Main.Status($"Đã duyệt hao hụt của {g.Key.Place}.", "ok"); reload();
                }),
                thiếu.Count == 0 ? null : Ui.Btn("Bù phần thiếu", () => App.Main.Open(ReturnScreen.ScreenTitle, new ReturnScreen(orderId, g.Key.Item1, ReturnScreen.Prefill.Shortage)))));
        }
        return card;
    }

    /// <summary>Các dòng hao hụt đã duyệt của đơn: lý do, ngày; đơn còn mở thì hủy được (lý do + PIN) – phần đó trở lại là dư.</summary>
    Control? WriteOffBox(OrderRow o)
    {
        var rows = X.Issue.WriteOffs(o.Id);
        if (rows.Count == 0) return null;
        var card = Ui.Card("Hao hụt đã duyệt"); var col = (StackPanel)card.Child!;
        foreach (var w in rows)
            col.Children.Add(Ui.Row(Ui.Text($"{w.DocNo} · {w.Place} · {w.Material} {Ui.N(w.Qty)} {w.Unit}", null, true), Ui.Text($"{w.Reason} · {Ui.D(w.At)}", Ui.Muted),
                o.Status != "OPEN" ? null : Ui.BtnAsync("Hủy duyệt…", async () =>
                {
                    if (await Dialog.ReasonAndPin("Hủy duyệt hao hụt " + w.DocNo, $"{w.Material} {Ui.N(w.Qty)} {w.Unit} trở lại là dư của {w.Place} (phải trả kho, điều chuyển hoặc duyệt lại).") is not string why) return;
                    X.Issue.CancelWriteOff(w.Id, X.Q.NextNo("HH"), why); App.Main.Status("Đã hủy duyệt hao hụt.", "ok"); Reload();
                })));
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
