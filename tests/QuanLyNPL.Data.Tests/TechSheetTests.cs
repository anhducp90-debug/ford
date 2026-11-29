using ClosedXML.Excel;
using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Nhập BOM thẳng từ bảng định mức kỹ thuật (bố cục như bảng NPL áo 307).</summary>
public class TechSheetTests
{
    static readonly string[] Vocs = { "40", "42", "44", "46", "48", "50", "52", "54", "56", "58", "60", "62", "64" };
    // Khóa 2 chiều #5 – nẹp: chiều cao → (vóc đầu, vóc cuối, chiều dài theo từng vóc). Cũng là các size có sản xuất.
    static readonly (string h, int from, int to, Func<int, int> len)[] Zip =
    {
        ("158", 40, 52, _ => 61), ("164", 40, 58, v => v <= 54 ? 64 : 67), ("170", 40, 62, v => v <= 54 ? 67 : 70),
        ("176", 42, 64, v => v <= 54 ? 70 : v <= 62 ? 73 : 76), ("182", 42, 64, v => v <= 54 ? 73 : v <= 62 ? 76 : 79),
        ("188", 42, 64, v => v <= 54 ? 76 : v <= 62 ? 79 : 82), ("194", 44, 64, v => v <= 54 ? 79 : v <= 62 ? 82 : 85),
    };

    sealed class F : IDisposable
    {
        public SqliteFixture X = new();
        public long Prod, VAo, Bom;
        public List<SizeItem> Grid;
        public F()
        {
            var items = Zip.SelectMany(z => Vocs.Where(v => int.Parse(v) >= z.from && int.Parse(v) <= z.to).Select(v => ($"{v}/{z.h}", (string?)v, (string?)z.h))).ToList();
            var g = X.Cat.AddGrid("G307", "Vóc × Cao", items);
            Prod = X.Cat.AddProduct(X.Cust, "AO307", "Áo 307", g);
            VAo = X.Cat.AddVariant(Prod, "AO", "Áo", "Áo", 1);
            Bom = X.Bom.CreateBom(VAo, BomType.SanXuat);
            Grid = X.Cat.ProductSizeItems(Prod);
            foreach (var (c, n, u) in new[] { ("KC5", "Khóa cuộn #5", "m"), ("CHUN25", "Chun tròn 2.5mm", "m"), ("MATMEO", "Mắt mèo 2 lỗ", "cái"),
                         ("NL38", "Nhám lông 38mm", "m"), ("MACSIZE", "Mác size", "m") })
                X.Cat.AddMaterial(c, n, u, X.Cust);
        }
        public void Dispose() => X.Dispose();
    }

    /// <summary>Fixture tối giản: chỉ khách hàng và kho dữ liệu.</summary>
    sealed class SqliteFixture : IDisposable
    {
        public Microsoft.Data.Sqlite.SqliteConnection C = Db.Open(":memory:");
        public CatalogRepository Cat; public BomRepository Bom; public OrderService Orders; public long Cust;
        public SqliteFixture() { Cat = new(C); Bom = new(C); Orders = new(C); Cust = Cat.AddCustomer("KH1", "Khách 1"); }
        public void Dispose() => C.Dispose();
    }

