using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

namespace QuanLyNPL.Data;

/// <summary>
/// Bản Khách hàng: mỗi gói cấu hình đã cài mang dấu máy được cấp + chữ ký của nhà cung cấp.
/// Khi mở phần mềm, nếu có gói đã cài không dành cho máy đang chạy (dữ liệu chép từ máy khác, cài lại Windows…)
/// hoặc có dữ liệu khai báo mà không có gói hợp lệ → <b>chỉ xem</b>: xem, tra cứu, xuất báo cáo được;
/// mọi thao tác ghi dữ liệu bị chặn cho đến khi cài gói cấp cho máy này.
/// </summary>
public static class MachineLock
{
    public static bool ViewOnly { get; private set; }
    /// <summary>Lý do chỉ xem (hiển thị trên đầu màn hình).</summary>
    public static string? Reason { get; private set; }
    /// <summary>Gói cần xin lại cho máy này.</summary>
    public static List<string> Missing { get; private set; } = new();
    static int _open;   // đếm bằng Interlocked: nhiều luồng có thể mở / đóng cùng lúc

    public static string Token(string configId, int version, string fp) => $"QLNPL-LIC|{configId}|{version}|{fp}";

    public static bool ValidToken(string configId, int version, string? fp, string? sig, IEnumerable<string>? trusted = null)
    {
        if (fp is null || sig is null) return false;
        byte[] s;
        try { s = Convert.FromBase64String(sig); } catch (FormatException) { return false; }
        var data = Encoding.UTF8.GetBytes(Token(configId, version, fp));
        foreach (var pem in trusted ?? ConfigKeys.Trusted)
        {
            using var k = ECDsa.Create(); k.ImportFromPem(pem);
            if (k.VerifyData(data, s, HashAlgorithmName.SHA256)) return true;
        }
        return false;
    }

    /// <summary>Kiểm tra dữ liệu với máy đang chạy (chỉ bản Khách hàng). Gọi khi mở phần mềm và sau khi cài gói.</summary>
    public static void Check(SqliteConnection c, IEnumerable<string>? trusted = null)
    {
        ViewOnly = false; Reason = null; Missing = new();
        if (!MasterData.Bound) return;
        var me = MachineIdentity.Current;
        var latest = Db.Query(c, """
            SELECT config_id, version, machine, machine_sig FROM config_install ci
            WHERE id = (SELECT MAX(id) FROM config_install WHERE config_id = ci.config_id) ORDER BY config_id
            """, r => (id: r.GetString(0), v: r.GetInt32(1), fp: r.IsDBNull(2) ? null : r.GetString(2), sig: r.IsDBNull(3) ? null : r.GetString(3)));
        var trust = trusted?.ToList();
        var bad = latest.Where(x => x.fp != me.Fp || !ValidToken(x.id, x.v, x.fp, x.sig, trust)).ToList();
        if (bad.Count > 0)
        {
            Missing = bad.Select(x => x.id).ToList();
            var other = bad.Where(x => x.fp is not null && x.fp != me.Fp).Select(x => MachineIdentity.ShortOf(x.fp!)).Distinct().ToList();
            Reason = (other.Count > 0 ? $"Dữ liệu này có gói cấu hình cấp cho máy khác ({string.Join(", ", other)}), không phải máy này ({me.Short})" :
                                        $"Dữ liệu này có gói cấu hình không cấp cho máy này ({me.Short})") +
                     $" – chỉ xem. Cần gói cấp cho máy này: {string.Join(", ", Missing)}.";
        }
        else if (latest.Count == 0 && Features.Current is null && Convert.ToInt64(Db.Scalar(c, "SELECT COUNT(*) FROM product")) > 0)   // tự khai báo khi có gói tính năng của máy này: hợp lệ
            Reason = $"Dữ liệu có mã hàng nhưng không có gói cấu hình nào cấp cho máy này ({me.Short}) – chỉ xem. Cần cài gói cấu hình cấp cho máy này.";
        ViewOnly = Reason is not null;
    }

    /// <summary>Đặt lại (kiểm thử).</summary>
    public static void Reset() { ViewOnly = false; Reason = null; Missing = new(); }

    /// <summary>Mở tạm khi cài gói cấu hình (cài gói cấp cho máy này là cách thoát chế độ chỉ xem).</summary>
    public static IDisposable Unlock() { Interlocked.Increment(ref _open); return new Scope(Features.Unlock()); }
    sealed class Scope(IDisposable f) : IDisposable { bool _done; public void Dispose() { if (!_done) { _done = true; Interlocked.Decrement(ref _open); f.Dispose(); } } }

    /// <summary>
    /// Chặn câu lệnh ghi khi chỉ xem (trừ thiết lập giao diện trong app_setting, PRAGMA, VACUUM sao lưu, nhật ký thao tác).
    /// Nhật ký thao tác (audit_log) luôn ghi được: thao tác nghiệp vụ bị chặn đã dừng trước khi ghi nhật ký; còn sao lưu,
    /// đổi thiết lập giao diện, in lại phiếu… vẫn chạy được ở chế độ chỉ xem và cần ghi nhật ký (12/2026: thiếu điều này
    /// làm sao lưu tự động không tạo được bản sao và đổi tỉ lệ hiển thị báo lỗi khi chỉ xem).
    /// </summary>
    internal static void Guard(string sql)
    {
        if (!ViewOnly || _open > 0) return;
        var s = sql.TrimStart();
        if (s.StartsWith("PRAGMA", StringComparison.OrdinalIgnoreCase) || s.StartsWith("VACUUM", StringComparison.OrdinalIgnoreCase) ||
            s.StartsWith("SELECT", StringComparison.OrdinalIgnoreCase) || s.Contains("app_setting", StringComparison.OrdinalIgnoreCase) ||
            s.StartsWith("INSERT INTO audit_log", StringComparison.OrdinalIgnoreCase)) return;
        throw new BusinessException("Đang ở chế độ CHỈ XEM: " + Reason + "\nGửi Mã máy (Hệ thống › Gói cấu hình mã hàng) cho nhà cung cấp để nhận gói cấp cho máy này.");
    }
}
