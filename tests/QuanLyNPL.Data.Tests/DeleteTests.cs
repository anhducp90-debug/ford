using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Xóa dữ liệu khai báo: xóa được khi chưa dùng (kèm dữ liệu con), chặn và nêu rõ khi đã dùng.</summary>
public class DeleteTests
{
    static DeleteService Del(Fixture f) => new(f.C);

    [Fact]
    public void Material_UnusedDeleted_UsedBlockedWithReason()
    {
        using var f = new Fixture();
        f.Cat.AddMaterial("NHAP_NHAM", "Nhập nhầm", "cái", f.Cust);
        Del(f).DeleteMaterial("NHAP_NHAM");
        Assert.DoesNotContain(new Queries(f.C).Materials(), m => m.Code == "NHAP_NHAM");
        f.Bom.AddVersion(f.Bom.CreateBom(f.VAo, BomType.ToCat), new DateTime(2026, 1, 1), new[] { new BomLineInput("VAI", "*", 1m) });
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("CHI", 5m) }));
        Assert.Contains("BOM", Assert.Throws<BusinessException>(() => Del(f).DeleteMaterial("VAI")).Message);
        Assert.Contains("phiếu kho", Assert.Throws<BusinessException>(() => Del(f).DeleteMaterial("CHI")).Message);
        Assert.Contains("Ngừng sử dụng", Assert.Throws<BusinessException>(() => Del(f).DeleteMaterial("CHI")).Message);
        var (n, kept) = Del(f).DeleteUnusedMaterials(f.Cust);       // KHOA chưa dùng → xóa; VAI, CHI giữ
        Assert.Equal(1, n); Assert.Equal(new[] { "CHI", "VAI" }, kept);
        Assert.Contains(new Queries(f.C).Audit(), a => a.Action == "Xóa");
    }

    [Fact]
    public void Product_WithoutOrders_DeletedWithVariantsAndBoms_GridThenDeletable()
    {
        using var f = new Fixture();
        f.Bom.AddVersion(f.Bom.CreateBom(f.VAo, BomType.ToCat), new DateTime(2026, 1, 1), new[] { new BomLineInput("VAI", "*", 1m) });
        f.Bom.AddVersion(f.Bom.CreateSetBom(f.Prod, BomType.DongGoi), new DateTime(2026, 1, 1), new[] { new BomLineInput("KHOA", "*", 1m) });
        Assert.Contains("mã hàng MH1", Assert.Throws<BusinessException>(() => Del(f).DeleteGrid(f.Grid)).Message);
        Del(f).DeleteProduct(f.Prod);
        Assert.Equal(0L, Db.Scalar(f.C, "SELECT COUNT(*) FROM bom_line"));
        Assert.Equal(0L, Db.Scalar(f.C, "SELECT COUNT(*) FROM variant"));
        Del(f).DeleteGrid(f.Grid);
        Assert.DoesNotContain(new Queries(f.C).Grids(), g => g.Id == f.Grid);
        Del(f).DeleteMaterial("VAI");                                  // BOM đã xóa → NPL hết bị dùng
    }

    [Fact]
    public void Product_Variant_Bom_UsedByOrder_Blocked_UnusedVersionDeletable()
    {
        using var f = new Fixture();
        var b = f.Bom.CreateBom(f.VAo, BomType.ToCat);
        var v1 = f.Bom.AddVersion(b, new DateTime(2026, 1, 1), new[] { new BomLineInput("VAI", "*", 1m) });
        f.Bom.AddVersion(f.Bom.CreateBom(f.VQuan, BomType.ToCat), new DateTime(2026, 1, 1), new[] { new BomLineInput("VAI", "*", 1m) });
        f.Orders.CreateOrder(f.Prod, "DH-01", new DateTime(2026, 2, 1), new[] { new OrderLine("110/56", 5) });
        var v2 = f.Bom.AddVersion(b, new DateTime(2026, 3, 1), new[] { new BomLineInput("VAI", "*", 1.2m) });   // sau ngày đơn: chưa đơn nào dùng
        Assert.Contains("DH-01", Assert.Throws<BusinessException>(() => Del(f).DeleteProduct(f.Prod)).Message);
        Assert.Contains("DH-01", Assert.Throws<BusinessException>(() => Del(f).DeleteVariant(f.VAo)).Message);
        Assert.Contains("DH-01", Assert.Throws<BusinessException>(() => Del(f).DeleteBom(b)).Message);
        Assert.Contains("DH-01", Assert.Throws<BusinessException>(() => Del(f).DeleteBomVersion(v1)).Message);
        Del(f).DeleteBomVersion(v2);
        Assert.Single(new Queries(f.C).BomVersions(b));
    }

    [Fact]
    public void Variant_Customer_Place()
    {
        using var f = new Fixture();
        f.Bom.AddVersion(f.Bom.CreateBom(f.VQuan, BomType.ToCat), new DateTime(2026, 1, 1), new[] { new BomLineInput("VAI", "*", 1m) });
        Del(f).DeleteVariant(f.VQuan);
        Assert.Single(new Queries(f.C).Variants(f.Prod));
        Assert.Contains("mã hàng", Assert.Throws<BusinessException>(() => Del(f).DeleteCustomer(f.Cust)).Message);
        var k2 = f.Cat.AddCustomer("KH2", "Khách 2");
        Del(f).DeleteCustomer(k2);
        Assert.DoesNotContain(new Queries(f.C).Customers(), x => x.Code == "KH2");
        var pl = f.Place("TO9");
        Del(f).DeletePlace(pl);
        var used = f.Place("TO1");
        f.Bom.AddVersion(f.Bom.CreateBom(f.VAo, BomType.ToCat), new DateTime(2026, 1, 1), new[] { new BomLineInput("VAI", "*", 1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH", new DateTime(2026, 2, 1), new[] { new OrderLine("110/56", 5) });
        f.Issue(o, "X1", "TO1", new[] { IssueScopes.ToCat }, null, ("110/56", 5));
        Assert.Contains("phiếu kho", Assert.Throws<BusinessException>(() => Del(f).DeletePlace(used)).Message);
    }
}
