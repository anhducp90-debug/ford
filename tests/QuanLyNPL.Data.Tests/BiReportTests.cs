using ClosedXML.Excel;
using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>
/// Audit báo cáo cho chủ xưởng (BI): số liệu khớp giữa ô cảnh báo / màn hình / tệp xuất, dòng Cộng không cộng lẫn đơn vị,
/// Excel giữ kiểu số, báo cáo trả lời được câu hỏi quản trị (thiếu bao nhiêu, may được tối đa bao nhiêu, trễ hạn bao nhiêu ngày).
/// </summary>
public class BiReportTests
{
    static ReportService Rep(Fixture f) => new(f.C, f.Orders, f.Stock);

    static IXLWorksheet Excel(ReportTable t)
    {
        var ms = new MemoryStream();
        ReportExporter.ToExcel(t, ms);
        ms.Position = 0;
        return new XLWorkbook(ms).Worksheets.First();
    }

    static IXLCell Cell(IXLWorksheet ws, string text) => ws.CellsUsed().First(c => c.GetString() == text);

    [Fact]
    public void Excel_IntegerCounts_AreNumbers_DayColumnsNotSummed()
    {
        var t = new ReportTable("Thử", Array.Empty<string>(), new[] { "Mã", "Số phiếu nhập", "Số ngày không xuất" },
            new List<object?[]> { new object?[] { "A", 2, 30 }, new object?[] { "B", 3, 45 } });
        var ws = Excel(t);
        var head = Cell(ws, "Số phiếu nhập");
        var v = ws.Cell(head.Address.RowNumber + 1, head.Address.ColumnNumber);
        Assert.Equal(XLDataType.Number, v.DataType);                                   // số đếm (int) xuất thành số, cộng được trong Excel
        Assert.Equal(XLDataType.Number, ws.Cell(head.Address.RowNumber + 1, head.Address.ColumnNumber + 1).DataType);
        var sum = ReportExporter.Summable(t);
        Assert.True(sum[1]);                                                           // cộng số phiếu: có nghĩa
        Assert.False(sum[2]);                                                          // cộng số ngày: vô nghĩa
    }

