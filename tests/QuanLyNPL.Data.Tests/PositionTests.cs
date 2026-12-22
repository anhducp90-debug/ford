using ClosedXML.Excel;
using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Một NPL dùng ở nhiều vị trí trên một chủng loại, mỗi vị trí số lượng và kích thước riêng.</summary>
public class PositionTests
{
    static Fixture F()
    {
        var f = new Fixture();   // lưới 110/56, 110/60, 120/60
        f.Cat.AddMaterial("KC5", "Khóa cuộn #5", "m", f.Cust);
        f.Cat.AddMaterial("MAC", "Mác size", "cái", f.Cust);
        return f;
    }

    [Fact]
    public void QtyTimesDim_ConvertedToStockUnit_PerPosition_Summed()
    {
        using var f = F();
        var b = f.Bom.CreateBom(f.VAo, BomType.SanXuat);
        var v = f.Bom.AddVersion(b, new DateTime(2026, 1, 1), new[]
        {
            new BomLineInput("KC5", "C:56", 0, 0, "Túi sườn", 2, 28, "cm"),
            new BomLineInput("KC5", "C:60", 0, 0, "Túi sườn", 2, 29, "cm"),
            new BomLineInput("KC5", "*", 0, 0, "Túi tay", 2, 21, "cm"),
            new BomLineInput("KC5", "V:110", 0, 0, "Nách thông gió", 2, 410, "mm"),
            new BomLineInput("KC5", "V:120", 0, 0, "Nách thông gió", 2, 43, "cm"),
            new BomLineInput("MAC", "*", 0, 0, "Sườn sau lót", 1, 4, "cm"),         // tồn theo cái: định mức = số lượng
        });
        var lines = new Queries(f.C).BomLines(v);
        Assert.Equal(0.56m, lines.Single(l => l.Part == "Túi sườn" && l.Size == "C:56").Usage);
        Assert.Equal((2m, 28m, "cm"), (lines.Single(l => l.Part == "Túi sườn" && l.Size == "C:56").Qty!.Value, lines.Single(l => l.Part == "Túi sườn" && l.Size == "C:56").Dim!.Value, lines.Single(l => l.Part == "Túi sườn" && l.Size == "C:56").DimUnit));
        Assert.Equal(0.82m, lines.Single(l => l.Part == "Nách thông gió" && l.Size == "V:110").Usage);    // 2 × 410 mm
        Assert.Equal(1m, lines.Single(l => l.Material == "MAC").Usage);
        f.Bom.AddVersion(f.Bom.CreateBom(f.VQuan, BomType.SanXuat), new DateTime(2026, 1, 1), new[] { new BomLineInput("MAC", "*", 1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH", new DateTime(2026, 2, 1), new[] { new OrderLine("110/56", 10), new OrderLine("120/60", 10) });
        var d = f.Orders.CalculateDemand(o);
        Assert.Equal(10 * (0.56m + 0.42m + 0.82m) + 10 * (0.58m + 0.42m + 0.86m), d.TotalByMaterial["KC5"]);
        Assert.Equal("2 × 28 cm", BomQty.Text(2, 28, "cm"));
    }

    [Fact]
    public void Invalid_QtyDim_Rejected()
    {
        using var f = F();
        var b = f.Bom.CreateBom(f.VAo, BomType.SanXuat);
        var ex = Assert.Throws<BusinessException>(() => f.Bom.AddVersion(b, DateTime.Now, new[]
        {
            new BomLineInput("KC5", "*", 0, 0, "A", 2, 28, null),        // thiếu đơn vị
            new BomLineInput("KC5", "*", 0, 0, "B", 2, 28, "gang"),      // đơn vị lạ
            new BomLineInput("KC5", "*", 0, 0, "C", 0, 28, "cm"),        // số lượng 0
        }));
        Assert.Contains("thiếu đơn vị kích thước", ex.Message);
        Assert.Contains("không hợp lệ", ex.Message);
        Assert.Contains("số lượng phải > 0", ex.Message);
    }

    [Fact]
    public void BomExcel_FlatWithPositionQtyDim()
    {
        using var f = F();
        var bom = f.Bom.CreateBom(f.VAo, BomType.SanXuat);
        var tpl = new MemoryStream(); BomExcel.WriteTemplate(f.C, bom, tpl); tpl.Position = 0;
        using var wb = new XLWorkbook(tpl);
        var ws = wb.Worksheet("BOM");
        Assert.Equal(new[] { "Mã NPL", "Tên NPL", "ĐVT tồn", "Size code", "Số lượng", "Kích thước", "Đơn vị kích thước", "Vị trí sử dụng" }, Enumerable.Range(1, 8).Select(c => ws.Cell(1, c).GetString()));
        ws.Rows(2, 4).Clear();
        void Row(int r, string m, string s, string part, double q, double d, string u) { ws.Cell(r, 1).Value = m; ws.Cell(r, 4).Value = s; ws.Cell(r, 8).Value = part; ws.Cell(r, 5).Value = q; ws.Cell(r, 6).Value = d; ws.Cell(r, 7).Value = u; }
        Row(2, "KC5", "*", "Túi sườn", 2, 29, "cm"); Row(3, "KC5", "*", "Túi tay", 2, 21, "cm"); Row(4, "KC5", "110/56;110/60", "Nách", 2, 41, "cm");
        var ms = new MemoryStream(); wb.SaveAs(ms); ms.Position = 0;
        var v = BomExcel.Import(f.Bom, bom, ms, new DateTime(2026, 1, 1));
        var lines = new Queries(f.C).BomLines(v);
        Assert.Equal(4, lines.Count);
        Assert.Equal(0.58m, lines.Single(l => l.Part == "Túi sườn").Usage);
        Assert.Equal(2, lines.Count(l => l.Part == "Nách" && l.Usage == 0.82m));
    }

    [Fact]
    public void ProductExcel_PositionQtyDimColumns()
    {
        using var f = F();
        var ms = new MemoryStream(); ProductExcel.WriteTemplate(ms, f.Cat.ProductSizeItems(f.Prod), new Queries(f.C).Materials()); ms.Position = 0;
        using var wb = new XLWorkbook(ms);
        var b = wb.Worksheet("BOM");
        Assert.Equal("Vị trí sử dụng", b.Cell(1, 10).GetString());
        b.Rows(2, 10).Clear(); wb.Worksheet("Chủng loại").Row(2).Clear();
        object[] r1 = { "Sản xuất", "AO", "KC5", "*", 2, 29, "cm", "Túi sườn" }, r2 = { "Sản xuất", "AO", "KC5", "*", 2, 21, "cm", "Túi tay" };
        int Pc(int j) => j < 3 ? j + 1 : j + 3;   // sau Mã NPL là Tên NPL, ĐVT (đối chiếu)
        for (var j = 0; j < r1.Length; j++) { b.Cell(2, Pc(j)).Value = r1[j] is string s1 ? s1 : Convert.ToDouble(r1[j]); b.Cell(3, Pc(j)).Value = r2[j] is string s2 ? s2 : Convert.ToDouble(r2[j]); }
        var o = new MemoryStream(); wb.SaveAs(o); o.Position = 0;
        ProductExcel.Import(f.C, f.Cust, "MH1", "x", 0, o, new DateTime(2026, 1, 1));
        var bomId = f.Bom.Find(f.VAo, BomType.SanXuat)!.Value;
        var lines = new Queries(f.C).BomLines(new Queries(f.C).BomVersions(bomId).First().Id);
        Assert.Equal(new[] { ("Túi sườn", 0.58m), ("Túi tay", 0.42m) }, lines.Select(l => (l.Part, l.Usage)).OrderBy(x => x.Part));
    }

    [Fact]
    public void Config_RoundTrip_KeepsQtyDim()
    {
        using var f = F();
        f.Bom.AddVersion(f.Bom.CreateBom(f.VAo, BomType.SanXuat), new DateTime(2026, 1, 1), new[] { new BomLineInput("KC5", "*", 0, 0, "Túi sườn", 2, 29, "cm") });
        var key = ConfigService.NewKeyPair();
        var file = new ConfigService(f.C).Export(f.Prod, "", null, key.privatePem);
        using var c = Db.Open(":memory:");
        var svc = new ConfigService(c);
        svc.Apply(svc.Preview(file, new[] { key.publicPem }));
        var q = new Queries(c);
        var bom = q.Boms(q.Products().Single().Id).Single();
        var l = q.BomLines(q.BomVersions(bom.Id).First().Id).Single();
        Assert.Equal((2m, 29m, "cm", 0.58m), (l.Qty!.Value, l.Dim!.Value, l.DimUnit, l.Usage));
        Assert.Contains(svc.Preview(file, new[] { key.publicPem }).Unchanged, u => u.Contains("BOM"));
    }
}
