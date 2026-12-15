using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace QuanLyNPL.Data;

/// <summary>
/// Danh tính của máy tính đang chạy phần mềm: cặp khóa ECDH P-256 sinh cố định từ định danh Windows của máy (MachineGuid).
/// <b>Mã máy</b> = khóa công khai (dạng nén) + 2 byte kiểm tra, viết base32 theo nhóm 4 ký tự – khách gửi cho nhà cung cấp;
/// nhà cung cấp mã hóa gói cấu hình bằng mã này nên chỉ máy đó giải mã và cài được.
/// <b>Dấu máy</b> (Fp) = 16 ký tự hex rút từ mã máy – ghi trong gói đã ký và trong dữ liệu đã cài.
/// Cài lại Windows / đổi ổ cứng chứa Windows → mã máy đổi, cần xin gói mới.
/// </summary>
public sealed class MachineIdentity
{
    const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
    static readonly BigInteger P = BigInteger.Parse("0FFFFFFFF00000001000000000000000000000000FFFFFFFFFFFFFFFFFFFFFFFF", System.Globalization.NumberStyles.HexNumber);
    static readonly BigInteger B = BigInteger.Parse("05AC635D8AA3A93E7B3EBBD55769886BC651D06B0CC53B0F63BCE3C3E27D2604B", System.Globalization.NumberStyles.HexNumber);
    static readonly BigInteger N = BigInteger.Parse("0FFFFFFFF00000000FFFFFFFFFFFFFFFFBCE6FAADA7179E84F3B9CAC2FC632551", System.Globalization.NumberStyles.HexNumber);

    readonly byte[] _d;
    public byte[] PublicX { get; }
    public byte[] PublicY { get; }
    /// <summary>Mã máy đầy đủ (56 ký tự, nhóm 4).</summary>
    public string Code { get; }
    /// <summary>Dấu máy (16 ký tự hex).</summary>
    public string Fp { get; }
    /// <summary>Dấu máy rút gọn để hiển thị / in trên phiếu, vd. A1B2-C3D4.</summary>
    public string Short => ShortOf(Fp);
    /// <summary>Dòng nhỏ in ở chân trang phiếu / báo cáo PDF: tài liệu rò rỉ ra ngoài biết từ máy nào.</summary>
    public static string Stamp => "Máy " + Current.Short;

    MachineIdentity(byte[] d)
    {
        _d = d;
        (PublicX, PublicY) = PublicFromPrivate(d);
        var comp = Compress(PublicX, PublicY);
        Code = EncodeCode(comp);
        Fp = FpOf(comp);
    }

    static readonly BigInteger Gx = BigInteger.Parse("06B17D1F2E12C4247F8BCE6E563A440F277037D812DEB33A0F4A13945D898C296", System.Globalization.NumberStyles.HexNumber);
    static readonly BigInteger Gy = BigInteger.Parse("04FE342E2FE1A7F9B8EE7EB4A7C0F9E162BCE33576B315ECECBB6406837BF51F5", System.Globalization.NumberStyles.HexNumber);

    /// <summary>Khóa công khai từ khóa riêng: tính trực tiếp trên đường cong P-256 (không phụ thuộc thư viện mật mã của hệ điều hành).</summary>
    static (byte[] x, byte[] y) PublicFromPrivate(byte[] d)
    {
        BigInteger Mod(BigInteger v) => (v % P + P) % P;
        BigInteger Inv(BigInteger v) => BigInteger.ModPow(Mod(v), P - 2, P);
        (BigInteger x, BigInteger y)? Add((BigInteger x, BigInteger y)? a, (BigInteger x, BigInteger y)? b)
        {
            if (a is null) return b; if (b is null) return a;
            var (x1, y1) = a.Value; var (x2, y2) = b.Value;
            BigInteger l;
            if (x1 == x2) { if (Mod(y1 + y2) == 0) return null; l = Mod((3 * x1 * x1 - 3) * Inv(2 * y1)); }
            else l = Mod((y2 - y1) * Inv(x2 - x1));
            var x3 = Mod(l * l - x1 - x2);
            return (x3, Mod(l * (x1 - x3) - y1));
        }
        var k = new BigInteger(d, isUnsigned: true, isBigEndian: true);
        (BigInteger x, BigInteger y)? r = null, q = (Gx, Gy);
        for (; k > 0; k >>= 1) { if (!k.IsEven) r = Add(r, q); q = Add(q, q); }
        byte[] B32(BigInteger v) { var b = v.ToByteArray(isUnsigned: true, isBigEndian: true); var o = new byte[32]; b.CopyTo(o, 32 - b.Length); return o; }
        return (B32(r!.Value.x), B32(r.Value.y));
    }

