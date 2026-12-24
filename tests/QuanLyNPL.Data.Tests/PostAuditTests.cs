using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Đợt sau audit (12/2026, chủ dự án duyệt): phiếu nháp giữ hàng; sắp hết theo BOM đơn mở; NPL không đơn mở nào cần; ...</summary>
public class PostAuditTests
{
    const string SX = IssueScopes.SanXuat;

    static (Fixture f, long o1, long o2) TwoOrders()
    {
        var f = new Fixture(); var d0 = new DateTime(2026, 1, 1);
        f.Bom.AddVersion(f.Bom.CreateBom(f.VAo, BomType.SanXuat), d0, new[] { new BomLineInput("VAI", "*", 1m) });
        f.Bom.AddVersion(f.Bom.CreateBom(f.VQuan, BomType.SanXuat), d0, new[] { new BomLineInput("VAI", "*", 1m) });
        var o1 = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 2, 1), new[] { new OrderLine("110/56", 50) });
        var o2 = f.Orders.CreateOrder(f.Prod, "DH2", new DateTime(2026, 2, 1), new[] { new OrderLine("110/56", 50) });
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "NK1", new[] { ("VAI", 100m) }));
        return (f, o1, o2);
    }

    /// <summary>R2: phiếu nháp của đơn khác giữ hàng – đơn A không xác nhận lấy mất phần phiếu nháp đơn B đang giữ.</summary>
    [Fact]
    public void Confirm_RespectsDraftsOfOtherOrders()
    {
        var (f, o1, o2) = TwoOrders();
        var pxB = f.Iss.CreateIssueDraftCells(o2, f.Place("CHUYEN2"), new[] { SX }, new[] { new IssueCell("AO", "110/56", 50), new IssueCell("QUAN", "110/56", 30) }, null, "PXB");   // giữ 80 m
        var pxA = f.Iss.CreateIssueDraftCells(o1, f.Place("CHUYEN1"), new[] { SX }, new[] { new IssueCell("AO", "110/56", 50) }, null, "PXA");                                         // cần 50 m
        f.Iss.FillActualFromSuggested(pxA);
        var ex = Assert.Throws<BusinessException>(() => f.Stock.Confirm(pxA));
        Assert.Contains("PXB", ex.Message);                                   // báo rõ phiếu nào đang giữ
        Assert.Equal(20m, f.Stock.OnHand("VAI") - f.Stock.ReservedForOthers("VAI", o1, exceptDocId: pxA));
        f.Iss.FillActualFromSuggested(pxB); f.Stock.Confirm(pxB);           // phiếu đang giữ vẫn xác nhận được
        Assert.Equal(20m, f.Stock.OnHand("VAI"));
    }

    /// <summary>Phiếu nháp cùng đơn không chặn nhau (thủ kho thấy trên cùng đơn); phiếu tự giữ không chặn chính nó.</summary>
    [Fact]
    public void Confirm_SameOrderDrafts_DoNotBlock()
    {
        var (f, o1, _) = TwoOrders();
        var a = f.Iss.CreateIssueDraftCells(o1, f.Place("CHUYEN1"), new[] { SX }, new[] { new IssueCell("AO", "110/56", 50) }, null, "PX1");
        var b = f.Iss.CreateIssueDraftCells(o1, f.Place("CHUYEN2"), new[] { SX }, new[] { new IssueCell("QUAN", "110/56", 50) }, null, "PX2");
        f.Iss.FillActualFromSuggested(a); f.Stock.Confirm(a);
        f.Iss.FillActualFromSuggested(b); f.Stock.Confirm(b);
        Assert.Equal(0m, f.Stock.OnHand("VAI"));
    }

    /// <summary>Sắp hết / hết hàng chỉ cảnh báo NPL đang dùng trong BOM của đơn đang mở (chủ dự án chốt 12/2026).</summary>
    [Fact]
    public void LowStock_OnlyMaterialsInBomOfOpenOrders()
    {
        var (f, o1, o2) = TwoOrders();                                              // VAI trong BOM; KHOA, CHI không
        var w = new WarehouseInfoService(f.C);
        w.SetMaterialInfo("VAI", new MaterialInfo(MinQty: 500m));
        w.SetMaterialInfo("KHOA", new MaterialInfo(MinQty: 10m));                  // tồn 0 nhưng không đơn mở nào dùng
        var rep = new ReportService(f.C, f.Orders, f.Stock);
        Assert.Equal(new[] { "VAI" }, rep.LowStock(new ReportFilter()).Rows.Select(r => (string)r[0]!).ToArray());
        var now = rep.CurrentStock(new ReportFilter());
        Assert.Equal("Bình thường", now.Rows.Where(r => (string)r[0]! == "KHOA").Select(r => now.Val(r, "Mức tồn")).Single());
        f.Orders.SetStatus(o1, false); f.Orders.SetStatus(o2, false);              // đóng hết đơn: không còn cảnh báo sắp hết
        Assert.Empty(rep.LowStock(new ReportFilter()).Rows);
        var dash = new DashboardService(f.C, f.Stock).Load(new DashFilter(DateTime.Today.AddDays(-29), DateTime.Today));
        Assert.Equal(0, dash.Low + dash.Out);
    }

    static WorkflowService Wf(Fixture f) => new(f.C, f.Orders, f.Stock, f.Iss);

    /// <summary>Đề xuất 3: NPL tồn kho mà không đơn đang mở nào cần (vượt phần đơn mở còn phải cấp) – báo ở Tồn hiện tại và Cần lưu ý.</summary>
    [Fact]
    public void IdleStock_BeyondOpenOrdersNeed_ShownInStockAndTodo()
    {
        var (f, o1, o2) = TwoOrders();                                    // VAI 100; mỗi đơn cần 100 (50 áo + 50 quần)
        var rep = new ReportService(f.C, f.Orders, f.Stock);
        var cur = rep.CurrentStock(new ReportFilter());
        decimal? Col(string m, string col) => (decimal?)cur.Val(cur.Rows.Single(r => (string)r[0]! == m), col);
        Assert.Equal(-100m, Col("VAI", "Thừa / thiếu so với đơn mở"));     // đáp ứng đơn đang mở: tồn 100, cần 200 → thiếu 100 (số âm)
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "NK2", new[] { ("KHOA", 30m), ("VAI", 150m) }));   // VAI 250 vs cần 200 → thừa 50; KHOA không đơn nào dùng → thừa 30
        cur = rep.CurrentStock(new ReportFilter());
        Assert.Equal(200m, Col("VAI", "Đơn mở còn cần"));
        Assert.Equal(50m, Col("VAI", "Thừa / thiếu so với đơn mở"));
        Assert.Equal(30m, Col("KHOA", "Thừa / thiếu so với đơn mở"));
        f.Iss.IssueNowCells(o1, f.Place("C1"), new[] { SX }, new[] { new IssueCell("AO", "110/56", 50) }, null, "PX1");   // cấp 50: đơn mở còn cần 150, tồn 200 → dư vẫn 50
        cur = rep.CurrentStock(new ReportFilter());
        Assert.Equal(150m, Col("VAI", "Đơn mở còn cần")); Assert.Equal(50m, Col("VAI", "Thừa / thiếu so với đơn mở"));
        var t = Assert.Single(Wf(f).Todos(), x => x.Group == "Tồn kho không đơn nào cần");
        Assert.Contains("KH1", t.Title); Assert.Contains("2 mã", t.Title); Assert.Equal("stock", t.Target);
    }

    /// <summary>Đề xuất 4: đơn thiếu NPL còn ≤ 7 ngày đến hạn, hoặc thiếu NPL khâu Cắt → Cần làm ngay (bad).</summary>
    [Fact]
    public void ShortOrder_DueWithin7Days_OrCutStageShort_IsUrgent()
    {
        var f = new Fixture(); var d0 = new DateTime(2026, 1, 1);
        f.BomAll(d0, new[] { new BomLineInput("VAI", "*", 1m) });                                             // Cắt: VAI
        foreach (var v in new[] { f.VAo, f.VQuan }) f.Bom.AddVersion(f.Bom.CreateBom(v, BomType.SanXuat), d0, new[] { new BomLineInput("CHI", "*", 1m) });
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "NK1", new[] { ("VAI", 100m) }));                          // đủ vải, thiếu chỉ
        var far = f.Orders.CreateOrder(f.Prod, "DH-XA", DateTime.Today, new[] { new OrderLine("110/56", 10) }, DateTime.Today.AddDays(30));
        var near = f.Orders.CreateOrder(f.Prod, "DH-GAN", DateTime.Today, new[] { new OrderLine("110/56", 10) }, DateTime.Today.AddDays(5));
        TodoItem Short(long o) => Wf(f).Todos().Single(x => x.OrderId == o && x.Title.Contains("thiếu NPL"));
        Assert.Equal("warn", Short(far).Severity);                                                             // thiếu chỉ (Sản xuất), còn xa hạn
        Assert.Equal("bad", Short(near).Severity);                                                             // còn 5 ngày
        Assert.Contains("ngày", Short(near).Title);
        var cut = f.Orders.CreateOrder(f.Prod, "DH-CAT", DateTime.Today, new[] { new OrderLine("110/56", 100) }, DateTime.Today.AddDays(30));   // cần 200 m vải
        Assert.Equal("bad", Short(cut).Severity);
        Assert.Contains("Cắt", Short(cut).Title);
    }

    /// <summary>Đề xuất 7: nhắc chưa khóa sổ tháng trước và quá 30 ngày chưa kiểm kê (Cần lưu ý).</summary>
    [Fact]
    public void Reminders_PeriodNotLocked_AndNoStockCount()
    {
        var f = new Fixture();
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "NK1", new[] { ("VAI", 10m) }));
        var first = DateTime.Today.AddDays(1 - DateTime.Today.Day);
        Db.Exec(f.C, "UPDATE stock_txn SET created_at=$t", null, ("$t", Db.Date(first.AddMonths(-2).AddDays(3))));   // có phát sinh từ 2 tháng trước
        var todos = Wf(f).Todos();
        var lockT = Assert.Single(todos, x => x.Group == "Việc định kỳ" && x.Target == "control");
        Assert.Contains($"{first.AddDays(-1):MM/yyyy}", lockT.Title);
        Assert.Single(todos, x => x.Group == "Việc định kỳ" && x.Target == "count");
        new PeriodLockService(f.C).Lock(first.AddDays(-1), "Khóa sổ tháng");
        Assert.DoesNotContain(Wf(f).Todos(), x => x.Group == "Việc định kỳ" && x.Target == "control");
    }

    /// <summary>Đề xuất 5: giảm đơn xuống dưới số thành phẩm đã nhập / đã khai báo đóng thùng → cảnh báo ở màn xem trước.</summary>
    [Fact]
    public void AdjustPreview_WarnsBelowFinishedGoodsReceivedOrPacked()
    {
        var (f, o1, _) = TwoOrders();
        var c1 = f.Place("C1");
        f.Iss.IssueNowCells(o1, c1, new[] { SX }, new[] { new IssueCell("AO", "110/56", 50), new IssueCell("QUAN", "110/56", 50) }, null, "PX1");
        var fg = new FinishedGoodsService(f.C, f.Orders, f.Iss);
        fg.Receive(o1, c1, new[] { new FgLineInput("AO", "110/56", 30), new FgLineInput("QUAN", "110/56", 30) }, "NTP1");
        fg.DeclareRows(o1, new[] { new FgPackRow(FinishedGoodsService.Thung, "1-2", "110/56", 10) });      // khai báo 20 bộ
        var adj = new OrderAdjustmentService(f.C, f.Orders, f.Stock);
        var w = adj.Preview(o1, new[] { new OrderLine("110/56", 25) }).Warnings;
        Assert.Contains(w, x => x.Contains("AO") && x.Contains("đã nhập 30 thành phẩm"));
        Assert.DoesNotContain(w, x => x.Contains("thùng"));
        w = adj.Preview(o1, new[] { new OrderLine("110/56", 15) }).Warnings;
        Assert.Contains(w, x => x.Contains("đã khai báo 20 bộ vào thùng"));
        Assert.Empty(adj.Preview(o1, new[] { new OrderLine("110/56", 40) }).Warnings.Where(x => x.Contains("thành phẩm") || x.Contains("thùng")));
    }

    /// <summary>Đề xuất 6: thu hồi việc – NPL đếm được (cuộn, cái) điền sẵn làm tròn xuống (không điền 0,6 cuộn), NPL đo (m) giữ 2 số lẻ.</summary>
    [Fact]
    public void Recall_CountableNpl_PrefillRoundedDown()
    {
        var f = new Fixture(); var d0 = new DateTime(2026, 1, 1);
        foreach (var v in new[] { f.VAo, f.VQuan })
            f.Bom.AddVersion(f.Bom.CreateBom(v, BomType.SanXuat), d0, new[] { new BomLineInput("CHI", "*", 0.03m), new BomLineInput("VAI", "*", 1.25m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", d0, new[] { new OrderLine("110/56", 100) });
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "NK1", new[] { ("CHI", 100m), ("VAI", 500m) }));
        var gc = f.Place("GC");
        f.Iss.IssueNowCells(o, gc, new[] { SX }, new[] { new IssueCell("AO", "110/56", 100) }, null, "PX1");   // CHI 3 cuộn, VAI 125 m
        var doc = f.Iss.CreateRecall(o, gc, new[] { SX }, new[] { new IssueCell("AO", "110/56", 47) }, "TH1", "Thu hồi");   // định mức CHI 1,41 cuộn, VAI 58,75 m
        var lines = new Queries(f.C).DocLines(doc);
        Assert.Equal(1m, lines.Single(l => l.Material == "CHI").Qty);
        Assert.Equal(58.75m, lines.Single(l => l.Material == "VAI").Qty);
    }

    /// <summary>
    /// Đề xuất 1 (quyết toán theo tổ khi đóng đơn): hao hụt thực tế = NPL nơi đó đã nhận − đã trả − định mức × thành phẩm nơi đó đã nộp.
    /// Nơi không nộp thành phẩm (tổ cắt) không tính.
    /// </summary>
    [Fact]
    public void Settlement_ActualLossPerPlace_FromFinishedGoods()
    {
        var (f, o1, _) = TwoOrders();
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "NK2", new[] { ("VAI", 100m) }));
        var c1 = f.Place("C1");
        f.Iss.IssueNowCells(o1, c1, new[] { SX }, new[] { new IssueCell("AO", "110/56", 50), new IssueCell("QUAN", "110/56", 50) }, null, "PX1");   // 100 m
        var fg = new FinishedGoodsService(f.C, f.Orders, f.Iss);
        fg.Receive(o1, c1, new[] { new FgLineInput("AO", "110/56", 48), new FgLineInput("QUAN", "110/56", 49) }, "NTP1");                  // nộp 97 → định mức 97 m
        f.Stock.Confirm(f.Iss.CreateReturn(o1, c1, "TR1", new[] { ("VAI", 1m) }));                                                          // trả 1 m
        var rep = new ReportService(f.C, f.Orders, f.Stock).SettlementReport(o1);
        var row = rep.Rows.Single(r => (string)r[1]! == "VAI");
        Assert.Equal(97m, rep.Val(row, "Định mức × TP đã nộp"));
        Assert.Equal(2m, rep.Val(row, "Hao hụt thực tế"));                                                                                   // 100 − 1 − 97
        Assert.Contains(rep.Filters, x => x.StartsWith("Hao hụt thực tế theo nơi nhận") && x.Contains("Tổ C1") && x.Contains("VAI 2 m"));
    }
}

/// <summary>Đề xuất 8: không mở 2 phần mềm cùng lúc trên một dữ liệu.</summary>
public class InstanceLockTests
{
    [Fact]
    public void SecondInstance_OnSameDataDir_IsRefused_UntilFirstCloses()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gs_lock_" + Guid.NewGuid().ToString("N"));
        try
        {
            var first = InstanceLock.TryAcquire(dir);
            Assert.NotNull(first);
            Assert.Null(InstanceLock.TryAcquire(dir));
            using (var other = InstanceLock.TryAcquire(dir + "_khac")) Assert.NotNull(other);   // thư mục dữ liệu khác: được
            first!.Dispose();
            using var again = InstanceLock.TryAcquire(dir);
            Assert.NotNull(again);
        }
        finally { try { Directory.Delete(dir, true); Directory.Delete(dir + "_khac", true); } catch { } }
    }
}
