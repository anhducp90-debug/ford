using ClosedXML.Excel;
using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Bảng định mức nhiều bố cục khác nhau: ghép cột, phần mềm tự đoán, người dùng sửa, nhớ theo khách hàng.</summary>
public class TechLayoutTests
{
    static byte[] Book(Action<IXLWorksheet> fill)
    {
        using var wb = new XLWorkbook(); fill(wb.AddWorksheet("BOM"));
        var ms = new MemoryStream(); wb.SaveAs(ms); return ms.ToArray();
    }
    static void Put(IXLWorksheet ws, int r, params object[] v) { for (var i = 0; i < v.Length; i++) if (v[i] is string s) ws.Cell(r, i + 1).Value = s; else ws.Cell(r, i + 1).Value = Convert.ToDouble(v[i]); }

    static TechSheet.Plan Plan(Fixture f, byte[] data, List<SizeItem> grid, TechSheet.Layout? layout = null)
    {
        var p = TechSheet.Read(data, grid, layout ?? TechSheet.Analyze(data, grid).Layout);
        return TechSheet.Build(p, grid, TechSheet.LoadMappings(f.C, f.Cust, p.Names), new Queries(f.C).Materials(f.Cust));
    }

    [Fact]
    public void LongFormat_OneRowPerLine_WithScopesAndWaste()
    {
        using var f = new Fixture();   // lưới 110/56, 110/60, 120/60
        var grid = f.Cat.ProductSizeItems(f.Prod);
        var data = Book(ws =>
        {
            Put(ws, 1, "Mã NPL", "Tên", "Vị trí", "Size", "Định mức", "Hao hụt %");
            Put(ws, 2, "VAI", "Vải chính", "Thân", "C:56", 1.2, 3);
            Put(ws, 3, "VAI", "Vải chính", "Thân", "C:60", 1.3, 3);
            Put(ws, 4, "VAI", "Vải chính", "Túi", "", 0.1, 0);
            Put(ws, 5, "CHI", "Chỉ", "", "110/56;110/60", 0.02, 0);
        });
        var a = TechSheet.Analyze(data, grid);
        Assert.Equal(new[] { TechSheet.Role.Code, TechSheet.Role.Name, TechSheet.Role.Position, TechSheet.Role.RowSize, TechSheet.Role.Qty, TechSheet.Role.Waste }, a.Columns.Select(c => c.Guess));
        var plan = Plan(f, data, grid);
        Assert.Empty(plan.Errors);
        Assert.Contains(plan.Lines, l => l.MaterialCode == "VAI" && l.Part == "Thân" && l.SizeCode == "C:60" && l.Usage == 1.3m && l.WastePercent == 3m);
        Assert.Contains(plan.Lines, l => l.MaterialCode == "VAI" && l.Part == "Túi" && l.SizeCode == "*");
        Assert.Equal(new[] { "V:110" }, plan.Lines.Where(l => l.MaterialCode == "CHI").Select(l => l.SizeCode));   // chỉ dùng vóc 110
    }

    [Fact]
    public void LetterGrid_SizeColumns()
    {
        using var f = new Fixture();
        var g = f.Cat.AddGrid("G_SML2", "S M L", new[] { ("S", (string?)null, (string?)null), ("M", null, null), ("L", null, null) });
        var prod = f.Cat.AddProduct(f.Cust, "MH2", "Áo thun", g);
        var grid = f.Cat.ProductSizeItems(prod);
        var data = Book(ws =>
        {
            Put(ws, 1, "Material code", "ĐVT", "S", "M", "L");
            Put(ws, 2, "VAI", "m", 1.1, 1.2, 1.3);
            Put(ws, 3, "KHOA", "cái", 1, 1, 1);
            Put(ws, 4, "CHI", "cuộn", "", 0.05, 0.05);    // size S không dùng
        });
        var plan = Plan(f, data, grid);
        Assert.Empty(plan.Errors);
        Assert.Equal(3, plan.Lines.Count(l => l.MaterialCode == "VAI"));
        Assert.Equal(new[] { "*" }, plan.Lines.Where(l => l.MaterialCode == "KHOA").Select(l => l.SizeCode));
        Assert.Equal(new[] { "M", "L" }, plan.Lines.Where(l => l.MaterialCode == "CHI").Select(l => l.SizeCode));
    }

    [Fact]
    public void TwoRowSizeHeader_VocOverHeight()
    {
        using var f = new Fixture();
        var grid = f.Cat.ProductSizeItems(f.Prod);
        var data = Book(ws =>
        {
            Put(ws, 1, "Tên NPL", "Vị trí", "110", "", "120");
            ws.Range(1, 3, 1, 4).Merge();
            Put(ws, 2, "", "", "56", "60", "60");
            Put(ws, 3, "Vải chính", "Thân", 1.2, 1.3, 1.4);
        });
        var a = TechSheet.Analyze(data, grid);
        Assert.Equal(2, a.Layout.Header2Row);
        Assert.Equal(3, a.Columns.Count(c => c.Guess == TechSheet.Role.ColSize));
        var plan = Plan(f, data, grid);
        Assert.Empty(plan.Errors);
        Assert.Equal(1.3m, plan.Lines.Single(l => l.SizeCode == "110/60").Usage);
    }

    [Fact]
    public void HeightColumns_VocInRow()
    {
        using var f = new Fixture();
        var grid = f.Cat.ProductSizeItems(f.Prod);
        var data = Book(ws =>
        {
            Put(ws, 1, "Tên NPL", "Vóc", "56", "60");
            Put(ws, 2, "Vải chính", "110", 1.2, 1.3);
            Put(ws, 3, "Vải chính", "120", "", 1.4);
            Put(ws, 4, "Chỉ", "", 0.02, 0.02);
        });
        var plan = Plan(f, data, grid);
        Assert.Empty(plan.Errors);
        Assert.Equal(1.4m, plan.Lines.Single(l => l.MaterialCode == "VAI" && (l.SizeCode == "120/60" || l.SizeCode == "V:120")).Usage);
        Assert.Equal(new[] { "*" }, plan.Lines.Where(l => l.MaterialCode == "CHI").Select(l => l.SizeCode));
    }

    [Fact]
    public void UnknownHeaders_ChooseManually_AndRemember()
    {
        using var f = new Fixture();
        var grid = f.Cat.ProductSizeItems(f.Prod);
        var data = Book(ws =>
        {
            Put(ws, 1, "Hàng hóa", "Lượng dùng");
            Put(ws, 2, "VAI", 1.5);
        });
        Assert.Throws<BusinessException>(() => TechSheet.Analyze(data, grid));                     // không đoán được cột NPL
        var a = TechSheet.Analyze(data, grid, sheet: 1, headerRow: 1);
        var roles = new Dictionary<int, TechSheet.Role> { [1] = TechSheet.Role.Code, [2] = TechSheet.Role.Qty };
        var layout = a.Layout with { Roles = roles };
        var plan = Plan(f, data, grid, layout);
        Assert.Equal(new[] { ("VAI", "*", 1.5m) }, plan.Lines.Select(l => (l.MaterialCode, l.SizeCode, l.Usage)));
        TechSheet.SaveRoles(f.C, f.Cust, a, layout);
        var again = TechSheet.Analyze(data, grid, remembered: TechSheet.LoadRoles(f.C, f.Cust));   // lần sau tự nhận
        Assert.Equal(new[] { TechSheet.Role.Code, TechSheet.Role.Qty }, again.Columns.Select(c => c.Guess));
    }
}
