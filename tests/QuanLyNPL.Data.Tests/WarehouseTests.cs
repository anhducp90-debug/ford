using QuanLyNPL.Data;
using Xunit;

namespace QuanLyNPL.Data.Tests;

[Collection("MasterData")]
public class WarehouseTests
{
    static ReportService Rep(Fixture f) => new(f.C, f.Orders, f.Stock);
    static SupplierRow Sup(string code, string name, int? rating = null) => new(0, code, name, "A. Lan", "0909", null, null, "Vải", rating, null, true);

    [Fact]
    public void Supplier_Crud_Validates_AndKeepsUsedSupplier()
    {
        using var f = new Fixture(); var w = new WarehouseInfoService(f.C);
        var id = w.AddSupplier(Sup("NCC1", "Dệt Phong Phú", 4));
        Assert.Throws<BusinessException>(() => w.AddSupplier(Sup("ncc1", "Trùng mã")));
        Assert.Throws<BusinessException>(() => w.AddSupplier(Sup("NCC2", "Sai sao", 6)));
        w.UpdateSupplier(id, Sup("NCC1", "Dệt Phong Phú (mới)", 5));
        Assert.Equal(("Dệt Phong Phú (mới)", 5), (w.Suppliers().Single().Name, w.Suppliers().Single().Rating));
        w.SetMaterialInfo("VAI", new MaterialInfo(SupplierId: id));
        Assert.Throws<BusinessException>(() => w.DeleteSupplier(id));           // đã dùng → chỉ ngừng sử dụng
        w.SetSupplierActive(id, false);
        Assert.Empty(w.Suppliers(activeOnly: true));
        var id2 = w.AddSupplier(Sup("NCC2", "Chưa dùng")); w.DeleteSupplier(id2);
        Assert.Single(w.Suppliers());
        Assert.Contains(new Queries(f.C).Audit(new AuditFilter()), a => a.Group == "Nhà cung cấp");
    }

    [Fact]
    public void MaterialInfo_EditableInCustomerEdition_AndValidated()
    {
        using var f = new Fixture(); var w = new WarehouseInfoService(f.C);
        MasterData.Locked = true;
        try
        {
            w.SetMaterialInfo("VAI", new MaterialInfo("Vải", "Xanh navy", "Khổ 1m5", null, 50m, 500m, "K1-T2"));
            Assert.Throws<BusinessException>(() => w.SetMaterialInfo("VAI", new MaterialInfo(MinQty: 10m, MaxQty: 5m)));
            Assert.Throws<BusinessException>(() => w.SetMaterialInfo("VAI", new MaterialInfo(MinQty: -1m)));
        }
        finally { MasterData.Locked = false; }
        var m = new Queries(f.C).Materials().Single(x => x.Code == "VAI");
        Assert.Equal(("Vải", "Xanh navy", "Khổ 1m5", 50m, 500m, "K1-T2"), (m.Group, m.Color, m.Spec, m.MinQty, m.MaxQty, m.Location));
        Assert.Equal(new[] { "Vải" }, w.Groups());
    }

