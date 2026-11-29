namespace QuanLyNPL.Data;

/// <summary>
/// Khóa công khai của nhà cung cấp gói cấu hình. Ứng dụng chỉ cài gói có chữ ký khớp một trong các khóa này.
/// Khóa riêng tương ứng KHÔNG nằm trong mã nguồn; nhà cung cấp giữ để ký khi xuất gói.
/// Đổi / thêm khóa: thêm khóa công khai mới vào danh sách (giữ khóa cũ để gói đã bán vẫn cài được).
/// </summary>
public static class ConfigKeys
{
    public static readonly string[] Trusted =
    {
        """
-----BEGIN PUBLIC KEY-----
MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEWhSi7KflI6VCmsej6nvIQJQE6piq
oTSpSvh2vItWy4R0menyoTiaJGZFVuekUM6ByrmE0OeTbvK59vpj9v7O5w==
-----END PUBLIC KEY-----
""",
    };
}
