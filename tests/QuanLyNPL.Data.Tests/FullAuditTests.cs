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
}
