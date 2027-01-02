using Avalonia.Controls;
using Avalonia.Layout;
using QuanLyNPL.Core;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

/// <summary>
/// Chi tiết một đơn hàng (màn riêng): thông tin đơn (ngày đặt, hạn giao, trạng thái, khách hàng, mã hàng), số lượng theo size / chủng loại,
/// tình hình giao hàng, các chặng và thao tác. Sửa thông tin / số lượng ở màn Điều chỉnh đơn.
/// </summary>
public sealed class OrderDetailScreen : Screen
{
    public const string ScreenTitle = "Chi tiết đơn hàng";
    public override string Title => ScreenTitle;
    public override string Subtitle => "Xem đầy đủ một đơn. Sửa hạn giao, ngày đặt, số lượng: bấm Điều chỉnh đơn.";
    readonly long? _id; ReportTable? _cmp; long? _cmpOrder;
    DateTime? _dDue; string _dNote = ""; readonly Dictionary<string, string> _dSets = new(); long? _dSel;

    public OrderDetailScreen(long? orderId = null) { _id = orderId; if (orderId is not null) Opts.WorkingOrder = orderId; }

    protected override Control Build()
    {
        var o = _id is long id ? X.Q.Orders().FirstOrDefault(x => x.Id == id) : null;
        if (o is null) return Ui.Empty("Chưa chọn đơn hàng – chọn một đơn trong danh sách đơn hàng.", "orders", Ui.Btn("Danh sách đơn hàng", () => App.Main.Go("Đơn hàng"), primary: true));
        return Ui.Col(o.Status == "OPEN" ? BomNotice.For(o.Id, Reload) : null, DetailCard(o));
    }

    string _prog = "IN";

