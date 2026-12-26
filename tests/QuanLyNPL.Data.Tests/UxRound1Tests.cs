using ClosedXML.Excel;
using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Cải tiến trải nghiệm Đợt 1 theo báo cáo thủ kho vận hành đơn A–Z (mục 76). Mỗi bài không đạt trên mã cũ.</summary>
[Collection("MasterData")]   // đọc / ghi app_setting toàn cục (kho mặc định) – không chạy song song
public class UxRound1Tests
{
    const string TC = IssueScopes.ToCat, SX = IssueScopes.SanXuat;

    /// <summary>BUG-01: phiếu cấp lẻ chủng loại theo ô (không có dòng bộ) không được ghi "chỉ cấp bù phần thiếu"; phiếu chỉ cấp bù thật thì vẫn ghi.</summary>
    [Fact]
    public void Bug01_SingleVariantIssue_NotLabelledMakeUpOnly()
    {
        using var f = new Fixture(); var d0 = new DateTime(2026, 1, 1);
        foreach (var v in new[] { f.VAo, f.VQuan }) f.Bom.AddVersion(f.Bom.CreateBom(v, BomType.SanXuat), d0, new[] { new BomLineInput("CHI", "*", 1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", d0, new[] { new OrderLine("110/56", 10) });
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "NK1", new[] { ("CHI", 100m) }));
        var ao = f.Iss.CreateIssueDraftCells(o, f.Place("MAY1"), new[] { SX }, new[] { new IssueCell("AO", "110/56", 10) }, null, "PX1");
        var (scope, _) = IssueService.ScopeAndSets(f.C, ao);
        Assert.StartsWith("Lẻ chủng loại: AO", scope);
        Assert.DoesNotContain("cấp bù", scope);
        Assert.DoesNotContain("cấp bù", IssueService.Describe(f.C, ao));
        f.Iss.SetActual(ao, "CHI", 6m); f.Stock.Confirm(ao);                                  // tổ thiếu 4
        Db.Exec(f.C, "DELETE FROM issue_qty WHERE doc_id=$d", null, ("$d", ao));               // phiếu "cấp bù" lập ở bản cũ (không có số lượng): vẫn in đúng tên
        Assert.Contains("chỉ cấp bù phần thiếu", IssueService.ScopeAndSets(f.C, ao).Scope);
    }

    /// <summary>UX-01: hai đơn, mỗi đơn tự đủ nhưng cộng lại thiếu – báo "thiếu khi tính chung các đơn đang mở" ở đơn và ở Việc cần làm.</summary>
    [Fact]
    public void Ux01_EachOrderEnough_ButCombinedShort_IsReported()
    {
        using var f = new Fixture(); var d0 = new DateTime(2026, 1, 1);
        foreach (var v in new[] { f.VAo, f.VQuan }) f.Bom.AddVersion(f.Bom.CreateBom(v, BomType.ToCat), d0, new[] { new BomLineInput("VAI", "*", 1m) });
        var o1 = f.Orders.CreateOrder(f.Prod, "DH1", d0, new[] { new OrderLine("110/56", 30) });   // cần 60
        var o2 = f.Orders.CreateOrder(f.Prod, "DH2", d0, new[] { new OrderLine("110/56", 20) });   // cần 40
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "NK1", new[] { ("VAI", 70m) }));
        Assert.All(new[] { o1, o2 }, o => Assert.Equal(0m, f.Stock.CheckOrder(o, f.Orders).Lines.Single().Shortage));   // từng đơn: đủ
        var rep = new ReportService(f.C, f.Orders, f.Stock);
        var x = Assert.Single(rep.CrossOrderShortage(o2));
        Assert.Equal(("VAI", 30m), (x.Material, x.Short));
        Assert.Equal(new[] { "DH1" }, x.OtherOrders);
        var todo = new WorkflowService(f.C, f.Orders, f.Stock, f.Iss).Todos();
        Assert.Contains(todo, t => t.Group == WorkflowService.CrossGroup && t.Detail.Contains("VAI thiếu 30"));
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "NK2", new[] { ("VAI", 30m) }));
        Assert.Empty(rep.CrossOrderShortage(o2));
    }

    /// <summary>UX-03 + UX-04: nơi nhận khai theo Khâu → lần cấp đầu tự tích đúng loại BOM; máy trống tự có Kho NPL làm mặc định.</summary>
    [Fact]
    public void Ux03_PlaceStage_SetsDefaultBom_AndEmptyMachineGetsWarehouse()
    {
        using var f = new Fixture();
        var places = new PlaceService(f.C);
        Assert.True(places.EnsureWarehouse());                                                 // máy trống: tạo Kho NPL
        var kho = new Queries(f.C).Places().Single();
        Assert.Equal(("KHO", "Kho NPL"), (kho.Code, kho.Name));
        Assert.Equal((kho.Id, kho.Id), (places.DefaultInTo, places.DefaultOutFrom));
        Assert.False(places.EnsureWarehouse());                                                // đã có: không tạo thêm
        var may = places.AddStage("MAY1", "Chuyền may 1", PlaceStage.May);
        var dg = places.AddStage("HT", "Tổ hoàn thiện", PlaceStage.DongGoi);
        Assert.Equal(PlaceStage.May, places.Stage(may));
        Assert.Equal(new[] { SX }, f.Iss.Profile(may).types);
        Assert.Equal(new[] { IssueScopes.DongGoi }, f.Iss.Profile(dg).types);
        f.Iss.SaveProfile(may, new[] { TC }, new[] { "AO" });                                  // đã cấp một lần: hồ sơ nhớ lần cấp đứng trước khâu
        Assert.Equal(new[] { TC }, f.Iss.Profile(may).types);
    }

    /// <summary>UX-04: đã có nơi nhận (dữ liệu cũ) thì không tự tạo kho.</summary>
    [Fact]
    public void Ux04_ExistingPlaces_NoAutoWarehouse()
    {
        using var f = new Fixture();
        f.Place("TO1");
        Assert.False(new PlaceService(f.C).EnsureWarehouse());
        Assert.Single(new Queries(f.C).Places());
    }

    /// <summary>UX-18: bộ / thùng mặc định lấy từ BOM đóng gói (thùng carton 0,1 / bộ → 10 bộ / thùng) khi chưa nhớ quy cách.</summary>
    [Fact]
    public void Ux18_SetsPerCarton_DefaultFromPackagingBom()
    {
        using var f = new Fixture(); var d0 = new DateTime(2026, 1, 1);
        f.Cat.AddMaterial("THUNG", "Thùng carton 60x40", "thùng", f.Cust);
        foreach (var v in new[] { f.VAo, f.VQuan }) f.Bom.AddVersion(f.Bom.CreateBom(v, BomType.SanXuat), d0, new[] { new BomLineInput("CHI", "*", 1m) });
        f.Bom.AddVersion(f.Bom.CreateSetBom(f.Prod, BomType.DongGoi), d0, new[] { new BomLineInput("THUNG", "*", 0.1m) });
        var o = f.Orders.CreateOrder(f.Prod, "DH1", d0, new[] { new OrderLine("110/56", 20) });
        var fg = new FinishedGoodsService(f.C, f.Orders, f.Iss);
        fg.Receive(o, f.Place("GC"), new[] { new FgLineInput("AO", "110/56", 20), new FgLineInput("QUAN", "110/56", 20) }, "NTP1", null, "Gia công");
        var z = Assert.Single(new FgPackPlanner(f.C, fg).Sizes(o));
        Assert.Equal(10m, z.Remembered);
    }

    /// <summary>UX-10: file mẫu phiếu nhập không điền sẵn đơn vị nhập phụ (kg) – gõ số theo ĐVT tồn không bị quy đổi nhầm.</summary>
    [Fact]
    public void Ux10_ReceiptTemplate_DoesNotPrefillAltUnit()
    {
        using var f = new Fixture();
        f.Cat.SetMaterialConversion("VAI", "kg", 3.0303m);
        using var ms = new MemoryStream();
        ReceiptExcel.WriteTemplate(new Queries(f.C).Materials(), ms); ms.Position = 0;
        using var wb = new XLWorkbook(ms);
        var ws = wb.Worksheet(1);
        var row = ws.RowsUsed().First(r => r.Cell(1).GetString() == "VAI");
        Assert.True(row.Cell(5).IsEmpty() && row.Cell(6).IsEmpty());
        Assert.Contains("ĐVT tồn", ws.Cell(1, 4).GetString());                                  // cột số lượng ghi rõ theo đơn vị nào
        row.Cell(4).Value = 40;
        using var out2 = new MemoryStream(); wb.SaveAs(out2); out2.Position = 0;
        var l = ReceiptExcel.Read(out2).Single();
        Assert.Equal((40m, (string?)null), (l.Qty, l.Unit));
    }
}
