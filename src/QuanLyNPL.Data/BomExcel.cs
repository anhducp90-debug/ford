using System.Globalization;
using ClosedXML.Excel;

namespace QuanLyNPL.Data;

/// <summary>
/// Mẫu và đọc file Excel BOM (BẢNG PHẲNG) của MỘT BOM (theo bộ hoặc theo một chủng loại).
/// Cột bắt buộc: material_code, size_code, usage, waste_percent. Cột tùy chọn (nhận theo tiêu đề): part (vị trí sử dụng),
/// qty (số lượng), dim (kích thước), dim_unit (đơn vị kích thước). Có qty / dim thì usage để trống – phần mềm tự tính.
/// </summary>
public static class BomExcel
{
    public static readonly string[] Headers = { "material_code", "size_code", "usage", "waste_percent" };
    /// <summary>Cột 5 (tùy chọn): hạng mục – cùng NPL nhiều hạng mục thì cộng dồn, mỗi hạng mục khai theo cách riêng.</summary>
    public const string PartHeader = "part";
    public static readonly string[] Optional = { "part", "qty", "dim", "dim_unit" };
    static readonly Dictionary<string, string> Alias = new(StringComparer.OrdinalIgnoreCase)
    {
        ["part"] = "part", ["vị trí"] = "part", ["vị trí sử dụng"] = "part", ["hạng mục"] = "part",
        ["qty"] = "qty", ["số lượng"] = "qty", ["sl"] = "qty",
        ["dim"] = "dim", ["kích thước"] = "dim", ["kt"] = "dim",
        ["dim_unit"] = "dim_unit", ["đv kích thước"] = "dim_unit", ["đơn vị kích thước"] = "dim_unit",
    };

    /// <summary>Mẫu cho BOM đã khai báo: khách hàng, mã hàng, chủng loại, loại BOM và danh sách size lấy từ hệ thống.</summary>
    public static void WriteTemplate(Microsoft.Data.Sqlite.SqliteConnection c, long bomId, Stream output)
    {
        var repo = new BomRepository(c); var info = repo.Info(bomId);
        var cust = (string)Db.Scalar(c, "SELECT code FROM customer WHERE id=$i", null, ("$i", info.CustomerId))!;
        var prod = (string)Db.Scalar(c, "SELECT code FROM product WHERE id=$i", null, ("$i", info.ProductId))!;
        WriteTemplate(output, cust, prod, info.PerSet ? "(theo bộ)" : info.VariantCode, info.Name, repo.Sizes(bomId));
    }

