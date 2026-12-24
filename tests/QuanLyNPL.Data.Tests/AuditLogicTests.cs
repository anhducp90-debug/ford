using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>
/// Đợt audit logic nghiệp vụ & số liệu (12/2026): mỗi bài tái hiện một lỗi tìm ra (mã cũ không đạt), giữ lại để chống thụt lùi.
/// Nguyên tắc: một con số giống nhau ở mọi nơi; kiểm tra lúc lập phiếu nháp phải còn đúng lúc xác nhận.
/// </summary>
public class AuditLogicTests
{
    const string A = "110/56", B = "110/60";
    const string SX = IssueScopes.SanXuat;

    /// <summary>Như RecallTests: áo 1 m vải, quần 2 m vải; đơn 100 bộ size A + 50 bộ size B; gia công nhận 100 áo + 100 quần size A.</summary>
    static (Fixture f, long o, long gc, long may, FinishedGoodsService fg) Setup()
    {
        var f = new Fixture(); var d0 = new DateTime(2026, 1, 1);
        f.Bom.AddVersion(f.Bom.CreateBom(f.VAo, BomType.SanXuat), d0, new[] { new BomLineInput("VAI", "*", 1m) });
        f.Bom.AddVersion(f.Bom.CreateBom(f.VQuan, BomType.SanXuat), d0, new[] { new BomLineInput("VAI", "*", 2m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 2, 1), new[] { new OrderLine(A, 100), new OrderLine(B, 50) });
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "NK1", new[] { ("VAI", 1000m) }));
        var gc = f.Place("GIACONG"); var may = f.Place("CHUYEN1");
        f.Iss.IssueNowCells(o, gc, new[] { SX }, new[] { new IssueCell("AO", A, 100), new IssueCell("QUAN", A, 100) }, null, "PX1");
        return (f, o, gc, may, new FinishedGoodsService(f.C, f.Orders, f.Iss));
    }

    static decimal Fg(FinishedGoodsService fg, long o, long place) => fg.Sources(o).Single(s => s.PlaceId == place).Received;
    static decimal Issued(FinishedGoodsService fg, long o, long place) => fg.Sources(o).SingleOrDefault(s => s.PlaceId == place)?.Issued ?? 0m;

    // ---- Lỗi 1: hai phiếu thu hồi nháp cùng ô – phiếu thứ hai không trừ phần đang thu hồi khi đối chiếu số đã nộp thành phẩm ----
    [Fact]
    public void Recall_TwoDrafts_CannotTogetherRecallWhatWasAlreadyDelivered()
    {
        var (f, o, gc, _, fg) = Setup();
        fg.Receive(o, gc, new[] { new FgLineInput("AO", A, 60) }, "NTP1");                      // đã nộp 60 áo → còn 40 áo chưa làm
        f.Iss.CreateRecall(o, gc, new[] { SX }, new[] { new IssueCell("AO", A, 40) }, "TH1", "Thu hồi");
        Assert.Throws<BusinessException>(() =>                                                     // thu hồi thêm 40 nữa: vượt phần chưa nộp
            f.Iss.CreateRecall(o, gc, new[] { SX }, new[] { new IssueCell("AO", A, 40) }, "TH2", "Thu hồi lần 2"));
    }

    // ---- Lỗi 2: phiếu thu hồi lập khi chưa nộp thành phẩm, sau đó nơi đó nộp thành phẩm → xác nhận thu hồi làm đã nộp > đã cấp ----
    [Fact]
    public void Recall_ConfirmRechecks_DeliveredAfterDraft()
    {
        var (f, o, gc, _, fg) = Setup();
        var th = f.Iss.CreateRecall(o, gc, new[] { SX }, new[] { new IssueCell("AO", A, 40) }, "TH1", "Thu hồi");
        fg.Receive(o, gc, new[] { new FgLineInput("AO", A, 80) }, "NTP1");                      // trong lúc phiếu thu hồi còn nháp, gia công nộp 80 áo
        Assert.Contains("đã nộp", Assert.Throws<BusinessException>(() => f.Stock.Confirm(th)).Message);
        Assert.Equal(200m, Issued(fg, o, gc));                                                     // không ghi gì
        Assert.Equal(1000m - 300m, f.Stock.OnHand("VAI"));
    }

    // ---- Lỗi 3: thu hồi rồi cấp lại cho nơi khác, sau đó giảm đơn → phần vượt đơn bị tính hai lần (cả nơi đã thu hồi lẫn nơi cấp sau) ----
    [Fact]
    public void OverOrder_AfterRecallAndReissue_CountsExcessOnce()
    {
        var (f, o, gc, may, _) = Setup();
        f.Stock.Confirm(f.Iss.CreateRecall(o, gc, new[] { SX }, new[] { new IssueCell("AO", A, 40) }, "TH1", "Chuyển chuyền nội bộ"));
        f.Iss.IssueNowCells(o, may, new[] { SX }, new[] { new IssueCell("AO", A, 40) }, null, "PX2");
        new OrderAdjustmentService(f.C, f.Orders, f.Stock).Apply(o, new[] { new OrderLine(A, 80), new OrderLine(B, 50) }, "Khách giảm đơn");
        // áo size A: đã cấp 60 (gia công) + 40 (chuyền) = 100, đơn 80 → vượt 20 áo = 20 m, tính cho phiếu cấp sau cùng (chuyền)
        // quần size A: gia công 100, đơn 80 → vượt 20 quần = 40 m
        var dư = f.Iss.Settlement(o).ToDictionary(s => s.PlaceId!.Value, s => s.Balance);
        Assert.Equal(40m, dư[gc]);
        Assert.Equal(20m, dư[may]);
    }

    // ---- Lỗi 4: giảm đơn trước, thu hồi sau → xác nhận thu hồi không ghi lại phần vượt đơn (số dư nơi nhận sai cho tới khi đóng đơn) ----
    [Fact]
    public void OverOrder_RecallAfterReduction_ReconcilesOnConfirm()
    {
        var (f, o, gc, _, _) = Setup();
        new OrderAdjustmentService(f.C, f.Orders, f.Stock).Apply(o, new[] { new OrderLine(A, 80), new OrderLine(B, 50) }, "Khách giảm đơn");
        Assert.Equal(20m + 40m, f.Iss.Settlement(o).Single().Balance);                             // vượt 20 áo + 20 quần → dư 60 m
        f.Stock.Confirm(f.Iss.CreateRecall(o, gc, new[] { SX }, new[] { new IssueCell("AO", A, 20) }, "TH1", "Thu hồi phần vượt"));
        Assert.Equal(40m, f.Iss.Settlement(o).Single().Balance);                                   // áo hết vượt, còn dư 40 m của quần
        Assert.Equal(40m, f.Stock.CarryClosing(o, f.Cat.MaterialId("VAI"), IssueScopes.Place, gc)); // sổ cân đối = quyết toán
    }

    // ---- Lỗi 5: sửa dòng phiếu thu hồi nháp bằng đường sửa phiếu thường làm mất nhu cầu âm → nơi nhận bị báo thiếu ----
    [Fact]
    public void RecallDraft_CannotBeEditedAsPlainDraft()
    {
        var (f, o, gc, _, _) = Setup();
        var th = f.Iss.CreateRecall(o, gc, new[] { SX }, new[] { new IssueCell("AO", A, 40) }, "TH1", "Thu hồi");
        Assert.Throws<BusinessException>(() => f.Stock.ReplaceDraftLines(th, new[] { ("VAI", 40m) }));
    }

    // ---- Lỗi 6: hủy phiếu cấp (phiếu đảo) khi nơi đó đã nộp thành phẩm → đã nộp > đã cấp (tìm ra bằng ReconcileSimTests, hạt giống 133) ----
    [Fact]
    public void CancelIssue_AfterFinishedGoodsDelivered_IsBlocked_UntilReceiptCancelled()
    {
        var (f, o, gc, _, fg) = Setup();
        var px1 = Convert.ToInt64(Db.Scalar(f.C, "SELECT id FROM stock_doc WHERE doc_no='PX1'"));
        var ntp = fg.Receive(o, gc, new[] { new FgLineInput("AO", A, 70) }, "NTP1");
        Assert.Contains("đã nộp", Assert.Throws<BusinessException>(() => f.Stock.Reverse(px1, "Nhầm nơi nhận", "HUY1")).Message);
        Assert.Equal(200m, Issued(fg, o, gc));
        fg.Cancel(ntp, "Nhập nhầm");
        f.Stock.Reverse(px1, "Nhầm nơi nhận", "HUY1");                                            // hủy phiếu nhập TP trước thì hủy được
        Assert.Equal(0m, Issued(fg, o, gc));
    }

    // ---- Lỗi 7: hủy phiếu thu hồi khi phần thu hồi đã cấp lại cho nơi khác → đã cấp vượt đơn không lý do (ReconcileSimTests, hạt giống 130) ----
    [Fact]
    public void CancelRecall_AfterReissue_IsBlocked()
    {
        var (f, o, gc, may, _) = Setup();
        var th = f.Iss.CreateRecall(o, gc, new[] { SX }, new[] { new IssueCell("AO", A, 40) }, "TH1", "Chuyển chuyền nội bộ");
        f.Stock.Confirm(th);
        f.Iss.IssueNowCells(o, may, new[] { SX }, new[] { new IssueCell("AO", A, 30) }, null, "PX2");   // cấp lại 30 / 40
        Assert.Contains("cấp lại", Assert.Throws<BusinessException>(() => f.Stock.Reverse(th, "Nhầm", "HUY1")).Message);
        Assert.Empty(new IntegrityService(f.C).Run().Where(i => i.Level == "Lỗi"));
    }

    // ---- Lỗi 8: xóa hẳn (bản Quản trị) một phiếu đã hủy bằng phiếu đảo – phiếu đảo ở lại, tồn bị trừ hai lần ----
    [Fact]
    public void DeleteDoc_WithReversal_RemovesThePair()
    {
        using var f = new Fixture();
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "NK1", new[] { ("VAI", 100m) }));
        var nk2 = f.Stock.CreateDraft("IN", "NK2", new[] { ("VAI", 50m) }); f.Stock.Confirm(nk2);
        f.Stock.Reverse(nk2, "Nhập nhầm", "HUY1");
        Assert.Equal(100m, f.Stock.OnHand("VAI"));
        new DeleteService(f.C).DeleteDoc(nk2, "dọn dữ liệu chạy thử");
        Assert.Equal(100m, f.Stock.OnHand("VAI"));                                                  // bỏ cả cặp phiếu gốc + phiếu đảo
        Assert.Empty(new IntegrityService(f.C).Run().Where(i => i.Level == "Lỗi"));
    }

    // ---- Lỗi 9: hủy phiếu kiểm kê nháp ghi nhật ký không có số phiếu (đọc số phiếu sau khi đã xóa) ----
    [Fact]
    public void DeleteCountDraft_LogsDocNo()
    {
        using var f = new Fixture();
        var cnt = new StockCountService(f.C, f.Stock);
        cnt.DeleteDraft(cnt.Create("KK1", new[] { ("VAI", 5m) }, "đếm", f.Cust), "lập nhầm");
        Assert.Equal("KK1", Db.Scalar(f.C, "SELECT ref_text FROM audit_log WHERE action='Hủy phiếu nháp' ORDER BY id DESC LIMIT 1") as string);
    }

    // ---- Dò: một mã NPL ghi hai dòng trên phiếu trả – mỗi dòng kiểm riêng với số đã nhận → trả vượt ----
    [Fact]
    public void Return_DuplicateMaterialLines_CannotExceedWhatPlaceReceived()
    {
        var (f, o, gc, _, _) = Setup();                                                            // gia công nhận 300 m vải
        var tr = f.Iss.CreateReturn(o, gc, "TR1", new[] { ("VAI", 200m), ("VAI", 200m) });
        Assert.Throws<BusinessException>(() => f.Stock.Confirm(tr));
        Assert.Equal(700m, f.Stock.OnHand("VAI"));
    }

    // ---- Cùng loại: điều chuyển dư ghi một mã hai dòng – mỗi dòng kiểm riêng với số dư → chuyển vượt số dư ----
    [Fact]
    public void TransferSurplus_DuplicateLines_CannotExceedSurplus()
    {
        var (f, o, gc, may, _) = Setup();
        f.Stock.Confirm(f.Iss.CreateSupplementForPlace(o, gc, "BU1", new[] { ("VAI", 40m) }, SupplementKind.BuThieu));   // gia công dư 40 m
        Assert.Equal(40m, f.Stock.CarryClosing(o, f.Cat.MaterialId("VAI"), IssueScopes.Place, gc));
        Assert.Throws<BusinessException>(() => f.Iss.TransferSurplus("DC1", o, gc, o, may, new[] { new SurplusLine("VAI", 30m), new SurplusLine("VAI", 30m) }));
    }

    // ---- Lỗi 10: nơi nhận nhận Tổ cắt + Sản xuất ở size A nhưng chỉ Sản xuất ở size B → màn hình báo thu hồi được size B,
    //      lập phiếu lại báo "Tổ cắt vượt số đã cấp (0)" (phiếu thu hồi dựng mọi loại BOM cho mọi ô) ----
    [Fact]
    public void Recall_OnlyTypesThePlaceReceivedForThatCell()
    {
        using var f = new Fixture(); var d0 = new DateTime(2026, 1, 1);
        f.Bom.AddVersion(f.Bom.CreateBom(f.VAo, BomType.ToCat), d0, new[] { new BomLineInput("VAI", "*", 1m) });
        f.Bom.AddVersion(f.Bom.CreateBom(f.VAo, BomType.SanXuat), d0, new[] { new BomLineInput("KHOA", "*", 1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 2, 1), new[] { new OrderLine(A, 20), new OrderLine(B, 20) });
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "NK1", new[] { ("VAI", 100m), ("KHOA", 100m) }));
        var gc = f.Place("GIACONG");
        f.Iss.IssueNowCells(o, gc, new[] { IssueScopes.ToCat, SX }, new[] { new IssueCell("AO", A, 10) }, null, "PX1");   // cắt + may size A
        f.Iss.IssueNowCells(o, gc, new[] { SX }, new[] { new IssueCell("AO", B, 10) }, null, "PX2");                      // chỉ may size B (đã cắt ở nơi khác)
        var (types, cells) = f.Iss.RecallCapacity(o, gc);
        Assert.Equal(10m, cells[("AO", B)]);
        var th = f.Iss.CreateRecall(o, gc, types, new[] { new IssueCell("AO", B, 5) }, "TH1", "Thu hồi");
        Assert.Equal(new[] { ("KHOA", 5m) }, new Queries(f.C).DocLines(th).Select(l => (l.Material, l.Qty)).ToArray());   // chỉ NPL Sản xuất
        f.Stock.Confirm(th);
        Assert.Equal(15m, f.Iss.Objects(o, SX).Single(x => x.Code == "AO").Sizes.Single(p => p.Size == B).Remaining);         // đơn 20 − (10 − 5)
        Assert.Equal(20m, f.Iss.Objects(o, IssueScopes.ToCat).Single(x => x.Code == "AO").Sizes.Single(p => p.Size == B).Remaining);
    }

    // ---- Lỗi 11: % đã cấp làm tròn lên 100 khi còn thiếu (299 / 300 → 99,7 → 100; 1999 / 2000 → 99,95 → 100,0)
    //      → chặng Cấp phát báo "Đã cấp 100%" (xong), Tổng quan không báo đơn quá hạn chưa cấp đủ ----
    [Fact]
    public void IssuedPercent_NeverShows100_WhileSomethingIsLeft()
    {
        var (f, o, gc, _, _) = Setup();                                                            // đơn 150 bộ × 2 chủng loại = 300 SP; đã cấp 200
        f.Iss.IssueNowCells(o, gc, new[] { SX }, new[] { new IssueCell("AO", B, 50), new IssueCell("QUAN", B, 49) }, null, "PX2");   // 299 / 300
        var st = new WorkflowService(f.C, f.Orders, f.Stock, f.Iss).Stages(o).Single(s => s.Name == "Cấp phát");
        Assert.NotEqual("done", st.State);
        Assert.DoesNotContain("100%", st.Detail);

        using var g = new Fixture(); var d0 = new DateTime(2026, 1, 1);
        g.Bom.AddVersion(g.Bom.CreateBom(g.VAo, BomType.SanXuat), d0, new[] { new BomLineInput("VAI", "*", 1m) });
        var o2 = g.Orders.CreateOrder(g.Prod, "DH2", d0, new[] { new OrderLine(A, 2000) }, DateTime.Today.AddDays(-1));   // đã quá hạn
        g.Stock.Confirm(g.Stock.CreateDraft("IN", "NK1", new[] { ("VAI", 5000m) }));
        g.Iss.IssueNowCells(o2, g.Place("T1"), new[] { SX }, new[] { new IssueCell("AO", A, 1999) }, null, "PX1");
        var row = new OrderPulseService(g.C, g.Orders, g.Stock, g.Iss, new ReportService(g.C, g.Orders, g.Stock)).Load(null, d0, DateTime.Today).Orders.Single(x => x.Id == o2);
        Assert.True(row.IssuedPct < 100, $"đã cấp {row.IssuedPct}%");
    }
}
