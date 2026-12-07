using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>
/// Giảm đơn sau khi đã cấp (audit N1, C3) và quyết toán khi có phiếu hủy (audit C1):
/// NPL của phần đã cấp vượt số lượng đơn thành dư của nơi nhận, phải trả kho / điều chuyển trước khi đóng đơn;
/// cặp phiếu gốc + phiếu đảo không cộng vào "Đã cấp" / "Trả".
/// </summary>
public class OverOrderTests
{
    static readonly string[] T = { IssueScopes.ToCat };
    static readonly string[] V = { "AO", "QUAN" };
    static OrderLine[] S(decimal n) => new[] { new OrderLine("110/56", n) };

    static (Fixture f, long o) Setup()
    {
        var f = new Fixture();
        f.BomAll(new DateTime(2026, 1, 1), new[] { new BomLineInput("VAI", "*", 1m) });   // 1 bộ = áo + quần = 2 m
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 2, 1), S(10));
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 100m) }));
        return (f, o);
    }
    static OrderAdjustmentService Adj(Fixture f) => new(f.C, f.Orders, f.Stock);

    [Fact]
    public void ReduceBelowIssued_BecomesPlaceSurplus_BlocksClose_UntilReturned()
    {
        var (f, o) = Setup();
        var cat = f.Place("CAT");
        f.Iss.IssueNow(o, cat, T, V, S(10), "X1");                        // 20 m
        Adj(f).Apply(o, S(6), "Khách giảm còn 6 bộ");                     // vượt 4 bộ = 8 m

        var s = f.Iss.Settlement(o).Single(x => x.PlaceId == cat && x.Material == "VAI");
        Assert.Equal(12m, s.Demand);
        Assert.Equal(8m, s.OverOrder);
        Assert.Equal(8m, s.Due);
        Assert.Equal("Dư (vượt đơn)", s.Conclusion);
        Assert.Equal(8m, f.Closing(o, "VAI", "CAT"));                     // sổ cân đối cùng số → trừ vào lần cấp sau, điều chuyển được

        var ex = Assert.Throws<BusinessException>(() => f.Iss.CloseOrder(o, allowShortage: true));
        Assert.Contains("dư 8", ex.Message);

        f.Iss.ReturnSurplus(o, cat, "R1");
        Assert.Equal(88m, f.Stock.OnHand("VAI"));
        Assert.Equal(0m, f.Closing(o, "VAI", "CAT"));
        f.Iss.CloseOrder(o, allowShortage: true);
        Assert.Equal("CLOSED", new Queries(f.C).Orders().Single(x => x.Id == o).Status);
    }

    [Fact]
    public void Reconcile_IsIdempotent_AndFollowsLaterChanges()
    {
        var (f, o) = Setup();
        var cat = f.Place("CAT");
        f.Iss.IssueNow(o, cat, T, V, S(5), "X1");
        var x2 = f.Iss.IssueNow(o, cat, T, V, S(5), "X2");
        Adj(f).Apply(o, S(6), "Giảm");
        f.Iss.ReconcileOverOrder(o); f.Iss.ReconcileOverOrder(o);         // gọi lại không ghi trùng
        Assert.Equal(8m, f.Iss.Settlement(o).Single(x => x.PlaceId == cat).Due);

        f.Stock.Reverse(x2, "Cấp nhầm", "H1");                           // còn cấp 5 < 6: hết phần vượt
        var s = f.Iss.Settlement(o).Single(x => x.PlaceId == cat);
        Assert.Equal(0m, s.OverOrder);
        Assert.Equal(0m, s.Balance);
        Assert.Equal(0m, f.Closing(o, "VAI", "CAT"));

        Adj(f).Apply(o, S(10), "Khách tăng lại");                         // tăng lại: không còn gì phải trả
        Assert.Equal(0m, f.Iss.Settlement(o).Single(x => x.PlaceId == cat).Balance);
    }

    [Fact]
    public void OverIssueWithReason_IsNotSurplus()
    {
        var (f, o) = Setup();
        var cat = f.Place("CAT");
        var d = f.Iss.CreateIssueDraft(o, cat, T, V, S(12), "X1", overReason: "Khách đặt thêm 2 bộ mẫu");
        f.Iss.FillActualFromSuggested(d); f.Stock.Confirm(d);
        f.Iss.ReconcileOverOrder(o);
        var s = f.Iss.Settlement(o).Single(x => x.PlaceId == cat);
        Assert.Equal(0m, s.OverOrder);
        Assert.Equal(0m, s.Due);
    }

    [Fact]
    public void Integrity_ReducedOrder_IsWarningNotError()
    {
        var (f, o) = Setup();
        f.Iss.IssueNow(o, f.Place("CAT"), T, V, S(10), "X1");
        Adj(f).Apply(o, S(6), "Giảm");
        var res = new IntegrityService(f.C).Run().Where(i => i.Area == "Đơn hàng").ToList();
        Assert.DoesNotContain(res, i => i.Level == "Lỗi");
        Assert.Contains(res, i => i.Level == "Cảnh báo" && i.Message.Contains("giảm đơn"));
    }

    [Fact]
    public void Settlement_CancelledIssue_NotCountedInIssuedOrReturned()
    {
        var (f, o) = Setup();
        var cat = f.Place("CAT");
        var x1 = f.Iss.IssueNow(o, cat, T, V, S(4), "X1");
        f.Stock.Reverse(x1, "Cấp nhầm tổ", "H1");
        f.Iss.IssueNow(o, cat, T, V, S(4), "X2");
        var s = f.Iss.Settlement(o).Single(x => x.PlaceId == cat);
        Assert.Equal(8m, s.Issued);
        Assert.Equal(0m, s.Returned);
        Assert.Equal(8m, s.Demand);
        Assert.Equal(0m, s.Balance);
        var rep = new ReportService(f.C, f.Orders, f.Stock).SettlementReport(o);
        Assert.Contains(rep.Filters, x => x.StartsWith("Khách đã giao") && x.Contains("VAI"));   // quyết toán có tổng khách đã giao + tồn còn
        Assert.Contains(rep.Filters, x => x.StartsWith("Kết luận: NPL các nơi nhận đã cân đối") && x.Contains("chưa cấp hết"));   // đơn còn chưa cấp hết → không ghi "đã cân đối đủ"
    }
}

