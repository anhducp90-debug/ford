using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Phiếu nhập trên điện thoại (mục 83, chủ dự án duyệt 27/12/2026): gửi về hộp chờ, xác nhận mới tính tồn.</summary>
[Collection("MasterData")]
public class PhoneTests
{
    static readonly DateTime D0 = new(2026, 1, 1);
    const string A = "110/56";

    sealed class Rig : IDisposable
    {
        public Fixture F = new(); public PhoneService P; public FinishedGoodsService Fg; public PhonePairing Pair; public string Inst = "may-dien-thoai-1"; public string Hash = "";
        public Rig(bool paired = true)
        {
            Fg = new(F.C, F.Orders, F.Iss); P = new(F.C, F.Stock, F.Iss, new StockCountService(F.C, F.Stock), Fg, new PlaceService(F.C));
            Pair = P.Pair("Điện thoại Kho 1");
            if (paired) Assert.True((bool)Sync()!["ok"]!);
        }
        public JsonObject? Sync(JsonArray? docs = null, string[]? ask = null, byte[]? key = null, TimeSpan? skew = null)
        {
            var rid = Guid.NewGuid().ToString("N");
            var req = new JsonObject { ["rid"] = rid, ["inst"] = Inst, ["now"] = DateTimeOffset.Now.Add(skew ?? default).ToUnixTimeMilliseconds(), ["hash"] = Hash, ["docs"] = docs ?? new(), ["ask"] = new JsonArray((ask ?? Array.Empty<string>()).Select(x => (JsonNode)x!).ToArray()) };
            var res = P.Handle(Pair.DeviceUid, PhoneCrypto.Seal(key ?? Pair.Key, Encoding.UTF8.GetBytes(req.ToJsonString()), PhoneCrypto.ReqAad(Pair.DeviceUid)));
            if (res is null) return null;
            return (JsonObject)JsonNode.Parse(PhoneCrypto.Open(Pair.Key, res, PhoneCrypto.ResAad(Pair.DeviceUid, rid))!)!;
        }
        public static JsonObject Doc(string uid, string kind, object data, DateTime? at = null, int rev = 1) => new()
        { ["uid"] = uid, ["rev"] = rev, ["kind"] = kind, ["at"] = new DateTimeOffset(at ?? DateTime.Now).ToUnixTimeMilliseconds(), ["data"] = JsonSerializer.SerializeToNode(data) };
        public string Send(JsonObject d, TimeSpan? skew = null) { var u = (string)d["uid"]!; return (string)Sync(new JsonArray(d), new[] { u }, skew: skew)!["st"]![u]!["s"]!; }
        public PhoneDocRow Only => P.Docs(true).Single();
        public void Dispose() => F.Dispose();
    }
    static object Npl(Rig r, params object[] lines) => new { cust = r.F.Cust, lines };

    [Fact]
    public void Receipt_WaitsUntilConfirmed_AndIsNeverDoubled()
    {
        using var r = new Rig();
        JsonObject D() => Rig.Doc("phieu-0001", "NPL", Npl(r, new { m = "VAI", q = "95.5", d = "100" }, new { m = "CHI", q = "3" }));
        Assert.Equal("WAIT", r.Send(D())); Assert.Equal("WAIT", r.Send(D()));   // mất phản hồi, gửi lại
        Assert.Equal(0m, r.F.Stock.OnHand("VAI"));
        var d = r.Only;
        Assert.Equal("ok", r.P.Check(d).Level); Assert.Equal(0m, r.F.Stock.OnHand("VAI")); Assert.Empty(new Queries(r.F.C).Docs("IN"));   // kiểm tra thử không ghi gì
        var (no, id) = r.P.Confirm(d.Id);
        Assert.Equal((95.5m, 3m), (r.F.Stock.OnHand("VAI"), r.F.Stock.OnHand("CHI")));
        Assert.Equal((100m, 3m), (new Queries(r.F.C).DocLines(id)[0].DocQty, new Queries(r.F.C).DocLines(id)[1].DocQty));
        Assert.Equal("DONE", r.Send(D()));
        Assert.Equal(no, (string)r.Sync(ask: new[] { "phieu-0001" })!["st"]!["phieu-0001"]!["no"]!);
        Assert.Throws<BusinessException>(() => r.P.Confirm(d.Id));
        Assert.Equal(95.5m, r.F.Stock.OnHand("VAI"));
    }

