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
        // Vóc dạng khoảng (vòng ngực 80–84): không có /bước thì là một giá trị, không phải dải số
        Assert.Equal(new[] { "80-84", "88-92", "100", "110", "120" }, SizeRules.ParseAxis("80-84; 88-92; 100-120/10", "Vóc"));
        Assert.Equal(new[] { "3XL", "5+" }, SizeRules.ParseAxis("3XL;5+", "Vóc"));
        foreach (var bad in new[] { "80-", "-84", "80*84", "80--/2x" }) Assert.Throws<BusinessException>(() => SizeRules.ParseAxis(bad, "Vóc"));
    }

    [Fact]
    public void RangeLabelVoc_GridAndBomScope()
    {
        var f = new Fixture();
        var items = SizeRules.Matrix(SizeRules.ParseAxis("80-84;88-92", "Vóc"), SizeRules.ParseAxis("146;152", "Chiều cao"), (_, _) => true);
        Assert.Equal("80-84/146", items[0].Code);
        SizeRules.Validate(items);
        var g = f.Cat.AddGrid("VC", "Vóc khoảng", items.Select(i => (i.Code, (string?)i.Voc, (string?)i.Cao)));
        Assert.Equal(4, f.Cat.GridItems(g).Count);
        Assert.Equal(1, BomScope.Rank(BomScope.Voc("80-84"), "80-84/146"));       // định mức theo vóc "80-84"
        Assert.Equal(2, BomScope.Rank(BomScope.Cao("146"), "80-84/146"));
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
        f.Bom.AddVersion(b, DateTime.Now, new[] { new BomLineInput("VAI", "V:110", 1.1m), new BomLineInput("VAI", "V:120", 1.2m) });   // đơn lấy bản mới nhất (mục 84)
        f.Bom.AddVersion(f.Bom.CreateBom(f.VQuan, BomType.ToCat), new DateTime(2026, 1, 1), new[] { new BomLineInput("VAI", "*", 1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH", new DateTime(2026, 2, 1), new[] { new OrderLine("110/56", 10), new OrderLine("120/60", 10) });
        var d = f.Orders.CalculateDemand(o);
        Assert.Equal(10 * 1.1m + 10 * 1.2m + 20 * 1m, d.TotalByMaterial["VAI"]);
    }
}

public class PartialBomTests
{
    [Fact]
    public void BlankSize_IsNotUsed_IssueNotBlocked()
    {
        var f = new Fixture();   // lưới 110/56, 110/60, 120/60
        var d = new DateTime(2026, 1, 1);
        // Khóa theo chiều dài: K61 chỉ dùng chiều cao 56, K64 chỉ dùng chiều cao 60 (ô khác để trống = không dùng)
        f.Cat.AddMaterial("K61", "Khóa 2 chiều #5 61cm", "cái", f.Cust); f.Cat.AddMaterial("K64", "Khóa 2 chiều #5 64cm", "cái", f.Cust);
        foreach (var v in new[] { f.VAo, f.VQuan })
            f.Bom.AddVersion(f.Bom.CreateBom(v, BomType.ToCat), d, new[] { new BomLineInput("K61", "C:56", 1m, 0, "Nẹp"), new BomLineInput("K64", "C:60", 1m, 0, "Nẹp"), new BomLineInput("CHI", "*", 0.1m) });
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("K61", 100m), ("K64", 100m), ("CHI", 100m) }));
        var o = f.Orders.CreateOrder(f.Prod, "DH2", new DateTime(2026, 2, 1), new[] { new OrderLine("110/56", 5), new OrderLine("120/60", 5) });
        var dm = f.Orders.CalculateDemand(o);
        Assert.True(dm.IsComplete);
        Assert.Equal((10m, 10m), (dm.TotalByMaterial["K61"], dm.TotalByMaterial["K64"]));
        Assert.Equal(FulfillStatus.Enough, f.Stock.CheckOrder(o, f.Orders).Status);
        // Cấp riêng size 120/60 (chiều cao 60): chỉ có K64, không đòi K61
        var id = f.Issue(o, "X2", "CAT", new[] { IssueScopes.ToCat }, null, ("120/60", 5));
        var lines = new Queries(f.C).DocLines(id);
        Assert.DoesNotContain(lines, l => l.Material == "K61" && (l.Suggested ?? 0) > 0);
        Assert.Equal(10m, lines.Single(l => l.Material == "K64").Suggested);
        Assert.DoesNotContain(new WorkflowService(f.C, f.Orders, f.Stock, f.Iss).Todos(), t => t.OrderId == o && t.Title.Contains("chưa đủ định mức"));
    }
}
