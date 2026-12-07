namespace QuanLyNPL.Data;

/// <summary>
/// Bản Khách hàng: dữ liệu khai báo (khách hàng, NPL, lưới size, mã hàng, chủng loại, BOM) chỉ được ghi qua gói cấu hình
/// đã ký của nhà cung cấp. Bản Quản trị (Locked = false) khai báo tự do và xuất gói.
/// Cài gói / dọn dữ liệu mở khóa tạm trong phạm vi <see cref="Unlock"/>.
/// </summary>
public static class MasterData
{
    public static bool Locked { get; set; }
    static int _open;   // đếm bằng Interlocked: nhiều luồng có thể mở / đóng cùng lúc

    public static void Require(string what)
    {
        if (Locked && _open == 0)
            throw new BusinessException($"Bản Khách hàng không {what}: dữ liệu khai báo (khách hàng, NPL, lưới size, mã hàng, chủng loại, BOM) " +
                                        "chỉ cập nhật bằng gói cấu hình của nhà cung cấp (Quản trị › Gói cấu hình mã hàng).");
    }

    /// <summary>Mở khóa tạm (cài gói cấu hình đã xác thực chữ ký, dọn dữ liệu).</summary>
    public static IDisposable Unlock() { Interlocked.Increment(ref _open); return new Scope(); }
    sealed class Scope : IDisposable { bool _done; public void Dispose() { if (!_done) { _done = true; Interlocked.Decrement(ref _open); } } }
}
