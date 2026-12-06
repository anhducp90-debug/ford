using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using QuanLyNPL.Core;

namespace QuanLyNPL.Data;

// ---------- Nội dung gói cấu hình mã hàng ----------
public sealed record CfgMaterial(string Code, string Name, string Unit, string? Note, string? AltUnit, decimal? AltFactor);
public sealed record CfgGridItem(string Size, string? Voc, string? Cao);
public sealed record CfgVariant(string Code, string Name, string Group, decimal QtyPerSet);
public sealed record CfgBomLine(string Material, string Size, decimal Usage, decimal Waste, string Part, decimal? Qty = null, decimal? Dim = null, string? DimUnit = null);
/// <summary>Type = TO_CAT / SAN_XUAT / DONG_GOI; Variant null khi PerSet. ValidFrom = ngày hiệu lực của phiên bản BOM ở nhà cung cấp.</summary>
public sealed record CfgBom(string Type, bool PerSet, string? Variant, List<CfgBomLine> Lines, DateTime? ValidFrom = null);

/// <summary>
/// Gói cấu hình của MỘT mã hàng: đủ dữ liệu để ứng dụng chạy với mã hàng đó (khách hàng, NPL, lưới size, mã hàng,
/// chủng loại, mọi BOM). Có phiên bản; định danh = "{mã khách hàng}/{mã hàng}".
/// </summary>
public sealed record ConfigData(
    string Format, int FormatVersion, string Id, int Version, DateTime CreatedAt, string Title, string? Note,
    string CustomerCode, string CustomerName, List<CfgMaterial> Materials,
    string GridCode, string GridName, List<CfgGridItem> GridItems,
    string ProductCode, string ProductName, List<CfgVariant> Variants, List<CfgBom> Boms, string? Machine = null, bool Trial = false);

/// <summary>
/// Gói DÙNG THỬ: mỗi khách hàng được 1 gói cho 1 mã hàng đơn giản. Bản Quản trị chặn xuất gói dùng thử thứ hai cho cùng khách hàng / máy;
/// bản Khách hàng chỉ cài được một gói dùng thử (gói dùng thử khác bị từ chối). Giới hạn "mã hàng đơn giản" nằm trong nội dung đã ký.
/// </summary>
public static class TrialLimits
{
    public const int MaxVariants = 3, MaxMaterials = 20, MaxSizes = 12;
    public const string InstalledKey = "trial_cfg";

    /// <summary>Lỗi nếu mã hàng vượt giới hạn "đơn giản" (null = đạt).</summary>
    public static string? Check(ConfigData d)
    {
        var over = new List<string>();
        if (d.Variants.Count > MaxVariants) over.Add($"{d.Variants.Count} chủng loại (tối đa {MaxVariants})");
        if (d.Materials.Count > MaxMaterials) over.Add($"{d.Materials.Count} NPL (tối đa {MaxMaterials})");
        if (d.GridItems.Count > MaxSizes) over.Add($"{d.GridItems.Count} size (tối đa {MaxSizes})");
        return over.Count == 0 ? null : $"Mã hàng {d.ProductCode} không phải mã hàng đơn giản cho gói dùng thử: {string.Join(", ", over)}.";
    }
}

/// <summary>Tệp gói: nội dung (JSON) + chữ ký số ECDSA P-256 / SHA-256 của nhà cung cấp.
/// MachineSig = chữ ký trên (gói, phiên bản, dấu máy) – lưu lại khi cài để kiểm tra dữ liệu thuộc đúng máy.</summary>
public sealed record SignedConfig(string Payload, string Signature, string KeyId, string? MachineSig = null);

/// <summary>Gói đã mã hóa cho một máy: chỉ máy có mã máy tương ứng giải mã được (ECDH P-256 + AES-256-GCM).</summary>
public sealed record SealedConfig(string Format, string Machine, string Epk, string Nonce, string Data, string Tag);

/// <summary>Máy khách đã đăng ký ở bản Quản trị để xuất gói.</summary>
public sealed record ConfigMachine(string Code, string Fp, string Label, DateTime CreatedAt)
{
    public string Short => MachineIdentity.ShortOf(Fp);
}

public sealed record ConfigPreview(ConfigData Data, string KeyId, string Hash, int? InstalledVersion, bool SameAsInstalled,
    List<string> Adds, List<string> Updates, List<string> Unchanged, List<string> Errors, List<string> Notes,
    string? MachineSig = null, string? KeyPem = null)
{
    public bool CanApply => Errors.Count == 0;
}

public sealed record InstalledConfig(string ConfigId, int Version, string Title, DateTime InstalledAt, string KeyId, string Summary, string? Machine = null);

