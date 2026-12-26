using ClosedXML.Excel;
using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Báo cáo kho thành phẩm xuất theo mẫu đầy đủ: thông tin đơn vị, bộ phận, ngày lập, kỳ / phạm vi, STT, dòng Cộng, chữ ký.</summary>
public class FgReportFormTests
{
    [Fact]
    public void NplForm_NoMixedUnitTotals_SkipsSummaryRows()
    {
        var mixed = new ReportTable("Tồn", Array.Empty<string>(), new[] { "Mã NPL", "ĐVT", "Tồn thực tế" },
            new List<object?[]> { new object?[] { "VAI", "m", 10m }, new object?[] { "NUT", "cái", 5m } }) { Dept = "Kho NPL" };
        Assert.True(ReportExporter.MixedUnits(mixed));
        Assert.All(ReportExporter.Summable(mixed), Assert.False);                                  // không cộng m với cái
        using (var ms = new MemoryStream())
        {
            ReportExporter.ToExcel(mixed, ms, new ReportOrg("A", "", ""));
            var cells = new XLWorkbook(new MemoryStream(ms.ToArray())).Worksheets.First().CellsUsed().Select(c => c.GetString()).ToList();
            Assert.DoesNotContain("Cộng", cells);
            Assert.Contains(cells, x => x.StartsWith("Không có dòng Cộng: báo cáo gồm nhiều đơn vị tính"));
        }
        // một ĐVT: cộng, bỏ dòng "Tồn đầu kỳ" / "Cộng phát sinh" có sẵn của báo cáo, không cộng cột tồn lũy kế / tối đa / %
        var card = new ReportTable("Thẻ kho", Array.Empty<string>(), new[] { "Diễn giải", "ĐVT", "Nhập", "Tồn", "Tồn tối đa", "Đạt %" }, new List<object?[]>
        {
            new object?[] { "Tồn đầu kỳ", "m", null, 100m, 500m, 1m }, new object?[] { "Nhập NK1", "m", 20m, 120m, 500m, 2m },
            new object?[] { "Nhập NK2", "m", 30m, 150m, 500m, 3m }, new object?[] { "Cộng phát sinh", "m", 50m, null, null, null },
        }) { Dept = "Kho NPL" };
        Assert.Equal(new[] { false, false, true, false, false, false }, ReportExporter.Summable(card));
        using (var ms = new MemoryStream())
        {
            ReportExporter.ToExcel(card, ms, null);
            var ws = new XLWorkbook(new MemoryStream(ms.ToArray())).Worksheets.First();
            var tot = ws.CellsUsed().First(c => c.GetString() == "Cộng").WorksheetRow();
            Assert.Equal(50m, (decimal)tot.Cell(4).Value.GetNumber());                             // 20 + 30, không tính dòng "Cộng phát sinh"
        }
    }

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
        // mọi báo cáo nhiều đơn có 5 cột thông tin đơn; báo cáo một đơn có khối thông tin đầu báo cáo
        Assert.All(tables.Take(6), t => Assert.Equal(FinishedGoodsService.OrderHeads, t.Headers.SkipWhile(h => h != "Khách hàng").Take(5)));
        var info = fg.StockByVariant(o).Info!;
        Assert.Equal(new[] { "Khách hàng", "Mã hàng", "Đơn hàng", "Ngày đặt", "Hạn giao", "Số bộ đơn" }, info.Select(i => i.Label));
        Assert.Equal(("Đơn hàng", "DH1"), info[2]);
        Assert.Equal(("Ngày đặt", "01/12/2026"), info[3]);
        Assert.Equal(("Hạn giao", DateTime.Today.AddDays(20).ToString("dd/MM/yyyy")), info[4]);
        Assert.Null(rep.Movements().Info);                                                       // mọi đơn: không có khối, thông tin nằm ở cột

        var mv = rep.Movements(orderId: o);
        using var ms = new MemoryStream();
        ReportExporter.ToExcel(mv, ms, org);
        using var wb = new XLWorkbook(new MemoryStream(ms.ToArray()));
        var ws = wb.Worksheets.First();
        var all = ws.CellsUsed().Select(c => c.GetString()).ToList();
        Assert.Contains("CÔNG TY MAY MẪU", all);
        Assert.Contains("Địa chỉ: 12 Đường A, Quận B", all);
        Assert.Contains("Bộ phận: Kho thành phẩm", all);
        Assert.Contains(all, x => x.StartsWith("Khách hàng: ") && x.Contains("–"));
        Assert.Contains("Hạn giao: " + DateTime.Today.AddDays(20).ToString("dd/MM/yyyy"), all);
        Assert.Contains("Ngày đặt", all);                                                        // cột trong bảng
        Assert.Contains(all, x => x.StartsWith("Ngày lập: "));
        Assert.Contains(mv.Title.ToUpperInvariant(), all);
        Assert.Contains("STT", all);
        Assert.Contains("Cộng", all);
        Assert.Equal(new[] { "Người lập", "Thủ kho", "Kế hoạch", "P. TGĐ" }, mv.Signers);
        foreach (var who in Signatures.Report) Assert.Contains(who, all);
        Assert.DoesNotContain("Người nhận", all);                                                  // báo cáo không có bên nhận
        Assert.Equal(new[] { "Thủ kho", "Người nhận" }, Signatures.Issue);   // mục 77 (UX-20): phiếu xuất NPL ký gọn (thay mục 57)
        Assert.Equal("Зам. ген. директора", Signatures.Ru(Signatures.PTgd));
        Assert.Contains("(Ký, ghi rõ họ tên)", all);
        var sumCell = ws.CellsUsed().First(c => c.HasFormula);
        Assert.Equal(120m, (decimal)sumCell.Value.GetNumber());                                  // Cộng nhập (chiếc) = 60 áo + 60 quần

        using var pdf = new MemoryStream();
        ReportExporter.ToPdf(mv, pdf, org);
        Assert.True(pdf.Length > 1000);
        if (Environment.GetEnvironmentVariable("QLNPL_SAMPLE_DIR") is { Length: > 0 } dir) { File.WriteAllBytes(Path.Combine(dir, "mau_bc_tp.pdf"), pdf.ToArray()); File.WriteAllBytes(Path.Combine(dir, "mau_bc_tp.xlsx"), ms.ToArray()); }   // xem mẫu bằng mắt
        // Bảng không gắn bộ phận vẫn xuất theo mẫu (bỏ dòng bộ phận)
        using var plain = new MemoryStream();
        ReportExporter.ToExcel(new ReportTable("X", Array.Empty<string>(), new[] { "A" }, new List<object?[]> { new object?[] { 1m } }), plain);
        Assert.True(plain.Length > 0);
    }
}
