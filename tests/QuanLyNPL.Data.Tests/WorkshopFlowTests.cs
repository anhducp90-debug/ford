using System.Text.RegularExpressions;
using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Chỉnh theo cách xưởng vận hành thật (mục 79): cấp nguyên cây, quyết toán nhà cắt, báo cáo theo tổ, bảng NPL cho khách hàng, phiếu in một chiều giấy.</summary>
public class WorkshopFlowTests
{
    static readonly DateTime D0 = new(2026, 1, 1);
    static ReportService Rep(Fixture f) => new(f.C, f.Orders, f.Stock);

    /// <summary>BOM tổ cắt 1 m / chiếc (áo + quần), nhập 500 m vải; đơn 50 bộ → 100 m.</summary>
    static (Fixture f, long o) Setup(bool receive = true)
    {
        var f = new Fixture();
        foreach (var v in new[] { f.VAo, f.VQuan }) f.Bom.AddVersion(f.Bom.CreateBom(v, BomType.ToCat), D0, new[] { new BomLineInput("VAI", "*", 1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", D0, new[] { new OrderLine("110/56", 50) });
        if (receive) f.Stock.Confirm(f.Stock.CreateDraft("IN", "NK1", new[] { ("VAI", 500m) }));
        return (f, o);
    }

    static long Issue(Fixture f, long o, string no, string place, decimal sets, decimal actual)
    {
        var id = f.Iss.CreateIssueDraftCells(o, f.Place(place), new[] { IssueScopes.ToCat }, new[] { new IssueCell("AO", "110/56", sets), new IssueCell("QUAN", "110/56", sets) }, null, no);
        f.Iss.SetActual(id, "VAI", actual); f.Stock.Confirm(id);
        return id;
    }

    /// <summary>Nhà cắt nhận nguyên cây: phần vượt luôn là dư của nơi nhận, phiếu sau của cùng đơn tự trừ.</summary>
    [Fact]
    public void WholeRoll_ExcessIsAlwaysSurplus_DeductedNextIssue()
    {
        var (f, o) = Setup(); using var _ = f;
        Issue(f, o, "PX1", "CAT", 25, 60m);                                                     // cần 50, cấp nguyên cây 60
        Assert.Equal(10m, f.Closing(o, "VAI", "CAT"));
        var b = f.Iss.CreateIssueDraftCells(o, f.Place("CAT"), new[] { IssueScopes.ToCat }, new[] { new IssueCell("AO", "110/56", 25), new IssueCell("QUAN", "110/56", 25) }, null, "PX2");
        Assert.Equal(40m, new Queries(f.C).DocLines(b).Single(l => l.Material == "VAI").Suggested);
        Assert.DoesNotContain(typeof(StockService).GetMethod("Confirm")!.GetParameters(), p => p.Name == "roundingAsLoss");   // không còn đường ghi hao hụt không lý do, không PIN
    }

    /// <summary>Quyết toán nhà cắt như tổ sản xuất: hao hụt thực tế = đã nhận − đã trả − định mức × số lượng đã giao cắt.</summary>
    [Fact]
    public void Cutter_SettledLikeProduction()
    {
        var (f, o) = Setup(); using var _ = f;
        Issue(f, o, "PX1", "CAT", 50, 110m);
        f.Stock.Confirm(f.Return(o, "TR1", new[] { ("VAI", 7m) }, "CAT"));
        var rep = Rep(f).SettlementReport(o); var row = rep.Rows.Single();
        Assert.Equal(100m, rep.Val(row, "Định mức × SL đã làm"));
        Assert.Equal(3m, rep.Val(row, "Hao hụt thực tế"));
        Assert.Equal(3m, rep.Val(row, "Số dư"));                                                // chưa duyệt: vẫn là dư nhà cắt phải trả
    }

    /// <summary>Phần không trả lại được: duyệt hao hụt (lý do) → số dư về 0, đóng được đơn; hủy duyệt thì trở lại dư.</summary>
    [Fact]
    public void WriteOff_LetsOrderClose_AndCanBeCancelled()
    {
        var (f, o) = Setup(); using var _ = f; var cat = f.Place("CAT");
        var px = Issue(f, o, "PX1", "CAT", 50, 110m);
        f.Stock.Confirm(f.Return(o, "TR1", new[] { ("VAI", 7m) }, "CAT"));
        Assert.Throws<BusinessException>(() => f.Iss.CloseOrder(o));
        Assert.Throws<BusinessException>(() => f.Iss.WriteOff(o, cat, new[] { ("VAI", 3m) }, "HH1", " "));       // bắt buộc lý do
        Assert.Throws<BusinessException>(() => f.Iss.WriteOff(o, cat, new[] { ("VAI", 3.5m) }, "HH1", "đầu tấm"));   // không quá số dư
        f.Iss.WriteOff(o, cat, new[] { ("VAI", 3m) }, "HH1", "Đầu tấm, lỗi vải");
        var s = f.Iss.Settlement(o).Single();
        Assert.Equal((110m, 0m, 3m, 7m, 0m), (s.Issued, s.Loss, s.WrittenOff, s.Returned, s.Balance));
        Assert.Equal(397m, f.Stock.OnHand("VAI"));                                              // duyệt hao hụt không đụng tồn kho
        var loss = Rep(f).LossReport(new ReportFilter(OrderId: o)); var lr = loss.Rows.Single();
        Assert.Equal((3m, "Hao hụt đã duyệt: Đầu tấm, lỗi vải"), ((decimal)lr[7]!, (string)lr[9]!));
        Assert.Contains(new Queries(f.C).Carry(o), r => r.DocNo == "HH1" && r.Loss == 3m);
        Assert.DoesNotContain(new IntegrityService(f.C).Run(), i => i.Area == "Sổ cân đối");
        Assert.Throws<BusinessException>(() => f.Stock.Reverse(px, "nhầm", "HUY1"));            // phải hủy duyệt hao hụt trước

        var w = Assert.Single(f.Iss.WriteOffs(o));
        f.Iss.CancelWriteOff(w.Id, "HH2", "Tìm lại được vải");
        Assert.Equal(3m, f.Closing(o, "VAI", "CAT"));
        Assert.Empty(f.Iss.WriteOffs(o)); Assert.Empty(Rep(f).LossReport(new ReportFilter(OrderId: o)).Rows);
        Assert.Throws<BusinessException>(() => f.Iss.CancelWriteOff(w.Id, "HH3", "lần nữa"));
        f.Iss.WriteOff(o, cat, new[] { ("VAI", 3m) }, "HH4", "Đầu tấm");
        f.Iss.CloseOrder(o);
        Assert.Throws<BusinessException>(() => f.Iss.CancelWriteOff(f.Iss.WriteOffs(o).Single().Id, "HH5", "đơn đã đóng"));
        new DeleteService(f.C).DeleteOrder(o, true, "dọn thử");
        Assert.Equal(0L, Db.Scalar(f.C, "SELECT COUNT(*) FROM loss_writeoff"));
    }

    /// <summary>Báo cáo theo tổ gồm nhiều đơn: đã nhận = định mức + đã trả + còn giữ + cấp thêm + hao hụt duyệt.</summary>
    [Fact]
    public void PlaceReport_AcrossOrders()
    {
        var (f, o) = Setup(); using var _ = f; var cat = f.Place("CAT");
        var o2 = f.Orders.CreateOrder(f.Prod, "DH2", D0, new[] { new OrderLine("110/56", 21) });
        Issue(f, o, "PX1", "CAT", 50, 110m); Issue(f, o2, "PX2", "CAT", 20, 45m); Issue(f, o2, "PX3", "TO9", 1m, 2m);
        f.Stock.Confirm(f.Return(o, "TR1", new[] { ("VAI", 7m) }, "CAT"));
        f.Iss.WriteOff(o, cat, new[] { ("VAI", 1m) }, "HH1", "Đầu tấm");
        f.Stock.Confirm(f.Iss.CreateSupplementForPlace(o, cat, "BU1", new[] { ("VAI", 4m) }, SupplementKind.BuHaoHut, "Hỏng hóc: cắt sai"));
        var t = Rep(f).PlaceReport(new ReportFilter(), cat);
        Assert.Equal(2, t.Rows.Count);
        decimal V(object?[] r, string h) => (decimal?)t.Val(r, h) ?? 0m;
        var r1 = t.Rows.Single(r => (string)t.Val(r, "Đơn")! == "DH1");
        Assert.Equal((114m, 100m, 7m, 2m, 4m, 1m), (V(r1, "Đã nhận"), V(r1, "Định mức"), V(r1, "Đã trả / chuyển đi"), V(r1, "Còn giữ"), V(r1, "Cấp thêm ngoài ĐM"), V(r1, "Hao hụt đã duyệt")));
        var why = (string)t.Val(r1, "Lý do")!; Assert.Contains("cắt sai", why); Assert.Contains("Đầu tấm", why);
        foreach (var r in t.Rows) Assert.Equal(V(r, "Đã nhận"), V(r, "Định mức") + V(r, "Đã trả / chuyển đi") + V(r, "Còn giữ") + V(r, "Cấp thêm ngoài ĐM") + V(r, "Hao hụt đã duyệt"));
        var sum = Rep(f).PlaceReport(new ReportFilter(), cat, byOrder: false);
        Assert.Equal(159m, sum.Val(sum.Rows.Single(), "Đã nhận")); Assert.Equal(2, sum.Val(sum.Rows.Single(), "Số đơn"));
        Assert.Equal(3, Rep(f).PlaceReport(new ReportFilter()).Rows.Count);                    // mọi tổ
        Assert.Single(Rep(f).PlaceReport(new ReportFilter(OrderId: o2), cat).Rows);
        Assert.Empty(Rep(f).PlaceReport(new ReportFilter(DateTime.Today.AddDays(-9), DateTime.Today.AddDays(-5)), cat).Rows);   // đơn không phát sinh trong kỳ
    }

    /// <summary>Phiếu nhập ghi số đơn (không bắt buộc): chỉ đơn đang mở của đúng khách, chỉ khi còn nháp; xóa đơn thì phiếu nhập giữ lại.</summary>
    [Fact]
    public void Receipt_OptionalOrder()
    {
        var (f, o) = Setup(); using var _ = f;
        var nk = f.Stock.CreateDraft("IN", "NK2", new[] { ("VAI", 30m) });
        f.Stock.SetReceiptOrder(nk, o);
        Assert.Equal("DH1", new Queries(f.C).Docs("IN").Single(d => d.Id == nk).OrderNo);
        f.Stock.SetReceiptOrder(nk, null); Assert.Null(new Queries(f.C).Docs("IN").Single(d => d.Id == nk).OrderId);
        var k2 = f.Cat.AddCustomer("KH2", "Khách 2"); f.Cat.AddMaterial("X", "X", "m", k2);
        var other = f.Stock.CreateDraft("IN", "NK3", new[] { ("X", 1m) }, null, null, k2);
        Assert.Throws<BusinessException>(() => f.Stock.SetReceiptOrder(other, o));
        f.Stock.SetReceiptOrder(nk, o); f.Stock.Confirm(nk);
        Assert.Throws<BusinessException>(() => f.Stock.SetReceiptOrder(nk, null));
        new DeleteService(f.C).DeleteOrder(o);
        Assert.Equal(530m, f.Stock.OnHand("VAI"));
    }

    /// <summary>Bảng cho khách theo một / nhiều đơn: Đã nhận = Đã dùng + Còn lại; còn lại = tại kho + tổ chưa trả; phần lấy từ hàng nhập chung ghi riêng.</summary>
    [Fact]
    public void CustomerTable_OneOrManyOrders()
    {
        var (f, o) = Setup(receive: false); using var _ = f;
        var o2 = f.Orders.CreateOrder(f.Prod, "DH2", D0, new[] { new OrderLine("110/56", 20) });   // cần 40
        void In(string no, decimal q, long? ord) { var d = f.Stock.CreateDraft("IN", no, new[] { ("VAI", q) }); f.Stock.SetReceiptOrder(d, ord); f.Stock.Confirm(d); }
        In("NK1", 130m, o); In("NK2", 30m, o2); In("NK3", 25m, null);
        Issue(f, o, "PX1", "CAT", 50, 110m); f.Stock.Confirm(f.Return(o, "TR1", new[] { ("VAI", 6m) }, "CAT"));   // tổ còn giữ 4
        Issue(f, o2, "PX2", "CAT", 20, 40m);                                                    // nhập theo đơn 30, dùng 40 → 10 từ nhập chung
        (decimal, decimal, decimal, decimal, decimal) Row(params long[] os)
        {
            var t = Rep(f).CustomerTable(f.Cust, os); var r = t.Rows.Single(); decimal V(string h) => t.Headers.Contains(h) ? (decimal?)t.Val(r, h) ?? 0 : 0;
            Assert.Equal(V("Đã nhận"), V("Đã dùng") + V("Còn lại")); Assert.Equal(V("Còn lại"), V("Còn ở kho") + V("Tổ chưa trả"));
            return (V("Đã nhận"), V("Đã dùng"), V("Còn ở kho"), V("Tổ chưa trả"), V("Trong đó: từ hàng nhập chung"));
        }
        Assert.Equal((130m, 100m, 26m, 4m, 0m), Row(o));
        Assert.Equal((40m, 40m, 0m, 0m, 10m), Row(o2));
        Assert.Equal((160m, 140m, 16m, 4m, 0m), Row(o, o2));                                // gộp: phần thiếu của DH2 bù từ phần nhập của DH1
        Assert.Contains(Rep(f).CustomerTable(f.Cust, new[] { o }).Filters, x => x.Contains("DH1"));
        // Phần nhập của đơn đã đem dùng việc khác: phải báo, không ghi "còn ở kho" quá tồn thật
        f.Stock.Confirm(f.Stock.CreateOtherOut("XK1", "TRA_KH", new[] { ("VAI", 30m) }, "trả khách", f.Cust));
        var t2 = Rep(f).CustomerTable(f.Cust, new[] { o });
        Assert.Contains(t2.Filters, x => x.StartsWith("Lưu ý") && x.Contains("VAI"));
        Assert.Throws<BusinessException>(() => Rep(f).CustomerTable(f.Cust, Array.Empty<long>()));
        var k2 = f.Cat.AddCustomer("KH2", "Khách 2");
        Assert.Throws<BusinessException>(() => Rep(f).CustomerTable(k2, new[] { o }));
    }

    static List<(double w, double h)> Pages(byte[] pdf) => Regex.Matches(System.Text.Encoding.Latin1.GetString(pdf), @"/MediaBox\s*\[\s*[\d.]+\s+[\d.]+\s+([\d.]+)\s+([\d.]+)")
        .Select(m => (double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), double.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture))).ToList();

    /// <summary>In một lượt: mọi trang của phiếu cấp cùng một chiều giấy; 9 dòng NPL vẫn gọn một trang (chữ ký không rơi sang trang trống).</summary>
    [Theory, InlineData(2, 3), InlineData(8, 3), InlineData(22, 5)]
    public void IssueVoucher_AllPagesSameOrientation(int n, int total)
    {
        using var f = new Fixture();
        var lines = new List<BomLineInput> { new("VAI", "*", 0m, 0m, "Dây", 2, 75, "cm") };
        for (var i = 1; i <= n; i++) { f.Cat.AddMaterial("PL" + i, "Phụ liệu số " + i, "cái", f.Cust); lines.Add(new BomLineInput("PL" + i, "*", 2m)); }
        f.Bom.AddVersion(f.Bom.CreateBom(f.VAo, BomType.SanXuat), D0, lines.ToArray());
        var o = f.Orders.CreateOrder(f.Prod, "DH1", D0, new[] { new OrderLine("110/56", 10) });
        var id = f.Iss.CreateIssueDraftCells(o, f.Place("MAY1"), new[] { IssueScopes.SanXuat }, new[] { new IssueCell("AO", "110/56", 10) }, null, "PX1");
        Assert.NotEmpty(VoucherPdf.DetailPages(f.C, id));
        using var ms = new MemoryStream(); VoucherPdf.Generate(f.C, id, ms);
        var pages = Pages(ms.ToArray());
        Assert.Equal(total, pages.Count);   // 23 mã: phiếu 2 trang (dòng cuối đi liền chữ ký) + cắt 1 + theo định mức 2
        Assert.Single(pages.Select(p => p.w > p.h).Distinct());
    }
}
