using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Thao tác nhanh và linh hoạt có kiểm soát: cấp ngay, hồ sơ tổ, trả/bù 1 chạm, cấp vượt có lý do, hủy phiếu đã xác nhận.</summary>
public class QuickOpsTests
{
    static (Fixture f, long o) Setup()
    {
        var f = new Fixture();
        f.BomAll(new DateTime(2026, 1, 1), new[] { new BomLineInput("VAI", "*", 1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 2, 1), new[] { new OrderLine("110/56", 10) });
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 100m) }));
        return (f, o);
    }
    static readonly string[] T = { IssueScopes.ToCat };
    static OrderLine[] S(decimal n) => new[] { new OrderLine("110/56", n) };

    [Fact]
    public void IssueNow_OneStep_RemembersPlaceProfile()
    {
        var (f, o) = Setup();
        var id = f.Iss.IssueNow(o, f.Place("CAT"), T, new[] { "AO", "QUAN" }, S(4), "X1");
        Assert.Equal("CONFIRMED", new Queries(f.C).Docs("OUT").Single(d => d.Id == id).Status);
        Assert.Equal(92m, f.Stock.OnHand("VAI"));
        var prof = f.Iss.Profile(f.Place("CAT"));
        Assert.Equal(new[] { IssueScopes.ToCat }, prof.types);
        Assert.Equal(new[] { "AO", "QUAN" }, prof.variants);
        // Không đủ tồn: giữ phiếu nháp và báo lý do
        f.Stock.Confirm(f.Stock.CreateDraft("OUT", "XK", new[] { ("VAI", 90m) }));
        var ex = Assert.Throws<BusinessException>(() => f.Iss.IssueNow(o, f.Place("CAT"), T, new[] { "AO", "QUAN" }, S(6), "X2"));
        Assert.Contains("Đã lập phiếu nháp X2", ex.Message);
        Assert.Equal("DRAFT", new Queries(f.C).Docs("OUT").Single(d => d.DocNo == "X2").Status);
    }

    [Fact]
    public void IssueNow_SetsPlacesWhileDraft_ThenConfirms()
    {   // "Cấp ngay": nơi xuất / nơi nhận phải ghi trước khi xác nhận (phiếu đã xác nhận khóa nơi xuất / nhận)
        var (f, o) = Setup();
        var places = new PlaceService(f.C);
        var kho = places.Add("KHO", "Kho NPL", PlaceKind.CaHai);
        var cat = f.Place("CAT");
        var id = f.Iss.IssueNow(o, cat, T, new[] { "AO", "QUAN" }, S(4), "X1", null, d => places.SetDocPlaces(d, kho, cat));
        var doc = new Queries(f.C).Docs("OUT").Single(d => d.Id == id);
        Assert.Equal("CONFIRMED", doc.Status);
        Assert.Equal(kho, doc.FromPlaceId);
        Assert.Equal(cat, doc.ToPlaceId);
        Assert.Throws<BusinessException>(() => places.SetDocPlaces(id, null, cat));
    }

    [Fact]
    public void ReturnSurplus_And_SupplementShortage_OneClick()
    {
        var (f, o) = Setup();
        var d1 = f.IssueDraft(o, "X1", "CAT"); f.Iss.SetActual(d1, "VAI", 23m); f.Stock.Confirm(d1);   // dư 3
        f.Iss.ReturnSurplus(o, f.Place("CAT"), "R1");
        Assert.Equal(0m, f.Closing(o, "VAI", "CAT"));
        Assert.Equal(80m, f.Stock.OnHand("VAI"));
        var o2 = f.Orders.CreateOrder(f.Prod, "DH2", new DateTime(2026, 2, 1), S(10));
        var d2 = f.IssueDraft(o2, "X2", "MAY"); f.Iss.SetActual(d2, "VAI", 15m); f.Stock.Confirm(d2);  // thiếu 5
        f.Iss.SupplementShortage(o2, f.Place("MAY"), "B1");
        Assert.Equal(0m, f.Closing(o2, "VAI", "MAY"));
        Assert.Throws<BusinessException>(() => f.Iss.ReturnSurplus(o2, f.Place("MAY"), "R2"));        // không còn dư
    }

    [Fact]
    public void OverIssue_AllowedOnlyWithReason_Audited()
    {
        var (f, o) = Setup();
        Assert.Throws<BusinessException>(() => f.Issue(o, "X1", "CAT", T, null, ("110/56", 12)));
        var id = f.Iss.CreateIssueDraft(o, f.Place("CAT"), T, new[] { "AO", "QUAN" }, S(12), "X1", overReason: "Khách đặt thêm 2 bộ mẫu");
        Assert.Equal(-2m, f.Iss.Objects(o, IssueScopes.ToCat).First().Sizes.Single().Remaining);
        Assert.Contains(new Queries(f.C).Audit(), a => a.Action == "Cấp vượt đơn" && a.Reason == "Khách đặt thêm 2 bộ mẫu");
        Assert.NotEqual(0, id);
    }

    [Fact]
    public void Reverse_ConfirmedIssue_RestoresStockLedgerAndQuantities()
    {
        var (f, o) = Setup();
        var d1 = f.IssueDraft(o, "X1", "CAT"); f.Iss.SetActual(d1, "VAI", 22m); f.Stock.Confirm(d1);
        Assert.Equal((78m, 2m), (f.Stock.OnHand("VAI"), f.Closing(o, "VAI", "CAT")));
        Assert.Throws<BusinessException>(() => f.Stock.Reverse(d1, "", "H1"));                          // bắt buộc lý do
        var rev = f.Stock.Reverse(d1, "Lập nhầm nơi nhận", "H1");
        Assert.Equal((100m, 0m), (f.Stock.OnHand("VAI"), f.Closing(o, "VAI", "CAT")));
        Assert.All(f.Iss.Objects(o, IssueScopes.ToCat), ob => Assert.Equal(10m, ob.Sizes.Single().Remaining));   // trả lại số lượng còn cấp
        var docs = new Queries(f.C).Docs("OUT");
        Assert.Equal(rev, docs.Single(d => d.Id == d1).CancelledBy);
        Assert.Equal(d1, docs.Single(d => d.Id == rev).ReversalOf);
        Assert.Throws<BusinessException>(() => f.Stock.Reverse(d1, "lần 2", "H2"));                      // đã hủy
        Assert.Contains(new ReportService(f.C, f.Orders, f.Stock).TransactionHistory(new ReportFilter()).Rows, r => ((string)r[2]!).StartsWith("Hủy phiếu"));
        f.IssueDraft(o, "X2", "MAY");                                                                    // cấp lại được đủ đơn
    }

    [Fact]
    public void Reverse_Guards_StockUsed_And_Supplements()
    {
        var (f, o) = Setup();
        var n2 = f.Stock.CreateDraft("IN", "N2", new[] { ("CHI", 10m) }); f.Stock.Confirm(n2);
        f.Stock.Confirm(f.Stock.CreateDraft("OUT", "XK", new[] { ("CHI", 4m) }));
        Assert.Contains("đã dùng một phần", Assert.Throws<BusinessException>(() => f.Stock.Reverse(n2, "nhập nhầm", "H1")).Message);
        var d1 = f.IssueDraft(o, "X1", "CAT"); f.Iss.SetActual(d1, "VAI", 18m); f.Stock.Confirm(d1);
        f.Stock.Confirm(f.Iss.CreateSupplement(d1, "B1", new[] { ("VAI", 2m) }));
        Assert.Contains("phiếu xuất bù B1", Assert.Throws<BusinessException>(() => f.Stock.Reverse(d1, "x", "H2")).Message);
    }

    [Fact]
    public void ManagerPin_FallsBackToLoginPin()
    {
        var f = new Fixture();
        var pin = new PinService(f.C);
        pin.SetPin("1111");
        Assert.True(pin.VerifyManager("1111"));
        pin.SetManagerPin("9999");
        Assert.False(pin.VerifyManager("1111"));
        Assert.True(pin.VerifyManager("9999"));
    }
}

