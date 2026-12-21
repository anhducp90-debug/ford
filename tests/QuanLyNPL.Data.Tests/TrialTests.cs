using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Gói dùng thử: mỗi khách hàng 1 gói cho 1 mã hàng đơn giản.</summary>
[Collection("MasterData")]
public class TrialTests
{
    static readonly (string priv, string pub) Key = ConfigService.NewKeyPair();
    static string[] Trust => new[] { Key.pub };
    static readonly MachineIdentity A = MachineIdentity.FromSeed("WIN|TRIAL-A"), B = MachineIdentity.FromSeed("WIN|TRIAL-B");

    static Fixture Vendor(out long prod2)
    {
        var f = new Fixture();
        f.BomAll(new DateTime(2026, 1, 1), new[] { new BomLineInput("VAI", "*", 1m) });
        prod2 = f.Cat.AddProduct(f.Cust, "MH2", "Mã hàng 2", f.Grid);
        var v2 = f.Cat.AddVariant(prod2, "AO2", "Áo", "Áo", 1);
        var b = f.Bom.CreateBom(v2, BomType.SanXuat);
        f.Bom.AddVersion(b, new DateTime(2026, 1, 1), new List<BomLineInput> { new("CHI", "*", 1m) });
        return f;
    }

    static void As(MachineIdentity m, Action a)
    {
        var old = MachineIdentity.Current;
        MachineIdentity.Current = m; MasterData.Locked = true; MasterData.Bound = true;
        try { a(); }
        finally { MachineIdentity.Current = old; MasterData.Locked = false; MasterData.Bound = false; MachineLock.Reset(); }
    }

    [Fact]
    public void Vendor_IssuesOneTrialPerCustomerAndMachine()
    {
        using var v = Vendor(out var prod2);
        var svc = new ConfigService(v.C);
        svc.Export(v.Prod, "", null, Key.priv, machineCode: A.Code, trial: true);
        svc.Export(v.Prod, "", null, Key.priv, machineCode: A.Code, trial: true);   // phát hành lại cùng mã hàng: được
        Assert.Contains("chỉ dùng thử 1 mã hàng", Assert.Throws<BusinessException>(() => svc.Export(prod2, "", null, Key.priv, machineCode: B.Code, trial: true)).Message);
        Assert.Throws<BusinessException>(() => svc.Export(v.Prod, "", null, Key.priv, trial: true));                  // phải gắn máy
        svc.Export(prod2, "", null, Key.priv, machineCode: A.Code);                                                // gói chính thức: không giới hạn
    }

    [Fact]
    public void Vendor_RejectsNonSimpleProduct()
    {
        using var v = Vendor(out _);
        for (var i = 0; i < TrialLimits.MaxVariants; i++) v.Cat.AddVariant(v.Prod, "X" + i, "Thêm " + i, "Khác", 1);
        Assert.Contains("không phải mã hàng đơn giản", Assert.Throws<BusinessException>(() =>
            new ConfigService(v.C).Export(v.Prod, "", null, Key.priv, machineCode: A.Code, trial: true)).Message);
    }

    [Fact]
    public void Customer_InstallsOnlyOneTrial()
    {
        using var v1 = Vendor(out _);
        var trial1 = new ConfigService(v1.C).Export(v1.Prod, "", null, Key.priv, machineCode: A.Code, trial: true);
        using var v2 = Vendor(out var p2);   // giả lập gói dùng thử thứ hai (dữ liệu nhà cung cấp khác)
        var trial2 = new ConfigService(v2.C).Export(p2, "", null, Key.priv, machineCode: A.Code, trial: true);
        As(A, () =>
        {
            using var c = Db.Open(":memory:");
            var svc = new ConfigService(c);
            var pv = svc.Preview(trial1, Trust);
            Assert.True(pv.Data.Trial);
            svc.Apply(pv);
            Assert.Equal("KH1/MH1", svc.InstalledTrial);
            Assert.True(svc.Preview(trial1, Trust).CanApply);                       // cài lại gói đang dùng thử: được
            var second = svc.Preview(trial2, Trust);
            Assert.False(second.CanApply);
            Assert.Contains(second.Errors, e => e.Contains("Đã dùng thử mã hàng KH1/MH1"));
        });
    }
}

/// <summary>Cài gói cấu hình là một giao dịch: sự cố giữa chừng → không ghi gì.</summary>
[Collection("MasterData")]
public class ConfigAtomicTests
{
    [Fact]
    public void FailureMidInstall_LeavesDataUnchanged()
    {
        var (priv, pub) = ConfigService.NewKeyPair();
        using var v = new Fixture();
        v.BomAll(new DateTime(2026, 1, 1), new[] { new BomLineInput("VAI", "*", 1m) });
        var pkg = new ConfigService(v.C).Export(v.Prod, "", null, priv);
        using var c = Db.Open(":memory:");
        var svc = new ConfigService(c);
        var pv = svc.Preview(pkg, new[] { pub });
        ConfigService.FailAfterCatalog = () => throw new IOException("mất điện giả lập");
        try { Assert.Throws<IOException>(() => svc.Apply(pv)); }
        finally { ConfigService.FailAfterCatalog = null; }
        var q = new Queries(c);
        Assert.Empty(q.Customers()); Assert.Empty(q.Materials()); Assert.Empty(q.Products()); Assert.Empty(svc.Installed());
        svc.Apply(svc.Preview(pkg, new[] { pub }));                                     // cài lại sau sự cố: bình thường
        Assert.Single(svc.Installed());
        Assert.NotEmpty(q.Products());
    }
}
