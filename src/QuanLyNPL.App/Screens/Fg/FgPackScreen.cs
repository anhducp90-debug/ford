using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

/// <summary>Đóng thùng / kiện: khai báo nhiều dòng (dãy số, size, số bộ), xác nhận đã đóng theo dòng – chặn đóng quá số đã khai và sai quy cách.</summary>
public sealed class FgPackScreen : Screen
{
    public override bool Wider => true;
    public override string Title => "Đóng thùng / kiện";
    public override string Subtitle => "Bảng theo size: tồn chưa đóng, bộ / thùng (nhớ theo mã hàng), số thùng đóng được, đánh số tự tiếp / dãy / cố định – một nút Đóng thùng (hoặc chỉ khai báo trước để in checklist cho tổ đóng gói). Thùng nhiều size quy cách riêng: Khai báo nâng cao. Thùng đã khai báo trước: xác nhận nhanh theo dãy.";
    long? _order; string _fixKind = FinishedGoodsService.Thung, _fixNums = "";
    readonly List<Fg.Row> _decl = new(), _conf = new();
    /// <summary>Trạng thái từng dòng của bảng đóng thùng theo size.</summary>
    sealed class PlanRow { public string PerPack = "", Count = "", Start = "", Fixed = ""; public FgNumbering Mode = FgNumbering.Auto; public bool CountTouched; }
    readonly Dictionary<string, PlanRow> _plan = new();
    long? _planFor; bool _packNow = true, _mix, _adv; string _mixCap = "", _planKind = FinishedGoodsService.Thung, _qFrom = "", _qTo = "";

    public FgPackScreen(long? orderId = null) { _order = orderId; }

    static readonly Opt<FgNumbering>[] Modes = { new("Tự đánh số tiếp", FgNumbering.Auto), new("Dãy: số bắt đầu", FgNumbering.Range), new("Số cố định", FgNumbering.Fixed) };

