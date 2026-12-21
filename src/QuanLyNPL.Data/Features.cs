using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using QuanLyNPL.Core;

namespace QuanLyNPL.Data;

/// <summary>Một tính năng được cấp trong gói: mã + ngày hết hạn (null = vĩnh viễn; dùng được hết ngày đó).</summary>
public sealed record FeatureGrant(string Code, DateTime? Expires);

/// <summary>Nội dung gói tính năng (đã ký, gắn một máy). Serial tăng dần theo máy: gói mới thay gói cũ, không cài lại gói cũ hơn.</summary>
public sealed record FeatureLicense(string Format, int FormatVersion, int Serial, DateTime CreatedAt, string Title, string? Note, string Machine, List<FeatureGrant> Grants);

/// <summary>Tình trạng một tính năng trên máy này.</summary>
public sealed record FeatureState(string Code, string Name, bool Licensed, DateTime? Expires, bool Expired)
{
    public bool Active => Licensed && !Expired;
    public int? DaysLeft => Expires is DateTime e ? (e.Date - Features.Today).Days : null;
    public string Text => !Licensed ? "Chưa cấp phép" : Expired ? $"Hết hạn {Expires:dd/MM/yyyy}" : Expires is DateTime e ? $"Đến hết {e:dd/MM/yyyy} (còn {DaysLeft} ngày)" : "Vĩnh viễn";
}

/// <summary>
/// Gói tính năng (bản Khách hàng): Core (đơn hàng, danh mục), Kho NPL, Kho thành phẩm. Gói ký bằng khóa nhà cung cấp, mã hóa và gắn với một máy;
/// mỗi tính năng vĩnh viễn hoặc có ngày hết hạn. Tính năng chưa cấp / hết hạn: menu vẫn hiện, mở được màn hình nhưng không thao tác được
/// (giao diện khóa nút; tầng dữ liệu chặn thêm chứng từ của tính năng đó). Bản Quản trị và bản Lite không áp dụng.
/// </summary>
public static class Features
{
    public const string Core = "CORE", Npl = "NPL", Tp = "TP";
    public const string FormatName = "QLNPL-FEATURE";
    public const int FormatVer = 1;
    /// <summary>Định danh dùng trong chữ ký gắn máy.</summary>
    public const string LicenseId = "TINH-NANG";
    public const int WarnDays = 15;
    const string Key = "feature_license", SeenKey = "feature_seen";

    public static readonly (string Code, string Name, string Scope)[] All =
    {
        (Core, "Core", "Đơn hàng sản xuất, danh mục, tổng quan việc cần làm"),
        (Npl, "Kho NPL", "Nhập / xuất NPL, cấp phát cho tổ, kiểm kê, quyết toán, báo cáo kho NPL"),
        (Tp, "Kho thành phẩm", "Nhập, đóng thùng / kiện, xuất thành phẩm, tồn, báo cáo, packing list"),
    };
    public static string Name(string code) => All.FirstOrDefault(a => a.Code == code).Name ?? code;

    /// <summary>Bật kiểm tra (bản Khách hàng). Bản Quản trị / Lite: mọi tính năng dùng được.</summary>
    public static bool Enforced { get; set; }
    public static FeatureLicense? Current { get; private set; }
    static DateTime _seen = DateTime.MinValue;
    static int _open;

    /// <summary>Ngày dùng để xét hạn: không lùi về trước ngày lớn nhất phần mềm đã thấy (chống chỉnh lùi đồng hồ máy).</summary>
    public static DateTime Today => DateTime.Today > _seen ? DateTime.Today : _seen;

    public static FeatureState State(string code)
    {
        var g = Current?.Grants.FirstOrDefault(x => x.Code == code);
        return new(code, Name(code), g is not null, g?.Expires?.Date, g?.Expires is DateTime e && e.Date < Today);
    }
    public static List<FeatureState> States() => All.Select(a => State(a.Code)).ToList();

    /// <summary>Tính năng dùng được trên máy này. Kho NPL / Kho TP cần cả Core.</summary>
    public static bool Has(string? code) => code is null || !Enforced || (State(code).Active && (code == Core || State(Core).Active));

    /// <summary>Lý do không dùng được (hiện trên màn hình bị khóa).</summary>
    public static string LockText(string code)
    {
        var s = State(code);
        if (code != Core && !State(Core).Active) return $"Gói Core {(State(Core).Licensed ? "đã hết hạn " + State(Core).Expires?.ToString("dd/MM/yyyy") : "chưa được cấp phép")} – các tính năng khác cũng tạm khóa.";
        return s.Licensed ? $"Tính năng {s.Name} đã hết hạn ngày {s.Expires:dd/MM/yyyy}." : $"Tính năng {s.Name} chưa được cấp phép cho máy này.";
    }

