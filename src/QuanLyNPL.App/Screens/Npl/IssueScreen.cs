using Avalonia.Controls;
using Avalonia.Layout;
using QuanLyNPL.Core;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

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
            BomNotice.For(o, () => { _lastKey = null; _actual.Clear(); _editFor = null; Reload(); }),
            draft,
            places.Count == 0
                ? Ui.Banner("Chưa có nơi nhận. Khai báo ở Hệ thống › Nơi xuất / Nơi nhận (ví dụ Nhà cắt, Tổ may 1, Tổ hoàn thiện).", "warn")
                : NewCard(o, places),
            Ui.Card("Phiếu cấp phát của đơn", Ui.SearchList("issue-docs", docs, DocText.OrderCols, d => { if (d is not null && d.Id != _sel?.Id) { _sel = d; _actual.Clear(); Reload(); } }, 240, d => d.Id == _sel?.Id)),
            _sel is null || _sel.Status == "DRAFT" ? null
                : Ui.Card($"Phiếu {_sel.DocNo} – {_sel.IssuePlace} · {DocText.Scope(_sel.Scope)} – đã xác nhận", QtyLine(_sel.Id), DocText.PlacesAndPrint(_sel, Reload), _sel.OrderId is long so ? MatrixBox(_sel.Id, so) : null, DocText.Lines(_sel.Id), CutBox(_sel.Id)));
    }

    /// <summary>Chi tiết theo vị trí của phiếu: Phiếu cắt (dòng BOM có cắt dài, in thành trang riêng) và NPL không cắt (trên phiếu in ghi ngay dưới tên NPL – mục 81).</summary>
    static Control? CutBox(long docId)
    {
        var all = App.X.Issue.CutList(docId);
        Control? One(bool cutting)
        {
            var cuts = all.Where(r => r.Dim is not null == cutting).ToList();
            if (cuts.Count == 0) return null;
            var multi = cuts.Select(x => x.Variant).Distinct().Count() > 1;
            var rows = cuts.Select(r => new object?[] { r.Material, r.MaterialName, (multi ? r.Variant + " · " : "") + (r.Part.Length > 0 ? r.Part : "(chung)"), r.Spec, r.Products,
                r.PerQty is null ? "" : Ui.N(r.Pieces) + (r.Dim is decimal d ? $" × {Ui.N(d)} {r.DimUnit}" : ""), $"{Ui.N(r.Usage)} {r.Unit}", r.Sizes }).ToList();
            var name = cutting ? "Phiếu cắt NPL" : "Định mức theo vị trí";
            return new Expander
            {
                Header = cutting ? $"{name} ({cuts.Count} dòng) – cắt bao nhiêu đoạn, dài bao nhiêu" : $"{name} ({cuts.Count} dòng) – NPL không cắt: dùng ở vị trí nào, bao nhiêu",
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Content = Ui.Col(Ui.Table(new ReportTable(name, Array.Empty<string>(), new[] { "Mã NPL", "Tên", "Vị trí", "Quy cách / SP", "Số SP", cutting ? "Số đoạn" : "Số chiếc", "Tổng", "Theo size (số SP)" }, rows), maxHeight: 420),
                    Ui.Hint("Theo định mức × số sản phẩm của phiếu, chưa gồm hao hụt. " + (cutting ? "In kèm phiếu thành trang Phiếu cắt để giao người cắt." : "Trên phiếu in, định mức và vị trí ghi ngay ở dòng NPL.")))
            };
        }
        var boxes = new[] { One(true), One(false) }.Where(x => x is not null).ToArray();
        return boxes.Length == 0 ? null : Ui.Col(boxes);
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
        bySize.PlaceholderText = "Điền phần còn lại của size…"; byVariant.Classes.Add(KeyNav.Skip); bySize.Classes.Add(KeyNav.Skip);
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
                    _sel = X.Q.Docs("OUT", o).First(d => d.Id == id); _actual.Clear(); _lastKey = null; Reload(); KeyNav.FocusEntryLater(this, "issue-actual");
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
