using Microsoft.Data.Sqlite;
using QuanLyNPL.Data;
using Xunit;

/// <summary>Mã hóa dữ liệu theo máy: mã khôi phục, tệp khóa bọc theo máy, chuyển máy, mã hóa dữ liệu cũ, sao lưu / phục hồi giữa các khóa.</summary>
public class DataVaultTests : IDisposable
{
    readonly string _root = Path.Combine(Path.GetTempPath(), "gs_vault_" + Guid.NewGuid().ToString("N"));
    static readonly MachineIdentity A = MachineIdentity.FromSeed("MAY-A"), B = MachineIdentity.FromSeed("MAY-B");
    string Dir(string n) { var d = Path.Combine(_root, n); Directory.CreateDirectory(d); return d; }
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_root, true); } catch (IOException) { } }

    static void Write(string db, byte[]? key, string name)
    {
        using var c = Db.Open(db, key);
        new CatalogRepository(c).AddCustomer(name, "Khách " + name);
        c.Close();
    }
    static string FirstCustomer(string db, byte[]? key) { using var c = Db.Open(db, key); return (string)Db.Scalar(c, "SELECT code FROM customer ORDER BY id LIMIT 1")!; }

    [Fact]
    public void RecoveryCode_Format_Normalize_Checksum()
    {
        var code = DataVault.NewCode();
        Assert.Matches("^([A-Z2-9]{4}-){5}[A-Z2-9]{4}$", code);
        Assert.Equal(code, DataVault.Normalize(code.ToLowerInvariant().Replace("-", " ")));
        var bad = (code[0] == 'A' ? 'B' : 'A') + code[1..];
        Assert.Null(DataVault.Normalize(bad));                       // sai một ký tự: ký tự kiểm tra bắt được
        Assert.Null(DataVault.Normalize(code[..^1]));
        Assert.NotEqual(DataVault.NewCode(), DataVault.NewCode());
    }

    [Fact]
    public void NewData_Encrypted_CopyToOtherMachine_NeedsCode_ThenRewrapped()
    {
        var d = Dir("a");
        var v = DataVault.Prepare(d, A);
        Assert.False(v.CodeConfirmed);
        Write(v.DbPath, v.Key, "BIMAT");
        SqliteConnection.ClearAllPools();
        Assert.False(Db.IsPlain(v.DbPath));
        Assert.False(File.ReadAllText(v.DbPath).Contains("BIMAT"));
        Assert.False(Db.CanOpen(v.DbPath, null));
        Assert.Equal(v.RecoveryCode, DataVault.Prepare(d, A).RecoveryCode);   // cùng máy: mở lại bình thường

        // Chép nguyên thư mục sang máy B
        var copy = Dir("copy");
        foreach (var f in Directory.GetFiles(d)) File.Copy(f, Path.Combine(copy, Path.GetFileName(f)));
        Assert.Throws<RecoveryCodeNeededException>(() => DataVault.Prepare(copy, B));
        Assert.Throws<BusinessException>(() => DataVault.FromCode(copy, B, DataVault.NewCode()));   // mã của dữ liệu khác
        var vb = DataVault.FromCode(copy, B, v.RecoveryCode.Replace("-", "").ToLowerInvariant());
        Assert.Equal("BIMAT", FirstCustomer(vb.DbPath, vb.Key));
        Assert.Equal(v.RecoveryCode, DataVault.Prepare(copy, B).RecoveryCode);   // đã bọc lại cho máy B
        Assert.Throws<RecoveryCodeNeededException>(() => DataVault.Prepare(copy, A));

        // Thiếu tệp khóa nhưng dữ liệu đã mã hóa
        var nokey = Dir("nokey");
        File.Copy(v.DbPath, Path.Combine(nokey, "data.db"));
        Assert.Throws<RecoveryCodeNeededException>(() => DataVault.Prepare(nokey, A));
        var aside = DataVault.SetAside(nokey);
        Assert.True(File.Exists(Path.Combine(aside, "data.db")));
        Assert.False(File.Exists(Path.Combine(nokey, "data.db")));
        v.ConfirmCode(A);
        Assert.True(DataVault.Prepare(d, A).CodeConfirmed);
    }

    [Fact]
    public void OldPlainData_AndBackups_EncryptedOnFirstOpen_VersionKept()
    {
        var d = Dir("old");
        var db = Path.Combine(d, "data.db");
        Write(db, null, "CU");
        var bdir = Path.Combine(d, "backups"); Directory.CreateDirectory(bdir);
        int ver;
        using (var c = Db.Open(db)) { ver = Convert.ToInt32(Db.Scalar(c, "PRAGMA user_version")); new BackupService(c).Backup(Path.Combine(bdir, "TuDong_cu.db")); }
        SqliteConnection.ClearAllPools();
        Assert.True(Db.IsPlain(db) && Db.IsPlain(Path.Combine(bdir, "TuDong_cu.db")));
        var v = DataVault.Prepare(d, A);
        Assert.Contains(v.MigrationNotes, n => n.StartsWith("Đã mã hóa dữ liệu"));
        Assert.Contains(v.MigrationNotes, n => n.StartsWith("Đã mã hóa 1 bản sao lưu"));
        Assert.False(Db.IsPlain(db)); Assert.False(Db.IsPlain(Path.Combine(bdir, "TuDong_cu.db")));
        Assert.Equal("CU", FirstCustomer(db, v.Key));
        Assert.Equal("CU", FirstCustomer(Path.Combine(bdir, "TuDong_cu.db"), v.Key));
        using (var c = Db.Connect(db, v.Key)) Assert.Equal(ver, Convert.ToInt32(Db.Scalar(c, "PRAGMA user_version")));
        Assert.Empty(DataVault.Prepare(d, A).MigrationNotes);         // lần sau không mã hóa lại
    }

    [Fact]
    public void Backup_SameKey_Restore_FromOtherCode_OrPlain_ReEncryptedToCurrent()
    {
        var va = DataVault.Prepare(Dir("ma"), A);
        Write(va.DbPath, va.Key, "MAYCU");
        var bak = Path.Combine(_root, "usb_may_cu.db");
        using (var c = Db.Open(va.DbPath, va.Key)) new BackupService(c).Backup(bak);
        SqliteConnection.ClearAllPools();
        Assert.False(Db.IsPlain(bak));
        Assert.False(File.ReadAllText(bak).Contains("MAYCU"));
        var plain = Path.Combine(_root, "ban_cu_chua_ma_hoa.db");
        Write(plain, null, "PLAIN");

        // Máy mới: dữ liệu mới, mã khôi phục mới
        var vb = DataVault.Prepare(Dir("mb"), B);
        Write(vb.DbPath, vb.Key, "MOI");
        using (var c = Db.Open(vb.DbPath, vb.Key))
        {
            var bs = new BackupService(c);
            Assert.Throws<RecoveryCodeNeededException>(() => bs.SourceKey(bak));
            Assert.Throws<RecoveryCodeNeededException>(() => bs.SourceKey(bak, DataVault.NewCode()));
            Assert.Throws<RecoveryCodeNeededException>(() => bs.Restore(bak, Path.Combine(_root, "safe")));
            bs.Restore(bak, Path.Combine(_root, "safe"), va.RecoveryCode);
            Assert.Equal("MAYCU", (string)Db.Scalar(c, "SELECT code FROM customer ORDER BY id LIMIT 1")!);
            var safety = Directory.GetFiles(Path.Combine(_root, "safe"), "TruocPhucHoi_*.db").Single();
            Assert.True(Db.CanOpen(safety, vb.Key));                 // bản an toàn mã hóa bằng khóa máy mới
            Assert.Null(bs.SourceKey(plain));
            bs.Restore(plain, Path.Combine(_root, "safe2"));
            Assert.Equal("PLAIN", (string)Db.Scalar(c, "SELECT code FROM customer ORDER BY id LIMIT 1")!);
        }
        SqliteConnection.ClearAllPools();
        Assert.Equal("PLAIN", FirstCustomer(vb.DbPath, vb.Key));       // dữ liệu phục hồi mã hóa lại bằng khóa hiện tại
        Assert.False(Db.CanOpen(vb.DbPath, va.Key));
        Assert.Contains("PLAIN", File.ReadAllText(plain));            // tệp nguồn ngoài không bị đổi
    }

    [Fact]
    public void AdminEdition_NoKey_StaysPlain()
    {
        var db = Path.Combine(Dir("admin"), "data.db");
        Write(db, null, "AD");
        SqliteConnection.ClearAllPools();
        Assert.True(Db.IsPlain(db));
    }
}

