using ClosedXML.Excel;
using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Báo cáo kho thành phẩm xuất theo mẫu đầy đủ: thông tin đơn vị, bộ phận, ngày lập, kỳ / phạm vi, STT, dòng Cộng, chữ ký.</summary>
public class FgReportFormTests
{
    [Fact]
    public void FgReports_ExportAsCompleteForm_ExcelAndPdf()
    {
        var f = new Fixture();
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 12, 1), new[] { new OrderLine("110/56", 60), new OrderLine("110/60", 40) }, DateTime.Today.AddDays(20));
        var fg = new FinishedGoodsService(f.C, f.Orders, f.Iss) { Standalone = true };
        fg.Receive(o, f.Place("CH1"), new[] { new FgLineInput("AO", "110/56", 60), new FgLineInput("QUAN", "110/56", 60) }, "N1");
        var rep = new FgReportService(f.C, fg);
        var org = new ReportOrg("Công ty May Mẫu", "12 Đường A, Quận B", "0909 000 000");
        var tables = new[] { rep.Movements(), rep.Summary(), rep.Deliveries(), fg.StockByVariant(o), fg.StockSynced(), fg.StockPacked(), fg.PackList(o) };
        Assert.All(tables, t => Assert.Equal(FinishedGoodsService.ReportDept, t.Dept));
        Assert.Contains(fg.StockByVariant(o).Filters, x => x.StartsWith("Đơn hàng: DH1"));

        var mv = rep.Movements();
        using var ms = new MemoryStream();
        ReportExporter.ToExcel(mv, ms, org);
        using var wb = new XLWorkbook(new MemoryStream(ms.ToArray()));
        var ws = wb.Worksheets.First();
        var all = ws.CellsUsed().Select(c => c.GetString()).ToList();
        Assert.Contains("CÔNG TY MAY MẪU", all);
        Assert.Contains("Địa chỉ: 12 Đường A, Quận B", all);
        Assert.Contains("Bộ phận: Kho thành phẩm", all);
        Assert.Contains(all, x => x.StartsWith("Ngày lập: "));
        Assert.Contains(mv.Title.ToUpperInvariant(), all);
        Assert.Contains("STT", all);
        Assert.Contains("Cộng", all);
        Assert.Contains("Thủ kho thành phẩm", all);
        Assert.Contains("(Ký, ghi rõ họ tên)", all);
        var sumCell = ws.CellsUsed().First(c => c.HasFormula);
        Assert.Equal(120m, (decimal)sumCell.Value.GetNumber());                                  // Cộng nhập (chiếc) = 60 áo + 60 quần

        using var pdf = new MemoryStream();
        ReportExporter.ToPdf(mv, pdf, org);
        Assert.True(pdf.Length > 1000);
        if (Environment.GetEnvironmentVariable("QLNPL_SAMPLE_DIR") is { Length: > 0 } dir) { File.WriteAllBytes(Path.Combine(dir, "mau_bc_tp.pdf"), pdf.ToArray()); File.WriteAllBytes(Path.Combine(dir, "mau_bc_tp.xlsx"), ms.ToArray()); }   // xem mẫu bằng mắt
        // Báo cáo khác (không có bộ phận) vẫn xuất như cũ
        using var plain = new MemoryStream();
        ReportExporter.ToExcel(new ReportTable("X", Array.Empty<string>(), new[] { "A" }, new List<object?[]> { new object?[] { 1m } }), plain);
        Assert.True(plain.Length > 0);
    }
}
