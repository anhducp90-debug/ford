using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Phiếu cấp: chi tiết cắt theo vị trí (số đoạn × kích thước theo size) và thứ tự NPL theo BOM.</summary>
public class CutListTests
{
    [Fact]
    public void CutList_PiecesPerPositionAndSize_OrderByBom_PdfHasCutPage()
    {
        using var f = new Fixture();   // lưới 110/56, 110/60, 120/60; chủng loại AO, QUAN
        f.Cat.AddMaterial("ZKC", "Khóa cuộn", "m", f.Cust);
        f.Cat.AddMaterial("AMM", "Mắt mèo", "cái", f.Cust);
        // Thứ tự khai báo BOM: ZKC trước AMM (mã A→Z thì ngược lại)
        f.Bom.AddVersion(f.Bom.CreateBom(f.VAo, BomType.SanXuat), new DateTime(2026, 1, 1), new[]
        {
            new BomLineInput("ZKC", "*", 0, 0, "Túi sườn", 2, 30, "cm"),
            new BomLineInput("ZKC", "C:56", 0, 0, "Nách", 2, 43, "cm"), new BomLineInput("ZKC", "C:60", 0, 0, "Nách", 2, 45, "cm"),
            new BomLineInput("AMM", "*", 0, 0, "Mũ", 3),
            new BomLineInput("CHI", "*", 0.05m, 0, ""),
        });
        f.Bom.AddVersion(f.Bom.CreateBom(f.VQuan, BomType.SanXuat), new DateTime(2026, 1, 1), new[] { new BomLineInput("CHI", "*", 0.03m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH", new DateTime(2026, 2, 1), new[] { new OrderLine("110/56", 10), new OrderLine("110/60", 20), new OrderLine("120/60", 30) });
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("ZKC", 1000m), ("AMM", 1000m), ("CHI", 100m) }));
        var doc = f.Issue(o, "PX1", "SX1", new[] { IssueScopes.SanXuat }, new[] { "AO" }, ("110/56", 10), ("110/60", 20), ("120/60", 30));
        var cut = f.Iss.CutList(doc);
        var sườn = cut.Single(c => c.Part == "Túi sườn");
        Assert.Equal((60m, 120m, 36m), (sườn.Products, sườn.Pieces, sườn.Usage));                    // 60 áo × 2 đoạn 30 cm = 36 m
        var nách = cut.Where(c => c.Part == "Nách").ToList();
        Assert.Equal(new[] { (43m, 20m, "110/56: 10"), (45m, 100m, "110/60: 20, 120/60: 30") }, nách.Select(c => (c.Dim!.Value, c.Pieces, c.Sizes)));
        Assert.Equal((3m, 180m), (cut.Single(c => c.Material == "AMM").PerQty!.Value, cut.Single(c => c.Material == "AMM").Pieces));
        Assert.Equal("2 × 30 cm", sườn.Spec);
        Assert.Equal(new[] { "ZKC", "AMM", "CHI" }, cut.Select(c => c.Material).Distinct());          // theo thứ tự BOM
        Assert.Equal(new[] { "ZKC", "AMM", "CHI" }, f.Iss.MaterialOrder(doc).Take(3));
        // Tổng chi tiết = nhu cầu phiếu
        var lines = new Queries(f.C).DocLines(doc);
        Assert.Equal(lines.Single(l => l.Material == "ZKC").Suggested, cut.Where(c => c.Material == "ZKC").Sum(c => c.Usage));
        var ms = new MemoryStream(); VoucherPdf.Generate(f.C, doc, ms);
        var pdf = System.Text.Encoding.Latin1.GetString(ms.ToArray());
        Assert.True(System.Text.RegularExpressions.Regex.Matches(pdf, @"/Type\s*/Page[^s]").Count >= 2, "phiếu cấp có trang chi tiết cắt");
    }

    [Fact]
    public void NonIssueDoc_HasNoCutList()
    {
        using var f = new Fixture();
        var id = f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 5m) });
        Assert.Empty(f.Iss.CutList(id));
        Assert.Empty(f.Iss.MaterialOrder(id));
    }
}
