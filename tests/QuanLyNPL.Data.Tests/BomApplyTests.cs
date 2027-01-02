using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Sửa BOM phải có tác dụng (mục 84, chủ dự án 01/2027: "điều chỉnh BOM thì hệ thống vẫn sử dụng BOM phiên bản cũ").</summary>
public class BomApplyTests
{
    const string TC = IssueScopes.ToCat;
    static BomLineInput L(string m, decimal u) => new(m, "*", u);

    static (Fixture f, long o, long[] bom, long to) Setup()
    {
        var f = new Fixture();
        var b = f.BomAll(new DateTime(2026, 1, 1), new[] { L("VAI", 1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 2, 1), new[] { new OrderLine("110/56", 10) });
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 100m), ("CHI", 100m) }));
        return (f, o, b, f.Place("TO1"));
    }

    /// <summary>Đơn lập SAU khi sửa BOM nhưng ngày đặt ghi lùi: vẫn phải dùng BOM mới nhất.</summary>
    [Fact]
    public void NewOrder_BackdatedOrderDate_UsesLatestBom()
    {
        var (f, _, bom, _) = Setup();
        f.AddVersionAll(bom, new DateTime(2026, 3, 1), new[] { L("VAI", 1.5m) });
        var o2 = f.Orders.CreateOrder(f.Prod, "DH2", new DateTime(2026, 2, 20), new[] { new OrderLine("110/56", 10) });
        Assert.Equal(30m, f.Orders.CalculateDemand(o2).TotalByMaterial["VAI"]);
    }
    static BomApplyService Svc(Fixture f) => new(f.C, f.Orders, f.Stock, f.Iss);

    [Fact]
    public void Outdated_ListsOpenOrdersOnOldBom_ClearsAfterApply()
    {
        var (f, o, bom, _) = Setup(); var s = Svc(f);
        Assert.Empty(s.Outdated());
        f.AddVersionAll(bom, new DateTime(2026, 3, 1), new[] { L("VAI", 1.5m) });
        var x = Assert.Single(s.Outdated(f.Prod));
        Assert.Equal((o, "DH1"), (x.OrderId, x.OrderNo));
        Assert.Contains("v1 → v2", x.Text);
        Assert.Equal(20m, f.Orders.CalculateDemand(o).TotalByMaterial["VAI"]);   // chưa áp dụng: đơn chưa đổi
        s.Apply(o);
        Assert.Equal(30m, f.Orders.CalculateDemand(o).TotalByMaterial["VAI"]);
        Assert.Empty(s.Outdated());
        var h = new OrderAdjustmentService(f.C, f.Orders, f.Stock).History(o);
        Assert.Contains("Áp dụng BOM mới", h.Last().Reason); Assert.Contains("v2", h.Last().BomSummary);
        Assert.Throws<BusinessException>(() => s.Apply(o));                     // đã mới nhất
    }

    [Fact]
    public void Outdated_IgnoresClosedOrders()
    {
        var (f, o, bom, _) = Setup();
        f.Orders.SetStatus(o, false);
        f.AddVersionAll(bom, new DateTime(2026, 3, 1), new[] { L("VAI", 1.5m) });
        Assert.Empty(Svc(f).Outdated());
    }

    /// <summary>Loại BOM khai thêm sau khi lập đơn (vd. Đóng gói) cũng là BOM mới của đơn.</summary>
    [Fact]
    public void Outdated_IncludesBomTypeAddedLater()
    {
        var (f, o, _, _) = Setup(); var s = Svc(f);
        f.Bom.AddVersion(f.Bom.CreateSetBom(f.Prod, BomType.DongGoi), new DateTime(2026, 3, 1), new[] { L("KHOA", 1m) });
        Assert.Contains("mới khai", Assert.Single(s.Outdated()).Text);
        s.Apply(o);
        Assert.Equal(10m, f.Orders.CalculateDemand(o).TotalByMaterial["KHOA"]);
    }

    /// <summary>Phiếu nháp của đơn tính lại theo BOM mới; thực cấp đã nhập giữ nguyên, NPL mới để trống.</summary>
    [Fact]
    public void Apply_RecalculatesDrafts_KeepsEnteredQuantity()
    {
        var (f, o, bom, to) = Setup(); var s = Svc(f);
        var d = f.Iss.CreateIssueDraftCells(o, to, new[] { TC }, new[] { new IssueCell("AO", "110/56", 10) }, null, "PX1");
        f.Iss.SetActual(d, "VAI", 12m);
        f.AddVersionAll(bom, new DateTime(2026, 3, 1), new[] { L("VAI", 1.5m), L("CHI", 0.2m) });
        Assert.Equal(1, s.Outdated().Single().Drafts);
        s.Apply(o);
        var lines = new Queries(f.C).DocLines(d).ToDictionary(l => l.Material);
        Assert.Equal((15m, 12m, true), (lines["VAI"].Suggested, lines["VAI"].Qty, lines["VAI"].Entered));
        Assert.Equal((2m, false), (lines["CHI"].Suggested, lines["CHI"].Entered));
        Assert.Equal(10m, IssueService.DocCells(f.C, d).Single().Qty);           // số sản phẩm của phiếu không đổi
    }

    /// <summary>Phiếu đã xác nhận không bị tính lại; phần còn lại theo BOM mới; số chiếc đặt của đơn không đổi.</summary>
    [Fact]
    public void Apply_DoesNotTouchConfirmedIssues_RemainingUsesNewBom()
    {
        var (f, o, bom, to) = Setup(); var s = Svc(f);
        var d1 = f.Iss.CreateIssueDraftCells(o, to, new[] { TC }, new[] { new IssueCell("AO", "110/56", 10) }, null, "PX1");
        f.Iss.SetActual(d1, "VAI", 10m); f.Stock.Confirm(d1);
        f.AddVersionAll(bom, new DateTime(2026, 3, 1), new[] { L("VAI", 1.5m) });
        s.Apply(o);
        Assert.Equal(10m, new Queries(f.C).DocLines(d1).Single().Qty); Assert.Equal(0m, f.Closing(o, "VAI"));
        var d2 = f.Iss.CreateIssueDraftCells(o, to, new[] { TC }, new[] { new IssueCell("QUAN", "110/56", 10) }, null, "PX2");
        Assert.Equal(15m, new Queries(f.C).DocLines(d2).Single().Suggested);
    }

    /// <summary>BOM mới thiếu định mức cho size của đơn: không áp dụng, đơn giữ nguyên BOM cũ (R8).</summary>
    [Fact]
    public void Apply_IncompleteNewBom_RefusesAndKeepsOrder()
    {
        var (f, o, bom, _) = Setup(); var s = Svc(f);
        f.AddVersionAll(bom, new DateTime(2026, 3, 1), new[] { new BomLineInput("VAI", "120/60", 1.5m) });
        Assert.ThrowsAny<BusinessException>(() => s.Apply(o));
        Assert.Equal(20m, f.Orders.CalculateDemand(o).TotalByMaterial["VAI"]);
    }
}
