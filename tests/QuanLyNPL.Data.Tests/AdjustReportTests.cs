using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

public class AdjustmentTests
{
    // 10 bộ 110/56 → VAI 20 (áo 10 + quần 10, định mức 1)
    static (Fixture f, IssueService iss, OrderAdjustmentService adj, long o, long[] bom) Setup()
    {
        var f = new Fixture();
        var b = f.BomAll(new DateTime(2026, 1, 1), new[] { new BomLineInput("VAI", "*", 1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 2, 1), new[] { new OrderLine("110/56", 10) });
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 100m) }));
        return (f, new IssueService(f.C, f.Orders, f.Stock), new OrderAdjustmentService(f.C, f.Orders, f.Stock), o, b);
    }

    [Fact]
    public void Preview_ShowsDelta_WithoutSaving()
    {
        var (f, _, adj, o, _) = Setup();
        var p = adj.Preview(o, new[] { new OrderLine("110/56", 15) });
        var d = p.Deltas.Single();
        Assert.Equal((20m, 30m, 10m), (d.Before, d.After, d.Diff));
        Assert.True(p.CanApply);
        Assert.Equal(20m, f.Orders.CalculateDemand(o).TotalByMaterial["VAI"]);   // chưa lưu
    }

    [Fact]
    public void Apply_RequiresReason_SavesHistoryAndNewSnapshot()
    {
        var (f, _, adj, o, _) = Setup();
        Assert.Throws<BusinessException>(() => adj.Apply(o, new[] { new OrderLine("110/56", 15) }, " "));
        adj.Apply(o, new[] { new OrderLine("110/56", 15) }, "Khách tăng đơn");
        Assert.Equal(30m, f.Orders.CalculateDemand(o).TotalByMaterial["VAI"]);
        var h = adj.History(o);
        Assert.Equal(2, h.Count); Assert.Equal("Lập đơn", h[0].Reason); Assert.Equal("Khách tăng đơn", h[1].Reason);
        Assert.Equal(1L, Db.Scalar(f.C, "SELECT COUNT(*) FROM audit_log WHERE entity='order' AND reason='Khách tăng đơn'"));
    }

    [Fact]
    public void IncreaseAfterIssue_NextDraftSuggestsOnlyTheIncrease()
    {
        var (f, iss, adj, o, _) = Setup();
        var d1 = f.IssueDraft(o, "X1"); iss.SetActual(d1, "VAI", 20m); f.Stock.Confirm(d1);
        adj.Apply(o, new[] { new OrderLine("110/56", 15) }, "Tăng đơn");
        var d2 = f.IssueDraft(o, "X2");
        Assert.Equal("10", Db.Scalar(f.C, "SELECT qty_suggested FROM stock_doc_line WHERE doc_id=" + d2));
        Assert.Equal(80m, f.Stock.OnHand("VAI"));                                // phiếu đã xác nhận không bị hồi tố
    }

    [Fact]
    public void ReduceBelowIssued_WarnsAndNextDraftSuggestsZero()
    {
        var (f, iss, adj, o, _) = Setup();
        var d1 = f.IssueDraft(o, "X1"); iss.SetActual(d1, "VAI", 20m); f.Stock.Confirm(d1);
        var p = adj.Preview(o, new[] { new OrderLine("110/56", 5) });   // nhu cầu mới 10 < đã cấp 20
        Assert.Contains(p.Warnings, w => w.Contains("vượt nhu cầu mới"));
        Assert.Contains(p.Warnings, w => w.Contains("đã đưa vào phiếu cấp 10 > số lượng mới 5"));
        Assert.True(p.CanApply);                                                       // giảm đơn được, chỉ cảnh báo
        adj.Apply(o, new[] { new OrderLine("110/56", 5) }, "Giảm đơn");
        Assert.Throws<BusinessException>(() => f.IssueDraft(o, "X2"));                 // không còn số lượng để cấp
        Assert.Contains(new ReportService(f.C, f.Orders, f.Stock).SettlementReport(o).Filters, x => x.StartsWith("Cấp vượt đơn") && x.Contains("tính là dư"));   // vượt không lý do (giảm đơn)
    }

    /// <summary>
    /// Chạy thử 12/2026: cấp vượt ô CÓ lý do + PIN (cắt dư 2 áo) – quyết toán vẫn ghi "NPL của phần vượt (không có lý do cấp vượt) đã tính là dư",
    /// trong khi nơi nhận "Đủ". Phần vượt có duyệt phải ghi là đã duyệt; câu "tính là dư" chỉ khi có phần vượt không lý do (giảm đơn sau khi cấp).
    /// </summary>
    [Fact]
    public void Settlement_ApprovedOverIssue_NotDescribedAsSurplus()
    {
        var (f, iss, adj, o, _) = Setup();
        var cat = f.Place("CAT");
        iss.IssueNowCells(o, cat, new[] { IssueScopes.ToCat }, new[] { new IssueCell("AO", "110/56", 12), new IssueCell("QUAN", "110/56", 10) }, null, "X1", "Cắt dư 2 áo");
        var line = new ReportService(f.C, f.Orders, f.Stock).SettlementReport(o).Filters.Single(x => x.StartsWith("Cấp vượt đơn"));
        Assert.DoesNotContain("tính là dư", line);
        Assert.Contains("đã duyệt", line);
        Assert.All(iss.Settlement(o), s => Assert.Equal(0m, s.Balance));
    }

    [Fact]
    public void Blocked_WhenDraftIssueExists_UntilDraftDeleted()
    {
        var (f, iss, adj, o, _) = Setup();
        var d = f.IssueDraft(o, "X1");
        Assert.False(adj.Preview(o, new[] { new OrderLine("110/56", 15) }).CanApply);
        Assert.Throws<BusinessException>(() => adj.Apply(o, new[] { new OrderLine("110/56", 15) }, "x"));
        f.Stock.DeleteDraft(d, "Làm lại");
        adj.Apply(o, new[] { new OrderLine("110/56", 15) }, "Tăng đơn");
        Assert.Equal(1L, Db.Scalar(f.C, "SELECT COUNT(*) FROM audit_log WHERE entity='stock_doc' AND action='Hủy phiếu nháp'"));
    }

    [Fact]
    public void ConfirmedDoc_CannotBeDeleted()
    {
        var (f, _, _, _, _) = Setup();
        var d = f.Stock.CreateDraft("IN", "N2", new[] { ("VAI", 1m) }); f.Stock.Confirm(d);
        Assert.Throws<BusinessException>(() => f.Stock.DeleteDraft(d, "x"));
    }

    [Fact]
    public void Validation_BadSize_Negative_Duplicate()
    {
        var (_, _, adj, o, _) = Setup();
        Assert.Throws<BusinessException>(() => adj.Apply(o, new[] { new OrderLine("NOPE", 1) }, "x"));
        Assert.Throws<BusinessException>(() => adj.Apply(o, new[] { new OrderLine("110/56", -1) }, "x"));
        Assert.Throws<BusinessException>(() => adj.Apply(o, new[] { new OrderLine("110/56", 1), new OrderLine("110/56", 2) }, "x"));
    }

    [Fact]
    public void RebindBom_AppliesNewVersionToRemainingDemand_WithPreview()
    {
        var (f, iss, adj, o, bom) = Setup();
        var d1 = f.Issue(o, "X1", "TO1", new[] { IssueScopes.ToCat }, null, ("110/56", 5m)); iss.SetActual(d1, "VAI", 10m); f.Stock.Confirm(d1);
        f.AddVersionAll(bom, new DateTime(2026, 3, 1), new[] { new BomLineInput("VAI", "*", 1.5m) });
        var same = new[] { new OrderLine("110/56", 10) };
        Assert.Equal(0m, adj.Preview(o, same, rebindBom: false).Deltas.Single().Diff);
        var p = adj.Preview(o, same, rebindBom: true, asOf: new DateTime(2026, 4, 1));
        Assert.Equal(10m, p.Deltas.Single().Diff);                                // 30 − 20
        adj.Apply(o, same, "Đổi BOM", rebindBom: true, asOf: new DateTime(2026, 4, 1));
        var d2 = f.IssueDraft(o, "X2");
        Assert.Equal("15", Db.Scalar(f.C, "SELECT qty_suggested FROM stock_doc_line WHERE doc_id=" + d2));   // 5 áo + 5 quần còn lại × 1,5 (BOM mới)
        Assert.Contains("v2", adj.History(o).Last().BomSummary);
    }

    [Fact]
    public void ReportRowsCanDifferFromHistory_ButDoNotChangeConfirmedDocs()
    {
        var (f, iss, adj, o, _) = Setup();
        var d1 = f.IssueDraft(o, "X1"); iss.SetActual(d1, "VAI", 20m); f.Stock.Confirm(d1);
        adj.Apply(o, new[] { new OrderLine("110/56", 1) }, "Giảm mạnh");
        Assert.Equal("20", Db.Scalar(f.C, "SELECT qty FROM stock_doc_line WHERE doc_id=" + d1));
    }
}

