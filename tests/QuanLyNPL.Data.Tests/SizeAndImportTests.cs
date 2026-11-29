using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Lưới size ma trận Vóc × Chiều cao và nhập danh mục NPL từ Excel.</summary>
public class SizeAndImportTests
{
    [Fact]
    public void Axis_RangeAndList()
    {
        Assert.Equal(new[] { "100", "110", "120", "130" }, SizeRules.ParseAxis("100; 110-130/10", "Vóc"));
        Assert.Equal(new[] { "56", "60", "64" }, SizeRules.ParseAxis("56-64/4", "Chiều cao"));
        Assert.Throws<BusinessException>(() => SizeRules.ParseAxis("130-110/10", "Vóc"));
        Assert.Throws<BusinessException>(() => SizeRules.ParseAxis("110;110", "Vóc"));
        Assert.Throws<BusinessException>(() => SizeRules.ParseAxis("", "Vóc"));
    }

    [Fact]
    public void Matrix_SelectedCells_FollowCodeRule_AndSaveAsGrid()
    {
        var f = new Fixture();
        var vocs = SizeRules.ParseAxis("110-130/10", "Vóc"); var caos = SizeRules.ParseAxis("56;60;64", "Chiều cao");
        var valid = new HashSet<string> { "110/56", "110/60", "120/60", "120/64", "130/64" };
        var items = SizeRules.Matrix(vocs, caos, (v, h) => valid.Contains(SizeRules.Code(v, h)));
        Assert.Equal(new[] { "110/56", "110/60", "120/60", "120/64", "130/64" }, items.Select(i => i.Code));
        var g = f.Cat.AddGrid("G_MT", "Ma trận", items.Select(i => (i.Code, i.Voc, i.Cao)));
        Assert.All(f.Cat.GridItems(g), i => Assert.True(i.IsMatrix));
        // quy tắc: không trộn, mã đúng Vóc/Cao, không trùng
        Assert.Throws<BusinessException>(() => f.Cat.AddGrid("G_X", "x", new[] { ("110/56", (string?)"110", (string?)"56"), ("S", null, null) }));
        Assert.Throws<BusinessException>(() => f.Cat.AddGrid("G_Y", "y", new[] { ("110-56", (string?)"110", (string?)"56") }));
        Assert.Throws<BusinessException>(() => f.Cat.AddGrid("G_Z", "z", new[] { ("S", (string?)null, (string?)null), ("s", null, null) }));
        Assert.Throws<BusinessException>(() => f.Cat.AddGrid("G_W", "w", new[] { ("110/56", (string?)null, (string?)null) }));   // có / thì phải có trục
    }

    [Fact]
    public void ProductSizeItems_ExposeAxesForOrderMatrix()
    {
        var f = new Fixture();
        var items = f.Cat.ProductSizeItems(f.Prod);
        Assert.Equal(new[] { ("110/56", "110", "56"), ("110/60", "110", "60"), ("120/60", "120", "60") }, items.Select(i => (i.Code, i.Voc!, i.Cao!)));
    }

    static List<MaterialExcelLine> RoundTrip(Action<ClosedXML.Excel.IXLWorksheet> fill)
    {
        using var ms = new MemoryStream();
        MaterialExcel.WriteTemplate(Array.Empty<MaterialRow>(), ms);
        ms.Position = 0;
        using var outMs = new MemoryStream();
        using (var wb = new ClosedXML.Excel.XLWorkbook(ms))
        {
            var ws = wb.Worksheet(1);
            ws.Row(2).Delete();               // dòng ví dụ
            fill(ws); wb.SaveAs(outMs);
        }
        outMs.Position = 0;
        return MaterialExcel.Read(outMs);
    }

    [Fact]
    public void ImportMaterials_AddsAndUpdates_WithConversion()
    {
        var f = new Fixture();
        var rows = RoundTrip(ws =>
        {
            ws.Cell(2, 1).Value = "VAI"; ws.Cell(2, 2).Value = "Vải chính kaki"; ws.Cell(2, 3).Value = "m"; ws.Cell(2, 5).Value = "kg"; ws.Cell(2, 6).Value = "3,2";
            ws.Cell(3, 1).Value = "NUT"; ws.Cell(3, 2).Value = "Nút 4 lỗ"; ws.Cell(3, 3).Value = "cái"; ws.Cell(3, 4).Value = "18L đen";
        });
        Assert.Equal(new MaterialExcelLine(3, "NUT", "Nút 4 lỗ", "cái", "18L đen", null, null), rows[1]);
        var (added, updated) = f.Cat.ImportMaterials(f.Cust, rows);
        Assert.Equal((1, 1), (added, updated));
        var m = new Queries(f.C).Materials().ToDictionary(x => x.Code);
        Assert.Equal(("Vải chính kaki", "kg", 3.2m), (m["VAI"].Name, m["VAI"].AltUnit, m["VAI"].AltFactor!.Value));
        Assert.Equal(f.Cust, m["NUT"].CustomerId);
    }

    [Fact]
    public void ImportMaterials_AllOrNothing_ReportsEveryRow()
    {
        var f = new Fixture();
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("CHI", 5m) }));
        var kh2 = f.Cat.AddCustomer("KH2", "K2");
        f.Cat.AddMaterial("K2-VAI", "Vải KH2", "m", kh2);
        var rows = new List<MaterialExcelLine>
        {
            new(2, "MOI", "Mã mới hợp lệ", "cái", null, null, null),
            new(3, "CHI", "Chỉ", "kg", null, null, null),            // đã giao dịch, đổi ĐVT
            new(4, "K2-VAI", "x", "m", null, null, null),            // thuộc khách hàng khác
            new(5, "MOI", "Trùng trong file", "cái", null, null, null),
            new(6, "TUI", "", "cái", null, null, null),              // thiếu tên
            new(7, "VAI2", "Vải", "m", null, "kg", null),            // thiếu hệ số
        };
        var ex = Assert.Throws<BusinessException>(() => f.Cat.ImportMaterials(f.Cust, rows));
        foreach (var s in new[] { "Mã MOI lặp", "Dòng 3 (CHI)", "Dòng 4 (K2-VAI)", "Dòng 6 (TUI)", "Dòng 7 (VAI2)" }) Assert.Contains(s, ex.Message);
        Assert.DoesNotContain(new Queries(f.C).Materials(), x => x.Code == "MOI");                // không ghi dòng nào
    }
}

