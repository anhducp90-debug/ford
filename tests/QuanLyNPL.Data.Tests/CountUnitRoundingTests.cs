using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>
/// Bản 2.7.0: NPL đếm theo cái / bộ / cuộn… – đề xuất cấp làm tròn lên số nguyên;
/// số dư lẻ dưới 1 đơn vị bỏ qua khi trả dư / đóng đơn; NPL theo mét giữ số lẻ.
/// </summary>
public class CountUnitRoundingTests
{
    static (Fixture f, IssueService iss, long o) Setup(decimal sets)
    {
        var f = new Fixture();
        // khóa 1 cái + 3% (cái), chỉ 0,08 cuộn + 5% (cuộn), vải 0,78 m (m)
        f.BomAll(new DateTime(2026, 1, 1), new[] { new BomLineInput("KHOA", "*", 1m, 3m), new BomLineInput("CHI", "*", 0.08m, 5m), new BomLineInput("VAI", "*", 0.785m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 2, 1), new[] { new OrderLine("110/56", sets) });
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("KHOA", 1000m), ("CHI", 1000m), ("VAI", 1000m) }));
        return (f, f.Iss, o);
    }
    static decimal Sug(Fixture f, long d, string m) => new Queries(f.C).DocLines(d).Single(l => l.Material == m).Suggested ?? 0;

    [Fact]
    public void Suggestion_RoundsUp_CountUnits_KeepsMeters()
    {
        var (f, iss, o) = Setup(25);   // 25 bộ × 2 chủng loại = 50 SP
        var d = f.IssueDraft(o, "X1");
        Assert.Equal(52m, Sug(f, d, "KHOA"));     // 51,5 cái → 52
        Assert.Equal(5m, Sug(f, d, "CHI"));       // 4,2 cuộn → 5
        Assert.Equal(39.25m, Sug(f, d, "VAI"));   // mét: giữ số lẻ
    }

    [Fact]
    public void OddSurplus_Ignored_OnClose_AndNotReturned()
    {
        var (f, iss, o) = Setup(25);
        var d = f.IssueDraft(o, "X1"); iss.FillActualFromSuggested(d); f.Stock.Confirm(d);
        var s = iss.Settlement(o);
        Assert.Equal(0.5m, s.Single(x => x.Material == "KHOA").Balance);
        Assert.Equal(0m, s.Single(x => x.Material == "KHOA").Due);
        Assert.StartsWith("Đủ", s.Single(x => x.Material == "KHOA").Conclusion);
        Assert.Throws<BusinessException>(() => iss.ReturnSurplus(o, f.Place("TO1"), "TR1"));   // không có gì để trả
        iss.CloseOrder(o);                                                                    // không bị chặn vì dư lẻ
        Assert.Equal("CLOSED", new Queries(f.C).Orders().Single().Status);
    }

    [Fact]
    public void WholeSurplus_ReturnsWholeUnits_LeavesOddPart()
    {
        var (f, iss, o) = Setup(25);
        var d = f.IssueDraft(o, "X1"); iss.FillActualFromSuggested(d); iss.SetActual(d, "KHOA", 54m); f.Stock.Confirm(d);   // dư 2,5
        Assert.Equal(2m, iss.Settlement(o).Single(x => x.Material == "KHOA").Due);
        Assert.Throws<BusinessException>(() => iss.CloseOrder(o));
        var r = iss.ReturnSurplus(o, f.Place("TO1"), "TR1");
        Assert.Equal(2m, new Queries(f.C).DocLines(r).Single(l => l.Material == "KHOA").Qty);
        iss.CloseOrder(o);
    }

    [Fact]
    public void OddSurplus_CarriesIntoNextSuggestion()
    {
        var (f, iss, o) = Setup(50);   // 100 SP; cấp 2 đợt 25 bộ
        var d1 = f.Issue(o, "X1", "TO1", new[] { IssueScopes.ToCat }, null, ("110/56", 25m)); iss.FillActualFromSuggested(d1); f.Stock.Confirm(d1);   // 52 khóa (dư 0,5)
        var d2 = f.Issue(o, "X2", "TO1", new[] { IssueScopes.ToCat }, null, ("110/56", 25m));
        Assert.Equal(51m, Sug(f, d2, "KHOA"));    // 51,5 − 0,5 dư = 51
    }

    [Fact]
    public void Shortage_CountUnit_SupplementRoundsUp()
    {
        var (f, iss, o) = Setup(25);
        var d = f.IssueDraft(o, "X1"); iss.FillActualFromSuggested(d); iss.SetActual(d, "CHI", 3m); f.Stock.Confirm(d);   // thiếu 1,2 cuộn
        Assert.Equal(-2m, iss.Settlement(o).Single(x => x.Material == "CHI").Due);
        var b = iss.SupplementShortage(o, f.Place("TO1"), "XB1");
        Assert.Equal(2m, new Queries(f.C).DocLines(b).Single(l => l.Material == "CHI").Qty);
    }

    [Theory]
    [InlineData("cái", true)] [InlineData("Bộ", true)] [InlineData("cuộn", true)] [InlineData("pcs", true)] [InlineData("m", false)] [InlineData("kg", false)] [InlineData("yard", false)]
    public void Units(string u, bool count) => Assert.Equal(count, NplUnits.IsCount(u));
}
