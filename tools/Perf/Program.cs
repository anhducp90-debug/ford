// Đo hiệu năng với dữ liệu cỡ một năm vận hành của xưởng: tạo dữ liệu lớn, mở từng màn hình (headless), ghi thời gian.
// Chạy: dotnet run -c Release --project tools/Perf [số đơn = 150]
using System.Diagnostics;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using QuanLyNPL.App;
using QuanLyNPL.Core;
using QuanLyNPL.Data;

var orders = args.Length > 0 ? int.Parse(args[0]) : 150;
var dataDir = Path.Combine(Path.GetTempPath(), "qlnpl_perf_" + Guid.NewGuid().ToString("N"));
Environment.SetEnvironmentVariable("QLNPL_DATA_DIR", dataDir);
Edition.IsAdmin = true; Edition.Apply();
AppBuilder.Configure<App>().UseSkia().WithInterFont().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
var x = new Ctx(dataDir); App.X = x;
var sw = Stopwatch.StartNew();
var rnd = new Random(7);
var cust = x.Cat.AddCustomer("KHP", "Khách đo hiệu năng");
var mats = Enumerable.Range(1, 120).Select(i => $"NPL{i:000}").ToList();
foreach (var m in mats) x.Cat.AddMaterial(m, "Nguyên phụ liệu " + m, m.EndsWith("0") ? "m" : "cái", cust);
var mcodes = x.Q.Materials(cust).Select(m => m.Code).ToList();
var sizes = new List<(string, string?, string?)>();
foreach (var v in new[] { "100", "110", "120", "130", "140" }) foreach (var h in new[] { "52", "56", "60", "64" }) sizes.Add(($"{v}/{h}", v, h));
var grid = x.Cat.AddGrid("GP", "Lưới 20 size", sizes);
var prods = new List<long>();
for (var p = 1; p <= 10; p++)
{
    var pid = x.Cat.AddProduct(cust, $"MHP{p:00}", "Mã hàng " + p, grid); prods.Add(pid);
    foreach (var (vc, g) in new[] { ("AO", "Áo"), ("QUAN", "Quần"), ("KHOAC", "Khác") })
    {
        var vid = x.Cat.AddVariant(pid, $"{vc}{p}", g + " " + p, g == "Khác" ? "Khác" : g, 1);
        foreach (var t in new[] { BomType.ToCat, BomType.SanXuat })
        {
            var b = x.Bom.CreateBom(vid, t);
            var lines = mcodes.OrderBy(_ => rnd.Next()).Take(20).SelectMany(m => sizes.Select(s => new BomLineInput(m, s.Item1, Math.Round((decimal)rnd.NextDouble() * 2 + 0.1m, 3)))).ToList();
            x.Bom.AddVersion(b, new DateTime(2026, 1, 1), lines);
        }
    }
}
Console.WriteLine($"danh mục + BOM: {sw.ElapsedMilliseconds} ms"); sw.Restart();
for (var r = 0; r < 60; r++) x.Stock.Confirm(x.Stock.CreateDraft("IN", $"NK{r:000}", mcodes.Select(m => (m, 100000m)).ToList()));
Console.WriteLine($"60 phiếu nhập: {sw.ElapsedMilliseconds} ms"); sw.Restart();
var places = Enumerable.Range(1, 8).Select(i => new PlaceService(x.C).Add($"TO{i}", "Tổ " + i, PlaceKind.CaHai)).ToList();
var issued = 0;
for (var o = 0; o < orders; o++)
{
    var pid = prods[o % prods.Count];
    var oid = x.Orders.CreateOrder(pid, $"DH{o:0000}", new DateTime(2026, 1, 1).AddDays(o * 2), sizes.Select(s => new OrderLine(s.Item1, rnd.Next(5, 40))).ToList());
    var vars = x.Issue.Variants(oid).Select(v => v.Code).ToArray();
    var cap = x.Issue.Capacity(oid, new[] { IssueScopes.ToCat }, vars).sizes.Where(s => s.MaxSets > 0).Select(s => new OrderLine(s.Size, s.MaxSets)).ToList();
    x.Issue.IssueNow(oid, places[o % places.Count], new[] { IssueScopes.ToCat }, vars, cap, $"PX{o:0000}"); issued++;
}
Console.WriteLine($"{orders} đơn + {issued} phiếu cấp: {sw.ElapsedMilliseconds} ms");
sw.Restart();
// Kho thành phẩm: mỗi đơn nhập đủ, đóng thùng 5 bộ / thùng, đóng 80 %, xuất một nửa số thùng đã đóng; 1/3 số đơn có lịch giao 2 đợt
x.Fg.Standalone = true;
var fgPlace = places[0]; var fgDocs = 0;
foreach (var o in x.Q.Orders(status: "OPEN"))
{
    var lines = x.Orders.LoadLines(o.Id);
    var vs = x.Fg.Variants(o.Id);
    x.Fg.Receive(o.Id, fgPlace, lines.SelectMany(l => vs.Select(v => new FgLineInput(v.Code, l.DefaultSize, l.Sets * v.QtyPerSet))).ToList(), $"NTP{o.Id:0000}"); fgDocs++;
    var no = 1; var rows = new List<FgPackRow>();
    foreach (var l in lines) { var n = (int)(l.Sets / 5); if (n == 0) continue; rows.Add(new FgPackRow(FinishedGoodsService.Thung, $"{no}-{no + n - 1}", l.DefaultSize, 5)); no += n; }
    if (rows.Count == 0) continue;
    x.Fg.DeclareRows(o.Id, rows);
    var packN = (int)((no - 1) * 0.8); if (packN == 0) continue;
    x.Fg.ConfirmPacked(o.Id, FinishedGoodsService.Thung, $"1-{packN}");
    if (o.Id % 3 == 0) x.Dlv.Add(o.Id, o.OrderDate.AddDays(20), new[] { new FgSizeSets(lines[0].DefaultSize, Math.Floor(lines[0].Sets / 2)) }, "Giao sớm");
    var shipN = packN / 2; if (shipN == 0) continue;
    x.Fg.ShipRows(o.Id, $"XTP{o.Id:0000}", new[] { new FgShipRow(FinishedGoodsService.Thung, "", $"1-{shipN}") }, null, null, null); fgDocs++;
}
Console.WriteLine($"kho thành phẩm: {fgDocs} phiếu nhập / xuất TP: {sw.ElapsedMilliseconds} ms");

