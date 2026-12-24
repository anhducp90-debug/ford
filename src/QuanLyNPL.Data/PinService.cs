using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace QuanLyNPL.Data;

/// <summary>Khóa PIN đơn giản cho ứng dụng 1 người dùng: lưu PBKDF2 + salt, không lưu PIN gốc.</summary>
public sealed class PinService(SqliteConnection c)
{
    const int Iter = 100_000;

    // Giới hạn thử PIN (PIN đăng nhập và PIN quản lý dùng chung bộ đếm): sai 5 lần khóa 30 giây, 10 lần 60 giây, 15 lần 2 phút… tối đa 15 phút; nhập đúng thì xóa bộ đếm.
    int _fails; DateTime _blockedUntil;
    /// <summary>Đồng hồ (thay được khi kiểm thử).</summary>
    public Func<DateTime> Now { get; set; } = () => DateTime.Now;
    /// <summary>Số giây còn bị khóa do nhập sai nhiều lần (0 = không khóa).</summary>
    public int BlockedSeconds => Now() < _blockedUntil ? (int)Math.Ceiling((_blockedUntil - Now()).TotalSeconds) : 0;

    void Guard()
    {
        if (BlockedSeconds > 0) throw new BusinessException($"Nhập sai PIN nhiều lần. Thử lại sau {BlockedSeconds} giây.");
    }

    bool Track(bool ok)
    {
        if (ok) { _fails = 0; return true; }
        if (++_fails % 5 == 0) _blockedUntil = Now().AddSeconds(Math.Min(900, 30 * (1 << Math.Min(5, _fails / 5 - 1))));
        return false;
    }

    public bool HasPin => Db.Scalar(c, "SELECT 1 FROM app_setting WHERE key='pin_hash'") is not null;

    public void SetPin(string pin)
    {
        if (pin is null || pin.Length < 4 || !pin.All(char.IsDigit)) throw new BusinessException("PIN phải gồm ít nhất 4 chữ số.");
        var first = !HasPin;
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(pin, salt, Iter, HashAlgorithmName.SHA256, 32);
        using var tx = Db.Begin(c);   // muối + băm + nhật ký cùng một giao dịch: lỗi giữa chừng không để muối mới với băm cũ (khóa chết PIN)
        Set("pin_salt", Convert.ToBase64String(salt)); Set("pin_hash", Convert.ToBase64String(hash));
        AuditLog.Write(c, "security", first ? "Tạo mã PIN" : "Đổi mã PIN", "Mã PIN");   // không ghi giá trị PIN
        tx.Commit();
    }

    /// <summary>PIN quản lý: duyệt các ngoại lệ (cấp vượt đơn, hủy phiếu đã xác nhận). Chưa đặt thì dùng PIN đăng nhập.</summary>
    public bool HasManagerPin => Get("mgr_pin_hash") is not null;

    public void SetManagerPin(string pin)
    {
        if (pin is null || pin.Length < 4 || !pin.All(char.IsDigit)) throw new BusinessException("PIN quản lý phải gồm ít nhất 4 chữ số.");
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(pin, salt, Iter, HashAlgorithmName.SHA256, 32);
        using var tx = Db.Begin(c);
        Set("mgr_pin_salt", Convert.ToBase64String(salt));
        Set("mgr_pin_hash", Convert.ToBase64String(hash));
        AuditLog.Write(c, "security", "Đặt PIN quản lý", "PIN quản lý");
        tx.Commit();
    }

    public bool VerifyManager(string pin)
    {
        if (!HasManagerPin) return Verify(pin);
        Guard();
        var test = Rfc2898DeriveBytes.Pbkdf2(pin, Convert.FromBase64String(Get("mgr_pin_salt")!), Iter, HashAlgorithmName.SHA256, 32);
        return Track(CryptographicOperations.FixedTimeEquals(test, Convert.FromBase64String(Get("mgr_pin_hash")!)));
    }

    public bool Verify(string pin)
    {
        var s = Get("pin_salt"); var h = Get("pin_hash");
        if (s is null || h is null) return false;
        Guard();
        var test = Rfc2898DeriveBytes.Pbkdf2(pin, Convert.FromBase64String(s), Iter, HashAlgorithmName.SHA256, 32);
        return Track(CryptographicOperations.FixedTimeEquals(test, Convert.FromBase64String(h)));
    }

    public int IdleMinutes
    {
        get => int.TryParse(Get("idle_minutes"), out var m) ? m : 5;
        set
        {
            var old = IdleMinutes; var v = Math.Max(1, value);
            Set("idle_minutes", v.ToString());
            if (old != v) AuditLog.Write(c, "security", "Đổi thời gian tự khóa", "Tự khóa", $"{old} phút", $"{v} phút");
        }
    }

    string? Get(string k) => Db.Scalar(c, "SELECT value FROM app_setting WHERE key=$k", null, ("$k", k)) as string;
    void Set(string k, string v) => Db.Exec(c, "INSERT INTO app_setting(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=$v", null, ("$k", k), ("$v", v));
}