    [Fact]
    public void Receipt_PartiesAndChecks_DiffNeedsNote_ReportShowsDiff()
    {
        using var f = new Fixture(); var w = new WarehouseInfoService(f.C);
        var sup = w.AddSupplier(Sup("NCC1", "Dệt A"));
        var d = f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 98m), ("CHI", 10m) }, customerId: f.Cust);
        w.SetReceiptParties(d, sup, "Tài xế B", "Thủ kho C");
        Assert.Throws<BusinessException>(() => w.SetLineChecks(d, new[] { new LineCheck("VAI", 100m, null) }));   // lệch mà không ghi chú
        w.SetLineChecks(d, new[] { new LineCheck("VAI", 100m, "Thiếu 2 m, đầu cây lỗi"), new LineCheck("CHI", 10m, null) });
        f.Stock.Confirm(d);
        Assert.Throws<BusinessException>(() => w.SetReceiptParties(d, null, null, null));
        Assert.Equal(98m, f.Stock.OnHand("VAI"));                                 // ghi sổ theo thực nhập
        var doc = new Queries(f.C).Docs("IN").Single();
        Assert.Equal(("NCC1 – Dệt A", "Tài xế B", "Thủ kho C"), (doc.Supplier, doc.Deliverer, doc.Receiver));
        var rows = Rep(f).ReceiptReport(new ReportFilter(DateTime.Today, DateTime.Today)).Rows;
        var vai = rows.Single(r => (string)r[5]! == "VAI");
        Assert.Equal((100m, 98m, -2m, "Thiếu 2 m, đầu cây lỗi", "Đã xác nhận"), ((decimal?)vai[9], (decimal)vai[10]!, (decimal?)vai[11], (string)vai[12]!, (string)vai[16]!));
        var sr = Rep(f).SupplierReport(new ReportFilter()).Rows.Single();
        Assert.Equal((1, 2, 1, 0, 50.0m), ((int)sr[3]!, (int)sr[4]!, (int)sr[5]!, (int)sr[6]!, (decimal?)sr[7]));
    }

    [Fact]
    public void Thresholds_LowOverAndPendingColumns()
    {
        using var f = new Fixture(); var w = new WarehouseInfoService(f.C);
        w.SetMaterialInfo("VAI", new MaterialInfo("Vải", MinQty: 50m, MaxQty: 200m));
        w.SetMaterialInfo("KHOA", new MaterialInfo("Phụ liệu", MaxQty: 100m));
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 60m), ("KHOA", 150m) }));
        f.Stock.CreateDraft("IN", "N2", new[] { ("VAI", 30m) });                   // chờ nhập
        f.Stock.CreateDraft("OUT", "X1", new[] { ("VAI", 15m) });                  // chờ xuất → khả dụng 45 ≤ min 50
        var low = Rep(f).LowStock(new ReportFilter()).Rows.Single();
        Assert.Equal(("VAI", 60m, 45m, 30m, 125m, "Sắp hết"), ((string)low[0]!, (decimal)low[4]!, (decimal)low[5]!, (decimal)low[8]!, (decimal)low[9]!, (string)low[11]!));   // 200 − 45 − 30
        var over = Rep(f).OverStock(new ReportFilter()).Rows.Single();
        Assert.Equal(("KHOA", 50m), ((string)over[0]!, (decimal)over[6]!));
        var cur = Rep(f).CurrentStock(new ReportFilter(MaterialCode: "KHOA")).Rows.Single();
        Assert.Equal("Vượt tối đa", cur[10]);
        var nxt = Rep(f).InOutStock(new ReportFilter(DateTime.Today, DateTime.Today, MaterialCode: "VAI")).Rows.Single();
        Assert.Equal((60m, 30m, 15m, 45m), ((decimal)nxt[11]!, (decimal)nxt[12]!, (decimal)nxt[13]!, (decimal)nxt[14]!));
        var grp = Rep(f).StockByGroup(new ReportFilter()).Rows;
        Assert.Equal(3, grp.Count);                                               // Phụ liệu/cái, Vải/m, (chưa phân nhóm)/cuộn – không cộng lẫn ĐVT
        Assert.Equal(1, grp.Single(r => (string)r[0]! == "Vải")[6]);
    }

    [Fact]
    public void SlowMoving_ByDaysWithoutIssue()
    {
        using var f = new Fixture();
        var d = f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 10m), ("CHI", 5m) });
        f.Stock.SetDocDate(d, DateTime.Today.AddDays(-20)); f.Stock.Confirm(d);
        var x = f.Stock.CreateDraft("OUT", "X1", new[] { ("CHI", 1m) }); f.Stock.Confirm(x);   // CHI xuất hôm nay
        var rows = Rep(f).SlowMoving(new ReportFilter(SlowDays: 10)).Rows;
        Assert.Equal(("VAI", 20), ((string)rows.Single()[0]!, (int)rows.Single()[7]!));
        Assert.Empty(Rep(f).SlowMoving(new ReportFilter(SlowDays: 30)).Rows);
    }

    [Fact]
    public void Dashboard_CountsAndChartsPerUnit()
    {
        using var f = new Fixture(); var w = new WarehouseInfoService(f.C);
        w.SetMaterialInfo("VAI", new MaterialInfo("Vải", MinQty: 50m));
        f.Stock.Confirm(f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 40m), ("KHOA", 300m) }));
        f.Stock.Confirm(f.Stock.CreateDraft("OUT", "X1", new[] { ("VAI", 10m) }));
        f.Stock.CreateDraft("IN", "N2", new[] { ("CHI", 3m) });
        var dash = new DashboardService(f.C, f.Stock).Load(new DashFilter(DateTime.Today.AddDays(-6), DateTime.Today, Unit: "m"), f.Orders);
        Assert.Equal((3, 2, 1, 1, 1, 1), (dash.Materials, dash.MaterialsInStock, dash.ReceiptsToday, dash.IssuesToday, dash.Low, dash.DraftIn));
        Assert.Equal(("m", 40m, 10m), (dash.Unit, dash.InQty, dash.OutQty));      // chỉ cộng trong ĐVT m
        Assert.Equal(7, dash.Trend.Count);
        Assert.Equal((40m, 10m), (dash.Trend[^1].In, dash.Trend[^1].Out));
        Assert.Equal(("VAI", 30m), (dash.TopStock.Single().Label, dash.TopStock.Single().Value));
        Assert.Equal(30m, dash.StockByUnit.Single(u => u.Unit == "m").Qty);
    }
}
