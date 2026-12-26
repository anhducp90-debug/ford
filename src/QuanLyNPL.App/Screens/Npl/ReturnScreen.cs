using Avalonia.Controls;
using Avalonia.Layout;
using QuanLyNPL.Core;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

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
