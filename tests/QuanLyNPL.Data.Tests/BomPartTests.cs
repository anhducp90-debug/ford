using ClosedXML.Excel;
using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Một NPL nhiều hạng mục: hạng mục theo chiều cao + theo vóc + dùng chung, cộng dồn.</summary>
public class BomPartTests
{
    static BomLineInput L(string mat, string scope, decimal u, string part) => new(mat, scope, u, 0m, part);

    [Fact]
    public void SameMaterial_DifferentParts_AreSummed_EachWithOwnScope()
    {
        using var f = new Fixture();   // lưới 110/56, 110/60, 120/60
        var b = f.Bom.CreateBom(f.VAo, BomType.ToCat);
        f.Bom.AddVersion(b, new DateTime(2026, 1, 1), new[]
        {
            L("VAI", "C:56", 0.8m, "Thân"), L("VAI", "C:60", 0.9m, "Thân"),        // thân thay đổi theo chiều cao
            L("VAI", "V:110", 0.3m, "Tay"), L("VAI", "V:120", 0.35m, "Tay"),       // tay thay đổi theo vóc
            L("VAI", "*", 0.05m, "Túi"),                                           // túi dùng chung
        });
        f.Bom.AddVersion(f.Bom.CreateBom(f.VQuan, BomType.ToCat), new DateTime(2026, 1, 1), new[] { new BomLineInput("VAI", "*", 1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH", new DateTime(2026, 2, 1), new[] { new OrderLine("110/56", 10), new OrderLine("120/60", 10) });
        var d = f.Orders.CalculateDemand(o);
        Assert.True(d.IsComplete);
        Assert.Equal(10 * (0.8m + 0.3m + 0.05m) + 10 * (0.9m + 0.35m + 0.05m) + 20 * 1m, d.TotalByMaterial["VAI"]);
    }

    [Fact]
    public void PartWithoutValueForSize_IsNotUsed()
    {
        using var f = new Fixture();
        var b = f.Bom.CreateBom(f.VAo, BomType.ToCat);
        f.Bom.AddVersion(b, new DateTime(2026, 1, 1), new[] { L("VAI", "*", 1m, "Thân"), L("VAI", "V:110", 0.3m, "Tay") });   // tay không dùng ở vóc 120
        f.Bom.AddVersion(f.Bom.CreateBom(f.VQuan, BomType.ToCat), new DateTime(2026, 1, 1), new[] { new BomLineInput("VAI", "*", 1m) });
        var d = f.Orders.CalculateDemand(f.Orders.CreateOrder(f.Prod, "DH", new DateTime(2026, 2, 1), new[] { new OrderLine("120/60", 5) }));
        Assert.True(d.IsComplete);
        Assert.Equal(5 * 1m + 5 * 1m, d.TotalByMaterial["VAI"]);
    }

    [Fact]
    public void Duplicate_OnlyWhenSamePartAndScope_WithHelpfulMessage()
    {
        using var f = new Fixture();
        var b = f.Bom.CreateBom(f.VAo, BomType.ToCat);
        var ex = Assert.Throws<BusinessException>(() => f.Bom.AddVersion(b, DateTime.Now, new[] { L("VAI", "*", 1m, ""), L("VAI", "*", 0.2m, "") }));
        Assert.Contains("hạng mục", ex.Message);
        f.Bom.AddVersion(b, DateTime.Now, new[] { L("VAI", "*", 1m, "Thân"), L("VAI", "*", 0.2m, "Túi") });   // khác hạng mục → hợp lệ
        var v = Convert.ToInt64(Db.Scalar(f.C, "SELECT MAX(id) FROM bom_version"));
        Assert.Equal(new[] { "Thân", "Túi" }, new Queries(f.C).BomLines(v).Select(l => l.Part).ToArray());
        var res = f.Bom.Resolve(v).Where(r => r.Size == "110/56").ToList();
        Assert.Equal(1.2m, res.Sum(r => r.Usage!.Value));
    }

    [Fact]
    public void BomExcel_PartColumn_AllowsSameMaterialAndScope()
    {
        using var f = new Fixture();
        var bom = f.Bom.CreateBom(f.VAo, BomType.ToCat);
        using var wb = new XLWorkbook(); var ws = wb.AddWorksheet("BOM");
        for (var i = 0; i < BomExcel.Headers.Length; i++) ws.Cell(1, i + 1).SetValue(BomExcel.Headers[i]);
        ws.Cell(1, 5).SetValue(BomExcel.PartHeader);
        ws.Cell(2, 1).SetValue("VAI"); ws.Cell(2, 2).SetValue("C:56"); ws.Cell(2, 3).SetValue(0.8m); ws.Cell(2, 5).SetValue("Thân");
        ws.Cell(3, 1).SetValue("VAI"); ws.Cell(3, 2).SetValue("C:60"); ws.Cell(3, 3).SetValue(0.9m); ws.Cell(3, 5).SetValue("Thân");
        ws.Cell(4, 1).SetValue("VAI"); ws.Cell(4, 2).SetValue("V:110"); ws.Cell(4, 3).SetValue(0.3m); ws.Cell(4, 5).SetValue("Tay");
        ws.Cell(5, 1).SetValue("VAI"); ws.Cell(5, 2).SetValue("*"); ws.Cell(5, 3).SetValue(0.05m); ws.Cell(5, 5).SetValue("Túi");
        ws.Cell(6, 1).SetValue("VAI"); ws.Cell(6, 2).SetValue("*"); ws.Cell(6, 3).SetValue(0.02m); ws.Cell(6, 5).SetValue("Nẹp");
        var ms = new MemoryStream(); wb.SaveAs(ms); ms.Position = 0;
        var v = BomExcel.Import(f.Bom, bom, ms, new DateTime(2026, 1, 1));
        var r = f.Bom.Resolve(v).Where(x => x.Size == "110/56").ToDictionary(x => x.Part);
        Assert.Equal((0.8m, 0.3m, 0.05m, 0.02m), (r["Thân"].Usage!.Value, r["Tay"].Usage!.Value, r["Túi"].Usage!.Value, r["Nẹp"].Usage!.Value));
    }

    [Fact]
    public void ProductExcel_PartColumn()
    {
        using var f = new Fixture();
        var ms = new MemoryStream();
        ProductExcel.WriteTemplate(ms, f.Cat.ProductSizeItems(f.Prod), new Queries(f.C).Materials());
        ms.Position = 0;
        using var wb = new XLWorkbook(ms);
        var b = wb.Worksheet("BOM");
        Assert.StartsWith("Hạng mục", b.Cell(1, 7).GetString());
        b.Row(2).Clear();
        void Row(int r, string scope, decimal u, string part) { b.Cell(r, 1).Value = "Tổ cắt"; b.Cell(r, 2).Value = "AO"; b.Cell(r, 3).Value = "VAI"; b.Cell(r, 4).Value = scope; b.Cell(r, 5).Value = u; b.Cell(r, 7).Value = part; }
        Row(2, "C:56", 0.8m, "Thân"); Row(3, "C:60", 0.9m, "Thân"); Row(4, "V:110", 0.3m, "Tay"); Row(5, "V:120", 0.35m, "Tay"); Row(6, "*", 0.05m, "Túi");
        var ws2 = wb.Worksheet("Chủng loại"); ws2.Row(2).Clear();
        var outMs = new MemoryStream(); wb.SaveAs(outMs); outMs.Position = 0;
        var res = ProductExcel.Import(f.C, f.Cust, new Queries(f.C).Products().First(p => p.Id == f.Prod).Code, "x", 0, outMs, new DateTime(2026, 1, 1));
        Assert.Equal(1, res.BomVersions);
    }
}
