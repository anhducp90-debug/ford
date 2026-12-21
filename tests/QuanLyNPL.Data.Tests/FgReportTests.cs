using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Báo cáo kho thành phẩm: nhập – xuất theo kỳ, tổng hợp theo đơn, giao hàng theo khách, packing list PDF.</summary>
public class FgReportTests
{
    const string A = "110/56", B = "110/60", T = FinishedGoodsService.Thung, K = FinishedGoodsService.Kien;
    static FgLineInput L(string v, string s, decimal q) => new(v, s, q);

    static (Fixture f, long o, FinishedGoodsService fg, FgReportService rep) Setup()
    {
        var f = new Fixture();
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 2, 1), new[] { new OrderLine(A, 10), new OrderLine(B, 6) }, DateTime.Today.AddDays(-1));
        var fg = new FinishedGoodsService(f.C, f.Orders, f.Iss) { Standalone = true };
        fg.Receive(o, f.Place("CH1"), new[] { L("AO", A, 10), L("QUAN", A, 10), L("AO", B, 6), L("QUAN", B, 6) }, "NTP1");
        fg.Receive(o, f.Place("CH1"), new[] { L("AO", A, 1) }, "NTP2", overReason: "Thử");
        fg.Cancel(fg.Docs(o, "IN").Single(d => d.DocNo == "NTP2").Id, "Nhập nhầm");
        fg.DeclareRows(o, new[] { new FgPackRow(T, "1-2", A, 4), new FgPackRow(K, "1", B, 3), new FgPackRow(K, "1", A, 1) });
        fg.ConfirmRows(o, new[] { new FgPackRow(T, "1-2", A, 4), new FgPackRow(K, "1", B, 3), new FgPackRow(K, "1", A, 1) });
        fg.ShipRows(o, "XTP1", new[] { new FgShipRow(T, A, "1-2"), new FgShipRow(K, B, "1") });
        fg.ShipRows(o, "XTP2", Array.Empty<FgShipRow>(), new[] { new FgSizeSets(B, 2) }, "Khách lấy mẫu");
        return (f, o, fg, new FgReportService(f.C, fg));
    }

    [Fact]
    public void Movements_InByPieces_OutBySets_CancelledExcluded_Filters()
    {
        var (f, o, fg, rep) = Setup();
        var t = rep.Movements();
        Assert.Equal(4, t.Rows.Count(r => (string)r[2]! == "Nhập"));                       // NTP2 đã hủy: không tính
        Assert.Equal(32m, t.Rows.Where(r => (string)r[2]! == "Nhập").Sum(r => (decimal)t.Val(r, "Nhập (chiếc)")!));
        var outs = t.Rows.Where(r => (string)r[2]! == "Xuất").ToList();
        Assert.Equal(new[] { ("XTP1", A, 9m), ("XTP1", B, 3m), ("XTP2", B, 2m) }, outs.Select(r => ((string)r[1]!, (string)t.Val(r, "Size")!, (decimal)t.Val(r, "Xuất (bộ)")!)));
        Assert.Equal("Thùng 1-2; Kiện 1", t.Val(outs[0], "Thùng / kiện"));               // size 110/56 nằm ở thùng 1-2 và kiện 1
        Assert.Equal("Kiện 1", t.Val(outs[1], "Thùng / kiện"));
        Assert.Equal("Khách lấy mẫu", t.Val(outs[2], "Ghi chú / lý do"));
        Assert.Equal(FinishedGoodsService.OrderHeads, t.Headers.Skip(3).Take(5));           // khách hàng, mã hàng, đơn, ngày đặt, hạn giao
        Assert.Equal(DateTime.Today.AddDays(-1), t.Val(outs[0], "Hạn giao"));
        Assert.All(rep.Movements(type: "OUT").Rows, r => Assert.Equal("Xuất", r[2]));
        Assert.Empty(rep.Movements(DateTime.Today.AddDays(1)).Rows);                       // kỳ sau: không có
        Assert.Empty(rep.Movements(customerId: f.Cat.AddCustomer("KH9", "Khác")).Rows);
        Assert.Contains("Từ", rep.Movements(DateTime.Today, DateTime.Today).Filters[0]);
    }

    [Fact]
    public void Summary_And_Deliveries_PerOrder()
    {
        var (f, o, fg, rep) = Setup();
        var st = rep.Summary(); var s = Assert.Single(st.Rows);
        Assert.Equal((16m, 1m, 32m, 2m, 14m, 3m), ((decimal)st.Val(s, "Số bộ đơn")!, (decimal)st.Val(s, "Phiếu nhập")!, (decimal)st.Val(s, "Nhập (chiếc)")!,
            (decimal)st.Val(s, "Phiếu xuất")!, (decimal)st.Val(s, "Xuất (bộ)")!, (decimal)st.Val(s, "Thùng / kiện xuất")!));
        var dt = rep.Deliveries(); var d = Assert.Single(dt.Rows);
        decimal D(string h) => (decimal)dt.Val(d, h)!;
        Assert.Equal((16m, 14m, 2m, 87.5m, 2m, 14m), (D("Số bộ đơn"), D("Đã giao (bộ)"), D("Còn lại (bộ)"), D("Đã giao %"), D("Số đợt"), D("Giao trong kỳ (bộ)")));
        Assert.Equal("Quá hạn", dt.Val(d, "Tình trạng"));                                 // hạn hôm qua, còn 2 bộ
        Assert.Contains("12 bộ (XTP1)", (string)dt.Val(d, "Các đợt giao")!);
        Assert.Equal(FinishedGoodsService.OrderHeads, dt.Headers.Take(5));
        var later = rep.Deliveries(DateTime.Today.AddDays(1));
        Assert.Equal(0m, (decimal)later.Val(Assert.Single(later.Rows), "Giao trong kỳ (bộ)")!);   // đơn đang mở vẫn hiện, giao trong kỳ = 0
        fg.ShipRows(o, "XTP3", Array.Empty<FgShipRow>(), new[] { new FgSizeSets(B, 1), new FgSizeSets(A, 1) }, "Giao nốt");
        var d2 = rep.Deliveries(); Assert.Equal("Đã giao đủ", d2.Val(Assert.Single(d2.Rows), "Tình trạng"));
        Assert.Equal(3, rep.Shipments(o).Count);
    }

    [Fact]
    public void PackingList_Pdf_WholeOrder_And_OneShipment()
    {
        var (f, o, fg, rep) = Setup();
        foreach (var lang in new[] { FgVoucherPdf.Vi, FgVoucherPdf.Ru })
        {
            using var all = new MemoryStream(); FgVoucherPdf.GeneratePacking(f.C, fg, o, lang, all);
            using var one = new MemoryStream(); FgVoucherPdf.GeneratePacking(f.C, fg, o, lang, one, fg.Docs(o, "OUT").Single(x => x.DocNo == "XTP1").Id);
            Assert.True(all.Length > 1000 && one.Length > 1000);
        }
        var other = f.Orders.CreateOrder(f.Prod, "DH2", DateTime.Today, new[] { new OrderLine(A, 1) });
        using var empty = new MemoryStream(); FgVoucherPdf.GeneratePacking(f.C, fg, other, FgVoucherPdf.Vi, empty);   // chưa có thùng: vẫn in được, ghi chú
        Assert.Throws<BusinessException>(() => FgVoucherPdf.GeneratePacking(f.C, fg, other, FgVoucherPdf.Vi, new MemoryStream(), fg.Docs(o, "OUT")[0].Id));
        if (Environment.GetEnvironmentVariable("GS_PDF_OUT") is string dir)
            foreach (var lang in new[] { FgVoucherPdf.Vi, FgVoucherPdf.Ru })
                using (var fs = File.Create(Path.Combine(dir, $"packing_{lang}.pdf"))) FgVoucherPdf.GeneratePacking(f.C, fg, o, lang, fs);
    }
}
