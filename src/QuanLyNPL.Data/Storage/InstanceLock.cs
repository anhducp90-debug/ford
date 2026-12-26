namespace QuanLyNPL.Data;

/// <summary>
/// Chặn mở 2 phần mềm cùng lúc trên một thư mục dữ liệu (một máy, một người dùng): giữ một tệp khóa mở độc quyền suốt phiên làm việc.
/// Phần mềm tắt (kể cả tắt đột ngột) thì hệ điều hành tự nhả khóa.
/// </summary>
public sealed class InstanceLock : IDisposable
{
    public const string FileName = "dang_mo.lock";
    readonly FileStream _fs;
    InstanceLock(FileStream fs) => _fs = fs;

    /// <summary>Lấy khóa; null = thư mục dữ liệu đang được một cửa sổ GarmentStock khác dùng.</summary>
    public static InstanceLock? TryAcquire(string dataDir)
    {
        Directory.CreateDirectory(dataDir);
        try { return new InstanceLock(new FileStream(Path.Combine(dataDir, FileName), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)); }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    public const string Message = "GarmentStock đang mở ở một cửa sổ khác trên máy này.\nHãy dùng cửa sổ đang mở (xem thanh tác vụ). Mở hai cửa sổ cùng lúc trên một dữ liệu có thể làm lệch số liệu.";

    public void Dispose() => _fs.Dispose();
}
