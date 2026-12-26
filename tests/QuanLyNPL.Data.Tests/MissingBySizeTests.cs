using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>
/// Bản 2.6.0: thiếu BOM ở một size chỉ cảnh báo / chặn khi size đó được đặt hoặc được cấp;
/// BOM Tổ cắt và Đóng gói không bắt buộc.
/// </summary>
public class MissingBySizeTests
{
    static readonly string[] All = { IssueScopes.ToCat, IssueScopes.SanXuat, IssueScopes.DongGoi };

    /// <summary>BOM Sản xuất áo + quần, định mức chỉ cho chiều cao 56 (size 110/60, 120/60 thiếu).</summary>
    static (Fixture f, long o) Setup(params (string size, decimal sets)[] order)
    {
        var f = new Fixture();
        foreach (var v in new[] { f.VAo, f.VQuan })
            f.Bom.AddVersion(f.Bom.CreateBom(v, BomType.SanXuat), new DateTime(2026, 1, 1), new[] { new BomLineInput("VAI", "C:56", 1m) });
        f.Bom.CreateBom(f.VAo, BomType.ToCat);                 // BOM Tổ cắt tạo nhưng chưa có phiên bản = không dùng
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 2, 1), order.Select(x => new OrderLine(x.size, x.sets)).ToArray());
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 1000m) }));
        return (f, o);
    }

    [Fact]
    public void Issue_SizeWithBom_Passes_EvenIfOtherOrderSizeMissing()
    {
        var (f, o) = Setup(("110/56", 10), ("110/60", 5));
        // Tích cả 3 loại BOM: Tổ cắt (chưa có phiên bản) và Đóng gói (không có) được bỏ qua
        var d = f.Issue(o, "X1", "TO1", All, null, ("110/56", 10m));
        Assert.Equal(20m, Db.D((string)Db.Scalar(f.C, "SELECT qty_suggested FROM stock_doc_line WHERE doc_id=" + d)!));
    }

    [Fact]
    public void Issue_SizeMissingBom_Blocked_AndReportedBySize()
    {
        var (f, o) = Setup(("110/56", 10), ("110/60", 5));
        var miss = f.Iss.MissingBySize(o, All, new[] { "AO", "QUAN" });
        Assert.Equal(new[] { "110/60" }, miss.Keys.ToArray());
        var ex = Assert.Throws<BusinessException>(() => f.Issue(o, "X1", "TO1", All, null, ("110/60", 5m)));
        Assert.Contains("110/60", ex.Message);
        Assert.DoesNotContain("Tổ cắt", ex.Message);
        Assert.DoesNotContain("Đóng gói", ex.Message);
    }

    [Fact]
    public void Order_MissingBySize_OnlySizesWithoutBom_NoOptionalTypeWarnings()
    {
        var (f, o) = Setup(("110/56", 10));
        var snap = f.Orders.BuildSnapshot(f.Prod, new DateTime(2026, 2, 1));
        var miss = OrderService.MissingBySize(snap, new[] { "110/56", "110/60", "120/60" });
        Assert.Equal(new[] { "110/60", "120/60" }, miss.Keys.OrderBy(x => x).ToArray());
        Assert.Empty(OrderService.GlobalBomIssues(snap));
        // Đơn chỉ đặt size có BOM: đủ dữ liệu, không cảnh báo gì về Tổ cắt / Đóng gói
        Assert.True(f.Orders.CalculateDemand(o).IsComplete);
    }

    [Fact]
    public void ZeroSetSize_NotWarned()
    {
        var (f, _) = Setup(("110/56", 10));
        var snap = f.Orders.BuildSnapshot(f.Prod, new DateTime(2026, 2, 1));
        var r = OrderService.Calculate(snap, new[] { new OrderLine("110/56", 10), new OrderLine("110/60", 0) });
        Assert.Empty(r.Issues);
    }

    [Fact]
    public void OnlyOptionalTypeTicked_NoBom_ClearMessage()
    {
        var (f, o) = Setup(("110/56", 10));
        var ex = Assert.Throws<BusinessException>(() => f.Issue(o, "X1", "TO1", new[] { IssueScopes.DongGoi }, null, ("110/56", 10m)));
        Assert.Contains("không có BOM Đóng gói", ex.Message);
    }

    [Fact]
    public void SanXuat_StillRequired()
    {
        using var f = new Fixture();
        f.Bom.AddVersion(f.Bom.CreateBom(f.VAo, BomType.SanXuat), new DateTime(2026, 1, 1), new[] { new BomLineInput("VAI", "*", 1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 2, 1), new[] { new OrderLine("110/56", 10) });
        // Quần chưa có BOM Sản xuất → chặn khi cấp quần, báo rõ
        var ex = Assert.Throws<BusinessException>(() => f.Issue(o, "X1", "TO1", new[] { IssueScopes.SanXuat }, new[] { "QUAN" }, ("110/56", 10m)));
        Assert.Contains("QUAN", ex.Message);
    }
}
