using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Bản 2.8.0 (chuẩn bị vận hành): xuất khác, ngày chứng từ, tồn đầu kỳ, NPL thay thế, mã NPL có tiền tố mã KH.</summary>
public class GoLiveTests
{
    static ReportService Rep(Fixture f) => new(f.C, f.Orders, f.Stock);
    static object?[] Nxt(Fixture f, DateTime from, DateTime to) => Rep(f).InOutStock(new ReportFilter(from, to, MaterialCode: "VAI")).Rows.Single();

    [Fact]
    public void OtherOut_SeparateColumn_RequiresReasonForKhac_AndReversible()
    {
        using var f = new Fixture();
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 100m) }));
        Assert.Throws<BusinessException>(() => f.Stock.CreateOtherOut("XK1", "KHAC", new[] { ("VAI", 5m) }, " ", f.Cust));
        Assert.Throws<BusinessException>(() => f.Stock.CreateOtherOut("XK1", "SAI", new[] { ("VAI", 5m) }, "x", f.Cust));
        var x = f.Stock.CreateOtherOut("XK1", "TRA_KH", new[] { ("VAI", 30m) }, null, f.Cust);
        f.Stock.Confirm(x);
        Assert.Equal(70m, f.Stock.OnHand("VAI"));
        var r = Nxt(f, DateTime.Today, DateTime.Today);
        Assert.Equal(0m, r[7]); Assert.Equal(30m, r[8]); Assert.Equal(70m, r[11]);   // xuất cấp phát 0, xuất khác 30
        Assert.Equal("PHIẾU XUẤT KHO (TRẢ KHÁCH HÀNG)", VoucherPdf.Title(new Queries(f.C).Docs().Single(d => d.Id == x)));
        var big = f.Stock.CreateOtherOut("XK2", "THANH_LY", new[] { ("VAI", 500m) }, "Mốc hỏng", f.Cust);
        Assert.Throws<BusinessException>(() => f.Stock.Confirm(big));   // không xuất âm kho
        f.Stock.Reverse(x, "Khách chưa nhận", "HUY1");
        Assert.Equal(100m, f.Stock.OnHand("VAI"));
    }

    [Fact]
    public void DocDate_Backdated_GoesToThatDay_Limited()
    {
        using var f = new Fixture();
        var d = f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 40m) });
        Assert.Throws<BusinessException>(() => f.Stock.SetDocDate(d, DateTime.Today.AddDays(1)));
        Assert.Throws<BusinessException>(() => f.Stock.SetDocDate(d, DateTime.Today.AddDays(-StockService.MaxBackDays - 1)));
        var yesterday = DateTime.Today.AddDays(-1);
        f.Stock.SetDocDate(d, yesterday); f.Stock.Confirm(d);
        Assert.Equal(40m, Nxt(f, yesterday, yesterday)[6]);          // nhập vào đúng ngày chứng từ
        Assert.Equal(40m, Nxt(f, DateTime.Today, DateTime.Today)[5]); // hôm nay: thành tồn đầu kỳ
        Assert.Equal(yesterday, new Queries(f.C).Docs().Single(x => x.Id == d).Date);
        Assert.Throws<BusinessException>(() => f.Stock.SetDocDate(d, DateTime.Today));   // đã xác nhận
    }

    [Fact]
    public void Count_Backdated_UsesBookAtThatDay()
    {
        using var f = new Fixture();
        var n1 = f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 50m) }); f.Stock.SetDocDate(n1, DateTime.Today.AddDays(-3)); f.Stock.Confirm(n1);
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N2", new[] { ("VAI", 20m) }));          // hôm nay
        var count = new StockCountService(f.C, f.Stock);
        var k = count.Create("KK1", new[] { ("VAI", 48m) }, "kiểm kê hôm kia", f.Cust);
        count.SetDate(k, DateTime.Today.AddDays(-2)); count.Confirm(k);
        Assert.Equal(68m, f.Stock.OnHand("VAI"));                                            // 50 − 2 + 20
        Assert.Equal(-2m, Nxt(f, DateTime.Today.AddDays(-2), DateTime.Today.AddDays(-2))[10]);
    }

    [Fact]
    public void Opening_CountsAsOpeningBalance_OnlyForNewMaterials()
    {
        using var f = new Fixture();
        var o = f.Stock.CreateOpening("TD1", new[] { ("VAI", 200m) }, f.Cust); f.Stock.Confirm(o);
        var r = Nxt(f, DateTime.Today, DateTime.Today);
        Assert.Equal(200m, r[5]); Assert.Equal(0m, r[6]);     // tồn đầu kỳ, không phải nhập
        Assert.Equal("PHIẾU NHẬP TỒN ĐẦU KỲ", VoucherPdf.Title(new Queries(f.C).Docs().Single(d => d.Id == o)));
        var again = f.Stock.CreateOpening("TD2", new[] { ("VAI", 5m) }, f.Cust);
        Assert.Contains("đã có giao dịch", Assert.Throws<BusinessException>(() => f.Stock.Confirm(again)).Message);
    }

    [Fact]
    public void Substitute_LedgerOnOriginal_StockOnSubstitute_ReturnMapsBack()
    {
        using var f = new Fixture();
        f.Cat.AddMaterial("KHOA64", "Khóa 64 cm", "cái", f.Cust);
        f.BomAll(new DateTime(2026, 1, 1), new[] { new BomLineInput("KHOA", "*", 1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 2, 1), new[] { new OrderLine("110/56", 10) });
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("KHOA", 15m), ("KHOA64", 10m) }));
        var d = f.IssueDraft(o, "X1");                       // cần 20 khóa (10 bộ × 2 chủng loại)
        f.Iss.SetActual(d, "KHOA", 15m);
        Assert.Throws<BusinessException>(() => f.Iss.AddSubstitute(d, "VAI", "KHOA64", 1m));   // VAI không có trong phiếu
        var line = f.Iss.AddSubstitute(d, "KHOA", "KHOA64", 5m);
        Assert.Single(new Queries(f.C).Substitutes(d));
        f.Stock.Confirm(d);
        Assert.Equal(0m, f.Stock.OnHand("KHOA")); Assert.Equal(5m, f.Stock.OnHand("KHOA64"));
        var s = f.Iss.Settlement(o);
        Assert.Equal(0m, s.Single(x => x.Material == "KHOA").Balance);           // 15 + 5 thay thế = đủ 20
        Assert.DoesNotContain(s, x => x.Material == "KHOA64");
        var r = f.Return(o, "TR1", new[] { ("KHOA64", 2m) });                     // tổ trả lại 2 khóa 64 chưa dùng
        f.Stock.Confirm(r);
        Assert.Equal(7m, f.Stock.OnHand("KHOA64"));
        Assert.Equal(-2m, f.Iss.Settlement(o).Single(x => x.Material == "KHOA").Balance);
        Assert.Throws<BusinessException>(() => f.Stock.Confirm(f.Return(o, "TR2", new[] { ("KHOA64", 9m) })));   // vượt phần đã thay
    }

    [Fact]
    public void MaterialCode_CustomerPrefix_AndResolveInImports()
    {
        using var f = new Fixture();
        Assert.Equal("KH1-VAI-CHINH", f.Cat.CodeWithPrefix(f.Cust, "VAI-CHINH"));
        Assert.Equal("KH1-VAI-CHINH", f.Cat.CodeWithPrefix(f.Cust, "kh1-VAI-CHINH".ToUpperInvariant()));
        var (a, _) = f.Cat.ImportMaterials(f.Cust, new[] { new MaterialExcelLine(2, "NUT", "Nút", "cái", null, null, null) }, prefix: true);
        Assert.Equal(1, a);
        Assert.Equal("KH1-NUT", f.Cat.ResolveCode(f.Cust, "NUT"));              // file cũ ghi mã ngắn vẫn tra được
        var bom = f.Bom.CreateBom(f.VAo, BomType.SanXuat);
        f.Bom.AddVersion(bom, DateTime.Today, new[] { new BomLineInput("NUT", "*", 6m) });   // BOM ghi mã ngắn
        Assert.Contains(new Queries(f.C).BomLines(new Queries(f.C).BomVersions(bom).First().Id), l => l.Material == "KH1-NUT");
        var (n, skipped) = f.Cat.PrefixExistingCodes(f.Cust);                      // VAI, CHI, KHOA của fixture
        Assert.Equal(3, n); Assert.Empty(skipped);
        Assert.Equal("KH1-VAI", f.Cat.ResolveCode(f.Cust, "VAI"));
    }
}

