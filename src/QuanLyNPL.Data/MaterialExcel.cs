using ClosedXML.Excel;

namespace QuanLyNPL.Data;

/// <summary>Một dòng NPL đọc từ Excel (Row = số dòng trong file, để báo lỗi).</summary>
public sealed record MaterialExcelLine(int Row, string Code, string Name, string Unit, string? Note, string? AltUnit, decimal? AltFactor);

/// <summary>Mẫu và đọc danh mục NPL từ Excel: Mã NPL | Tên | ĐVT tồn | Ghi chú | Đơn vị nhập phụ | Hệ số quy đổi.</summary>
public static class MaterialExcel
{
    static readonly string[] Headers = { "Mã NPL (*)", "Tên NPL (*)", "ĐVT tồn (*)", "Ghi chú / quy cách", "Đơn vị nhập phụ (vd. kg)", "Hệ số quy đổi (1 đơn vị phụ = ? ĐVT tồn)" };

    public static void WriteTemplate(IEnumerable<MaterialRow> existing, Stream output)
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("NPL");
        for (var i = 0; i < Headers.Length; i++) ws.Cell(1, i + 1).Value = Headers[i];
        ws.Row(1).Style.Font.Bold = true; ws.Row(1).Style.Fill.BackgroundColor = XLColor.LightGray;
        var r = 2;
        foreach (var m in existing)
        {
            ws.Cell(r, 1).Value = m.Code; ws.Cell(r, 2).Value = m.Name; ws.Cell(r, 3).Value = m.Unit; ws.Cell(r, 4).Value = m.Note ?? "";
            if (m.AltUnit is not null) { ws.Cell(r, 5).Value = m.AltUnit; if (m.AltFactor is decimal f) ws.Cell(r, 6).Value = f; }
            r++;
        }
        if (r == 2) { ws.Cell(2, 1).Value = "VD-VAI01"; ws.Cell(2, 2).Value = "Vải chính kaki (dòng ví dụ – xóa trước khi nhập)"; ws.Cell(2, 3).Value = "m"; ws.Cell(2, 5).Value = "kg"; ws.Cell(2, 6).Value = 3.2; }
        var guide = wb.AddWorksheet("Hướng dẫn");
        guide.Cell(1, 1).Value = "Mỗi dòng một mã NPL của khách hàng đang chọn trong phần mềm. Cột có (*) bắt buộc.";
        guide.Cell(2, 1).Value = "Mã đã có thì cập nhật tên / ĐVT / ghi chú / quy đổi; mã mới thì thêm. Có lỗi ở bất kỳ dòng nào thì không ghi dòng nào.";
        guide.Cell(3, 1).Value = "Quy đổi: vải nhập theo kg, tồn theo m → Đơn vị nhập phụ = kg, Hệ số = số mét trong 1 kg.";
        ws.Columns().AdjustToContents(); guide.Column(1).Width = 110;
        wb.SaveAs(output);
    }

    /// <summary>Đọc sheet đầu; bỏ dòng trống. Lỗi định dạng báo theo số dòng, có lỗi thì không trả dòng nào.</summary>
    public static List<MaterialExcelLine> Read(Stream input)
    {
        using var wb = new XLWorkbook(input);
        var ws = wb.Worksheet(1);
        var list = new List<MaterialExcelLine>(); var errs = new List<string>();
        foreach (var row in ws.RowsUsed().Skip(1))
        {
            string S(int col) => row.Cell(col).GetString().Trim();
            if (Enumerable.Range(1, 6).All(i => S(i).Length == 0)) continue;
            var n = row.RowNumber();
            if (S(1).Length == 0) { errs.Add($"Dòng {n}: thiếu mã NPL."); continue; }
            decimal? factor = null;
            if (S(6).Length > 0)
            {
                var cell = row.Cell(6);
                if (cell.DataType == XLDataType.Number) factor = (decimal)cell.GetDouble();
                else
                {
                    var t = S(6).Replace(" ", ""); if (t.Contains(',') && t.Contains('.')) t = t.Replace(".", "").Replace(',', '.'); else t = t.Replace(',', '.');
                    if (decimal.TryParse(t, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var f)) factor = f;
                    else { errs.Add($"Dòng {n}: hệ số quy đổi không phải số."); continue; }
                }
            }
            list.Add(new MaterialExcelLine(n, S(1), S(2), S(3), S(4).Length == 0 ? null : S(4), S(5).Length == 0 ? null : S(5), factor));
        }
        if (errs.Count > 0) throw new BusinessException(string.Join("\n", errs));
        if (list.Count == 0) throw new BusinessException("File không có dòng NPL nào.");
        return list;
    }
}
