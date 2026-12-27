using System.Security.Cryptography;
using System.Text;

namespace QuanLyNPL.Data;

/// <summary>Gói tin giữa điện thoại và máy tính: AES-256-GCM, khóa riêng từng máy; [12 byte iv][mã hóa][16 byte thẻ xác thực].</summary>
public static class PhoneCrypto
{
    public static byte[] Seal(byte[] key, byte[] plain, string aad)
    {
        var res = new byte[12 + plain.Length + 16];
        RandomNumberGenerator.Fill(res.AsSpan(0, 12));
        using var g = new AesGcm(key, 16);
        g.Encrypt(res.AsSpan(0, 12), plain, res.AsSpan(12, plain.Length), res.AsSpan(12 + plain.Length, 16), Encoding.UTF8.GetBytes(aad));
        return res;
    }

    /// <summary>null = sai khóa / bị sửa / không đúng dạng.</summary>
    public static byte[]? Open(byte[] key, byte[] data, string aad)
    {
        if (data.Length < 28) return null;
        var plain = new byte[data.Length - 28];
        try
        {
            using var g = new AesGcm(key, 16);
            g.Decrypt(data.AsSpan(0, 12), data.AsSpan(12, plain.Length), data.AsSpan(data.Length - 16), plain, Encoding.UTF8.GetBytes(aad));
            return plain;
        }
        catch (CryptographicException) { return null; }
    }

    public static string ReqAad(string device) => "gsk1|req|" + device;
    public static string ResAad(string device, string rid) => "gsk1|res|" + device + "|" + rid;
    public static string B64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