public class ProductExcelTests
{
    static MemoryStream Fill(Action<ClosedXML.Excel.XLWorkbook> f, Fixture fx)
    {
        using var t = new MemoryStream();
        ProductExcel.WriteTemplate(t, fx.Cat.GridItems(fx.Grid), new Queries(fx.C).Materials(fx.Cust));
        t.Position = 0;
        var outMs = new MemoryStream();
        using (var wb = new ClosedXML.Excel.XLWorkbook(t)) { wb.Worksheet("Chủng loại").Row(2).Delete(); wb.Worksheet("BOM").Row(2).Delete(); f(wb); wb.SaveAs(outMs); }
        outMs.Position = 0; return outMs;
    }

    [Fact]
    public void NewProduct_VariantsAndAllBoms_FromOneFile()
    {
        var f = new Fixture();
        using var ms = Fill(wb =>
        {
            var v = wb.Worksheet("Chủng loại");
            v.Cell(2, 1).Value = "AO"; v.Cell(2, 2).Value = "Áo"; v.Cell(2, 3).Value = "Áo"; v.Cell(2, 4).Value = 1;
            v.Cell(3, 1).Value = "QUAN"; v.Cell(3, 2).Value = "Quần"; v.Cell(3, 3).Value = "Quần"; v.Cell(3, 4).Value = 1;
            var b = wb.Worksheet("BOM");
            object[][] rows = {
                new object[] { "Tổ cắt", "AO", "VAI", "V:110", 1.1, 3 }, new object[] { "Tổ cắt", "AO", "VAI", "V:120", 1.2, 3 },
                new object[] { "Tổ cắt", "QUAN", "VAI", "*", 1.0, 0 }, new object[] { "Sản xuất", "AO", "CHI", "*", 0.05, 0 },
                new object[] { "Đóng gói", "BỘ", "KHOA", "*", 1, 0 } };
            for (var i = 0; i < rows.Length; i++) for (var j = 0; j < 6; j++) b.Cell(i + 2, j switch { < 3 => j + 1, 3 => 6, 4 => 7, _ => 11 }).Value = XLCellValueOf(rows[i][j]);   // sau Mã NPL: Tên, ĐVT; hao hụt ở cột 11
        }, f);
        var res = ProductExcel.Import(f.C, f.Cust, "MH-NEW", "Mẫu mới", f.Grid, ms, new DateTime(2026, 1, 1));
        Assert.True(res.ProductCreated); Assert.Equal(2, res.VariantsAdded); Assert.Equal(4, res.BomVersions);
        var p = new Queries(f.C).Products().Single(x => x.Code == "MH-NEW");
        var o = f.Orders.CreateOrder(p.Id, "DH", new DateTime(2026, 2, 1), new[] { new OrderLine("110/56", 10), new OrderLine("120/60", 10) });
        var d = f.Orders.CalculateDemand(o);
        Assert.True(d.IsComplete);
        Assert.Equal(10 * 1.1m * 1.03m + 10 * 1.2m * 1.03m + 20m, d.TotalByMaterial["VAI"]);
    }

