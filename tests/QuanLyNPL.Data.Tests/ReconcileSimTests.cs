using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;
using Xunit.Abstractions;

/// <summary>
/// Đối chiếu số liệu bằng mô phỏng ngẫu nhiên (có hạt giống, lặp lại được): một đơn lệch số chiếc theo chủng loại, ba nơi nhận,
/// chuỗi thao tác kho bất kỳ (nhập, cấp theo ô, cấp nháp sửa thực cấp, bù thiếu, cấp thêm ngoài định mức, trả dư, thu hồi việc,
/// hủy phiếu bằng phiếu đảo, điều chuyển dư, điều chỉnh đơn, nhập / đóng / xuất thành phẩm).
/// Sau MỖI thao tác, một con số phải giống nhau ở mọi nơi: tồn = Tồn hiện tại = Nhập – xuất – tồn = thẻ kho;
/// quyết toán = sổ cân đối; đã cấp ở tiến độ = nguồn nhập thành phẩm; đã nộp ≤ đã cấp; nhập ≥ đóng ≥ xuất; toàn vẹn dữ liệu không lỗi.
/// Thao tác bị nghiệp vụ từ chối (BusinessException) là bình thường – chỉ lỗi khác mới là hỏng.
/// </summary>
public class ReconcileSimTests(ITestOutputHelper log)
{
    const string A = "110/56", B = "110/60", C = "120/60";
    const string SX = IssueScopes.SanXuat, TC = IssueScopes.ToCat, DG = IssueScopes.DongGoi;

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)] [InlineData(6)] [InlineData(7)] [InlineData(8)]
    public void RandomOperations_KeepNumbersConsistentEverywhere(int seed) => Run(seed, 45, initialStock: 400m);

    /// <summary>Dò rộng (chạy tay): SIM_SEEDS=200 SIM_STEPS=80 dotnet test --filter ReconcileSimTests.Explore</summary>
    [Fact]
    public void Explore()
    {
        var seeds = int.TryParse(Environment.GetEnvironmentVariable("SIM_SEEDS"), out var k) ? k : 0;
        var steps = int.TryParse(Environment.GetEnvironmentVariable("SIM_STEPS"), out var m) ? m : 60;
        var from = int.TryParse(Environment.GetEnvironmentVariable("SIM_FROM"), out var fr) ? fr : 100;   // chia nhiều tiến trình chạy song song
        for (var s = from; s < from + seeds; s++) Run(s, steps, initialStock: s % 2 == 0 ? 400m : 0m);
    }

    void Run(int seed, int stepCount, decimal initialStock)
    {
        using var f = new Fixture();
        var rnd = new Random(seed);
        var d0 = new DateTime(2026, 1, 1);
        f.Cat.AddMaterial("THE", "Thẻ bài", "cái", f.Cust); f.Cat.AddMaterial("KHOA2", "Khóa thay thế", "cái", f.Cust);
        var kh2 = f.Cat.AddCustomer("KH2", "Khách 2"); f.Cat.AddMaterial("VAIB", "Vải KH2", "m", kh2);
        var vTui = f.Cat.AddVariant(f.Prod, "TUI", "Túi", "Phụ", 2);   // 2 chiếc / bộ
        f.Bom.AddVersion(f.Bom.CreateBom(vTui, BomType.SanXuat), d0, new[] { new BomLineInput("THE", "*", 0.5m) });
        f.Bom.AddVersion(f.Bom.CreateBom(f.VAo, BomType.ToCat), d0, new[] { new BomLineInput("VAI", "*", 1.25m, 3m) });
        f.Bom.AddVersion(f.Bom.CreateBom(f.VQuan, BomType.ToCat), d0, new[] { new BomLineInput("VAI", "*", 0.83m), new BomLineInput("VAI", "V:120", 0.91m) });
        f.Bom.AddVersion(f.Bom.CreateBom(f.VAo, BomType.SanXuat), d0, new[] { new BomLineInput("KHOA", "*", 1m), new BomLineInput("CHI", "*", 0.07m) });
        f.Bom.AddVersion(f.Bom.CreateBom(f.VQuan, BomType.SanXuat), d0, new[] { new BomLineInput("CHI", "*", 0.05m, 2m) });
        f.Bom.AddVersion(f.Bom.CreateSetBom(f.Prod, BomType.DongGoi), d0, new[] { new BomLineInput("THE", "*", 1m) });
        // đơn lệch: size A áo 40 / quần 41; size C không đặt
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 2, 1), new[]
        {
            new OrderLine(A, 40, new Dictionary<string, decimal> { ["AO"] = 40, ["QUAN"] = 41, ["TUI"] = 80 }), new OrderLine(B, 25), new OrderLine(C, 0)
        });
        var o2 = f.Orders.CreateOrder(f.Prod, "DH2", new DateTime(2026, 2, 2), new[] { new OrderLine(A, 10), new OrderLine(B, 10) });
        var places = new[] { f.Place("CAT"), f.Place("GIACONG"), f.Place("CHUYEN") };
        var fg = new FinishedGoodsService(f.C, f.Orders, f.Iss);
        var adj = new OrderAdjustmentService(f.C, f.Orders, f.Stock);
        var rep = new ReportService(f.C, f.Orders, f.Stock);
        var mats = new[] { "VAI", "CHI", "KHOA", "THE", "KHOA2" };
        var n = 0; string No(string p) => $"{p}{++n}";
        var sizes = new[] { A, B };
        var steps = new List<string>();
        if (initialStock > 0) f.Stock.Confirm(f.Stock.CreateDraft("IN", No("NK"), mats.Select(m => (m, initialStock)).ToList()));

        for (var step = 0; step < stepCount; step++)
        {
            var op = rnd.Next(20);
            var place = places[rnd.Next(places.Length)];
            string what = $"#{step} op{op} place{place}";
            try
            {
                switch (op)
                {
                    case 0:   // nhập NPL
                        f.Stock.Confirm(f.Stock.CreateDraft("IN", No("NK"), mats.Where(_ => rnd.Next(2) == 0).DefaultIfEmpty("VAI").Select(m => (m, (decimal)rnd.Next(5, 80))).ToList()));
                        break;
                    case 1: case 2:   // cấp ngay theo ô (đôi khi vượt có lý do)
                    {
                        var types = new[] { TC, SX, DG }.Where(_ => rnd.Next(2) == 0).DefaultIfEmpty(SX).ToArray();
                        var (cells, sets, _) = f.Iss.CellCapacity(o, types);
                        var pick = cells.Where(x => x.Missing is null && x.Remaining > 0).Where(_ => rnd.Next(2) == 0)
                            .Select(x => new IssueCell(x.Variant, x.Size, Math.Max(1, Math.Floor(x.Remaining * rnd.Next(1, 11) / 10m)))).ToList();
                        var over = rnd.Next(8) == 0;
                        if (over && cells.FirstOrDefault(x => x.Missing is null) is { } oc) pick = pick.Where(p => (p.Variant, p.Size) != (oc.Variant, oc.Size)).Append(new IssueCell(oc.Variant, oc.Size, oc.Remaining + 2)).ToList();
                        what += $" cấp {string.Join(",", types)} {string.Join(" ", pick.Select(p => $"{p.Variant}/{p.Size}={p.Qty}"))}";
                        if (rnd.Next(3) == 0)
                        {   // nháp, sửa thực cấp, xác nhận
                            var id = f.Iss.CreateIssueDraftCells(o, place, types, pick, null, No("PX"), over ? "Khách cho làm dư" : null);
                            foreach (var l in new Queries(f.C).DocLines(id)) f.Iss.SetActual(id, l.Material, Math.Max(0, (l.Suggested ?? 0) + rnd.Next(-2, 3)));
                            if (rnd.Next(4) == 0) f.Stock.DeleteDraft(id, "thử"); else
                            {
                                try { f.Stock.Confirm(id); } catch (BusinessException) { f.Stock.DeleteDraft(id, "không đủ tồn"); throw; }
                            }
                        }
                        else
                        {
                            var no = No("PX");
                            try { f.Iss.IssueNowCells(o, place, types, pick, null, no, over ? "Khách cho làm dư" : null); }
                            catch (BusinessException) { if (Db.Scalar(f.C, "SELECT id FROM stock_doc WHERE doc_no=$n AND status='DRAFT'", null, ("$n", no)) is long dr) f.Stock.DeleteDraft(dr, "không đủ tồn"); throw; }
                        }
                        break;
                    }
                    case 3:   // bù thiếu / cấp thêm ngoài định mức
                    {
                        var sh = f.Iss.Settlement(o).Where(s => s.PlaceId == place && s.Due < 0).Select(s => (s.Material, -s.Due)).ToList();
                        if (rnd.Next(2) == 0 && sh.Count > 0) { what += " bù thiếu"; f.Stock.Confirm(f.Iss.CreateSupplementForPlace(o, place, No("BU"), sh, SupplementKind.BuThieu)); }
                        else { what += " cấp thêm"; f.Stock.Confirm(f.Iss.CreateSupplementForPlace(o, place, No("BU"), new[] { ("VAI", (decimal)rnd.Next(1, 4)) }, SupplementKind.BuHaoHut, "hỏng")); }
                        break;
                    }
                    case 4: what += " trả dư"; f.Iss.ReturnSurplus(o, place, No("TR")); break;
                    case 5: case 6:   // thu hồi việc
                    {
                        var (types, cap) = f.Iss.RecallCapacity(o, place);
                        var pick = cap.Where(_ => rnd.Next(2) == 0).Select(kv => new IssueCell(kv.Key.Variant, kv.Key.Size, Math.Max(1, Math.Floor(kv.Value * rnd.Next(1, 11) / 10m)))).ToList();
                        what += $" thu hồi {string.Join(",", types)} {string.Join(" ", pick.Select(p => $"{p.Variant}/{p.Size}={p.Qty}"))}";
                        var id = f.Iss.CreateRecall(o, place, types, pick, No("TH"), "chuyển chuyền");
                        foreach (var l in new Queries(f.C).DocLines(id)) if (rnd.Next(3) == 0) f.Iss.SetActual(id, l.Material, Math.Max(0, l.Qty - rnd.Next(0, 3)));
                        if (rnd.Next(4) > 0) f.Stock.Confirm(id);   // đôi khi để nháp, thao tác sau vẫn chạy
                        break;
                    }
                    case 7:   // hủy một phiếu đã xác nhận bằng phiếu đảo
                    {
                        var docs = new Queries(f.C).Docs(null, o).Where(d => d.Status == "CONFIRMED" && d.Kind is null).ToList();
                        if (docs.Count == 0) break;
                        var d = docs[rnd.Next(docs.Count)];
                        what += $" hủy {d.DocNo}";
                        f.Stock.Reverse(d.Id, "nhầm", No("HUY"));
                        break;
                    }
                    case 8:   // điều chuyển dư sang nơi khác
                    {
                        var s = f.Iss.Surpluses(o).Where(x => x.PlaceId == place).ToList();
                        if (s.Count == 0) break;
                        var to = places.First(p => p != place);
                        what += $" chuyển dư → {to}";
                        f.Iss.TransferSurplus(No("DC"), o, place, o, to, s.Select(x => new SurplusLine(x.Material, x.Surplus)).ToList(), "cân đối");
                        break;
                    }
                    case 9:   // điều chỉnh đơn (tăng / giảm)
                    {
                        foreach (var dr in new Queries(f.C).Docs(null, o).Where(d => d.Status == "DRAFT")) f.Stock.DeleteDraft(dr.Id, "trước điều chỉnh");
                        var lines = f.Orders.LoadLines(o).Select(l => l.DefaultSize == C ? l : new OrderLine(l.DefaultSize, Math.Max(1, l.Sets + rnd.Next(-8, 6)))).ToList();
                        what += " điều chỉnh " + string.Join(" ", lines.Select(l => $"{l.DefaultSize}={l.Sets}"));
                        adj.Apply(o, lines, "khách đổi số lượng");
                        break;
                    }
                    case 10:   // nhập thành phẩm trong phần còn phải nộp
                    {
                        var cells = fg.ReceiptCells(o, place).Where(x => x.Remaining > 0).Where(_ => rnd.Next(2) == 0)
                            .Select(x => new FgLineInput(x.Variant, x.Size, Math.Max(1, Math.Floor(x.Remaining * rnd.Next(1, 11) / 10m)))).ToList();
                        what += $" nhập TP {string.Join(" ", cells.Select(x => $"{x.Variant}/{x.Size}={x.Qty}"))}";
                        fg.Receive(o, place, cells, No("NTP"));
                        break;
                    }
                    case 11:   // đóng thùng theo tồn đồng bộ, đôi khi xuất
                    {
                        var st = fg.SizeStock(o).Where(s => s.Synced > 0).ToList();
                        if (st.Count == 0) break;
                        var s = st[rnd.Next(st.Count)];
                        var next = fg.Packs(o).Select(p => p.No).DefaultIfEmpty(0).Max() + 1;
                        what += $" đóng thùng {s.Size} {s.Synced}";
                        fg.DeclareRows(o, new[] { new FgPackRow(FinishedGoodsService.Thung, next.ToString(), s.Size, s.Synced) });
                        fg.ConfirmPacked(o, FinishedGoodsService.Thung, next.ToString(), "thiếu NPL đóng gói");
                        if (rnd.Next(2) == 0) fg.ShipRows(o, No("XTP"), new[] { new FgShipRow(FinishedGoodsService.Thung, "", next.ToString()) });
                        break;
                    }
                    case 13:   // cấp nháp có NPL thay thế (thiếu KHOA → cấp KHOA2), rồi xác nhận
                    {
                        var (cells, _, _) = f.Iss.CellCapacity(o, new[] { SX });
                        var pick = cells.Where(x => x.Variant == "AO" && x.Remaining > 0).Take(1).Select(x => new IssueCell(x.Variant, x.Size, Math.Max(1, Math.Floor(x.Remaining / 2)))).ToList();
                        var id = f.Iss.CreateIssueDraftCells(o, place, new[] { SX }, pick, null, No("PX"));
                        f.Iss.FillActualFromSuggested(id);
                        var k = new Queries(f.C).DocLines(id).FirstOrDefault(l => l.Material == "KHOA");
                        if (k is not null) { f.Iss.SetActual(id, "KHOA", Math.Max(0, k.Qty - 2)); f.Iss.AddSubstitute(id, "KHOA", "KHOA2", 2, 1, "thiếu khóa"); }
                        what += " cấp có thay thế";
                        try { f.Stock.Confirm(id); } catch (BusinessException) { f.Stock.DeleteDraft(id, "không đủ tồn"); throw; }
                        break;
                    }
                    case 14:   // kiểm kê lệch
                    {
                        var m = mats[rnd.Next(mats.Length)];
                        var cnt = new StockCountService(f.C, f.Stock);
                        what += $" kiểm kê {m}";
                        cnt.Confirm(cnt.Create(No("KK"), new[] { (m, Math.Max(0, f.Stock.OnHand(m) + rnd.Next(-3, 4))) }, "đếm lại", f.Cust));
                        break;
                    }
                    case 15:   // đơn khác cùng khách hàng: cấp nháp (giữ tồn) hoặc cấp ngay
                    {
                        var (cells, _, _) = f.Iss.CellCapacity(o2, new[] { TC, SX });
                        var pick = cells.Where(x => x.Missing is null && x.Remaining > 0).Where(_ => rnd.Next(2) == 0).Select(x => new IssueCell(x.Variant, x.Size, Math.Max(1, Math.Floor(x.Remaining / 3)))).ToList();
                        what += " cấp đơn 2";
                        var id = f.Iss.CreateIssueDraftCells(o2, place, new[] { TC, SX }, pick, null, No("PX"));
                        f.Iss.FillActualFromSuggested(id);
                        if (rnd.Next(2) == 0) { try { f.Stock.Confirm(id); } catch (BusinessException) { f.Stock.DeleteDraft(id, "không đủ tồn"); throw; } }
                        break;
                    }
                    case 16:   // chuyển NPL sang khách hàng khác
                    {
                        var tr = new TransferService(f.C, f.Stock);
                        what += " chuyển KH";
                        tr.Confirm(tr.Create(No("CK"), f.Cust, kh2, new[] { new TransferLine("VAI", "VAIB", rnd.Next(1, 20)) }, "khách mượn"));
                        break;
                    }
                    case 17:   // nhập NPL ghi số đơn (cho đơn 1 hoặc đơn 2)
                    {
                        var id = f.Stock.CreateDraft("IN", No("NK"), mats.Where(_ => rnd.Next(2) == 0).DefaultIfEmpty("CHI").Select(m => (m, (decimal)rnd.Next(5, 60))).ToList(), customerId: f.Cust);
                        f.Stock.SetReceiptOrder(id, rnd.Next(2) == 0 ? o : o2); f.Stock.Confirm(id);
                        what += " nhập theo đơn";
                        break;
                    }
                    case 18:   // duyệt hao hụt một phần dư
                    {
                        var s = f.Iss.Settlement(o).Where(x => x.PlaceId == place && x.Balance > 0).Take(1).Select(x => (x.Material, Math.Round(x.Balance * rnd.Next(1, 11) / 10m, 4))).ToList();
                        what += " duyệt hao hụt " + string.Join(" ", s);
                        f.Iss.WriteOff(o, place, s, No("HH"), "đầu tấm");
                        break;
                    }
                    case 19:   // hủy duyệt hao hụt
                    {
                        var w = f.Iss.WriteOffs(o); if (w.Count == 0) break;
                        what += " hủy duyệt hao hụt";
                        f.Iss.CancelWriteOff(w[rnd.Next(w.Count)].Id, No("HHH"), "nhầm");
                        break;
                    }
                    case 12:   // hủy phiếu thành phẩm
                    {
                        var docs = fg.Docs(o).Where(d => !d.Cancelled).ToList();
                        if (docs.Count == 0) break;
                        var d = docs[rnd.Next(docs.Count)];
                        what += $" hủy TP {d.DocNo}";
                        fg.Cancel(d.Id, "nhầm");
                        break;
                    }
                }
                what += " → ok";
            }
            catch (BusinessException ex) { what += " → từ chối: " + ex.Message.Split('\n')[0]; }
            steps.Add(what);
            var bad = Check(f, o, fg, rep, mats); bad.AddRange(CheckIndependent(f, o, o2, rep, mats));
            if (bad.Count > 0)
            {
                foreach (var s in steps) log.WriteLine(s);
                Assert.Fail($"Hạt giống {seed}, bước {step}: " + string.Join(" | ", bad));
            }
        }
        if (Environment.GetEnvironmentVariable("SIM_LOG") == "1") foreach (var s in steps) log.WriteLine(s);
    }

    static List<string> Check(Fixture f, long o, FinishedGoodsService fg, ReportService rep, string[] mats)
    {
        var bad = new List<string>();
        bad.AddRange(new IntegrityService(f.C).Run().Where(i => i.Level == "Lỗi").Select(i => "toàn vẹn: " + i.Message));
        // tồn = Tồn hiện tại = NXT = thẻ kho
        var cur = rep.CurrentStock(); var nxt = rep.InOutStock(new ReportFilter());
        decimal Col(ReportTable t, string h, string m) => Convert.ToDecimal(t.Rows.First(r => (string?)r[0] == m)[t.Headers.ToList().IndexOf(h)] ?? 0m);
        foreach (var m in mats)
        {
            var oh = f.Stock.OnHand(m);
            var card = rep.StockCard(m, null, null); var ti = card.Headers.ToList().IndexOf("Tồn");
            var last = Convert.ToDecimal(card.Rows[^1][ti]);
            if (oh != Col(cur, "Tồn thực tế", m) || oh != Col(nxt, "Tồn cuối kỳ", m) || oh != last) bad.Add($"{m}: tồn {oh} / hiện tại {Col(cur, "Tồn thực tế", m)} / NXT {Col(nxt, "Tồn cuối kỳ", m)} / thẻ {last}");
            if (oh < 0) bad.Add($"{m}: tồn âm {oh}");
        }
        // quyết toán = sổ cân đối (số dư cuối mới nhất)
        foreach (var s in f.Iss.Settlement(o).Where(s => s.PlaceId is not null))
        {
            var cl = f.Stock.CarryClosing(o, f.Cat.MaterialId(s.Material), s.Scope, s.PlaceId);
            if (Math.Abs(cl - s.Balance) > 0.0001m) bad.Add($"quyết toán {s.Place}/{s.Material}: {s.Balance} ≠ sổ cân đối {cl}");
        }
        // đã cấp ở tiến độ (khâu Sản xuất) = tổng nguồn nhập thành phẩm các nơi; đã nộp ≤ đã cấp từng nơi
        var prodIssued = f.Iss.ProductionIssued(o);
        foreach (var p in f.Iss.Progress(o).Where(p => p.Type == SX))
        {
            var src = prodIssued.Where(x => x.Variant == p.Obj.Code && x.Size == p.P.Size).Sum(x => x.Qty);
            if (src != p.P.Issued) bad.Add($"tiến độ SX {p.Obj.Code}/{p.P.Size}: {p.P.Issued} ≠ nguồn TP {src}");
            if (p.P.Issued < 0) bad.Add($"tiến độ SX {p.Obj.Code}/{p.P.Size} âm {p.P.Issued}");
        }
        foreach (var s in fg.Sources(o))
            foreach (var cell in fg.ReceiptCells(o, s.PlaceId).Where(x => x.Received > x.Issued))
                bad.Add($"{s.Place} {cell.Variant}/{cell.Size}: đã nộp {cell.Received} > đã cấp {cell.Issued}");
        // nhập ≥ đóng ≥ xuất (bộ), tồn chiếc không âm
        foreach (var s in fg.SizeStock(o))
        {
            if (s.Pieces.Values.Any(v => v < 0)) bad.Add($"TP size {s.Size}: tồn chiếc âm");
            if (s.PackedTotal > s.ReceivedSynced || s.Shipped > s.PackedTotal) bad.Add($"TP size {s.Size}: nhập {s.ReceivedSynced} / đóng {s.PackedTotal} / xuất {s.Shipped}");
        }
        // Kiểm tra đáp ứng: đã cấp cho đơn = quyết toán (đã cấp − trả / chuyển đi); thiếu không âm; số bộ tối đa trong [0, đơn]
        var settle = f.Iss.Settlement(o);
        foreach (var l in f.Stock.CheckOrder(o, f.Orders).Lines)
        {
            var st = settle.Where(s => s.Material == l.MaterialCode).Sum(s => s.Issued - s.Returned - s.WrittenOff);
            if (Math.Abs(st - l.Issued) > 0.0001m) bad.Add($"{l.MaterialCode}: đã cấp (đáp ứng) {l.Issued} ≠ quyết toán {st}");
            if (l.Shortage < 0) bad.Add($"{l.MaterialCode}: thiếu âm");
        }
        var ms = rep.MaxSets(o).Summary;
        if (ms.MaxSets < 0 || ms.MaxSets > ms.OrderedSets) bad.Add($"số bộ tối đa {ms.MaxSets} ngoài [0, {ms.OrderedSets}]");
        // thu hồi được không âm
        foreach (var p in fg.Sources(o))
            if (f.Iss.RecallCapacity(o, p.PlaceId).Cells.Values.Any(v => v < 0)) bad.Add($"thu hồi được âm ở {p.Place}");
        return bad;
    }

    /// <summary>
    /// Tính lại từ đầu, KHÔNG dùng mã nghiệp vụ: định mức viết tay của kịch bản × số lượng trên phiếu, và cộng trực tiếp giao dịch kho.
    /// Bắt lỗi mà các bảng cùng sai như nhau (so chéo giữa các báo cáo không thấy được).
    /// </summary>
    static List<string> CheckIndependent(Fixture f, long o, long o2, ReportService rep, string[] mats)
    {
        var bad = new List<string>();
        static decimal Norm(string type, string obj, string size, string mat) => (type, obj, mat) switch
        {
            (TC, "AO", "VAI") => 1.25m * 1.03m, (TC, "QUAN", "VAI") => size.StartsWith("120") ? 0.91m : 0.83m,
            (SX, "AO", "KHOA") => 1m, (SX, "AO", "CHI") => 0.07m, (SX, "QUAN", "CHI") => 0.05m * 1.02m, (SX, "TUI", "THE") => 0.5m,
            (DG, _, "THE") => 1m, _ => 0m
        };
        var tot = new Dictionary<string, (decimal used, decimal held)>();
        foreach (var ord in new[] { o, o2 })
        {
            var qty = Db.Query(f.C, @"SELECT d.issue_place_id,q.bom_type,q.object,q.size_code,q.qty,d.id FROM issue_qty q JOIN stock_doc d ON d.id=q.doc_id
                                      WHERE d.order_id=$o AND d.status='CONFIRMED' AND d.cancelled_by IS NULL AND d.reversal_of IS NULL",
                x => (p: x.GetInt64(0), t: x.GetString(1), obj: x.GetString(2), size: x.GetString(3), q: Db.D(x.GetString(4)), doc: x.GetInt64(5)), null, ("$o", ord));
            var set = f.Iss.Settlement(ord);
            foreach (var s in set.Where(x => x.Material != "KHOA2"))
            {
                var mine = qty.Where(x => x.p == s.PlaceId).ToList();
                var want = mine.Sum(x => x.q * Norm(x.t, x.obj, x.size, s.Material));
                var tol = 0.0101m + 0.0051m * mine.Select(x => x.doc).Distinct().Count();
                if (Math.Abs(s.Demand + s.OverOrder - want) > tol) bad.Add($"định mức {s.Place}/{s.Material}: phần mềm {s.Demand} + vượt đơn {s.OverOrder}, tính tay {want}");
            }
            foreach (var s in set)
            {
                if (Math.Abs(s.Issued + s.Loss - (s.Demand + s.Returned + s.Balance + s.Loss + s.WrittenOff)) > 0.0001m) bad.Add($"{s.Place}/{s.Material}: quyết toán không cân");
            }
            // báo cáo theo tổ = quyết toán; hao hụt = cấp thêm + đã duyệt
            var pr = rep.PlaceReport(new ReportFilter(OrderId: ord));
            decimal V(ReportTable t, object?[] row, string h) => Convert.ToDecimal(t.Val(row, h) ?? 0m);
            foreach (var row in pr.Rows)
                if (Math.Abs(V(pr, row, "Đã nhận") - V(pr, row, "Định mức") - V(pr, row, "Đã trả / chuyển đi") - V(pr, row, "Còn giữ") - V(pr, row, "Cấp thêm ngoài ĐM") - V(pr, row, "Hao hụt đã duyệt")) > 0.0001m)
                    bad.Add($"báo cáo theo tổ {row[0]}/{row[2]} không cân");
            if (Math.Abs(pr.Rows.Sum(x => V(pr, x, "Còn giữ")) - set.Where(x => x.PlaceId is not null).Sum(x => x.Balance)) > 0.0001m) bad.Add("báo cáo theo tổ: tổng còn giữ ≠ quyết toán");
            var lr = rep.LossReport(new ReportFilter(OrderId: ord));
            if (Math.Abs(lr.Rows.Sum(x => V(lr, x, "Cấp thêm + hao hụt duyệt")) - set.Sum(x => x.Loss + x.WrittenOff)) > 0.0001m)
                bad.Add($"báo cáo hao hụt {lr.Rows.Sum(x => V(lr, x, "Cấp thêm + hao hụt duyệt"))} ≠ quyết toán {set.Sum(x => x.Loss + x.WrittenOff)}");
        }
        // bảng cho khách (cả hai đơn): cân từng dòng; Còn ở kho + phần ngoài đơn = tồn thật
        var ct = rep.CustomerTable(f.Cust, new[] { o, o2 });
        foreach (var row in ct.Rows)
        {
            decimal N(string h) => Convert.ToDecimal(ct.Val(row, h) ?? 0m);
            var m = (string)row[0]!;
            if (N("Đã nhận") != N("Đã dùng") + N("Còn lại") || N("Còn lại") != N("Còn ở kho") + N("Tổ chưa trả")) bad.Add($"bảng khách {m} không cân");
            if (N("Đã dùng") < 0 || N("Còn ở kho") < 0 || N("Tổ chưa trả") < 0) bad.Add($"bảng khách {m} có số âm");
            // độc lập: đã dùng + tổ giữ = xuất ròng khỏi kho cho hai đơn, cộng thẳng từ giao dịch
            var net = -Db.Query(f.C, @"SELECT t.qty_signed FROM stock_txn t JOIN stock_doc d ON d.id=t.doc_id JOIN material m ON m.id=t.material_id WHERE m.code=$m AND d.order_id IS NOT NULL AND d.type<>'IN'",
                x => Db.D(x.GetString(0)), null, ("$m", m)).Sum();
            if (N("Đã dùng") + N("Tổ chưa trả") != net) bad.Add($"bảng khách {m}: dùng {N("Đã dùng")} + tổ giữ {N("Tổ chưa trả")} ≠ xuất ròng {net}");
        }
        return bad;
    }
}