public class BomScopeDataTests
{
    [Fact]
    public void AddVersion_AcceptsVocAndCao_RejectsUnknownAxis_AndGaps()
    {
        var f = new Fixture();   // lưới 110/56, 110/60, 120/60
        var b = f.Bom.CreateBom(f.VAo, BomType.ToCat);
        var v = f.Bom.AddVersion(b, new DateTime(2026, 1, 1), new[] { new BomLineInput("VAI", "V:110", 1.1m), new BomLineInput("VAI", "V:120", 1.2m), new BomLineInput("CHI", "C:56", 0.1m), new BomLineInput("CHI", "C:60", 0.2m) });
        var res = f.Bom.Resolve(v).ToDictionary(x => (x.Material, x.Size));
        Assert.Equal((1.1m, "V:110"), (res[("VAI", "110/60")].Usage!.Value, res[("VAI", "110/60")].Scope));
        Assert.Equal(0.2m, res[("CHI", "120/60")].Usage);
        Assert.Contains("không thuộc lưới", Assert.Throws<BusinessException>(() => f.Bom.AddVersion(b, DateTime.Now, new[] { new BomLineInput("VAI", "V:999", 1m) })).Message);
        // Không bắt buộc phủ mọi size của lưới khi lưu BOM
        var partial = f.Bom.AddVersion(b, DateTime.Now, new[] { new BomLineInput("VAI", "V:110", 1m) });
        Assert.Null(f.Bom.Resolve(partial).Single(r => r.Size == "120/60").Usage);
        f.Bom.AddVersion(f.Bom.CreateBom(f.VQuan, BomType.ToCat), new DateTime(2026, 1, 1), new[] { new BomLineInput("VAI", "*", 1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH", new DateTime(2026, 2, 1), new[] { new OrderLine("110/56", 10), new OrderLine("120/60", 10) });
        var d = f.Orders.CalculateDemand(o);
        Assert.Equal(10 * 1.1m + 10 * 1.2m + 20 * 1m, d.TotalByMaterial["VAI"]);
    }
}

public class PartialBomTests
{
    [Fact]
    public void MissingSize_OnlyMattersForSizesUsed_PerMaterial()
    {
        var f = new Fixture();   // lưới 110/56, 110/60, 120/60
        var d = new DateTime(2026, 1, 1);
        foreach (var v in new[] { f.VAo, f.VQuan })
            f.Bom.AddVersion(f.Bom.CreateBom(v, BomType.ToCat), d, new[] { new BomLineInput("VAI", "V:110", 1m), new BomLineInput("CHI", "*", 0.1m) });   // VAI chưa khai vóc 120
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 100m), ("CHI", 100m) }));
        // Đơn chỉ có size vóc 110 → đủ dữ liệu, cấp phát bình thường
        var o1 = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 2, 1), new[] { new OrderLine("110/56", 5) });
        Assert.True(f.Orders.CalculateDemand(o1).IsComplete);
        Assert.Equal(FulfillStatus.Enough, f.Stock.CheckOrder(o1, f.Orders).Status);
        // Đơn có size 120/60 → chỉ dòng VAI chưa đủ dữ liệu; CHI vẫn tính và kết luận
        var o2 = f.Orders.CreateOrder(f.Prod, "DH2", new DateTime(2026, 2, 1), new[] { new OrderLine("110/56", 5), new OrderLine("120/60", 5) });
        var chk = f.Stock.CheckOrder(o2, f.Orders);
        Assert.True(chk.Lines.Single(l => l.MaterialCode == "VAI").Incomplete);
        Assert.False(chk.Lines.Single(l => l.MaterialCode == "CHI").Incomplete);
        Assert.Equal(2m, chk.Lines.Single(l => l.MaterialCode == "CHI").Demand);
        var rep = new ReportService(f.C, f.Orders, f.Stock).OrderAvailability(o2);
        Assert.Equal("CHƯA ĐỦ DỮ LIỆU", rep.Rows.Single(r => (string)r[0]! == "VAI")[8]);
        Assert.Equal("ĐỦ", rep.Rows.Single(r => (string)r[0]! == "CHI")[8]);
        // Cấp phát: chỉ xét size trên phiếu – cấp size 110/56 được, cấp size 120/60 bị chặn và nêu đúng NPL
        f.Issue(o2, "X1", "CAT", new[] { IssueScopes.ToCat }, null, ("110/56", 5));
        var ex = Assert.Throws<BusinessException>(() => f.Issue(o2, "X2", "CAT2", new[] { IssueScopes.ToCat }, null, ("120/60", 5)));
        Assert.Contains("NPL VAI chưa có định mức cho size 120/60", ex.Message);
        Assert.DoesNotContain("CHI", ex.Message);
        // Việc cần làm nêu đơn có NPL chưa đủ định mức
        Assert.Contains(new WorkflowService(f.C, f.Orders, f.Stock, f.Iss).Todos(), t => t.OrderId == o2 && t.Title.Contains("NPL chưa đủ định mức"));
    }
}