if (Environment.GetEnvironmentVariable("PERF_CHECK") == "1")
{   // Kiểm tra tính đúng số liệu trên dữ liệu lớn: toàn vẹn + đối chiếu chéo
    var bad = 0;
    void Chk(bool ok, string what) { if (!ok) bad++; Console.WriteLine((ok ? "  ĐÚNG " : "  SAI  ") + what); }
    var iss = IntegrityService.Refresh(x.C);
    foreach (var i in iss.Where(i => i.Level == "Lỗi").Take(10)) Console.WriteLine("   lỗi toàn vẹn: " + i.Area + " – " + i.Message);
    Chk(iss.All(i => i.Level != "Lỗi"), $"kiểm tra toàn vẹn: {iss.Count(i => i.Level == "Lỗi")} lỗi, {iss.Count} mục");
    var cur = x.Reports.CurrentStock(); var nxt = x.Reports.InOutStock(new ReportFilter());
    decimal V(ReportTable t, object?[] r, string h) => t.Val(r, h) as decimal? ?? 0;
    var curMap = cur.Rows.ToDictionary(r => (string)r[0]!, r => V(cur, r, "Tồn thực tế"));
    var nxtEnd = nxt.Headers.Last(h => h.StartsWith("Tồn"));
    var diff = nxt.Rows.Where(r => r[0] is string code && curMap.ContainsKey(code) && Math.Abs(V(nxt, r, nxtEnd) - curMap[code]) > 0.001m).Take(5).ToList();
    Chk(diff.Count == 0, $"tồn cuối Nhập – xuất – tồn = Tồn hiện tại ({nxt.Rows.Count} dòng, cột {nxtEnd})" + string.Join("; ", diff.Select(r => $" {r[0]}: {V(nxt, r, nxtEnd)} ≠ {curMap[(string)r[0]!]}")));
    var onHand = mcodes.ToDictionary(m => m, m => x.Stock.OnHand(m));
    Chk(mcodes.All(m => Math.Abs(onHand[m] - curMap.GetValueOrDefault(m)) < 0.001m), "Tồn hiện tại = sổ kho (OnHand) từng NPL");
    var prog = x.Fg.Progress(); var dl = x.FgRep.Deliveries();
    var dlMap = dl.Rows.ToDictionary(r => (string)dl.Val(r, "Đơn hàng")!, r => V(dl, r, "Đã giao (bộ)"));
    Chk(prog.All(p => !dlMap.ContainsKey(p.OrderNo) || dlMap[p.OrderNo] == p.Shipped), $"thành phẩm: đã giao (báo cáo giao hàng) = đã xuất (tiến độ) – {prog.Count} đơn");
    var mv = x.FgRep.Movements(); var sumOut = mv.Rows.Sum(r => V(mv, r, "Xuất (bộ)"));
    Chk(sumOut == prog.Sum(p => p.Shipped), $"thành phẩm: tổng xuất theo kỳ ({sumOut}) = tổng đã xuất các đơn ({prog.Sum(p => p.Shipped)})");
    Chk(prog.All(p => p.Packed <= p.Received && p.Shipped <= p.Packed + 0.001m), "thành phẩm: đã xuất ≤ đã đóng ≤ đã nhập (đồng bộ) mọi đơn");
    Chk(prog.All(p => x.Fg.Packs(p.OrderId).Count(k => k.PackedAt is not null) == p.PacksPacked), "thành phẩm: số thùng đã đóng khớp danh sách thùng");
    foreach (var o in x.Q.Orders(status: "OPEN").Where(o => x.Dlv.HasSchedule(o.Id)).Take(20))
    {
        var st = x.Dlv.Status(o.Id);
        Chk(st.Sum(s => s.Plan.Total) == o.TotalSets && st.Sum(s => s.ShippedTotal) == prog.First(p => p.OrderId == o.Id).Shipped, $"lịch giao {o.No}: tổng đợt = số bộ đơn, tổng đã giao theo đợt = đã xuất");
    }
    var settle = x.Q.Orders(status: "OPEN").Take(30).SelectMany(o => x.Issue.Settlement(o.Id)).ToList();
    Chk(settle.All(s => s.Due == 0 || s.PlaceId is not null), "quyết toán: chênh lệch chỉ nằm ở nơi nhận cụ thể");
    Console.WriteLine($"KET QUA KIEM TRA SO LIEU: {bad} sai");
    return;
}
if (Environment.GetEnvironmentVariable("PERF_PARTS") == "1")
{
    var open = x.Q.Orders(status: "OPEN");
    void T(string n, Action<long> a) { var t = Stopwatch.StartNew(); foreach (var o in open) a(o.Id); Console.WriteLine($"{t.ElapsedMilliseconds,6} ms  {n} × {open.Count}"); }
    T("LoadSnapshot", id => x.Orders.LoadSnapshot(id));
    var snaps = open.ToDictionary(o => o.Id, o => (x.Orders.LoadSnapshot(o.Id), x.Orders.LoadLines(o.Id)));
    T("Calculate (đã nạp)", id => OrderService.Calculate(snaps[id].Item1, snaps[id].Item2));
    T("CalculateDemand", id => x.Orders.CalculateDemand(id));
    T("CheckOrder", id => x.Stock.CheckOrder(id, x.Orders));
    T("Settlement", id => x.Issue.Settlement(id));
    T("Progress", id => x.Issue.Progress(id));
    T("MaxSets", id => x.Reports.MaxSets(id));
    T("CheckOrder (trong ReadScope)", id => { using var _ = x.Stock.ReadScope(); x.Stock.CheckOrder(id, x.Orders); });
    var t1 = Stopwatch.StartNew(); x.Pulse.Load(null, DateTime.Today.AddDays(-30), DateTime.Today); Console.WriteLine($"{t1.ElapsedMilliseconds,6} ms  Pulse.Load");
    var t2 = Stopwatch.StartNew(); x.Dash.Load(new DashFilter(DateTime.Today.AddDays(-30), DateTime.Today), x.Orders); Console.WriteLine($"{t2.ElapsedMilliseconds,6} ms  Dash.Load");
    var t0 = Stopwatch.StartNew(); x.Flow.Todos(); Console.WriteLine($"{t0.ElapsedMilliseconds,6} ms  Todos");
    { var tt = Stopwatch.StartNew(); x.Flow.Todos(); Console.WriteLine($"{tt.ElapsedMilliseconds,6} ms  Todos (lần 2)"); }
    { var tt = Stopwatch.StartNew(); x.Fg.Progress(); Console.WriteLine($"{tt.ElapsedMilliseconds,6} ms  Fg.Progress (lần 1 trong đo này)"); }
    { var tt = Stopwatch.StartNew(); x.Fg.Progress(); Console.WriteLine($"{tt.ElapsedMilliseconds,6} ms  Fg.Progress (lần 2)"); }
    var t3 = Stopwatch.StartNew(); x.Fg.Progress(); Console.WriteLine($"{t3.ElapsedMilliseconds,6} ms  Fg.Progress");
    { var tt = Stopwatch.StartNew(); x.Flow.Safety(); Console.WriteLine($"{tt.ElapsedMilliseconds,6} ms  Flow.Safety"); }
    { var tt = Stopwatch.StartNew(); x.Flow.Setup(); Console.WriteLine($"{tt.ElapsedMilliseconds,6} ms  Flow.Setup"); }
    { var tt = Stopwatch.StartNew(); _ = x.LastBackup; Console.WriteLine($"{tt.ElapsedMilliseconds,6} ms  LastBackup"); }
    T("Fg.Variants", id => x.Fg.Variants(id));
    T("Fg.SizeStock", id => x.Fg.SizeStock(id));
    T("Fg.Packs", id => x.Fg.Packs(id));
    T("Fg.Sources", id => x.Fg.Sources(id));
    T("Fg.OrderedPieces", id => x.Fg.OrderedPieces(id));
    T("Dlv.HasSchedule+Status", id => { if (x.Dlv.HasSchedule(id)) x.Dlv.Status(id); });
    T("Issue.ProductionIssued", id => x.Issue.ProductionIssued(id));
    var t4 = Stopwatch.StartNew(); x.FgRep.Deliveries(); Console.WriteLine($"{t4.ElapsedMilliseconds,6} ms  FgRep.Deliveries");
    var t5 = Stopwatch.StartNew(); x.FgRep.Movements(); Console.WriteLine($"{t5.ElapsedMilliseconds,6} ms  FgRep.Movements");
    var t6 = Stopwatch.StartNew(); x.Reports.Daily(DateTime.Today); Console.WriteLine($"{t6.ElapsedMilliseconds,6} ms  Reports.Daily");
    var t7 = Stopwatch.StartNew(); x.Reports.CurrentStock(); Console.WriteLine($"{t7.ElapsedMilliseconds,6} ms  CurrentStock");
    // báo cáo tổng hợp nhiều đơn / cả năm (chủ xưởng mở hằng tuần)
    foreach (var (n, a) in new (string, Action)[] {
        ("Reports.Fulfillment (mọi đơn mở)", () => x.Reports.Fulfillment()),
        ("Reports.InOutStock (cả năm)", () => x.Reports.InOutStock(new ReportFilter())),
        ("Reports.TransactionHistory (cả năm)", () => x.Reports.TransactionHistory(new ReportFilter())),
        ("Reports.IssueReport (cả năm)", () => x.Reports.IssueReport(new ReportFilter())),
        ("Reports.LossReport (cả năm)", () => x.Reports.LossReport(new ReportFilter())) })
    { var tt = Stopwatch.StartNew(); a(); Console.WriteLine($"{tt.ElapsedMilliseconds,6} ms  {n}"); }
    return;
}
var w = new MainWindow { Width = 1440, Height = 900 }; App.Main = w; w.Show(); Pump();
w.TryUnlock(SetPin());
var results = new List<(string, long)>();
for (var m = 0; m < MainWindow.Modules.Length; m++)
    for (var i = 0; i < MainWindow.Modules[m].Items.Length; i++)
    {
        var t = Stopwatch.StartNew(); w.Navigate(m, i); Pump(); t.Stop();
        results.Add((MainWindow.Modules[m].Items[i].Title, t.ElapsedMilliseconds));
    }
foreach (var (n, ms) in results.OrderByDescending(r => r.Item2)) Console.WriteLine($"{ms,6} ms  {n}");
Console.WriteLine($"Tổng mở {results.Count} màn: {results.Sum(r => r.Item2)} ms");

string SetPin() { x.Pin.SetPin("1234"); return "1234"; }
void Pump() { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs(); }
