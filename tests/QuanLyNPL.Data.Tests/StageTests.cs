using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>
/// Ba loại BOM ứng với ba khâu: Cắt (BOM Tổ cắt), Sản xuất, Đóng gói.
/// Thiếu NPL của BOM khâu nào thì cảnh báo đúng khâu đó: thiếu bao bì đóng gói không có nghĩa là chưa cắt / may được.
/// </summary>
public class StageTests
{
    /// <summary>Khâu đầu tiên không đủ NPL cho cả đơn (null = mọi khâu đủ).</summary>
    static StageMax? Bottleneck(MaxSetsSummary m) => m.Stages?.FirstOrDefault(s => s.Own < m.OrderedSets);

    // 1 bộ = áo + quần. Cắt: VAI 1 m / chủng loại → 2 m/bộ. Sản xuất: CHI 0,1 / chủng loại → 0,2/bộ. Đóng gói (theo bộ): KHOA 1/bộ.
    static (Fixture f, long o, ReportService rep, OrderPulseService pulse) Setup(decimal vai, decimal chi, decimal khoa)
    {
        var f = new Fixture();
        var d0 = new DateTime(2026, 1, 1);
        f.BomAll(d0, new[] { new BomLineInput("VAI", "*", 1m) });
        foreach (var v in new[] { f.VAo, f.VQuan }) f.Bom.AddVersion(f.Bom.CreateBom(v, BomType.SanXuat), d0, new[] { new BomLineInput("CHI", "*", 0.1m) });
        f.Bom.AddVersion(f.Bom.CreateSetBom(f.Prod, BomType.DongGoi), d0, new[] { new BomLineInput("KHOA", "*", 1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 2, 1), new[] { new OrderLine("110/56", 10) });
        var lines = new[] { ("VAI", vai), ("CHI", chi), ("KHOA", khoa) }.Where(x => x.Item2 > 0).ToList();
        if (lines.Count > 0) f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", lines));
        var rep = new ReportService(f.C, f.Orders, f.Stock);
        return (f, o, rep, new OrderPulseService(f.C, f.Orders, f.Stock, f.Iss, rep));
    }

    [Fact]
    public void PackagingShort_CutAndSewStillFull_WarnsPackagingStage()
    {
        var (f, o, rep, pulse) = Setup(vai: 20, chi: 2, khoa: 0);
        var m = rep.MaxSets(o).Summary;
        Assert.Equal(0m, m.MaxSets);                                         // hết đơn cần cả đóng gói → 0 bộ hoàn chỉnh
        Assert.Equal(new[] { ("Cắt", 10m), ("Sản xuất", 10m), ("Đóng gói", 0m) }, m.Stages!.Select(s => (s.Name, s.Done)));
        Assert.Equal("Đóng gói", Bottleneck(m)!.Name);
        Assert.Equal(new[] { "KHOA" }, Bottleneck(m)!.Limiting);
        Assert.Equal("Cắt được 10 · Sản xuất được 10 · Đóng gói được 0 / 10 bộ", m.StageText);

        var row = pulse.Load(null, DateTime.Today.AddDays(-30), DateTime.Today).Orders.Single();
        Assert.Equal("Thiếu NPL khâu Đóng gói", row.Status);
        Assert.Equal("warn", row.Severity);                                  // thiếu NPL đóng gói: cảnh báo vàng
        Assert.Equal("Đóng gói", row.ShortStage);
        Assert.Equal("Đóng gói", row.LimitStage);
        Assert.StartsWith("Đóng gói: KHOA 10", row.ShortText);

        var av = rep.OrderAvailability(o);
        Assert.Equal("Khâu", av.Headers[3]);
        Assert.Equal("Đóng gói", av.Rows.Single(r => (string)r[0]! == "KHOA")[3]);
        Assert.Equal("Cắt", av.Rows.Single(r => (string)r[0]! == "VAI")[3]);
        Assert.Contains(av.Filters, x => x == "Thiếu NPL khâu Đóng gói: KHOA");
        Assert.Contains(rep.MaxSets(o).ByOrderMix.Filters, x => x.EndsWith("– thiếu NPL khâu Đóng gói (KHOA)"));
    }

    [Fact]
    public void CutShort_WarnsCutStage_LaterStagesCappedByCut()
    {
        var (f, o, rep, pulse) = Setup(vai: 10, chi: 2, khoa: 0);           // vải đủ 5 bộ, thiếu cả bao bì
        var m = rep.MaxSets(o).Summary;
        Assert.Equal(new[] { ("Cắt", 5m, 5m), ("Sản xuất", 10m, 5m), ("Đóng gói", 0m, 0m) }, m.Stages!.Select(s => (s.Name, s.Own, s.Done)));
        Assert.Equal("Cắt", Bottleneck(m)!.Name);                             // khâu đầu tiên bị kẹt → trạng thái
        Assert.Equal("Đóng gói", m.Binding!.Name);                           // khâu quyết định số bộ hoàn chỉnh (0 bộ)
        Assert.Equal("khâu Cắt (VAI), khâu Đóng gói (KHOA)", m.ShortStagesText);
        var row = pulse.Load(null, DateTime.Today.AddDays(-30), DateTime.Today).Orders.Single();
        Assert.Equal("Thiếu NPL khâu Cắt (cắt được 50%)", row.Status);
        Assert.Equal("bad", row.Severity);                                   // cắt được 5 / 10 bộ (< 80%): đỏ
        Assert.Equal("Đóng gói", row.LimitStage);
        Assert.Equal("KHOA", row.Limiting);
        Assert.Equal("Cắt: VAI 10 · Đóng gói: KHOA 10", row.ShortText);
        Assert.Contains(rep.OrderAvailability(o).Filters, x => x == "Thiếu NPL khâu Cắt: VAI · khâu Đóng gói: KHOA");
    }

    [Fact]
    public void SewingShort_WarnsProductionStage()
    {
        var (f, o, rep, pulse) = Setup(vai: 20, chi: 1, khoa: 10);
        var m = rep.MaxSets(o).Summary;
        Assert.Equal(5m, m.MaxSets);
        Assert.Equal("Sản xuất", Bottleneck(m)!.Name);
        Assert.Equal(new[] { ("Cắt", 10m), ("Sản xuất", 5m), ("Đóng gói", 5m) }, m.Stages!.Select(s => (s.Name, s.Done)));
        var row = pulse.Load(null, DateTime.Today.AddDays(-30), DateTime.Today).Orders.Single();
        Assert.Equal("Thiếu NPL khâu Sản xuất (đồng bộ 50%)", row.Status);
        Assert.Equal("bad", row.Severity);
    }

    [Theory]
    [InlineData(18, 2, 10, "Thiếu NPL khâu Cắt (cắt được 90%)", "warn")]          // cắt được 9 / 10 bộ ≥ 80%: vàng
    [InlineData(20, 1.8, 10, "Thiếu NPL khâu Sản xuất (đồng bộ 90%)", "warn")]   // đồng bộ 9 / 10 bộ: vàng
    [InlineData(18, 1, 10, "Thiếu NPL khâu Cắt (cắt được 90%)", "bad")]           // cắt 90% nhưng đồng bộ 5 / 10: cả đơn đỏ
    [InlineData(18, 2, 0, "Thiếu NPL khâu Cắt (cắt được 90%)", "warn")]           // cắt 90% + thiếu đóng gói: vàng
    [InlineData(14, 2, 10, "Thiếu NPL khâu Cắt (cắt được 70%)", "bad")]           // cắt được 7 / 10 bộ: đỏ
    public void ShortSeverity_ByStagePercentOfOrder(decimal vai, decimal chi, decimal khoa, string status, string sev)
    {
        var (f, o, rep, pulse) = Setup(vai, chi, khoa);
        var row = pulse.Load(null, DateTime.Today.AddDays(-30), DateTime.Today).Orders.Single();
        Assert.Equal(status, row.Status);
        Assert.Equal(sev, row.Severity);
        Assert.Equal(sev, rep.MaxSets(o).Summary.Severity);
    }

    [Fact]
    public void AllEnough_NoBottleneck()
    {
        var (f, o, rep, pulse) = Setup(vai: 20, chi: 2, khoa: 10);
        var m = rep.MaxSets(o).Summary;
        Assert.Equal(10m, m.MaxSets);
        Assert.Null(Bottleneck(m));
        var row = pulse.Load(null, DateTime.Today.AddDays(-30), DateTime.Today).Orders.Single();
        Assert.Equal(0, row.ShortMaterials);
        Assert.Equal("", row.LimitStage);
    }
}
