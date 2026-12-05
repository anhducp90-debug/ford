using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Bản 2.11.0: bản Khách hàng – dữ liệu khai báo chỉ ghi được qua gói cấu hình đã ký.</summary>
[Collection("MasterData")]   // MasterData.Locked là trạng thái dùng chung: không chạy song song với test khác của nhóm này
public class EditionTests
{
    [Fact]
    public void Locked_BlocksManualDeclaration_ButAllowsSignedPackageAndOperations()
    {
        using var vendor = new Fixture();
        vendor.BomAll(new DateTime(2026, 1, 1), new[] { new BomLineInput("VAI", "*", 1m) });
        var (priv, pub) = ConfigService.NewKeyPair();
        var pkg = new ConfigService(vendor.C).Export(vendor.Prod, "MH1", null, priv, machineCode: MachineIdentity.Current.Code);
        using var cust = new Fixture();
        MasterData.Locked = true;
        try
        {
            Assert.Contains("Bản Khách hàng", Assert.Throws<BusinessException>(() => cust.Cat.AddMaterial("X", "X", "m", cust.Cust)).Message);
            Assert.Throws<BusinessException>(() => cust.Cat.AddCustomer("KH9", "K"));
            Assert.Throws<BusinessException>(() => cust.Bom.CreateBom(cust.VAo, BomType.SanXuat));
            Assert.Throws<BusinessException>(() => new DeleteService(cust.C).DeleteMaterial("CHI"));
            Assert.Throws<BusinessException>(() => cust.Cat.UpdateProduct(cust.Prod, "Đổi tên"));
            // cài gói cấu hình đã ký, cấp cho máy này: được
            var cfg = new ConfigService(cust.C);
            var pv = cfg.Preview(pkg, new[] { pub });
            Assert.True(pv.CanApply, string.Join("; ", pv.Errors));
            cfg.Apply(pv);
            Assert.NotEmpty(new Queries(cust.C).BomVersions(cust.Bom.Find(cust.VAo, BomType.ToCat)!.Value));
            // nghiệp vụ kho / đơn hàng: được
            var o = cust.Orders.CreateOrder(cust.Prod, "DH1", DateTime.Today, new[] { new OrderLine("110/56", 5) });
            cust.Stock.Confirm(cust.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 100m) }));
            var d = cust.IssueDraft(o, "X1"); cust.Iss.FillActualFromSuggested(d); cust.Stock.Confirm(d);
            Assert.Equal(90m, cust.Stock.OnHand("VAI"));
            // quy đổi mặc định và trạng thái mục khai báo: chỉ qua gói cấu hình (hệ số theo lô vẫn sửa khi nhập kho)
            Assert.Throws<BusinessException>(() => cust.Cat.SetMaterialConversion("VAI", "kg", 3m));
            Assert.Throws<BusinessException>(() => cust.Cat.SetProductActive(cust.Prod, false));
            Assert.Throws<BusinessException>(() => cust.Cat.SetMaterialActive("VAI", false));
        }
        finally { MasterData.Locked = false; }
    }
}