public class CarryInfoTests
{
    [Fact]
    public void CarryInfo_ShowsDemandAndPreviousBalance_DraftAndConfirmed()
    {
        using var f = new Fixture();
        f.BomAll(new DateTime(2026, 1, 1), new[] { new BomLineInput("VAI", "*", 1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 2, 1), new[] { new OrderLine("110/56", 10), new OrderLine("110/60", 10) });
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 100m) }));
        var d1 = f.Issue(o, "X1", "TO1", new[] { IssueScopes.ToCat }, null, ("110/56", 10m));
        f.Iss.SetActual(d1, "VAI", 23m); f.Stock.Confirm(d1);                       // nhu cầu 20, cấp 23 → dư 3
        var d2 = f.Issue(o, "X2", "TO1", new[] { IssueScopes.ToCat }, null, ("110/60", 10m));
        var ci = f.Iss.CarryInfo(d2)["VAI"];
        Assert.Equal(20m, ci.demand); Assert.Equal(3m, ci.previous);
        Assert.Equal(17m, new Queries(f.C).DocLines(d2).Single().Suggested);       // 20 − 3
        f.Iss.FillActualFromSuggested(d2); f.Stock.Confirm(d2);
        Assert.Equal(3m, f.Iss.CarryInfo(d2)["VAI"].previous);                      // phiếu đã xác nhận: lấy từ sổ
        Assert.Equal(0m, f.Iss.CarryInfo(d1)["VAI"].previous);
    }
}
