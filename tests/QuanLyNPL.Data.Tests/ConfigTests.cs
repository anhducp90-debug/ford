using System.Text;
using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Gói cấu hình mã hàng: nhà cung cấp xuất + ký, người dùng cài (ghi đè / ghi thêm), có phiên bản.</summary>
public class ConfigTests
{
    static readonly (string priv, string pub) Key = ConfigService.NewKeyPair();
    static string[] Trust => new[] { Key.pub };

    static Fixture Vendor()
    {
        var f = new Fixture();   // KH1 / MH1, lưới 110/56, 110/60, 120/60, chủng loại AO, QUAN
        f.Cat.SetMaterialConversion("VAI", "kg", 3.2m);
        f.Bom.AddVersion(f.Bom.CreateBom(f.VAo, BomType.ToCat), new DateTime(2026, 1, 1), new[] { new BomLineInput("VAI", "V:110", 1.2m, 3, "Thân"), new BomLineInput("VAI", "*", 0.1m, 0, "Túi") });
        f.Bom.AddVersion(f.Bom.CreateBom(f.VQuan, BomType.ToCat), new DateTime(2026, 1, 1), new[] { new BomLineInput("VAI", "*", 1m) });
        f.Bom.AddVersion(f.Bom.CreateSetBom(f.Prod, BomType.DongGoi), new DateTime(2026, 1, 1), new[] { new BomLineInput("KHOA", "*", 1m) });
        return f;
    }

    static Microsoft.Data.Sqlite.SqliteConnection Empty() => Db.Open(":memory:");

    [Fact]
    public void Export_Install_IntoEmptyApp_EverythingWorks()
    {
        using var v = Vendor();
        var file = new ConfigService(v.C).Export(v.Prod, "Bộ đồng phục MH1", "bản đầu", Key.priv);
        using var c = Empty();
        var svc = new ConfigService(c);
        var pv = svc.Preview(file, Trust);
        Assert.True(pv.CanApply, string.Join("; ", pv.Errors));
        Assert.Equal(("KH1/MH1", 1, (int?)null), (pv.Data.Id, pv.Data.Version, pv.InstalledVersion));
        Assert.Contains(pv.Adds, a => a.StartsWith("Khách hàng KH1"));
        Assert.Equal(2, pv.Data.Materials.Count);                                   // chỉ NPL dùng trong BOM: VAI, KHOA (không có CHI)
        svc.Apply(pv);
        var q = new Queries(c);
        var prod = q.Products().Single();
        Assert.Equal(("MH1", "KH1", 2), (prod.Code, prod.CustomerCode, prod.VariantCount));
        Assert.Equal(3, q.Boms(prod.Id).Count);
        Assert.Equal(("kg", 3.2m), (q.Materials().Single(m => m.Code == "VAI").AltUnit, q.Materials().Single(m => m.Code == "VAI").AltFactor!.Value));
        var o = new OrderService(c).CreateOrder(prod.Id, "DH1", new DateTime(2026, 3, 1), new[] { new OrderLine("110/56", 10), new OrderLine("120/60", 10) });
        var d = new OrderService(c).CalculateDemand(o);
        Assert.True(d.IsComplete, string.Join("; ", d.Issues.Select(i => i.Message)));
        Assert.Equal(10 * (1.2m * 1.03m + 0.1m) + 10 * 0.1m + 20 * 1m, d.TotalByMaterial["VAI"]);   // vóc 120 không dùng phần thân
        Assert.Equal(20m, d.TotalByMaterial["KHOA"]);
        Assert.Equal(1, svc.Installed().Single().Version);
    }

    [Fact]
    public void Tampered_OrForeignKey_IsRejected()
    {
        using var v = Vendor();
        var file = new ConfigService(v.C).Export(v.Prod, "", null, Key.priv);
        var text = Encoding.UTF8.GetString(file).Replace("1.2", "0.2");          // sửa định mức trong gói
        Assert.Contains("đã bị sửa", Assert.Throws<BusinessException>(() => ConfigService.Verify(Encoding.UTF8.GetBytes(text), Trust)).Message);
        var other = ConfigService.NewKeyPair();
        var fake = ConfigService.Sign(new ConfigService(v.C).Build(v.Prod, 9, "", null), other.privatePem);
        Assert.Throws<BusinessException>(() => ConfigService.Verify(fake, Trust));
        Assert.Throws<BusinessException>(() => ConfigService.Verify(Encoding.UTF8.GetBytes("không phải gói"), Trust));
    }

