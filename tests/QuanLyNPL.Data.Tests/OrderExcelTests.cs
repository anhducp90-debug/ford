using ClosedXML.Excel;
using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Nhập đơn hàng loạt từ Excel theo lưới size: file mẫu mỗi mã hàng một sheet, số bộ + số chiếc theo chủng loại, kiểm tra trước khi ghi.</summary>
public class OrderExcelTests
{
    static MemoryStream Template(Fixture f, params long[] prods) { var ms = new MemoryStream(); OrderExcel.WriteTemplate(f.C, ms, prods); ms.Position = 0; return ms; }
    /// <summary>File mẫu kiểu cũ (trước mục 75): size dàn ngang đủ lưới, dòng "Chủng loại" cho số chiếc riêng – khách còn file này thì vẫn đọc được.</summary>
    static MemoryStream OldFormat(Fixture f, params long[] prods)
    {
        var q = new Queries(f.C); using var wb = new XLWorkbook();
        foreach (var pid in prods)
        {
            var p = q.Products().First(x => x.Id == pid);
            var ws = wb.AddWorksheet(p.Code); ws.Cell(1, 1).Value = "Mã hàng"; ws.Cell(1, 2).Value = p.Code;
            var heads = new[] { "Số đơn", "Ngày đặt", "Ngày giao", "Chủng loại" }.Concat(f.Cat.ProductSizeItems(pid).Select(i => i.Code)).ToList();
            for (var i = 0; i < heads.Count; i++) ws.Cell(3, i + 1).Value = heads[i];
        }
        wb.AddWorksheet("Hướng dẫn");
        return Save(wb);
    }
    static MemoryStream Save(XLWorkbook wb) { var ms = new MemoryStream(); wb.SaveAs(ms); ms.Position = 0; return ms; }

    [Fact]
    public void OldHorizontalFile_StillImports_ManyOrders_SetsAndPieces()
    {
        var f = new Fixture();
        using var wb = new XLWorkbook(OldFormat(f, f.Prod));
        var ws = wb.Worksheet("MH1");
        ws.Cell(4, 1).Value = "DH-0501"; ws.Cell(4, 2).Value = new DateTime(2026, 12, 20); ws.Cell(4, 3).Value = "15/01/2027"; ws.Cell(4, 5).Value = 100; ws.Cell(4, 6).Value = 80;
        ws.Cell(5, 1).Value = "DH-0501"; ws.Cell(5, 4).Value = "ao"; ws.Cell(5, 5).Value = 120; ws.Cell(5, 6).Value = 80;   // áo đặt riêng size đầu
        ws.Cell(6, 1).Value = "DH-0502"; ws.Cell(6, 7).Value = 30;
        var imp = OrderExcel.Read(f.C, Save(wb));
        Assert.True(imp.Ok, string.Join("\n", imp.Errors));
        Assert.Equal(new[] { "DH-0501", "DH-0502" }, imp.Orders.Select(o => o.No));
        var d1 = imp.Orders[0];
        Assert.Equal((new DateTime(2026, 12, 20), (DateTime?)new DateTime(2027, 1, 15), 180m, true), (d1.OrderDate, d1.DueDate, d1.TotalSets, d1.CustomPieces));
        Assert.Null(d1.Lines.Single(l => l.DefaultSize == "110/60").Pieces);                                  // áo 80 = 80 bộ × 1: không lưu riêng
        Assert.Equal(DateTime.Today, imp.Orders[1].OrderDate);
        var ids = OrderExcel.Create(f.C, f.Orders, imp);
        Assert.Equal(2, ids.Count);
        var l1 = f.Orders.LoadLines(ids[0]);
        Assert.Equal((100m, 120m, 100m), (l1[0].Sets, l1[0].PiecesOf("AO", 1), l1[0].PiecesOf("QUAN", 1)));
        Assert.Equal(1L, Db.Scalar(f.C, "SELECT COUNT(*) FROM audit_log WHERE action='Nhập đơn từ Excel'"));
        Assert.Contains("đã có", OrderExcel.Read(f.C, Save(wb)).Errors[0]);                                   // nhập lại: số đơn đã có
    }