    static MemoryStream Sheet307()
    {
        using var wb = new XLWorkbook(); var ws = wb.AddWorksheet("Áo 307");
        ws.Cell(1, 1).Value = "BẢNG NGUYÊN PHỤ LIỆU-ÁO 307 (MỚI)";
        ws.Cell(2, 6).Value = "Garment size";
        string[] hdr = { "STT", "TÊN NPL", "VỊ TRÍ SD", "Ед.изм.", "Рост" };
        for (var i = 0; i < hdr.Length; i++) ws.Cell(3, i + 1).Value = hdr[i];
        for (var i = 0; i < Vocs.Length; i++) ws.Cell(3, 6 + i).Value = Vocs[i] == "52" ? "52*" : Vocs[i];
        var r = 4;
        ws.Cell(r, 1).Value = "МОЛНИИ И СЛАЙДЕРЫ"; ws.Range(r, 1, r, 18).Merge(); r++;
        // 1. Khóa 2 chiều – theo chiều dài
        var z0 = r;
        foreach (var z in Zip)
        {
            ws.Cell(r, 5).Value = z.h;
            for (var i = 0; i < Vocs.Length; i++) { var v = int.Parse(Vocs[i]); if (v >= z.from && v <= z.to) ws.Cell(r, 6 + i).Value = z.len(v); }
            r++;
        }
        ws.Cell(z0, 2).Value = "KHÓA 2 CHIỀU #5"; ws.Range(z0, 2, r - 1, 2).Merge();
        ws.Cell(z0, 3).Value = "NẸP"; ws.Range(z0, 3, r - 1, 3).Merge();
        ws.Cell(z0, 4).Value = "см"; ws.Range(z0, 4, r - 1, 4).Merge();
        // 2. Khóa cuộn #5 – túi sườn theo khoảng chiều cao
        var k0 = r;
        foreach (var (h, val) in new[] { ("158", "2x28"), ("164-170", "2x29"), ("176-182", "2x30"), ("188-194", "2x31") })
        {
            ws.Cell(r, 5).Value = h;
            for (var i = 0; i < Vocs.Length; i++) ws.Cell(r, 6 + i).Value = val;
            r++;
        }
        ws.Cell(k0, 2).Value = "KHÓA CUỘN #5"; ws.Cell(k0, 3).Value = "TÚI SƯỜN"; ws.Range(k0, 3, r - 1, 3).Merge(); ws.Cell(k0, 4).Value = "см";
        ws.Cell(r, 3).Value = "NÁCH THÔNG GIÓ"; ws.Cell(r, 4).Value = "см";           // cùng NPL (tên để trống = dòng trên), vị trí khác, chung mọi size
        for (var i = 0; i < Vocs.Length; i++) ws.Cell(r, 6 + i).Value = "2*41"; r++;
        // nhóm mới, dòng lặp tiêu đề vóc
        ws.Cell(r, 1).Value = "ТЕСЬМА"; for (var i = 0; i < Vocs.Length; i++) ws.Cell(r, 6 + i).Value = Vocs[i]; r++;
        // 5. Chun tròn – theo vóc, biểu thức
        ws.Cell(r, 2).Value = "CHUN TRÒN 2.5MM"; ws.Cell(r, 3).Value = "CỬA MŨ"; ws.Cell(r, 4).Value = "шт*см";
        for (var i = 0; i < Vocs.Length; i++) ws.Cell(r, 6 + i).Value = $"2x{34 + i * 0.5m:0.0}".Replace('.', ','); r++;
        // 8. Mắt mèo – chung
        ws.Cell(r, 2).Value = "MẮT MÈO 2 LỖ"; ws.Cell(r, 3).Value = "GẤU ÁO"; ws.Cell(r, 4).Value = "шт";
        for (var i = 0; i < Vocs.Length; i++) ws.Cell(r, 6 + i).Value = 2; r++;
        ws.Cell(r, 3).Value = "MŨ"; for (var i = 0; i < Vocs.Length; i++) ws.Cell(r, 6 + i).Value = 3; r++;
        // 12. Nhám lông – vóc 40, 42 để trống = không dùng
        ws.Cell(r, 2).Value = "NHÁM LÔNG 38MM"; ws.Cell(r, 3).Value = "VAI CON"; ws.Cell(r, 4).Value = "шт x см";
        for (var i = 2; i < Vocs.Length; i++) ws.Cell(r, 6 + i).Value = "2*3.0"; r++;
        // 15. Mác size – trên bảng tính cái, tồn theo mét
        ws.Cell(r, 2).Value = "MÁC SIZE"; ws.Cell(r, 3).Value = "SƯỜN SAU LÓT"; ws.Cell(r, 4).Value = "шт";
        for (var i = 0; i < Vocs.Length; i++) ws.Cell(r, 6 + i).Value = 1; r++;
        var ms = new MemoryStream(); wb.SaveAs(ms); ms.Position = 0; return ms;
    }

    static Dictionary<string, TechSheet.Mapping> Map(F f, TechSheet.Parsed p)
    {
        var m = TechSheet.LoadMappings(f.X.C, f.X.Cust, p.Names);
        m[TechSheet.Key("KHÓA 2 CHIỀU #5")] = new(null, null, "K2C5-{L}");
        m[TechSheet.Key("MÁC SIZE")] = m[TechSheet.Key("MÁC SIZE")] with { Factor = 0.04m };   // 1 mác = 4 cm băng mác
        return m;
    }

    [Fact]
    public void Read_Sheet307_MergedCells_Ranges_Expressions_GroupRows()
    {
        using var f = new F();
        var p = TechSheet.Read(Sheet307(), f.Grid);
        Assert.Equal(new[] { "KHÓA 2 CHIỀU #5", "KHÓA CUỘN #5", "CHUN TRÒN 2.5MM", "MẮT MÈO 2 LỖ", "NHÁM LÔNG 38MM", "MÁC SIZE" }, p.Names.Select(n => n.Name));
        Assert.Equal(76, p.Cells.Count(c => c.Name == "KHÓA 2 CHIỀU #5"));
        Assert.Equal(61m, p.Cells.Single(c => c.Name == "KHÓA 2 CHIỀU #5" && c.Size == "40/158").Value);
        Assert.Equal(60m, p.Cells.Single(c => c.Position == "TÚI SƯỜN" && c.Size == "52/176").Value);        // 176-182 → 2x30
        Assert.Equal(82m, p.Cells.Single(c => c.Position == "NÁCH THÔNG GIÓ" && c.Size == "52/182").Value);  // tên trống = NPL dòng trên
        Assert.Equal(74m, p.Cells.Single(c => c.Position == "CỬA MŨ" && c.Size == "52/182").Value);          // 2x37,0
        Assert.DoesNotContain(p.Cells, c => c.Position == "VAI CON" && c.Size.StartsWith("42/"));
    }

