using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace QuanLyNPL.Data;

/// <summary>Tệp dữ liệu không mở được bằng khóa của máy này: cần mã khôi phục.</summary>
public sealed class RecoveryCodeNeededException(string message) : BusinessException(message);

/// <summary>
/// Mã hóa dữ liệu theo máy (bản Khách hàng, bản Lite):
/// - Dữ liệu và mọi bản sao lưu mã hóa SQLCipher (AES-256) bằng khóa dẫn xuất từ <b>mã khôi phục</b> (22 ký tự ngẫu nhiên + 2 ký tự kiểm tra).
/// - Mã khôi phục được bọc bằng khóa riêng của máy (dẫn xuất từ danh tính máy; trên Windows bọc thêm DPAPI của máy) và lưu ở tệp khóa
///   trong thư mục dữ liệu. Chép thư mục dữ liệu sang máy khác: không gỡ được tệp khóa → không đọc được dữ liệu nếu không có mã khôi phục.
/// - Máy hỏng / cài lại Windows / chuyển máy: phục hồi bản sao lưu + nhập mã khôi phục; phần mềm bọc lại mã cho máy mới.
/// </summary>
public sealed class DataVault
{
    public const string KeyFileName = "k.dat";
    const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";   // bỏ I, O, 0, 1 cho dễ đọc
    const int DataChars = 22, CheckChars = 2;
    const string WrapPurpose = "GS-DATA-WRAP-v1";
    static readonly byte[] KdfSalt = Encoding.UTF8.GetBytes("GarmentStock-Data-Key-v1");
    const int KdfIterations = 200_000;

    public string Dir { get; }
    public string RecoveryCode { get; private set; }
    public byte[] Key { get; private set; }
    /// <summary>Chủ dữ liệu đã xác nhận ghi lại mã khôi phục chưa.</summary>
    public bool CodeConfirmed { get; private set; }
    /// <summary>Lần mở này vừa mã hóa dữ liệu cũ (chưa mã hóa) – thông báo cho người dùng.</summary>
    public List<string> MigrationNotes { get; } = new();

    DataVault(string dir, string code, bool confirmed) { Dir = dir; RecoveryCode = code; Key = KeyFromCode(code); CodeConfirmed = confirmed; }

    public string DbPath => Path.Combine(Dir, "data.db");
    string KeyPath => Path.Combine(Dir, KeyFileName);

    // ---------------- Mã khôi phục ----------------

    static string Check(string data)
    {
        var h = SHA256.HashData(Encoding.ASCII.GetBytes("GS-RC|" + data));
        return new string(Enumerable.Range(0, CheckChars).Select(i => Alphabet[h[i] % Alphabet.Length]).ToArray());
    }

    static string Group(string s) => string.Join("-", Enumerable.Range(0, s.Length / 4).Select(i => s.Substring(i * 4, 4)));

