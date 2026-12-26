using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Mục 82: chọn đơn cần sản xuất để tính đáp ứng nhiều đơn của một khách.</summary>
public class PlanCheckTests
{
    static readonly DateTime D0 = new(2026, 1, 1);
    /// <summary>3 đơn cùng dùng VAI: A cần 40 (hạn sớm), B cần 60, C cần 100 (hạn muộn); tồn 70.</summary>
    static (long a, long b, long c) Setup(Fixture f)
    {
        f.BomAll(D0, new[] { new BomLineInput("VAI", "*", 1m) });
        long O(string no, int sets, int due) => f.Orders.CreateOrder(f.Prod, no, D0, new[] { new OrderLine("110/56", sets) }, D0.AddDays(due));
        var c = O("C", 50, 90); var a = O("A", 20, 10); var b = O("B", 30, 20);
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "NK1", new[] { ("VAI", 70m) }));
        return (a, b, c);
    }
    static ReportService Rep(Fixture f) => new(f.C, f.Orders, f.Stock);

    [Fact]
    public void AllOrdersCounted_ByDefault_EarlierDueFirst()
    {
        using var f = new Fixture(); Setup(f);
        var p = Rep(f).PlanCheck(f.Cust);
        Assert.Equal(new[] { "A", "B", "C" }, p.Orders.Select(o => o.No));
        Assert.All(p.Orders, o => Assert.True(o.On));
        var r = Assert.Single(p.Rows);
        Assert.Equal((70m, 200m, -130m), (r.Free, r.Need, r.Balance!.Value));
        Assert.Equal(new[] { 0m, 30m, 100m }, p.Orders.Select(o => r.Cells[o.Id].Short));
        Assert.Equal(new[] { 0, 1, 1 }, p.Orders.Select(o => o.ShortCount));
    }

    [Fact]
    public void ExcludedOrder_NotCounted_AnywhereCombined_AndRemembered()
    {
        using var f = new Fixture(); var (a, b, c) = Setup(f);
        f.Orders.SetPlanned(c, false);
        var rep = Rep(f); var p = rep.PlanCheck(f.Cust);
        var r = Assert.Single(p.Rows);
        Assert.Equal((100m, -30m), (r.Need, r.Balance!.Value));
        Assert.False(p.Orders.Single(o => o.Id == c).On);
        Assert.False(r.Cells.ContainsKey(c));
        Assert.Equal(30m, rep.CrossOrderShortage(a).Single().Short);
        Assert.Equal(new[] { "B" }, rep.CrossOrderShortage(a).Single().OtherOrders);
        Assert.Equal((100m, (decimal?)-30m), rep.OpenNeedBalance()["VAI"]);
        var cur = rep.CurrentStock(); var vai = cur.Rows.Single(x => (string)x[0]! == "VAI");
        Assert.Equal(-30m, vai[^1]);
        Assert.Contains(cur.Filters, x => x.Contains("Không tính") && x.Contains("C"));
        var pulse = new OrderPulseService(f.C, f.Orders, f.Stock, f.Iss, rep).Load(null, D0, D0.AddYears(1));
        Assert.Equal(30m, pulse.ShortMaterials.Single(m => m.Code == "VAI").ShortCombined);
        // xem riêng đơn đã bỏ tích: vẫn thấy nếu làm đơn này thì thiếu bao nhiêu
        Assert.Equal(130m, rep.CrossOrderShortage(c).Single().Short);
        // tích lại
        f.Orders.SetPlanned(c, true);
        Assert.Equal(-130m, rep.PlanCheck(f.Cust).Rows.Single().Balance);
    }

    /// <summary>Bỏ tích đơn không được biến NPL của đơn đó thành "thừa, trả khách".</summary>
    [Fact]
    public void ExcludedOrder_StockNotReportedAsIdle()
    {
        using var f = new Fixture(); var (a, b, c) = Setup(f);
        f.Orders.SetPlanned(b, false); f.Orders.SetPlanned(c, false);
        Assert.Equal(30m, Rep(f).PlanCheck(f.Cust).Rows.Single().Balance);
        Assert.DoesNotContain(new WorkflowService(f.C, f.Orders, f.Stock, f.Iss).Todos(), t => t.Group == WorkflowService.IdleGroup);
    }

    [Fact]
    public void ExcludedOrder_ReservationStillHeld()
    {
        using var f = new Fixture(); var (a, b, c) = Setup(f);
        f.Stock.Reserve(c, "VAI", 50m); f.Orders.SetPlanned(c, false);
        var rep = Rep(f); var p = rep.PlanCheck(f.Cust); var r = p.Rows.Single();
        Assert.Equal((20m, 100m, -80m), (r.Free, r.Need, r.Balance!.Value));
        Assert.Contains("VAI 50", p.Orders.Single(o => o.Id == c).HeldText);
        Assert.Equal(-80m, rep.OpenNeedBalance()["VAI"].Balance);
        Assert.Equal(-80m, rep.CurrentStock().Rows.Single(x => (string)x[0]! == "VAI")[^1]);
        Assert.Equal(80m, rep.CrossOrderShortage(a).Single().Short);
    }

    /// <summary>Đơn hạn muộn đã giữ kho thì phần giữ thuộc về đơn đó, không chia cho đơn hạn sớm.</summary>
    [Fact]
    public void ReservationOfLaterOrder_IsRespected()
    {
        using var f = new Fixture(); var (a, b, c) = Setup(f);
        f.Stock.Reserve(c, "VAI", 50m);
        var p = Rep(f).PlanCheck(f.Cust); var r = p.Rows.Single();
        Assert.Equal((20m, 60m, 50m), (r.Cells[a].Short, r.Cells[b].Short, r.Cells[c].Short));
        Assert.Equal(-r.Balance!.Value, r.Cells.Values.Sum(x => x.Short));
        Assert.Equal(20m, Rep(f).CrossOrderShortage(a).Single().ShortByDue);
    }

    [Fact]
    public void IssueDraft_TicksOrderAgain()
    {
        using var f = new Fixture(); var (a, b, c) = Setup(f);
        f.Orders.SetPlanned(a, false);
        f.Stock.CreateDraft("OUT", "PX1", new[] { ("VAI", 5m) }, a);
        Assert.True(Rep(f).PlanCheck(f.Cust).Orders.Single(o => o.Id == a).On);
    }

    [Fact]
    public void ExportTable_ListsExcludedOrders_AndShortPerOrder()
    {
        using var f = new Fixture(); var (a, b, c) = Setup(f);
        f.Orders.SetPlanned(c, false);
        var t = Rep(f).PlanTable(f.Cust);
        Assert.Contains(t.Filters, x => x.StartsWith("Không tính") && x.Contains("C"));
        var row = t.Rows.Single();
        Assert.Equal(100m, t.Val(row, "Tổng còn cần")); Assert.Equal(-30m, t.Val(row, "Thừa / thiếu"));
        Assert.Equal(60m, t.Val(row, "B còn cần")); Assert.Equal(30m, t.Val(row, "B thiếu"));
        Assert.DoesNotContain(t.Headers, h => h.StartsWith("C "));
    }

    [Fact]
    public void ExcludedOrder_WithoutBom_DoesNotBlockConclusion()
    {
        using var f = new Fixture(); var (a, b, c) = Setup(f);
        var p2 = f.Cat.AddProduct(f.Cust, "MH2", "Áo", f.Grid); var v2 = f.Cat.AddVariant(p2, "AO2", "Áo", "Áo", 1);
        f.Bom.AddVersion(f.Bom.CreateBom(v2, BomType.ToCat), D0, new[] { new BomLineInput("VAI", "110/60", 1m) });   // thiếu định mức size 110/56
        var bad = f.Orders.CreateOrder(p2, "X", D0, new[] { new OrderLine("110/56", 5) }, D0.AddDays(5));
        Assert.Null(Rep(f).PlanCheck(f.Cust).Rows.Single().Balance);          // còn tính thì không kết luận
        f.Orders.SetPlanned(bad, false);
        Assert.Equal(-130m, Rep(f).PlanCheck(f.Cust).Rows.Single().Balance);
    }
}