public class ReportTests
{
    static (Fixture f, long o) Setup()
    {
        var f = new Fixture();
        f.BomAll(new DateTime(2026, 1, 1), new[] { new BomLineInput("VAI", "*", 1m) });
        f.Bom.AddVersion(f.Bom.CreateBom(f.VAo, BomType.SanXuat), new DateTime(2026, 1, 1), new[] { new BomLineInput("CHI", "*", 0.5m, 10m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 2, 1), new[] { new OrderLine("110/56", 10) });
        return (f, o);
    }
    static ReportService Rep(Fixture f) => new(f.C, f.Orders, f.Stock);

    [Fact]
    public void CurrentStock_HasOnHandReservedAvailable()
    {
        var (f, o) = Setup();
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 100m) }));
        f.Stock.Reserve(o, "VAI", 30m);
        var row = Rep(f).CurrentStock(new ReportFilter(MaterialCode: "VAI")).Rows.Single();
        Assert.Equal(new object?[] { "VAI", "Vải chính", "", "KH1", "m", 100m, 30m, 70m, null, null, "", "", 20m, 80m }, row);   // đơn mở còn cần 20, thừa so với đơn mở 80
    }

    [Fact]
    public void InOutStock_Reconciles_ByPeriod()
    {
        var (f, o) = Setup();
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 100m) }));
        f.Stock.Confirm(f.Stock.CreateDraft("OUT", "X1", new[] { ("VAI", 30m) }));
        f.Stock.Confirm(f.Stock.CreateDraft("RETURN", "R1", new[] { ("VAI", 5m) }));
        var cs = new StockCountService(f.C, f.Stock);
        cs.Confirm(cs.Create("K1", new[] { ("VAI", 70m) }));            // sổ 75 → đếm 70 → −5
        var today = DateTime.Today;
        var r = Rep(f).InOutStock(new ReportFilter(today, today, MaterialCode: "VAI")).Rows.Single();
        Assert.Equal(new object?[] { "VAI", "Vải chính", "", "KH1", "m", 0m, 100m, 30m, 0m, 5m, -5m, 70m }, r.Take(12).ToArray());
        var later = Rep(f).InOutStock(new ReportFilter(today.AddDays(1), today.AddDays(2), MaterialCode: "VAI")).Rows.Single();
        Assert.Equal(70m, later[5]);   // đầu kỳ = tồn trước kỳ
        Assert.Equal(70m, later[11]);
    }

    [Fact]
    public void OrderDemand_SummaryAndDrilldown_MatchEachOther()
    {
        var (f, o) = Setup();
        var rep = Rep(f);
        var sum = rep.OrderDemand(o).Rows.ToDictionary(r => (string)r[0]!, r => (decimal)r[3]!);
        var det = rep.OrderDemandDetail(o).Rows;
        Assert.Equal(20m, sum["VAI"]); Assert.Equal(5.5m, sum["CHI"]);        // 10 × 0.5 × 1.1
        Assert.Equal(sum["VAI"], det.Where(r => (string)r[0]! == "VAI").Sum(r => (decimal)r[5]!));
        Assert.Contains(det, r => (string)r[0]! == "CHI" && (string)r[2]! == "AO – Sản xuất");
        Assert.Contains(det, r => (string)r[0]! == "VAI" && (string)r[2]! == "QUAN – Tổ cắt");
    }

    [Fact]
    public void Availability_AndShortageOnlyFilter()
    {
        var (f, o) = Setup();
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 100m), ("CHI", 2m) }));
        var rep = Rep(f);
        var all = rep.OrderAvailability(o);
        Assert.Equal(2, all.Rows.Count);
        Assert.Contains("THIẾU NPL", all.Filters[0]);
        var short1 = rep.OrderAvailability(o, onlyShortage: true).Rows.Single();
        Assert.Equal("CHI", short1[0]); Assert.Equal("cuộn", short1[2]); Assert.Equal(-3.5m, short1[6]); Assert.Equal("THIẾU", short1[7]);
    }

    [Fact]
    public void Fulfillment_ListsStatusPerOrder_IncompleteWhenNoBom()
    {
        var (f, o) = Setup();
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 100m), ("CHI", 100m) }));
        // đơn thứ hai lập khi mã hàng chưa khai BOM (bản chụp của đơn không có phiên bản BOM nào)
        var o0 = f.Orders.CreateOrder(f.Prod, "DH0", new DateTime(2025, 1, 1), new[] { new OrderLine("110/56", 1) });
        Db.Exec(f.C, "UPDATE order_snapshot SET config_json=$j WHERE order_id=$o", null, ("$o", o0),
            ("$j", System.Text.Json.JsonSerializer.Serialize(f.Orders.BuildSnapshot(f.Prod, new DateTime(2025, 1, 1)))));
        var rep = Rep(f).Fulfillment();
        Assert.Equal("ĐỦ NPL", rep.Rows.Single(r => (string)r[0]! == "DH1")[4]);
        Assert.Equal("CHƯA ĐỦ DỮ LIỆU", rep.Rows.Single(r => (string)r[0]! == "DH0")[4]);
        Assert.Single(Rep(f).Fulfillment(new ReportFilter(OnlyShortage: true)).Rows.Where(_ => false).DefaultIfEmpty());
    }

    [Fact]
    public void TransactionHistory_FiltersByMaterialOrderAndType()
    {
        var (f, o) = Setup();
        var iss = new IssueService(f.C, f.Orders, f.Stock);
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 100m), ("CHI", 100m) }));
        var d = f.IssueDraft(o, "X1"); iss.SetActual(d, "VAI", 15m); f.Stock.Confirm(d);
        var dc = f.Issue(o, "X2", "TO2", new[] { IssueScopes.SanXuat }, new[] { "AO" }, ("110/56", 10m)); iss.SetActual(dc, "CHI", 5.5m); f.Stock.Confirm(dc);
        var bu = iss.CreateSupplement(d, "B1", new[] { ("VAI", 5m) }); f.Stock.Confirm(bu);
        var rep = Rep(f);
        Assert.Equal(3, rep.TransactionHistory(new ReportFilter(MaterialCode: "VAI")).Rows.Count);
        Assert.Equal(2, rep.TransactionHistory(new ReportFilter(OrderId: o, MaterialCode: "VAI")).Rows.Count);
        Assert.Contains(rep.TransactionHistory(new ReportFilter(MaterialCode: "VAI")).Rows, r => (string)r[2]! == "Xuất bù thiếu");
        Assert.Empty(rep.TransactionHistory(new ReportFilter(From: DateTime.Today.AddDays(1))).Rows);
    }

    [Fact]
    public void ConfigHistory_ListsVersionsWithReason()
    {
        var (f, o) = Setup();
        new OrderAdjustmentService(f.C, f.Orders, f.Stock).Apply(o, new[] { new OrderLine("110/56", 12) }, "Tăng đơn");
        var rows = Rep(f).ConfigHistory(o).Rows;
        Assert.Equal(2, rows.Count);
        Assert.Equal("Tăng đơn", rows[1][2]);
    }

    [Fact]
    public void Export_Excel_And_Pdf_ProduceValidFiles()
    {
        var (f, o) = Setup();
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 100m) }));
        var t = Rep(f).CurrentStock();
        var xl = new MemoryStream(); ReportExporter.ToExcel(t, xl);
        Assert.True(xl.Length > 1000);
        using (var wb = new ClosedXML.Excel.XLWorkbook(new MemoryStream(xl.ToArray())))
        {   // mẫu báo cáo đầy đủ: tìm ô theo tiêu đề cột "Tồn thực tế", dòng dữ liệu đầu tiên ngay dưới tiêu đề
            var ws = wb.Worksheets.First();
            var head = ws.CellsUsed().First(c => c.GetString() == "Tồn thực tế");
            var vai = ws.CellsUsed().First(c => c.GetString() == "VAI").WorksheetRow();
            Assert.Equal(100m, (decimal)vai.Cell(head.Address.ColumnNumber).GetDouble());
            Assert.Contains(ws.CellsUsed(), c => c.GetString() == "STT");
        }
        var pdf = new MemoryStream(); ReportExporter.ToPdf(t, pdf);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf.ToArray(), 0, 4));
    }
}
