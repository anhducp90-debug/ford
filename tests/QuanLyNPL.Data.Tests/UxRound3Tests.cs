using ClosedXML.Excel;
using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Cải tiến trải nghiệm Đợt 3 (mục 78). Mỗi bài không đạt trên mã cũ.</summary>
public class UxRound3Tests
{
    /// <summary>UX-25: file mẫu NPL có cột thông tin kho (nhóm, màu, quy cách, NCC, tối thiểu / tối đa, vị trí) – khai 15 mã bằng một file.</summary>
    [Fact]
    public void Ux25_MaterialFile_CarriesWarehouseInfo()
    {
        using var f = new Fixture();
        var wh = new WarehouseInfoService(f.C);
        wh.AddSupplier(new SupplierRow(0, "NCC1", "Dệt Thành Tâm", null, null, null, null, null, null, null, true));
        using var ms = new MemoryStream();
        MaterialExcel.WriteTemplate(new Queries(f.C).Materials(f.Cust), ms); ms.Position = 0;
        using var wb = new XLWorkbook(ms);
        var ws = wb.Worksheet("NPL");
        Assert.Equal(new[] { "Nhóm", "Màu", "Quy cách", "Mã nhà cung cấp", "Tồn tối thiểu", "Tồn tối đa", "Vị trí kho" }, Enumerable.Range(7, 7).Select(c => ws.Cell(1, c).GetString()));
        var row = ws.RowsUsed().First(r => r.Cell(1).GetString() == "VAI");
        row.Cell(7).Value = "Vải"; row.Cell(8).Value = "Xanh đen"; row.Cell(9).Value = "Khổ 1m6"; row.Cell(10).Value = "NCC1"; row.Cell(11).Value = 100; row.Cell(12).Value = 500; row.Cell(13).Value = "Kệ A1";
        using var out2 = new MemoryStream(); wb.SaveAs(out2); out2.Position = 0;
        f.Cat.ImportMaterials(f.Cust, MaterialExcel.Read(out2));
        var info = wh.Info("VAI");
        Assert.Equal(("Vải", "Xanh đen", "Khổ 1m6", 100m, 500m, "Kệ A1"), (info.Group, info.Color, info.Spec, info.MinQty!.Value, info.MaxQty!.Value, info.Location));
        Assert.NotNull(info.SupplierId);
        Assert.Null(wh.Info("CHI").Group);                                                      // dòng để trống thông tin kho: giữ nguyên
    }

    /// <summary>UX-13: 7 chặng của đơn – Nhập kho đứng trước Đáp ứng (đúng thứ tự việc: khách giao NPL rồi mới xét đủ / thiếu).</summary>
    [Fact]
    public void Ux13_StageOrder_ReceiptBeforeAvailability()
    {
        using var f = new Fixture();
        var o = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 1, 1), new[] { new OrderLine("110/56", 10) });
        var names = new WorkflowService(f.C, f.Orders, f.Stock, f.Iss).Stages(o).Select(s => s.Name).ToList();
        Assert.Equal(new[] { "Đơn hàng", "Nhập kho", "Đáp ứng", "Cấp phát", "Cân đối" }, names.Take(5));
    }

    /// <summary>UX-01 đầy đủ: phân bổ tồn theo hạn giao – đơn hạn sớm được đủ, phần thiếu rơi vào đơn hạn muộn.</summary>
    [Fact]
    public void Ux01Full_AllocationByDueDate()
    {
        using var f = new Fixture(); var d0 = new DateTime(2026, 1, 1);
        foreach (var v in new[] { f.VAo, f.VQuan }) f.Bom.AddVersion(f.Bom.CreateBom(v, BomType.ToCat), d0, new[] { new BomLineInput("VAI", "*", 1m) });
        var late = f.Orders.CreateOrder(f.Prod, "DH1", d0, new[] { new OrderLine("110/56", 30) }, d0.AddDays(60));    // cần 60, hạn muộn
        var soon = f.Orders.CreateOrder(f.Prod, "DH2", d0, new[] { new OrderLine("110/56", 20) }, d0.AddDays(10));    // cần 40, hạn sớm
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "NK1", new[] { ("VAI", 70m) }));
        var rep = new ReportService(f.C, f.Orders, f.Stock);
        Assert.Equal(0m, rep.CrossOrderShortage(soon).Single().ShortByDue);
        Assert.Equal(30m, rep.CrossOrderShortage(late).Single().ShortByDue);
    }
}