/// <summary>
/// Gói cấu hình mã hàng: nhà cung cấp XUẤT (ký bằng khóa riêng) từ dữ liệu đã khai báo; người dùng CÀI vào ứng dụng.
/// Cài = ghi đè mục đã có nhưng khác thông số, ghi thêm mục chưa có; BOM khác thì thêm phiên bản mới (giữ lịch sử);
/// mục có trong ứng dụng nhưng không có trong gói được giữ nguyên.
/// </summary>
public sealed class ConfigService(SqliteConnection c)
{
    public const string FormatName = "QLNPL-CONFIG";
    public const int FormatVer = 1;
    public const string FileExt = "qlnpl";
    public const string SealedFormat = "QLNPL-SEALED";
    static readonly JsonSerializerOptions Json = new() { WriteIndented = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // ---------------- Khóa ký ----------------
    public static string KeyId(string publicPem)
    {
        using var k = ECDsa.Create(); k.ImportFromPem(publicPem);
        return Convert.ToHexString(SHA256.HashData(k.ExportSubjectPublicKeyInfo()))[..12];
    }

    /// <summary>Tạo cặp khóa mới (PEM): khóa riêng giữ bí mật để ký; khóa công khai đưa vào ứng dụng để kiểm tra.</summary>
    public static (string privatePem, string publicPem) NewKeyPair()
    {
        using var k = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (k.ExportPkcs8PrivateKeyPem(), k.ExportSubjectPublicKeyInfoPem());
    }

    // ---------------- Xuất (nhà cung cấp) ----------------
    public int NextVersion(long productId) =>
        (Db.Scalar(c, "SELECT value FROM app_setting WHERE key=$k", null, ("$k", $"cfg_out:{productId}")) is string s && int.TryParse(s, out var v) ? v : 0) + 1;

    public ConfigData Build(long productId, int version, string title, string? note)
    {
        var q = new Queries(c); var cat = new CatalogRepository(c);
        var p = q.Products().FirstOrDefault(x => x.Id == productId) ?? throw new BusinessException("Mã hàng không tồn tại.");
        var cust = q.Customers().First(x => x.Id == p.CustomerId);
        var grid = q.Grids().First(g => g.Id == p.GridId);
        var variants = q.Variants(productId);
        var boms = new List<CfgBom>();
        foreach (var b in q.Boms(productId))
        {
            var ver = q.BomVersions(b.Id).FirstOrDefault();   // phiên bản mới nhất
            if (ver is null) continue;
            boms.Add(new(b.Type, b.PerSet, b.PerSet ? null : b.VariantCode,
                q.BomLines(ver.Id).Select(l => new CfgBomLine(l.Material, l.Size, l.Usage, l.Waste, l.Part, l.Qty, l.Dim, l.DimUnit)).ToList(), ver.CreatedAt.Date));
        }
        if (boms.Count == 0) throw new BusinessException($"Mã hàng {p.Code} chưa có BOM nào có phiên bản: chưa xuất cấu hình được.");
        var used = boms.SelectMany(b => b.Lines.Select(l => l.Material)).ToHashSet();
        var mats = q.Materials(p.CustomerId).Where(m => used.Contains(m.Code))
            .Select(m => new CfgMaterial(m.Code, m.Name, m.Unit, m.Note, m.AltUnit, m.AltFactor)).ToList();
        return new(FormatName, FormatVer, $"{cust.Code}/{p.Code}", version, DateTime.Now, title.Trim().Length > 0 ? title.Trim() : $"{p.Code} – {p.Name}", note,
            cust.Code, cust.Name, mats, grid.Code, grid.Name, cat.GridItems(grid.Id).Select(i => new CfgGridItem(i.Code, i.Voc, i.Cao)).ToList(),
            p.Code, p.Name, variants.Select(v => new CfgVariant(v.Code, v.Name, v.Group, v.QtyPerSet)).ToList(), boms);
    }

    /// <summary>
    /// Xuất gói đã ký. Có <paramref name="machineCode"/>: gói gắn với máy đó (dấu máy nằm trong nội dung đã ký) và được mã hóa
    /// chỉ máy đó giải mã được – bản Khách hàng chỉ cài loại gói này. Ghi nhớ số phiên bản đã xuất của mã hàng.
    /// </summary>
    public byte[] Export(long productId, string title, string? note, string privatePem, int? version = null, string? machineCode = null, bool trial = false)
    {
        var v = version ?? NextVersion(productId);
        var data = Build(productId, v, title, note);
        if (trial)
        {
            if (machineCode is null) throw new BusinessException("Gói dùng thử phải cấp cho một máy.");
            if (TrialLimits.Check(data) is string lim) throw new BusinessException(lim);
            var tfp = MachineIdentity.ParseCode(machineCode).fp;
            if (Setting($"cfg_trial_cust:{data.CustomerCode}") is string pc && pc != data.ProductCode)
                throw new BusinessException($"Khách hàng {data.CustomerCode} đã được cấp gói dùng thử cho mã hàng {pc}. Mỗi khách hàng chỉ dùng thử 1 mã hàng.");
            if (Setting($"cfg_trial_fp:{tfp}") is string id && id != data.Id)
                throw new BusinessException($"Máy {MachineIdentity.ShortOf(tfp)} đã được cấp gói dùng thử {id}. Mỗi máy chỉ cài được 1 gói dùng thử.");
            data = data with { Trial = true, Title = data.Title.StartsWith("[Dùng thử]") ? data.Title : "[Dùng thử] " + data.Title };
        }
        byte[] bytes;
        string where = "";
        if (machineCode is not null)
        {
            var (pub, fp) = MachineIdentity.ParseCode(machineCode);
            data = data with { Machine = fp };
            bytes = Seal(Sign(data, privatePem), pub, fp);
            where = $" · máy {MachineIdentity.ShortOf(fp)}" + (Machines().FirstOrDefault(m => m.Fp == fp) is { } cm ? $" ({cm.Label})" : "");
        }
        else bytes = Sign(data, privatePem);
        SetSetting($"cfg_out:{productId}", v.ToString());
        if (trial) { SetSetting($"cfg_trial_cust:{data.CustomerCode}", data.ProductCode); SetSetting($"cfg_trial_fp:{data.Machine}", data.Id); }
        AuditLog.Write(c, "config", trial ? "Xuất cấu hình dùng thử" : "Xuất cấu hình", data.Id, null, $"phiên bản {v} · {data.Title}{where}");
        return bytes;
    }

    string? Setting(string key) => Db.Scalar(c, "SELECT value FROM app_setting WHERE key=$k", null, ("$k", key)) as string;
    void SetSetting(string key, string value) =>
        Db.Exec(c, "INSERT INTO app_setting(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=$v", null, ("$k", key), ("$v", value));

    /// <summary>Gói dùng thử đã cài trên dữ liệu này (định danh "khách hàng/mã hàng"), null nếu chưa.</summary>
    public string? InstalledTrial => Setting(TrialLimits.InstalledKey);

    public static byte[] Sign(ConfigData data, string privatePem)
    {
        using var k = ECDsa.Create();
        try { k.ImportFromPem(privatePem); } catch (Exception) { throw new BusinessException("Tệp khóa ký không hợp lệ (cần khóa riêng PEM)."); }
        var payload = JsonSerializer.Serialize(data, Json);
        var sig = k.SignData(Encoding.UTF8.GetBytes(payload), HashAlgorithmName.SHA256);
        var msig = data.Machine is null ? null : Convert.ToBase64String(k.SignData(Encoding.UTF8.GetBytes(MachineLock.Token(data.Id, data.Version, data.Machine)), HashAlgorithmName.SHA256));
        var pub = k.ExportSubjectPublicKeyInfoPem();
        return Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new SignedConfig(payload, Convert.ToBase64String(sig), KeyId(pub), msig), Json));
    }

    /// <summary>Mã hóa gói đã ký cho một máy.</summary>
    public static byte[] Seal(byte[] signedFile, System.Security.Cryptography.ECParameters machinePub, string fp)
    {
        var (epk, nonce, cipher, tag) = MachineIdentity.Seal(machinePub, fp, signedFile);
        return Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new SealedConfig(SealedFormat, fp, Convert.ToBase64String(epk), Convert.ToBase64String(nonce),
            Convert.ToBase64String(cipher), Convert.ToBase64String(tag)), Json));
    }

    // ---------------- Máy khách (bản Quản trị) ----------------
    public List<ConfigMachine> Machines() =>
        Db.Query(c, "SELECT code,fp,label,created_at FROM config_machine ORDER BY label", r => new ConfigMachine(r.GetString(0), r.GetString(1), r.GetString(2), Db.Date(r.GetString(3))));

    /// <summary>Lưu máy khách (mã máy + tên gợi nhớ). Mã đã có thì cập nhật tên.</summary>
    public ConfigMachine SaveMachine(string code, string label)
    {
        var (_, fp) = MachineIdentity.ParseCode(code);
        var norm = MachineIdentity.NormalizeCode(code);
        if (string.IsNullOrWhiteSpace(label)) throw new BusinessException("Nhập tên gợi nhớ cho máy (vd. 307 – máy kho chị Lan).");
        Db.Exec(c, "INSERT INTO config_machine(code,fp,label,created_at) VALUES($c,$f,$l,$t) ON CONFLICT(code) DO UPDATE SET label=$l", null,
            ("$c", norm), ("$f", fp), ("$l", label.Trim()), ("$t", Db.Date(DateTime.Now)));
        return Machines().First(m => m.Fp == fp);
    }

    public void DeleteMachine(string code) => Db.Exec(c, "DELETE FROM config_machine WHERE code=$c", null, ("$c", code));

    // ---------------- Kiểm tra (người dùng) ----------------
    /// <summary>Đọc tệp gói, kiểm tra chữ ký với các khóa công khai tin cậy. Sai chữ ký / đã bị sửa → từ chối.</summary>
    public static (ConfigData data, string keyId, string hash) Verify(byte[] file, IEnumerable<string>? trustedPublicPems = null)
    {
        var r = VerifyFull(file, trustedPublicPems);
        return (r.data, r.keyId, r.hash);
    }

    /// <summary>
    /// Kiểm tra đầy đủ: gói mã hóa → phải dành cho máy này (dấu máy) rồi giải mã; chữ ký hợp lệ; dấu máy trong nội dung đã ký khớp máy này.
    /// Bản Khách hàng từ chối gói không gắn máy.
    /// </summary>
    public static (ConfigData data, string keyId, string hash, string? machineSig, string keyPem) VerifyFull(byte[] file, IEnumerable<string>? trustedPublicPems = null)
    {
        var me = MachineIdentity.Current;
        SealedConfig? sealedEnv = null;
        try { sealedEnv = JsonSerializer.Deserialize<SealedConfig>(file, Json); } catch (Exception) { /* không phải JSON hợp lệ – xử lý bên dưới */ }
        if (sealedEnv is { Format: SealedFormat })
        {
            if (!string.Equals(sealedEnv.Machine, me.Fp, StringComparison.OrdinalIgnoreCase))
                throw new BusinessException($"Gói cấu hình này cấp cho máy {MachineIdentity.ShortOf(sealedEnv.Machine ?? "")}, không phải máy này ({me.Short}) – không cài được.\n" +
                                            "Mỗi gói chỉ dùng cho một máy: gửi Mã máy của máy này cho nhà cung cấp để nhận gói riêng.");
            byte[] Bin(string? x) { try { return Convert.FromBase64String(x ?? ""); } catch (FormatException) { throw new BusinessException("Gói cấu hình bị hỏng."); } }
            file = me.Open(Bin(sealedEnv.Epk), Bin(sealedEnv.Nonce), Bin(sealedEnv.Data), Bin(sealedEnv.Tag));
        }
        SignedConfig env;
        try { env = JsonSerializer.Deserialize<SignedConfig>(file, Json) ?? throw new FormatException(); }
        catch (Exception) { throw new BusinessException("Tệp không phải gói cấu hình của ứng dụng."); }
        var payload = Encoding.UTF8.GetBytes(env.Payload ?? "");
        byte[] sig;
        try { sig = Convert.FromBase64String(env.Signature ?? ""); } catch (FormatException) { throw new BusinessException("Gói cấu hình không có chữ ký hợp lệ."); }
        var ok = false; string keyId = "", keyPem = "";
        foreach (var pem in trustedPublicPems ?? ConfigKeys.Trusted)
        {
            using var k = ECDsa.Create(); k.ImportFromPem(pem);
            if (k.VerifyData(payload, sig, HashAlgorithmName.SHA256)) { ok = true; keyId = KeyId(pem); keyPem = pem; break; }
        }
        if (!ok) throw new BusinessException("Gói cấu hình không do nhà cung cấp phát hành hoặc đã bị sửa đổi – không cài được.");
        var data = JsonSerializer.Deserialize<ConfigData>(payload, Json) ?? throw new BusinessException("Gói cấu hình rỗng.");
        if (data.Format != FormatName) throw new BusinessException("Tệp không phải gói cấu hình của ứng dụng.");
        if (data.FormatVersion > FormatVer) throw new BusinessException("Gói cấu hình dùng định dạng mới hơn: hãy cập nhật ứng dụng.");
        if (data.Machine is not null)
        {
            if (!string.Equals(data.Machine, me.Fp, StringComparison.OrdinalIgnoreCase))
                throw new BusinessException($"Gói cấu hình này cấp cho máy {MachineIdentity.ShortOf(data.Machine)}, không phải máy này ({me.Short}) – không cài được.");
            if (!MachineLock.ValidToken(data.Id, data.Version, data.Machine, env.MachineSig, new[] { keyPem }))
                throw new BusinessException("Gói cấu hình không do nhà cung cấp phát hành hoặc đã bị sửa đổi – không cài được.");
        }
        else if (MasterData.Locked)
            throw new BusinessException($"Gói cấu hình này không gắn với máy nào – bản Khách hàng chỉ cài gói cấp riêng cho máy này ({me.Short}).\n" +
                                        "Gửi Mã máy (hiện ở màn hình này) cho nhà cung cấp để nhận gói.");
        return (data, keyId, Convert.ToHexString(SHA256.HashData(payload))[..16], data.Machine is null ? null : env.MachineSig, keyPem);
    }

    // ---------------- Xem trước + cài ----------------
    static BomType ParseType(string t) => t switch { "TO_CAT" => BomType.ToCat, "SAN_XUAT" => BomType.SanXuat, "DONG_GOI" => BomType.DongGoi, _ => throw new BusinessException($"Loại BOM \"{t}\" không hợp lệ.") };
    static string Lbl(CfgBom b) => $"BOM {BomTypes.Label(ParseType(b.Type))} {(b.PerSet ? "theo bộ" : "chủng loại " + b.Variant)}";

    static string Inv(decimal? d) => d?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
    static string LinesKey(IEnumerable<(string m, string s, decimal u, decimal w, string p, decimal? q, decimal? d, string? du)> ls) =>
        string.Join("|", ls.Select(l => $"{l.m}~{l.s}~{Inv(l.u)}~{Inv(l.w)}~{l.p}~{Inv(l.q)}~{Inv(l.d)}~{l.du}").OrderBy(x => x, StringComparer.Ordinal));
    static string Key(IEnumerable<BomLineRow> ls) => LinesKey(ls.Select(l => (l.Material, l.Size, l.Usage, l.Waste, l.Part, l.Qty, l.Dim, l.DimUnit)));
    static string Key(IEnumerable<CfgBomLine> ls) => LinesKey(ls.Select(l => (l.Material, l.Size, l.Usage, l.Waste, l.Part ?? "", l.Qty, l.Dim, l.DimUnit)));

    public List<InstalledConfig> Installed() =>
        Db.Query(c, "SELECT config_id,version,title,installed_at,key_id,summary,machine FROM config_install ORDER BY id DESC",
            r => new InstalledConfig(r.GetString(0), r.GetInt32(1), r.GetString(2), Db.Date(r.GetString(3)), r.GetString(4), r.GetString(5), r.IsDBNull(6) ? null : r.GetString(6)));

    public ConfigPreview Preview(byte[] file, IEnumerable<string>? trusted = null)
    {
        var (d, keyId, hash, msig, pem) = VerifyFull(file, trusted);
        return Preview(d, keyId, hash, msig, pem);
    }

    public ConfigPreview Preview(ConfigData d, string keyId, string hash, string? machineSig = null, string? keyPem = null)
    {
        var q = new Queries(c); var cat = new CatalogRepository(c);
        var adds = new List<string>(); var upd = new List<string>(); var same = new List<string>(); var errs = new List<string>(); var notes = new List<string>();
        var last = Db.Query(c, "SELECT version,hash FROM config_install WHERE config_id=$i ORDER BY version DESC, id DESC LIMIT 1", r => (v: r.GetInt32(0), h: r.GetString(1)), null, ("$i", d.Id)).FirstOrDefault();
        int? installed = last == default ? null : last.v;
        var sameAsInstalled = last != default && last.h == hash;
        if (d.Trial)
        {
            if (TrialLimits.Check(d) is string lim) errs.Add(lim);
            if (InstalledTrial is string t && t != d.Id)
                errs.Add($"Đã dùng thử mã hàng {t}. Mỗi khách hàng được dùng thử 1 gói cấu hình cho 1 mã hàng – liên hệ nhà cung cấp để mua gói chính thức.");
            notes.Add("Gói dùng thử: 1 mã hàng đơn giản cho mỗi khách hàng.");
        }
        if (installed is int iv && d.Version < iv) notes.Add($"Đã cài phiên bản {iv}; gói này là phiên bản cũ hơn ({d.Version}). Cài sẽ đưa thông số về phiên bản {d.Version}.");

        // Khách hàng
        var cust = q.Customers().FirstOrDefault(x => x.Code == d.CustomerCode);
        if (cust is null) adds.Add($"Khách hàng {d.CustomerCode} – {d.CustomerName}");
        else if (cust.Name != d.CustomerName || !cust.Active) upd.Add($"Khách hàng {d.CustomerCode}: {(cust.Name != d.CustomerName ? $"tên \"{cust.Name}\" → \"{d.CustomerName}\"" : "")}{(!cust.Active ? " dùng lại" : "")}".Trim());
        else same.Add($"Khách hàng {d.CustomerCode}");

        // NPL
        var mats = q.Materials().ToDictionary(m => m.Code);
        var used = Db.Query(c, "SELECT DISTINCT m.code FROM stock_doc_line l JOIN material m ON m.id=l.material_id", r => r.GetString(0)).ToHashSet();
        foreach (var m in d.Materials)
        {
            if (!mats.TryGetValue(m.Code, out var e)) { adds.Add($"NPL {m.Code} – {m.Name} ({m.Unit})"); continue; }
            if (e.CustomerId is long k && (cust is null || k != cust.Id)) { errs.Add($"NPL {m.Code} đã có và thuộc khách hàng {e.CustomerCode} (mã NPL là duy nhất toàn hệ thống)."); continue; }
            if (e.Unit != m.Unit && used.Contains(m.Code)) { errs.Add($"NPL {m.Code} đã phát sinh giao dịch theo {e.Unit}, gói đổi sang {m.Unit} – không cài được."); continue; }
            var diff = new List<string>();
            if (e.Name != m.Name) diff.Add($"tên \"{e.Name}\" → \"{m.Name}\"");
            if (e.Unit != m.Unit) diff.Add($"ĐVT {e.Unit} → {m.Unit}");
            if ((e.Note ?? "") != (m.Note ?? "")) diff.Add("ghi chú");
            if ((e.AltUnit ?? "") != (m.AltUnit ?? "") || e.AltFactor != m.AltFactor) diff.Add($"quy đổi {(m.AltUnit is null ? "bỏ" : $"1 {m.AltUnit} = {AuditLog.N(m.AltFactor ?? 0)} {m.Unit}")}");
            if (!e.Active) diff.Add("dùng lại");
            if (e.CustomerId is null) diff.Add($"gán khách hàng {d.CustomerCode}");
            if (diff.Count > 0) upd.Add($"NPL {m.Code}: {string.Join(", ", diff)}"); else same.Add($"NPL {m.Code}");
        }

        // Lưới size
        var grid = q.Grids().FirstOrDefault(g => g.Code == d.GridCode);
        if (grid is null) adds.Add($"Lưới size {d.GridCode} ({d.GridItems.Count} size)");
        else
        {
            var have = cat.GridItems(grid.Id).Select(i => i.Code).ToHashSet();
            var missing = d.GridItems.Where(i => !have.Contains(i.Size)).Select(i => i.Size).ToList();
            if (missing.Count == 0) same.Add($"Lưới size {d.GridCode}");
            else if (cat.IsGridUsed(grid.Id))
                errs.Add($"Lưới size {d.GridCode} đã dùng và thiếu size {string.Join(", ", missing)} – không sửa được lưới đang dùng. Nhà cung cấp cần phát hành gói với mã lưới mới.");
            else upd.Add($"Lưới size {d.GridCode}: thêm size {string.Join(", ", missing)}");
            var extra = have.Except(d.GridItems.Select(i => i.Size)).ToList();
            if (extra.Count > 0) notes.Add($"Lưới size {d.GridCode} trong ứng dụng có thêm size {string.Join(", ", extra)} (giữ nguyên).");
        }

        // Mã hàng + chủng loại
        var prod = cust is null ? null : q.Products(cust.Id).FirstOrDefault(p => p.Code == d.ProductCode);
        if (prod is null) adds.Add($"Mã hàng {d.ProductCode} – {d.ProductName}");
        else
        {
            if (prod.GridCode != d.GridCode) errs.Add($"Mã hàng {d.ProductCode} đang dùng lưới size {prod.GridCode}, gói dùng lưới {d.GridCode} – không đổi được lưới của mã hàng.");
            if (prod.Name != d.ProductName || !prod.Active) upd.Add($"Mã hàng {d.ProductCode}: {(prod.Name != d.ProductName ? $"tên \"{prod.Name}\" → \"{d.ProductName}\"" : "")}{(!prod.Active ? " dùng lại" : "")}".Trim());
            else same.Add($"Mã hàng {d.ProductCode}");
        }
        var vars = prod is null ? new List<VariantRow>() : q.Variants(prod.Id);
        var hasOrders = prod is not null && Convert.ToInt32(Db.Scalar(c, "SELECT COUNT(*) FROM \"order\" WHERE product_id=$p", null, ("$p", prod.Id))) > 0;
        foreach (var v in d.Variants)
        {
            var e = vars.FirstOrDefault(x => x.Code == v.Code);
            if (e is null) { adds.Add($"Chủng loại {v.Code} – {v.Name} (SL/bộ {AuditLog.N(v.QtyPerSet)})"); continue; }
            if (e.QtyPerSet != v.QtyPerSet && hasOrders) { errs.Add($"Chủng loại {v.Code}: mã hàng đã có đơn, không đổi SL/bộ {AuditLog.N(e.QtyPerSet)} → {AuditLog.N(v.QtyPerSet)}."); continue; }
            if (e.Name != v.Name || e.Group != v.Group || e.QtyPerSet != v.QtyPerSet) upd.Add($"Chủng loại {v.Code}: {e.Name} · {e.Group} · {AuditLog.N(e.QtyPerSet)} → {v.Name} · {v.Group} · {AuditLog.N(v.QtyPerSet)}");
            else same.Add($"Chủng loại {v.Code}");
        }
        foreach (var e in vars.Where(x => d.Variants.All(v => v.Code != x.Code))) notes.Add($"Chủng loại {e.Code} có trong ứng dụng nhưng không có trong gói (giữ nguyên).");

        // BOM
        var cfgMats = d.Materials.Select(m => m.Code).ToHashSet();
        var sizes = d.GridItems.Select(i => i.Size).ToHashSet();
        var boms = prod is null ? new List<BomRow>() : q.Boms(prod.Id);
        foreach (var b in d.Boms)
        {
            BomType t;
            try { t = ParseType(b.Type); } catch (BusinessException ex) { errs.Add(ex.Message); continue; }
            var label = Lbl(b);
            if (!b.PerSet && d.Variants.All(v => v.Code != b.Variant)) { errs.Add($"{label}: chủng loại {b.Variant} không có trong gói."); continue; }
            foreach (var l in b.Lines.Where(l => !cfgMats.Contains(l.Material)).Select(l => l.Material).Distinct()) errs.Add($"{label}: NPL {l} không có trong danh sách NPL của gói.");
            var conflict = boms.Any(x => x.Type == b.Type && x.PerSet != b.PerSet);
            if (conflict) { errs.Add($"{label}: mã hàng đã khai BOM {BomTypes.Label(t)} {(b.PerSet ? "theo chủng loại" : "theo bộ")} – một loại BOM chỉ theo bộ hoặc theo chủng loại."); continue; }
            var e = boms.FirstOrDefault(x => x.Type == b.Type && x.PerSet == b.PerSet && (b.PerSet || x.VariantCode == b.Variant));
            var ver = e is null ? null : q.BomVersions(e.Id).FirstOrDefault();
            if (e is null || ver is null) { adds.Add($"{label} ({b.Lines.Count} dòng)"); continue; }
            var cur = Key(q.BomLines(ver.Id));
            var nw = Key(b.Lines);
            if (cur == nw) same.Add(label); else upd.Add($"{label}: phiên bản mới v{ver.No + 1} ({b.Lines.Count} dòng, thay v{ver.No})");
        }
        foreach (var e in boms.Where(x => d.Boms.All(b => b.Type != x.Type || b.PerSet != x.PerSet || (!b.PerSet && b.Variant != x.VariantCode))))
            notes.Add($"{e.Name} có trong ứng dụng nhưng không có trong gói (giữ nguyên).");
        return new(d, keyId, hash, installed, sameAsInstalled, adds, upd, same, errs, notes, machineSig, keyPem);
    }

    /// <summary>Chỉ dùng cho kiểm thử: giả lập sự cố giữa chừng (sau khi đã ghi danh mục, trước BOM).</summary>
    internal static Action? FailAfterCatalog;

    /// <summary>Cài gói: ghi đè mục khác thông số, ghi thêm mục mới. Gọi Preview trước; còn lỗi thì không cài.</summary>
    public ConfigPreview Apply(ConfigPreview pv)
    {
        if (MasterData.Locked && (pv.Data.Machine != MachineIdentity.Current.Fp || pv.MachineSig is null))
            throw new BusinessException("Bản Khách hàng chỉ cài gói cấu hình cấp riêng cho máy này.");
        using var _unlock = MasterData.Unlock();          // gói đã xác thực chữ ký: được ghi dữ liệu khai báo (cả bản Khách hàng)
        using var _unlockMachine = MachineLock.Unlock();   // cài gói cấp cho máy này là cách thoát chế độ chỉ xem
        var fresh = Preview(pv.Data, pv.KeyId, pv.Hash, pv.MachineSig, pv.KeyPem);   // dữ liệu có thể đã đổi từ lúc xem trước
        if (!fresh.CanApply) throw new BusinessException("Không cài được gói cấu hình:\n" + string.Join("\n", fresh.Errors));
        var d = fresh.Data;
        var q = new Queries(c); var cat = new CatalogRepository(c); var bomRepo = new BomRepository(c);
        using var tx = Db.Begin(c, deferred: false);   // cài trọn gói hoặc không thay đổi gì (mất điện / lỗi giữa chừng → hủy toàn bộ)

        var cust = q.Customers().FirstOrDefault(x => x.Code == d.CustomerCode);
        long custId;
        if (cust is null) custId = cat.AddCustomer(d.CustomerCode, d.CustomerName);
        else
        {
            custId = cust.Id;
            if (!cust.Active) cat.SetCustomerActive(custId, true);
            if (cust.Name != d.CustomerName) cat.UpdateCustomer(custId, d.CustomerName);
        }

        var existing = q.Materials().ToDictionary(m => m.Code);
        foreach (var m in d.Materials.Where(m => existing.TryGetValue(m.Code, out var e) && !e.Active)) cat.SetMaterialActive(m.Code, true);
        if (d.Materials.Count > 0)
            cat.ImportMaterials(custId, d.Materials.Select((m, i) => new MaterialExcelLine(i + 1, m.Code, m.Name, m.Unit, m.Note, m.AltUnit, m.AltFactor)).ToList());
        foreach (var m in d.Materials.Where(m => m.AltUnit is null && existing.TryGetValue(m.Code, out var e) && e.AltUnit is not null)) cat.SetMaterialConversion(m.Code, null, null);

        var grid = q.Grids().FirstOrDefault(g => g.Code == d.GridCode);
        long gridId;
        if (grid is null) gridId = cat.AddGrid(d.GridCode, d.GridName, d.GridItems.Select(i => (i.Size, i.Voc, i.Cao)));
        else
        {
            gridId = grid.Id;
            var have = cat.GridItems(gridId).Select(i => i.Code).ToHashSet();
            foreach (var i in d.GridItems.Where(i => !have.Contains(i.Size))) cat.AddGridItem(gridId, i.Size);
        }

        var prod = q.Products(custId).FirstOrDefault(p => p.Code == d.ProductCode);
        long prodId;
        if (prod is null) prodId = cat.AddProduct(custId, d.ProductCode, d.ProductName, gridId);
        else
        {
            prodId = prod.Id;
            if (!prod.Active) cat.SetProductActive(prodId, true);
            if (prod.Name != d.ProductName) cat.UpdateProduct(prodId, d.ProductName);
        }

        var vars = q.Variants(prodId).ToDictionary(v => v.Code);
        foreach (var v in d.Variants)
        {
            if (!vars.TryGetValue(v.Code, out var e)) cat.AddVariant(prodId, v.Code, v.Name, v.Group, v.QtyPerSet);
            else if (e.Name != v.Name || e.Group != v.Group || e.QtyPerSet != v.QtyPerSet) cat.UpdateVariant(e.Id, v.Name, v.Group, v.QtyPerSet);
        }
        var varIds = q.Variants(prodId).ToDictionary(v => v.Code, v => v.Id);
        FailAfterCatalog?.Invoke();

        var versions = 0;
        foreach (var b in d.Boms)
        {
            var t = ParseType(b.Type);
            var bomId = b.PerSet ? bomRepo.FindSet(prodId, t) ?? bomRepo.CreateSetBom(prodId, t)
                                 : bomRepo.Find(varIds[b.Variant!], t) ?? bomRepo.CreateBom(varIds[b.Variant!], t);
            var ver = q.BomVersions(bomId).FirstOrDefault();
            if (ver is not null && Key(q.BomLines(ver.Id)) == Key(b.Lines)) continue;
            // Ngày hiệu lực theo nhà cung cấp (đơn lập trước ngày cài vẫn dùng được); không sớm hơn phiên bản đang có để bản mới được áp dụng
            var from = b.ValidFrom ?? DateTime.Now;
            if (ver is not null && ver.CreatedAt > from) from = ver.CreatedAt;
            bomRepo.AddVersion(bomId, from, b.Lines.Select(l => new BomLineInput(l.Material, l.Size, l.Usage, l.Waste, l.Part ?? "", l.Qty, l.Dim, l.DimUnit)).ToList());
            versions++;
        }

        var summary = $"thêm {fresh.Adds.Count}, cập nhật {fresh.Updates.Count}, giữ nguyên {fresh.Unchanged.Count}";
        Db.Exec(c, "INSERT INTO config_install(config_id,version,title,installed_at,hash,key_id,summary,machine,machine_sig) VALUES($i,$v,$t,$a,$h,$k,$s,$m,$ms)", null,
            ("$i", d.Id), ("$v", d.Version), ("$t", d.Title), ("$a", Db.Date(DateTime.Now)), ("$h", fresh.Hash), ("$k", fresh.KeyId), ("$s", summary),
            ("$m", d.Machine), ("$ms", fresh.MachineSig));
        if (d.Trial) SetSetting(TrialLimits.InstalledKey, d.Id);
        AuditLog.Write(c, "config", d.Trial ? "Cài cấu hình dùng thử" : "Cài cấu hình", d.Id, null, $"phiên bản {d.Version} · {d.Title} · {summary}" + (d.Machine is null ? "" : $" · máy {MachineIdentity.ShortOf(d.Machine)}"));
        tx.Commit();
        if (MasterData.Locked) MachineLock.Check(c, pv.KeyPem is { Length: > 0 } k ? ConfigKeys.Trusted.Append(k) : null);
        return fresh;
    }
}
