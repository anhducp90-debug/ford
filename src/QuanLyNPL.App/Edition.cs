namespace QuanLyNPL.App;

/// <summary>
/// Ba bản từ cùng mã nguồn:
/// - Bản QUẢN TRỊ (nhà cung cấp, build với -p:Edition=Admin): khai báo khách hàng / NPL / lưới size / mã hàng / chủng loại / BOM và xuất gói cấu hình đã ký.
/// - Bản KHÁCH HÀNG (mặc định, bản full): dữ liệu khai báo chỉ nhận qua gói cấu hình (xem, không sửa); dùng đầy đủ đơn hàng, kho, cấp phát, báo cáo.
/// - Bản LITE – KHO THÀNH PHẨM (-p:Edition=Lite): chỉ kho thành phẩm, dữ liệu riêng; tự khai báo khách hàng / mã hàng / chủng loại / lưới size / nơi giao,
///   lập đơn; không có kho NPL, BOM, gói cấu hình; không khóa theo máy.
/// </summary>
public static class Edition
{
#if ADMIN
    public static bool IsAdmin { get; set; } = true;
#else
    public static bool IsAdmin { get; set; } = false;
#endif
#if LITE
    public static bool IsLite { get; set; } = true;
#else
    public static bool IsLite { get; set; } = false;
#endif
    /// <summary>Tự khai báo danh mục (khách hàng, mã hàng, chủng loại, lưới size): bản Quản trị và bản Lite.</summary>
    public static bool CanDeclare => IsAdmin || IsLite || !QuanLyNPL.Data.Features.Enforced || QuanLyNPL.Data.Features.Has(QuanLyNPL.Data.Features.Core) && QuanLyNPL.Data.Features.Current is not null;
    /// <summary>Tự khai báo NPL, nhà cung cấp, BOM & định mức: bản Quản trị, hoặc bản Khách hàng có gói Kho NPL.</summary>
    public static bool CanDeclareNpl => IsAdmin || (!IsLite && CanDeclare && QuanLyNPL.Data.Features.Has(QuanLyNPL.Data.Features.Npl));
    /// <summary>Bản Khách hàng (gói tính năng, gói cấu hình gắn máy).</summary>
    public static bool IsCustomer => !IsAdmin && !IsLite;
    public static string Name => IsAdmin ? "GarmentStock - Quản trị cấu hình" : IsLite ? "GarmentStock Lite – Kho thành phẩm" : "GarmentStock - Quản Lý Nguyên Phụ Liệu";
    public static string ShortLabel => IsAdmin ? "BẢN QUẢN TRỊ" : IsLite ? "BẢN LITE" : "BẢN KHÁCH HÀNG";
    /// <summary>Dòng phụ dưới tên GarmentStock (menu trái, màn khóa).</summary>
    public static string Sub => IsAdmin ? "Quản trị cấu hình" : IsLite ? "Lite – Kho thành phẩm" : "Quản lý nguyên phụ liệu";
    /// <summary>Thư mục dữ liệu riêng cho từng bản (cài nhiều bản trên một máy không lẫn dữ liệu).</summary>
    public static string DataFolder => IsAdmin ? "QuanLyNPL_Admin" : IsLite ? "GarmentStock_Lite" : "QuanLyNPL";
    /// <summary>Đặt khóa dữ liệu khai báo ở tầng dữ liệu theo bản đang chạy.</summary>
    public static void Apply()
    {
        QuanLyNPL.Data.MasterData.Bound = IsCustomer;
        QuanLyNPL.Data.Features.Enforced = IsCustomer;   // gói tính năng chỉ áp dụng bản Khách hàng
        ApplyRights();
        if (App.X is { } x) x.RefreshFeatures();
    }

    /// <summary>Quyền khai báo theo gói tính năng (gọi lại sau khi cài gói / phục hồi dữ liệu): Core → khách hàng, mã hàng, chủng loại, lưới size; Kho NPL → NPL, BOM.</summary>
    public static void ApplyRights()
    {
        QuanLyNPL.Data.MasterData.Locked = !CanDeclare;
        QuanLyNPL.Data.MasterData.NplLocked = !CanDeclareNpl && !IsLite;
    }
}
