using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Sau audit toàn bộ (12/2026) – 4 đề xuất chủ dự án đã duyệt (mục 73). Mỗi bài không đạt trên mã cũ.</summary>
public class AfterFullAuditTests
{
    /// <summary>Xuất khác › Trả khách hàng chưa chọn nơi nhận: nơi nhận là khách hàng của phiếu (màn, sổ kho, phiếu in) – không để trống.</summary>
    [Fact]
    public void OtherOut_ReturnToCustomer_ReceiverIsTheCustomer()
    {
        using var f = new Fixture();
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "NK1", new[] { ("VAI", 50m) }));
        var x = f.Stock.CreateOtherOut("XK1", "TRA_KH", new[] { ("VAI", 30m) }, null, f.Cust);
        var q = new Queries(f.C);
        Assert.Equal("Khách 1", q.Docs().Single(d => d.Id == x).ToPlace);
        var other = f.Stock.CreateOtherOut("XK2", "XUAT_MAU", new[] { ("VAI", 1m) }, null, f.Cust);
        Assert.Equal("", q.Docs().Single(d => d.Id == other).ToPlace);              // loại khác: chưa chọn thì vẫn để trống
        var p = f.Place("TO1");
        new PlaceService(f.C).SetDocPlaces(x, null, p);
        Assert.Equal("Tổ TO1", q.Docs().Single(d => d.Id == x).ToPlace);            // đã chọn nơi nhận thì theo nơi đã chọn
        new PlaceService(f.C).SetDocPlaces(x, null, null);
        f.Stock.Confirm(x);
        var ledger = new ReportService(f.C, f.Orders, f.Stock).StockCard("VAI", null, null);
        Assert.Equal("Khách 1", ledger.Val(ledger.Rows.Single(r => (string)ledger.Val(r, "Số phiếu")! == "XK1"), "Nơi nhận"));
    }

    /// <summary>Kiểm tra đáp ứng: "Tồn khả dụng" ngay sau Cân đối / Trạng thái – thấy được ở khổ 1366 không cần cuộn.</summary>
    [Fact]
    public void Availability_AvailableRightAfterBalanceAndStatus()
    {
        using var f = new Fixture(); var d0 = new DateTime(2026, 1, 1);
        f.Bom.AddVersion(f.Bom.CreateBom(f.VAo, BomType.SanXuat), d0, new[] { new BomLineInput("VAI", "*", 1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", d0, new[] { new OrderLine("110/56", 10) });
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "NK1", new[] { ("VAI", 25m) }));
        var t = new ReportService(f.C, f.Orders, f.Stock).OrderAvailability(o);
        Assert.Equal(new[] { "Mã NPL", "Tên", "ĐVT", "Khâu", "Nhu cầu", "Đã nhập", "Cân đối (+ thừa / − thiếu)", "Trạng thái", "Tồn khả dụng" }, t.Headers.Take(9));
        Assert.Equal(25m, t.Val(t.Rows.Single(), "Tồn khả dụng"));
        Assert.Equal(15m, t.Val(t.Rows.Single(), "Cân đối (+ thừa / − thiếu)"));
    }

    /// <summary>Giao hàng theo khách: bỏ cột "Lần giao gần nhất" (đã có trong Các đợt giao); Đợt kế tiếp đứng cạnh Tình trạng.</summary>
    [Fact]
    public void Deliveries_NextBatchNextToStatus_NoDuplicateLastShipment()
    {
        using var f = new Fixture();
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 1, 1), new[] { new OrderLine("110/56", 10) });
        var fg = new FinishedGoodsService(f.C, f.Orders, f.Iss);
        var t = new FgReportService(f.C, fg).Deliveries(orderId: o);
        var h = t.Headers.ToList();
        Assert.DoesNotContain("Lần giao gần nhất", h);
        Assert.Equal(h.IndexOf("Tình trạng") + 1, h.IndexOf("Đợt kế tiếp (lịch giao)"));
        Assert.Equal(h.Count - 1, h.IndexOf("Các đợt giao"));                          // lịch sử dài: cột cuối
    }

    /// <summary>Tiến độ đóng gói: đơn mới có thành phẩm lẻ chưa ghép đủ bộ (mới nhập áo, chưa có quần) vẫn phải hiện kèm cảnh báo lệch đồng bộ.</summary>
    [Fact]
    public void PackingProgress_ShowsOrderWithOnlyLoosePieces()
    {
        using var f = new Fixture(); var d0 = new DateTime(2026, 1, 1);
        var o = f.Orders.CreateOrder(f.Prod, "DH1", d0, new[] { new OrderLine("110/56", 10) });
        var fg = new FinishedGoodsService(f.C, f.Orders, f.Iss);
        Assert.DoesNotContain(fg.Progress(), p => p.OrderId == o);                    // chưa có gì về thành phẩm: chưa hiện
        fg.Receive(o, f.Place("GIACONG"), new[] { new FgLineInput("AO", "110/56", 6) }, "NTP1", null, "Xưởng gia công làm hộ");
        var row = Assert.Single(fg.Progress(), p => p.OrderId == o);
        Assert.Equal(0m, row.Received);                                                // chưa đủ bộ nào
        Assert.Contains(row.Problems, p => p.StartsWith("Lệch đồng bộ") && p.Contains("110/56"));
    }
}
