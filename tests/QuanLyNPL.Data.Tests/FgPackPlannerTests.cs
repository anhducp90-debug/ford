using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Bảng đóng thùng theo size: tồn, đóng được, nhớ bộ / thùng, 3 kiểu đánh số, đóng ngay / khai báo trước, gom phần lẻ.</summary>
public class FgPackPlannerTests
{
    const string A = "110/56", B = "110/60", T = FinishedGoodsService.Thung;
    static FgLineInput L(string v, string s, decimal q) => new(v, s, q);

    static (Fixture f, long o, FinishedGoodsService fg, FgPackPlanner pl) Setup()
    {
        var f = new Fixture();
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 2, 1), new[] { new OrderLine(A, 60), new OrderLine(B, 40) });
        var fg = new FinishedGoodsService(f.C, f.Orders, f.Iss) { Standalone = true };
        fg.Receive(o, f.Place("CH1"), new[] { L("AO", A, 52), L("QUAN", A, 55), L("AO", B, 33), L("QUAN", B, 33) }, "N1");
        return (f, o, fg, new FgPackPlanner(f.C, fg));
    }

    [Fact]
    public void Sizes_Available_CanPack()
    {
        var (_, o, _, pl) = Setup();
        var s = pl.Sizes(o).ToDictionary(x => x.Size);
        Assert.Equal((60m, 52m, 52m), (s[A].OrderedSets, s[A].Unpacked, s[A].Available(true)));    // đồng bộ 52 (áo ít hơn)
        Assert.Equal(60m, s[A].Available(false));                                                    // khai báo trước: theo đơn
        Assert.Equal(5, FgPlanSize.CanPack(s[A].Available(true), 10));
        Assert.Null(s[A].Remembered);
    }

    [Fact]
    public void PackNow_AutoNumbering_Remembers_ThenRangeAndFixed()
    {
        var (f, o, fg, pl) = Setup();
        var inp = new[] { new FgPlanInput(A, 10, 5), new FgPlanInput(B, 10, 3) };
        var plan = pl.Plan(o, T, inp, packNow: true);
        Assert.True(plan.Ok);
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, plan.NumbersBySize[A]);
        Assert.Equal(new[] { 6, 7, 8 }, plan.NumbersBySize[B]);
        Assert.Equal(8, pl.Execute(o, plan, inp, packNow: true));
        Assert.All(fg.Packs(o), p => Assert.NotNull(p.PackedAt));                                    // đóng luôn
        Assert.Equal(10m, pl.Sizes(o).Single(x => x.Size == A).Remembered);                          // nhớ bộ / thùng
        Assert.Equal(9, pl.NextNo(o, T));
        fg.Receive(o, f.Place("CH1"), new[] { L("AO", A, 8), L("QUAN", A, 5) }, "N2");                // tồn A: 2 + 8 = 10
        var r = pl.Plan(o, T, new[] { new FgPlanInput(A, 5, 2, FgNumbering.Range, 20) }, true);
        Assert.Equal(new[] { 20, 21 }, r.NumbersBySize[A]);
        Assert.Contains("đã có", Assert.Single(pl.Plan(o, T, new[] { new FgPlanInput(A, 5, 2, FgNumbering.Range, 8) }, true).Errors));
        Assert.Contains("nhập 1 số cố định cho 2 thùng", pl.Plan(o, T, new[] { new FgPlanInput(A, 5, 2, FgNumbering.Fixed, Fixed: "30") }, true).Errors[0]);
        var fx = pl.Plan(o, T, new[] { new FgPlanInput(A, 5, 2, FgNumbering.Fixed, Fixed: "30, 33") }, true);
        Assert.Equal(new[] { 30, 33 }, fx.NumbersBySize[A]);
        Assert.Contains("vượt tồn chưa đóng", pl.Plan(o, T, new[] { new FgPlanInput(A, 10, 2) }, true).Errors[0]);
    }

    [Fact]
    public void AutoNumbering_ContinuesChainOfRowAbove()
    {
        var (_, o, _, pl) = Setup();
        // Dòng đầu dãy bắt đầu 100 → dòng tự đánh số bên dưới đánh tiếp 105, ... (không quay về 1)
        var p1 = pl.Plan(o, T, new[] { new FgPlanInput(A, 10, 2, FgNumbering.Range, 100), new FgPlanInput(B, 10, 3) }, true);
        Assert.Equal(new[] { 100, 101 }, p1.NumbersBySize[A]);
        Assert.Equal(new[] { 102, 103, 104 }, p1.NumbersBySize[B]);
        // Dòng giữa đổi dãy → các dòng tự đánh sau nối theo dòng đó; dòng tự đánh trên cùng vẫn sau số lớn nhất đã có
        var p2 = pl.Plan(o, T, new[] { new FgPlanInput(A, 10, 2), new FgPlanInput(B, 10, 1, FgNumbering.Fixed, Fixed: "50") }, true);
        Assert.Equal(new[] { 1, 2 }, p2.NumbersBySize[A]);
        Assert.Equal(new[] { 50 }, p2.NumbersBySize[B]);
        var p3 = pl.Plan(o, T, new[] { new FgPlanInput(A, 10, 2, FgNumbering.Range, 3), new FgPlanInput(B, 10, 2) }, true);
        Assert.Equal(new[] { 5, 6 }, p3.NumbersBySize[B]);
        Assert.True(p1.Ok && p2.Ok && p3.Ok);
    }

    [Fact]
    public void PreDeclare_ByOrder_ThenFirstPending_Confirm()
    {
        var (_, o, fg, pl) = Setup();
        var inp = new[] { new FgPlanInput(A, 10, 6) };                                               // 60 bộ đơn, tồn mới 52: khai báo trước được
        var plan = pl.Plan(o, T, inp, packNow: false);
        Assert.True(plan.Ok);
        pl.Execute(o, plan, inp, packNow: false);
        Assert.All(fg.Packs(o), p => Assert.Null(p.PackedAt));
        Assert.Equal((1, 6), pl.FirstPending(o, T));
        Assert.Equal(0m, pl.Sizes(o).Single(x => x.Size == A).Available(true));                    // tồn đã dành cho thùng đang chờ
        Assert.Throws<BusinessException>(() => fg.ConfirmPacked(o, T, "1-6"));                       // 60 > tồn 52: chặn như cũ
        fg.ConfirmPacked(o, T, "1-5");
        Assert.Equal((6, 6), pl.FirstPending(o, T));
    }

    [Fact]
    public void MixLeftover_OptionalCheckbox_GroupsRemainderIntoMixedPacks()
    {
        var (_, o, fg, pl) = Setup();
        var inp = new[] { new FgPlanInput(A, 10, 5), new FgPlanInput(B, 10, 3) };                  // lẻ: A 2 bộ, B 3 bộ
        Assert.Equal(8, pl.Plan(o, T, inp, true).Packs.Count);                                       // không tích: không gom
        var mix = pl.Plan(o, T, inp, true, mixLeftover: true);
        var m = Assert.Single(mix.Packs, p => p.Mixed);
        Assert.Equal((9, "110/56 × 2 + 110/60 × 3"), (m.No, string.Join(" + ", m.Lines.Select(l => $"{l.Size} × {AuditLog.N(l.Sets)}"))));
        pl.Execute(o, mix, inp, true);
        Assert.Equal(85m, fg.Packs(o).Sum(p => p.Sets));
        Assert.Equal(0m, fg.SizeStock(o).Sum(s => s.Synced));
        var small = pl.Plan(o, T, new[] { new FgPlanInput(A, 1, 0) }, false, mixLeftover: true, mixCapacity: 4);   // còn 8 bộ A theo đơn → 2 thùng ghép × 4
        Assert.Equal(new[] { 4m, 4m }, small.Packs.Select(p => p.Sets));
    }
}
