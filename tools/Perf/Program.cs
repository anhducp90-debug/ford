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
