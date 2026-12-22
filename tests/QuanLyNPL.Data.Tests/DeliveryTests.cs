using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Lịch giao theo đợt trong một đơn: đợt + phần còn lại, phiếu xuất tự trừ đợt sớm nhất hoặc chọn đợt, tiến độ / báo cáo theo đợt.</summary>
public class DeliveryTests
{
    const string A = "110/56", B = "110/60", T = FinishedGoodsService.Thung;

    static (Fixture f, long o, FinishedGoodsService fg, DeliveryService dl) Setup(DateTime? due = null)
    {
        var f = new Fixture();
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 12, 1), new[] { new OrderLine(A, 60), new OrderLine(B, 40) }, due ?? DateTime.Today.AddDays(20));
        var fg = new FinishedGoodsService(f.C, f.Orders, f.Iss) { Standalone = true };
        fg.Receive(o, f.Place("CH1"), new[] { new FgLineInput("AO", A, 60), new FgLineInput("QUAN", A, 60), new FgLineInput("AO", B, 40), new FgLineInput("QUAN", B, 40) }, "N1");
        return (f, o, fg, new DeliveryService(f.C, f.Orders, new FgReportService(f.C, fg)));
    }
    static long Pack(FinishedGoodsService fg, long o, string nums, string size, decimal per)
    {
        fg.DeclareRows(o, new[] { new FgPackRow(T, nums, size, per) }); return fg.ConfirmPacked(o, T, nums);
    }

    [Fact]
    public void Plans_WithRemainder_Validation_DeleteReturnsToRemainder()
    {
        var (f, o, fg, dl) = Setup();
        Assert.False(dl.HasSchedule(o));
        var one = Assert.Single(dl.Plans(o));
        Assert.True(one.Remainder); Assert.Equal(100m, one.Total);                                        // chưa chia: một đợt = cả đơn
        var id = dl.Add(o, new DateTime(2026, 12, 25), new[] { new FgSizeSets(A, 40) }, "Khách lấy sớm");
        var p = dl.Plans(o);
        Assert.Equal(("Đợt 1 – 25/12/2026", 40m), (p[0].Label, p[0].Total));
        Assert.True(p[1].Remainder); Assert.Equal(new[] { (A, 20m), (B, 40m) }, p[1].Sets.Select(s => (s.Size, s.Sets)));
        Assert.Contains("còn chia được 20", Assert.Throws<BusinessException>(() => dl.Add(o, new DateTime(2026, 12, 28), new[] { new FgSizeSets(A, 21) })).Message);
        Assert.Throws<BusinessException>(() => dl.Add(o, new DateTime(2026, 12, 28), new[] { new FgSizeSets("130/64", 1) }));
        dl.Add(o, new DateTime(2026, 12, 20), new[] { new FgSizeSets(B, 10) });                            // đợt sớm hơn xếp lên đầu
        Assert.Equal(new[] { "Đợt 1 – 20/12/2026", "Đợt 2 – 25/12/2026", "Đợt 3 (phần còn lại)" }, dl.Plans(o).Select(x => x.Label.Split(" – ")[0] == "Đợt 3" ? "Đợt 3 (phần còn lại)" : x.Label));
        // giảm đơn dưới số đã chia: chặn
        var adj = new OrderAdjustmentService(f.C, f.Orders, f.Stock);
        Assert.Contains(adj.Preview(o, new[] { new OrderLine(A, 30), new OrderLine(B, 40) }).Issues, i => i.Message.Contains("đã chia 40 bộ vào các đợt giao"));
        dl.Delete(id);
        Assert.Equal(60m, dl.Plans(o).Last().Sets.Single(s => s.Size == A).Sets);
        Assert.Equal(3L, Db.Scalar(f.C, "SELECT COUNT(*) FROM audit_log WHERE action IN ('Thêm đợt giao','Xóa đợt giao') AND ref_text='DH1'"));
    }

    [Fact]
    public void ShipRows_SizeOptional_ByBoxNumber_SizeCrossChecksWhenGiven()
    {
        var (f, o, fg, dl) = Setup();
        Pack(fg, o, "1-2", A, 10); Pack(fg, o, "3", B, 10);
        Assert.Contains("chưa chọn size", Assert.Throws<BusinessException>(() => fg.DeclareRows(o, new[] { new FgPackRow(T, "9", "", 10) })).Message);   // khai báo vẫn bắt buộc size
        Assert.Equal(3, fg.ResolveShipRows(o, new[] { new FgShipRow(T, "", "1-3") }).Count);                  // không chọn size: theo số thùng, khác size vẫn được
        Assert.Contains("không có size", Assert.Throws<BusinessException>(() => fg.ResolveShipRows(o, new[] { new FgShipRow(T, A, "3") })).Message);   // chọn size: đối chiếu
        Assert.Contains("chưa khai báo", Assert.Throws<BusinessException>(() => fg.ResolveShipRows(o, new[] { new FgShipRow(T, "", "7") })).Message);
        fg.ShipRows(o, "X1", new[] { new FgShipRow(T, "", "1,3") });
        Assert.Equal(20m, fg.Progress().Single(p => p.OrderId == o).Shipped);
    }

    [Fact]
    public void Snapshot_IsCached_ButAdjustmentShowsNewVersion()
    {
        var (f, o, _, _) = Setup();
        var s1 = f.Orders.LoadSnapshot(o);
        Assert.Same(s1, f.Orders.LoadSnapshot(o));                                                          // đọc lại: dùng bộ nhớ đệm
        Db.Exec(f.C, "INSERT INTO order_snapshot(order_id,created_at,config_json) SELECT order_id,'2099-01-01',config_json FROM order_snapshot WHERE order_id=$o", null, ("$o", o));
        Assert.NotSame(s1, f.Orders.LoadSnapshot(o));                                                       // có bản chụp mới (điều chỉnh đơn): đọc bản mới
    }

    [Fact]
    public void Shipments_AutoEarliest_OrChosen_OverflowToNext()
    {
        var (f, o, fg, dl) = Setup();
        var d1 = dl.Add(o, new DateTime(2026, 12, 25), new[] { new FgSizeSets(A, 20) });
        var d2 = dl.Add(o, new DateTime(2026, 12, 28), new[] { new FgSizeSets(A, 20) });
        Pack(fg, o, "1-3", A, 10);
        fg.ShipRows(o, "X1", new[] { new FgShipRow(T, A, "1") });                                           // tự trừ đợt sớm nhất
        var st = dl.Status(o);
        Assert.Equal((10m, 10m), (st[0].ShippedTotal, st[0].Left));
        Assert.Equal("Đợt 1 – 25/12/2026", dl.NextOpen(o)!.Plan.Label);
        fg.ShipRows(o, "X2", new[] { new FgShipRow(T, A, "2-3") }, deliveryId: d2);                         // chọn đợt 2: 20 bộ vào đợt 2
        st = dl.Status(o);
        Assert.Equal((10m, 20m, 0m), (st[0].ShippedTotal, st[1].ShippedTotal, st[1].Left));
        var x2 = fg.Docs(o, "OUT").Single(d => d.DocNo == "X2").Id;
        Assert.Equal(new[] { "Đợt 2 – 28/12/2026" }, dl.DocMap(o)[x2].Select(p => p.Label));
        Pack(fg, o, "4-5", A, 10);
        fg.ShipRows(o, "X3", new[] { new FgShipRow(T, A, "4-5") }, deliveryId: d2);                        // đợt 2 đã đủ → vượt tự trừ đợt 1, rồi phần còn lại
        st = dl.Status(o);
        Assert.Equal((20m, 20m, 10m), (st[0].ShippedTotal, st[1].ShippedTotal, st[2].ShippedTotal));
        Assert.Throws<BusinessException>(() => fg.ShipRows(o, "X9", Array.Empty<FgShipRow>(), new[] { new FgSizeSets(B, 1) }, "x", deliveryId: 999));
        fg.ShipRows(o, "X4", Array.Empty<FgShipRow>(), new[] { new FgSizeSets(B, 5) }, "Lẻ", deliveryId: 0);   // chọn đợt "phần còn lại"
        Assert.Equal(5m, dl.Status(o)[2].Shipped.GetValueOrDefault(B));
        using var pdf = new MemoryStream(); FgVoucherPdf.Generate(f.C, fg, x2, FgVoucherPdf.Ru, pdf); Assert.True(pdf.Length > 1000);
    }

    [Fact]
    public void Progress_And_Report_ByDelivery()
    {
        var (f, o, fg, dl) = Setup(DateTime.Today.AddDays(30));
        dl.Add(o, DateTime.Today.AddDays(-1), new[] { new FgSizeSets(A, 20) });                             // đợt đã quá hạn
        dl.Add(o, DateTime.Today.AddDays(3), new[] { new FgSizeSets(B, 10) });                              // đợt sắp đến hạn
        var pr = new FinishedGoodsService(f.C, f.Orders, f.Iss) { Standalone = true }.Progress().Single();
        Assert.Equal("bad", pr.Severity);
        Assert.Contains(pr.Problems, p => p.StartsWith("Quá hạn Đợt 1") && p.Contains("còn 20 bộ"));
        Assert.Contains(pr.Problems, p => p.StartsWith("Sắp đến hạn Đợt 2"));
        var rt = new FgReportService(f.C, fg).Deliveries(); var row = rt.Rows.Single();
        Assert.Equal("Quá hạn đợt", rt.Val(row, "Tình trạng"));
        Assert.StartsWith("Đợt 1 – ", (string)rt.Val(row, "Đợt kế tiếp (lịch giao)")!);
    }
}
