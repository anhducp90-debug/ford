using System.Text;
using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Bản 2.12.0: mỗi gói cấu hình chỉ dùng cho một máy; dữ liệu chép sang máy khác → chỉ xem.</summary>
[Collection("MasterData")]
public class MachineBindingTests
{
    static readonly (string priv, string pub) Key = ConfigService.NewKeyPair();
    static string[] Trust => new[] { Key.pub };
    static readonly MachineIdentity A = MachineIdentity.FromSeed("WIN|MAY-A"), B = MachineIdentity.FromSeed("WIN|MAY-B");

    static Fixture Vendor()
    {
        var f = new Fixture();
        f.BomAll(new DateTime(2026, 1, 1), new[] { new BomLineInput("VAI", "*", 1m) });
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
    public void MachineCode_RoundTrip_AndTypoRejected()
    {
        Assert.NotEqual(A.Code, B.Code);
        Assert.Equal(14, A.Code.Split('-').Length);
        Assert.Equal(A.Fp, MachineIdentity.ParseCode(A.Code).fp);
        Assert.Equal(A.Fp, MachineIdentity.ParseCode(A.Code.Replace("-", " ").ToLowerInvariant()).fp);   // dán lẫn khoảng trắng / chữ thường
        var typo = (A.Code[0] == 'A' ? "B" : "A") + A.Code[1..];
        Assert.Throws<BusinessException>(() => MachineIdentity.ParseCode(typo));
        Assert.Throws<BusinessException>(() => MachineIdentity.ParseCode(A.Code[..20]));
        Assert.Equal(A.Fp, MachineIdentity.FromSeed("WIN|MAY-A").Fp);                                    // cố định theo máy
    }

    [Fact]
    public void Package_InstallsOnlyOnTargetMachine()
    {
        using var v = Vendor();
        var pkg = new ConfigService(v.C).Export(v.Prod, "", null, Key.priv, machineCode: A.Code);
        // nội dung đã mã hóa: mã NPL không còn dạng chữ trong JSON ("VAI" có dấu nháy). Không dò chuỗi VAI trần – phần mã hóa viết base64
        // (A–Z a–z 0–9 + /) nên ~2% số lần tự có 3 chữ V-A-I liền nhau, làm bài kiểm tra hỏng ngẫu nhiên (đo: 9/400 gói)
        Assert.DoesNotMatch("[\"\\\\]VAI[\"\\\\]", Encoding.UTF8.GetString(pkg));
        Assert.DoesNotContain("Vải chính", Encoding.UTF8.GetString(pkg));
        As(B, () =>
        {
            using var c = Db.Open(":memory:");
            var ex = Assert.Throws<BusinessException>(() => new ConfigService(c).Preview(pkg, Trust));
            Assert.Contains("cấp cho máy " + A.Short, ex.Message);
            // sửa dấu máy ngoài vỏ gói cho khớp máy B: vẫn không giải mã được
            var forged = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(pkg).Replace(A.Fp, B.Fp));
            Assert.Contains("Không giải mã", Assert.Throws<BusinessException>(() => new ConfigService(c).Preview(forged, Trust)).Message);
        });
        As(A, () =>
        {
            using var c = Db.Open(":memory:");
            var svc = new ConfigService(c);
            svc.Apply(svc.Preview(pkg, Trust));
            Assert.Equal(A.Fp, svc.Installed().Single().Machine);
            MachineLock.Check(c, Trust);
            Assert.False(MachineLock.ViewOnly, MachineLock.Reason);
        });
    }

    [Fact]
    public void CustomerEdition_RejectsUnboundPackage_AdminAccepts()
    {
        using var v = Vendor();
        var pkg = new ConfigService(v.C).Export(v.Prod, "", null, Key.priv);
        As(A, () =>
        {
            using var c = Db.Open(":memory:");
            Assert.Contains("không gắn với máy", Assert.Throws<BusinessException>(() => new ConfigService(c).Preview(pkg, Trust)).Message);
        });
        using var admin = Db.Open(":memory:");
        Assert.True(new ConfigService(admin).Preview(pkg, Trust).CanApply);
    }

