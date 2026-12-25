using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>
/// Kho thành phẩm: nhập khớp số đã cấp NPL cho nơi nhận (khâu Sản xuất, không có thì Cắt), tồn đồng bộ = min(chủng loại ÷ SL/bộ),
/// đóng thùng theo dãy số khai báo trước (kiểm tra đồng bộ + NPL đóng gói đã cấp), xuất theo thùng, xuất lẻ có lý do.
/// </summary>
public class FinishedGoodsTests
{
    const string T = IssueScopes.ToCat, SX = IssueScopes.SanXuat, DG = IssueScopes.DongGoi, A = "110/56", B = "110/60";
    static readonly string[] AZ = { T, SX, DG };

    // 1 bộ = áo + quần. Cắt: VAI 1 m / chủng loại. Sản xuất: CHI 0,1 / chủng loại. Đóng gói (theo bộ): KHOA 1/bộ. Đơn: 110/56 × 10, 110/60 × 6.
    static (Fixture f, long o, FinishedGoodsService fg, IssueService iss) Setup(bool packaging = true)
    {
        var f = new Fixture();
        var d0 = new DateTime(2026, 1, 1);
        f.BomAll(d0, new[] { new BomLineInput("VAI", "*", 1m) });
        foreach (var v in new[] { f.VAo, f.VQuan }) f.Bom.AddVersion(f.Bom.CreateBom(v, BomType.SanXuat), d0, new[] { new BomLineInput("CHI", "*", 0.1m) });
        if (packaging) f.Bom.AddVersion(f.Bom.CreateSetBom(f.Prod, BomType.DongGoi), d0, new[] { new BomLineInput("KHOA", "*", 1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 2, 1), new[] { new OrderLine(A, 10), new OrderLine(B, 6) }, DateTime.Today.AddDays(-3));
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 100m), ("CHI", 100m), ("KHOA", 100m) }));
        var iss = f.Iss;
        return (f, o, new FinishedGoodsService(f.C, f.Orders, iss), iss);
    }

    /// <summary>Khai báo dãy thùng / kiện cùng quy cách qua DeclareRows (đường giao diện dùng): mỗi size một dòng cùng dãy số.</summary>
    static int Declare(FinishedGoodsService fg, long o, string kind, string nums, IEnumerable<FgSizeSets> spec) =>
        fg.DeclareRows(o, spec.Select(s => new FgPackRow(kind, nums, s.Size, s.Sets)).ToArray());

    static long Give(Fixture f, IssueService iss, long o, string no, string place, string[] types, string[]? vars, params (string, decimal)[] sets) =>
        iss.IssueNow(o, f.Place(place), types, vars ?? new[] { "AO", "QUAN" }, sets.Select(s => new OrderLine(s.Item1, s.Item2)).ToList(), no);

    static FgLineInput L(string v, string s, decimal q) => new(v, s, q);

    [Fact]
    public void Receipt_MustMatchIssuedAtProductionStage_NotExceed()
    {
        var (f, o, fg, iss) = Setup();
        Give(f, iss, o, "X1", "TOCAT", new[] { T }, null, (A, 10));          // tổ cắt: không phải nguồn thành phẩm (đơn có BOM Sản xuất)
        Give(f, iss, o, "X2", "CHUYEN1", new[] { SX, DG }, null, (A, 6));    // chuyền 1: 6 bộ size 110/56
        var src = Assert.Single(fg.Sources(o));
        Assert.Equal(("Tổ CHUYEN1", 12m, 0m), (src.Place, src.Issued, src.Received));
        Assert.Contains("chưa được cấp NPL", Assert.ThrowsAny<BusinessException>(() => fg.Receive(o, f.Place("TOCAT"), new[] { L("AO", A, 1) }, "NTP1")).Message);

        fg.Receive(o, f.Place("CHUYEN1"), new[] { L("AO", A, 6), L("QUAN", A, 4) }, "NTP1");
        var ex = Assert.ThrowsAny<BusinessException>(() => fg.Receive(o, f.Place("CHUYEN1"), new[] { L("QUAN", A, 3) }, "NTP2"));   // không lý do: chặn (có lý do + PIN: được – test riêng)
        Assert.Contains("QUAN size 110/56: nhập 3, còn được nhập 2", ex.Message);
        Assert.ThrowsAny<BusinessException>(() => fg.Receive(o, f.Place("CHUYEN1"), new[] { L("AO", B, 1) }, "NTP2"));   // size chưa cấp
        Assert.Throws<BusinessException>(() => fg.Receive(o, f.Place("CHUYEN1"), new[] { L("QUAN", A, 1.5m) }, "NTP2")); // số chiếc nguyên
        var cell = fg.ReceiptCells(o, f.Place("CHUYEN1")).Single(x => x.Variant == "QUAN");
        Assert.Equal((6m, 4m, 2m), (cell.Issued, cell.Received, cell.Remaining));   // còn thiếu 2 quần: hiện ở tiến độ "Chờ nhập"
        Assert.Contains(fg.Progress().Single().Problems, p => p.StartsWith("Chờ nhập: Tổ CHUYEN1 còn 2 chiếc"));
    }

    /// <summary>
    /// 12/2026 (chủ dự án duyệt): tổ nộp thành phẩm vượt số NPL đã cấp (dùng NPL dư / tiết kiệm), hoặc nơi chưa nhận NPL của đơn làm hộ:
    /// không chặn cứng nữa – cần lý do + PIN quản lý (giao diện hỏi khi gặp FgOverOrderException), lý do ghi trên phiếu.
    /// </summary>
    [Fact]
    public void Receive_OverIssued_OrFromOtherSource_NeedsReason()
    {
        var (f, o, fg, iss) = Setup();
        Give(f, iss, o, "X2", "CHUYEN1", new[] { SX, DG }, null, (A, 6));
        var ex = Assert.Throws<FgOverOrderException>(() => fg.Receive(o, f.Place("CHUYEN1"), new[] { L("AO", A, 8) }, "NTP1"));
        Assert.Contains("còn được nhập 6", ex.Message);
        var d1 = fg.Receive(o, f.Place("CHUYEN1"), new[] { L("AO", A, 8) }, "NTP1", null, "Tổ tiết kiệm vải, may thêm 2");
        Assert.Contains("Tổ tiết kiệm vải", Db.Scalar(f.C, "SELECT reason FROM fg_doc WHERE id=$i", null, ("$i", d1)) as string);
        Assert.Equal(8m, fg.ReceiptCells(o, f.Place("CHUYEN1")).Single(x => x.Variant == "AO").Received);
        var other = f.Place("GIACONG");                                                                          // nơi chưa nhận NPL của đơn
        Assert.Contains("chưa được cấp NPL", Assert.Throws<FgOverOrderException>(() => fg.Receive(o, other, new[] { L("QUAN", A, 3) }, "NTP2")).Message);
        fg.Receive(o, other, new[] { L("QUAN", A, 3) }, "NTP2", null, "Xưởng gia công làm hộ");
        Assert.Throws<BusinessException>(() => fg.Receive(o, other, new[] { L("QUAN", "999/99", 1) }, "NTP3", null, "x"));   // size không thuộc đơn: vẫn chặn
        Assert.Throws<BusinessException>(() => fg.Receive(o, other, new[] { L("QUAN", A, 1.5m) }, "NTP3", null, "x"));      // số chiếc nguyên
    }

    /// <summary>Chạy thử 12/2026: lý do nhập vượt / nguồn khác lưu ở phiếu nhưng phiếu in không ghi – "lý do ghi trên phiếu" (mục 68).</summary>
    [Fact]
    public void ReceiptVoucher_PrintsOverReason()
    {
        var (f, o, fg, iss) = Setup();
        Give(f, iss, o, "X2", "CHUYEN1", new[] { SX, DG }, null, (A, 6));
        var normal = fg.Receive(o, f.Place("CHUYEN1"), new[] { L("AO", A, 2) }, "NTP0");
        var over = fg.Receive(o, f.Place("CHUYEN1"), new[] { L("AO", A, 6) }, "NTP1", null, "Tổ tiết kiệm vải, may thêm 2");
        var other = fg.Receive(o, f.Place("GIACONG"), new[] { L("QUAN", A, 3) }, "NTP2", null, "Xưởng gia công làm hộ");
        FgDocRow Doc(long id) => fg.Docs(o).Single(d => d.Id == id);
        Assert.Null(FgVoucherPdf.ReasonLine(Doc(normal), false, FgVoucherPdf.Vi));
        var a = FgVoucherPdf.ReasonLine(Doc(over), false, FgVoucherPdf.Vi);
        Assert.Equal("Lý do:", a?.Label); Assert.Contains("Nhập vượt số NPL đã cấp: Tổ tiết kiệm vải", a?.Text);
        Assert.Contains("Xưởng gia công làm hộ", FgVoucherPdf.ReasonLine(Doc(other), false, FgVoucherPdf.Ru)?.Text);
        foreach (var id in new[] { over, other }) { using var ms = new MemoryStream(); FgVoucherPdf.Generate(f.C, fg, id, FgVoucherPdf.Vi, ms); Assert.True(ms.Length > 1000); }
    }

    /// <summary>
    /// Chạy thử 12/2026: tổ đã nộp thành phẩm theo NPL của phiếu cấp, hủy phiếu cấp đó vẫn được → thành phẩm trong kho không còn nguồn NPL
    /// (giống thu hồi: không thu hồi phần đã nộp). Phải hủy phiếu nhập thành phẩm trước; phần chưa nộp vẫn hủy được.
    /// </summary>
    [Fact]
    public void CancelIssue_AfterFinishedGoodsReceived_IsBlocked()
    {
        var (f, o, fg, iss) = Setup();
        var p1 = Give(f, iss, o, "X1", "CHUYEN1", new[] { SX }, null, (A, 6));
        var p2 = Give(f, iss, o, "X2", "CHUYEN1", new[] { SX }, null, (A, 4));
        var r = fg.Receive(o, f.Place("CHUYEN1"), new[] { L("AO", A, 5), L("QUAN", A, 3) }, "NTP1");
        Assert.Contains("NTP1", Assert.Throws<BusinessException>(() => f.Stock.Reverse(p1, "Nhầm", "H1")).Message);   // hủy p1 còn 4 áo đã cấp < 5 đã nộp
        Assert.Equal(10m, fg.ReceiptCells(o, f.Place("CHUYEN1")).Single(x => x.Variant == "AO").Issued);
        f.Stock.Reverse(p2, "Cấp nhầm đợt 2", "H2");                                                                   // còn 6 ≥ 5 đã nộp: hủy được
        fg.Cancel(r, "Nhập nhầm");
        f.Stock.Reverse(p1, "Nhầm", "H3");                                                                             // hủy phiếu nhập TP trước → hủy được
        Assert.Empty(fg.Sources(o));
    }

    [Fact]
    public void NoProductionBom_CutStageIsTheSource_SetBomCountsEachVariant()
    {
        var f = new Fixture();
        f.Bom.AddVersion(f.Bom.CreateSetBom(f.Prod, BomType.ToCat), new DateTime(2026, 1, 1), new[] { new BomLineInput("VAI", "*", 2m) });   // BOM cắt theo bộ
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 2, 1), new[] { new OrderLine(A, 10) });
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 100m) }));
        var fg = new FinishedGoodsService(f.C, f.Orders, f.Iss);
        Give(f, f.Iss, o, "X1", "TOCAT", new[] { T }, null, (A, 5));
        Assert.Equal(10m, Assert.Single(fg.Sources(o)).Issued);                // 5 bộ × (1 áo + 1 quần)
        fg.Receive(o, f.Place("TOCAT"), new[] { L("AO", A, 5), L("QUAN", A, 5) }, "NTP1");
        Assert.Equal(5m, fg.SizeStock(o).Single().Synced);
    }

    [Fact]
    public void SyncedStock_IsMinOfVariants_PackFromSynced_ShipByPack()
    {
        var (f, o, fg, iss) = Setup();
        Give(f, iss, o, "X1", "CHUYEN1", AZ, null, (A, 10), (B, 6));
        var p = f.Place("CHUYEN1");
        fg.Receive(o, p, new[] { L("AO", A, 6), L("QUAN", A, 4), L("AO", B, 3) }, "NTP1");
        var st = fg.SizeStock(o).ToDictionary(s => s.Size);
        Assert.Equal(4m, st[A].Synced); Assert.Equal("QUAN", st[A].Limiting);
        Assert.Equal(0m, st[B].Synced);

        Assert.Equal(3, Declare(fg, o, FinishedGoodsService.Thung, "1-3", new[] { new FgSizeSets(A, 2) }));
        Assert.Equal(1, Declare(fg, o, FinishedGoodsService.Thung, "4", new[] { new FgSizeSets(A, 1), new FgSizeSets(B, 1) }));   // thùng nhiều size
        Assert.Equal(1, Declare(fg, o, FinishedGoodsService.Kien, "1", new[] { new FgSizeSets(A, 1) }));    // kiện: dãy số riêng
        Assert.Contains("Đã khai báo", Assert.Throws<BusinessException>(() => Declare(fg, o, FinishedGoodsService.Thung, "3-5", new[] { new FgSizeSets(A, 1) })).Message);
        Assert.Throws<BusinessException>(() => Declare(fg, o, FinishedGoodsService.Thung, "9", new[] { new FgSizeSets("120/60", 1) }));   // size không có trong đơn

        Assert.Contains("chưa khai báo", Assert.Throws<BusinessException>(() => fg.ConfirmPacked(o, FinishedGoodsService.Thung, "1-5")).Message);
        fg.ConfirmPacked(o, FinishedGoodsService.Thung, "1-2");                                  // 4 bộ size 110/56
        st = fg.SizeStock(o).ToDictionary(s => s.Size);
        Assert.Equal((0m, 4m, 2m, 0m), (st[A].Synced, st[A].Packed, st[A].Pieces["AO"], st[A].Pieces["QUAN"]));
        var ex = Assert.Throws<BusinessException>(() => fg.ConfirmPacked(o, FinishedGoodsService.Thung, "3"));
        Assert.Contains("Size 110/56: cần 2 bộ, tồn đồng bộ 0 bộ (chờ QUAN)", ex.Message);

        fg.Receive(o, p, new[] { L("AO", A, 1), L("QUAN", A, 4), L("QUAN", B, 1) }, "NTP2");
        fg.ConfirmPacked(o, FinishedGoodsService.Thung, "3-4");
        Assert.Contains("Đã xác nhận đóng trước đó", Assert.Throws<BusinessException>(() => fg.ConfirmPacked(o, FinishedGoodsService.Thung, "4")).Message);
        Assert.Contains("đã đóng", Assert.Throws<BusinessException>(() => fg.DeletePacks(o, FinishedGoodsService.Thung, "4")).Message);

        var packs = fg.Packs(o);
        Assert.Contains("Chưa xác nhận đóng: Kiện 1", Assert.Throws<BusinessException>(() => fg.Ship(o, "XTP1", packs.Where(x => x.Kind == FinishedGoodsService.Kien).Select(x => x.Id))).Message);
        var out1 = fg.Ship(o, "XTP1", packs.Where(x => x.Kind == FinishedGoodsService.Thung && x.No <= 2).Select(x => x.Id));
        Assert.Throws<BusinessException>(() => fg.Ship(o, "XTP2", packs.Where(x => x.No == 1 && x.Kind == FinishedGoodsService.Thung).Select(x => x.Id)));   // đã xuất
        st = fg.SizeStock(o).ToDictionary(s => s.Size);
        Assert.Equal((4m, 7m, 1m), (st[A].Shipped, st[A].PackedTotal, st[B].PackedTotal));
        Assert.Equal(3m, st[A].Packed);                                                          // còn thùng 3 (2) + thùng 4 (1) trong kho

        Assert.Contains("đã xuất", Assert.Throws<BusinessException>(() => fg.UndoPacked(o, FinishedGoodsService.Thung, "1", "nhầm")).Message);
        fg.Cancel(out1, "Xuất nhầm");                                                             // hủy phiếu xuất: thùng trở lại kho
        Assert.Equal(0m, fg.SizeStock(o).Single(s => s.Size == A).Shipped);
        Assert.Equal("Đã đóng", fg.Packs(o).First(x => x.No == 1).Status);
        Assert.True(fg.Docs(o, "OUT").Single().Cancelled);

        Assert.Contains("Bỏ xác nhận đóng", Assert.Throws<BusinessException>(() => fg.Cancel(fg.Docs(o, "IN").Last().Id, "nhầm")).Message);   // hàng đã đóng thùng
        fg.UndoPacked(o, FinishedGoodsService.Thung, "1-2", "đóng nhầm");
        Assert.Equal(4m, fg.SizeStock(o).Single(s => s.Size == A).Synced);
    }

    [Fact]
    public void LooseShip_NeedsReason_AndSyncedStock()
    {
        var (f, o, fg, iss) = Setup();
        Give(f, iss, o, "X1", "CHUYEN1", AZ, null, (A, 10));
        fg.Receive(o, f.Place("CHUYEN1"), new[] { L("AO", A, 3), L("QUAN", A, 3) }, "NTP1");
        Assert.Contains("lý do", Assert.Throws<BusinessException>(() => fg.Ship(o, "XTP1", Array.Empty<long>(), new[] { new FgSizeSets(A, 1) })).Message);
        Assert.Contains("vượt tồn đồng bộ", Assert.Throws<BusinessException>(() => fg.Ship(o, "XTP1", Array.Empty<long>(), new[] { new FgSizeSets(A, 4) }, "Hàng mẫu")).Message);
        fg.Ship(o, "XTP1", Array.Empty<long>(), new[] { new FgSizeSets(A, 1) }, "Hàng mẫu");
        var st = fg.SizeStock(o).Single(s => s.Size == A);
        Assert.Equal((2m, 1m), (st.Synced, st.Shipped));
        Assert.Equal("Hàng mẫu", fg.Docs(o, "OUT").Single().Reason);
    }

    [Fact]
    public void Packing_WithoutPackagingNpl_NeedsReason()
    {
        var (f, o, fg, iss) = Setup();
        Give(f, iss, o, "X1", "CHUYEN1", new[] { T, SX }, null, (A, 10));   // chưa cấp NPL đóng gói
        fg.Receive(o, f.Place("CHUYEN1"), new[] { L("AO", A, 4), L("QUAN", A, 4) }, "NTP1");
        Declare(fg, o, FinishedGoodsService.Thung, "1-2", new[] { new FgSizeSets(A, 2) });
        var ex = Assert.Throws<PackagingShortException>(() => fg.ConfirmPacked(o, FinishedGoodsService.Thung, "1"));
        Assert.Contains("đã cấp NPL đóng gói cho 0 bộ", ex.Message);
        Assert.Contains(fg.Progress().Single().Problems, p => p.StartsWith("Thiếu NPL đóng gói"));
        fg.ConfirmPacked(o, FinishedGoodsService.Thung, "1", "Khách gửi thùng trực tiếp");
        Assert.Equal("Khách gửi thùng trực tiếp", fg.Packs(o).First().PackReason);

        Give(f, iss, o, "X2", "HT", new[] { DG }, null, (A, 4));               // cấp NPL đóng gói 4 bộ → đóng tiếp không hỏi
        fg.ConfirmPacked(o, FinishedGoodsService.Thung, "2");
    }

    [Fact]
    public void Packaging_NotChecked_WhenProductHasNoPackagingBom()
    {
        var (f, o, fg, iss) = Setup(packaging: false);
        Give(f, iss, o, "X1", "CHUYEN1", new[] { T, SX }, null, (A, 2));
        fg.Receive(o, f.Place("CHUYEN1"), new[] { L("AO", A, 2), L("QUAN", A, 2) }, "NTP1");
        Declare(fg, o, FinishedGoodsService.Thung, "1", new[] { new FgSizeSets(A, 2) });
        fg.ConfirmPacked(o, FinishedGoodsService.Thung, "1");
        Assert.Null(fg.SizeStock(o).First().PackagingSets);
    }

    [Fact]
    public void Progress_ShowsStagesInSets_AndDueWarnings()
    {
        var (f, o, fg, iss) = Setup();
        Assert.Empty(fg.Progress());                                          // chưa có gì về thành phẩm
        Give(f, iss, o, "X1", "CHUYEN1", AZ, null, (A, 10), (B, 6));
        fg.Receive(o, f.Place("CHUYEN1"), new[] { L("AO", A, 10), L("QUAN", A, 8), L("AO", B, 6), L("QUAN", B, 6) }, "NTP1");
        Declare(fg, o, FinishedGoodsService.Thung, "1-4", new[] { new FgSizeSets(A, 2) });
        fg.ConfirmPacked(o, FinishedGoodsService.Thung, "1-4");
        fg.Ship(o, "XTP1", fg.Packs(o).Take(2).Select(p => p.Id));
        var r = fg.Progress().Single();
        Assert.Equal((16m, 16m, 14m, 8m, 4m), (r.Ordered, r.Issued, r.Received, r.Packed, r.Shipped));
        Assert.Equal((4m, 4m, 2m), (r.PacksDeclared, r.PacksPacked, r.PacksShipped));
        Assert.True(r.Problems.Any(p => p.StartsWith($"Quá hạn giao {DateTime.Today.AddDays(-3):dd/MM}: còn 12 bộ chưa xuất")), string.Join(" | ", r.Problems));   // ngày giao đã qua 3 ngày
        Assert.Equal("bad", r.Severity);
    }

    [Fact]
    public void ParseNumbers_RangesAndLists()
    {
        Assert.Equal(new[] { 1, 2, 3, 5, 7, 8 }, FinishedGoodsService.ParseNumbers("1-3, 5; 7–8"));
        Assert.Equal("1-3, 5, 7-8", FinishedGoodsService.Ranges(new[] { 8, 7, 5, 3, 2, 1 }));
        Assert.Throws<BusinessException>(() => FinishedGoodsService.ParseNumbers("5-3"));
        Assert.Throws<BusinessException>(() => FinishedGoodsService.ParseNumbers("a"));
        Assert.Throws<BusinessException>(() => FinishedGoodsService.ParseNumbers(""));
    }

    [Fact]
    public void DeleteOrder_CountsFinishedGoodsDocs_AndRemovesThem()
    {
        var (f, o, fg, iss) = Setup();
        Give(f, iss, o, "X1", "CHUYEN1", AZ, null, (A, 2));
        fg.Receive(o, f.Place("CHUYEN1"), new[] { L("AO", A, 2), L("QUAN", A, 2) }, "NTP1");
        Declare(fg, o, FinishedGoodsService.Thung, "1", new[] { new FgSizeSets(A, 2) });
        var del = new DeleteService(f.C);
        Assert.Equal(2, del.OrderInfo(o).Confirmed);                         // 1 phiếu cấp + 1 phiếu nhập thành phẩm
        Assert.Contains("phiếu nhập thành phẩm", Assert.Throws<BusinessException>(() => del.DeletePlace(f.Place("CHUYEN1"))).Message);
        del.DeleteOrder(o, true, "chạy thử");
        Assert.Equal(0L, Db.Scalar(f.C, "SELECT (SELECT COUNT(*) FROM fg_doc)+(SELECT COUNT(*) FROM fg_line)+(SELECT COUNT(*) FROM fg_pack)+(SELECT COUNT(*) FROM fg_pack_line)"));
    }

    [Fact]
    public void ClosedOrder_BlocksFinishedGoodsOps()
    {
        var (f, o, fg, iss) = Setup();
        f.Orders.SetStatus(o, false);
        Assert.Contains("Đơn đã đóng", Assert.Throws<BusinessException>(() => Declare(fg, o, FinishedGoodsService.Thung, "1", new[] { new FgSizeSets(A, 1) })).Message);
    }

    static FgPackRow R(string kind, string nums, string size, decimal? sets) => new(kind, nums, size, sets);

    [Fact]
    public void DeclareRows_MultiSizeCartons_OnlyActiveSizes()
    {
        var (f, o, fg, iss) = Setup();
        Give(f, iss, o, "X1", "CHUYEN1", new[] { SX, DG }, null, (A, 10));   // chỉ size 110/56 được cấp
        Assert.Equal(new[] { A }, fg.ActiveSizes(o));
        Assert.Contains("chưa cấp NPL Sản xuất (hoặc Cắt) và chưa nhập thành phẩm", Assert.Throws<BusinessException>(() => fg.DeclareRows(o, new[] { R("THUNG", "1", B, 2) })).Message);
        Give(f, iss, o, "X2", "CHUYEN2", new[] { SX, DG }, null, (B, 6));
        // thùng 1-2: một size; thùng 3: hai size (cùng số ở hai dòng); kiện 1,4: dãy rời
        Assert.Equal(5, fg.DeclareRows(o, new[] { R("THUNG", "1-2", A, 3), R("THUNG", "3", A, 2), R("THUNG", "3", B, 2), R("KIEN", "1,4", B, 1) }));
        var p3 = fg.Packs(o).Single(p => p.Kind == "THUNG" && p.No == 3);
        Assert.Equal("110/56 × 2 + 110/60 × 2", p3.SizesText);
        Assert.Contains("đã khai báo", Assert.Throws<BusinessException>(() => fg.DeclareRows(o, new[] { R("THUNG", "2-3", A, 1) })).Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("có ở hai dòng", Assert.Throws<BusinessException>(() => fg.DeclareRows(o, new[] { R("THUNG", "9", A, 1), R("THUNG", "9", A, 2) })).Message);
        var c = fg.PackCounts(o).Single(x => x.Kind == "KIEN");
        Assert.Equal((2, 0, 2), (c.Declared.Count, c.Packed.Count, c.Pending.Count));
    }

    [Fact]
    public void ConfirmRows_BlocksOverDeclared_WrongSizeOrSets_ThenShipRowsToCustomer()
    {
        var (f, o, fg, iss) = Setup();
        Give(f, iss, o, "X1", "CHUYEN1", new[] { SX, DG }, null, (A, 10), (B, 6));
        fg.Receive(o, f.Place("CHUYEN1"), fg.ReceiptCells(o, f.Place("CHUYEN1")).Select(x => L(x.Variant, x.Size, x.Remaining)), "NTP1");
        fg.DeclareRows(o, new[] { R("THUNG", "1-3", A, 3), R("THUNG", "4", B, 3), R("THUNG", "4", A, 1) });

        Assert.Contains("Đóng quá số đã khai báo", Assert.Throws<BusinessException>(() => fg.ConfirmRows(o, new[] { R("THUNG", "1-5", A, null) })).Message);
        Assert.Contains("sai quy cách", Assert.Throws<BusinessException>(() => fg.ConfirmRows(o, new[] { R("THUNG", "1", B, null) })).Message);       // sai size
        Assert.Contains("sai quy cách", Assert.Throws<BusinessException>(() => fg.ConfirmRows(o, new[] { R("THUNG", "2", A, 4) })).Message);          // sai số bộ
        Assert.Contains("sai quy cách", Assert.Throws<BusinessException>(() => fg.ConfirmRows(o, new[] { R("THUNG", "4", B, 3) })).Message);          // thiếu size 110/56 của thùng 4
        Assert.Empty(fg.Packs(o).Where(p => p.PackedAt is not null));

        Assert.Equal(4, fg.ConfirmRows(o, new[] { R("THUNG", "1-3", A, 3), R("THUNG", "4", B, 3), R("THUNG", "4", A, null) }));
        Assert.Contains("Đã xác nhận đóng trước đó", Assert.Throws<BusinessException>(() => fg.ConfirmRows(o, new[] { R("THUNG", "1", A, null) })).Message);
        var cnt = fg.PackCounts(o).Single();
        Assert.Equal((4, 4, 0), (cnt.Declared.Count, cnt.Packed.Count, cnt.Pending.Count));

        // Xuất: mỗi dòng một size + dãy số; số không có size của dòng bị chặn; nơi nhận = khách hàng của đơn
        Assert.Contains("không có size 110/60", Assert.Throws<BusinessException>(() => fg.ShipRows(o, "XTP1", new[] { new FgShipRow("THUNG", B, "1,4") })).Message);
        Assert.Contains("đã có ở dòng khác", Assert.Throws<BusinessException>(() => fg.ShipRows(o, "XTP1", new[] { new FgShipRow("THUNG", A, "1,4"), new FgShipRow("THUNG", B, "4") })).Message);
        var id = fg.ShipRows(o, "XTP1", new[] { new FgShipRow("THUNG", A, "1,3"), new FgShipRow("THUNG", B, "4") });
        var d = fg.Docs(o, "OUT").Single();
        Assert.Equal(fg.CustomerName(o), d.Place);
        Assert.Equal(3, d.Packs);
        Assert.Equal(new[] { 2 }, fg.Packs(o).Where(p => p.OutDocNo is null).Select(p => p.No));

        foreach (var lang in new[] { FgVoucherPdf.Vi, FgVoucherPdf.Ru })
        {
            using var ms = new MemoryStream();
            FgVoucherPdf.Generate(f.C, fg, id, lang, ms);
            Assert.True(ms.Length > 1000);
        }
    }

    [Fact]
    public void Declare_CannotExceedOrderedSetsPerSize()
    {
        var (f, o, fg, iss) = Setup();
        Give(f, iss, o, "X1", "CHUYEN1", new[] { SX, DG }, null, (A, 10), (B, 6));
        fg.DeclareRows(o, new[] { R("THUNG", "1-3", A, 3) });                                   // 9 / 10
        var ex = Assert.Throws<BusinessException>(() => fg.DeclareRows(o, new[] { R("THUNG", "4", A, 2) }));
        Assert.Contains("Khai báo vượt số bộ đơn", ex.Message);
        Assert.Contains("còn khai được 1", ex.Message);
        Assert.Throws<BusinessException>(() => Declare(fg, o, "KIEN", "1-4", new[] { new FgSizeSets(B, 2) }));   // 8 > 6
        fg.DeclareRows(o, new[] { R("THUNG", "4", A, 1), R("KIEN", "1-3", B, 2) });            // vừa đủ 10 / 6
        Assert.Equal(7, fg.Packs(o).Count);
    }

    [Fact]
    public void CloseOrder_WithFinishedGoodsLeft_NeedsManagerReason()
    {
        var (f, o, fg, iss) = Setup();
        Give(f, iss, o, "X1", "CHUYEN1", new[] { SX, DG }, null, (A, 2));
        fg.Receive(o, f.Place("CHUYEN1"), new[] { L("AO", A, 2), L("QUAN", A, 2) }, "NTP1");
        fg.DeclareRows(o, new[] { R("THUNG", "1", A, 2) });
        fg.ConfirmRows(o, new[] { R("THUNG", "1", A, null) });
        var ex = Assert.Throws<FgStockOnCloseException>(() => fg.CloseOrder(o, allowShortage: true));
        Assert.Contains("2 bộ trong 1 thùng / kiện đã đóng chưa xuất (Thùng 1)", ex.Message);
        Assert.Equal("OPEN", Db.Scalar(f.C, "SELECT status FROM \"order\" WHERE id=$o", null, ("$o", o)));
        fg.CloseOrder(o, allowShortage: true, fgReason: "Khách hẹn nhận đợt sau");
        Assert.Equal("CLOSED", Db.Scalar(f.C, "SELECT status FROM \"order\" WHERE id=$o", null, ("$o", o)));
        Assert.Equal(1L, Db.Scalar(f.C, "SELECT COUNT(*) FROM audit_log WHERE action='Đóng đơn – kho thành phẩm còn hàng' AND reason='Khách hẹn nhận đợt sau'"));
    }

    [Fact]
    public void CloseOrder_NoFinishedGoodsLeft_NoApprovalNeeded()
    {
        var (f, o, fg, iss) = Setup();
        Give(f, iss, o, "X1", "CHUYEN1", new[] { SX, DG }, null, (A, 2));
        fg.Receive(o, f.Place("CHUYEN1"), new[] { L("AO", A, 2), L("QUAN", A, 2) }, "NTP1");
        fg.DeclareRows(o, new[] { R("THUNG", "1", A, 2) });
        fg.ConfirmRows(o, new[] { R("THUNG", "1", A, 2) });
        fg.ShipRows(o, "XTP1", new[] { new FgShipRow("THUNG", A, "1") });
        Assert.Empty(fg.StockLeft(o));
        fg.CloseOrder(o, allowShortage: true);
        Assert.Equal("CLOSED", Db.Scalar(f.C, "SELECT status FROM \"order\" WHERE id=$o", null, ("$o", o)));
    }
}
