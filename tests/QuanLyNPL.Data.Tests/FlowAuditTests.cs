using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>
/// Audit luồng vận hành (12/2026): màn Việc cần làm phải báo đúng việc thủ kho cần làm theo thực tế xưởng –
/// đơn quá hạn / sắp đến hạn giao mà chưa cấp đủ, không giục đóng đơn khi thành phẩm còn đang làm / chưa xuất,
/// việc gấp của kho thành phẩm hiện đúng lý do gấp.
/// </summary>
public class FlowAuditTests
{
    const string A = "110/56";
    const string SX = IssueScopes.SanXuat;

    static (Fixture f, long o) Setup(DateTime due, decimal sets = 10)
    {
        var f = new Fixture(); var d0 = new DateTime(2026, 1, 1);
        f.Bom.AddVersion(f.Bom.CreateBom(f.VAo, BomType.SanXuat), d0, new[] { new BomLineInput("VAI", "*", 1m) });
        f.Bom.AddVersion(f.Bom.CreateBom(f.VQuan, BomType.SanXuat), d0, new[] { new BomLineInput("VAI", "*", 1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", DateTime.Today.AddDays(-20), new[] { new OrderLine(A, sets) }, due);
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "NK1", new[] { ("VAI", 1000m) }));
        return (f, o);
    }
    static WorkflowService Wf(Fixture f) => new(f.C, f.Orders, f.Stock, f.Iss);
    static FinishedGoodsService Fg(Fixture f) => new(f.C, f.Orders, f.Iss);

    [Fact]
    public void OverdueOrder_NothingIssued_IsUrgentTodo_WithIssueAction()
    {   // đơn quá hạn giao mà chưa cấp gì: việc gấp nhất của kho – trước đây Việc cần làm không báo (Tiến độ đóng gói bỏ qua đơn chưa có thành phẩm)
        var (f, o) = Setup(DateTime.Today.AddDays(-2));
        var t = Assert.Single(Wf(f).Todos(), x => x.Group == "Hạn giao" && x.OrderId == o);
        Assert.Equal("bad", t.Severity);
        Assert.Equal("issue", t.Target);
        Assert.Contains("quá hạn", t.Title);
        Assert.Contains("chưa cấp đủ", t.Title); Assert.Contains("Sản xuất: chưa cấp", t.Detail);
    }

    [Fact]
    public void DueSoon_NotFullyIssued_IsTodo_ButNotWhenFarOrFullyIssued()
    {
        var (f, o) = Setup(DateTime.Today.AddDays(2));
        f.Iss.IssueNowCells(o, f.Place("MAY1"), new[] { SX }, new[] { new IssueCell("AO", A, 10) }, null, "PX1");   // mới cấp áo
        var t = Assert.Single(Wf(f).Todos(), x => x.Group == "Hạn giao" && x.OrderId == o);
        Assert.Equal("warn", t.Severity);
        Assert.Contains("Sản xuất: 50%", t.Detail);
        f.Iss.IssueNowCells(o, f.Place("MAY2"), new[] { SX }, new[] { new IssueCell("QUAN", A, 10) }, null, "PX2");
        Assert.DoesNotContain(Wf(f).Todos(), x => x.Group == "Hạn giao");                              // cấp đủ: phần còn lại là việc của kho thành phẩm
        var (g, o2) = Setup(DateTime.Today.AddDays(30));
        Assert.DoesNotContain(Wf(g).Todos(), x => x.Group == "Hạn giao" && x.OrderId == o2);          // còn xa hạn: không làm ồn
    }

    [Fact]
    public void ReadyToClose_WaitsForFinishedGoods_WhenOrderUsesFgStore()
    {   // đã cấp đủ NPL, tổ cân đối, nhưng thành phẩm còn đang may / còn trong kho chưa xuất → chưa phải lúc đóng đơn
        var (f, o) = Setup(DateTime.Today.AddDays(30));
        var may = f.Place("MAY1");
        f.Iss.IssueNowCells(o, may, new[] { SX }, new[] { new IssueCell("AO", A, 10), new IssueCell("QUAN", A, 10) }, null, "PX1");
        var fg = Fg(f);
        fg.Receive(o, may, new[] { new FgLineInput("AO", A, 4), new FgLineInput("QUAN", A, 4) }, "NTP1");           // tổ mới nộp 4 bộ
        Assert.DoesNotContain(Wf(f).Todos(), x => x.Target == "settle" && x.OrderId == o);
        Assert.NotEqual("active", Wf(f).Stages(o).Single(s => s.Name == "Đóng đơn").State);
        fg.Receive(o, may, new[] { new FgLineInput("AO", A, 6), new FgLineInput("QUAN", A, 6) }, "NTP2");           // nộp đủ nhưng còn trong kho
        Assert.DoesNotContain(Wf(f).Todos(), x => x.Target == "settle" && x.OrderId == o);
        fg.ShipRows(o, "XTP1", Array.Empty<FgShipRow>(), new[] { new FgSizeSets(A, 10) }, "Giao lẻ");               // xuất hết cho khách
        Assert.Contains(Wf(f).Todos(), x => x.Target == "settle" && x.OrderId == o);
        Assert.Equal("active", Wf(f).Stages(o).Single(s => s.Name == "Đóng đơn").State);
    }

    [Fact]
    public void FgProgress_UrgentProblemListedFirst()
    {   // việc gấp (quá hạn) phải là dòng đầu – màn Việc cần làm lấy dòng đầu làm tiêu đề
        var (f, o) = Setup(DateTime.Today.AddDays(-1));
        var may = f.Place("MAY1");
        f.Iss.IssueNowCells(o, may, new[] { SX }, new[] { new IssueCell("AO", A, 10), new IssueCell("QUAN", A, 10) }, null, "PX1");
        Fg(f).Receive(o, may, new[] { new FgLineInput("AO", A, 2), new FgLineInput("QUAN", A, 2) }, "NTP1");
        var p = Fg(f).Progress().Single(x => x.OrderId == o);
        Assert.Equal("bad", p.Severity);
        Assert.StartsWith("Quá hạn", p.Problems[0]);
        Assert.Contains(p.Problems, x => x.StartsWith("Chờ nhập"));
    }
}
