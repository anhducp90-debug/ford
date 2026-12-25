using System.Text;
using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Gói tính năng (Core / Kho NPL / Kho TP) và gói cấu hình nhiều mã hàng / theo khách hàng.</summary>
[Collection("MasterData")]
public class FeatureBundleTests
{
    static readonly (string priv, string pub) Key = ConfigService.NewKeyPair();
    static string[] Trust => new[] { Key.pub };
    static readonly MachineIdentity A = MachineIdentity.FromSeed("WIN|MAY-TN-A"), B = MachineIdentity.FromSeed("WIN|MAY-TN-B");

    static void As(MachineIdentity m, Action a)
    {
        var old = MachineIdentity.Current;
        MachineIdentity.Current = m; MasterData.Locked = true; MasterData.Bound = true; Features.Enforced = true;
        try { a(); }
        finally { MachineIdentity.Current = old; MasterData.Locked = false; MasterData.Bound = false; Features.Enforced = false; Features.Reset(); MachineLock.Reset(); }
    }

    static Fixture Vendor()
    {
        var f = new Fixture();
        f.BomAll(new DateTime(2026, 1, 1), new[] { new BomLineInput("VAI", "*", 1m) });
        return f;
    }

    [Fact]
    public void FeatureLicense_MachineBound_Expiry_Serial_Guard()
    {
        using var v = Vendor();
        Assert.Contains("Core", Assert.Throws<BusinessException>(() => Features.Export(v.C, A.Code, new[] { new FeatureGrant(Features.Tp, null) }, "", null, Key.priv)).Message);
        var tpEnd = DateTime.Today.AddDays(10);
        var pkg1 = Features.Export(v.C, A.Code, new[] { new FeatureGrant(Features.Core, null), new FeatureGrant(Features.Tp, tpEnd) }, "Gói thử", null, Key.priv);
        var pkg2 = Features.Export(v.C, A.Code, new[] { new FeatureGrant(Features.Core, null), new FeatureGrant(Features.Npl, null), new FeatureGrant(Features.Tp, null) }, "", null, Key.priv);
        Assert.DoesNotMatch("[\"\\\\]CORE[\"\\\\]", Encoding.UTF8.GetString(pkg1));                     // nội dung mã hóa theo máy (dò mã có dấu nháy: base64 có thể tự chứa chữ CORE)

        As(B, () =>
        {
            using var c = Db.Open(":memory:");
            Assert.Contains("cấp cho máy " + A.Short, Assert.Throws<BusinessException>(() => Features.Install(c, pkg1, Trust)).Message);
        });
        As(A, () =>
        {
            using var c = Db.Open(":memory:");
            Features.Load(c, Trust);
            Assert.False(Features.Has(Features.Core)); Assert.False(Features.Has(Features.Tp));       // chưa cài: không có gì
            Assert.Throws<BusinessException>(() => new ConfigService(c).Preview(pkg1, Trust));         // gói tính năng không mở bằng xem trước gói cấu hình
            var lic = Features.Install(c, pkg1, Trust);
            Assert.Equal(1, lic.Serial);
            Assert.True(Features.Has(Features.Core) && Features.Has(Features.Tp) && !Features.Has(Features.Npl));
            Assert.Equal(10, Features.State(Features.Tp).DaysLeft);
            Assert.Contains("chưa được cấp phép", Features.LockText(Features.Npl));
            // tầng dữ liệu: không thêm chứng từ NPL khi chưa có Kho NPL; bảng khác vẫn ghi được
            Assert.Contains("Kho NPL", Assert.Throws<BusinessException>(() => Db.Exec(c, "INSERT INTO stock_doc(doc_no) VALUES('X')")).Message);
            Db.Exec(c, "INSERT INTO app_setting(key,value) VALUES('a','b')");
            using (Features.Unlock())
            {   // mở khóa (cài gói cấu hình, phục hồi): không bị chặn bởi gói tính năng (lỗi nếu có chỉ do ràng buộc dữ liệu)
                var ex = Record.Exception(() => Db.Exec(c, "INSERT INTO stock_doc(doc_no) VALUES('X')"));
                Assert.False(ex is BusinessException be && be.Message.Contains("Kho NPL"));
            }
            // nạp lại (mở phần mềm): vẫn đúng; dữ liệu bị sửa → coi như chưa cấp
            Features.Load(c, Trust);
            Assert.True(Features.Has(Features.Tp));
            Db.Exec(c, "UPDATE app_setting SET value=$v WHERE key='feature_license'", null, ("$v", Convert.ToBase64String(Encoding.UTF8.GetBytes("{\"Payload\":\"x\"}"))));
            Features.Load(c, Trust);
            Assert.False(Features.Has(Features.Core));
            // gói mới (số 2) thay gói cũ; không cài lại gói cũ hơn
            Features.Install(c, pkg2, Trust);
            Assert.True(Features.Has(Features.Npl) && Features.State(Features.Tp).Expires is null);
            Assert.Contains("cũ hơn", Assert.Throws<BusinessException>(() => Features.Install(c, pkg1, Trust)).Message);
        });
    }

