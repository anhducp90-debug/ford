namespace QuanLyNPL.Data;

/// <summary>
/// Bản Khách hàng: dữ liệu khai báo (khách hàng, NPL, lưới size, mã hàng, chủng loại, BOM) chỉ được ghi qua gói cấu hình
/// đã ký của nhà cung cấp. Bản Quản trị (Locked = false) khai báo tự do và xuất gói.
/// Cài gói / dọn dữ liệu mở khóa tạm trong phạm vi <see cref="Unlock"/>.
/// </summary>
public static class MasterData
{
    /// <summary>Không được khai báo danh mục Core (khách hàng, mã hàng, chủng loại, lưới size): bản Khách hàng chưa có gói tính năng Core.</summary>
    public static bool Locked { get; set; }
    /// <summary>Không được khai báo NPL / BOM: bản Khách hàng chưa có gói tính năng Kho NPL.</summary>
    public static bool NplLocked { get; set; }
    /// <summary>Bản Khách hàng (gói gắn máy, dữ liệu chép sang máy khác → chỉ xem; không xóa chứng từ đã xác nhận). Không đổi theo gói tính năng.</summary>
    public static bool Bound { get; set; }
    static int _open;   // đếm bằng Interlocked: nhiều luồng có thể mở / đóng cùng lúc

    public static void Require(string what)
    {
        if (_open > 0) return;
        if (Locked)
            throw new BusinessException($"Bản Khách hàng không {what}: dữ liệu khai báo (khách hàng, NPL, lưới size, mã hàng, chủng loại, BOM) " +
                                        "chỉ cập nhật bằng gói cấu hình của nhà cung cấp, hoặc tự khai báo khi có gói tính năng (Danh mục & định mức › Gói cấu hình mã hàng).");
        if (NplLocked && (what.Contains("NPL") || what.Contains("BOM")))
            throw new BusinessException($"Chưa có gói tính năng Kho NPL nên không {what}: NPL và BOM nhận từ gói cấu hình của nhà cung cấp, hoặc tự khai báo khi mua gói Kho NPL.");
    }

    /// <summary>Mở khóa tạm (cài gói cấu hình đã xác thực chữ ký, dọn dữ liệu).</summary>
    public static IDisposable Unlock() { Interlocked.Increment(ref _open); return new Scope(); }
    sealed class Scope : IDisposable { bool _done; public void Dispose() { if (!_done) { _done = true; Interlocked.Decrement(ref _open); } } }
}