    public static void WriteTemplate(Stream output, string customer, string product, string variant, string bomName, IEnumerable<string> sizes)
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("BOM");
        for (var i = 0; i < Headers.Length; i++) ws.Cell(1, i + 1).SetValue(Headers[i]).Style.Font.Bold = true;
        for (var i = 0; i < Optional.Length; i++) ws.Cell(1, Headers.Length + 1 + i).SetValue(Optional[i]).Style.Font.Bold = true;
        ws.Cell(2, 1).SetValue("VAI01"); ws.Cell(2, 2).SetValue("*"); ws.Cell(2, 3).SetValue(1.25m); ws.Cell(2, 4).SetValue(3m);
        ws.Columns().AdjustToContents();
        var g = wb.AddWorksheet("HƯỚNG DẪN");
        var guide = new[] {
            $"Khách hàng: {customer}", $"Mã hàng: {product}", $"Chủng loại: {variant}", $"BOM: {bomName}",
            "", "size_code: '*' = định mức nền (mọi size); 'V:110' = theo vóc 110; 'C:56' = theo chiều cao 56; mã size (vd. 110/56) = riêng size đó.",
            "Ưu tiên khi tính (trong cùng NPL + hạng mục): Size cụ thể → Vóc → Chiều cao → Nền. NPL không có dòng nào áp dụng cho một size = không dùng ở size đó (tính 0).",
            "part (vị trí sử dụng): một NPL dùng ở nhiều vị trí trên chủng loại (vd. khóa cuộn: túi sườn, túi tay, nách) → mỗi vị trí một dòng, tên vị trí khác nhau. Nhu cầu NPL = tổng các vị trí.",
            "Ví dụ: KHOACUON5 | * | (trống) | 0 | Túi sườn | 2 | 28 | cm  và  KHOACUON5 | * | (trống) | 0 | Nách thông gió | 2 | 41 | cm.",
            "qty (số lượng chiếc ở vị trí đó), dim (kích thước mỗi chiếc), dim_unit (cm / mm / m / inch / yard): có các cột này thì để trống usage – định mức = qty × dim quy về ĐVT tồn (vd. 2 × 28 cm = 0,56 m). NPL tồn theo cái thì định mức = qty, kích thước để mô tả.",
            "usage ≥ 0; waste_percent ≥ 0 (để trống = 0). Chỉ dùng NPL của khách hàng trên và size trong sheet DANH SÁCH SIZE (size của mã hàng).",
            "Hệ thống không quy đổi size: định mức theo quy ước size khác phải quy đổi sang size của mã hàng trước khi nhập.",
            "Nếu có bất kỳ lỗi nào, không ghi dòng nào; phần mềm báo số dòng và nguyên nhân.",
            "Mỗi lần nhập tạo phiên bản BOM mới thay thế toàn bộ định mức của BOM này; phiên bản cũ vẫn được giữ." };
        for (var i = 0; i < guide.Length; i++) g.Cell(i + 1, 1).SetValue(guide[i]);
        var s = wb.AddWorksheet("DANH SÁCH SIZE");
        s.Cell(1, 1).SetValue("size_code").Style.Font.Bold = true;
        var r = 2; foreach (var z in sizes) s.Cell(r++, 1).SetValue(z);
        wb.SaveAs(output);
    }

    /// <summary>Đọc sheet BOM. Trả về dòng hợp lệ về cú pháp và số dòng Excel tương ứng, hoặc danh sách lỗi.</summary>
    public static (List<BomLineInput> lines, List<int> rows, List<string> errors) Read(Stream input)
    {
        using var wb = new XLWorkbook(input);
        var errors = new List<string>(); var lines = new List<BomLineInput>(); var rows = new List<int>();
        if (!wb.TryGetWorksheet("BOM", out var ws)) { errors.Add("Thiếu sheet 'BOM'."); return (lines, rows, errors); }
        for (var i = 0; i < Headers.Length; i++)
            if (!string.Equals(ws.Cell(1, i + 1).GetString().Trim(), Headers[i], StringComparison.OrdinalIgnoreCase))
                errors.Add($"Cột {i + 1} phải là '{Headers[i]}'.");
        if (errors.Count > 0) return (lines, rows, errors);

        var seen = new HashSet<(string, string, string)>();
        var opt = new Dictionary<string, int>();
        for (var col = Headers.Length + 1; col <= (ws.LastColumnUsed()?.ColumnNumber() ?? 0); col++)
            if (Alias.TryGetValue(ws.Cell(1, col).GetString().Trim(), out var k) && !opt.ContainsKey(k)) opt[k] = col;
        string Opt(int r, string k) => opt.TryGetValue(k, out var col) ? ws.Cell(r, col).GetString().Trim() : "";
        var last = ws.LastRowUsed()?.RowNumber() ?? 1;
        for (var r = 2; r <= last; r++)
        {
            if (Enumerable.Range(1, 4).All(c => ws.Cell(r, c).IsEmpty()) && opt.Values.All(c => ws.Cell(r, c).IsEmpty())) continue;
            var mat = ws.Cell(r, 1).GetString().Trim(); var size = ws.Cell(r, 2).GetString().Trim();
            var ok = true;
            if (mat == "") { errors.Add($"Dòng {r}: thiếu material_code"); ok = false; }
            if (size == "") { errors.Add($"Dòng {r}: thiếu size_code"); ok = false; }
            decimal? qty = null, dim = null; var dimUnit = Opt(r, "dim_unit");
            if (Opt(r, "qty") is { Length: > 0 } qt) { if (Num.TryQty(qt, out var q)) qty = q; else { errors.Add($"Dòng {r}: qty không phải số"); ok = false; } }
            if (Opt(r, "dim") is { Length: > 0 } dt) { if (Num.TryQty(dt, out var d)) dim = d; else { errors.Add($"Dòng {r}: dim không phải số"); ok = false; } }
            var usage = 0m;
            if (qty is null && dim is null && !TryNum(ws.Cell(r, 3), out usage)) { errors.Add($"Dòng {r}: usage không phải số (hoặc nhập qty / dim)"); ok = false; }
            var waste = 0m;
            if (!ws.Cell(r, 4).IsEmpty() && !TryNum(ws.Cell(r, 4), out waste)) { errors.Add($"Dòng {r}: waste_percent không phải số"); ok = false; }
            if (!ok) continue;
            var part = Opt(r, "part");
            foreach (var sz in size.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))   // "110/56;110/60" = nhiều size cùng định mức
            {
                if (!seen.Add((mat, part.ToUpperInvariant(), sz)))
                { errors.Add($"Dòng {r}: trùng NPL {mat}{(part.Length > 0 ? " / vị trí " + part : "")} / size {sz} với dòng trước. NPL dùng ở nhiều vị trí thì ghi cột part (vị trí) khác nhau."); continue; }
                lines.Add(new BomLineInput(mat, sz, usage, waste, part, qty, dim, dimUnit.Length > 0 ? dimUnit : null)); rows.Add(r);
            }
        }
        if (lines.Count == 0 && errors.Count == 0) errors.Add("File không có dòng định mức nào.");
        return (lines, rows, errors);
    }

    static bool TryNum(IXLCell cell, out decimal v)
    {
        v = 0;
        if (cell.IsEmpty()) return false;
        if (cell.DataType == XLDataType.Number) { v = (decimal)cell.GetDouble(); return true; }
        return Num.TryQty(cell.GetString(), out v);   // nhận cả 2x28
    }

    /// <summary>Nhập toàn bộ hoặc không gì cả: lỗi cú pháp và lỗi nghiệp vụ đều được gom rồi báo kèm số dòng Excel.</summary>
    public static long Import(BomRepository repo, long bomId, Stream input, DateTime createdAt)
    {
        var (lines, rows, errors) = Read(input);
        if (errors.Count > 0) throw new BusinessException(string.Join("\n", errors));
        return repo.AddVersion(bomId, createdAt, lines, rows);
    }
}