    /// <summary>
    /// Bảng đóng thùng theo size: tồn chưa đóng, bộ / thùng (nhớ theo mã hàng × size), đóng được, lẻ, số thùng lần này, cách đánh số;
    /// tùy chọn gom phần lẻ vào thùng ghép size; một nút "Đóng thùng" (khai báo + xác nhận đóng) hoặc chỉ khai báo trước.
    /// </summary>
    (Control fields, Control? actions, Control body) PlanCard(long o, Control orderBox)
    {
        var info = X.FgPlan.Sizes(o);
        if (_planFor != o) { _plan.Clear(); _planFor = o; }
        foreach (var z in info)
            if (!_plan.ContainsKey(z.Size))
            {
                var r = new PlanRow();
                if (z.Remembered is decimal pp) { r.PerPack = Ui.N(pp); var n = FgPlanSize.CanPack(z.Available(_packNow), pp); r.Count = n > 0 ? n.ToString() : ""; }
                _plan[z.Size] = r;
            }
        if (info.Count == 0) return (Ui.Row(Ui.Label("Đơn hàng", true), orderBox), null,
            Ui.Banner(Edition.IsLite ? "Đơn chưa có số lượng ở size nào." : "Đơn chưa cấp NPL Sản xuất (hoặc Cắt) và chưa nhập thành phẩm ở size nào – chưa đóng thùng được.", "info"));

        static decimal D(string t) => Num.TryDec(t, out var d) ? d : 0;
        static int I(string t) => int.TryParse(t.Trim(), out var n) ? n : 0;
        List<FgPlanInput> Inputs() => info.Select(z => { var r = _plan[z.Size]; return new FgPlanInput(z.Size, D(r.PerPack), I(r.Count), r.Mode, I(r.Start) is var st && st > 0 ? st : null, r.Fixed); })
            .Where(i => i.Count > 0 || i.SetsPerPack > 0).ToList();
        FgPlan Compute() => X.FgPlan.Plan(o, _planKind, Inputs(), _packNow, _mix, D(_mixCap) is var cap && cap > 0 ? cap : null);

        var g = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        string[] heads = { "Size", "Số bộ đơn", "Đã khai báo", _packNow ? "Tồn chưa đóng" : "Còn khai báo được", "Bộ / thùng", "Đóng được", "Lẻ", "Thùng lần này", "Đánh số", "", "Số thùng" };
        foreach (var _ in heads) g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        void Put(Control c, int r, int col) { c.Margin = new Thickness(0, 3, 12, 3); c.VerticalAlignment = VerticalAlignment.Center; while (g.RowDefinitions.Count <= r) g.RowDefinitions.Add(new RowDefinition(GridLength.Auto)); Grid.SetRow(c, r); Grid.SetColumn(c, col); g.Children.Add(c); }
        for (var j = 0; j < heads.Length; j++) Put(new TextBlock { Text = heads[j], Foreground = Ui.Muted, FontWeight = FontWeight.SemiBold, FontSize = 12.5 }, 0, j);
        var can = new Dictionary<string, TextBlock>(); var left = new Dictionary<string, TextBlock>(); var nums = new Dictionary<string, TextBlock>(); var counts = new Dictionary<string, TextBox>();
        var ppBoxes = new Dictionary<string, TextBox>();
        var summary = new TextBlock { FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        var mixText = new TextBlock { Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap };
        void Recalc()
        {
            foreach (var z in info)
            {
                var r = _plan[z.Size]; var avail = z.Available(_packNow); var pp = D(r.PerPack); var n = FgPlanSize.CanPack(avail, pp);
                can[z.Size].Text = pp > 0 ? $"{n} thùng" : "–";
                left[z.Size].Text = pp > 0 ? Ui.N(avail - Math.Min(I(r.Count), n) * pp) + " bộ" : Ui.N(avail) + " bộ";
                if (!r.CountTouched && pp > 0 && counts[z.Size].Text != (n > 0 ? n.ToString() : "")) { r.Count = n > 0 ? n.ToString() : ""; counts[z.Size].Text = r.Count; }
            }
            var plan = Compute();
            foreach (var z in info) nums[z.Size].Text = plan.NumbersBySize.TryGetValue(z.Size, out var l) && l.Count > 0 ? FinishedGoodsService.Ranges(l) : "";
            var mixed = plan.Packs.Where(p => p.Mixed).ToList();
            mixText.Text = !_mix ? "" : mixed.Count == 0 ? "Không có phần lẻ để gom." : "Thùng ghép: " + string.Join(" · ", mixed.Select(p => $"số {p.No}: " + string.Join(" + ", p.Lines.Select(x => $"{x.Size} × {Ui.N(x.Sets)}"))));
            summary.Text = plan.Errors.Count > 0 ? "SAI: " + string.Join("; ", plan.Errors.Take(4)) : plan.Packs.Count == 0 ? "Nhập bộ / thùng và số thùng."
                : $"Sẽ {(_packNow ? "đóng" : "khai báo")} {plan.Packs.Count} {FinishedGoodsService.KindLabel(_planKind).ToLowerInvariant()} ({FinishedGoodsService.Ranges(plan.Packs.Select(p => p.No))}), {Ui.N(plan.Sets)} bộ";
            summary.Foreground = plan.Errors.Count > 0 ? Ui.Bad : Ui.Navy;
        }
        for (var i = 0; i < info.Count; i++)
        {
            var z = info[i]; var r = _plan[z.Size]; var ri = i + 1;
            Put(new TextBlock { Text = z.Size, FontWeight = FontWeight.SemiBold, Foreground = Ui.Ink }, ri, 0);
            Put(new TextBlock { Text = Ui.N(z.OrderedSets), Foreground = Ui.Ink, HorizontalAlignment = HorizontalAlignment.Right }, ri, 1);
            Put(new TextBlock { Text = Ui.N(z.DeclaredSets) + (z.Pending > 0 ? $" (chờ {Ui.N(z.Pending)})" : ""), Foreground = Ui.Muted }, ri, 2);
            var shown = _packNow ? z.Unpacked : z.Available(false);
            Put(new TextBlock { Text = Ui.N(shown) + (z.Available(_packNow) != shown ? $" (đóng được {Ui.N(z.Available(_packNow))})" : ""), Foreground = Ui.Ink, FontWeight = FontWeight.SemiBold }, ri, 3);
            var pp = Ui.Input(80, "bộ", r.PerPack); pp.HorizontalContentAlignment = HorizontalAlignment.Right; pp.Classes.Add("plan-pp"); pp.Tag = z.Size;
            pp.TextChanged += (_, _) => { r.PerPack = pp.Text ?? ""; Recalc(); }; Put(pp, ri, 4); ppBoxes[z.Size] = pp;
            can[z.Size] = new TextBlock { Foreground = Ui.Ink }; Put(can[z.Size], ri, 5);
            left[z.Size] = new TextBlock { Foreground = Ui.Muted }; Put(left[z.Size], ri, 6);
            var cn = Ui.Input(80, "0", r.Count); cn.HorizontalContentAlignment = HorizontalAlignment.Right; cn.Classes.Add("plan-count"); cn.Tag = z.Size; counts[z.Size] = cn;
            cn.TextChanged += (_, _) => { if (cn.Text != r.Count) { r.Count = cn.Text ?? ""; r.CountTouched = true; } Recalc(); }; Put(cn, ri, 7);
            var mcb = Ui.Combo(Modes, r.Mode, 160, v => { r.Mode = v; Reload(); }); mcb.Classes.Add("plan-mode"); mcb.Tag = z.Size; Put(mcb, ri, 8);
            if (r.Mode == FgNumbering.Range) { var st = Ui.Input(90, "số bắt đầu", r.Start); st.Classes.Add("plan-start"); st.TextChanged += (_, _) => { r.Start = st.Text ?? ""; Recalc(); }; Put(st, ri, 9); }
            else if (r.Mode == FgNumbering.Fixed) { var fx = Ui.Input(150, "vd. 3, 7, 12", r.Fixed); fx.TextChanged += (_, _) => { r.Fixed = fx.Text ?? ""; Recalc(); }; Put(fx, ri, 9); }
            nums[z.Size] = new TextBlock { Foreground = Ui.Navy, FontWeight = FontWeight.SemiBold, Tag = z.Size }; nums[z.Size].Classes.Add("plan-nums"); Put(nums[z.Size], ri, 10);
        }
        Recalc();
        // UX-18 (mục 76): cả đơn cùng quy cách thì gõ một lần cho mọi size (ô từng size vẫn sửa được)
        var allPp = Ui.Input(80, "bộ", info.Select(z => _plan[z.Size].PerPack).Distinct().Count() == 1 ? _plan[info[0].Size].PerPack : "");
        allPp.HorizontalContentAlignment = HorizontalAlignment.Right; allPp.Classes.Add("plan-pp-all");
        allPp.TextChanged += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(allPp.Text)) return;
            foreach (var z in info) { _plan[z.Size].PerPack = allPp.Text!; _plan[z.Size].CountTouched = false; if (ppBoxes[z.Size].Text != allPp.Text) ppBoxes[z.Size].Text = allPp.Text; }
            Recalc();
        };
        var allRow = info.Count < 2 ? null : Ui.Row(Ui.Label("Bộ / thùng cho mọi size"), allPp,
            Ui.Hint(info.Any(z => z.Remembered is not null) ? "Gợi ý theo lần đóng trước của mã hàng (hoặc thùng carton trong BOM đóng gói). Size nào khác quy cách thì sửa ở dòng đó." : "Gõ một lần cho cả đơn; size nào khác quy cách thì sửa ở dòng đó."));
        var mode = new WrapPanel();
        var grp = Ui.Group("pn");
        foreach (var (v, label) in new[] { (true, "Đóng ngay (khai báo + xác nhận đã đóng)"), (false, "Chỉ khai báo trước (chưa đóng, để in checklist đóng gói)") })
        {
            var rb = new RadioButton { Content = label, GroupName = grp, IsChecked = _packNow == v, MinHeight = 34, Margin = new Thickness(0, 0, 16, 0) };
            rb.IsCheckedChanged += (_, _) => { if (rb.IsChecked == true && _packNow != v) { _packNow = v; foreach (var x in _plan.Values) x.CountTouched = false; Reload(); } };
            mode.Children.Add(rb);
        }
        var mix = new CheckBox { Content = "Gom phần lẻ vào thùng ghép size", IsChecked = _mix };
        mix.IsCheckedChanged += (_, _) => { _mix = mix.IsChecked == true; Reload(); };
        var cap = Ui.Input(80, "bộ / thùng", _mixCap); cap.TextChanged += (_, _) => { _mixCap = cap.Text ?? ""; Recalc(); };
        var actions = Ui.ActionBar(summary,
                Ui.Btn("Điền tất cả theo tồn", () =>
                {
                    var total = 0;
                    foreach (var z in info) { var r = _plan[z.Size]; var n = FgPlanSize.CanPack(z.Available(_packNow), D(r.PerPack)); r.Count = n > 0 ? n.ToString() : ""; r.CountTouched = true; total += Math.Max(0, n); }
                    Reload();
                    App.Main.Status(total > 0 ? $"Đã điền theo tồn: {total} thùng / kiện lần này." : "Không đủ tồn để đóng thêm thùng nào (hoặc chưa nhập số bộ / thùng).", total > 0 ? "ok" : "muted");
                }),
                Ui.Btn("Bỏ trống", () => { foreach (var r in _plan.Values) { r.Count = "0"; r.CountTouched = true; } Reload(); App.Main.Status("Đã bỏ trống số thùng lần này.", "muted"); }),
                Ui.BtnAsync(_packNow ? "Đóng thùng" : "Khai báo trước", async () =>
                {
                    var inputs = Inputs(); var plan = Compute(); int n;
                    try { n = X.FgPlan.Execute(o, plan, inputs, _packNow); }
                    catch (PackagingShortException ex)
                    {
                        if (await Dialog.ReasonAndPin("Thiếu NPL đóng gói", ex.Message + "\n\nVẫn đóng: nhập lý do và PIN quản lý.") is not string why) return;
                        n = X.FgPlan.Execute(o, plan, inputs, _packNow, why);
                    }
                    App.Main.Status($"Đã {(_packNow ? "đóng" : "khai báo")} {n} {FinishedGoodsService.KindLabel(_planKind).ToLowerInvariant()}: {FinishedGoodsService.Ranges(plan.Packs.Select(p => p.No))}.", "ok");
                    _plan.Clear(); Reload();
                }, primary: true));
        return (Ui.Row(Ui.Label("Đơn hàng", true), orderBox, Ui.Label("Loại"), Ui.Combo(Fg.Kinds(), _planKind, 120, v => { _planKind = v ?? FinishedGoodsService.Thung; Reload(); }), Ui.Label("Cách đóng"), mode), actions,
            WorkPage.Panel("1. Đóng thùng theo size", null,
            allRow,
            new ScrollViewer { Content = g, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled },
            Ui.Row(mix, _mix ? Ui.Label("Sức chứa thùng ghép") : null, _mix ? cap : null, _mix ? Ui.Hint("bỏ trống = bộ / thùng lớn nhất") : null),
            _mix ? mixText : null,
            Ui.Hint("Bộ / thùng được nhớ theo mã hàng × size cho đơn sau. \"Tự đánh số tiếp\" nối tiếp chuỗi của dòng size phía trên (dòng đầu: sau số lớn nhất đã có), bỏ qua số đã dùng. Chọn \"Dãy\" ở dòng nào để bắt đầu chuỗi mới từ số đó (số kết thúc tự tính) – các dòng tự đánh bên dưới đánh tiếp theo; \"Số cố định\" để nhập danh sách.")));
    }

    protected override Control Build()
    {
        var (orderBox, oid) = Fg.OrderBox(_order, v => { _order = v; _decl.Clear(); _conf.Clear(); Reload(); });
        _order = oid;
        if (_order is not long o) return new WorkPage(Title, null, null, "", Subtitle, null, null, null, Ui.Banner("Không có đơn đang mở.", "warn"));
        var sizes = Fg.S.SizeStock(o);
        var active = Fg.S.ActiveSizes(o);
        var packs = Fg.S.Packs(o);
        var counts = Fg.S.PackCounts(o);

        // 1. Khai báo
        var declared = packs.SelectMany(p => p.Lines).GroupBy(l => l.Size).ToDictionary(g => g.Key, g => g.Sum(l => l.Sets));
        var cmp = string.Join(" · ", sizes.Where(s => active.Contains(s.Size) || declared.ContainsKey(s.Size)).Select(s => $"{s.Size}: {Ui.N(declared.GetValueOrDefault(s.Size))}/{Ui.N(s.OrderedSets)}"));
        var over = sizes.Where(s => declared.GetValueOrDefault(s.Size) > s.OrderedSets).ToList();
        var declPreview = new TextBlock { Foreground = Ui.Navy, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        void DeclPreview()
        {
            try
            {
                var rows = Fg.PackRows(_decl);
                if (rows.Count == 0) { declPreview.Text = ""; return; }
                var n = rows.GroupBy(r => r.Kind).Select(g => (g.Key, g.SelectMany(r => FinishedGoodsService.ParseNumbers(r.Numbers)).Distinct().Count()));
                var sets = rows.GroupBy(r => r.Size).Select(g => $"{g.Key}: {Ui.N(g.Sum(r => FinishedGoodsService.ParseNumbers(r.Numbers).Count * (r.Sets ?? 0)))}");
                declPreview.Text = "Sẽ khai báo " + string.Join(", ", n.Select(x => $"{x.Item2} {FinishedGoodsService.KindLabel(x.Key).ToLowerInvariant()}")) + " · bộ theo size: " + string.Join(" · ", sets);
                declPreview.Foreground = Ui.Navy;
            }
            catch (BusinessException ex) { declPreview.Text = ex.Message; declPreview.Foreground = Ui.Bad; }
        }
        var declRows = Fg.Rows(_decl, active, "Số bộ / thùng", DeclPreview, Reload);
        DeclPreview();
        var declare = new Expander { Header = "Khai báo nâng cao: dòng tự do (thùng nhiều size quy cách riêng, dãy số bất kỳ)", HorizontalAlignment = HorizontalAlignment.Stretch, IsExpanded = _adv || _decl.Any(r => r.Nums.Length > 0), Content = Ui.Col(
            active.Count == 0 ? Ui.Banner(Edition.IsLite ? "Đơn chưa có số lượng ở size nào – chưa khai báo thùng được." : "Đơn chưa cấp NPL Sản xuất (hoặc Cắt) và chưa nhập thành phẩm ở size nào – chưa khai báo thùng được.", "info") : null,
            active.Count == 0 ? null : declRows,
            declPreview,
            active.Count == 0 ? null : Ui.Row(Ui.Btn("Khai báo", () => Ui.Try(() =>
            {
                var n = Fg.S.DeclareRows(o, Fg.PackRows(_decl));
                App.Main.Status($"Đã khai báo {n} thùng / kiện.", "ok"); _decl.Clear(); Reload();
            }), primary: true)),
            Ui.Text("Đã khai báo / số bộ đơn theo size: " + (cmp.Length > 0 ? cmp : "chưa có"), over.Count > 0 ? Ui.Warn : Ui.Muted),
            over.Count > 0 ? Ui.Banner("Khai báo vượt số bộ đơn ở size " + string.Join(", ", over.Select(s => s.Size)) + " – kiểm tra lại quy cách.", "warn") : null) };

        // 2. Xác nhận đóng
        var status = counts.Count == 0 ? (Control)Ui.Hint("Chưa khai báo thùng / kiện.") : Ui.Col(counts.Select(cn =>
            (Control)Ui.Banner(cn.Text + (cn.Pending.Count == 0 ? " – đã đóng hết số đã khai báo, khai báo thêm nếu còn hàng." : ""), cn.Pending.Count == 0 ? "warn" : "info")).ToArray());
        var stockSizes = sizes.Where(s => active.Contains(s.Size)).ToList();
        var stockLine = stockSizes.Count == 0 ? null : "Tồn đồng bộ (bộ): " + string.Join(" · ", sizes.Where(s => active.Contains(s.Size)).Select(s => $"{s.Size}: {Ui.N(s.Synced)}" + (s.Limiting.Length > 0 ? $" (chờ {s.Limiting})" : "")));
        var pkgShort = sizes.Where(s => active.Contains(s.Size) && s.PackagingSets is decimal pk && pk < s.OrderedSets).ToList();
        var confPreview = new TextBlock { FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        void ConfPreview()
        {
            try
            {
                var rows = Fg.PackRows(_conf);
                if (rows.Count == 0) { confPreview.Text = ""; return; }
                var byKey = packs.ToDictionary(p => (p.Kind, p.No));
                var issues = new List<string>(); var ok = 0;
                foreach (var r in rows)
                    foreach (var n in FinishedGoodsService.ParseNumbers(r.Numbers))
                    {
                        if (!byKey.TryGetValue((r.Kind, n), out var p)) { issues.Add($"{FinishedGoodsService.KindLabel(r.Kind)} {n} chưa khai báo"); continue; }
                        if (p.PackedAt is not null) { issues.Add($"{p.KindLabel} {n} đã đóng"); continue; }
                        var l = p.Lines.FirstOrDefault(x => x.Size == r.Size);
                        if (l is null) issues.Add($"{p.KindLabel} {n} khai báo {p.SizesText}, không có size {r.Size}");
                        else if (r.Sets is decimal q && q != l.Sets) issues.Add($"{p.KindLabel} {n} size {r.Size} khai báo {Ui.N(l.Sets)} bộ, xác nhận {Ui.N(q)}");
                        else ok++;
                    }
                confPreview.Text = issues.Count == 0 ? $"Khớp khai báo: {ok} dòng thùng / kiện." : "SAI: " + string.Join("; ", issues.Take(6)) + (issues.Count > 6 ? $" … ({issues.Count} lỗi)" : "");
                confPreview.Foreground = issues.Count == 0 ? Ui.Ok : Ui.Bad;
            }
            catch (BusinessException ex) { confPreview.Text = ex.Message; confPreview.Foreground = Ui.Bad; }
        }
        var confRows = Fg.Rows(_conf, packs.SelectMany(p => p.Lines).Select(l => l.Size).Distinct().OrderBy(z => sizes.FindIndex(s => s.Size == z)).ToList(),
            "Số bộ (đối chiếu)", ConfPreview, Reload, "vd. 1-12 hoặc 1,4,9");
        ConfPreview();
        var fp = X.FgPlan.FirstPending(o, _planKind);
        if (_qFrom.Length == 0 && fp is { } f0) { _qFrom = f0.from.ToString(); _qTo = f0.to.ToString(); }
        var qf = Ui.Input(80, "từ số", _qFrom); qf.TextChanged += (_, _) => _qFrom = qf.Text ?? "";
        var qt = Ui.Input(80, "đến số", _qTo); qt.TextChanged += (_, _) => _qTo = qt.Text ?? "";
        var quick = fp is null ? null : Ui.Row(Ui.Label($"Xác nhận nhanh ({FinishedGoodsService.KindLabel(_planKind).ToLowerInvariant()} đang chờ)"), qf, qt,
            Ui.BtnAsync("Xác nhận đã đóng dãy này", async () =>
            {
                var range = _qTo.Trim().Length == 0 ? _qFrom.Trim() : $"{_qFrom.Trim()}-{_qTo.Trim()}";
                int n;
                try { n = Fg.S.ConfirmPacked(o, _planKind, range); }
                catch (PackagingShortException ex)
                {
                    if (await Dialog.ReasonAndPin("Thiếu NPL đóng gói", ex.Message + "\n\nVẫn đóng: nhập lý do và PIN quản lý.") is not string r) return;
                    n = Fg.S.ConfirmPacked(o, _planKind, range, r);
                }
                App.Main.Status($"Đã xác nhận đóng {n} {FinishedGoodsService.KindLabel(_planKind).ToLowerInvariant()} số {range}.", "ok");
                _qFrom = _qTo = ""; Reload();
            }, primary: true));
        var confirmBtn = packs.Count == 0 ? null : Ui.BtnAsync("Xác nhận đã đóng", async () =>
            {
                var rows = Fg.PackRows(_conf);
                int n;
                try { n = Fg.S.ConfirmRows(o, rows); }
                catch (PackagingShortException ex)
                {
                    if (await Dialog.ReasonAndPin("Thiếu NPL đóng gói", ex.Message + "\n\nVẫn đóng: nhập lý do và PIN quản lý.") is not string r) return;
                    n = Fg.S.ConfirmRows(o, rows, r);
                }
                var left = Fg.S.PackCounts(o);
                App.Main.Status($"Đã xác nhận đóng {n} thùng / kiện. " + string.Join(" · ", left.Select(c => $"{FinishedGoodsService.KindLabel(c.Kind)}: đã đóng {c.Packed.Count}/{c.Declared.Count}, còn {c.Pending.Count}")), "ok");
                _conf.Clear(); Reload();
            }, primary: true);
        var confirm = Ui.Form("2. Xác nhận đã đóng (thùng / kiện đã khai báo trước)", null, "", packs.Count == 0 ? null : Ui.ActionBar(confPreview, confirmBtn),
            status,
            quick,
            stockLine is null ? null : Ui.Text(stockLine, Ui.Ink),
            pkgShort.Count > 0 ? Ui.Hint("NPL đóng gói đã cấp (bộ): " + string.Join(" · ", pkgShort.Select(s => $"{s.Size}: {Ui.N(s.PackagingSets ?? 0)}/{Ui.N(s.OrderedSets)}"))) : null,
            packs.Count == 0 ? null : Ui.Hint("Mỗi dòng: số thùng đã đóng + size thực tế trong thùng (số bộ để đối chiếu, bỏ trống thì chỉ kiểm size). Thùng nhiều size: mỗi size một dòng cùng số thùng."),
            packs.Count == 0 ? null : confRows);

        // Sửa nhầm
        var fk = Ui.Combo(Fg.Kinds(), _fixKind, 120, v => _fixKind = v ?? FinishedGoodsService.Thung);
        var fn = Ui.Input(180, "số cần sửa, vd. 5-6", _fixNums); fn.TextChanged += (_, _) => _fixNums = fn.Text ?? "";
        var fix = Ui.Card("Sửa nhầm",
            Ui.Row(Ui.Label("Loại"), fk, Ui.Label("Số"), fn,
                Ui.BtnAsync("Bỏ xác nhận đóng…", async () =>
                {
                    if (await Dialog.ReasonAndPin("Bỏ xác nhận đóng", $"{FinishedGoodsService.KindLabel(_fixKind)} số {_fixNums}: bộ trở lại tồn đồng bộ. Nhập lý do và PIN quản lý.") is not string r) return;
                    var n = Fg.S.UndoPacked(o, _fixKind, _fixNums, r); App.Main.Status($"Đã bỏ xác nhận {n} số.", "ok"); _fixNums = ""; Reload();
                }),
                Ui.BtnAsync("Xóa khai báo", async () =>
                {
                    if (!await Dialog.Confirm("Xóa khai báo", $"Xóa khai báo {FinishedGoodsService.KindLabel(_fixKind).ToLowerInvariant()} số {_fixNums}? (chỉ xóa được số chưa đóng)")) return;
                    var n = Fg.S.DeletePacks(o, _fixKind, _fixNums); App.Main.Status($"Đã xóa {n} số.", "ok"); _fixNums = ""; Reload();
                }, danger: true)));

        var list = Ui.Card("Danh sách thùng / kiện", packs.Count == 0 ? Ui.Hint("Chưa khai báo thùng / kiện cho đơn này.") : Ui.Table(Fg.S.PackList(o)),
            packs.Any(p => p.PackedAt is not null) ? Ui.Col(Fg.PackingButtons(o), Ui.Hint("Packing list in mọi thùng / kiện đã đóng của đơn (kể cả đã xuất), gom dãy số cùng quy cách, cột số bộ theo size.")) : null);
        declare.PropertyChanged += (_, e) => { if (e.Property == Expander.IsExpandedProperty) _adv = declare.IsExpanded; };
        var (fields, actions, plan) = PlanCard(o, orderBox);
        return new WorkPage(Title, null, _packNow ? "Đóng ngay" : "Khai báo trước", _packNow ? "ok" : "muted", Subtitle, null, fields, actions, plan, Ui.Card(null, declare), confirm, ChecklistCard(o), list, fix);
    }

    bool _ckAll;
    /// <summary>Checklist cho bộ phận đóng gói (tem in theo mẫu khách hàng – không in từ phần mềm): mỗi thùng một dòng, cột tích đã đóng / đã dán tem.</summary>
    Control ChecklistCard(long o)
    {
        var cl = X.Fg.PackChecklist(o, !_ckAll);
        var all = new CheckBox { Content = "Gồm cả thùng / kiện đã đóng, đã xuất", IsChecked = _ckAll };
        all.IsCheckedChanged += (_, _) => { _ckAll = all.IsChecked == true; Reload(); };
        return Ui.Card("Checklist đóng gói (giao bộ phận đóng gói)",
            Ui.Hint("Khai báo thùng trước (\"Chỉ khai báo trước\"), rồi in checklist cho tổ đóng gói: mỗi thùng / kiện ghi size × số bộ, số chiếc từng chủng loại, cột tích Đã đóng và Đã dán tem KH. Tem in theo mẫu của khách hàng."),
            Ui.Row(all, new TextBlock { Text = $"{cl.Rows.Count} thùng / kiện", Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center }),
            cl.Rows.Count == 0 ? Ui.Hint(_ckAll ? "Đơn chưa khai báo thùng / kiện nào." : "Không có thùng / kiện đã khai báo mà chưa đóng.") :
            Ui.Row(Ui.BtnAsync("In checklist (PDF)", () => Ui.Export(cl, true), primary: true), Ui.BtnAsync("Xuất checklist Excel", () => Ui.Export(cl, false))));
    }
}