    [Fact]
    public void NewVersion_OverwritesChanged_AddsNew_KeepsHistory()
    {
        using var v = Vendor();
        var svcV = new ConfigService(v.C);
        var f1 = svcV.Export(v.Prod, "", null, Key.priv);
        using var c = Empty();
        var svc = new ConfigService(c);
        svc.Apply(svc.Preview(f1, Trust));
        // Cài lại đúng gói: không đổi gì
        var again = svc.Preview(f1, Trust);
        Assert.True(again.SameAsInstalled);
        Assert.Empty(again.Adds); Assert.Empty(again.Updates);
        // Nhà cung cấp sửa: đổi tên NPL, đổi định mức quần, thêm chủng loại mũ + BOM
        v.Cat.UpdateMaterial("VAI", "Vải chính kaki", "m", null);
        v.Bom.AddVersion(v.Bom.Find(v.VQuan, BomType.ToCat)!.Value, new DateTime(2026, 2, 1), new[] { new BomLineInput("VAI", "*", 1.1m) });
        var mu = v.Cat.AddVariant(v.Prod, "MU", "Mũ", "Khác", 1);
        v.Bom.AddVersion(v.Bom.CreateBom(mu, BomType.ToCat), new DateTime(2026, 2, 1), new[] { new BomLineInput("VAI", "*", 0.2m) });
        var f2 = svcV.Export(v.Prod, "", null, Key.priv);
        var pv = svc.Preview(f2, Trust);
        Assert.Equal((2, (int?)1), (pv.Data.Version, pv.InstalledVersion));
        Assert.Contains(pv.Updates, u => u.StartsWith("NPL VAI: tên"));
        Assert.Contains(pv.Updates, u => u.Contains("chủng loại QUAN") && u.Contains("phiên bản mới v2"));
        Assert.Contains(pv.Adds, a => a.StartsWith("Chủng loại MU"));
        Assert.Contains(pv.Unchanged, u => u.Contains("chủng loại AO"));
        svc.Apply(pv);
        var q = new Queries(c); var prod = q.Products().Single();
        Assert.Equal("Vải chính kaki", q.Materials().Single(m => m.Code == "VAI").Name);
        var quanBom = q.Boms(prod.Id).Single(b => b.VariantCode == "QUAN");
        Assert.Equal(2, q.BomVersions(quanBom.Id).Count);                              // giữ phiên bản cũ
        Assert.Equal(1, q.BomVersions(q.Boms(prod.Id).Single(b => b.VariantCode == "AO").Id).Count);   // không đổi → không thêm phiên bản
        Assert.Equal(3, prod.VariantCount);
        Assert.Equal(new[] { 2, 1 }, svc.Installed().Select(i => i.Version));
    }

    [Fact]
    public void Conflicts_BlockInstall_NothingWritten()
    {
        using var v = Vendor();
        var file = new ConfigService(v.C).Export(v.Prod, "", null, Key.priv);
        using var c = Empty();
        var cat = new CatalogRepository(c);
        var other = cat.AddCustomer("KH9", "Khách khác");
        cat.AddMaterial("VAI", "Vải của khách khác", "m", other);                  // mã NPL đã thuộc khách hàng khác
        var svc = new ConfigService(c);
        var pv = svc.Preview(file, Trust);
        Assert.False(pv.CanApply);
        Assert.Contains(pv.Errors, e => e.Contains("NPL VAI") && e.Contains("KH9"));
        Assert.Throws<BusinessException>(() => svc.Apply(pv));
        Assert.Empty(new Queries(c).Products());
    }

    [Fact]
    public void ShippedPublicKey_IsValid() => Assert.All(ConfigKeys.Trusted, k => Assert.Equal(12, ConfigService.KeyId(k).Length));
}