    [Fact]
    public void OldHorizontalFile_Errors_Collected_NothingCreated()
    {
        var f = new Fixture();
        using var wb = new XLWorkbook(OldFormat(f, f.Prod));
        var ws = wb.Worksheet("MH1");
        ws.Cell(3, 8).Value = "130/64";                                   // size không có trong lưới
        ws.Cell(4, 1).Value = "DH-1"; ws.Cell(4, 5).Value = 1.5;          // không nguyên
        ws.Cell(5, 5).Value = 3;                                          // thiếu số đơn
        ws.Cell(6, 1).Value = "DH-2"; ws.Cell(6, 4).Value = "XX"; ws.Cell(6, 5).Value = 2;   // chủng loại lạ
        ws.Cell(7, 1).Value = "DH-3"; ws.Cell(7, 2).Value = "32/13/2026"; ws.Cell(7, 5).Value = 1;
        ws.Cell(8, 1).Value = "DH-4"; ws.Cell(8, 5).Value = 1; ws.Cell(9, 1).Value = "DH-4"; ws.Cell(9, 6).Value = 1;   // hai dòng số bộ
        var imp = OrderExcel.Read(f.C, Save(wb));
        Assert.False(imp.Ok);
        foreach (var m in new[] { "\"130/64\": size không có trong lưới", "dòng 4, size 110/56", "dòng 5: thiếu Số đơn", "chủng loại \"XX\"", "Ngày đặt \"32/13/2026\"", "đơn DH-4 có hai dòng số bộ" })
            Assert.Contains(imp.Errors, e => e.Contains(m));
        Assert.Throws<BusinessException>(() => OrderExcel.Create(f.C, f.Orders, imp));
        Assert.Empty(new Queries(f.C).Orders());
    }

    [Fact]
    public void ManyProducts_OneSheetEach_DuplicateAcrossSheets()
    {
        var f = new Fixture();
        var g2 = f.Cat.AddGrid("G_SM", "S M", new[] { ("S", (string?)null, (string?)null), ("M", null, null) });
        var p2 = f.Cat.AddProduct(f.Cust, "MH2", "Áo thun", g2); f.Cat.AddVariant(p2, "TS", "Áo thun", "Áo", 1);
        using (var tpl = new XLWorkbook(Template(f, f.Prod, p2))) Assert.Equal(new[] { "MH1", "MH2", "Hướng dẫn" }, tpl.Worksheets.Select(w => w.Name));
        using var wb = new XLWorkbook(OldFormat(f, f.Prod, p2));
        wb.Worksheet("MH1").Cell(4, 1).Value = "A1"; wb.Worksheet("MH1").Cell(4, 5).Value = 5;
        wb.Worksheet("MH2").Cell(4, 1).Value = "A2"; wb.Worksheet("MH2").Cell(4, 6).Value = 7;
        var imp = OrderExcel.Read(f.C, Save(wb));
        Assert.True(imp.Ok, string.Join("\n", imp.Errors));
        Assert.Equal(("MH2", "M", 7m), (imp.Orders[1].ProductCode, imp.Orders[1].Lines.Single().DefaultSize, imp.Orders[1].Lines.Single().Sets));
        wb.Worksheet("MH2").Cell(4, 1).Value = "A1";
        Assert.Contains(OrderExcel.Read(f.C, Save(wb)).Errors, e => e.Contains("trùng với sheet \"MH1\""));
    }

    // ---------------- File mẫu dạng dọc (mục 75): mỗi size một dòng, chỉ size có trong đơn ----------------

    [Fact]
    public void Template_Vertical_OneRowPerSize_SizeDropdown_VariantColumns()
    {
        var f = new Fixture();
        using var wb = new XLWorkbook(Template(f, f.Prod));
        var ws = wb.Worksheet("MH1");
        Assert.Equal("MH1", ws.Cell(1, 2).GetString());
        Assert.Equal(new[] { "Số đơn", "Ngày đặt", "Ngày giao", "Size", "Số bộ", "AO (chiếc)", "QUAN (chiếc)" }, Enumerable.Range(1, 7).Select(i => ws.Cell(3, i).GetString()));
        Assert.True(ws.Cell(3, 8).IsEmpty());                                                           // không dàn size ngang
        var dv = ws.DataValidations.Single(v => v.Ranges.Any(r => r.Contains(ws.Cell(4, 4))));
        Assert.Equal(XLAllowedValues.List, dv.AllowedValues);                                           // ô Size: chọn từ danh sách size của lưới
        var list = wb.Range(dv.Value.TrimStart('='));
        Assert.Equal(new[] { "110/56", "110/60", "120/60" }, list.Cells().Select(c => c.GetString()));
    }