    static ClosedXML.Excel.XLCellValue XLCellValueOf(object o) => o switch { string s => s, int i => i, double d => d, _ => o.ToString() };

    [Fact]
    public void Import_ValidatesEverything_WritesNothingOnError()
    {
        var f = new Fixture();
        using var ms = Fill(wb =>
        {
            var v = wb.Worksheet("Chủng loại"); v.Cell(2, 1).Value = "AO"; v.Cell(2, 4).Value = 1;
            var b = wb.Worksheet("BOM");
            b.Cell(2, 1).Value = "Đóng gói"; b.Cell(2, 2).Value = "AO"; b.Cell(2, 3).Value = "KHOA"; b.Cell(2, 6).Value = "*"; b.Cell(2, 7).Value = 1;
            b.Cell(3, 1).Value = "Tổ cắt"; b.Cell(3, 2).Value = "XX"; b.Cell(3, 3).Value = "KHONGCO"; b.Cell(3, 6).Value = "V:999"; b.Cell(3, 7).Value = 1;
        }, f);
        var ex = Assert.Throws<BusinessException>(() => ProductExcel.Import(f.C, f.Cust, "MH-BAD", "x", f.Grid, ms, DateTime.Now));
        foreach (var s in new[] { "dòng 2: BOM Đóng gói phải áp dụng cho BỘ", "chủng loại XX không có", "KHONGCO", "V:999" }) Assert.Contains(s, ex.Message);
        Assert.DoesNotContain(new Queries(f.C).Products(), p => p.Code == "MH-BAD");
    }
}

public class SearchTests
{
    [Fact]
    public void Search_FindsOrdersMaterialsDocsByPartialText()
    {
        var f = new Fixture();
        f.BomAll(new DateTime(2026, 1, 1), new[] { new BomLineInput("VAI", "*", 1m) });
        f.Orders.CreateOrder(f.Prod, "DH-0412", new DateTime(2026, 2, 1), new[] { new OrderLine("110/56", 1) });
        var d = f.Stock.CreateDraft("IN", "NK-0007", new[] { ("VAI", 5m) }); f.Stock.SetInvoice(d, "HD998877");
        var q = new Queries(f.C);
        Assert.Contains(q.Search("0412"), h => h.Kind == "Đơn hàng");
        Assert.Contains(q.Search("vải"), h => h.Kind == "NPL" && h.Title == "VAI");
        Assert.Contains(q.Search("998877"), h => h.Kind == "Phiếu" && h.Title == "NK-0007");
        Assert.Empty(q.Search("   "));
    }
}
