using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Audit toàn bộ nghiệp vụ (12/2026): mỗi bài tái hiện một chỗ số liệu trên màn hình chưa khớp (mã cũ không đạt).</summary>
public class FullAuditTests
{
    const string SX = IssueScopes.SanXuat;

    static (Fixture f, long o) OneOrder()
    {
        var f = new Fixture(); var d0 = new DateTime(2026, 1, 1);
        f.Bom.AddVersion(f.Bom.CreateBom(f.VAo, BomType.SanXuat), d0, new[] { new BomLineInput("VAI", "*", 1m) });
        f.Bom.AddVersion(f.Bom.CreateBom(f.VQuan, BomType.SanXuat), d0, new[] { new BomLineInput("VAI", "*", 1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 2, 1), new[] { new OrderLine("110/56", 50) });
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "NK1", new[] { ("VAI", 100m) }));
        return (f, o);
    }

    /// <summary>Báo cáo ngày: phiếu cấp nháp chưa nhập thực cấp vẫn đang giữ số đề xuất – cột Nội dung phải ghi số đang giữ, không để trống.</summary>
    [Fact]
    public void Daily_DraftIssue_ShowsHeldQuantity()
    {
        var (f, o) = OneOrder();
        f.Iss.CreateIssueDraftCells(o, f.Place("CHUYEN1"), new[] { SX }, new[] { new IssueCell("AO", "110/56", 50) }, null, "PX1");
        var day = new ReportService(f.C, f.Orders, f.Stock).Daily(DateTime.Today);
        var row = day.Rows.Single(r => (string)r[3]! == "PX1");
        Assert.Equal("Nháp – chưa xác nhận", (string)row[4]!);
        Assert.Contains("VAI 50", (string)row[7]!);
    }

    /// <summary>
    /// Mục 68: thành phẩm nhập từ nguồn khác (nơi chưa nhận NPL, lý do + PIN) ở size kho NPL chưa cấp – hàng đã vào kho thành phẩm thì phải
    /// đóng thùng và xuất được (trước: "Size … chưa được cấp NPL cho đơn – chưa khai báo thùng được", hàng kẹt trong kho).
    /// </summary>
    [Fact]
    public void Pack_FinishedGoodsFromOtherSource_InSizeWithoutIssue()
    {
        var f = new Fixture(); var d0 = new DateTime(2026, 1, 1);
        foreach (var v in new[] { f.VAo, f.VQuan }) f.Bom.AddVersion(f.Bom.CreateBom(v, BomType.SanXuat), d0, new[] { new BomLineInput("VAI", "*", 1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", d0, new[] { new OrderLine("110/56", 10), new OrderLine("110/60", 6) });
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "NK1", new[] { ("VAI", 100m) }));
        f.Iss.IssueNow(o, f.Place("CHUYEN1"), new[] { SX }, new[] { "AO", "QUAN" }, new List<OrderLine> { new("110/56", 10) }, "PX1");
        var fg = new FinishedGoodsService(f.C, f.Orders, f.Iss);
        fg.Receive(o, f.Place("GIACONG"), new[] { new FgLineInput("AO", "110/60", 4), new FgLineInput("QUAN", "110/60", 4) }, "NTP1", null, "Xưởng gia công làm hộ");
        Assert.Contains("110/60", fg.ActiveSizes(o));
        Assert.Equal(2, fg.DeclareRows(o, new[] { new FgPackRow(FinishedGoodsService.Thung, "1-2", "110/60", 2) }));
        fg.ConfirmPacked(o, FinishedGoodsService.Thung, "1-2");
        fg.Ship(o, "XTP1", fg.Packs(o).Select(p => p.Id));
        Assert.Equal(4m, fg.SizeStock(o).Single(s => s.Size == "110/60").Shipped);
    }

    /// <summary>Hao hụt vượt định mức: cột "Loại BOM" phải ghi khâu của phiếu cấp gốc (Tổ cắt…), không phải "Theo nơi nhận" (phạm vi sổ – vô nghĩa với thủ kho).</summary>
    [Fact]
    public void LossReport_ShowsBomTypeOfOriginalIssue()
    {
        var f = new Fixture(); var d0 = new DateTime(2026, 1, 1);
        f.BomAll(d0, new[] { new BomLineInput("VAI", "*", 1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", d0, new[] { new OrderLine("110/56", 10) });
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "NK1", new[] { ("VAI", 100m) }));
        f.Iss.IssueNow(o, f.Place("CAT"), new[] { IssueScopes.ToCat }, new[] { "AO", "QUAN" }, new List<OrderLine> { new("110/56", 10) }, "PX1");
        var b = f.Iss.CreateSupplementForPlace(o, f.Place("CAT"), "XB1", new[] { ("VAI", 2m) }, SupplementKind.BuHaoHut, "Hỏng hóc");
        f.Stock.Confirm(b);
        var t = new ReportService(f.C, f.Orders, f.Stock).LossReport(new ReportFilter(OrderId: o));
        var row = t.Rows.Single();
        Assert.Equal("Tổ cắt", t.Val(row, "Loại BOM"));
        Assert.Equal((20m, 2m), ((decimal)row[6]!, (decimal)row[7]!));
    }

    /// <summary>
    /// Quyết toán theo tổ: hao hụt thực tế âm (thành phẩm nộp nhiều hơn NPL nhận theo định mức) không phải "hao hụt" – ghi riêng dòng
    /// "Dùng ít hơn định mức" để thủ kho kiểm tra định mức / số nhận, không lẫn vào dòng hao hụt báo khách.
    /// </summary>
    [Fact]
    public void Settlement_NegativeActualLoss_ListedSeparately()
    {
        var (f, o) = OneOrder();
        var c1 = f.Place("CHUYEN1");
        f.Iss.IssueNowCells(o, c1, new[] { SX }, new[] { new IssueCell("AO", "110/56", 10), new IssueCell("QUAN", "110/56", 10) }, null, "PX1");   // 20 m
        var fg = new FinishedGoodsService(f.C, f.Orders, f.Iss);
        fg.Receive(o, c1, new[] { new FgLineInput("AO", "110/56", 12), new FgLineInput("QUAN", "110/56", 10) }, "NTP1", null, "Tổ tiết kiệm vải");   // định mức 22 m
        var rep = new ReportService(f.C, f.Orders, f.Stock).SettlementReport(o);
        Assert.Equal(-2m, rep.Val(rep.Rows.Single(), "Hao hụt thực tế"));
        Assert.DoesNotContain(rep.Filters, x => x.StartsWith("Hao hụt thực tế"));
        Assert.Contains(rep.Filters, x => x.StartsWith("Dùng ít hơn định mức") && x.Contains("VAI 2 m"));
    }

    /// <summary>
    /// Việc cần làm › Hạn giao: đơn sắp đến hạn còn thiếu 1 / 2.000 chiếc (99,95%) – trước làm tròn thành "100%" nên không nhắc
    /// (trái mục 70: còn thiếu thì không bao giờ hiện 100%).
    /// </summary>
    [Fact]
    public void DueSoon_AlmostFullyIssued_StillWarned_NotShown100()
    {
        var f = new Fixture(); var d0 = new DateTime(2026, 1, 1);
        foreach (var v in new[] { f.VAo, f.VQuan }) f.Bom.AddVersion(f.Bom.CreateBom(v, BomType.SanXuat), d0, new[] { new BomLineInput("VAI", "*", 0.1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", d0, new[] { new OrderLine("110/56", 1000) }, DateTime.Today.AddDays(2));
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "NK1", new[] { ("VAI", 1000m) }));
        f.Iss.IssueNowCells(o, f.Place("CHUYEN1"), new[] { SX }, new[] { new IssueCell("AO", "110/56", 999), new IssueCell("QUAN", "110/56", 1000) }, null, "PX1");
        var due = new WorkflowService(f.C, f.Orders, f.Stock, f.Iss).Todos().SingleOrDefault(t => t.Group == WorkflowService.DueGroup && t.OrderId == o);
        Assert.NotNull(due);
        Assert.DoesNotContain("100%", due!.Title + due.Detail);
        Assert.Contains("Sản xuất: 99,9%", due.Detail);
    }

    /// <summary>"cắt được …%" ở Kiểm tra đáp ứng / Việc cần làm: thiếu 1 / 2.000 bộ không được hiện 100% (làm tròn xuống như mục 70).</summary>
    [Fact]
    public void StagePct_ShortByOneSet_NotShown100()
    {
        var m = new MaxSetsSummary(true, 2000, 1999, 0.9995m, new[] { "VAI" }, new List<StageMax> { new(IssueScopes.ToCat, 1999, 1999, new[] { "VAI" }) });
        Assert.Equal(99.9m, OrderStages.Pct(IssueScopes.ToCat, m));
        Assert.DoesNotContain("100", OrderStages.PctText(IssueScopes.ToCat, m));
    }

    /// <summary>Số bộ tối đa: dòng tóm tắt viết số theo kiểu Việt Nam như mọi màn khác (66,7% · 1.200 bộ), không "66.7%" / "1,200".</summary>
    [Fact]
    public void MaxSets_Summary_UsesVietnameseNumberFormat()
    {
        var f = new Fixture(); var d0 = new DateTime(2026, 1, 1);
        foreach (var v in new[] { f.VAo, f.VQuan }) f.Bom.AddVersion(f.Bom.CreateBom(v, BomType.SanXuat), d0, new[] { new BomLineInput("VAI", "*", 1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", d0, new[] { new OrderLine("110/56", 1500) });
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "NK1", new[] { ("VAI", 2000m) }));   // 2000 / 3000 m → 1.000 bộ (66,6%)
        var t = new ReportService(f.C, f.Orders, f.Stock).MaxSets(o).ByOrderMix;
        var line = t.Filters.Single(x => x.StartsWith("Theo cơ cấu size của đơn"));
        Assert.Contains("1.000 / 1.500 bộ", line);
        Assert.Contains("(66,6%)", line);
    }
}