    [Fact]
    public void FailedConfirm_LeavesNothingBehind()
    {
        using var r = new Rig();
        r.Send(Rig.Doc("phieu-0001", "NPL", Npl(r, new { m = "VAI", q = "5" }, new { m = "LA", q = "1" })));
        Assert.Equal("bad", r.P.Check(r.Only).Level);
        Assert.Throws<BusinessException>(() => r.P.Confirm(r.Only.Id));
        Assert.Empty(new Queries(r.F.C).Docs("IN")); Assert.Equal("WAIT", r.Only.Status);
        r.P.Reject(r.Only.Id, "Sai khách hàng");
        var s = r.Sync(ask: new[] { "phieu-0001", "phieu-khong-co" })!["st"]!;
        Assert.Equal(("REJ", "Sai khách hàng", "NONE"), ((string)s["phieu-0001"]!["s"]!, (string)s["phieu-0001"]!["why"]!, (string)s["phieu-khong-co"]!["s"]!));
    }

    [Fact]
    public void Resend_NewerRevisionReplaces_ButNotAfterEditOnPc()
    {
        using var r = new Rig();
        r.Send(Rig.Doc("phieu-0001", "NPL", Npl(r, new { m = "VAI", q = "5" })));
        r.Send(Rig.Doc("phieu-0001", "NPL", Npl(r, new { m = "VAI", q = "7" }), rev: 2));
        r.Send(Rig.Doc("phieu-0001", "NPL", Npl(r, new { m = "VAI", q = "5" }), rev: 1));   // gói cũ tới muộn
        Assert.Equal("7", r.Only.Payload.Lines[0].Q);
        r.P.SaveLines(r.Only.Id, new Dictionary<int, decimal> { [0] = 8.25m });
        r.Send(Rig.Doc("phieu-0001", "NPL", Npl(r, new { m = "VAI", q = "9" }), rev: 3));
        Assert.Equal("8.25", r.Only.Payload.Lines[0].Q);
        Assert.Contains(new Queries(r.F.C).Audit(), a => a.Entity == "phone" && a.Before == "VAI: 7" && a.After == "VAI: 8,25");
    }

