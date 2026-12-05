namespace QuanLyNPL.App;

/// <summary>
/// Hai bản từ cùng mã nguồn:
/// - Bản QUẢN TRỊ (nhà cung cấp, build với -p:Edition=Admin): khai báo khách hàng / NPL / lưới size / mã hàng / chủng loại / BOM và xuất gói cấu hình đã ký.
/// - Bản KHÁCH HÀNG (mặc định): dữ liệu khai báo chỉ nhận qua gói cấu hình (xem, không sửa); dùng đầy đủ đơn hàng, kho, cấp phát, báo cáo.
/// </summary>
public static class Edition
{
#if ADMIN
    public static bool IsAdmin { get; set; } = true;
#else
    public static bool IsAdmin { get; set; } = false;
#endif
    public static string Name => IsAdmin ? "Quản lý kho NPL Xưởng May – Quản trị" : "Quản lý kho Nguyên Phụ Liệu Xưởng May";
    public static string ShortLabel => IsAdmin ? "BẢN QUẢN TRỊ" : "BẢN KHÁCH HÀNG";
    /// <summary>Thư mục dữ liệu riêng cho từng bản (cài cả hai trên một máy không lẫn dữ liệu).</summary>
    public static string DataFolder => IsAdmin ? "QuanLyNPL_Admin" : "QuanLyNPL";
    /// <summary>Đặt khóa dữ liệu khai báo ở tầng dữ liệu theo bản đang chạy.</summary>
    public static void Apply() => QuanLyNPL.Data.MasterData.Locked = !IsAdmin;
}
