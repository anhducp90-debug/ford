using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>
/// Thu hồi việc về kho (12/2026, chủ dự án duyệt): việc đã cấp cho gia công / một tổ, sau thu hồi để chuyền nội bộ làm.
/// Đi qua kho bằng chứng từ: phiếu thu hồi trả số sản phẩm chưa làm (ô chủng loại × size) + NPL tương ứng về kho
/// → đã cấp của nơi đó giảm (đơn có lại phần để cấp), NPL vào tồn, sổ cân đối giảm nhu cầu; trả chưa đủ NPL thì nơi đó còn dư phải trả.
/// </summary>
public class RecallTests
{
    const string A = "110/56", B = "110/60";
    const string SX = IssueScopes.SanXuat;

    static (Fixture f, long o, long gc, long may, FinishedGoodsService fg) Setup()
    {
        var f = new Fixture(); var d0 = new DateTime(2026, 1, 1);
        f.Bom.AddVersion(f.Bom.CreateBom(f.VAo, BomType.SanXuat), d0, new[] { new BomLineInput("VAI", "*", 1m) });     // 1 m vải / áo
        f.Bom.AddVersion(f.Bom.CreateBom(f.VQuan, BomType.SanXuat), d0, new[] { new BomLineInput("VAI", "*", 2m) });   // 2 m vải / quần
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 2, 1), new[] { new OrderLine(A, 100), new OrderLine(B, 50) });
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "NK1", new[] { ("VAI", 1000m) }));
        var gc = f.Place("GIACONG"); var may = f.Place("CHUYEN1");
        f.Iss.IssueNowCells(o, gc, new[] { SX }, new[] { new IssueCell("AO", A, 100), new IssueCell("QUAN", A, 100) }, null, "PX1");   // 300 m vải
        return (f, o, gc, may, new FinishedGoodsService(f.C, f.Orders, f.Iss));
    }

    static decimal Rem(Fixture f, long o, string v, string s) => f.Iss.Objects(o, SX).Single(x => x.Code == v).Sizes.Single(p => p.Size == s).Remaining;

    [Fact]
    public void Recall_ReturnsWorkAndNpl_ThenReissueToInternalLine()
    {
        var (f, o, gc, may, fg) = Setup();
        Assert.Equal(700m, f.Stock.OnHand("VAI"));
        Assert.Equal(0m, Rem(f, o, "AO", A));
        var doc = f.Iss.CreateRecall(o, gc, new[] { SX }, new[] { new IssueCell("AO", A, 40) }, "TH1", "Gia công chậm, chuyển chuyền nội bộ");
        Assert.Equal(0m, Rem(f, o, "AO", A));                                                       // nháp: chưa trả lại phần để cấp
        Assert.Equal(40m, new Queries(f.C).DocLines(doc).Single(l => l.Material == "VAI").Qty);                   // NPL thu hồi điền sẵn = định mức × 40
        f.Stock.Confirm(doc);
        Assert.Equal(40m, Rem(f, o, "AO", A));                                                      // đơn có lại 40 áo để cấp
        Assert.Equal(740m, f.Stock.OnHand("VAI"));                                                   // NPL về kho
        var mid = f.Cat.MaterialId("VAI");
        Assert.Equal(0m, f.Stock.CarryClosing(o, mid, IssueScopes.Place, gc));                       // trả đủ: gia công không dư không thiếu
        Assert.Equal(160m, fg.Sources(o).Single(s => s.PlaceId == gc).Issued);                       // gia công còn phải nộp 60 áo + 100 quần
        // cấp lại cho chuyền nội bộ: trong phần còn lại, không cần cấp vượt
        f.Iss.IssueNowCells(o, may, new[] { SX }, new[] { new IssueCell("AO", A, 40) }, null, "PX2");
        Assert.Equal(0m, Rem(f, o, "AO", A));
        Assert.Contains("Thu hồi việc", Db.Scalar(f.C, "SELECT note FROM stock_doc WHERE id=$i", null, ("$i", doc)) as string);
    }

    /// <summary>
    /// Chạy thử 12/2026: phiếu thu hồi in ra là "PHIẾU NHẬP KHO (TRẢ NPL)", không có số sản phẩm thu hồi – gia công ký nhận
    /// mà không thấy trả lại bao nhiêu sản phẩm, size nào. Phiếu phải ghi rõ là thu hồi việc và có khung chủng loại × size.
    /// </summary>
    [Fact]
    public void RecallVoucher_ShowsTitleAndProductMatrix()
    {
        var (f, o, gc, _, _) = Setup();
        var doc = f.Iss.CreateRecall(o, gc, new[] { SX }, new[] { new IssueCell("AO", A, 40), new IssueCell("QUAN", A, 15) }, "TH1", "Gia công chậm");
        var row = new Queries(f.C).Docs().Single(d => d.Id == doc);
        Assert.Equal("PHIẾU NHẬP KHO (THU HỒI VIỆC)", VoucherPdf.Title(row));
        var cells = VoucherPdf.QtyCells(f.C, row);
        Assert.Equal(new[] { ("AO", A, 40m), ("QUAN", A, 15m) }, cells.Select(c => (c.Variant, c.Size, c.Qty)).OrderBy(x => x.Variant).ToArray());
        var ret = f.Iss.CreateReturn(o, gc, "TR1", new[] { ("VAI", 1m) });                          // phiếu trả NPL thường: không đổi
        var rr = new Queries(f.C).Docs().Single(d => d.Id == ret);
        Assert.Equal("PHIẾU NHẬP KHO (TRẢ NPL)", VoucherPdf.Title(rr));
        Assert.Empty(VoucherPdf.QtyCells(f.C, rr));
        using var ms = new MemoryStream(); VoucherPdf.Generate(f.C, doc, ms); Assert.True(ms.Length > 1000);
    }

    [Fact]
    public void Recall_ReturnsLessNpl_PlaceStillHoldsSurplus()
    {
        var (f, o, gc, _, _) = Setup();
        var doc = f.Iss.CreateRecall(o, gc, new[] { SX }, new[] { new IssueCell("QUAN", A, 10) }, "TH1", "Thu hồi");
        f.Iss.SetActual(doc, "VAI", 15m);                                                            // phải trả 20 m, chỉ trả 15
        f.Stock.Confirm(doc);
        Assert.Equal(5m, f.Stock.CarryClosing(o, f.Cat.MaterialId("VAI"), IssueScopes.Place, gc));  // gia công còn giữ 5 m dư, phải trả về kho
    }

    [Fact]
    public void Recall_CannotExceedIssued_NorWhatWasAlreadyDelivered()
    {
        var (f, o, gc, may, fg) = Setup();
        Assert.Contains("vượt", Assert.Throws<BusinessException>(() =>
            f.Iss.CreateRecall(o, gc, new[] { SX }, new[] { new IssueCell("AO", A, 101) }, "TH1", "x")).Message);
        Assert.Throws<BusinessException>(() => f.Iss.CreateRecall(o, may, new[] { SX }, new[] { new IssueCell("AO", A, 1) }, "TH1", "x"));   // chuyền chưa nhận
        fg.Receive(o, gc, new[] { new FgLineInput("AO", A, 70) }, "NTP1");                           // gia công đã nộp 70 áo
        Assert.Contains("đã nộp", Assert.Throws<BusinessException>(() =>
            f.Iss.CreateRecall(o, gc, new[] { SX }, new[] { new IssueCell("AO", A, 31) }, "TH1", "x")).Message);
        f.Iss.CreateRecall(o, gc, new[] { SX }, new[] { new IssueCell("AO", A, 30) }, "TH1", "x");   // 30 chưa nộp: thu hồi được
        Assert.Throws<BusinessException>(() => f.Iss.CreateRecall(o, gc, new[] { SX }, new[] { new IssueCell("AO", A, 5) }, "TH2", ""));   // lý do bắt buộc
    }

    [Fact]
    public void CancelConfirmedRecall_RestoresEverything()
    {
        var (f, o, gc, _, fg) = Setup();
        var doc = f.Iss.CreateRecall(o, gc, new[] { SX }, new[] { new IssueCell("AO", A, 40) }, "TH1", "Thu hồi");
        f.Stock.Confirm(doc);
        f.Stock.Reverse(doc, "Nhầm", "HUY1");
        Assert.Equal(0m, Rem(f, o, "AO", A));
        Assert.Equal(700m, f.Stock.OnHand("VAI"));
        Assert.Equal(0m, f.Stock.CarryClosing(o, f.Cat.MaterialId("VAI"), IssueScopes.Place, gc));
        Assert.Equal(200m, fg.Sources(o).Single(s => s.PlaceId == gc).Issued);
        Assert.Empty(new IntegrityService(f.C).Run().Where(i => i.Level == "Lỗi"));
    }

    [Fact]
    public void CancelIssue_AfterRecall_IsBlocked_UntilRecallCancelled()
    {
        var (f, o, gc, _, _) = Setup();
        var px1 = Convert.ToInt64(Db.Scalar(f.C, "SELECT id FROM stock_doc WHERE doc_no='PX1'"));
        var doc = f.Iss.CreateRecall(o, gc, new[] { SX }, new[] { new IssueCell("AO", A, 40) }, "TH1", "Thu hồi");
        f.Stock.Confirm(doc);
        Assert.Contains("TH1", Assert.Throws<BusinessException>(() => f.Stock.Reverse(px1, "Nhầm", "HUY1")).Message);
        f.Stock.Reverse(doc, "Nhầm", "HUY2");
        f.Stock.Reverse(px1, "Nhầm", "HUY3");
        Assert.Equal(100m, Rem(f, o, "AO", A));
    }

    /// <summary>
    /// Chạy thử 12/2026: thu hồi 40 áo từ gia công, cấp lại cho chuyền nội bộ, rồi hủy phiếu thu hồi → đơn bị cấp vượt 40 áo
    /// (cả gia công lẫn chuyền cùng phải làm) mà không qua duyệt cấp vượt. Phải hủy phiếu cấp lại trước.
    /// </summary>
    [Fact]
    public void CancelRecall_AfterWorkReissued_IsBlocked_UntilReissueCancelled()
    {
        var (f, o, gc, may, _) = Setup();
        var doc = f.Iss.CreateRecall(o, gc, new[] { SX }, new[] { new IssueCell("AO", A, 40) }, "TH1", "Gia công chậm");
        f.Stock.Confirm(doc);
        var px2 = f.Iss.IssueNowCells(o, may, new[] { SX }, new[] { new IssueCell("AO", A, 40) }, null, "PX2");
        Assert.Contains("PX2", Assert.Throws<BusinessException>(() => f.Stock.Reverse(doc, "Nhầm", "HUY1")).Message);
        Assert.Equal(0m, Rem(f, o, "AO", A));                                                       // không bị cấp vượt
        f.Stock.Reverse(px2, "Cấp lại nhầm", "HUY2");
        f.Stock.Reverse(doc, "Nhầm", "HUY3");                                                       // hủy cấp lại trước → hủy thu hồi được
        Assert.Equal(0m, Rem(f, o, "AO", A));
    }

    /// <summary>Đơn đã được duyệt cấp vượt (cắt dư) mà phần thu hồi chưa cấp lại: hủy phiếu thu hồi nhầm vẫn được.</summary>
    [Fact]
    public void CancelRecall_NotReissued_StillAllowed_EvenWhenOrderWasOverIssuedWithApproval()
    {
        var (f, o, gc, _, _) = Setup();
        f.Iss.IssueNowCells(o, gc, new[] { SX }, new[] { new IssueCell("AO", A, 2) }, null, "PX2", "Cắt dư 2 áo");   // vượt đơn có duyệt
        var doc = f.Iss.CreateRecall(o, gc, new[] { SX }, new[] { new IssueCell("AO", A, 10) }, "TH1", "Thu hồi");
        f.Stock.Confirm(doc);
        f.Stock.Reverse(doc, "Nhầm", "HUY1");
        Assert.Equal(-2m, Rem(f, o, "AO", A));
    }

    [Fact]
    public void Recall_PlaceGotLessNplThanNorm_PrefillCappedAtWhatItHolds()
    {
        var (f, o, _, may, _) = Setup();
        var px = f.Iss.CreateIssueDraftCells(o, may, new[] { SX }, new[] { new IssueCell("AO", B, 50) }, null, "PX2");   // định mức 50 m
        f.Iss.SetActual(px, "VAI", 30m); f.Stock.Confirm(px);                                                     // thực cấp chỉ 30 m
        var doc = f.Iss.CreateRecall(o, may, new[] { SX }, new[] { new IssueCell("AO", B, 40) }, "TH1", "Thu hồi");
        Assert.Equal(30m, new Queries(f.C).DocLines(doc).Single(l => l.Material == "VAI").Qty);              // không điền quá số chuyền đang giữ
        f.Stock.Confirm(doc);
        Assert.Equal(-10m, f.Stock.CarryClosing(o, f.Cat.MaterialId("VAI"), IssueScopes.Place, may));          // còn 10 áo phải làm, đang thiếu 10 m
    }

    [Fact]
    public void Recall_PrintedVoucher_ShowsRecallTitleAndProducts()
    {   // phiếu in đủ để giao nhận: tên phiếu "thu hồi việc" + khung sản phẩm thu hồi (chủng loại × size), không chỉ "trả NPL"
        var (f, o, gc, _, _) = Setup();
        var doc = f.Iss.CreateRecall(o, gc, new[] { SX }, new[] { new IssueCell("AO", A, 40), new IssueCell("QUAN", A, 10) }, "TH1", "Gia công chậm");
        var d = new Queries(f.C).Docs().Single(x => x.Id == doc);
        Assert.Equal("PHIẾU NHẬP KHO (THU HỒI VIỆC)", VoucherPdf.Title(d));
        Assert.Equal(new[] { ("AO", A, 40m), ("QUAN", A, 10m) }, VoucherPdf.QtyCells(f.C, d).Select(x => (x.Variant, x.Size, x.Qty)).OrderBy(x => x.Variant).ToArray());
        using var ms = new MemoryStream(); VoucherPdf.Generate(f.C, doc, ms); Assert.True(ms.Length > 1000);
    }
}