    [Fact]
    public void Issue_UsesDraftOnPc_AndNoticesChanges()
    {
        using var r = new Rig(); var f = r.F;
        f.BomAll(D0, new[] { new BomLineInput("VAI", "*", 1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", D0, new[] { new OrderLine(A, 10) });
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 100m) }));
        var x = f.IssueDraft(o, "X1");
        var cat = (JsonObject)r.Sync()!["cat"]!;
        Assert.Equal("20", (string)cat["iss"]![0]!["lines"]![0]![3]!);
        r.Send(Rig.Doc("phieu-0001", "ISSUE", new { doc = x, lines = new[] { new { m = "VAI", q = "18", s = "20" } } }));
        Assert.Equal("ok", r.P.Check(r.Only).Level); Assert.True(r.P.Lines(r.Only)[0].NeedLook); Assert.False(new Queries(f.C).DocLines(x)[0].Entered);
        r.Send(Rig.Doc("phieu-0002", "ISSUE", new { doc = x, lines = new[] { new { m = "VAI", q = "15", s = "15" } } }));   // soạn theo số phải cấp cũ
        var ds = r.P.Docs(true);
        Assert.Equal("warn", r.P.Check(ds[1]).Level);
        Assert.Equal("X1", r.P.Confirm(ds[0].Id).DocNo);
        Assert.Equal((82m, -2m), (f.Stock.OnHand("VAI"), f.Closing(o, "VAI")));
        Assert.Equal("bad", r.P.Check(ds[1]).Level);   // phiếu nháp đã xác nhận: phiếu thứ hai không trừ tồn lần nữa
        Assert.Empty((JsonArray)r.Sync()!["cat"]!["iss"]!);
    }

    [Fact]
    public void FinishedGoods_OverIssued_NeedsReason()
    {
        using var r = new Rig(); var f = r.F;
        f.BomAll(D0, new[] { new BomLineInput("VAI", "*", 1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", D0, new[] { new OrderLine(A, 10) });
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 100m) }));
        var x = f.IssueDraft(o, "X1"); f.Iss.SetActual(x, "VAI", 20m); f.Stock.Confirm(x);
        var fg = r.Sync()!["cat"]!["fg"]![0]!; var pl = (long)fg["p"]![0]!["id"]!;
        Assert.Equal((f.Place("TO1"), "10"), (pl, (string)fg["p"]![0]!["c"]![0]![2]!));
        r.Send(Rig.Doc("phieu-0001", "FG", new { order = o, place = pl, lines = new[] { new { m = "AO", z = A, q = "8" }, new { m = "QUAN", z = A, q = "12" } } }));
        Assert.Equal("over", r.P.Check(r.Only).Level);
        Assert.Equal(new[] { false, true }, r.P.Lines(r.Only).Select(l => l.NeedLook));
        Assert.Throws<FgOverOrderException>(() => r.P.Confirm(r.Only.Id));
        r.P.SaveLines(r.Only.Id, new Dictionary<int, decimal> { [1] = 10m });
        r.P.Confirm(r.Only.Id);
        Assert.Equal(18m, r.Fg.ReceiptCells(o, pl).Sum(x => x.Received));
    }

    /// <summary>Đếm lúc 8:05 được 90 (sổ 100). Sau đó xuất 30 rồi mới chốt: tồn đúng là 60, không phải 90.</summary>
    [Fact]
    public void Count_KeepsMovementsRecordedAfterCounting()
    {
        using var r = new Rig(); var f = r.F; var now = DateTime.Now;
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 100m), ("CHI", 10m) }));
        Db.Exec(f.C, "UPDATE stock_doc SET confirmed_at=$t", null, ("$t", Db.Date(now.AddHours(-3))));
        // phiếu nhập trên điện thoại TRƯỚC lúc đếm nhưng xác nhận SAU: hàng đã nằm trong số đếm, không cộng lần nữa
        r.Send(Rig.Doc("phieu-nhap", "NPL", Npl(r, new { m = "CHI", q = "5" }), now.AddHours(-2)));
        r.Send(Rig.Doc("phieu-dem1", "COUNT", new { cust = f.Cust, lines = new[] { new { m = "VAI", q = "90" }, new { m = "CHI", q = "15" } } }, now.AddHours(-1)));
        r.Send(Rig.Doc("phieu-dem2", "COUNT", new { cust = f.Cust, lines = new[] { new { m = "VAI", q = "90" } } }, now.AddMinutes(-50)));   // đếm lại lần hai, cùng số
        f.Stock.Confirm(f.Stock.CreateOtherOut("XK1", "TRA_KH", new[] { ("VAI", 30m) }, null, f.Cust));
        var ds = r.P.Docs(true);
        Assert.Equal(new[] { "phieu-nhap", "phieu-dem1", "phieu-dem2" }, ds.Select(d => d.Uid));
        r.P.Confirm(ds[0].Id);
        Assert.Equal("warn", r.P.Check(ds[1]).Level);
        Assert.Equal((-30m, 0m), (r.P.Lines(ds[1])[0].After, r.P.Lines(ds[1])[1].After));
        r.P.Confirm(ds[1].Id);
        Assert.Equal((60m, 15m), (f.Stock.OnHand("VAI"), f.Stock.OnHand("CHI")));
        r.P.Confirm(ds[2].Id);   // phiếu điều chỉnh của lần đếm trước không phải hàng ra vào
        Assert.Equal(60m, f.Stock.OnHand("VAI"));
    }

    /// <summary>Đếm cả kho 2 giờ: mỗi dòng xét theo lúc đếm của nó. Đếm lại trên máy tính thì không cộng trừ phiếu cũ nữa.</summary>
    [Fact]
    public void Count_UsesTimeOfEachLine_AndRecountOnPcResetsIt()
    {
        using var r = new Rig(); var f = r.F; var now = DateTime.Now;
        long Ms(DateTime t) => new DateTimeOffset(t).ToUnixTimeMilliseconds();
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 100m), ("CHI", 50m) }));
        Db.Exec(f.C, "UPDATE stock_doc SET confirmed_at=$t", null, ("$t", Db.Date(now.AddHours(-5))));
        var x = f.Stock.CreateOtherOut("XK1", "TRA_KH", new[] { ("VAI", 30m), ("CHI", 10m) }, null, f.Cust); f.Stock.Confirm(x);
        Db.Exec(f.C, "UPDATE stock_doc SET confirmed_at=$t WHERE id=$i", null, ("$t", Db.Date(now.AddHours(-1))), ("$i", x));
        // VAI đếm trước phiếu xuất (còn 100), CHI đếm sau phiếu xuất (còn 40); lưu phiếu sau cả hai
        r.Send(Rig.Doc("phieu-dem1", "COUNT", new { cust = f.Cust, lines = new[] { new { m = "VAI", q = "100", t = Ms(now.AddHours(-2)) }, new { m = "CHI", q = "40", t = Ms(now.AddMinutes(-10)) } } }, now.AddMinutes(-5)));
        Assert.Equal(new[] { -30m, 0m }, r.P.Lines(r.Only).Select(l => l.After));
        r.P.SaveLines(r.Only.Id, new Dictionary<int, decimal> { [0] = 69m }, recounted: true);
        Assert.Equal(new[] { 0m, 0m }, r.P.Lines(r.Only).Select(l => l.After));
        r.P.Confirm(r.Only.Id);
        Assert.Equal((69m, 40m), (f.Stock.OnHand("VAI"), f.Stock.OnHand("CHI")));
    }

    /// <summary>Ghép lại điện thoại (khóa mới): phiếu cũ vẫn nhận ra, không gửi thành phiếu thứ hai.</summary>
    [Fact]
    public void RePairedPhone_SeesItsOldDocs()
    {
        using var r = new Rig(); var d = Rig.Doc("phieu-0001", "NPL", Npl(r, new { m = "VAI", q = "5" }));
        r.Send(d); r.P.Revoke(r.Pair.DeviceId); r.Pair = r.P.Pair("Điện thoại Kho 1");
        Assert.Equal("WAIT", r.Send((JsonObject)d.DeepClone())); Assert.Single(r.P.Docs(true));
    }

    [Fact]
    public void Count_ReversedDocsAreNotMovements_AndPhoneClockIsCorrected()
    {
        using var r = new Rig(); var f = r.F; var now = DateTime.Now;
        var n = f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 100m) }); f.Stock.Confirm(n);
        var n2 = f.Stock.CreateDraft("IN", "N2", new[] { ("VAI", 40m) }); f.Stock.Confirm(n2);   // ghi nhầm
        Db.Exec(f.C, "UPDATE stock_doc SET confirmed_at=$t", null, ("$t", Db.Date(now.AddHours(-3))));
        r.Send(Rig.Doc("phieu-dem1", "COUNT", new { cust = f.Cust, lines = new[] { new { m = "VAI", q = "100" } } }, now.AddHours(9)), TimeSpan.FromHours(10));   // đồng hồ điện thoại nhanh 10 giờ
        Assert.InRange((now.AddHours(-1) - r.Only.EnteredAt).TotalSeconds, -5, 5);
        f.Stock.Reverse(n2, "Ghi nhầm", "HUY1");
        r.P.Confirm(r.Only.Id);
        Assert.Equal(100m, f.Stock.OnHand("VAI"));
    }

    [Fact]
    public void Yesterday_UsesThatDayAsDocDate()
    {
        using var r = new Rig(); var y = DateTime.Now.AddDays(-1);
        r.Send(Rig.Doc("phieu-0001", "NPL", Npl(r, new { m = "VAI", q = "5" }), y));
        var (_, id) = r.P.Confirm(r.Only.Id, PhoneService.DefaultDate(r.Only));
        Assert.Equal(y.Date, new Queries(r.F.C).Docs("IN").Single(d => d.Id == id).DocDate);
    }

    [Fact]
    public void Security_WrongKey_OtherPhone_Expired_Revoked()
    {
        using var r = new Rig();
        Assert.Null(r.Sync(key: new byte[32]));
        Assert.Null(r.P.Handle("la", new byte[64]));
        r.Inst = "may-dien-thoai-2"; Assert.False((bool)r.Sync()!["ok"]!); r.Inst = "may-dien-thoai-1";   // chụp lại mã QR cũ
        r.P.Revoke(r.Pair.DeviceId); Assert.Null(r.Sync()); Assert.False(r.P.HasDevices);
        Assert.Equal("", Db.Scalar(r.F.C, "SELECT key FROM phone_device WHERE id=" + r.Pair.DeviceId));
        using var q = new Rig(paired: false);
        Db.Exec(q.F.C, "UPDATE phone_device SET created_at=$t", null, ("$t", Db.Date(DateTime.Now.AddMinutes(-11))));
        Assert.Contains("quá hạn", (string)q.Sync()!["err"]!); Assert.False(q.P.HasDevices);
    }

    [Theory]
    [InlineData("{\"cust\":1,\"lines\":[{\"m\":\"VAI\",\"q\":\"-1\"}]}")]
    [InlineData("{\"cust\":1,\"lines\":[{\"m\":\"VAI\",\"q\":\"1,5\"}]}")]
    [InlineData("{\"cust\":1,\"lines\":[{\"m\":\"VAI\",\"q\":\"1\"},{\"m\":\"VAI\",\"q\":\"2\"}]}")]
    [InlineData("{\"cust\":1,\"lines\":[]}")]
    [InlineData("{\"cust\":1,\"lines\":null}")]
    [InlineData("{\"cust\":\"x\",\"lines\":[{\"m\":\"VAI\",\"q\":\"1\"}]}")]
    [InlineData("{\"lines\":[{\"m\":\"VAI\",\"q\":\"1\"}]}")]
    [InlineData("null")]
    public void BadDocs_AreReported_WithoutBlockingOthers(string data)
    {
        using var r = new Rig();
        var bad = Rig.Doc("phieu-loi1", "NPL", new { }); bad["data"] = JsonNode.Parse(data);
        var s = r.Sync(new JsonArray(bad, Rig.Doc("phieu-tot1", "NPL", Npl(r, new { m = "VAI", q = "1" }))), new[] { "phieu-loi1", "phieu-tot1" })!["st"]!;
        Assert.Equal(("ERR", "WAIT"), ((string)s["phieu-loi1"]!["s"]!, (string)s["phieu-tot1"]!["s"]!));
    }

    [Fact]
    public void Catalog_SentOnlyWhenChanged_WithoutStockFigures()
    {
        using var r = new Rig(); var a = r.Sync()!; Assert.NotNull(a["cat"]); r.Hash = (string)a["hash"]!;
        Assert.False(r.Sync()!.ContainsKey("cat"));
        r.F.Cat.AddMaterial("MOI", "NPL mới", "cái", r.F.Cust);
        Assert.Contains("MOI", r.Sync()!["cat"]!.ToJsonString());
        Assert.DoesNotContain("onhand", a["cat"]!.ToJsonString().ToLowerInvariant());
    }

    [Fact]
    public async Task Server_AnswersOnlyValidRequests_AndIsFoundOnNetwork()
    {
        using var r = new Rig(); var gate = new object();
        using var srv = new PhoneServer(r.P.PcId, (d, b) => { lock (gate) return Task.FromResult(r.P.Handle(d, b)); });
        srv.Start(0);
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{srv.Port}") };
        async Task<HttpResponseMessage> Post(string dev, byte[] b) { var m = new HttpRequestMessage(HttpMethod.Post, "/gsk/1") { Content = new ByteArrayContent(b) }; m.Headers.Add("X-GSK-Device", dev); return await http.SendAsync(m); }
        Assert.Equal(404, (int)(await http.GetAsync("/")).StatusCode);
        Assert.Equal(403, (int)(await Post(r.Pair.DeviceUid, new byte[100])).StatusCode);
        var req = Encoding.UTF8.GetBytes(new JsonObject { ["rid"] = "yeu-cau-0001", ["inst"] = r.Inst, ["now"] = DateTimeOffset.Now.ToUnixTimeMilliseconds() }.ToJsonString());
        var res = await Post(r.Pair.DeviceUid, PhoneCrypto.Seal(r.Pair.Key, req, PhoneCrypto.ReqAad(r.Pair.DeviceUid)));
        Assert.NotNull(PhoneCrypto.Open(r.Pair.Key, await res.Content.ReadAsByteArrayAsync(), PhoneCrypto.ResAad(r.Pair.DeviceUid, "yeu-cau-0001")));
        using var udp = new UdpClient(); await udp.SendAsync(Encoding.ASCII.GetBytes(srv.Hello), "127.0.0.1", PhoneServer.UdpPort);
        var hi = await udp.ReceiveAsync(new CancellationTokenSource(3000).Token);
        Assert.Equal($"GSK1!{r.P.PcId}|{srv.Port}", Encoding.ASCII.GetString(hi.Buffer));
        Assert.True(PhoneServer.IsLocal(System.Net.IPAddress.Parse("192.168.1.9"))); Assert.False(PhoneServer.IsLocal(System.Net.IPAddress.Parse("8.8.8.8")));
    }
}
