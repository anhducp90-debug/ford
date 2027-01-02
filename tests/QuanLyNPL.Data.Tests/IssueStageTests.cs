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
        Assert.Equal("active", s.State); Assert.DoesNotContain("0%", s.Detail);
        Assert.Contains("PX-1", s.Detail); Assert.Contains("Tổ TO1", s.Detail); Assert.Contains("chờ xác nhận", s.Detail);
        Assert.Equal("issue-draft", s.Action); Assert.Equal(id, s.DocId);
        f.Iss.FillActualFromSuggested(id); f.Stock.Confirm(id);
        s = Stage(f, o);
        Assert.Contains("Đã cấp 50%", s.Detail); Assert.DoesNotContain("chờ xác nhận", s.Detail); Assert.Equal("issue", s.Action); Assert.Null(s.DocId);
    }

    /// <summary>Đơn lớn, đợt đầu cấp ít: dưới 1% vẫn phải thấy là đã cấp.</summary>
    [Fact]
    public void SmallFirstIssue_IsNotShownAsZero()
    {
        var (f, o) = Setup(5000);
        f.Iss.IssueNowCells(o, f.Place("TO1"), new[] { IssueScopes.ToCat }, new[] { new IssueCell("AO", "110/56", 40) }, null, "PX-1");   // 40 / 10.000
        Assert.Contains("Đã cấp 0,4%", Stage(f, o).Detail);
    }
}