    public static string NewCode()
    {
        var data = new string(Enumerable.Range(0, DataChars).Select(_ => Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)]).ToArray());
        return Group(data + Check(data));
    }

    /// <summary>Chuẩn hóa mã người dùng gõ (bỏ dấu gạch / khoảng trắng, chữ thường); sai ký tự / sai ký tự kiểm tra → null.</summary>
    public static string? Normalize(string? input)
    {
        if (input is null) return null;
        var s = new string(input.ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());
        if (s.Length != DataChars + CheckChars || s.Any(ch => !Alphabet.Contains(ch))) return null;
        return Check(s[..DataChars]) == s[DataChars..] ? Group(s) : null;
    }

    public static byte[] KeyFromCode(string code) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.ASCII.GetBytes(code.Replace("-", "")), KdfSalt, KdfIterations, HashAlgorithmName.SHA256, 32);

    // ---------------- Tệp khóa (bọc theo máy) ----------------

    sealed record KeyFile(int V, string Fp, string W, bool Confirmed);

    static byte[] Wrap(MachineIdentity m, string code)
    {
        var key = m.DeriveKey(WrapPurpose);
        var nonce = RandomNumberGenerator.GetBytes(12); var pt = Encoding.UTF8.GetBytes(code);
        var ct = new byte[pt.Length]; var tag = new byte[16];
        using (var g = new AesGcm(key, 16)) g.Encrypt(nonce, pt, ct, tag, Encoding.ASCII.GetBytes(m.Fp));
        var blob = nonce.Concat(tag).Concat(ct).ToArray();
        return OperatingSystem.IsWindows() ? ProtectedData.Protect(blob, Encoding.ASCII.GetBytes(WrapPurpose), DataProtectionScope.LocalMachine) : blob;
    }

    static string? Unwrap(MachineIdentity m, byte[] data)
    {
        try
        {
            var blob = OperatingSystem.IsWindows() ? ProtectedData.Unprotect(data, Encoding.ASCII.GetBytes(WrapPurpose), DataProtectionScope.LocalMachine) : data;
            if (blob.Length < 28) return null;   // ngắn hơn nonce + tag: tệp khóa hỏng
            var key = m.DeriveKey(WrapPurpose);
            var pt = new byte[blob.Length - 28];
            using (var g = new AesGcm(key, 16)) g.Decrypt(blob[..12], blob[28..], blob[12..28], pt, Encoding.ASCII.GetBytes(m.Fp));
            return Encoding.UTF8.GetString(pt);
        }
        catch (CryptographicException) { return null; }
        catch (ArgumentException) { return null; }
    }

    void Save(MachineIdentity m)
    {
        Directory.CreateDirectory(Dir);
        var tmp = KeyPath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(new KeyFile(1, m.Fp, Convert.ToBase64String(Wrap(m, RecoveryCode)), CodeConfirmed)));
        File.Move(tmp, KeyPath, overwrite: true);
    }

    /// <summary>Chủ dữ liệu đã ghi lại mã khôi phục.</summary>
    public void ConfirmCode(MachineIdentity m) { CodeConfirmed = true; Save(m); }

    // ---------------- Mở / tạo ----------------

    /// <summary>
    /// Chuẩn bị khóa cho thư mục dữ liệu: có tệp khóa của máy này → dùng; chưa có gì → tạo mã mới; dữ liệu cũ chưa mã hóa → tạo mã và mã hóa
    /// dữ liệu + bản sao lưu trong thư mục; dữ liệu mã hóa mà không gỡ được khóa (máy khác / thiếu tệp khóa) → <see cref="RecoveryCodeNeededException"/>.
    /// </summary>
    public static DataVault Prepare(string dir, MachineIdentity m)
    {
        Directory.CreateDirectory(dir);
        var keyPath = Path.Combine(dir, KeyFileName);
        var db = Path.Combine(dir, "data.db");
        if (File.Exists(keyPath))
        {
            KeyFile? kf = null; string? code = null;
            try
            {   // tệp khóa hỏng (mất điện, ổ đĩa lỗi, bị sửa): coi như không gỡ được khóa → hỏi mã khôi phục, không lỗi khởi động
                kf = JsonSerializer.Deserialize<KeyFile>(File.ReadAllText(keyPath));
                code = kf?.W is { Length: > 0 } w ? Unwrap(m, Convert.FromBase64String(w)) : null;
            }
            catch (Exception ex) when (ex is JsonException or FormatException or NotSupportedException) { code = null; }
            if (code is null)
                throw new RecoveryCodeNeededException("Dữ liệu này được tạo trên máy khác (hoặc Windows đã cài lại). Nhập mã khôi phục của dữ liệu để mở.");
            var v = new DataVault(dir, code, kf!.Confirmed);
            if (File.Exists(db) && !Db.IsPlain(db) && !Db.CanOpen(db, v.Key))
                throw new RecoveryCodeNeededException("Tệp dữ liệu không khớp khóa của máy này. Nhập mã khôi phục của dữ liệu để mở.");
            if (Db.IsPlain(db)) v.EncryptExisting();
            return v;
        }
        if (File.Exists(db) && new FileInfo(db).Length > 0 && !Db.IsPlain(db))
            throw new RecoveryCodeNeededException("Thư mục dữ liệu thiếu tệp khóa của máy này. Nhập mã khôi phục của dữ liệu để mở.");
        var nv = new DataVault(dir, NewCode(), false);
        nv.EncryptExisting();
        nv.Save(m);
        return nv;
    }

    /// <summary>Mở bằng mã khôi phục (máy mới / dữ liệu chép từ máy khác): kiểm tra mã mở được dữ liệu rồi bọc lại cho máy này.</summary>
    public static DataVault FromCode(string dir, MachineIdentity m, string input)
    {
        var code = Normalize(input) ?? throw new BusinessException("Mã khôi phục không đúng (sai ký tự hoặc thiếu ký tự).");
        var v = new DataVault(dir, code, true);
        var db = Path.Combine(dir, "data.db");
        if (File.Exists(db) && !Db.IsPlain(db) && !Db.CanOpen(db, v.Key))
            throw new BusinessException("Mã khôi phục không mở được dữ liệu này.");
        v.EncryptExisting();
        v.Save(m);
        return v;
    }

    /// <summary>Bỏ dữ liệu không mở được (máy khác): chuyển nguyên thư mục sang tên khác để bắt đầu dữ liệu trống. Trả về tên thư mục đã chuyển.</summary>
    public static string SetAside(string dir)
    {
        var aside = dir.TrimEnd(Path.DirectorySeparatorChar) + "_khong_mo_duoc_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
        Directory.Move(dir, aside);
        return aside;
    }

    /// <summary>
    /// Đổi mã khôi phục (vd. nghi mã cũ bị lộ): phải nhập ĐÚNG mã hiện tại – chỉ biết PIN thì không lấy được mã để mở dữ liệu ở máy khác.
    /// Mã hóa lại dữ liệu đang mở và các bản sao lưu trong <paramref name="backupFolders"/> bằng mã mới; mã mới chưa xác nhận (phải hiện cho chủ dữ liệu ghi lại).
    /// Bản sao lưu đã chép ra nơi khác trước đó vẫn mở bằng mã cũ.
    /// </summary>
    public void Rotate(SqliteConnection c, MachineIdentity m, string currentCode, IEnumerable<string> backupFolders)
    {
        if (Normalize(currentCode) != RecoveryCode) throw new BusinessException("Mã khôi phục hiện tại không đúng.");
        var oldKey = Key;
        var code = NewCode(); var key = KeyFromCode(code);
        Db.Rekey(c, key);
        RecoveryCode = code; Key = key; CodeConfirmed = false;
        Save(m);
        foreach (var dir in backupFolders.Where(Directory.Exists))
            foreach (var f in Directory.GetFiles(dir, "*.db"))
                try
                {
                    if (!Db.CanOpen(f, oldKey)) continue;
                    var tmp = f + ".rk.tmp";
                    Db.Export(f, oldKey, tmp, key);
                    File.Move(tmp, f, overwrite: true);
                }
                catch (Exception ex) when (ex is IOException or SqliteException or UnauthorizedAccessException) { MigrationNotes.Add($"Không mã hóa lại được bản sao lưu {Path.GetFileName(f)}: {ex.Message}"); }
    }

    // ---------------- Mã hóa dữ liệu cũ ----------------

    /// <summary>Mã hóa một tệp SQLite chưa mã hóa ngay tại chỗ (ghi tệp tạm rồi thay). Trả về false nếu tệp đã mã hóa / không phải SQLite.</summary>
    public static bool EncryptInPlace(string path, byte[] key)
    {
        if (!Db.IsPlain(path)) return false;
        var tmp = path + ".enc.tmp";
        Db.Export(path, null, tmp, key);
        if (!Db.CanOpen(tmp, key)) { File.Delete(tmp); throw new BusinessException("Không mã hóa được tệp dữ liệu: " + Path.GetFileName(path)); }
        foreach (var ext in new[] { "-wal", "-shm" }) if (File.Exists(path + ext)) File.Delete(path + ext);
        File.Move(tmp, path, overwrite: true);
        return true;
    }

    /// <summary>Mã hóa mọi bản sao lưu .db chưa mã hóa trong một thư mục. Trả về số tệp đã mã hóa (tệp lỗi bỏ qua, ghi vào ghi chú).</summary>
    public int EncryptFolder(string folder)
    {
        if (!Directory.Exists(folder)) return 0;
        var n = 0;
        foreach (var f in Directory.GetFiles(folder, "*.db"))
            try { if (EncryptInPlace(f, Key)) n++; }
            catch (Exception ex) when (ex is IOException or SqliteException or BusinessException or UnauthorizedAccessException) { MigrationNotes.Add($"Không mã hóa được bản sao lưu {Path.GetFileName(f)}: {ex.Message}"); }
        return n;
    }

    void EncryptExisting()
    {
        if (EncryptInPlace(DbPath, Key)) MigrationNotes.Add("Đã mã hóa dữ liệu theo máy này.");
        var n = EncryptFolder(Path.Combine(Dir, "backups"));
        if (n > 0) MigrationNotes.Add($"Đã mã hóa {n} bản sao lưu trong máy.");
    }

    /// <summary>Đặt thuộc tính ẩn cho thư mục dữ liệu (Windows).</summary>
    public static void Hide(string dir)
    {
        if (!OperatingSystem.IsWindows() || !Directory.Exists(dir)) return;
        try { var d = new DirectoryInfo(dir); d.Attributes |= FileAttributes.Hidden; } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