    [Fact]
    public void Vertical_Import_OnlySizesInOrder_SetsAndPieces()
    {
        var f = new Fixture();
        using var wb = new XLWorkbook(Template(f, f.Prod));
        var ws = wb.Worksheet("MH1");
        void Row(int r, string no, string size, object? sets, object? ao = null, object? date = null, object? due = null)
        {
            ws.Cell(r, 1).Value = no; ws.Cell(r, 4).Value = size;
            if (sets is not null) ws.Cell(r, 5).Value = XLCellValue.FromObject(sets);
            if (ao is not null) ws.Cell(r, 6).Value = XLCellValue.FromObject(ao);
            if (date is not null) ws.Cell(r, 2).Value = XLCellValue.FromObject(date);
            if (due is not null) ws.Cell(r, 3).Value = XLCellValue.FromObject(due);
        }
        Row(4, "DH-0501", "110/56", 100, 120, new DateTime(2026, 12, 20), "15/01/2027");   // áo đặt riêng 120 chiếc ở size này
        Row(5, "DH-0501", "110/60", 80, 80);                                                // áo 80 = 80 bộ × 1: không lưu riêng
        Row(6, "DH-0502", "120/60", 30);
        var imp = OrderExcel.Read(f.C, Save(wb));
        Assert.True(imp.Ok, string.Join("\n", imp.Errors));
        Assert.Equal(new[] { "DH-0501", "DH-0502" }, imp.Orders.Select(o => o.No));
        var d1 = imp.Orders[0];
        Assert.Equal((new DateTime(2026, 12, 20), (DateTime?)new DateTime(2027, 1, 15), 180m, true), (d1.OrderDate, d1.DueDate, d1.TotalSets, d1.CustomPieces));
        Assert.Equal(new[] { "110/56", "110/60" }, d1.Lines.Select(l => l.DefaultSize));                  // chỉ size có trong đơn
        Assert.Null(d1.Lines.Single(l => l.DefaultSize == "110/60").Pieces);
        Assert.Equal(("120/60", 30m), (imp.Orders[1].Lines.Single().DefaultSize, imp.Orders[1].Lines.Single().Sets));
        Assert.Equal(DateTime.Today, imp.Orders[1].OrderDate);
        var ids = OrderExcel.Create(f.C, f.Orders, imp);
        var l1 = f.Orders.LoadLines(ids[0]);
        Assert.Equal((100m, 120m, 100m), (l1[0].Sets, l1[0].PiecesOf("AO", 1), l1[0].PiecesOf("QUAN", 1)));
    }

    [Fact]
    public void Vertical_Errors_Collected_NothingCreated()
    {
        var f = new Fixture();
        using var wb = new XLWorkbook(Template(f, f.Prod));
        var ws = wb.Worksheet("MH1");
        ws.Cell(4, 1).Value = "DH-1"; ws.Cell(4, 4).Value = "130/64"; ws.Cell(4, 5).Value = 5;          // size không có trong lưới
        ws.Cell(5, 1).Value = "DH-2"; ws.Cell(5, 4).Value = "110/56"; ws.Cell(5, 5).Value = 1.5;         // không nguyên
        ws.Cell(6, 1).Value = "DH-3"; ws.Cell(6, 5).Value = 4;                                           // thiếu size
        ws.Cell(7, 1).Value = "DH-4"; ws.Cell(7, 4).Value = "110/56"; ws.Cell(7, 5).Value = 1;
        ws.Cell(8, 1).Value = "DH-4"; ws.Cell(8, 4).Value = "110/56"; ws.Cell(8, 5).Value = 2;           // trùng size trong đơn
        ws.Cell(9, 4).Value = "110/60"; ws.Cell(9, 5).Value = 3;                                         // thiếu số đơn
        ws.Cell(3, 8).Value = "XX (chiếc)";                                                              // cột chủng loại lạ
        var imp = OrderExcel.Read(f.C, Save(wb));
        Assert.False(imp.Ok);
        foreach (var m in new[] { "dòng 4: size \"130/64\" không có trong lưới", "dòng 5, Số bộ", "dòng 6: thiếu Size", "dòng 8: đơn DH-4 có hai dòng size 110/56", "dòng 9: thiếu Số đơn", "\"XX (chiếc)\"" })
            Assert.Contains(imp.Errors, e => e.Contains(m));
        Assert.Throws<BusinessException>(() => OrderExcel.Create(f.C, f.Orders, imp));
        Assert.Empty(new Queries(f.C).Orders());
    }
}
