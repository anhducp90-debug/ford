using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using Microsoft.Data.Sqlite;

namespace QuanLyNPL.Data;

/// <summary>Một dòng bảng tổng vật tư của khách hàng (đọc từ Excel).</summary>
public sealed record CustomerTotalRow(int Row, string? Code, string Name, string? Unit, decimal Total);

/// <summary>
/// Đối chiếu nhu cầu NPL của đơn (phần mềm tính từ BOM) với bảng tổng vật tư khách hàng gửi.
/// Đọc file theo mẫu của phần mềm (Mã NPL | Tên NPL | ĐVT | Tổng vật tư) hoặc đúng bảng của khách
/// (STT | TÊN NPL | ĐỊNH MỨC | ĐƠN VỊ | SỐ LƯỢNG HÀNG | TỔNG VẬT TƯ…): tự tìm dòng tiêu đề; khớp theo mã NPL, không có mã thì theo tên.
/// </summary>
public static class CustomerTotalsCompare
{
    public static string Norm(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var d = s.Trim().ToUpperInvariant().Replace('Đ', 'D').Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var ch in d)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(char.IsLetterOrDigit(ch) || ch == '#' || ch == '.' ? ch : ' ');
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    public static void WriteTemplate(Stream output)
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Tong vat tu");
        string[] h = { "Mã NPL", "Tên NPL", "ĐVT", "Tổng vật tư" };
        for (var i = 0; i < h.Length; i++) { ws.Cell(1, i + 1).Value = h[i]; ws.Cell(1, i + 1).Style.Font.Bold = true; }
        ws.Cell(2, 2).Value = "(dán bảng tổng vật tư của khách – có thể bỏ trống Mã NPL, phần mềm khớp theo tên)";
        var g = wb.AddWorksheet("Hướng dẫn");
        g.Cell(1, 1).Value = "Có thể dùng thẳng file của khách: phần mềm tự tìm dòng tiêu đề có cột 'Tổng vật tư' (hoặc 'Tổng') và cột 'Tên NPL' / 'Mã NPL'.";
        g.Cell(2, 1).Value = "Khớp theo mã NPL (có hoặc không có tiền tố mã khách hàng); không có mã thì khớp theo tên (không phân biệt dấu, hoa thường).";
        g.Column(1).Width = 120; ws.Columns().AdjustToContents();
        wb.SaveAs(output);
    }

    public static List<CustomerTotalRow> Read(Stream input)
    {
        using var wb = new XLWorkbook(input);
        foreach (var ws in wb.Worksheets)
        {
            var used = ws.RangeUsed();
            if (used is null) continue;
            int lastRow = used.LastRow().RowNumber(), lastCol = used.LastColumn().ColumnNumber();
            for (var hr = 1; hr <= Math.Min(20, lastRow); hr++)
            {
                int code = 0, name = 0, unit = 0, total = 0;
                for (var col = 1; col <= lastCol; col++)
                {
                    var t = Norm(ws.Cell(hr, col).GetString());
                    if (t.Length == 0) continue;
                    if (code == 0 && (t.StartsWith("MA NPL") || t == "MA" || t.StartsWith("MA VAT TU") || t == "CODE")) code = col;
                    else if (name == 0 && (t.StartsWith("TEN") || t.Contains("NGUYEN PHU LIEU") || t == "NPL")) name = col;
                    else if (unit == 0 && (t == "DVT" || t.StartsWith("DON VI") || t == "UNIT")) unit = col;
                    else if (total == 0 && (t.StartsWith("TONG VAT TU") || t.StartsWith("TONG NHU CAU") || t == "TONG" || t.StartsWith("TONG SO LUONG") || t == "TOTAL")) total = col;
                }
                if (total == 0 || (code == 0 && name == 0)) continue;
                var rows = new List<CustomerTotalRow>();
                for (var r = hr + 1; r <= lastRow; r++)
                {
                    var cd = code > 0 ? ws.Cell(r, code).GetString().Trim() : "";
                    var nm = name > 0 ? ws.Cell(r, name).GetString().Trim() : "";
                    var cell = ws.Cell(r, total);
                    if (cd.Length == 0 && nm.Length == 0) continue;
                    decimal v;
                    if (cell.DataType == XLDataType.Number) v = (decimal)cell.GetDouble();
                    else if (!Num.TryDec(cell.GetString(), out v)) continue;   // dòng ghi chú / tiêu đề phụ
                    rows.Add(new(r, cd.Length > 0 ? cd : null, nm, unit > 0 ? ws.Cell(r, unit).GetString().Trim() : null, v));
                }
                if (rows.Count > 0) return rows;
            }
        }
        throw new BusinessException("Không tìm thấy bảng tổng vật tư: cần một dòng tiêu đề có cột \"Tổng vật tư\" (hoặc \"Tổng\") và cột \"Mã NPL\" hoặc \"Tên NPL\".");
    }

    /// <summary>So sánh: KHỚP khi chênh ≤ 0,01; LỆCH NHỎ khi ≤ 1%; còn lại LỆCH. Kèm NPL không tìm thấy và NPL có trong đơn mà bảng khách không có.</summary>
    public static ReportTable Compare(SqliteConnection c, long orderId, IReadOnlyList<CustomerTotalRow> rows)
    {
        var orders = new OrderService(c);
        var o = new Queries(c).Orders().Single(x => x.Id == orderId);
        var demand = orders.CalculateDemand(orderId).TotalByMaterial;
        var mats = new Queries(c).Materials(o.CustomerId).Where(m => m.CustomerId == o.CustomerId).ToList();
        var byCode = mats.ToDictionary(m => m.Code, StringComparer.OrdinalIgnoreCase);
        var byName = mats.GroupBy(m => Norm(m.Name)).ToDictionary(g => g.Key, g => g.ToList());
        var cat = new CatalogRepository(c);
        var used = new HashSet<string>();
        var outRows = new List<object?[]>();
        int ok = 0, small = 0, bad = 0, missing = 0;
        foreach (var r in rows)
        {
            MaterialRow? m = null; var how = "";
            if (r.Code is not null)
            {
                var code = cat.ResolveCode(o.CustomerId, r.Code);
                if (byCode.TryGetValue(code, out var mm)) { m = mm; how = "mã"; }
            }
            if (m is null && byName.TryGetValue(Norm(r.Name), out var nl) && nl.Count == 1) { m = nl[0]; how = "tên"; }
            if (m is null)
            {
                var cand = mats.Where(x => Norm(x.Name).Contains(Norm(r.Name)) || (Norm(r.Name).Length >= 4 && Norm(r.Name).Contains(Norm(x.Name)))).ToList();
                if (cand.Count == 1) { m = cand[0]; how = "tên gần đúng"; }
            }
            if (m is null)
            {
                missing++;
                outRows.Add(new object?[] { r.Row.ToString(), r.Code ?? "", r.Name, r.Unit ?? "", r.Total, null, null, null, "KHÔNG TÌM THẤY NPL", "" });
                continue;
            }
            used.Add(m.Code);
            var app = demand.GetValueOrDefault(m.Code);
            var diff = app - r.Total;
            var pct = r.Total != 0 ? Math.Round(diff / r.Total * 100, 2) : (decimal?)null;
            var res = Math.Abs(diff) <= 0.01m ? "KHỚP" : pct is decimal p && Math.Abs(p) <= 1 ? "LỆCH NHỎ" : "LỆCH";
            if (res == "KHỚP") ok++; else if (res == "LỆCH NHỎ") small++; else bad++;
            var unitNote = r.Unit is { Length: > 0 } u && Norm(u) != Norm(m.Unit) ? $" · ĐVT khách {u} ≠ {m.Unit}" : "";
            outRows.Add(new object?[] { r.Row.ToString(), m.Code, m.Name, m.Unit, r.Total, app, diff, pct, res, $"khớp theo {how}{unitNote}" });
        }
        var extra = demand.Where(kv => !used.Contains(kv.Key) && kv.Value != 0).OrderBy(kv => kv.Key).ToList();
        foreach (var (code, v) in extra)
            outRows.Add(new object?[] { null, code, mats.FirstOrDefault(x => x.Code == code)?.Name ?? "", mats.FirstOrDefault(x => x.Code == code)?.Unit ?? "", null, v, null, null, "KHÔNG CÓ TRONG BẢNG KHÁCH", "" });
        var filters = new List<string>
        {
            $"Đơn {o.No} · {o.ProductCode} · khách hàng {o.CustomerCode}",
            $"Kết quả: {ok} khớp · {small} lệch nhỏ (≤ 1%) · {bad} lệch · {missing} không tìm thấy NPL · {extra.Count} NPL phần mềm có mà bảng khách không có"
        };
        return new("Đối chiếu tổng vật tư với bảng của khách", filters,
            new[] { "Dòng file", "Mã NPL", "Tên NPL", "ĐVT", "Bảng khách", "Phần mềm", "Chênh", "Chênh %", "Kết quả", "Ghi chú" }, outRows);
    }
}