public class DataVaultRotateTests : IDisposable
{
    readonly string _root = Path.Combine(Path.GetTempPath(), "gs_rot_" + Guid.NewGuid().ToString("N"));
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_root, true); } catch (IOException) { } }

    [Fact]
    public void Rotate_NeedsCurrentCode_ReEncryptsDataAndBackups_OldCodeUseless()
    {
        var m = MachineIdentity.FromSeed("MAY-R");
        var v = DataVault.Prepare(_root, m); v.ConfirmCode(m);
        var bdir = Path.Combine(_root, "backups");
        using var c = Db.Open(v.DbPath, v.Key);
        new CatalogRepository(c).AddCustomer("RK", "Khách");
        new BackupService(c).Backup(Path.Combine(bdir, "TuDong_1.db"));
        var oldCode = v.RecoveryCode; var oldKey = v.Key;
        Assert.Throws<BusinessException>(() => v.Rotate(c, m, DataVault.NewCode(), new[] { bdir }));
        Assert.Equal(oldCode, v.RecoveryCode);
        v.Rotate(c, m, oldCode.ToLowerInvariant(), new[] { bdir });
        Assert.NotEqual(oldCode, v.RecoveryCode);
        Assert.False(v.CodeConfirmed);
        Assert.Equal("RK", (string)Db.Scalar(c, "SELECT code FROM customer")!);   // dữ liệu đang mở vẫn dùng tiếp
        c.Close(); SqliteConnection.ClearAllPools();
        Assert.False(Db.CanOpen(v.DbPath, oldKey)); Assert.True(Db.CanOpen(v.DbPath, v.Key));
        Assert.False(Db.CanOpen(Path.Combine(bdir, "TuDong_1.db"), oldKey)); Assert.True(Db.CanOpen(Path.Combine(bdir, "TuDong_1.db"), v.Key));
        Assert.Equal(v.RecoveryCode, DataVault.Prepare(_root, m).RecoveryCode);
        Assert.Throws<BusinessException>(() => DataVault.FromCode(_root, MachineIdentity.FromSeed("MAY-KHAC"), oldCode));   // mã cũ vô dụng
    }
}
