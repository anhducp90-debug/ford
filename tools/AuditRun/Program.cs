// AUDIT mảng B – chính xác nghiệp vụ & số liệu (chạy trong tools/kiem_tra_phat_hanh.sh; mã thoát 1 khi có mục SAI) (dữ liệu nhỏ, tính tay được; đối chiếu chéo các nơi hiện cùng một con số)
using QuanLyNPL.App;
using QuanLyNPL.Core;
using QuanLyNPL.Data;

var dataDir = Path.Combine(Path.GetTempPath(), "qlnpl_audit_" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(dataDir);
var x = new Ctx(dataDir);
int pass = 0, fail = 0; var findings = new List<string>();
void Ok(bool c, string what, string? detail = null)
{ if (c) pass++; else { fail++; findings.Add(what + (detail is null ? "" : " | " + detail)); } Console.WriteLine((c ? "  ĐẠT  " : "  SAI  ") + what + (c || detail is null ? "" : " | " + detail)); }
void H(string s) => Console.WriteLine("\n== " + s);
T Try<T>(Func<T> f, out string? err) { try { err = null; return f(); } catch (Exception e) { err = e.GetType().Name + ": " + e.Message; return default!; } }
bool Throws(Action a, out string msg) { try { a(); msg = ""; return false; } catch (Exception e) { msg = e.Message.Split('\n')[0]; return true; } }
decimal Col(ReportTable t, string header, Func<object?[], bool> row)
{ var i = t.Headers.ToList().IndexOf(header); if (i < 0) throw new Exception($"thiếu cột {header} trong {t.Title}"); var r = t.Rows.FirstOrDefault(row); return r is null ? decimal.MinValue : Convert.ToDecimal(r[i] ?? 0m); }
bool Eq(decimal a, decimal b) => Math.Abs(a - b) < 0.005m;
decimal IssuedNet(long orderId, string code) => Db.Query(x.C, "SELECT l.issued,l.loss FROM carry_ledger l JOIN material m ON m.id=l.material_id WHERE l.order_id=$o AND m.code=$c",
    r => Db.D(r.GetString(0)) - Db.D(r.GetString(1)), null, ("$o", orderId), ("$c", code)).Sum();
StageMax? Bottleneck(MaxSetsSummary m) => m.Stages?.FirstOrDefault(s => s.Own < m.OrderedSets);

// ---------- Khai báo ----------
H("Khai báo");
var places = x.Places;
var kho = places.Add("KHO", "Kho NPL", PlaceKind.CaHai); var cat = places.Add("CAT", "Tổ cắt", PlaceKind.CaHai);
var may = places.Add("MAY", "Tổ may", PlaceKind.CaHai); var may2 = places.Add("MAY2", "Tổ may 2", PlaceKind.CaHai);
places.DefaultOutFrom = kho; places.DefaultInTo = kho;
var ka = x.Cat.AddCustomer("KA", "Khách A"); var kb = x.Cat.AddCustomer("KB", "Khách B");
foreach (var (c, n, u) in new[] { ("VAI", "Vải", "m"), ("CHI", "Chỉ", "cuộn"), ("NUT", "Nút", "cái"), ("THE", "Thẻ bài", "cái"), ("KEO", "Keo", "kg"), ("GLUE", "Keo 2", "kg") })
    x.Cat.AddMaterial(c, n, u, ka);
x.Cat.AddMaterial("VAIB", "Vải KH B", "m", kb);
var grid = x.Cat.AddGrid("SML", "S M L", new[] { ("S", (string?)null, (string?)null), ("M", null, null), ("L", null, null) });
var prod = x.Cat.AddProduct(ka, "P1", "Bộ áo quần", grid);
var ao = x.Cat.AddVariant(prod, "AO", "Áo", "Áo", 1); var quan = x.Cat.AddVariant(prod, "QUAN", "Quần", "Quần", 1);
var d0 = DateTime.Now.AddDays(-20);
long Bom(long v, BomType t, params BomLineInput[] l) { var b = x.Bom.CreateBom(v, t); x.Bom.AddVersion(b, d0, l.ToList()); return b; }
var bomAoCat = Bom(ao, BomType.ToCat, new BomLineInput("VAI", "*", 1.5m, 2m), new BomLineInput("VAI", "L", 1.8m, 2m), new BomLineInput("KEO", "S", 0.00105m), new BomLineInput("KEO", "M", 0m), new BomLineInput("KEO", "L", 0.00105m), new BomLineInput("GLUE", "*", 0.00125m));
Bom(ao, BomType.SanXuat, new BomLineInput("CHI", "*", 0.1m), new BomLineInput("NUT", "*", 5m));
{ var bd = x.Bom.CreateSetBom(prod, BomType.DongGoi); x.Bom.AddVersion(bd, d0, new List<BomLineInput> { new("THE", "*", 1m) }); }
Bom(quan, BomType.ToCat, new BomLineInput("VAI", "*", 1.0m));
Bom(quan, BomType.SanXuat, new BomLineInput("NUT", "*", 1m), new BomLineInput("CHI", "*", 0.05m));

// ---------- B1-B3: phân rã, nhu cầu, làm tròn ----------
H("B1–B3. Phân rã đơn, nhu cầu, làm tròn half-up ở tổng");
var o1 = x.Orders.CreateOrder(prod, "DH1", DateTime.Today.AddDays(-10), new[] { new OrderLine("S", 100), new OrderLine("M", 200), new OrderLine("L", 100) }, DateTime.Today.AddDays(20));
var o2 = x.Orders.CreateOrder(prod, "DH2", DateTime.Today.AddDays(-9), new[] { new OrderLine("S", 50), new OrderLine("M", 50) }, DateTime.Today.AddDays(3));
var dm1 = x.Orders.CalculateDemand(o1).TotalByMaterial; var dm2 = x.Orders.CalculateDemand(o2).TotalByMaterial;
var hand1 = new Dictionary<string, decimal> { ["VAI"] = 1042.6m, ["CHI"] = 60m, ["NUT"] = 2400m, ["THE"] = 400m, ["KEO"] = 0.21m, ["GLUE"] = 0.5m };
var hand2 = new Dictionary<string, decimal> { ["VAI"] = 253m, ["CHI"] = 15m, ["NUT"] = 600m, ["THE"] = 100m, ["KEO"] = 0.05m, ["GLUE"] = 0.13m };
foreach (var (k, v) in hand1) Ok(Eq(dm1.GetValueOrDefault(k), v), $"DH1 nhu cầu {k} = {v} (tính tay)", $"app = {dm1.GetValueOrDefault(k)}");
foreach (var (k, v) in hand2) Ok(Eq(dm2.GetValueOrDefault(k), v), $"DH2 nhu cầu {k} = {v} (tính tay; GLUE 0,125 → 0,13 half-up; KEO 0,0525 → 0,05)", $"app = {dm2.GetValueOrDefault(k)}");
// sửa BOM sau khi lập đơn: snapshot không đổi
Try(() => { x.Bom.AddVersion(bomAoCat, DateTime.Now, new List<BomLineInput> { new("VAI", "*", 9m) }); return 0; }, out var bomErr);
Ok(Eq(x.Orders.CalculateDemand(o1).TotalByMaterial["VAI"], 1042.6m), "B3 sửa / thêm BOM sau ngày lập đơn không làm đổi nhu cầu đơn đã lập (snapshot)", bomErr ?? $"VAI = {x.Orders.CalculateDemand(o1).TotalByMaterial["VAI"]}");

// ---------- B4: tồn, nhập ----------
H("B4. Nhập kho, tồn, phiếu nháp không đổi tồn");
long Receipt(string no, params (string m, decimal q)[] l) { var id = x.Stock.CreateDraft("IN", no, l.ToList(), null, "Khách hàng giao NPL", ka); x.Places.SetDocPlaces(id, null, kho); return id; }
var r1 = Receipt("NK1", ("VAI", 800), ("CHI", 50), ("NUT", 2000), ("THE", 400), ("KEO", 1), ("GLUE", 1));
Ok(x.Stock.OnHand("VAI") == 0, "phiếu nhập nháp chưa đổi tồn");
x.Stock.Confirm(r1);
Ok(x.Stock.OnHand("VAI") == 800 && x.Stock.OnHand("NUT") == 2000, "xác nhận nhập: tồn VAI 800, NUT 2000");
Ok(Throws(() => x.Stock.Confirm(r1), out var m1), "không xác nhận một phiếu hai lần", m1);
var outDraft = x.Stock.CreateDraft("OUT", "XK-NEG", new List<(string, decimal)> { ("CHI", 60) }, null, "thử xuất âm", ka);
Ok(Throws(() => x.Stock.Confirm(outDraft), out var m2) && x.Stock.OnHand("CHI") == 50, "không cho xuất âm kho (CHI tồn 50, xuất 60)", m2);
x.Stock.DeleteDraft(outDraft, "audit");

// ---------- B12: đối chiếu thiếu NPL giữa các màn hình ----------
H("B12. Thiếu NPL của đơn: Kiểm tra đáp ứng ↔ Cảnh báo thiếu (báo cáo) ↔ Tổng quan ↔ Số bộ tối đa");
void CrossShort(string when)
{
    var chk = x.Stock.CheckOrder(o1, x.Orders);
    var rep = x.Reports.OrderAvailability(o1);
    var pulse = x.Pulse.Load(null, DateTime.Today.AddDays(-30), DateTime.Today);
    var row = pulse.Orders.First(o => o.Id == o1);
    var shortCodes = chk.Lines.Where(l => l.Shortage > 0).Select(l => l.MaterialCode).OrderBy(s => s).ToList();
    foreach (var l in chk.Lines)
    {
        var bal = Col(rep, "Cân đối (+ thừa / − thiếu)", r => (string?)r[0] == l.MaterialCode);
        Ok(Eq(l.Shortage, bal < 0 ? -bal : 0), $"[{when}] {l.MaterialCode}: thiếu ở Kiểm tra đáp ứng = báo cáo Cảnh báo thiếu", $"check {l.Shortage}, báo cáo {bal}");
    }
    Ok(row.ShortMaterials == shortCodes.Count, $"[{when}] Tổng quan: số mã thiếu của DH1 = {shortCodes.Count}", $"pulse {row.ShortMaterials} ({row.ShortText}) vs check [{string.Join(",", shortCodes)}]");
    var ms = x.Reports.MaxSets(o1).Summary;
    Ok(row.MaxSets is null || Eq(row.MaxSets.Value, ms.MaxSets), $"[{when}] Tổng quan 'may được tối đa' = Số bộ tối đa ({ms.MaxSets})", $"pulse {row.MaxSets}");
    // Theo khâu: thiếu NPL của BOM khâu nào thì báo khâu đó (Cắt: VAI KEO GLUE · Sản xuất: CHI NUT · Đóng gói: THE)
    var stageOf = new Dictionary<string, string> { ["VAI"] = "Cắt", ["KEO"] = "Cắt", ["GLUE"] = "Cắt", ["CHI"] = "Sản xuất", ["NUT"] = "Sản xuất", ["THE"] = "Đóng gói" };
    var expStage = new[] { "Cắt", "Sản xuất", "Đóng gói" }.FirstOrDefault(st => shortCodes.Any(c => stageOf[c] == st)) ?? "";
    Ok(row.ShortStage == expStage && (expStage == "" || row.Status == "Thiếu NPL khâu " + expStage || row.Risk > 82),
        $"[{when}] Tổng quan: trạng thái thiếu theo khâu = '{expStage}'", $"ShortStage '{row.ShortStage}', Status '{row.Status}', mã thiếu [{string.Join(",", shortCodes)}]");
    Ok(ms.Stages is { Count: 3 } && Eq(ms.Stages[^1].Done, ms.MaxSets) && ms.Stages.Zip(ms.Stages.Skip(1)).All(z => z.Second.Done <= z.First.Done),
        $"[{when}] Số bộ theo khâu: {ms.StageText}" + (Bottleneck(ms) is { } bn ? $" – kẹt khâu {bn.Name} ({string.Join(",", bn.Limiting)})" : ""));
    var avRep = x.Reports.OrderAvailability(o1);
    Ok(avRep.Rows.All(r => (string?)r[3] == stageOf[(string)r[0]!]), $"[{when}] Cảnh báo thiếu: cột Khâu đúng loại BOM của từng mã");
    foreach (var sm in pulse.ShortMaterials)
    {
        var need = new[] { o1, o2 }.Sum(o => Math.Max(0, x.Stock.CheckOrder(o, x.Orders).Lines.FirstOrDefault(l => l.MaterialCode == sm.Code)?.Shortage ?? 0));
        Ok(Eq(sm.ShortByOrders, need) || Eq(sm.ShortCombined, need), $"[{when}] Tổng quan theo mã {sm.Code}: thiếu theo đơn khớp tổng thiếu từng đơn ({need})", $"ShortByOrders {sm.ShortByOrders}, ShortCombined {sm.ShortCombined}");
    }
}
CrossShort("sau nhập 1");
var ms1 = x.Reports.MaxSets(o1).Summary;
Console.WriteLine($"  (Số bộ tối đa DH1 sau nhập 1: {ms1.MaxSets} – giới hạn: {string.Join(",", ms1.Limiting)})");
Ok(ms1.Limiting.Contains("VAI") || ms1.Limiting.Any(l => l.StartsWith("VAI")), "Số bộ tối đa: NPL giới hạn là VAI (800/1042,6 thấp nhất)", string.Join(",", ms1.Limiting));

// ---------- B5: cấp phát ----------
H("B5. Cấp phát: đề xuất, chặn cấp vượt, thiếu tồn giữ phiếu nháp");
var T = new[] { IssueScopes.ToCat }; var SX = new[] { IssueScopes.SanXuat }; var V = new[] { "AO", "QUAN" };
var failId = Try(() => x.Issue.IssueNow(o1, cat, T, V, new[] { new OrderLine("S", 100), new OrderLine("M", 200), new OrderLine("L", 100) }, "PX-F"), out var eFail);
Ok(eFail is not null && x.Q.Docs("OUT", o1).Any(d => d.DocNo == "PX-F" && d.Status == "DRAFT") && x.Stock.OnHand("VAI") == 800, "Cấp ngay thiếu tồn: báo lỗi, giữ phiếu nháp, tồn không đổi", eFail);
x.Stock.DeleteDraft(x.Q.Docs("OUT", o1).First(d => d.DocNo == "PX-F").Id, "audit");
var c1 = x.Issue.IssueNow(o1, cat, T, V, new[] { new OrderLine("S", 100), new OrderLine("M", 200) }, "PX1");
var vaiC1 = x.Q.DocLines(c1).Where(l => l.Material == "VAI").Sum(l => l.Qty);
Ok(Eq(vaiC1, 759m) && Eq(x.Stock.OnHand("VAI"), 41m), "cấp tổ cắt S100+M200: VAI = áo 459 + quần 300 = 759; tồn còn 41", $"cấp {vaiC1}, tồn {x.Stock.OnHand("VAI")}");
var keoC1 = x.Q.DocLines(c1).FirstOrDefault(l => l.Material == "KEO");
Console.WriteLine($"  (KEO trên phiếu cấp: {keoC1?.Qty}; GLUE: {x.Q.DocLines(c1).FirstOrDefault(l => l.Material == "GLUE")?.Qty} – tồn còn KEO {x.Stock.OnHand("KEO")}, GLUE {x.Stock.OnHand("GLUE")})");
Ok(Throws(() => x.Issue.IssueNow(o1, cat, T, V, new[] { new OrderLine("S", 1) }, "PX-OV"), out var mOv), "chặn cấp vượt số lượng đơn theo size (S đã cấp đủ 100)", mOv);
var s1 = x.Issue.IssueNow(o1, may, SX, V, new[] { new OrderLine("S", 100), new OrderLine("M", 200) }, "PX2");
Ok(Eq(x.Stock.OnHand("CHI"), 5m) && Eq(x.Stock.OnHand("NUT"), 200m), "cấp tổ may S100+M200: CHI 45, NUT 1800 → tồn CHI 5, NUT 200", $"CHI {x.Stock.OnHand("CHI")}, NUT {x.Stock.OnHand("NUT")}");

// ---------- B10: hủy phiếu đã xác nhận ----------
H("B10. Hủy phiếu cấp đã xác nhận bằng phiếu đảo");
var issuedBefore = IssuedNet(o1, "NUT");
var rev = Try(() => x.Stock.Reverse(s1, "audit hủy", "HUY-PX2"), out var eRev);
Ok(eRev is null, "hủy phiếu cấp PX2", eRev);
Ok(Eq(x.Stock.OnHand("NUT"), 2000m) && Eq(x.Stock.OnHand("CHI"), 50m), "sau hủy: tồn trả lại (NUT 2000, CHI 50)", $"NUT {x.Stock.OnHand("NUT")}, CHI {x.Stock.OnHand("CHI")}");
Ok(Eq(IssuedNet(o1, "NUT"), 0m), "sau hủy: đã cấp cho đơn về 0", $"IssuedNet {IssuedNet(o1, "NUT")} (trước {issuedBefore})");
var progSX = x.Issue.Progress(o1).Where(p => p.Type == IssueScopes.SanXuat).Sum(p => p.P.Issued);
Ok(progSX == 0, "sau hủy: tiến độ cấp theo size (Sản xuất) về 0", $"issued {progSX}");
var stlMay = x.Issue.Settlement(o1).Where(s => s.PlaceId == may).ToList();
Ok(stlMay.All(s => s.Balance == 0 && s.Issued == 0), "sau hủy: quyết toán tổ may không còn số dư", string.Join("; ", stlMay.Select(s => $"{s.Material} cấp {s.Issued} dư {s.Balance}")));
Ok(Throws(() => x.Stock.Reverse(s1, "lần 2", "HUY2"), out var mRev2), "không hủy một phiếu hai lần", mRev2);
var s2 = x.Issue.IssueNow(o1, may, SX, V, new[] { new OrderLine("S", 100), new OrderLine("M", 200) }, "PX3");

// ---------- B10: lùi ngày, thẻ kho, NXT ----------
H("B10. Chứng từ lùi ngày – Thẻ kho, Nhập–xuất–tồn, Tồn hiện tại khớp nhau");
var r2 = Receipt("NK2", ("VAI", 400), ("CHI", 20), ("NUT", 800), ("THE", 500));
x.Stock.SetDocDate(r2, DateTime.Today.AddDays(-3)); x.Stock.Confirm(r2);
void CrossStock(string when)
{
    foreach (var m in new[] { "VAI", "CHI", "NUT", "THE" })
    {
        var oh = x.Stock.OnHand(m);
        var cur = Col(x.Reports.CurrentStock(new ReportFilter()), "Tồn thực tế", r => (string?)r[0] == m);
        var nxt = x.Reports.InOutStock(new ReportFilter(From: DateTime.Today.AddDays(-60), To: DateTime.Today));
        var close = Col(nxt, "Tồn cuối kỳ", r => (string?)r[0] == m);
        var open = Col(nxt, "Tồn đầu kỳ", r => (string?)r[0] == m);
        var card = x.Reports.StockCard(m, DateTime.Today.AddDays(-60), DateTime.Today);
        var ti = card.Headers.ToList().IndexOf("Tồn");
        var last = card.Rows.Where(r => r[ti] is not null && r[ti] is not string).Select(r => Convert.ToDecimal(r[ti])).LastOrDefault();
        Ok(Eq(oh, cur) && Eq(oh, close) && Eq(oh, last), $"[{when}] {m}: tồn = Tồn hiện tại = NXT tồn cuối = Thẻ kho dòng cuối ({oh})", $"cur {cur}, nxt {close} (đầu {open}), thẻ {last}");
        // NXT: đầu + nhập − xuất cấp − xuất khác + trả + điều chỉnh = cuối
        var hdr = nxt.Headers.ToList(); var row = nxt.Rows.First(r => (string?)r[0] == m);
        decimal G(string h) => Convert.ToDecimal(row[hdr.IndexOf(h)] ?? 0m);
        var calc = G("Tồn đầu kỳ") + G("Nhập") - G("Xuất cấp phát") - G("Xuất khác") + G("Trả về kho") + G("Điều chỉnh");
        Ok(Eq(calc, G("Tồn cuối kỳ")), $"[{when}] {m}: NXT cộng ngang đầu + nhập − xuất + trả ± điều chỉnh = cuối", $"tính {calc} vs cuối {G("Tồn cuối kỳ")} | " + string.Join(", ", hdr.Skip(5).Zip(row.Skip(5)).Select(z => $"{z.First}={z.Second}")));
    }
    // Thẻ kho phải theo thứ tự ngày chứng từ (phiếu lùi ngày nằm đúng chỗ)
    var cv = x.Reports.StockCard("VAI", DateTime.Today.AddDays(-60), DateTime.Today);
    var dates = cv.Rows.Select(r => r[0]).OfType<DateTime>().ToList();
    Ok(dates.SequenceEqual(dates.OrderBy(d => d)), $"[{when}] Thẻ kho VAI sắp theo ngày chứng từ", string.Join(" ", cv.Rows.Select(r => $"{r[0]}|{r[1]}")));
}
CrossStock("sau nhập lùi ngày");
// NXT kỳ trước ngày lùi: kỳ [-60, -4] phải không có NK2
var nxtOld = x.Reports.InOutStock(new ReportFilter(From: DateTime.Today.AddDays(-60), To: DateTime.Today.AddDays(-4)));
Ok(Eq(Col(nxtOld, "Nhập", r => (string?)r[0] == "THE"), 0m) || Col(nxtOld, "Nhập", r => (string?)r[0] == "THE") == decimal.MinValue, "NXT kỳ kết thúc trước ngày chứng từ lùi không tính phiếu đó");
var nxtIn = x.Reports.InOutStock(new ReportFilter(From: DateTime.Today.AddDays(-3), To: DateTime.Today.AddDays(-3)));
Ok(Eq(Col(nxtIn, "Nhập", r => (string?)r[0] == "THE"), 500m), "NXT đúng ngày chứng từ lùi có tính phiếu (THE nhập 500)", $"{Col(nxtIn, "Nhập", r => (string?)r[0] == "THE")}");

// ---------- B9: kiểm kê ----------
H("B9. Kiểm kê lệch");
var ohVai = x.Stock.OnHand("VAI");
var cnt = x.Count.Create("KK1", new List<(string, decimal)> { ("VAI", ohVai - 2) }, "audit", ka); x.Count.Confirm(cnt);
Ok(Eq(x.Stock.OnHand("VAI"), ohVai - 2), "kiểm kê: VAI giảm 2", $"{x.Stock.OnHand("VAI")}");
var adj = Col(x.Reports.InOutStock(new ReportFilter(From: DateTime.Today.AddDays(-60), To: DateTime.Today)), "Điều chỉnh", r => (string?)r[0] == "VAI");
Ok(Eq(adj, -2m), "NXT cột Điều chỉnh VAI = −2", $"{adj}");
CrossStock("sau kiểm kê");

// ---------- B9b: điều chỉnh đơn giữa chừng ----------
H("B6/B8. Điều chỉnh đơn giảm M 200 → 150 khi đã cấp M 200");
var pv = x.Adjust.Preview(o1, new[] { new OrderLine("S", 100), new OrderLine("M", 150), new OrderLine("L", 100) });
Console.WriteLine("  Cảnh báo preview: " + string.Join(" | ", pv.Warnings));
Try(() => { x.Adjust.Apply(o1, new[] { new OrderLine("S", 100), new OrderLine("M", 150), new OrderLine("L", 100) }, "khách giảm M"); return 0; }, out var eAdj);
Ok(eAdj is null, "áp dụng điều chỉnh đơn", eAdj);
var dmA = x.Orders.CalculateDemand(o1).TotalByMaterial;
Ok(Eq(dmA["VAI"], 1042.6m - 50 * 1.53m - 50m), "nhu cầu VAI sau điều chỉnh = 1042,6 − 50×1,53 − 50 = 916,1", $"{dmA["VAI"]}");
var stl = x.Issue.Settlement(o1);
var catVai = stl.FirstOrDefault(s => s.PlaceId == cat && s.Material == "VAI");
Ok(catVai is not null && Eq(catVai.Balance, 50 * 1.53m + 50m), "tổ cắt dư VAI = phần của 50 bộ M đã cấp mà đơn giảm (126,5)", $"{catVai?.Demand}/{catVai?.Issued}/{catVai?.Balance}");
var pulse2 = x.Pulse.Load(null, DateTime.Today.AddDays(-30), DateTime.Today);
Ok(pulse2.Places.Any(p => p.OrderId == o1 && p.PlaceId == cat && !p.Short), "Tổng quan: cảnh báo 'Tổ đang dư' có tổ cắt DH1", string.Join("; ", pulse2.Places.Select(p => p.Place + (p.Short ? " thiếu" : " dư"))));
var po1 = pulse2.Orders.First(o => o.Id == o1);
Console.WriteLine($"  Tổng quan DH1 sau giảm đơn: OverIssues={po1.OverIssues}, PlacesSurplus={po1.PlacesSurplus}, Status={po1.Status}, SizesText={po1.SizesText}; toàn hệ thống OverIssues={pulse2.OverIssues}");
Ok(po1.OverIssues > 0 || po1.PlacesSurplus > 0 || pulse2.OverIssues > 0, "Tổng quan có cảnh báo cho 50 bộ size M đã cấp vượt đơn sau khi giảm đơn");
var progM = x.Issue.Progress(o1).Where(p => p.Type == IssueScopes.ToCat && p.P.Size == "M").ToList();
Ok(progM.All(p => p.P.Issued > p.P.Ordered), "Tiến độ cấp size M: đã cấp 200 > số lượng đơn 150 (hiện vượt)", string.Join("; ", progM.Select(p => $"{p.Obj} {p.P.Ordered}/{p.P.Issued}")));
var prRep = x.Reports.IssueProgress(o1);
var stCol = prRep.Headers.ToList().IndexOf("Trạng thái");
Console.WriteLine("  Trạng thái tiến độ size M: " + string.Join(", ", prRep.Rows.Where(r => (string?)r[2] == "M").Select(r => r[stCol])));
CrossShort("sau điều chỉnh đơn");

// ---------- B6: xuất bù hao hụt, trả dư, điều chuyển dư ----------
H("B6. Xuất bù hao hụt, trả dư, điều chuyển dư sang đơn khác");
var sup = x.Issue.CreateSupplement(s2, "XB1", new List<(string, decimal)> { ("NUT", 30) }, SupplementKind.BuHaoHut, "Hỏng hóc"); x.Stock.Confirm(sup);
var loss = x.Reports.LossReport(new ReportFilter(From: DateTime.Today.AddDays(-30), To: DateTime.Today));
var lossQty = Col(loss, "Cấp thêm + hao hụt duyệt", r => (string?)r[3] == "NUT");
Ok(Eq(lossQty, 30m), "báo cáo Hao hụt: tổ may bù NUT 30", $"{lossQty}");
var p3 = x.Pulse.Load(null, DateTime.Today.AddDays(-30), DateTime.Today);
Ok(p3.LossLines >= 1, "Tổng quan: cảnh báo hao hụt vượt định mức", $"LossLines {p3.LossLines}");
var mayNut = x.Issue.Settlement(o1).First(s => s.PlaceId == may && s.Material == "NUT");
Console.WriteLine($"  Quyết toán tổ may NUT: nhu cầu {mayNut.Demand}, cấp {mayNut.Issued}, bù {mayNut.Loss}, trả {mayNut.Returned}, dư {mayNut.Balance}");
Ok(Eq(mayNut.Issued, 1800m) && Eq(mayNut.Returned, 0m), "Quyết toán tổ may NUT: cột Đã cấp = 1.800 (phiếu PX2 đã hủy không cộng vào), Trả = 0", $"Đã cấp {mayNut.Issued}, Trả {mayNut.Returned}");
// trước khi trả: đóng đơn phải bị chặn vì còn dư của phần vượt đơn
string mSur = ""; var blocked = false; try { x.Issue.CloseOrder(o1, allowShortage: true); } catch (Exception e) { blocked = true; mSur = e.Message.Replace("\n", " / "); }
Ok(blocked && mSur.Contains("dư"), "sau giảm đơn: không đóng được đơn khi tổ còn giữ NPL của phần vượt (kể cả khi chấp nhận thiếu)", mSur);
// trả dư tổ cắt
var vaiBefore = x.Stock.OnHand("VAI");
Try(() => x.Issue.ReturnSurplus(o1, cat, "TR1"), out var eRet); Console.WriteLine("  Trả dư tổ cắt: " + (eRet ?? "đã trả"));
var catAfter = x.Issue.Settlement(o1).Where(s => s.PlaceId == cat).ToList();
Ok(catAfter.All(s => s.Due <= 0), "trả hết phần dư: tổ cắt không còn dư", string.Join("; ", catAfter.Select(s => $"{s.Material} {s.Balance}")));
Ok(Eq(x.Stock.OnHand("VAI"), vaiBefore + 126.5m), "trả dư: tồn VAI tăng đúng 126,5", $"{x.Stock.OnHand("VAI") - vaiBefore}");
// điều chuyển dư tổ may (sau giảm M) sang DH2
var surp = x.Issue.Surpluses(o1).Where(s => s.PlaceId == may).ToList();
Console.WriteLine("  Dư tổ may DH1: " + string.Join(", ", surp.Select(s => $"{s.Material} {s.Surplus}")));
if (surp.Count > 0)
{
    var chiBefore = x.Stock.OnHand("CHI");
    var tr = Try(() => x.Issue.TransferSurplus("DC1", o1, may, o2, may, surp.Select(s => new SurplusLine(s.Material, s.Surplus)).ToList(), "audit"), out var eTr);
    Ok(eTr is null, "điều chuyển dư tổ may DH1 → DH2", eTr);
    if (eTr is null && x.Q.Docs(null).FirstOrDefault(d => d.Id == tr) is { Status: "DRAFT" }) x.Stock.Confirm(tr);
    Ok(Eq(x.Stock.OnHand("CHI"), chiBefore), "điều chuyển dư không đổi tồn kho", $"{chiBefore} → {x.Stock.OnHand("CHI")}");
    var o1May = x.Issue.Settlement(o1).Where(s => s.PlaceId == may).ToList();
    var o2May = x.Issue.Settlement(o2).Where(s => s.PlaceId == may).ToList();
    Ok(o1May.All(s => s.Due <= 0), "DH1 tổ may hết dư sau điều chuyển", string.Join("; ", o1May.Select(s => $"{s.Material} {s.Balance}")));
    Ok(surp.All(s => Eq(o2May.FirstOrDefault(z => z.Material == s.Material)?.Balance ?? 0, s.Surplus)), "DH2 tổ may nhận đúng phần dư (chưa cấp phiếu nào cho DH2)", string.Join("; ", o2May.Select(s => $"{s.Material} {s.Balance}")));
    // Đếm 2 lần? Tổng đã cấp ròng 2 đơn = tổng xuất cấp phát trong NXT - trả
    var nxt = x.Reports.InOutStock(new ReportFilter(From: DateTime.Today.AddDays(-60), To: DateTime.Today));
    var outNut = Col(nxt, "Xuất cấp phát", r => (string?)r[0] == "NUT"); var retNut = Col(nxt, "Trả về kho", r => (string?)r[0] == "NUT");
    var net = IssuedNet(o1, "NUT") + IssuedNet(o2, "NUT");
    var lossNut = x.Issue.Settlement(o1).Concat(x.Issue.Settlement(o2)).Where(s => s.Material == "NUT").Sum(s => s.Loss);
    Ok(Eq(net + lossNut, outNut - retNut), "không đếm hai lần: đã cấp ròng DH1 + DH2 + bù hao hụt khớp NXT (xuất cấp phát − trả)", $"DH1 {IssuedNet(o1, "NUT")} + DH2 {IssuedNet(o2, "NUT")} + hao hụt {lossNut}; NXT xuất {outNut}, trả {retNut}");
}

// ---------- B6: chuyển NPL giữa khách hàng ----------
H("B6. Chuyển NPL giữa khách hàng (A → B)");
var vaiA = x.Stock.OnHand("VAI");
var tf = Try(() => { var id = x.Transfer.Create("CK1", ka, kb, new[] { new TransferLine("VAI", "VAIB", 10) }, "mượn vải"); x.Transfer.Confirm(id); return id; }, out var eTf);
Ok(eTf is null && Eq(x.Stock.OnHand("VAI"), vaiA - 10) && Eq(x.Stock.OnHand("VAIB"), 10), "chuyển 10 m VAI (KH A) → VAIB (KH B): A giảm 10, B tăng 10", eTf ?? $"A {x.Stock.OnHand("VAI")}, B {x.Stock.OnHand("VAIB")}");
CrossStock("sau chuyển KH");
var nxtB = x.Reports.InOutStock(new ReportFilter(From: DateTime.Today.AddDays(-60), To: DateTime.Today, CustomerId: kb));
Console.WriteLine("  NXT KH B: " + string.Join(" | ", nxtB.Rows.Select(r => string.Join(",", r))));

// ---------- B10: khóa sổ ----------
H("B10. Khóa sổ");
var lk = new PeriodLockService(x.C);
Try(() => lk.Lock(DateTime.Today.AddDays(-1), "audit chốt"), out var eLk);
Ok(eLk is null, "khóa sổ đến hôm qua", eLk);
var r3 = Receipt("NK3", ("THE", 1));
Ok(Throws(() => { x.Stock.SetDocDate(r3, DateTime.Today.AddDays(-2)); x.Stock.Confirm(r3); }, out var mLk) && x.Q.Docs("IN").First(d => d.Id == r3).Status == "DRAFT", "không ghi chứng từ vào kỳ đã khóa", mLk);
x.Stock.DeleteDraft(r3, "audit");
var revOld = Try(() => x.Stock.Reverse(r2, "hủy phiếu kỳ đã khóa", "HUY-NK2"), out var eRevOld);
var revDoc = eRevOld is null ? x.Q.Docs(null).FirstOrDefault(d => d.Id == revOld) : null;
Console.WriteLine($"  Hủy phiếu NK2 (ngày chứng từ trong kỳ khóa): {(eRevOld ?? $"cho phép – phiếu đảo ngày {revDoc?.DocDate:dd/MM} / tạo {revDoc?.CreatedAt:dd/MM}")}");
Ok(eRevOld is not null || (revDoc?.DocDate is null || revDoc.DocDate >= DateTime.Today), "hủy phiếu thuộc kỳ khóa: bị chặn, hoặc phiếu đảo ghi vào ngày hiện tại (không sửa kỳ đã khóa)", eRevOld);
if (eRevOld is null)
{
    var nxtLocked = x.Reports.InOutStock(new ReportFilter(From: DateTime.Today.AddDays(-3), To: DateTime.Today.AddDays(-3)));
    Ok(Eq(Col(nxtLocked, "Nhập", r => (string?)r[0] == "THE"), 500m), "NXT của kỳ đã khóa không đổi sau khi hủy phiếu", $"{Col(nxtLocked, "Nhập", r => (string?)r[0] == "THE")}");
}
CrossStock("sau khóa sổ / hủy");

// ---------- B8: quyết toán, đóng đơn ----------
H("B8. Quyết toán & đóng đơn");
Ok(Throws(() => x.Issue.CloseOrder(o1), out var mClose), "không đóng đơn khi chưa cấp hết (L chưa cấp) mà không xác nhận", mClose);
var stRep = x.Reports.SettlementReport(o1);
var stl2 = x.Issue.Settlement(o1);
var di = stRep.Headers.ToList().IndexOf("Số dư");
Ok(stl2.All(s => stRep.Rows.Any(r => (string?)r[1] == s.Material && Eq(Convert.ToDecimal(r[di] ?? 0m), s.Balance))), "báo cáo Quyết toán khớp dữ liệu quyết toán (số dư từng dòng)");
var p4 = x.Pulse.Load(null, DateTime.Today.AddDays(-30), DateTime.Today);
var o2row = p4.Orders.First(o => o.Id == o2);
Ok(p4.DueSoonBehind >= 1, "Tổng quan: DH2 giao sau 3 ngày, chưa cấp đủ → cảnh báo sắp đến hạn", $"DueSoonBehind {p4.DueSoonBehind}, status DH2 {o2row.Status}");

H("B8b. Cấp nốt size L rồi đóng đơn – size M đang vượt 50 bộ");
var rL = Receipt("NK4", ("VAI", 400), ("CHI", 20), ("NUT", 800), ("KEO", 1), ("GLUE", 1)); x.Stock.Confirm(rL);
Try(() => x.Issue.IssueNow(o1, cat, T, V, new[] { new OrderLine("L", 100) }, "PX-L1"), out var eL1);
Try(() => x.Issue.IssueNow(o1, may, SX, V, new[] { new OrderLine("L", 100) }, "PX-L2"), out var eL2);
Console.WriteLine($"  cấp L: {eL1 ?? "ok"} / {eL2 ?? "ok"}");
Try(() => x.Issue.IssueNow(o1, may2, new[] { IssueScopes.DongGoi }, V, new[] { new OrderLine("S", 100), new OrderLine("M", 150), new OrderLine("L", 100) }, "PX-DG"), out var eDg);
Console.WriteLine("  cấp đóng gói: " + (eDg ?? "ok"));
string mClose2 = "";
var closeErr = false; try { x.Issue.CloseOrder(o1); } catch (Exception e) { closeErr = true; mClose2 = e.Message.Replace("\n", " / "); }
Console.WriteLine("  Đóng đơn DH1: " + (closeErr ? mClose2 : "ĐÃ ĐÓNG"));
Ok(!closeErr || !mClose2.Contains("dư"), "phần vượt đã trả kho / điều chuyển → đóng đơn không còn bị chặn vì dư", mClose2);

// ---------- B11: thu hồi việc về kho (gia công → chuyền nội bộ) ----------
H("B11. Thu hồi việc về kho: gia công nộp 8 áo, thu hồi phần chưa làm, cấp lại cho chuyền nội bộ");
var gcp = places.Add("GC", "Xưởng gia công", PlaceKind.CaHai);
var o3 = x.Orders.CreateOrder(prod, "DH3", DateTime.Today.AddDays(-2), new[] { new OrderLine("S", 20) }, DateTime.Today.AddDays(30));
x.Stock.Confirm(Receipt("NK5", ("NUT", 200), ("CHI", 10)));
var nut0 = x.Stock.OnHand("NUT");
var pxg = Try(() => x.Issue.IssueNowCells(o3, gcp, SX, new[] { new IssueCell("AO", "S", 20), new IssueCell("QUAN", "S", 20) }, null, "PX-GC"), out var eGc);
Ok(eGc is null && Eq(x.Stock.OnHand("NUT"), nut0 - 120), "cấp Sản xuất cho gia công 20 áo + 20 quần: NUT = 20×5 + 20×1 = 120", eGc ?? $"{nut0 - x.Stock.OnHand("NUT")}");
var fgs = new FinishedGoodsService(x.C, x.Orders, x.Issue);
fgs.Receive(o3, gcp, new[] { new FgLineInput("AO", "S", 8) }, "NTP-GC1");
var th = Try(() => x.Issue.CreateRecall(o3, gcp, SX, new[] { new IssueCell("AO", "S", 12), new IssueCell("QUAN", "S", 20) }, "TH-GC1", "Gia công chậm, chuyển chuyền nội bộ"), out var eTh);
var thLines = eTh is null ? x.Q.DocLines(th) : new();
Ok(eTh is null && Eq(thLines.FirstOrDefault(l => l.Material == "NUT")?.Qty ?? -1, 80m) && Eq(thLines.FirstOrDefault(l => l.Material == "CHI")?.Qty ?? -1, 2m),
    "phiếu thu hồi 12 áo + 20 quần: NPL điền sẵn NUT 12×5 + 20 = 80, CHI 12×0,1 + 20×0,05 = 2,2 → 2 cuộn (đếm được: làm tròn xuống)", eTh ?? string.Join("; ", thLines.Select(l => $"{l.Material} {l.Qty}")));
Ok(Throws(() => x.Issue.CreateRecall(o3, gcp, SX, new[] { new IssueCell("AO", "S", 1) }, "TH-GC2", "thử"), out var mTh2), "không thu hồi thêm áo: 8 đã nộp + 12 đang thu hồi = 20 đã cấp", mTh2);
if (eTh is null)
{
    x.Issue.SetActual(th, "CHI", 2m);                         // chỉ trả 2 cuộn (cuộn đếm được)
    x.Stock.Confirm(th);
}
var gcNut = x.Issue.Settlement(o3).FirstOrDefault(s => s.PlaceId == gcp && s.Material == "NUT");
var gcChi = x.Issue.Settlement(o3).FirstOrDefault(s => s.PlaceId == gcp && s.Material == "CHI");
Ok(gcNut is not null && Eq(gcNut.Balance, 0m) && Eq(gcNut.Demand, 40m) && Eq(gcNut.Returned, 80m), "quyết toán gia công NUT: nhu cầu còn 8×5 = 40, trả 80, số dư 0", $"{gcNut?.Demand}/{gcNut?.Returned}/{gcNut?.Balance}");
Ok(gcChi is not null && Eq(gcChi.Balance, 0.2m) && gcChi.Due == 0, "gia công CHI: còn 0,2 cuộn lẻ – 'Đủ (dư lẻ)', không bắt trả", $"{gcChi?.Balance} / {gcChi?.Conclusion}");
Ok(Eq(x.Stock.OnHand("NUT"), nut0 - 40), "tồn NUT tăng 80 khi xác nhận thu hồi", $"{nut0 - x.Stock.OnHand("NUT")}");
var progAo = x.Issue.Progress(o3).First(p => p.Type == IssueScopes.SanXuat && p.Obj.Code == "AO").P;
Ok(Eq(progAo.Issued, 8m) && Eq(fgs.Sources(o3).Single(s => s.PlaceId == gcp).Issued, 8m), "tiến độ cấp SX áo S = 8 = nguồn nhập thành phẩm của gia công (đã nộp 8)", $"tiến độ {progAo.Issued}, nguồn {fgs.Sources(o3).Single(s => s.PlaceId == gcp).Issued}");
var trNut = Col(x.Reports.InOutStock(new ReportFilter(From: DateTime.Today, To: DateTime.Today)), "Trả về kho", r => (string?)r[0] == "NUT");
Ok(trNut >= 80m, "NXT hôm nay: cột Trả về kho NUT gồm 80 thu hồi", $"{trNut}");
CrossStock("sau thu hồi việc");
Try(() => x.Issue.IssueNowCells(o3, may2, SX, new[] { new IssueCell("AO", "S", 12), new IssueCell("QUAN", "S", 20) }, null, "PX-M3"), out var eRe);
Ok(eRe is null && x.Issue.Progress(o3).Where(p => p.Type == IssueScopes.SanXuat).All(p => p.P.Issued == 20), "cấp lại cho chuyền nội bộ trong phần còn lại của đơn (không cần cấp vượt): tiến độ 20/20", eRe);
Ok(Throws(() => x.Stock.Reverse(th, "thử hủy", "HUY-TH"), out var mRevTh), "không hủy phiếu thu hồi khi phần thu hồi đã cấp lại cho chuyền", mRevTh);
Ok(Throws(() => x.Stock.Reverse(pxg, "thử hủy", "HUY-PXGC"), out var mRevGc), "không hủy phiếu cấp gốc của gia công khi đã có phiếu thu hồi / đã nộp thành phẩm", mRevGc);

// ---------- D: toàn vẹn ----------
H("D. Kiểm tra toàn vẹn dữ liệu");
var integ = new IntegrityService(x.C).Run();
foreach (var i in integ) Console.WriteLine($"  [{i.Level}] {i.Area}: {i.Message}");
Ok(!integ.Any(i => i.Level is "Lỗi" or "ERROR" or "bad"), "kiểm tra toàn vẹn không có lỗi", string.Join(" | ", integ.Select(i => i.Level + ":" + i.Message)));
// tồn = SUM(stock_txn)
var sumTxn = Convert.ToDecimal(Db.Scalar(x.C, "SELECT COALESCE(SUM(CAST(qty_signed AS REAL)),0) FROM stock_txn t JOIN material m ON m.id=t.material_id WHERE m.code='NUT'") ?? 0);
Ok(Eq(sumTxn, x.Stock.OnHand("NUT")), "tồn NUT = tổng giao dịch (stock_txn)", $"{sumTxn} vs {x.Stock.OnHand("NUT")}");

// ---------- G: xuất file ----------
var outd = Path.Combine(AppContext.BaseDirectory, "export"); Directory.CreateDirectory(outd);
foreach (var (name, t) in new[] { ("nxt", x.Reports.InOutStock(new ReportFilter(From: DateTime.Today.AddDays(-60), To: DateTime.Today))), ("quyet_toan", x.Reports.SettlementReport(o1)), ("the_kho", x.Reports.StockCard("VAI", DateTime.Today.AddDays(-60), DateTime.Today)) })
{
    using (var fs = File.Create(Path.Combine(outd, name + ".xlsx"))) ReportExporter.ToExcel(t, fs);
    using (var fs = File.Create(Path.Combine(outd, name + ".pdf"))) ReportExporter.ToPdf(t, fs);
}
using (var fs = File.Create(Path.Combine(outd, "phieu_nhap_NK1.pdf"))) VoucherPdf.Generate(x.C, r1, fs);
using (var fs = File.Create(Path.Combine(outd, "phieu_cap_PX1.pdf"))) VoucherPdf.Generate(x.C, c1, fs);
Console.WriteLine("EXPORT_DIR " + outd);
Console.WriteLine($"\nKET QUA AUDIT B: {pass} dat, {fail} sai");
foreach (var f in findings) Console.WriteLine("  - " + f);
return fail == 0 ? 0 : 1;