    [Fact]
    public void CopiedData_OnOtherMachine_IsViewOnly_UntilPackageForThisMachine()
    {
        using var v = Vendor();
        var forA = new ConfigService(v.C).Export(v.Prod, "", null, Key.priv, machineCode: A.Code);
        var forB = new ConfigService(v.C).Export(v.Prod, "", null, Key.priv, machineCode: B.Code);
        var path = Path.Combine(Path.GetTempPath(), $"qlnpl_copy_{Guid.NewGuid():N}.db");
        try
        {
            long orderId = 0;
            As(A, () =>
            {
                using var c = Db.Open(path);
                var svc = new ConfigService(c);
                svc.Apply(svc.Preview(forA, Trust));
                orderId = new OrderService(c).CreateOrder(new Queries(c).Products().Single().Id, "DH1", DateTime.Today, new[] { new OrderLine("110/56", 5) });
            });
            As(B, () =>   // chép nguyên tệp dữ liệu sang máy B
            {
                using var c = Db.Open(path);
                MachineLock.Check(c, Trust);
                Assert.True(MachineLock.ViewOnly);
                Assert.Contains(A.Short, MachineLock.Reason);
                Assert.Equal(new[] { "KH1/MH1" }, MachineLock.Missing);
                var stock = new StockService(c);
                Assert.Contains("CHỈ XEM", Assert.Throws<BusinessException>(() => stock.CreateDraft("IN", "N1", new[] { ("VAI", 10m) })).Message);
                Assert.Throws<BusinessException>(() => new OrderService(c).CreateOrder(new Queries(c).Products().Single().Id, "DH2", DateTime.Today, new[] { new OrderLine("110/56", 1) }));
                Assert.Single(new Queries(c).Orders());                                                    // vẫn xem được
                Db.Exec(c, "INSERT INTO app_setting(key,value) VALUES('ui','1')");                          // thiết lập giao diện: được
                // sửa tay dấu máy trong dữ liệu cho khớp máy B: chữ ký không khớp → vẫn chỉ xem
                using (MachineLock.Unlock()) Db.Exec(c, "UPDATE config_install SET machine=$m", null, ("$m", B.Fp));
                MachineLock.Check(c, Trust);
                Assert.True(MachineLock.ViewOnly);
                // cài gói cấp cho máy B → mở lại
                var svc = new ConfigService(c);
                svc.Apply(svc.Preview(forB, Trust));
                Assert.False(MachineLock.ViewOnly, MachineLock.Reason);
                stock.Confirm(stock.CreateDraft("IN", "N1", new[] { ("VAI", 10m) }));
                Assert.Equal(10m, stock.OnHand("VAI"));
            });
        }
        finally { foreach (var f in new[] { path, path + "-wal", path + "-shm" }) if (File.Exists(f)) File.Delete(f); }
    }

    [Fact]
    public void MasterDataWithoutPackage_IsViewOnly()
    {
        using var f = new Fixture();   // có mã hàng nhưng không cài gói nào (vd. chép dữ liệu bản Quản trị)
        As(A, () =>
        {
            MachineLock.Check(f.C, Trust);
            Assert.True(MachineLock.ViewOnly);
            using var empty = Db.Open(":memory:");
            MachineLock.Check(empty, Trust);
            Assert.False(MachineLock.ViewOnly);                                                            // máy mới cài: bình thường
        });
    }

    /// <summary>
    /// Lỗi tìm ra khi kiểm tra nâng cấp dữ liệu cũ (12/2026): ở chế độ chỉ xem, ghi nhật ký thao tác bị chặn nên
    /// (1) sao lưu (tự động khi mở phần mềm, sao lưu tay) KHÔNG tạo được bản sao, (2) đổi tỉ lệ hiển thị báo lỗi.
    /// Chỉ xem vẫn phải chặn ghi nghiệp vụ, nhưng sao lưu và thiết lập giao diện phải chạy được.
    /// </summary>
    [Fact]
    public void ViewOnly_StillBacksUp_AndSavesUiSettings_ButBlocksBusinessWrites()
    {
        using var f = new Fixture();   // có mã hàng nhưng không có gói cấp cho máy này → chỉ xem
        var dir = Path.Combine(Path.GetTempPath(), $"qlnpl_vo_{Guid.NewGuid():N}");
        try
        {
            As(A, () =>
            {
                MachineLock.Check(f.C, Trust);
                Assert.True(MachineLock.ViewOnly);
                var bak = Path.Combine(dir, "TuDong_test.db");
                new BackupService(f.C).Backup(bak);                                                        // (1) sao lưu được
                Assert.True(File.Exists(bak));
                var co = new CompanyInfo(f.C);
                co.UiScale = "125";                                                                       // (2) thiết lập giao diện được
                Assert.Equal("125", co.UiScale);
                Assert.Contains("CHỈ XEM", Assert.Throws<BusinessException>(() =>                            // nghiệp vụ vẫn bị chặn
                    f.Stock.CreateDraft("IN", "N1", new[] { ("VAI", 10m) })).Message);
            });
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); try { Directory.Delete(dir, true); } catch { } }
    }
}