    /// <summary>Khóa 32 byte dẫn xuất riêng cho máy này theo mục đích (vd. khóa bọc tệp khóa dữ liệu) – không rời máy.</summary>
    public byte[] DeriveKey(string purpose) => HKDF.DeriveKey(HashAlgorithmName.SHA256, _d, 32, info: Encoding.UTF8.GetBytes(purpose));

    public static string ShortOf(string fp) => fp.Length >= 8 ? $"{fp[..4]}-{fp[4..8]}" : fp;

    /// <summary>Sinh danh tính từ một chuỗi định danh (MachineGuid). Dùng trực tiếp trong kiểm thử để giả lập nhiều máy.</summary>
    public static MachineIdentity FromSeed(string seed)
    {
        var h = SHA256.HashData(Encoding.UTF8.GetBytes("QLNPL-MACHINE-v1|" + seed));
        while (true)
        {
            var v = new BigInteger(h, isUnsigned: true, isBigEndian: true);
            if (v > 0 && v < N) return new MachineIdentity(h);
            h = SHA256.HashData(h);
        }
    }

    static MachineIdentity? _current;
    /// <summary>Danh tính máy đang chạy (kiểm thử có thể gán để giả lập máy khác).</summary>
    public static MachineIdentity Current { get => _current ??= FromSeed(ReadMachineSeed()); set => _current = value; }

