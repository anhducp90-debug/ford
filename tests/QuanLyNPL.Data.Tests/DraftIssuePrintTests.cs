using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Phiếu cấp nháp và phiếu cắt (mục 74, chủ dự án 12/2026). Mỗi bài không đạt trên mã cũ.</summary>
public class DraftIssuePrintTests
{
    const string TC = IssueScopes.ToCat, SX = IssueScopes.SanXuat;

    static (Fixture f, long o, long to) Setup()
    {
        var f = new Fixture(); var d0 = new DateTime(2026, 1, 1);
        foreach (var v in new[] { f.VAo, f.VQuan })
        {
            f.Bom.AddVersion(f.Bom.CreateBom(v, BomType.ToCat), d0, new[] { new BomLineInput("VAI", "*", 1m) });
            f.Bom.AddVersion(f.Bom.CreateBom(v, BomType.SanXuat), d0, new[]
            {
                new BomLineInput("CHI", "*", 0.1m),
                new BomLineInput("KHOA", "*", 2m, Part: "Túi sườn", Qty: 2, Dim: 30, DimUnit: "cm"),
            });
        }
        var o = f.Orders.CreateOrder(f.Prod, "DH1", d0, new[] { new OrderLine("110/56", 10) });
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "NK1", new[] { ("VAI", 100m), ("CHI", 10m), ("KHOA", 100m) }));
        return (f, o, f.Place("TO1"));
    }

    /// <summary>
    /// Phiếu nháp chỉ có NPL thuộc BOM của phiếu: tổ đang thiếu VAI (BOM Tổ cắt) từ phiếu trước thì phiếu BOM Sản xuất không kéo VAI vào
    /// (trước: mọi NPL nơi nhận đang thiếu đều được thêm, kể cả NPL của loại BOM khác).
    /// </summary>
    [Fact]
    public void Draft_OnlyMaterialsOfItsBom_NotOwedFromOtherBom()
    {
        var (f, o, to) = Setup();
        var cut = f.Iss.CreateIssueDraftCells(o, to, new[] { TC }, new[] { new IssueCell("AO", "110/56", 10), new IssueCell("QUAN", "110/56", 10) }, null, "PX1");
        f.Iss.SetActual(cut, "VAI", 15m);                                              // cấp thiếu 5 m
        f.Stock.Confirm(cut);
        Assert.Equal(-5m, f.Closing(o, "VAI"));
        var sx = f.Iss.CreateIssueDraftCells(o, to, new[] { SX }, new[] { new IssueCell("AO", "110/56", 10) }, null, "PX2");
        var lines = new Queries(f.C).DocLines(sx);
        Assert.Equal(new[] { "CHI", "KHOA" }, lines.Select(l => l.Material).OrderBy(x => x, StringComparer.Ordinal));
        Assert.All(lines, l => Assert.False(l.Entered));                               // thực cấp để trống
        // phiếu cùng loại BOM: đề xuất cộng thêm phần VAI đang thiếu
        f.Stock.DeleteDraft(sx, "kiểm thử");
        var more = f.Iss.CreateIssueDraftCells(o, to, new[] { TC }, new[] { new IssueCell("AO", "110/56", 1) }, null, "PX3", "cấp thêm");
        var v = new Queries(f.C).DocLines(more).Single(l => l.Material == "VAI");
        Assert.Equal(5m + f.Iss.CarryInfo(more)["VAI"].demand, v.Suggested);
    }

    /// <summary>Phiếu in: trang Phiếu Cắt NPL chỉ có NPL có cắt dài; NPL không cắt sang trang riêng Phiếu cấp NPL theo định mức.</summary>
    [Fact]
    public void Print_CutPageOnlyCutMaterials_OtherMaterialsOnOwnPage()
    {
        var (f, o, to) = Setup();
        var sx = f.Iss.CreateIssueDraftCells(o, to, new[] { SX }, new[] { new IssueCell("AO", "110/56", 10) }, null, "PX1");
        var pages = VoucherPdf.DetailPages(f.C, sx);
        Assert.Equal(new[] { VoucherPdf.CutTitle, VoucherPdf.PlaceTitle }, pages.Select(p => p.Title));
        Assert.Equal(new[] { "KHOA" }, pages[0].Rows.Select(r => r.Material).Distinct());
        Assert.All(pages[0].Rows, r => Assert.NotNull(r.Dim));
        Assert.Equal(new[] { "CHI" }, pages[1].Rows.Select(r => r.Material).Distinct());
        using var pdf = new MemoryStream(); VoucherPdf.Generate(f.C, sx, pdf); Assert.True(pdf.Length > 1000);

        var tc = f.Iss.CreateIssueDraftCells(o, f.Place("CAT"), new[] { TC }, new[] { new IssueCell("AO", "110/56", 10) }, null, "PX2");
        Assert.Equal(new[] { VoucherPdf.PlaceTitle }, VoucherPdf.DetailPages(f.C, tc).Select(p => p.Title));   // không có NPL cắt dài: không in trang phiếu cắt
    }
}
