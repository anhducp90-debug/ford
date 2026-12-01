using ClosedXML.Excel;
using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Bản 2.6.1: các lỗi phát hiện khi mô phỏng toàn quy trình một đơn hàng.</summary>
public class SimFindingsTests
{
    [Fact]
    public void Duplicate_Codes_GiveBusinessMessage_NotSqliteError()
    {
        using var f = new Fixture();
        var ex = Assert.Throws<BusinessException>(() => f.Cat.AddCustomer("KH1", "Trùng"));
        Assert.Contains("Mã khách hàng", ex.Message);
        new PlaceService(f.C).Add("TO1", "Tổ 1", PlaceKind.Nhan);
        Assert.Contains("Mã nơi", Assert.Throws<BusinessException>(() => new PlaceService(f.C).Add("TO1", "Tổ 1b", PlaceKind.Nhan)).Message);
        f.Orders.CreateOrder(f.Prod, "DH1", DateTime.Today, new[] { new OrderLine("110/56", 1) });
        Assert.Contains("Số đơn", Assert.Throws<BusinessException>(() => f.Orders.CreateOrder(f.Prod, "DH1", DateTime.Today, new[] { new OrderLine("110/56", 1) })).Message);
        Assert.Contains("Mã NPL", Assert.Throws<BusinessException>(() => f.Cat.AddMaterial("VAI", "Trùng", "m", f.Cust)).Message);
    }

    [Fact]
    public void UnknownMaterial_SaysNotExist()
    {
        using var f = new Fixture();
        var ex = Assert.Throws<BusinessException>(() => f.Stock.CreateDraft("IN", "N1", new[] { ("KHONG-CO", 1m) }, null, null, f.Cust));
        Assert.Contains("không tồn tại", ex.Message);
    }

    [Fact]
    public void StockMessage_UsesVietnameseNumbers()
    {
        using var f = new Fixture();
        var d = f.Stock.CreateDraft("OUT", "X1", new[] { ("VAI", 8.2m) }, null, null, f.Cust);
        var ex = Assert.Throws<BusinessException>(() => f.Stock.Confirm(d));
        Assert.Contains("cần 8,2", ex.Message);
    }

    [Fact]
    public void Return_GoesToDefaultWarehouse()
    {
        using var f = new Fixture();
        var places = new PlaceService(f.C);
        var kho = places.Add("KHO", "Kho", PlaceKind.CaHai); places.DefaultInTo = kho;
        f.BomAll(new DateTime(2026, 1, 1), new[] { new BomLineInput("VAI", "*", 1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 2, 1), new[] { new OrderLine("110/56", 10) });
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 100m) }));
        var d = f.IssueDraft(o, "X1"); f.Iss.FillActualFromSuggested(d); f.Stock.Confirm(d);
        var r = f.Return(o, "TR1", new[] { ("VAI", 2m) });
        Assert.Equal(kho, new Queries(f.C).Docs().Single(x => x.Id == r).ToPlaceId);
    }

    [Fact]
    public void ProductExcel_ReportsFormatAndDataErrorsTogether()
    {
        using var f = new Fixture();
        using var ms = new MemoryStream();
        using (var wb = new XLWorkbook())
        {
            var v = wb.AddWorksheet("Chủng loại"); v.Cell(1, 1).Value = "Mã"; v.Cell(2, 1).Value = "AO2"; v.Cell(2, 2).Value = "Áo"; v.Cell(2, 4).Value = 1;
            var b = wb.AddWorksheet("BOM");
            var h = new[] { "Loại", "Áp dụng" }.Concat(BomFlat.Headers).ToArray();
            for (var i = 0; i < h.Length; i++) b.Cell(1, i + 1).Value = h[i];
            b.Cell(2, 1).Value = "Sản xuất"; b.Cell(2, 2).Value = "AO2"; b.Cell(2, 3).Value = "KHONG-CO"; b.Cell(2, 4).Value = "*"; b.Cell(2, 5).Value = 1;
            b.Cell(3, 1).Value = "Sản xuất"; b.Cell(3, 2).Value = "AO2"; b.Cell(3, 3).Value = "VAI"; b.Cell(3, 4).Value = "*"; b.Cell(3, 5).Value = -1;
            wb.SaveAs(ms);
        }
        ms.Position = 0;
        var ex = Assert.Throws<BusinessException>(() => ProductExcel.Import(f.C, f.Cust, "MH2", "Mã 2", f.Grid, ms, DateTime.Today));
        Assert.Contains("dòng 2", ex.Message); Assert.Contains("KHONG-CO", ex.Message); Assert.Contains("dòng 3", ex.Message);
    }
}
