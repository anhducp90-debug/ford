using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Đợt sau audit (12/2026, chủ dự án duyệt): phiếu nháp giữ hàng; sắp hết theo BOM đơn mở; NPL không đơn mở nào cần; ...</summary>
public class PostAuditTests
{
    const string SX = IssueScopes.SanXuat;

    static (Fixture f, long o1, long o2) TwoOrders()
    {
        var f = new Fixture(); var d0 = new DateTime(2026, 1, 1);
        f.Bom.AddVersion(f.Bom.CreateBom(f.VAo, BomType.SanXuat), d0, new[] { new BomLineInput("VAI", "*", 1m) });
        f.Bom.AddVersion(f.Bom.CreateBom(f.VQuan, BomType.SanXuat), d0, new[] { new BomLineInput("VAI", "*", 1m) });
        var o1 = f.Orders.CreateOrder(f.Prod, "DH1", new DateTime(2026, 2, 1), new[] { new OrderLine("110/56", 50) });
        var o2 = f.Orders.CreateOrder(f.Prod, "DH2", new DateTime(2026, 2, 1), new[] { new OrderLine("110/56", 50) });
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "NK1", new[] { ("VAI", 100m) }));
        return (f, o1, o2);
    }

    /// <summary>R2: phiếu nháp của đơn khác giữ hàng – đơn A không xác nhận lấy mất phần phiếu nháp đơn B đang giữ.</summary>
    [Fact]
    public void Confirm_RespectsDraftsOfOtherOrders()
    {
        var (f, o1, o2) = TwoOrders();
        var pxB = f.Iss.CreateIssueDraftCells(o2, f.Place("CHUYEN2"), new[] { SX }, new[] { new IssueCell("AO", "110/56", 50), new IssueCell("QUAN", "110/56", 30) }, null, "PXB");   // giữ 80 m
        var pxA = f.Iss.CreateIssueDraftCells(o1, f.Place("CHUYEN1"), new[] { SX }, new[] { new IssueCell("AO", "110/56", 50) }, null, "PXA");                                         // cần 50 m
        f.Iss.FillActualFromSuggested(pxA);
        var ex = Assert.Throws<BusinessException>(() => f.Stock.Confirm(pxA));
        Assert.Contains("PXB", ex.Message);                                   // báo rõ phiếu nào đang giữ
        Assert.Equal(20m, f.Stock.OnHand("VAI") - f.Stock.ReservedForOthers("VAI", o1, exceptDocId: pxA));
        f.Iss.FillActualFromSuggested(pxB); f.Stock.Confirm(pxB);           // phiếu đang giữ vẫn xác nhận được
        Assert.Equal(20m, f.Stock.OnHand("VAI"));
    }

    /// <summary>Phiếu nháp cùng đơn không chặn nhau (thủ kho thấy trên cùng đơn); phiếu tự giữ không chặn chính nó.</summary>
    [Fact]
    public void Confirm_SameOrderDrafts_DoNotBlock()
    {
        var (f, o1, _) = TwoOrders();
        var a = f.Iss.CreateIssueDraftCells(o1, f.Place("CHUYEN1"), new[] { SX }, new[] { new IssueCell("AO", "110/56", 50) }, null, "PX1");
        var b = f.Iss.CreateIssueDraftCells(o1, f.Place("CHUYEN2"), new[] { SX }, new[] { new IssueCell("QUAN", "110/56", 50) }, null, "PX2");
        f.Iss.FillActualFromSuggested(a); f.Stock.Confirm(a);
        f.Iss.FillActualFromSuggested(b); f.Stock.Confirm(b);
        Assert.Equal(0m, f.Stock.OnHand("VAI"));
    }

    /// <summary>Sắp hết / hết hàng chỉ cảnh báo NPL đang dùng trong BOM của đơn đang mở (chủ dự án chốt 12/2026).</summary>
    [Fact]
    public void LowStock_OnlyMaterialsInBomOfOpenOrders()
    {
        var (f, o1, o2) = TwoOrders();                                              // VAI trong BOM; KHOA, CHI không
        var w = new WarehouseInfoService(f.C);
        w.SetMaterialInfo("VAI", new MaterialInfo(MinQty: 500m));
        w.SetMaterialInfo("KHOA", new MaterialInfo(MinQty: 10m));                  // tồn 0 nhưng không đơn mở nào dùng
        var rep = new ReportService(f.C, f.Orders, f.Stock);
        Assert.Equal(new[] { "VAI" }, rep.LowStock(new ReportFilter()).Rows.Select(r => (string)r[0]!).ToArray());
        var now = rep.CurrentStock(new ReportFilter());
        Assert.Equal("Bình thường", now.Rows.Where(r => (string)r[0]! == "KHOA").Select(r => now.Val(r, "Mức tồn")).Single());
        f.Orders.SetStatus(o1, false); f.Orders.SetStatus(o2, false);              // đóng hết đơn: không còn cảnh báo sắp hết
        Assert.Empty(rep.LowStock(new ReportFilter()).Rows);
        var dash = new DashboardService(f.C, f.Stock).Load(new DashFilter(DateTime.Today.AddDays(-29), DateTime.Today));
        Assert.Equal(0, dash.Low + dash.Out);
    }
}
