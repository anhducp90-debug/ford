// Giàn thử app điện thoại: máy chủ nhận phiếu thật + dữ liệu mẫu, điều khiển bằng từng dòng lệnh (tools/PhoneRig/thu_app.js, thu_apk.sh).
//   dotnet run -- <dữ liệu mẫu .db.gz> [cổng]
using System.IO.Compression;
using System.Text.Json;
using QuanLyNPL.Data;

var db = Path.Combine(Directory.CreateTempSubdirectory("gsk_rig_").FullName, "data.db");
using (var i = new GZipStream(File.OpenRead(args[0]), CompressionMode.Decompress)) using (var o = File.Create(db)) i.CopyTo(o);
var c = Db.Open(db); FeatureService.Reload(c);
var stock = new StockService(c); var orders = new OrderService(c); var issue = new IssueService(c, stock, orders); var fg = new FinishedGoodsService(c, orders, issue);
var p = new PhoneService(c, stock, issue, new StockCountService(c, stock), fg, new PlaceService(c)) { OrgName = "Xưởng may mẫu" };
var gate = new object();
PhoneServer? srv = null;
void Up() { srv = new PhoneServer(p.PcId, (d, b) => { lock (gate) return Task.FromResult(p.Handle(d, b)); }, e => Console.Error.WriteLine(e)); srv.Start(args.Length > 1 ? int.Parse(args[1]) : 47616); }
Up();
void Say(object x) { Console.WriteLine(JsonSerializer.Serialize(x)); Console.Out.Flush(); }
Say(new { ready = srv!.Port });
while (Console.ReadLine() is string line)
{
    var a = line.Split('\t');
    try
    {
        lock (gate) switch (a[0])
        {
            case "pair": { var x = p.Pair(a[1]); Say(new { g = "gsk1", pc = p.PcId, d = x.DeviceUid, k = PhoneCrypto.B64Url(x.Key), h = new[] { a.Length > 2 ? a[2] : "127.0.0.1" }, p = srv!.Port }); break; }
            case "docs": Say(p.Docs(true).Select(d => new { d.Id, d.Kind, d.Target, d.Summary, d.Device, check = p.Check(d, PhoneService.DefaultDate(d)).Level, text = p.Check(d, PhoneService.DefaultDate(d)).Text, lines = p.Lines(d).Select(l => new { l.Code, l.Size, l.Qty, l.Compare }) })); break;
            case "ok": { var r = p.Confirm(long.Parse(a[1]), null, a.Length > 2 ? a[2] : null); Say(new { no = r.DocNo }); break; }
            case "no": p.Reject(long.Parse(a[1]), a[2]); Say(new { ok = true }); break;
            case "fix": p.SaveLines(long.Parse(a[1]), new Dictionary<int, decimal> { [int.Parse(a[2])] = decimal.Parse(a[3], System.Globalization.CultureInfo.InvariantCulture) }); Say(new { ok = true }); break;
            case "stock": Say(new { q = stock.OnHand(a[1]) }); break;
            case "revoke": foreach (var d in p.Devices()) p.Revoke(d.Id); Say(new { ok = true }); break;
            case "down": srv?.Dispose(); srv = null; Say(new { ok = true }); break;
            case "up": Up(); Say(new { port = srv!.Port }); break;
            case "cat": Console.WriteLine(p.Catalog().Json); Console.Out.Flush(); break;
            case "quit": srv?.Dispose(); return;
        }
    }
    catch (Exception e) { Say(new { err = e.Message }); }
}