    // ---------------- Lưu / nạp (bản Khách hàng) ----------------
    /// <summary>Nạp gói đã cài: kiểm lại chữ ký + dấu máy mỗi lần mở (sửa dữ liệu / chép sang máy khác → coi như chưa cấp). Cập nhật ngày lớn nhất đã thấy.</summary>
    public static void Load(SqliteConnection c, IEnumerable<string>? trusted = null)
    {
        Current = null;
        if (Db.Scalar(c, "SELECT value FROM app_setting WHERE key=$k", null, ("$k", Key)) is string b64)
            try { Current = Verify(Convert.FromBase64String(b64), trusted).lic; }
            catch (Exception ex) when (ex is BusinessException or FormatException or JsonException or CryptographicException) { Current = null; }
        var seen = Db.Scalar(c, "SELECT value FROM app_setting WHERE key=$k", null, ("$k", SeenKey)) is string s && DateTime.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d) ? d.Date : DateTime.MinValue;
        _seen = seen;
        if (DateTime.Today > seen) Set(c, SeenKey, DateTime.Today.ToString("yyyy-MM-dd"));
    }

    /// <summary>Kiểm tệp gói tính năng: gói mã hóa cho máy này, chữ ký nhà cung cấp, dấu máy trong nội dung + chữ ký gắn máy.</summary>
    public static (FeatureLicense lic, string keyId, byte[] signed) Verify(byte[] file, IEnumerable<string>? trusted = null)
    {
        var op = ConfigService.Open(file, trusted);
        if (op.Format != FormatName) throw new BusinessException("Tệp không phải gói tính năng.");
        var lic = JsonSerializer.Deserialize<FeatureLicense>(op.Payload) ?? throw new BusinessException("Gói tính năng rỗng.");
        if (lic.FormatVersion > FormatVer) throw new BusinessException("Gói tính năng dùng định dạng mới hơn: hãy cập nhật ứng dụng.");
        var me = MachineIdentity.Current;
        if (!string.Equals(lic.Machine, me.Fp, StringComparison.OrdinalIgnoreCase))
            throw new BusinessException($"Gói tính năng này cấp cho máy {MachineIdentity.ShortOf(lic.Machine)}, không phải máy này ({me.Short}).");
        if (!MachineLock.ValidToken(LicenseId, lic.Serial, lic.Machine, op.Env.MachineSig, new[] { op.KeyPem }))
            throw new BusinessException("Gói tính năng không do nhà cung cấp phát hành hoặc đã bị sửa đổi.");
        if (lic.Grants.All(g => g.Code != Core)) throw new BusinessException("Gói tính năng không có Core.");
        return (lic, op.KeyId, Encoding.UTF8.GetBytes(JsonSerializer.Serialize(op.Env)));
    }

    /// <summary>Cài gói tính năng: thay gói đang dùng. Không cài gói cũ hơn (số gói nhỏ hơn) gói đang dùng.</summary>
    public static FeatureLicense Install(SqliteConnection c, byte[] file, IEnumerable<string>? trusted = null)
    {
        var (lic, keyId, signed) = Verify(file, trusted);
        if (Current is { } cur && lic.Serial < cur.Serial)
            throw new BusinessException($"Gói tính năng số {lic.Serial} cũ hơn gói đang dùng (số {cur.Serial}) – không cài được.");
        using (MachineLock.Unlock())
        {
            Set(c, Key, Convert.ToBase64String(signed));
            AuditLog.Write(c, "config", "Cài gói tính năng", LicenseId, Current is null ? null : Describe(Current), $"số {lic.Serial} · {Describe(lic)} · khóa {keyId}");
        }
        Load(c, trusted);
        return lic;
    }

    public static string Describe(FeatureLicense l) =>
        string.Join(", ", All.Where(a => l.Grants.Any(g => g.Code == a.Code)).Select(a => l.Grants.First(g => g.Code == a.Code) is var g && g.Expires is DateTime e ? $"{a.Name} đến {e:dd/MM/yyyy}" : $"{a.Name} vĩnh viễn"));

    // ---------------- Xuất (bản Quản trị) ----------------
    public static int NextSerial(SqliteConnection c, string fp) =>
        (Db.Scalar(c, "SELECT value FROM app_setting WHERE key=$k", null, ("$k", "lic_out:" + fp)) is string s && int.TryParse(s, out var v) ? v : 0) + 1;

    /// <summary>Xuất gói tính năng cho một máy: ký bằng khóa riêng, gắn dấu máy, mã hóa cho máy đó. Core bắt buộc.</summary>
    public static byte[] Export(SqliteConnection c, string machineCode, IEnumerable<FeatureGrant> grants, string title, string? note, string privatePem)
    {
        var list = grants.GroupBy(g => g.Code).Select(g => g.First()).ToList();
        if (list.Any(g => All.All(a => a.Code != g.Code))) throw new BusinessException("Tính năng không hợp lệ.");
        if (list.All(g => g.Code != Core)) throw new BusinessException("Gói tính năng phải có Core (đơn hàng, danh mục) – các tính năng khác dùng kèm Core.");
        if (list.Any(g => g.Expires is DateTime e && e.Date < DateTime.Today)) throw new BusinessException("Ngày hết hạn phải từ hôm nay trở đi.");
        var (pub, fp) = MachineIdentity.ParseCode(machineCode);
        var serial = NextSerial(c, fp);
        var lic = new FeatureLicense(FormatName, FormatVer, serial, DateTime.Now, string.IsNullOrWhiteSpace(title) ? "Gói tính năng" : title.Trim(), string.IsNullOrWhiteSpace(note) ? null : note.Trim(), fp,
            All.Where(a => list.Any(g => g.Code == a.Code)).Select(a => list.First(g => g.Code == a.Code) with { Expires = list.First(g => g.Code == a.Code).Expires?.Date }).ToList());
        var bytes = ConfigService.Seal(Sign(lic, privatePem), pub, fp);
        Set(c, "lic_out:" + fp, serial.ToString());
        AuditLog.Write(c, "config", "Xuất gói tính năng", LicenseId, null, $"số {serial} · {Describe(lic)} · máy {MachineIdentity.ShortOf(fp)}");
        return bytes;
    }

    public static byte[] Sign(FeatureLicense lic, string privatePem)
    {
        using var k = ECDsa.Create();
        try { k.ImportFromPem(privatePem); } catch (Exception) { throw new BusinessException("Tệp khóa ký không hợp lệ (cần khóa riêng PEM)."); }
        var payload = JsonSerializer.Serialize(lic);
        var sig = k.SignData(Encoding.UTF8.GetBytes(payload), HashAlgorithmName.SHA256);
        var msig = k.SignData(Encoding.UTF8.GetBytes(MachineLock.Token(LicenseId, lic.Serial, lic.Machine)), HashAlgorithmName.SHA256);
        return Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new SignedConfig(payload, Convert.ToBase64String(sig), ConfigService.KeyId(k.ExportSubjectPublicKeyInfoPem()), Convert.ToBase64String(msig))));
    }

    static void Set(SqliteConnection c, string key, string value) =>
        Db.Exec(c, "INSERT INTO app_setting(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=$v", null, ("$k", key), ("$v", value));

    // ---------------- Chặn ở tầng dữ liệu ----------------
    /// <summary>Bảng chứng từ theo tính năng: không thêm dòng mới khi tính năng chưa cấp / hết hạn. Danh mục ghi qua gói cấu hình (mở khóa riêng).</summary>
    static string? TableFeature(string t) => t switch
    {
        "stock_doc" or "stock_doc_line" or "stock_txn" or "stock_count" or "stock_count_line" or "issue_qty" or "issue_qty_new" or "issue_set" or "assignment" or "assignment_line"
            or "carry_ledger" or "reservation" or "material_transfer" or "material_transfer_line" or "surplus_transfer" or "surplus_transfer_line" or "period_lock" or "period_lock_balance" => Npl,
        "fg_doc" or "fg_line" or "fg_pack" or "fg_pack_line" => Tp,
        "order" or "order_line" or "order_snapshot" or "order_variant_qty" or "order_delivery" or "order_delivery_line" or "place" or "supplier" => Core,
        _ => null
    };

    static readonly System.Text.RegularExpressions.Regex InsertInto = new(@"^\s*INSERT\s+(?:OR\s+\w+\s+)?INTO\s+""?(\w+)""?", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>Chặn thêm dòng vào bảng của tính năng không dùng được (bản Khách hàng). Sửa / xóa không chặn (đóng đơn, xóa đơn… vẫn làm được).</summary>
    internal static void Guard(string sql)
    {
        if (!Enforced || _open > 0) return;
        var m = InsertInto.Match(sql);
        if (!m.Success || TableFeature(m.Groups[1].Value.ToLowerInvariant()) is not string f || Has(f)) return;
        throw new BusinessException(LockText(f) + "\nLiên hệ nhà cung cấp để mua / gia hạn gói tính năng (Danh mục & định mức › Gói cấu hình mã hàng).");
    }

    /// <summary>Mở tạm (cài gói cấu hình, phục hồi dữ liệu, nâng cấp cấu trúc).</summary>
    public static IDisposable Unlock() { Interlocked.Increment(ref _open); return new Scope(); }
    sealed class Scope : IDisposable { bool _done; public void Dispose() { if (!_done) { _done = true; Interlocked.Decrement(ref _open); } } }

    /// <summary>Đặt lại (kiểm thử).</summary>
    public static void Reset() { Current = null; _seen = DateTime.MinValue; }
}