    /// <summary>
    /// Tiến độ theo ô chủng loại × size: đã cấp NPL từng khâu (Tổ cắt / Sản xuất / Đóng gói), đã nhập thành phẩm, đã xuất – mỗi ô "đã / đơn" + thanh;
    /// kèm bảng theo nơi nhận (đã cấp, đã nộp thành phẩm, còn phải nộp).
    /// </summary>
    Control ProgressBox(OrderRow o, List<OrderLine> lines, List<VariantRow> vars)
    {
        var views = new List<(string Key, string Label)>();
        if (!Edition.IsLite)
            foreach (var t in IssueScopes.Types)
                if (X.Issue.Objects(o.Id, t).Count > 0) views.Add((t, "Đã cấp " + IssueScopes.Label(t)));
        views.Add(("IN", "Đã nhập TP")); views.Add(("OUT", "Đã xuất"));
        if (views.All(v => v.Key != _prog)) _prog = views[0].Key;
        var sizes = lines.Select(l => l.DefaultSize).ToList();
        var byS = lines.ToDictionary(l => l.DefaultSize);
        decimal Ordered(string v, string sz) => byS[sz].PiecesOf(v, vars.First(x => x.Code == v).QtyPerSet);
        Func<string, string, decimal> done; Func<string, string, decimal> draft = (_, _) => 0m;
        if (_prog == "IN") { var rec = X.Fg.ReceivedPieces(o.Id); done = (v, sz) => rec.GetValueOrDefault((v, sz)); }
        else if (_prog == "OUT") { var sh = X.Fg.SizeStock(o.Id).ToDictionary(z => z.Size, z => z.Shipped); done = (v, sz) => sh.GetValueOrDefault(sz) * vars.First(x => x.Code == v).QtyPerSet; }
        else
        {
            var objs = X.Issue.Objects(o.Id, _prog).ToDictionary(ob => ob.Code);
            decimal Iss(string obj, string sz) => objs.TryGetValue(obj, out var ob) ? ob.Sizes.FirstOrDefault(p => p.Size == sz)?.Issued ?? 0 : 0;
            done = (v, sz) => objs.ContainsKey(v) ? Iss(v, sz) : Iss(IssueScopes.SetObject, sz) * vars.First(x => x.Code == v).QtyPerSet;   // khâu khai theo bộ: quy ra chiếc
            decimal Dr(string obj, string sz) => objs.TryGetValue(obj, out var ob) ? ob.Sizes.FirstOrDefault(p => p.Size == sz)?.Draft ?? 0 : 0;
            draft = (v, sz) => objs.ContainsKey(v) ? Dr(v, sz) : Dr(IssueScopes.SetObject, sz) * vars.First(x => x.Code == v).QtyPerSet;
        }
        var toggles = new WrapPanel();
        foreach (var (k, label) in views)
        {
            var b = Ui.Btn(label, () => { _prog = k; Reload(); }, primary: _prog == k); b.Classes.Add("view-toggle"); b.Margin = new Avalonia.Thickness(0, 0, 6, 6);
            toggles.Children.Add(b);
        }
        var view = CellMatrix.View(vars.Select(v => new MatrixRow(v.Code, v.Name, v.QtyPerSet)).ToList(), sizes, (v, sz) => done(v, sz),
            cell: (v, sz) => Ordered(v, sz) == 0 && done(v, sz) == 0 ? "–" : $"{Ui.N(done(v, sz))}/{Ui.N(Ordered(v, sz))}",
            totalLabel: "Tổng sản phẩm", progressOf: (v, sz) => Ordered(v, sz) == 0 ? null : done(v, sz) / Ordered(v, sz));
        view.Classes.Add("order-progress");
        var total = vars.Sum(v => sizes.Sum(sz => Ordered(v.Code, sz))); var did = vars.Sum(v => sizes.Sum(sz => done(v.Code, sz)));
        Control? places = null;
        if (!Edition.IsLite)
        {
            var src = X.Fg.Sources(o.Id);
            if (src.Count > 0)
                places = Ui.Table(new ReportTable("Theo nơi nhận", Array.Empty<string>(), new[] { "Nơi nhận", "Đã cấp NPL (SP)", "Đã nộp thành phẩm (SP)", "Còn phải nộp (SP)" },
                    src.Select(sx => new object?[] { sx.Place, sx.Issued, sx.Received, Math.Max(0, sx.Issued - sx.Received) }).ToList()), maxHeight: 220);
        }
        return Ui.Section("Tiến độ theo chủng loại × size", toggles,
            Ui.Text($"{views.First(v => v.Key == _prog).Label}: {Ui.N(did)} / {Ui.N(total)} sản phẩm ({Ui.N(Num.PctDone(did, total, 0))}%)" +
                (vars.Sum(v => sizes.Sum(sz => draft(v.Code, sz))) is var dr && dr > 0 ? $" · đang ở phiếu nháp: {Ui.N(dr)}" : ""), Ui.Navy, true),
            view, places is null ? null : Ui.Text("Theo nơi nhận (khâu ra thành phẩm):", Ui.Muted), places);
    }

