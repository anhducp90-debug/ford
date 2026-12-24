using ClosedXML.Excel;

namespace QuanLyNPL.Data;

/// <summary>
/// Mở tệp Excel để nhập: tệp đang mở ở Excel vẫn đọc được; tệp không phải .xlsx (csv, .xls cũ, tệp hỏng, có mật khẩu)
/// báo lỗi dễ hiểu thay vì "lỗi không mong muốn".
/// </summary>
public static class ExcelFile
{
    /// <summary>Mở tệp để đọc, cho phép chương trình khác (Excel) đang mở / ghi tệp đó.</summary>
    public static FileStream OpenRead(string path)
    {
        try { return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new BusinessException(ex is FileNotFoundException or DirectoryNotFoundException
                ? $"Không tìm thấy tệp {Path.GetFileName(path)}."
                : $"Không mở được tệp {Path.GetFileName(path)}: tệp đang bị chương trình khác khóa hoặc không có quyền đọc. Đóng tệp ở chương trình đó rồi thử lại.");
        }
    }

    /// <summary>Đọc bảng tính từ luồng; tệp không phải Excel .xlsx hợp lệ → BusinessException.</summary>
    public static XLWorkbook Load(Stream input)
    {
        try { return new XLWorkbook(input); }
        catch (Exception ex) when (ex is not BusinessException and not OutOfMemoryException)
        {
            throw new BusinessException("Tệp không phải bảng tính Excel (.xlsx) hợp lệ – có thể là tệp .csv / .xls cũ, tệp hỏng hoặc có mật khẩu. " +
                                        "Mở tệp bằng Excel, chọn Lưu thành › Excel Workbook (.xlsx), bỏ mật khẩu rồi nhập lại.");
        }
    }
}