    [Fact]
    public void Licensed_SelfDeclare_ByFeature_AndCopiedDataViewOnly()
    {
        using var v = Vendor();
        var core = Features.Export(v.C, A.Code, new[] { new FeatureGrant(Features.Core, null), new FeatureGrant(Features.Tp, null) }, "", null, Key.priv);
        var path = Path.Combine(Path.GetTempPath(), $"tn_{Guid.NewGuid():N}.db");
        try
        {
            As(A, () =>
            {
                using var c = Db.Open(path);
                Features.Install(c, core, Trust);
                MasterData.Locked = false; MasterData.NplLocked = true;                                   // = Edition.ApplyRights với Core + Kho TP
                var cat = new CatalogRepository(c);
                var k = cat.AddCustomer("KHT", "Khách tự khai");                                          // Core: tự khai báo khách hàng, lưới size, mã hàng
                var g = cat.AddGrid("GT", "Lưới", new[] { ("S", (string?)null, (string?)null) });
                cat.AddProduct(k, "MHT", "Mã tự khai", g);
                Assert.Contains("Kho NPL", Assert.Throws<BusinessException>(() => cat.AddMaterial("VT1", "Vải", "m", k)).Message);   // NPL / BOM cần Kho NPL
                MachineLock.Check(c, Trust);
                Assert.False(MachineLock.ViewOnly);                                                       // tự khai báo khi có gói tính năng của máy này: hợp lệ
            });
            As(B, () =>
            {   // dữ liệu chép sang máy khác: gói tính năng không hợp lệ ở đây → chỉ xem
                using var c = Db.Open(path);
                Features.Load(c, Trust);
                Assert.Null(Features.Current);
                MachineLock.Check(c, Trust);
                Assert.True(MachineLock.ViewOnly);
            });
        }
        finally { MasterData.NplLocked = false; Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); File.Delete(path); }
    }

    [Fact]
    public void FeatureExpiry_ClockRollback_DoesNotExtend()
    {
        using var v = Vendor();
        var pkg = Features.Export(v.C, A.Code, new[] { new FeatureGrant(Features.Core, DateTime.Today) }, "", null, Key.priv);
        As(A, () =>
        {
            using var c = Db.Open(":memory:");
            Features.Install(c, pkg, Trust);
            Assert.True(Features.Has(Features.Core));                                                     // dùng được hết ngày hết hạn
            Db.Exec(c, "UPDATE app_setting SET value=$d WHERE key='feature_seen'", null, ("$d", DateTime.Today.AddDays(3).ToString("yyyy-MM-dd")));
            Features.Load(c, Trust);                                                                         // đã từng thấy ngày sau hạn → lùi đồng hồ không gia hạn được
            Assert.False(Features.Has(Features.Core));
            Assert.Contains("hết hạn", Features.LockText(Features.Core));
            Assert.Contains("Core", Features.LockText(Features.Tp));                                       // Core hết hạn → tính năng khác cũng khóa
        });
    }

    [Fact]
    public void Bundle_ManyProducts_PerCustomer_AtomicInstall()
    {
        using var v = Vendor();
        var q = new Queries(v.C);
        var cust = q.Customers().First();
        var grid = q.Products().First().GridId;
        var p2 = v.Cat.AddProduct(cust.Id, "MH2", "Mã hai", grid);
        var vr = v.Cat.AddVariant(p2, "AO2", "Áo hai", "Áo", 1);
        new BomRepository(v.C).AddVersion(new BomRepository(v.C).CreateBom(vr, BomType.SanXuat), new DateTime(2026, 1, 1), new[] { new BomLineInput("VAI", "*", 2m) });
        v.Cat.AddProduct(cust.Id, "MH3", "Chưa có BOM", grid);                                                // theo khách: bỏ qua, báo lại
        v.Cat.AddMaterial("CHI_LE", "Chỉ chưa dùng", "cuộn", cust.Id);                                       // theo khách: NPL chưa dùng trong BOM vẫn đi kèm
        Db.Exec(v.C, "UPDATE customer SET address='12 Đường A', phone='0909000000' WHERE id=$i", null, ("$i", cust.Id));
        var svc = new ConfigService(v.C);

        var (byProd, items1, _) = svc.ExportBundle(new[] { v.Prod, p2 }, "", null, Key.priv, A.Code);
        Assert.Equal(new[] { 1, 1 }, items1.Select(i => i.Version));
        var (byCust, items, skipped) = svc.ExportBundle(Array.Empty<long>(), "", null, Key.priv, A.Code, cust.Id);
        Assert.Equal(new[] { 2, 2 }, items.Select(i => i.Version));                                           // mỗi mã tăng phiên bản riêng
        Assert.Single(skipped); Assert.Contains("MH3", skipped[0]);
        Assert.Contains(items.SelectMany(i => i.Materials), m => m.Code == "CHI_LE");

        As(B, () =>
        {
            using var c = Db.Open(":memory:");
            Assert.Contains("cấp cho máy " + A.Short, Assert.Throws<BusinessException>(() => new ConfigService(c).PreviewBundle(byCust, Trust)).Message);
        });
        As(A, () =>
        {
            using var c = Db.Open(":memory:");
            var s = new ConfigService(c);
            var pv = s.PreviewBundle(byCust, Trust);
            Assert.Equal(2, pv.Items.Count); Assert.True(pv.CanApply);
            s.ApplyMany(pv.Items);
            var qc = new Queries(c);
            Assert.Equal(new[] { "MH1", "MH2" }, qc.Products().Select(p => p.Code).OrderBy(x => x));
            Assert.Contains(qc.Materials(), m => m.Code == "CHI_LE");
            Assert.Equal(("12 Đường A", "0909000000"), Contacts.OfCustomer(c, qc.Customers().First().Id));
            Assert.Equal(2, s.Installed().Count);                                                            // ghi lịch sử từng mã
            Assert.False(MachineLock.ViewOnly);
            // khách sửa liên hệ trên máy mình: cài lại không ghi đè
            Db.Exec(c, "UPDATE customer SET phone='0912345678'");
            s.ApplyMany(s.PreviewBundle(byCust, Trust).Items);
            Assert.Equal("0912345678", Contacts.OfCustomer(c, qc.Customers().First().Id).phone);
            // cài tất cả hoặc không: mã thứ hai lỗi → mã đầu cũng không đổi
            var bad = s.PreviewBundle(byProd, Trust).Items;
            var broken = new List<ConfigPreview> { bad[0] with { Data = bad[0].Data with { ProductName = "ĐỔI TÊN" } }, bad[1] with { Data = bad[1].Data with { GridCode = "KHONG_CO" } } };
            Assert.Throws<BusinessException>(() => s.ApplyMany(broken));
            Assert.DoesNotContain(qc.Products(), p => p.Name == "ĐỔI TÊN");
        });
    }
}