    [Fact]
    public void Build_AutoCompress_Lengths_UnitFactors_AndIssueNotBlocked()
    {
        using var f = new F();
        var p = TechSheet.Read(Sheet307(), f.Grid);
        var map = Map(f, p);
        var mats = new Queries(f.X.C).Materials(f.X.Cust);
        var plan = TechSheet.Build(p, f.Grid, map, mats);
        Assert.Equal(new[] { "K2C5-61", "K2C5-64", "K2C5-67", "K2C5-70", "K2C5-73", "K2C5-76", "K2C5-79", "K2C5-82", "K2C5-85" }, plan.MissingLengthCodes.Select(x => x.Code).OrderBy(x => x));
        foreach (var (code, name) in plan.MissingLengthCodes) f.X.Cat.AddMaterial(code, name, "cái", f.X.Cust);
        plan = TechSheet.Build(p, f.Grid, map, new Queries(f.X.C).Materials(f.X.Cust));
        Assert.Empty(plan.Errors);
        var l = plan.Lines;
        Assert.Equal(new[] { "C:158" }, l.Where(x => x.MaterialCode == "K2C5-61").Select(x => x.SizeCode));                // 61 cm chỉ dùng chiều cao 158
        Assert.Equal(7, l.Count(x => x.MaterialCode == "KC5" && x.Part == "TÚI SƯỜN"));                                     // theo chiều cao
        Assert.Equal(0.6m, l.Single(x => x.MaterialCode == "KC5" && x.Part == "TÚI SƯỜN" && x.SizeCode == "C:182").Usage); // 2x30 cm → 0,6 m
        Assert.Equal(new[] { ("*", 0.82m) }, l.Where(x => x.Part == "NÁCH THÔNG GIÓ").Select(x => (x.SizeCode, x.Usage)));    // chung
        Assert.Equal(13, l.Count(x => x.MaterialCode == "CHUN25"));                                                          // theo vóc
        Assert.Equal(new[] { "*", "*" }, l.Where(x => x.MaterialCode == "MATMEO").Select(x => x.SizeCode));
        Assert.Equal(11, l.Count(x => x.MaterialCode == "NL38"));                                                            // vóc 44..64, 40/42 không dùng
        Assert.Equal(0.04m, l.Single(x => x.MaterialCode == "MACSIZE").Usage);

        var v = f.X.Bom.AddVersion(f.Bom, new DateTime(2026, 1, 1), l);
        TechSheet.SaveMappings(f.X.C, f.X.Cust, map);
        Assert.Equal("K2C5-{L}", TechSheet.LoadMappings(f.X.C, f.X.Cust, p.Names)[TechSheet.Key("KHÓA 2 CHIỀU #5")].Pattern);
        // Đơn có size 52/182 và 40/158: khóa 73 cm cho 52/182, 61 cm cho 40/158; không báo thiếu dữ liệu
        var o = f.X.Orders.CreateOrder(f.Prod, "DH", new DateTime(2026, 2, 1), new[] { new OrderLine("52/182", 10), new OrderLine("40/158", 5), new OrderLine("42/164", 3) });
        var d = f.X.Orders.CalculateDemand(o);
        Assert.True(d.IsComplete);
        Assert.Equal((10m, 5m, 3m), (d.TotalByMaterial["K2C5-73"], d.TotalByMaterial["K2C5-61"], d.TotalByMaterial["K2C5-64"]));
        Assert.False(d.TotalByMaterial.ContainsKey("K2C5-70"));
        Assert.Equal(10m * 0.06m, d.TotalByMaterial["NL38"]);                                                                  // vóc 40, 42 không dùng
    }

    [Fact]
    public void Errors_ReportCellAddress_AndUnknownFactor()
    {
        using var f = new F();
        var ms = Sheet307();
        using (var wb = new XLWorkbook(ms)) { wb.Worksheet(1).Cell(5, 6).Value = "abc"; ms = new MemoryStream(); wb.SaveAs(ms); ms.Position = 0; }
        Assert.Contains("Ô F5", Assert.Throws<BusinessException>(() => TechSheet.Read(ms, f.Grid)).Message);
        var p = TechSheet.Read(Sheet307(), f.Grid);
        var plan = TechSheet.Build(p, f.Grid, TechSheet.LoadMappings(f.X.C, f.X.Cust, p.Names), new Queries(f.X.C).Materials(f.X.Cust));
        Assert.Contains(plan.Errors, e => e.Contains("MÁC SIZE") && e.Contains("hệ số"));      // шт → m: phải nhập hệ số
        Assert.Contains(plan.Errors, e => e.Contains("KHÓA 2 CHIỀU #5"));                      // chưa chọn mã / mẫu mã chiều dài
    }

    [Theory]
    [InlineData("2x28", 56)] [InlineData("2*37,0", 74)] [InlineData("6×11", 66)] [InlineData("13.34", 13.34)] [InlineData("1x16,0", 16)]
    public void Qty_Expressions(string t, double expected)
    {
        Assert.True(TechSheet.TryQty(t, out var v));
        Assert.Equal((decimal)expected, v);
    }
}