/// <summary>Tổng quan (OrderPulse) dùng đúng số của màn chi tiết: tổ dư sau giảm đơn, số bộ tối đa, thiếu NPL.</summary>
public class OrderPulseTests
{
    [Fact]
    public void Pulse_ShowsSurplusAfterReduction_AndMatchesDetailScreens()
    {
        var f = new Fixture();
        f.BomAll(new DateTime(2026, 1, 1), new[] { new BomLineInput("VAI", "*", 1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 2, 1), new[] { new OrderLine("110/56", 10) });
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 15m) }));   // cần 20, có 15 → thiếu 5, may tối đa 7 bộ
        var reports = new ReportService(f.C, f.Orders, f.Stock);
        var pulse = new OrderPulseService(f.C, f.Orders, f.Stock, f.Iss, reports);
        var p = pulse.Load(null, DateTime.Today.AddDays(-30), DateTime.Today);
        var row = p.Orders.Single();
        Assert.Equal(1, row.ShortMaterials);
        Assert.Equal(reports.MaxSets(o).Summary.MaxSets, row.MaxSets);
        Assert.Equal(7m, row.MaxSets);

        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N2", new[] { ("VAI", 10m) }));
        f.Iss.IssueNow(o, f.Place("CAT"), new[] { IssueScopes.ToCat }, new[] { "AO", "QUAN" }, new[] { new OrderLine("110/56", 10) }, "X1");
        new OrderAdjustmentService(f.C, f.Orders, f.Stock).Apply(o, new[] { new OrderLine("110/56", 6) }, "Giảm");
        p = pulse.Load(null, DateTime.Today.AddDays(-30), DateTime.Today);
        Assert.Equal(1, p.PlacesSurplus);
        Assert.Equal("Tổ đang dư NPL", p.Orders.Single().Status);
        Assert.Contains(p.Places, x => !x.Short && x.Text.Contains("VAI 8"));
    }
}
