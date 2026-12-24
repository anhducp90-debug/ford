using Microsoft.Data.Sqlite;

namespace QuanLyNPL.Data;

/// <summary>Sao lưu / phục hồi tệp dữ liệu SQLite (dùng SQLite Online Backup, an toàn khi đang mở).</summary>
public sealed class BackupService(SqliteConnection c)
{
    public static string DefaultFileName() => $"QuanLyNPL_{DateTime.Now:yyyy-MM-dd_HHmm}.db";

    public void Backup(string destinationPath)
    {
        AuditLog.Write(c, "backup", "Sao lưu", Path.GetFileName(destinationPath), null, Db.KeyOf(c) is null ? destinationPath : null);   // bản mã hóa: không ghi đường dẫn
        // Ghi ra tệp tạm rồi mới đổi tên: rút USB / hết ổ đĩa giữa chừng không làm hỏng bản sao lưu cũ cùng tên
        if (Path.GetDirectoryName(Path.GetFullPath(destinationPath)) is { Length: > 0 } dir) Directory.CreateDirectory(dir);
        var tmp = destinationPath + ".tmp";
        if (File.Exists(tmp)) File.Delete(tmp);
        try
        {
            using (var dest = Db.Connect(tmp, Db.KeyOf(c)))   // bản sao lưu mã hóa cùng khóa với dữ liệu
            {
                c.BackupDatabase(dest);
                SingleFile(dest);
            }
            SqliteConnection.ClearAllPools();
            Validate(tmp, Db.KeyOf(c));
            File.Move(tmp, destinationPath, overwrite: true);
        }
        catch { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } throw; }
        finally { DeleteSideFiles(tmp); }
    }

    /// <summary>
    /// Bản sao chép từ dữ liệu đang mở mang chế độ WAL: đổi sang một tệp độc lập (journal DELETE) – mở kiểm tra / phục hồi từ USB,
    /// thư mục chỉ đọc không cần (và không để lại) tệp phụ -wal / -shm, chép một tệp là đủ.
    /// </summary>
    internal static void SingleFile(SqliteConnection dest) => Db.Exec(dest, "PRAGMA journal_mode=DELETE;");

    static void DeleteSideFiles(string path)
    {
        foreach (var ext in new[] { "-wal", "-shm", "-journal" })
            try { if (File.Exists(path + ext)) File.Delete(path + ext); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Kiểm tra tệp có phải dữ liệu QuanLyNPL không (có bảng chính và phiên bản cấu trúc hợp lệ).</summary>
    public static void Validate(string path, byte[]? key = null)
    {
        if (!File.Exists(path)) throw new BusinessException("Không tìm thấy tệp sao lưu.");
        try
        {
            using var src = Db.Connect(path, key, SqliteOpenMode.ReadOnly);
            var ver = Convert.ToInt32(Db.Scalar(src, "PRAGMA user_version"));
            var tables = Db.Query(src, "SELECT name FROM sqlite_master WHERE type='table'", r => r.GetString(0));
            if (ver < 1 || !new[] { "customer", "material", "stock_txn" }.All(tables.Contains))
                throw new BusinessException("Tệp không phải dữ liệu của phần mềm Quản lý NPL.");
            if (ver > Schema.Migrations.Length)
                throw new BusinessException("Tệp sao lưu được tạo bởi phiên bản phần mềm mới hơn. Hãy cập nhật phần mềm trước.");
            if ((string)Db.Scalar(src, "PRAGMA integrity_check")! != "ok") throw new BusinessException("Tệp sao lưu bị hỏng.");
        }
        catch (SqliteException) { throw new BusinessException("Tệp không phải cơ sở dữ liệu hợp lệ."); }
    }

    /// <summary>
    /// Khóa mở được tệp sao lưu: tệp chưa mã hóa (bản cũ) → null; mã hóa cùng khóa dữ liệu hiện tại → khóa hiện tại;
    /// mã hóa bằng mã khôi phục khác (máy cũ) → cần <paramref name="recoveryCode"/>, thiếu / sai thì báo <see cref="RecoveryCodeNeededException"/>.
    /// </summary>
    public byte[]? SourceKey(string sourcePath, string? recoveryCode = null)
    {
        if (!File.Exists(sourcePath)) throw new BusinessException("Không tìm thấy tệp sao lưu.");
        if (Db.IsPlain(sourcePath)) return null;
        var cur = Db.KeyOf(c);
        if (cur is not null && Db.CanOpen(sourcePath, cur)) return cur;
        if (string.IsNullOrWhiteSpace(recoveryCode))
            throw new RecoveryCodeNeededException("Bản sao lưu này được mã hóa bằng mã khôi phục của dữ liệu khác (máy cũ). Nhập mã khôi phục của bản sao lưu.");
        var code = DataVault.Normalize(recoveryCode) ?? throw new RecoveryCodeNeededException("Mã khôi phục không đúng (sai ký tự hoặc thiếu ký tự).");
        var k = DataVault.KeyFromCode(code);
        return Db.CanOpen(sourcePath, k) ? k : throw new RecoveryCodeNeededException("Mã khôi phục không mở được bản sao lưu này.");
    }

    /// <summary>
    /// Phục hồi: kiểm tra tệp, tự sao lưu dữ liệu hiện tại vào <paramref name="safetyDir"/>, rồi ghi đè và nâng cấp cấu trúc nếu cần.
    /// Bản sao lưu chưa mã hóa hoặc mã hóa bằng mã khôi phục khác được mã hóa lại bằng khóa dữ liệu hiện tại. Trả về đường dẫn bản sao lưu an toàn.
    /// </summary>
    public string Restore(string sourcePath, string safetyDir, string? recoveryCode = null)
    {
        var srcKey = SourceKey(sourcePath, recoveryCode);
        Validate(sourcePath, srcKey);
        Directory.CreateDirectory(safetyDir);
        var safety = Path.Combine(safetyDir, "TruocPhucHoi_" + DefaultFileName());
        Backup(safety);
        var cur = Db.KeyOf(c);
        var same = srcKey is null ? cur is null : cur is not null && srcKey.SequenceEqual(cur);
        var from = sourcePath; string? tmp = null;
        if (!same)
        {   // đổi sang khóa của dữ liệu hiện tại (sao lưu / phục hồi trực tiếp chỉ chạy giữa hai tệp cùng khóa)
            tmp = Path.Combine(safetyDir, "phuc_hoi_" + Guid.NewGuid().ToString("N") + ".tmp");
            Db.Export(sourcePath, srcKey, tmp, cur);
            from = tmp;
        }
        try
        {
            using (var src = Db.Connect(from, same ? srcKey : cur, SqliteOpenMode.ReadOnly))
                src.BackupDatabase(c);
        }
        finally { SqliteConnection.ClearAllPools(); if (tmp is not null && File.Exists(tmp)) File.Delete(tmp); }
        Db.Exec(c, "PRAGMA foreign_keys=ON;");
        Db.Migrate(c);
        OrderService.ClearCache(c);
        // Ghi vào dữ liệu vừa phục hồi để biết dữ liệu đã được thay từ đâu và bản an toàn nằm ở đâu.
        using (MachineLock.Unlock())
            AuditLog.Write(c, "backup", "Phục hồi", Path.GetFileName(sourcePath), "Dữ liệu trước khi phục hồi: " + Path.GetFileName(safety), Path.GetFileName(sourcePath));
        Features.Load(c);       // gói tính năng nằm trong dữ liệu phục hồi (gắn máy: của máy khác thì không dùng được)
        MachineLock.Check(c);   // dữ liệu phục hồi có thể là của máy khác → chỉ xem
        // Như lúc mở máy: đối chiếu cấp vượt đơn (dữ liệu bản cũ) và tự kiểm tra số liệu – Việc cần làm báo đúng dữ liệu vừa phục hồi
        try { new IssueService(c, new OrderService(c), new StockService(c)).ReconcileAllOnce(); } catch (Exception ex) when (ex is BusinessException or SqliteException) { }
        try { IntegrityService.Refresh(c); } catch (Exception) { /* dữ liệu đã phục hồi xong; kiểm tra chạy lại được ở màn Khóa sổ & kiểm tra dữ liệu */ }
        return safety;
    }
}