    /// <summary>Thông tin đơn: các trường chính (có hạn giao, còn / quá bao nhiêu ngày), số bộ theo size và số chiếc từng chủng loại, tình hình giao.</summary>
    Control InfoCard(OrderRow o, List<OrderLine> lines, bool custom)
    {
        var prod = X.Q.Products().FirstOrDefault(p => p.Id == o.ProductId);
        var cust = X.Q.Customers().FirstOrDefault(k => k.Id == o.CustomerId);
        var vars = X.Q.Variants(o.ProductId);
        var today = DateTime.Today;
        string DueText() => o.DueDate is not DateTime d ? "chưa có" : Ui.D(d) + (o.Status != "OPEN" ? "" : d.Date < today ? $" – QUÁ HẠN {(today - d.Date).Days} ngày" : d.Date == today ? " – hôm nay" : $" – còn {(d.Date - today).Days} ngày");
        var dueKind = o.DueDate is DateTime dd && o.Status == "OPEN" ? (dd.Date < today ? "bad" : (dd.Date - today).TotalDays <= 7 ? "warn" : "ok") : "muted";
        var g = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto)); g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        g.ColumnDefinitions.Add(new ColumnDefinition(40, GridUnitType.Pixel));
        g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto)); g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        var fields = new (string k, Control v)[]
        {
            ("Số đơn", Ui.Text(o.No, Ui.Navy, true)), ("Trạng thái", Ui.Chip(o.Status == "OPEN" ? "Đang mở" : "Đã đóng", o.Status == "OPEN" ? "ok" : "muted")),
            ("Khách hàng", Ui.Text(cust is null ? o.CustomerCode : $"{cust.Code} – {cust.Name}")), ("Mã hàng", Ui.Text(prod is null ? o.ProductCode : $"{prod.Code} – {prod.Name}")),
            ("Ngày đặt", Ui.Text(Ui.D(o.OrderDate))), ("Hạn giao", Ui.Chip(DueText(), dueKind)),
            ("Tổng sản phẩm", Ui.Text($"{Ui.N(vars.Sum(v => lines.Sum(l => l.PiecesOf(v.Code, v.QtyPerSet))))} sản phẩm ({vars.Count} chủng loại × {lines.Count} size)", Ui.Ink, true)),
            ("Số bộ đồng bộ", Ui.Text(Ui.N(o.TotalSets) + " bộ" + (custom ? " · số chiếc đặt riêng theo chủng loại" : ""), Ui.Ink)),
        };
        for (var i = 0; i < fields.Length; i++)
        {
            var r = i / 2; var col = i % 2 == 0 ? 0 : 3;
            while (g.RowDefinitions.Count <= r) g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var k = new TextBlock { Text = fields[i].k, Foreground = Ui.Muted, Margin = new Avalonia.Thickness(0, 4, 14, 4), VerticalAlignment = VerticalAlignment.Center };
            var v = fields[i].v; v.Margin = new Avalonia.Thickness(0, 4, 0, 4); v.HorizontalAlignment = HorizontalAlignment.Left;
            Grid.SetRow(k, r); Grid.SetColumn(k, col); Grid.SetRow(v, r); Grid.SetColumn(v, col + 1); g.Children.Add(k); g.Children.Add(v);
        }
        // Bảng số lượng chuẩn: chủng loại × size (chiếc), tổng theo chủng loại, tổng sản phẩm theo size; số bộ đồng bộ dòng riêng
        var sizes = lines.Select(l => l.DefaultSize).ToList();
        var byS = lines.ToDictionary(l => l.DefaultSize);
        var mrows = vars.Select(v => new MatrixRow(v.Code, v.Name, v.QtyPerSet)).ToList();
        var products = vars.Sum(v => lines.Sum(l => l.PiecesOf(v.Code, v.QtyPerSet)));
        var matrix = CellMatrix.View(mrows, sizes, (v, sz) => byS[sz].PiecesOf(v, vars.First(x => x.Code == v).QtyPerSet),
            setRow: ("Số bộ đồng bộ", sz => byS[sz].Sets, "bộ"));
        matrix.Classes.Add("order-matrix");
        var heads = new[] { "Chủng loại" }.Concat(sizes).Append("Tổng").ToList();
        var qty = new ReportTable($"Số lượng đơn {o.No} – chủng loại × size (chiếc)", Array.Empty<string>(), heads,
            vars.Select(v => new object?[] { $"{v.Code} – {v.Name}" }.Concat(sizes.Select(sz => (object?)byS[sz].PiecesOf(v.Code, v.QtyPerSet)))
                .Append(lines.Sum(l => l.PiecesOf(v.Code, v.QtyPerSet))).ToArray())
            .Append(new object?[] { "Tổng sản phẩm" }.Concat(sizes.Select(sz => (object?)vars.Sum(v => byS[sz].PiecesOf(v.Code, v.QtyPerSet)))).Append(products).ToArray())
            .Append(new object?[] { "Số bộ đồng bộ" }.Concat(sizes.Select(sz => (object?)byS[sz].Sets)).Append(o.TotalSets).ToArray()).ToList());
        var dt = X.FgRep.Deliveries(orderId: o.Id); var dl = dt.Rows.FirstOrDefault();
        return Ui.Card($"Đơn {o.No} – {o.ProductCode} ({o.CustomerCode})",
            g,
            Ui.Row(Ui.Btn("Điều chỉnh đơn (hạn giao, số lượng)", () => App.Main.Open("Điều chỉnh đơn", new AdjustScreen(o.Id)), primary: o.Status == "OPEN"),
                Ui.Btn("Danh sách đơn hàng", () => App.Main.Go("Đơn hàng"))),
            Ui.Section("Số lượng đơn – chủng loại × size (chiếc)", matrix,
                Ui.Row(Ui.BtnAsync("Xuất Excel", () => Ui.Export(qty, false)), Ui.BtnAsync("Xuất PDF", () => Ui.Export(qty, true)))),
            ProgressBox(o, lines, vars),
            dl is null ? null : Ui.Text($"Giao hàng (kho thành phẩm): {dt.Val(dl, "Tình trạng")} · đã giao {Ui.Cell(dt.Val(dl, "Đã giao (bộ)"))} / {Ui.N(o.TotalSets)} bộ · còn {Ui.Cell(dt.Val(dl, "Còn lại (bộ)"))} bộ" + (dt.Val(dl, "Các đợt giao") is string sh && sh.Length > 0 ? " · các đợt: " + sh : ""), Ui.Ink));
    }

    /// <summary>Lịch giao: chia đơn thành các đợt giao (ngày + số bộ theo size); phần chưa chia là đợt cuối theo hạn giao của đơn. Xuất thành phẩm tự trừ đợt sớm nhất còn thiếu.</summary>
    Control? ScheduleCard(OrderRow o)
    {
        var open = o.Status == "OPEN";
        var has = X.Dlv.HasSchedule(o.Id);
        if (!open && !has) return null;
        var today = DateTime.Today;
        var st = X.Dlv.Status(o.Id);
        var t = new ReportTable($"Lịch giao đơn {o.No}", Array.Empty<string>(),
            new[] { "Đợt", "Ngày giao", "Số bộ theo size", "Tổng (bộ)", "Đã giao", "Còn lại", "Tình trạng", "Ghi chú" },
            st.Select(s => new object?[] { $"Đợt {s.Plan.No}" + (s.Plan.Remainder ? " (phần còn lại)" : ""), s.Plan.Due is DateTime d ? Ui.D(d) : "chưa có hạn giao",
                string.Join(", ", s.Plan.Sets.Select(z => $"{z.Size}: {Ui.N(z.Sets)}")), s.Plan.Total, s.ShippedTotal, s.Left, s.State(today), s.Plan.Note ?? "" }).ToList());
        var plans = st.Select(s => s.Plan).ToList();
        var selText = new TextBlock { Foreground = Ui.Muted, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
        var table = Ui.Table(t, r =>
        {
            var p = r is null ? null : plans.FirstOrDefault(x => r[0] is string s0 && s0.StartsWith($"Đợt {x.No}") && (s0.Length == $"Đợt {x.No}".Length || x.Remainder));
            _dSel = p?.Id;
            selText.Text = p is null ? "" : p.Remainder ? "Đợt phần còn lại tự tính – không xóa được." : $"Đã chọn {p.Label}.";
        }, 260);
        var help = has ? "Xuất thành phẩm tự trừ đợt sớm nhất còn thiếu; ở phiếu xuất có thể chọn đợt khác. Đợt cuối là phần chưa chia, theo hạn giao của đơn."
            : "Đơn chưa chia đợt: cả đơn giao theo hạn giao. Khi khách muốn nhận sớm một phần, thêm đợt giao bên dưới – phần còn lại tự thành đợt cuối.";
        if (!open) return Ui.Card("Lịch giao (đợt giao)", Ui.Hint(help), table);

        var rest = plans.FirstOrDefault(p => p.Remainder)?.Sets.ToDictionary(s => s.Size, s => s.Sets) ?? new();
        var date = Ui.DateBox(_dDue); date.Classes.Add("dlv-date");
        date.SelectedDateChanged += (_, _) => _dDue = date.SelectedDate;
        var w = new WrapPanel();
        foreach (var l in X.Orders.LoadLines(o.Id))
        {
            var z = l.DefaultSize; var left = rest.GetValueOrDefault(z);
            var tb = Ui.Input(70, "0", _dSets.GetValueOrDefault(z, "")); tb.HorizontalContentAlignment = HorizontalAlignment.Right; tb.Classes.Add("dlv-q"); tb.Tag = z;
            tb.IsEnabled = left > 0;
            tb.TextChanged += (_, _) => _dSets[z] = tb.Text ?? "";
            w.Children.Add(new StackPanel { Margin = new Avalonia.Thickness(0, 0, 10, 6), Children = { new TextBlock { Text = z, Foreground = Ui.Muted, FontSize = 12.5 }, tb,
                new TextBlock { Text = $"còn chia {Ui.N(left)}", FontSize = 11.5, Foreground = left > 0 ? Ui.Muted : Ui.Warn } } });
        }
        var note = Ui.Input(260, "Ghi chú (vd. khách nhận sớm)", _dNote); note.TextChanged += (_, _) => _dNote = note.Text ?? "";
        return Ui.Card("Lịch giao (đợt giao)",
            Ui.Hint(help),
            table,
            has ? Ui.Row(Ui.BtnAsync("Xóa đợt đã chọn…", async () =>
            {
                if (_dSel is not long sid) throw new BusinessException("Chọn một đợt khai báo trong bảng (đợt phần còn lại không xóa được).");
                var p = plans.First(x => x.Id == sid);
                if (!await Dialog.Confirm("Xóa đợt giao", $"Xóa {p.Label}? Số bộ của đợt trở về phần còn lại; phiếu xuất đã chọn đợt này chuyển sang tự trừ.", "Xóa", danger: true)) return;
                X.Dlv.Delete(sid); _dSel = null;
                App.Main.Status($"Đã xóa {p.Label}.", "ok"); Reload();
            }, danger: true), selText) : null,
            Ui.Text("Thêm đợt giao:", Ui.Muted),
            Ui.Row(Ui.Label("Ngày giao", true), date, Ui.Label("Ghi chú"), note),
            rest.Count == 0 ? Ui.Hint("Đã chia hết số bộ của đơn vào các đợt.") : w,
            Ui.Row(
                Ui.Btn("Thêm đợt giao", () => Ui.Try(() =>
                {
                    if (_dDue is not DateTime due) throw new BusinessException("Chọn ngày giao của đợt.");
                    var sets = _dSets.Where(kv => !string.IsNullOrWhiteSpace(kv.Value)).Select(kv => new FgSizeSets(kv.Key, Ui.Dec(kv.Value, "số bộ size " + kv.Key))).ToList();
                    X.Dlv.Add(o.Id, due, sets, _dNote);
                    _dDue = null; _dNote = ""; _dSets.Clear(); Reload();
                }, "Đã thêm đợt giao."), primary: true),
                rest.Count == 0 ? null : Ui.Btn("Điền toàn bộ phần còn lại", () => { foreach (var kv in rest) _dSets[kv.Key] = Ui.N(kv.Value); Reload(); })));
    }

    /// <summary>Vòng đời đơn: 7 chặng, trạng thái từng chặng và nút việc tiếp theo (mở phiếu điền sẵn).</summary>
    Control Stages(OrderRow o)
    {
        var stages = X.Flow.Stages(o.Id);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(string.Join(",", stages.Select(_ => "*"))), Margin = new Avalonia.Thickness(0, 4, 0, 8) };
        for (var i = 0; i < stages.Count; i++)
        {
            var st = stages[i];
            var (bg, fg, mark) = st.State switch
            {
                "done" => (Ui.OkSoft, Ui.Ok, "✓"), "bad" => (Ui.BadSoft, Ui.Bad, "!"), "warn" => (Ui.WarnSoft, Ui.Warn, "!"),
                "active" => (Ui.AccentSoft, Ui.Accent, "→"), _ => (Ui.Surface2, Ui.Muted, "·")
            };
            var box = new StackPanel { Spacing = 2, Children = {
                new TextBlock { Text = $"{mark} {i + 1}. {st.Name}", Foreground = fg, FontWeight = Avalonia.Media.FontWeight.SemiBold },
                new TextBlock { Text = st.Detail, Foreground = Ui.Ink, FontSize = 12, TextWrapping = Avalonia.Media.TextWrapping.Wrap } } };
            var target = o; var action = st.Action;
            if (action is not null && o.Status == "OPEN")
                box.Children.Add(Ui.Btn(action switch { "bom" => "Khai báo BOM", "check" => "Kiểm tra", "receipt-short" => "Nhập phần thiếu", "issue" => "Cấp phát", "issue-draft" => "Mở phiếu nháp", "settle" => "Quyết toán", "close" => "Đóng đơn", _ => "Mở" }, () =>
                {
                    switch (action)
                    {
                        case "bom": App.Main.Open("BOM & định mức", new BomScreen(target.ProductId)); break;
                        case "check": App.Main.Open("Kiểm tra đáp ứng", new CheckScreen(target.Id)); break;
                        case "receipt-short": App.Main.Open("Phiếu nhập", new ReceiptScreen(shortForOrder: target.Id)); break;
                        case "issue": App.Main.Open("Cấp phát cho tổ", new IssueScreen(target.Id)); break;
                        case "issue-draft": App.Main.Open("Cấp phát cho tổ", new IssueScreen(target.Id, st.DocId)); break;
                        case "settle": App.Main.Open("Quyết toán & đóng đơn", new SettleScreen(target.Id)); break;
                        case "close": _ = SettleScreen.CloseFlow(target.Id, target.No, Reload); break;
                    }
                }, primary: st.State is "active" or "bad"));
            if (box.Children.Count > 2 && box.Children[2] is Button sb) { sb.Padding = new Avalonia.Thickness(8, 5); sb.FontSize = 12.5; }   // 7 chặng ở 1366: nút gọn, không cắt chữ "Nhập phần thiếu" (BUG-03)
            var b = new Border { Background = bg, BorderBrush = fg, BorderThickness = new Avalonia.Thickness(0, 3, 0, 0), Padding = new Avalonia.Thickness(8, 6), Margin = new Avalonia.Thickness(0, 0, 4, 0), Child = box };
            Grid.SetColumn(b, i); grid.Children.Add(b);
        }
        return grid;
    }

    Control DetailCard(OrderRow o)
    {
        var d = X.Orders.CalculateDemand(o.Id);
        var lines = X.Orders.LoadLines(o.Id);
        var names = X.Q.Variants(o.ProductId).ToDictionary(v => v.Code, v => v.Name);
        var custom = OrderService.HasCustomPieces(X.Orders.LoadSnapshot(o.Id), lines);
        return Ui.Col(InfoCard(o, lines, custom), ScheduleCard(o), Ui.Card("Thao tác & tiến trình",
            // UX-13 (mục 78): bỏ nút trùng với nút trong 7 chặng (Kiểm tra đáp ứng, Cấp phát – chặng đang cần làm tự có nút)
            Ui.Row(
                Ui.Btn("Điều chỉnh đơn", () => App.Main.Open("Điều chỉnh đơn", new AdjustScreen(o.Id))),
                Edition.IsLite ? Ui.Btn("Nhập thành phẩm", () => App.Main.Open("Nhập thành phẩm", new FgReceiptScreen(o.Id))) : null,
                Edition.IsLite ? Ui.Btn("Tồn thành phẩm", () => App.Main.Go("Tồn thành phẩm")) : Ui.Btn("Quyết toán", () => App.Main.Open("Quyết toán & đóng đơn", new SettleScreen(o.Id))),
                o.Status == "OPEN"
                    ? Ui.BtnAsync("Đóng đơn", () => SettleScreen.CloseFlow(o.Id, o.No, Reload))
                    : Ui.Btn("Mở lại đơn", () => Ui.Try(() => { X.Orders.SetStatus(o.Id, true); Reload(); }, "Đã mở lại đơn.")),
                Ui.BtnAsync("Xóa đơn hàng…", async () =>
                {
                    try
                    {
                        if (!await Dialog.Confirm("Xóa đơn hàng", $"Xóa hẳn đơn {o.No}? Xóa kèm phiếu nháp, dòng đơn, giữ kho. Không hoàn tác được.", "Xóa", danger: true)) return;
                        X.Delete.DeleteOrder(o.Id);
                    }
                    catch (ConfirmedDocsException ex)
                    {
                        if (!await Dialog.GuardedDelete("Xóa đơn kèm phiếu đã xác nhận", ex.Message + " Phiếu nhập gắn với đơn được giữ lại.", r => X.Delete.DeleteOrder(o.Id, true, r))) return;
                    }
                    App.Main.Status($"Đã xóa đơn {o.No}.", "ok"); App.Main.Go("Đơn hàng");
                }, danger: true)),
            Edition.IsLite ? null : Stages(o),
            Edition.IsLite ? null : Ui.Row(
                Ui.BtnAsync("Đối chiếu với bảng tổng vật tư của khách (Excel)…", async () =>
                {
                    var path = await Ui.OpenPath("Chọn file tổng vật tư của khách hàng", "xlsx", "Bảng tính Excel");
                    if (path is null) return;
                    List<CustomerTotalRow> rows;
                    await using (var fs = ExcelFile.OpenRead(path)) rows = CustomerTotalsCompare.Read(fs);
                    _cmp = CustomerTotalsCompare.Compare(X.C, o.Id, rows); _cmpOrder = o.Id; Reload();
                }),
                Ui.BtnAsync("Tải mẫu file tổng vật tư", async () =>
                {
                    var path = await Ui.SaveDoc(Ui.KMauExcel, null, null, "Mau tong vat tu", "xlsx");
                    if (path is null) return;
                    using (var fs = File.Create(path)) CustomerTotalsCompare.WriteTemplate(fs);
                    App.Main.Status("Đã lưu mẫu: " + path, "ok");
                }),
                Ui.Hint("Dùng thẳng file của khách (STT · Tên NPL · Định mức · Đơn vị · SL hàng · Tổng vật tư): phần mềm tự tìm cột, khớp theo mã hoặc tên NPL.")),
            _cmp is not null && _cmpOrder == o.Id ? Ui.Col(
                Ui.Banner(_cmp.Filters.Last(), _cmp.Rows.All(r => (string)r[8]! == "KHỚP") ? "ok" : "warn"),
                Ui.Table(_cmp, maxHeight: 360),
                Ui.Row(Ui.BtnAsync("Xuất Excel kết quả đối chiếu", () => Ui.Export(_cmp, false)), Ui.Btn("Đóng kết quả", () => { _cmp = null; Reload(); }))) : null,
            d.IsComplete || Edition.IsLite ? null : Ui.Banner("CHƯA ĐỦ DỮ LIỆU: " + string.Join("; ", d.Issues.Select(i => i.Message).Distinct()), "warn"),
            null));   // UX-13 (mục 78): bỏ bảng "Phân rã theo chủng loại và size" – trùng bảng chủng loại × size ở khung thông tin đơn
    }
}
