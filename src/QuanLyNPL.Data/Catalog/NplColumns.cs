using ClosedXML.Excel;

namespace QuanLyNPL.Data;

/// <summary>
/// Cột đối chiếu "Tên NPL" + "ĐVT tồn" đặt ngay sau cột "Mã NPL" trong mọi file Excel mẫu có NPL (phiếu nhập, BOM, mã hàng).
/// Chỉ để người điền nhìn đúng NPL – khi đọc lại phần mềm bỏ qua (lấy theo mã). File cũ không có hai cột này vẫn đọc được.
/// </summary>
public static class NplColumns
{
    public const string Name = "Tên NPL", Unit = "ĐVT tồn";
    /// <summary>Số dòng trống có sẵn công thức tự hiện tên / ĐVT khi gõ mã NPL.</summary>
    public const int FormulaRows = 200;

    /// <summary>2 nếu sau cột mã NPL là cột Tên NPL (file mẫu mới), 0 nếu file cũ.</summary>
    public static int Offset(IXLWorksheet ws, int matCol) =>
        ws.Cell(1, matCol + 1).GetString().Trim().StartsWith(Name, StringComparison.OrdinalIgnoreCase) ? 2 : 0;

    /// <summary>Ghi tiêu đề hai cột đối chiếu (sau cột mã NPL).</summary>
    public static void Head(IXLWorksheet ws, int matCol)
    {
        ws.Cell(1, matCol + 1).Value = Name; ws.Cell(1, matCol + 2).Value = Unit;
        ws.Range(1, matCol + 1, 1, matCol + 2).Style.Font.Bold = true;
        ws.Range(1, matCol + 1, 1, matCol + 2).Style.Font.FontColor = XLColor.FromHtml("#667085");
    }

    /// <summary>Giá trị đối chiếu cho dòng đã biết NPL.</summary>
    public static void Values(IXLWorksheet ws, int row, int matCol, string? name, string? unit)
    {
        ws.Cell(row, matCol + 1).Value = name ?? ""; ws.Cell(row, matCol + 2).Value = unit ?? "";
    }

    /// <summary>
    /// Công thức tra tên / ĐVT từ sheet danh sách NPL (cột A mã, B tên, C ĐVT) cho các dòng trống từ <paramref name="fromRow"/>:
    /// gõ mã NPL là thấy tên và đơn vị ngay trong Excel.
    /// </summary>
    public static void Formulas(IXLWorksheet ws, int matCol, int fromRow, string listSheet, int rows = FormulaRows)
    {
        var col = XLHelper.GetColumnLetterFromNumber(matCol);
        for (var r = fromRow; r < fromRow + rows; r++)
        {
            ws.Cell(r, matCol + 1).FormulaA1 = $"IF({col}{r}=\"\",\"\",IFERROR(VLOOKUP({col}{r},'{listSheet}'!$A:$C,2,FALSE),\"(không có mã này)\"))";
            ws.Cell(r, matCol + 2).FormulaA1 = $"IF({col}{r}=\"\",\"\",IFERROR(VLOOKUP({col}{r},'{listSheet}'!$A:$C,3,FALSE),\"\"))";
        }
        ws.Range(fromRow, matCol + 1, fromRow + rows - 1, matCol + 2).Style.Font.FontColor = XLColor.FromHtml("#667085");
    }
}
