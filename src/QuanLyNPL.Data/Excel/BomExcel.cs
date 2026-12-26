using ClosedXML.Excel;

namespace QuanLyNPL.Data;

/// <summary>
/// Mẫu và đọc file Excel BOM (bảng dòng) của MỘT BOM. Định dạng mới: Mã NPL | Size code | Số lượng | Kích thước | Đơn vị kích thước |
/// Vị trí sử dụng | Hao hụt % (xem BomFlat). Vẫn đọc được định dạng cũ (material_code, size_code, usage, waste_percent, part, qty, dim, dim_unit).
/// </summary>
public static class BomExcel
{
    public static readonly string[] Headers = { "material_code", "size_code", "usage", "waste_percent" };
    /// <summary>Cột 5 (tùy chọn): hạng mục – cùng NPL nhiều hạng mục thì cộng dồn, mỗi hạng mục khai theo cách riêng.</summary>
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
        var ver = Db.Scalar(c, "SELECT id FROM bom_version WHERE bom_id=$b ORDER BY version_no DESC LIMIT 1", null, ("$b", bomId));
        var rows = ver is null ? new List<BomFlatRow>() : BomFlat.FromVersion(c, Convert.ToInt64(ver));
        var mats = new Queries(c).Materials(info.CustomerId).Where(m => m.CustomerId == info.CustomerId && m.Active).Select(m => (m.Code, m.Name, m.Unit)).ToList();
        WriteTemplate(output, cust, prod, info.PerSet ? "(theo bộ)" : info.VariantCode, info.Name, repo.Sizes(bomId), rows, mats);
    }

    public static void WriteTemplate(Stream output, string customer, string product, string variant, string bomName, IEnumerable<string> sizes,
        IEnumerable<BomFlatRow>? rows = null, IEnumerable<(string code, string name, string unit)>? materials = null)
    {
        var sizeList = sizes.ToList();
        var matrix = sizeList.Any(z => z.Contains('/'));   // lưới Vóc × Chiều cao; lưới size chữ thì hướng dẫn không nhắc V: / C: (UX-09)
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("BOM");
        // Mã NPL | Tên NPL | ĐVT tồn | Size code | Số lượng | Kích thước | Đơn vị kích thước | Vị trí sử dụng | Hao hụt %
        ws.Cell(1, 1).SetValue(BomFlat.Headers[0]).Style.Font.Bold = true;
        NplColumns.Head(ws, 1);
        for (var i = 1; i < BomFlat.Headers.Length; i++) ws.Cell(1, i + 3).SetValue(BomFlat.Headers[i]).Style.Font.Bold = true;
        var info = (materials ?? Enumerable.Empty<(string code, string name, string unit)>()).GroupBy(m => m.code).ToDictionary(g => g.Key, g => g.First());
        var r = 2;
        foreach (var x in rows ?? Enumerable.Empty<BomFlatRow>())
        {
            ws.Cell(r, 1).SetValue(x.Material);
            NplColumns.Values(ws, r, 1, info.TryGetValue(x.Material, out var mi) ? mi.name : "", info.TryGetValue(x.Material, out var mu) ? mu.unit : "");
            ws.Cell(r, 4).SetValue(x.Sizes); ws.Cell(r, 5).SetValue(x.Qty);
            if (x.Dim is decimal d) { ws.Cell(r, 6).SetValue(d); ws.Cell(r, 7).SetValue(x.DimUnit); }
            ws.Cell(r, 8).SetValue(x.Part); if (x.Waste != 0) ws.Cell(r, 9).SetValue(x.Waste);
            r++;
        }
        ws.Columns().AdjustToContents(); ws.Column(2).Width = Math.Min(Math.Max(ws.Column(2).Width, 18), 40); ws.Column(4).Width = Math.Min(Math.Max(ws.Column(4).Width, 14), 60);
        if (materials is not null) NplColumns.Formulas(ws, 1, r, "DANH SÁCH NPL");   // sau khi giãn cột (giãn cột trên ô công thức rất chậm)
        var g = wb.AddWorksheet("HƯỚNG DẪN");
        var guide = new[] {
            $"Khách hàng: {customer}", $"Mã hàng: {product}", $"Chủng loại: {variant}", $"BOM: {bomName}", "",
            "MỖI DÒNG MỘT ĐỊNH MỨC: Mã NPL | Tên NPL | ĐVT tồn | Size code | Số lượng | Kích thước | Đơn vị kích thước | Vị trí sử dụng | Hao hụt % (tùy chọn).",
            "Tên NPL và ĐVT tồn chỉ để đối chiếu: gõ Mã NPL là tự hiện (lấy từ sheet DANH SÁCH NPL); khi nhập lại phần mềm lấy theo Mã NPL.",
            matrix ? "Size code: một size (vd. 52/182), nhiều size cùng số liệu cách nhau bằng ; (vd. 50/182;52/182), * = mọi size, V:52 = mọi chiều cao của vóc 52, C:182 = mọi vóc của chiều cao 182."
                   : $"Size code: chọn ở danh sách của ô (bấm mũi tên) – một size (vd. {sizeList.FirstOrDefault() ?? "M"}), nhiều size cùng số liệu cách nhau bằng ; (vd. {string.Join(";", sizeList.Take(3))}), * = mọi size.",
            "Có Kích thước: định mức = Số lượng × Kích thước quy về ĐVT tồn (vd. 2 × 29 cm = 0,58 m). NPL tồn theo cái: định mức = Số lượng, kích thước để mô tả (vd. khóa 1 cái × 61 cm).",
            "Không có Kích thước: Số lượng chính là định mức theo ĐVT tồn (vd. ke viền 12,97 m; mắt mèo 2 cái). Để trống Đơn vị kích thước.",
            "Đơn vị kích thước: cm, mm, m, inch, yard.",
            "Vị trí sử dụng: một NPL dùng ở nhiều vị trí trên chủng loại thì mỗi vị trí một dòng, tên vị trí khác nhau; nhu cầu NPL = tổng các vị trí.",
            "Một size chỉ lấy MỘT dòng trong cùng NPL + vị trí; ưu tiên: size cụ thể → V:vóc → C:chiều cao → *. Size không có dòng nào = không dùng ở size đó.",
            "Bảng định mức dạng ma trận (cột là size) phải chuyển sang dạng dòng như trên trước khi nhập.",
            "Có lỗi ở bất kỳ dòng nào thì không ghi dòng nào; phần mềm báo số dòng. Mỗi lần nhập tạo phiên bản BOM mới, phiên bản cũ vẫn giữ." };
        for (var i = 0; i < guide.Length; i++) g.Cell(i + 1, 1).SetValue(guide[i]);
        g.Column(1).Width = 150;
        var s = wb.AddWorksheet("DANH SÁCH SIZE");
        s.Cell(1, 1).SetValue("Size code").Style.Font.Bold = true;
        var k = 2; foreach (var z in sizeList) s.Cell(k++, 1).SetValue(z);
        s.Cell(k++, 1).SetValue(QuanLyNPL.Core.BomScope.Base);   // * = mọi size (cuối danh sách chọn)
        // UX-09 (mục 77): ô có danh sách chọn như file mẫu đơn hàng (mục 75) – vẫn gõ được giá trị khác (nhiều size "S;M", mã chưa có tiền tố khách)
        void Pick(int col, string list)
        {
            var dv = ws.Range(2, col, 500, col).CreateDataValidation();
            dv.List(list, true); dv.ErrorStyle = XLErrorStyle.Information; dv.ShowErrorMessage = false;
        }
        wb.DefinedNames.Add("BOM_SIZE", s.Range(2, 1, k - 1, 1));
        Pick(4, "=BOM_SIZE");
        Pick(7, "\"cm,mm,m,inch,yard\"");
        if (materials is not null)
        {
            var m = wb.AddWorksheet("DANH SÁCH NPL");
            m.Cell(1, 1).SetValue("Mã NPL"); m.Cell(1, 2).SetValue("Tên"); m.Cell(1, 3).SetValue("ĐVT tồn"); m.Row(1).Style.Font.Bold = true;
            k = 2; foreach (var x in materials) { m.Cell(k, 1).SetValue(x.code); m.Cell(k, 2).SetValue(x.name); m.Cell(k, 3).SetValue(x.unit); k++; }
            m.Columns().AdjustToContents();
            if (k > 2) { wb.DefinedNames.Add("BOM_NPL", m.Range(2, 1, k - 1, 1)); Pick(1, "=BOM_NPL"); }
        }
        wb.SaveAs(output);
    }

    /// <summary>Đọc sheet BOM: định dạng mới (Mã NPL | Size code | Số lượng | Kích thước | Đơn vị kích thước | Vị trí sử dụng | Hao hụt %)
    /// hoặc định dạng cũ (material_code, size_code, usage, waste_percent…) – nhận theo tiêu đề cột 1.</summary>
    public static (List<BomLineInput> lines, List<int> rows, List<string> errors) Read(Stream input)
    {
        using var wb = ExcelFile.Load(input);
        if (!wb.TryGetWorksheet("BOM", out var ws)) return (new(), new(), new() { "Thiếu sheet 'BOM'." });
        if (string.Equals(ws.Cell(1, 1).GetString().Trim(), Headers[0], StringComparison.OrdinalIgnoreCase)) return ReadLegacy(ws);
        return ReadFlat(ws);
    }

    static (List<BomLineInput> lines, List<int> rows, List<string> errors) ReadFlat(IXLWorksheet ws)
    {
        var errors = new List<string>(); var flat = new List<(int, BomFlatRow)>();
        var o = NplColumns.Offset(ws, 1);   // file mẫu mới: B, C = Tên NPL, ĐVT tồn (chỉ đối chiếu)
        int Col(int c) => c == 1 ? 1 : c + o;
        for (var i = 0; i < 6; i++)
        {
            var h = ws.Cell(1, Col(i + 1)).GetString().Trim();
            if (!h.StartsWith(BomFlat.Headers[i], StringComparison.OrdinalIgnoreCase)) errors.Add($"Cột {i + 1} phải là '{BomFlat.Headers[i]}' (đang là '{h}'). Hãy dùng file mẫu mới.");
        }
        if (errors.Count > 0) return (new(), new(), errors);
        var last = ws.LastRowUsed()?.RowNumber() ?? 1;
        for (var r = 2; r <= last; r++)
        {
            if (Enumerable.Range(1, 7).All(c => ws.Cell(r, Col(c)).IsEmpty())) continue;   // cột Tên / ĐVT có công thức: không tính
            string S(int col) => ws.Cell(r, Col(col)).GetString().Trim();
            if (!TryNum(ws.Cell(r, Col(3)), out var qty)) { errors.Add($"Dòng {r}: số lượng không phải số."); continue; }
            decimal? dim = null;
            if (!ws.Cell(r, Col(4)).IsEmpty()) { if (TryNum(ws.Cell(r, Col(4)), out var d)) dim = d; else { errors.Add($"Dòng {r}: kích thước không phải số."); continue; } }
            var waste = 0m;
            if (!ws.Cell(r, Col(7)).IsEmpty() && !TryNum(ws.Cell(r, Col(7)), out waste)) { errors.Add($"Dòng {r}: hao hụt không phải số."); continue; }
            flat.Add((r, new BomFlatRow(S(1), S(2), qty, dim, S(5).Length > 0 ? S(5) : null, S(6), waste)));
        }
        var (lines, rows, errs) = BomFlat.ToLines(flat);
        errors.AddRange(errs);
        return (lines, rows, errors);
    }

    static (List<BomLineInput> lines, List<int> rows, List<string> errors) ReadLegacy(IXLWorksheet ws)
    {
        var errors = new List<string>(); var lines = new List<BomLineInput>(); var rows = new List<int>();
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
