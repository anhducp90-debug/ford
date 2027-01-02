using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Chặng 4 "Cấp phát" ở Chi tiết đơn (chủ dự án 01/2027: "đã làm lệnh cấp phát cho tổ nhưng mục 4 hiện Đã cấp 0%").</summary>
public class IssueStageTests
{
    static OrderStage Stage(Fixture f, long o) => new WorkflowService(f.C, f.Orders, f.Stock, f.Iss).Stages(o).Single(s => s.Name == "Cấp phát");

    static (Fixture f, long o) Setup(decimal sets)
    {
        var f = new Fixture(); f.BomAll(new DateTime(2026, 1, 1), new[] { new BomLineInput("VAI", "*", 1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 2, 1), new[] { new OrderLine("110/56", sets) });
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 100000m) }));
        return (f, o);
    }

    /// <summary>Phiếu mới lập nháp: nói rõ chưa xuất kho, phiếu nào của tổ nào đang chờ, bao nhiêu sản phẩm – không chỉ "Đã cấp 0%".</summary>
    [Fact]
    public void Draft_SaysWaitingForConfirm_NotJustZeroPercent()
    {
        var (f, o) = Setup(10);
        var id = f.Iss.CreateIssueDraftCells(o, f.Place("TO1"), new[] { IssueScopes.ToCat }, new[] { new IssueCell("AO", "110/56", 10) }, null, "PX-1");
        var s = Stage(f, o);
        Assert.Equal("active", s.State); Assert.Equal("Tổ cắt: chưa cấp (PX-1 chờ xác nhận)", s.Detail);
        Assert.Equal("issue-draft", s.Action); Assert.Equal(id, s.DocId);
        f.Iss.FillActualFromSuggested(id); f.Stock.Confirm(id);
        s = Stage(f, o);
        Assert.Equal("Tổ cắt: 50%", s.Detail); Assert.Equal("issue", s.Action); Assert.Null(s.DocId);
    }

    /// <summary>Đơn lớn, đợt đầu cấp ít: dưới 1% vẫn phải thấy là đã cấp.</summary>
    [Fact]
    public void SmallFirstIssue_IsNotShownAsZero()
    {
        var (f, o) = Setup(5000);
        f.Iss.IssueNowCells(o, f.Place("TO1"), new[] { IssueScopes.ToCat }, new[] { new IssueCell("AO", "110/56", 40) }, null, "PX-1");   // 40 / 10.000
        Assert.Equal("Tổ cắt: 0,4%", Stage(f, o).Detail);
        var (g, p) = Setup(50000);
        g.Iss.IssueNowCells(p, g.Place("TO1"), new[] { IssueScopes.ToCat }, new[] { new IssueCell("AO", "110/56", 40) }, null, "PX-1");   // 40 / 100.000
        Assert.Equal("Tổ cắt: dưới 0,1%", Stage(g, p).Detail);
    }

    /// <summary>"Có 3 loại BOM, chỉ cấp cho sản xuất mà chưa cấp cho tổ cắt thì mục 4 tính thế nào?" → ghi riêng từng khâu, không gộp một số; Tổng quan và Việc cần làm ghi cùng kiểu.</summary>
    [Fact]
    public void EachStage_IsReportedSeparately_EverywhereTheSame()
    {
        using var f = new Fixture(); var d = new DateTime(2026, 1, 1); var line = new[] { new BomLineInput("VAI", "*", 1m) };
        f.BomAll(d, line);
        foreach (var v in new[] { f.VAo, f.VQuan }) f.Bom.AddVersion(f.Bom.CreateBom(v, BomType.SanXuat), d, line);
        f.Bom.AddVersion(f.Bom.CreateSetBom(f.Prod, BomType.DongGoi), d, line);
        var o = f.Orders.CreateOrder(f.Prod, "DH1", d, new[] { new OrderLine("110/56", 100) }, DateTime.Today.AddDays(-1));
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 10000m) }));
        Assert.Equal(("todo", "Tổ cắt: chưa cấp\nSản xuất: chưa cấp\nĐóng gói: chưa cấp"), (Stage(f, o).State, Stage(f, o).Detail));

        f.Iss.IssueNowCells(o, f.Place("MAY1"), new[] { IssueScopes.SanXuat }, new[] { new IssueCell("AO", "110/56", 100), new IssueCell("QUAN", "110/56", 100) }, null, "PX-1");
        f.Iss.CreateIssueDraftCells(o, f.Place("TO1"), new[] { IssueScopes.ToCat }, new[] { new IssueCell("AO", "110/56", 10) }, null, "PX-2");
        f.Iss.CreateIssueDraftCells(o, f.Place("TO2"), new[] { IssueScopes.ToCat }, new[] { new IssueCell("AO", "110/56", 10) }, null, "PX-3");
        var s = Stage(f, o);
        Assert.Equal("active", s.State);
        Assert.Equal("Tổ cắt: chưa cấp (2 phiếu nháp chờ xác nhận)\nSản xuất: đủ 100%\nĐóng gói: chưa cấp", s.Detail);

        const string same = "Tổ cắt: chưa cấp · Sản xuất: đủ 100% · Đóng gói: chưa cấp";
        var row = new OrderPulseService(f.C, f.Orders, f.Stock, f.Iss, new ReportService(f.C, f.Orders, f.Stock)).Load(null, d, DateTime.Today).Orders.Single();
        Assert.Equal(same, row.IssuedText);
        var todo = new WorkflowService(f.C, f.Orders, f.Stock, f.Iss).Todos().Single(t => t.Title.Contains("quá hạn giao"));
        Assert.Contains(same, todo.Detail); Assert.DoesNotContain("%", todo.Title);
    }
}
