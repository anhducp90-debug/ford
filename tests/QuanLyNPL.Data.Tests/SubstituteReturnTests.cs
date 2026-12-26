using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Cấp NPL thay thế rồi trả dư / thu hồi: mỗi mã vào kho đúng bằng số mã đó tổ đã nhận (không sinh tồn ảo cho mã gốc).</summary>
public class SubstituteReturnTests
{
    /// <summary>Đơn 50 bộ cần 50 khóa: cấp 45 KHOA + 7 KHOA2 (thay thế) → tổ dư 2.</summary>
    static (Fixture f, long o) Setup(decimal khoa, decimal khoa2, decimal factor = 1m)
    {
        var f = new Fixture(); f.Cat.AddMaterial("KHOA2", "Khóa thay thế", "cái", f.Cust);
        f.Bom.AddVersion(f.Bom.CreateBom(f.VAo, BomType.SanXuat), new DateTime(2026, 1, 1), new[] { new BomLineInput("KHOA", "*", 1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 1, 1), new[] { new OrderLine("110/56", 50) });
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "NK1", new[] { ("KHOA", 100m), ("KHOA2", 100m) }));
        var id = f.Iss.CreateIssueDraftCells(o, f.Place("TO1"), new[] { IssueScopes.SanXuat }, new[] { new IssueCell("AO", "110/56", 50) }, null, "PX1");
        f.Iss.SetActual(id, "KHOA", khoa); f.Iss.AddSubstitute(id, "KHOA", "KHOA2", khoa2, factor, "thiếu khóa"); f.Stock.Confirm(id);
        return (f, o);
    }

    [Fact]
    public void OneClickReturn_SplitsSurplusIntoTheCodesActuallyHeld()
    {
        var (f, o) = Setup(1m, 52m); using var _ = f;                       // nhận 1 KHOA + 52 KHOA2, cần 50 → dư 3
        f.Iss.ReturnSurplus(o, f.Place("TO1"), "TR1");
        Assert.Equal(100m, f.Stock.OnHand("KHOA"));                         // chỉ trả được đúng 1 KHOA đã nhận
        Assert.Equal(50m, f.Stock.OnHand("KHOA2"));                         // 2 cái còn lại là hàng thay thế
        Assert.Equal(0m, f.Closing(o, "KHOA"));
        Assert.DoesNotContain(new IntegrityService(f.C).Run(), i => i.Level == "Lỗi");
    }

    [Fact]
    public void ManualReturn_OfOriginalBeyondWhatWasReceived_IsRefusedAndNamesTheSubstitute()
    {
        var (f, o) = Setup(1m, 52m); using var _ = f;
        var id = f.Return(o, "TR1", new[] { ("KHOA", 3m) });
        var ex = Assert.Throws<BusinessException>(() => f.Stock.Confirm(id));
        Assert.Contains("KHOA2", ex.Message);
        Assert.Equal(99m, f.Stock.OnHand("KHOA"));
    }

    [Fact]
    public void Recall_PrefillsSubstituteCode_WhenOriginalIsNotEnough()
    {
        var (f, o) = Setup(10m, 40m); using var _ = f; var p = f.Place("TO1");
        var id = f.Iss.CreateRecall(o, p, new[] { IssueScopes.SanXuat }, new[] { new IssueCell("AO", "110/56", 30) }, "TH1", "chuyển chuyền");
        f.Stock.Confirm(id);
        Assert.Equal((100m, 80m), (f.Stock.OnHand("KHOA"), f.Stock.OnHand("KHOA2")));   // trả 10 KHOA + 20 KHOA2
        Assert.Equal(0m, f.Closing(o, "KHOA"));
    }

    [Fact]
    public void Factor_IsApplied_WhenSplitting()
    {
        var (f, o) = Setup(0m, 26m, 2m); using var _ = f;                   // 26 × 2 = 52 quy đổi → dư 2 KHOA = 1 KHOA2
        f.Iss.ReturnSurplus(o, f.Place("TO1"), "TR1");
        Assert.Equal((100m, 75m), (f.Stock.OnHand("KHOA"), f.Stock.OnHand("KHOA2")));
        Assert.Equal(0m, f.Closing(o, "KHOA"));
    }

    /// <summary>Cấp → tổ trả dư → hủy phiếu cấp gốc: NPL đã trả không được cộng vào kho lần thứ hai.</summary>
    [Fact]
    public void ReversingAnIssue_AlreadyPartlyReturned_IsBlockedUntilReturnIsReversed()
    {
        var f = new Fixture(); using var _ = f;
        f.Bom.AddVersion(f.Bom.CreateBom(f.VAo, BomType.ToCat), new DateTime(2026, 1, 1), new[] { new BomLineInput("VAI", "*", 1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 1, 1), new[] { new OrderLine("110/56", 50) });
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "NK1", new[] { ("VAI", 100m) }));
        var px = f.Iss.CreateIssueDraftCells(o, f.Place("CAT"), new[] { IssueScopes.ToCat }, new[] { new IssueCell("AO", "110/56", 50) }, null, "PX1");
        f.Iss.SetActual(px, "VAI", 60m); f.Stock.Confirm(px);
        f.Iss.ReturnSurplus(o, f.Place("CAT"), "TR1");
        var ex = Assert.Throws<BusinessException>(() => f.Stock.Reverse(px, "nhầm", "HUY1"));
        Assert.Contains("TR1", ex.Message);
        Assert.Equal(50m, f.Stock.OnHand("VAI"));
        var tr = new Queries(f.C).Docs("RETURN", o).Single();
        f.Stock.Reverse(tr.Id, "nhầm", "HUY2"); f.Stock.Reverse(px, "nhầm", "HUY3");
        Assert.Equal(100m, f.Stock.OnHand("VAI"));                          // đúng bằng số đã nhập
    }

    /// <summary>Phần dư là hàng thay thế thì không điều chuyển dưới tên mã gốc (nơi nhận sẽ trả kho sai mã).</summary>
    [Fact]
    public void TransferSurplus_HeldAsSubstitute_IsRefused()
    {
        var (f, o) = Setup(1m, 52m); using var _ = f;
        var ex = Assert.Throws<BusinessException>(() => f.Iss.TransferSurplus("DC1", o, f.Place("TO1"), o, f.Place("TO2"), new[] { new SurplusLine("KHOA", 3m) }));
        Assert.Contains("KHOA2", ex.Message);
        f.Iss.TransferSurplus("DC2", o, f.Place("TO1"), o, f.Place("TO2"), new[] { new SurplusLine("KHOA", 1m) });
    }
}
