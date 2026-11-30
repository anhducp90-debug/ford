using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Luồng xóa đầy đủ: đơn hàng (kèm phiếu), phiếu nhập, kiểm kê, dọn khách hàng / mã hàng – để xóa được dữ liệu khai báo.</summary>
public class DeleteFlowTests
{
    static DeleteService Del(Fixture f) => new(f.C);

    static long Setup(Fixture f)
    {
        f.Bom.AddVersion(f.Bom.CreateBom(f.VAo, BomType.ToCat), new DateTime(2026, 1, 1), new[] { new BomLineInput("VAI", "*", 1m) });
        f.Bom.AddVersion(f.Bom.CreateBom(f.VQuan, BomType.ToCat), new DateTime(2026, 1, 1), new[] { new BomLineInput("VAI", "*", 1m) });
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 100m), ("CHI", 10m) }));
        return f.Orders.CreateOrder(f.Prod, "DH-01", new DateTime(2026, 2, 1), new[] { new OrderLine("110/56", 10) });
    }

    [Fact]
    public void Order_NoConfirmedDocs_DeletedWithDrafts()
    {
        using var f = new Fixture();
        var o = Setup(f);
        f.Issue(o, "X1", "TO1", new[] { IssueScopes.ToCat }, null, ("110/56", 5));   // phiếu nháp
        Del(f).DeleteOrder(o);
        Assert.Empty(new Queries(f.C).Orders(status: null));
        Assert.Empty(new Queries(f.C).Docs("OUT"));
        Del(f).DeleteProduct(f.Prod);                                                    // trước đây bị chặn vì có đơn
    }

    [Fact]
    public void Order_WithConfirmedDocs_NeedsForce_StockRestored()
    {
        using var f = new Fixture();
        var o = Setup(f);
        var d = f.Issue(o, "X1", "TO1", new[] { IssueScopes.ToCat }, null, ("110/56", 10));
        f.Iss.FillActualFromSuggested(d); f.Stock.Confirm(d);
        Assert.Equal(80m, f.Stock.OnHand("VAI"));
        var ex = Assert.Throws<ConfirmedDocsException>(() => Del(f).DeleteOrder(o));
        Assert.Equal(1, ex.Count);
        Del(f).DeleteOrder(o, true, "Dữ liệu chạy thử");
        Assert.Equal(100m, f.Stock.OnHand("VAI"));                                     // tồn hoàn lại
        Assert.Single(new Queries(f.C).Docs("IN"));                                     // phiếu nhập giữ nguyên
        Assert.Equal(0L, Db.Scalar(f.C, "SELECT COUNT(*) FROM carry_ledger"));
        Del(f).DeleteProduct(f.Prod);
    }

    [Fact]
    public void Receipt_DeleteBlockedIfStockUsed_OkAfterOrderDeleted_ThenMaterialAndCustomer()
    {
        using var f = new Fixture();
        var o = Setup(f);
        var d = f.Issue(o, "X1", "TO1", new[] { IssueScopes.ToCat }, null, ("110/56", 10));
        f.Iss.FillActualFromSuggested(d); f.Stock.Confirm(d);
        var receipt = new Queries(f.C).Docs("IN").Single().Id;
        Assert.Contains("tồn âm", Assert.Throws<BusinessException>(() => Del(f).DeleteDoc(receipt)).Message);
        Assert.Contains("thuộc đơn hàng", Assert.Throws<BusinessException>(() => Del(f).DeleteDoc(d)).Message);
        Del(f).DeleteOrder(o, true, "thử");
        Del(f).DeleteDoc(receipt, "thử");
        Assert.Equal(0m, f.Stock.OnHand("VAI"));
        Del(f).DeleteProduct(f.Prod);
        Del(f).DeleteMaterial("VAI");
    }

    [Fact]
    public void Count_And_CustomerTransfer_Deletable()
    {
        using var f = new Fixture();
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("CHI", 10m) }));
        var cnt = new StockCountService(f.C, f.Stock).Create("KK1", new[] { ("CHI", 9m) }, "kiểm kê");
        new StockCountService(f.C, f.Stock).Confirm(cnt);
        Del(f).DeleteCount(cnt);
        Assert.Empty(new Queries(f.C).Counts());
    }

    [Fact]
    public void PurgeCustomer_RemovesEverything_OtherCustomerUntouched()
    {
        using var f = new Fixture();
        var o = Setup(f);
        var d = f.Issue(o, "X1", "TO1", new[] { IssueScopes.ToCat }, null, ("110/56", 10));
        f.Iss.FillActualFromSuggested(d); f.Stock.Confirm(d);
        var cnt = new StockCountService(f.C, f.Stock).Create("KK1", new[] { ("CHI", 9m) }, "kiểm kê");
        var k2 = f.Cat.AddCustomer("KH2", "Khách 2"); f.Cat.AddMaterial("K2-VAI", "Vải KH2", "m", k2);
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N2", new[] { ("K2-VAI", 7m) }, customerId: k2));
        var info = Del(f).CustomerPurgeInfo(f.Cust);
        Assert.Equal((1, 1, 1), (info.Orders, info.Products, info.Counts));
        Assert.Empty(info.Blocks);
        Del(f).PurgeCustomer(f.Cust, "dọn dữ liệu thử");
        var q = new Queries(f.C);
        Assert.DoesNotContain(q.Customers(), c => c.Code == "KH1");
        Assert.Empty(q.Products()); Assert.Empty(q.Orders(status: null)); Assert.Empty(q.Counts());
        Assert.Equal(new[] { "K2-VAI" }, q.Materials().Select(m => m.Code));
        Assert.Equal(7m, f.Stock.OnHand("K2-VAI"));
    }

    [Fact]
    public void PurgeProduct_DeletesOrdersAndProduct()
    {
        using var f = new Fixture();
        var o = Setup(f);
        var d = f.Issue(o, "X1", "TO1", new[] { IssueScopes.ToCat }, null, ("110/56", 10));
        f.Iss.FillActualFromSuggested(d); f.Stock.Confirm(d);
        Del(f).PurgeProduct(f.Prod, "thử");
        Assert.Empty(new Queries(f.C).Products());
        Assert.Equal(100m, f.Stock.OnHand("VAI"));
        Del(f).DeleteGrid(f.Grid);
    }
}