    static string ReadMachineSeed()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var g = Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Cryptography", "MachineGuid", null) as string;
                if (!string.IsNullOrWhiteSpace(g)) return "WIN|" + g.Trim().ToUpperInvariant();
            }
            else
                foreach (var f in new[] { "/etc/machine-id", "/var/lib/dbus/machine-id" })
                    if (File.Exists(f) && File.ReadAllText(f).Trim() is { Length: > 0 } id) return "NIX|" + id;
        }
        catch (Exception) { /* không đọc được: dùng tên máy */ }
        return "NAME|" + Environment.MachineName.ToUpperInvariant();
    }

    // ---------------- Mã máy ----------------
    static byte[] Compress(byte[] x, byte[] y)
    {
        var r = new byte[33];
        r[0] = (byte)((y[^1] & 1) == 0 ? 2 : 3);
        x.CopyTo(r, 1);
        return r;
    }

    static string FpOf(byte[] comp) => Convert.ToHexString(SHA256.HashData(comp))[..16];

    static string EncodeCode(byte[] comp)
    {
        var all = comp.Concat(SHA256.HashData(comp).Take(2)).ToArray();   // 35 byte = 280 bit = 56 ký tự
        var sb = new StringBuilder();
        int buf = 0, bits = 0;
        foreach (var b in all)
        {
            buf = (buf << 8) | b; bits += 8;
            while (bits >= 5) { sb.Append(Alphabet[(buf >> (bits - 5)) & 31]); bits -= 5; }
        }
        var s = sb.ToString();
        return string.Join("-", Enumerable.Range(0, s.Length / 4).Select(i => s.Substring(i * 4, 4)));
    }

    /// <summary>Chuẩn hóa mã máy người dùng dán vào (bỏ dấu gạch, khoảng trắng, chữ thường).</summary>
    public static string NormalizeCode(string code)
    {
        var s = new string(code.ToUpperInvariant().Where(ch => Alphabet.Contains(ch)).ToArray());
        return string.Join("-", Enumerable.Range(0, s.Length / 4).Select(i => s.Substring(i * 4, 4))) + (s.Length % 4 == 0 ? "" : "-" + s[(s.Length / 4 * 4)..]);
    }

    /// <summary>Đọc mã máy → khóa công khai của máy đó + dấu máy. Sai / thiếu ký tự → báo lỗi.</summary>
    public static (ECParameters pub, string fp) ParseCode(string code)
    {
        var s = new string(code.ToUpperInvariant().Where(ch => Alphabet.Contains(ch)).ToArray());
        const string bad = "Mã máy không hợp lệ: cần đủ 56 ký tự (14 nhóm 4 ký tự) đúng như phần mềm của khách hiển thị – hãy sao chép lại nguyên văn.";
        if (s.Length != 56) throw new BusinessException(bad);
        var bytes = new List<byte>(); int buf = 0, bits = 0;
        foreach (var ch in s)
        {
            buf = (buf << 5) | Alphabet.IndexOf(ch); bits += 5;
            if (bits >= 8) { bytes.Add((byte)((buf >> (bits - 8)) & 0xFF)); bits -= 8; }
        }
        var comp = bytes.Take(33).ToArray();
        if (!SHA256.HashData(comp).Take(2).SequenceEqual(bytes.Skip(33).Take(2)) || (comp[0] != 2 && comp[0] != 3)) throw new BusinessException(bad);
        var x = new BigInteger(comp.AsSpan(1), isUnsigned: true, isBigEndian: true);
        if (x >= P) throw new BusinessException(bad);
        var rhs = ((BigInteger.ModPow(x, 3, P) - 3 * x + B) % P + P) % P;
        var y = BigInteger.ModPow(rhs, (P + 1) / 4, P);
        if (BigInteger.ModPow(y, 2, P) != rhs) throw new BusinessException(bad);
        if ((y.IsEven ? 2 : 3) != comp[0]) y = P - y;
        var yb = y.ToByteArray(isUnsigned: true, isBigEndian: true);
        var Y = new byte[32]; yb.CopyTo(Y, 32 - yb.Length);
        var prm = new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = comp[1..], Y = Y } };
        return (prm, FpOf(comp));
    }

    // ---------------- Mã hóa gói cho một máy ----------------
    static readonly byte[] KdfLabel = Encoding.UTF8.GetBytes("QLNPL-SEAL-v1");

    /// <summary>Mã hóa nội dung cho máy có khóa công khai <paramref name="machinePub"/> (ECDH tạm thời + AES-256-GCM).</summary>
    public static (byte[] epk, byte[] nonce, byte[] cipher, byte[] tag) Seal(ECParameters machinePub, string fp, byte[] plain)
    {
        using var them = ECDiffieHellman.Create(machinePub);
        using var eph = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var key = eph.DeriveKeyFromHash(them.PublicKey, HashAlgorithmName.SHA256, KdfLabel, null);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[plain.Length]; var tag = new byte[16];
        using (var aes = new AesGcm(key, 16)) aes.Encrypt(nonce, plain, cipher, tag, Encoding.UTF8.GetBytes(fp));
        return (eph.PublicKey.ExportSubjectPublicKeyInfo(), nonce, cipher, tag);
    }

    /// <summary>Giải mã nội dung đã mã hóa cho máy này. Sai máy / tệp bị sửa → báo lỗi.</summary>
    public byte[] Open(byte[] epk, byte[] nonce, byte[] cipher, byte[] tag)
    {
        try
        {
            using var me = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, D = _d, Q = new ECPoint { X = PublicX, Y = PublicY } });
            using var them = ECDiffieHellman.Create(); them.ImportSubjectPublicKeyInfo(epk, out _);
            var key = me.DeriveKeyFromHash(them.PublicKey, HashAlgorithmName.SHA256, KdfLabel, null);
            var plain = new byte[cipher.Length];
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(nonce, cipher, tag, plain, Encoding.UTF8.GetBytes(Fp));
            return plain;
        }
        catch (CryptographicException) { throw new BusinessException("Không giải mã được gói cấu hình: gói không dành cho máy này hoặc tệp đã bị hỏng / sửa đổi."); }
    }
}
