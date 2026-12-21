using ClosedXML.Excel;
using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Cải tiến cho thủ kho: số lần in phiếu, người vận hành trên chữ ký, số hóa đơn KH, checklist đóng gói, phiếu kiểm kê, báo cáo ngày.</summary>
public class StorekeeperTests
{
    [Fact]
    public void PrintCount_IncrementsPerDoc_AndReprintIsLogged()
    {
        using var f = new Fixture();
        var d = f.Stock.CreateDraft("IN", "NK1", new[] { ("VAI", 5m) });
        f.Stock.SetInvoice(d, "HĐ-KH 0099");
        f.Stock.Confirm(d);
        Assert.Equal("HĐ-KH 0099", new Queries(f.C).Docs("IN").Single().InvoiceNo);
        new CompanyInfo(f.C).Operator = "Nguyễn Thị Kho";
        using (var a = new MemoryStream()) VoucherPdf.Generate(f.C, d, a);
        using (var b = new MemoryStream()) VoucherPdf.Generate(f.C, d, b);
        Assert.Equal(2, PrintLog.Count(f.C, "NPL", d));
        Assert.Equal(0, PrintLog.Count(f.C, "TP", d));                                                 // đếm riêng theo loại phiếu
        Assert.Equal(1L, Db.Scalar(f.C, "SELECT COUNT(*) FROM audit_log WHERE action='In lại phiếu'"));
        // người vận hành in dưới chữ ký "Người lập" ở báo cáo Excel
        var t = new ReportTable("T", Array.Empty<string>(), new[] { "Mã" }, new List<object?[]> { new object?[] { "X" } }) { Signers = Signatures.Report };
        using var xl = new MemoryStream();
        ReportExporter.ToExcel(t, xl, new ReportOrg("Cty", "", "", "Nguyễn Thị Kho"));
        Assert.Contains(new XLWorkbook(new MemoryStream(xl.ToArray())).Worksheets.First().CellsUsed(), c => c.GetString() == "Nguyễn Thị Kho");
    }

    [Fact]
    public void PackChecklist_PerPack_WithPiecesPerVariant()
    {
        using var f = new Fixture();
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 12, 1), new[] { new OrderLine("110/56", 20) }, DateTime.Today.AddDays(5));
        var fg = new FinishedGoodsService(f.C, f.Orders, f.Iss) { Standalone = true };
        fg.Receive(o, f.Place("CH1"), new[] { new FgLineInput("AO", "110/56", 20), new FgLineInput("QUAN", "110/56", 20) }, "N1");
        fg.DeclareRows(o, new[] { new FgPackRow(FinishedGoodsService.Thung, "1-3", "110/56", 5) });
        fg.ConfirmPacked(o, FinishedGoodsService.Thung, "1");
        var pending = fg.PackChecklist(o);
        Assert.Equal(new[] { "2", "3" }, pending.Rows.Select(r => (string)pending.Val(r, "Số thùng / kiện")!));   // chỉ thùng chưa đóng
        Assert.Equal("AO 5 · QUAN 5", pending.Val(pending.Rows[0], "Chủng loại × số chiếc"));
        Assert.Equal(("Đơn hàng", "DH1"), pending.Info![2]);
        Assert.Equal(o, pending.OrderId);
        Assert.Equal(3, fg.PackChecklist(o, onlyPending: false).Rows.Count);
    }

    [Fact]
    public void CountSheet_BlindOrWithBook_AndDailyReport()
    {
        using var f = new Fixture();
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "NK1", new[] { ("VAI", 7m) }));
        f.Stock.CreateDraft("IN", "NK2", new[] { ("CHI", 1m) });                                       // nháp còn treo
        var rep = new ReportService(f.C, f.Orders, f.Stock);
        var blind = rep.CountSheet(f.Cust, withBook: false);
        Assert.DoesNotContain("Tồn sổ", blind.Headers);
        Assert.Contains("Số đếm thực tế", blind.Headers);
        var book = rep.CountSheet(f.Cust, withBook: true);
        Assert.Equal(7m, book.Val(book.Rows.Single(r => (string)r[0]! == "VAI"), "Tồn sổ"));
        Assert.Null(book.Val(book.Rows[0], "Số đếm thực tế"));
        var day = rep.Daily(DateTime.Today);
        Assert.Contains(day.Rows, r => (string)day.Val(r, "Số phiếu")! == "NK1" && (string)day.Val(r, "Trạng thái")! == "Đã xác nhận");
        Assert.Contains(day.Rows, r => (string)day.Val(r, "Số phiếu")! == "NK2" && ((string)day.Val(r, "Trạng thái")!).StartsWith("Nháp"));
        Assert.Contains("1 phiếu NPL nháp còn treo", day.Filters[0]);
        Assert.DoesNotContain(rep.Daily(DateTime.Today.AddDays(-1)).Rows, r => (string)r[3]! == "NK1");
    }
}