    [Fact]
    public void TransactionHistory_HasUnit_NoTotalAcrossUnits_OpeningRowIsCounted()
    {
        using var f = new Fixture();
        f.Stock.Confirm(f.Stock.CreateOpening("TD1", new[] { ("VAI", 10m) }, f.Cust));
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 5m), ("CHI", 3m) }));
        var all = Rep(f).TransactionHistory(new ReportFilter());
        Assert.Contains("ĐVT", all.Headers);
        Assert.Equal("cuộn", all.Val(all.Rows.Single(r => (string)all.Val(r, "Mã NPL")! == "CHI"), "ĐVT"));
        Assert.True(ReportExporter.MixedUnits(all));                                    // m + cuộn: không có dòng Cộng
        // một mã: dòng tồn đầu kỳ (phiếu khởi tạo) là giao dịch thật, phải nằm trong dòng Cộng (10 + 5 = 15 = tồn)
        var vai = Rep(f).TransactionHistory(new ReportFilter(MaterialCode: "VAI"));
        var ws = Excel(vai);
        var col = Cell(ws, "Số lượng (±)").Address.ColumnNumber;
        var total = ws.Cell(Cell(ws, "Cộng").Address.RowNumber, col);
        Assert.Equal(15d, total.Value.GetNumber());
        Assert.Equal(f.Stock.OnHand("VAI"), (decimal)total.Value.GetNumber());
    }

    [Fact]
    public void DailyReport_CancelledAndReversal_NotCountedAsReceipts()
    {
        using var f = new Fixture();
        var n1 = f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 5m) }); f.Stock.Confirm(n1);
        f.Stock.Reverse(n1, "Nhập nhầm", "N1-HUY");
        var day = Rep(f).Daily(DateTime.Today);
        var rev = day.Rows.Single(r => (string)day.Val(r, "Số phiếu")! == "N1-HUY");
        Assert.StartsWith("Hủy phiếu", (string)day.Val(rev, "Loại phiếu")!);           // phiếu đảo ghi rõ là hủy, không phải "Nhập NPL"
        Assert.StartsWith("NPL: 0 phiếu nhập, 0 phiếu xuất", day.Filters[0]);           // nhập rồi hủy trong ngày: không có phiếu nhập nào còn hiệu lực
        Assert.Contains("1 phiếu hủy", day.Filters[0]);
    }

    [Fact]
    public void DailyReport_TransferBetweenCustomers_CountsOneOutOneIn()
    {
        using var f = new Fixture();
        var kh2 = f.Cat.AddCustomer("KH2", "Khách 2"); f.Cat.AddMaterial("VAI2", "Vải KH2", "m", kh2);
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 100m) }));
        var t = new TransferService(f.C, f.Stock); t.Confirm(t.Create("CH1", f.Cust, kh2, new[] { new TransferLine("VAI", "VAI2", 30m) }, "Mượn vải"));
        var day = Rep(f).Daily(DateTime.Today);
        // phía nhận là một lần nhập (giống cột Nhập của Nhập – xuất – tồn), phía chuyển là một lần xuất
        Assert.StartsWith("NPL: 2 phiếu nhập, 1 phiếu xuất", day.Filters[0]);
        Assert.Contains(day.Rows, r => ((string)day.Val(r, "Loại phiếu")!).StartsWith("Nhận NPL từ khách hàng khác"));
    }

    [Fact]
    public void Dashboard_WarehouseTiles_MatchTheReportsTheyOpen()
    {
        using var f = new Fixture(); var w = new WarehouseInfoService(f.C);
        w.SetMaterialInfo("VAI", new MaterialInfo(MinQty: 50m));                       // sắp hết, nhưng đã ngừng sử dụng
        w.SetMaterialInfo("KHOA", new MaterialInfo(MinQty: 10m, MaxQty: 15m));          // vừa sắp hết (khả dụng 5) vừa vượt tối đa (tồn 20)
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 10m), ("KHOA", 20m), ("CHI", 4m) }));
        f.Stock.CreateDraft("OUT", "X1", new[] { ("KHOA", 15m) });                     // phiếu nháp giữ 15
        f.Cat.SetMaterialActive("VAI", false);
        // CHI: nhập đúng 90 ngày trước, chưa xuất lần nào
        Db.Exec(f.C, "UPDATE stock_txn SET created_at=$t WHERE material_id=$m", null, ("$t", Db.Date(DateTime.Today.AddDays(-90).AddHours(10))), ("$m", f.Cat.MaterialId("CHI")));
        var dash = new DashboardService(f.C, f.Stock).Load(new DashFilter(DateTime.Today.AddDays(-29), DateTime.Today));
        var rep = Rep(f);
        Assert.Equal(rep.LowStock(new ReportFilter()).Rows.Count, dash.Low + dash.Out);
        Assert.Equal(rep.OverStock(new ReportFilter()).Rows.Count, dash.Over);
        Assert.Equal(rep.SlowMoving(new ReportFilter(SlowDays: 90)).Rows.Count, dash.Slow);
        Assert.Equal(1, dash.Slow);
    }

    // 1 bộ = áo + quần. Cắt: VAI 1 m / chủng loại. Sản xuất: CHI 0,1 / chủng loại. Đóng gói (theo bộ): KHOA 1 / bộ.
    static (Fixture f, long o) Stages(decimal vai, decimal chi, decimal khoa, DateTime? due = null)
    {
        var f = new Fixture();
        var d0 = new DateTime(2026, 1, 1);
        f.BomAll(d0, new[] { new BomLineInput("VAI", "*", 1m) });
        foreach (var v in new[] { f.VAo, f.VQuan }) f.Bom.AddVersion(f.Bom.CreateBom(v, BomType.SanXuat), d0, new[] { new BomLineInput("CHI", "*", 0.1m) });
        f.Bom.AddVersion(f.Bom.CreateSetBom(f.Prod, BomType.DongGoi), d0, new[] { new BomLineInput("KHOA", "*", 1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 2, 1), new[] { new OrderLine("110/56", 10) }, due);
        var lines = new[] { ("VAI", vai), ("CHI", chi), ("KHOA", khoa) }.Where(x => x.Item2 > 0).ToList();
        if (lines.Count > 0) f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", lines));
        return (f, o);
    }

    [Fact]
    public void IssueProgress_ShowsUnit_TotalOnlyWithinOneBomTypeAndUnit()
    {
        var (f, o) = Stages(100, 100, 100);
        using var _ = f;
        var t = Rep(f).IssueProgress(o);
        Assert.Contains("ĐVT", t.Headers);
        Assert.Equal(new[] { "bộ", "chiếc" }, t.Rows.Select(r => (string)t.Val(r, "ĐVT")!).Distinct().OrderBy(x => x));
        Assert.All(ReportExporter.Summable(t), Assert.False);                         // lẫn bộ và chiếc
        var pieces = t with { Rows = t.Rows.Where(r => (string)t.Val(r, "ĐVT")! == "chiếc").ToList() };
        Assert.All(ReportExporter.Summable(pieces), Assert.False);                    // Tổ cắt + Sản xuất: cộng lại là đếm đơn hai lần
        var sew = t with { Rows = t.Rows.Where(r => (string)t.Val(r, "Loại BOM")! == "Sản xuất").ToList() };
        Assert.True(ReportExporter.Summable(sew)[t.Headers.ToList().IndexOf("Số lượng đơn")]);
    }

    [Fact]
    public void ReceiptReport_NoTotalWhenDraftsOrCancelledMixedIn()
    {
        using var f = new Fixture();
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 10m) }));
        f.Stock.CreateDraft("IN", "N2", new[] { ("VAI", 7m) });                        // nháp: chưa vào tồn
        var t = Rep(f).ReceiptReport(new ReportFilter());
        Assert.All(ReportExporter.Summable(t), Assert.False);                         // cộng 17 ≠ đã nhập 10 → không cộng lẫn trạng thái
        var ok = t with { Rows = t.Rows.Where(r => (string)t.Val(r, "Trạng thái")! == "Đã xác nhận").ToList() };
        Assert.True(ReportExporter.Summable(ok)[t.Headers.ToList().IndexOf("SL thực nhập")]);
    }

    [Fact]
    public void Fulfillment_SaysHowMuchIsShort_DueDate_AndMaxSets()
    {
        var (f, o) = Stages(vai: 10, chi: 2, khoa: 10, due: DateTime.Today.AddDays(5));
        using var _ = f;
        var t = Rep(f).Fulfillment();
        var r = t.Rows.Single();
        Assert.Equal("THIẾU NPL", t.Val(r, "Trạng thái"));
        Assert.Contains("VAI 10 m", (string)t.Val(r, "Mã NPL thiếu")!);               // cần 20 m, có 10 m
        Assert.Equal(DateTime.Today.AddDays(5), t.Val(r, "Hạn giao"));
        Assert.Equal(10m, t.Val(r, "Số bộ đơn"));
        Assert.Equal(5m, t.Val(r, "Làm được tối đa (bộ)"));
        Assert.Equal(Rep(f).MaxSets(o).Summary.MaxSets, t.Val(r, "Làm được tối đa (bộ)"));   // cùng số với màn Số bộ tối đa
    }

    [Fact]
    public void Deliveries_ShowDaysLate()
    {
        const string A = "110/56", B = "110/60";
        using var f = new Fixture();
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 2, 1), new[] { new OrderLine(A, 2), new OrderLine(B, 1) }, DateTime.Today.AddDays(-3));
        var fg = new FinishedGoodsService(f.C, f.Orders, f.Iss) { Standalone = true };
        fg.Receive(o, f.Place("CH1"), new[] { new FgLineInput("AO", A, 2), new FgLineInput("QUAN", A, 2), new FgLineInput("AO", B, 1), new FgLineInput("QUAN", B, 1) }, "NTP1");
        var rep = new FgReportService(f.C, fg);
        var t = rep.Deliveries();
        Assert.Equal(3m, t.Val(t.Rows.Single(), "Trễ hạn (ngày)"));                    // hạn 3 ngày trước, chưa giao
        fg.ShipRows(o, "XTP1", Array.Empty<FgShipRow>(), new[] { new FgSizeSets(A, 2), new FgSizeSets(B, 1) }, "Giao đủ");
        var d = rep.Deliveries();
        Assert.Equal("Đã giao đủ", d.Val(d.Rows.Single(), "Tình trạng"));
        Assert.Equal(3m, d.Val(d.Rows.Single(), "Trễ hạn (ngày)"));                    // giao đủ hôm nay: trễ 3 ngày so với hạn
        Assert.False(ReportExporter.Summable(d)[d.Headers.ToList().IndexOf("Trễ hạn (ngày)")]);
        var o2 = f.Orders.CreateOrder(f.Prod, "DH2", new DateTime(2026, 2, 1), new[] { new OrderLine(A, 1) }, DateTime.Today.AddDays(10));
        var d2 = rep.Deliveries();
        Assert.Null(d2.Val(d2.Rows.Single(r => (string)d2.Val(r, "Đơn hàng")! == "DH2"), "Trễ hạn (ngày)"));   // chưa đến hạn
    }
}

/// <summary>Tồn thành phẩm: cột ghi rõ chiếc hay bộ (không để người đọc đoán).</summary>
public class BiFgUnitTests
{
    [Fact]
    public void FgStockTables_HeadersSayPiecesOrSets()
    {
        using var f = new Fixture();
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 2, 1), new[] { new OrderLine("110/56", 2) });
        var fg = new FinishedGoodsService(f.C, f.Orders, f.Iss) { Standalone = true };
        fg.Receive(o, f.Place("CH1"), new[] { new FgLineInput("AO", "110/56", 2), new FgLineInput("QUAN", "110/56", 1) }, "NTP1");
        var v = fg.StockByVariant(o);
        Assert.All(new[] { "Số lượng đơn (chiếc)", "Đã nhập (chiếc)", "Đã đóng thùng / xuất lẻ (chiếc)", "Tồn chưa đóng (chiếc)" }, h => Assert.Contains(h, v.Headers));
        Assert.Equal(1m, v.Val(v.Rows.Single(r => (string)v.Val(r, "Chủng loại")! == "QUAN"), "Tồn chưa đóng (chiếc)"));
        Assert.Contains("Đã đóng / xuất lẻ (bộ)", fg.StockSynced(o).Headers);
    }
}
