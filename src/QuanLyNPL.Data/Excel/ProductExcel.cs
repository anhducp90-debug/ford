using ClosedXML.Excel;
using QuanLyNPL.Core;

namespace QuanLyNPL.Data;

/// <summary>
/// Khai báo trọn một mã hàng từ MỘT file Excel (thường lấy từ phòng kỹ thuật):
/// sheet "Chủng loại" (Mã | Tên | Nhóm | SL trong 1 bộ) và sheet "BOM" (Loại BOM | Áp dụng (mã chủng loại hoặc BỘ) | Mã NPL | Phạm vi size | Định mức | Hao hụt %).
/// Kiểm tra toàn bộ trước khi ghi; lỗi báo theo sheet + số dòng.
/// </summary>
public static class ProductExcel
{
    public sealed record VariantRow(int Row, string Code, string Name, string Group, decimal QtyPerSet);
    public sealed record BomRowX(int Row, BomType Type, string Target, string Material, string Scope, decimal Usage, decimal Waste, string Part = "",
        decimal? Qty = null, decimal? Dim = null, string? DimUnit = null);
    public sealed record Result(bool ProductCreated, int VariantsAdded, int BomVersions, List<string> Notes);
    public const string SetTarget = "BỘ";

    public static void WriteTemplate(Stream output, IEnumerable<SizeItem> sizes, IEnumerable<MaterialRow> materials)
    {
        using var wb = new XLWorkbook();
        var v = wb.AddWorksheet("Chủng loại");
        string[] vh = { "Mã chủng loại", "Tên", "Nhóm (Áo/Quần/Khác)", "SL trong 1 bộ" };
        for (var i = 0; i < vh.Length; i++) v.Cell(1, i + 1).Value = vh[i];
        v.Row(1).Style.Font.Bold = true;
        v.Cell(2, 1).Value = "AO"; v.Cell(2, 2).Value = "Áo (ví dụ – sửa / xóa)"; v.Cell(2, 3).Value = "Áo"; v.Cell(2, 4).Value = 1;
        var b = wb.AddWorksheet("BOM");
        // Loại BOM | Áp dụng | Mã NPL | Tên NPL | ĐVT tồn | Size code | Số lượng | Kích thước | Đơn vị kích thước | Vị trí sử dụng | Hao hụt %
        var bh = new[] { "Loại BOM (Tổ cắt/Sản xuất/Đóng gói)", "Áp dụng (mã chủng loại hoặc BỘ)", BomFlat.Headers[0], NplColumns.Name, NplColumns.Unit }.Concat(BomFlat.Headers.Skip(1)).ToArray();
        for (var i = 0; i < bh.Length; i++) b.Cell(1, i + 1).Value = bh[i];
        b.Row(1).Style.Font.Bold = true;

        var g = wb.AddWorksheet("Hướng dẫn");
        var guide = new[]
        {
            "Sheet Chủng loại: mỗi dòng một chủng loại của mã hàng.",
            "Tên NPL và ĐVT tồn (sau Mã NPL) chỉ để đối chiếu: gõ Mã NPL là tự hiện từ sheet NPL; khi nhập phần mềm lấy theo Mã NPL.",
            "Sheet BOM: mỗi dòng một định mức: Loại BOM | Áp dụng | Mã NPL | Tên NPL | ĐVT tồn | Size code | Số lượng | Kích thước | Đơn vị kích thước | Vị trí sử dụng | Hao hụt % (tùy chọn).",
            "Áp dụng = mã chủng loại (BOM theo chủng loại) hoặc BỘ (BOM theo bộ). Đóng gói luôn theo BỘ.",
            "Size code: một size (52/182), nhiều size cùng số liệu cách nhau bằng ; (50/182;52/182), * = mọi size, V:52 = theo vóc, C:182 = theo chiều cao. Ưu tiên: size → vóc → chiều cao → *.",
            "Có Kích thước: định mức = Số lượng × Kích thước quy về ĐVT tồn. Không có Kích thước: Số lượng là định mức theo ĐVT tồn (vd. ke viền 12,97 m; mắt mèo 2 cái).",
            "Bảng định mức dạng ma trận (cột là size) phải chuyển sang dạng dòng trước khi nhập. Size không có dòng nào = không dùng ở size đó.",
            "Một loại BOM chỉ khai theo BỘ hoặc theo chủng loại, không trộn.",
            "Vị trí sử dụng: một NPL dùng ở nhiều vị trí trên một chủng loại (vd. khóa cuộn #5: túi sườn, túi tay, nách thông gió) → mỗi vị trí một dòng; nhu cầu NPL = tổng các vị trí.",
            "Ví dụ: Sản xuất | AO | KHOA-CUON-5 | * | 2 | 29 | cm | Túi sườn   và   Sản xuất | AO | KHOA-CUON-5 | * | 2 | 21 | cm | Túi tay   và   Sản xuất | AO | KE-VIEN | 52/182 | 13,34 | | | Ke đường may lót.",
            "Có lỗi ở dòng nào thì phần mềm báo sheet + số dòng và không ghi gì.",
        };
        for (var i = 0; i < guide.Length; i++) g.Cell(i + 1, 1).Value = guide[i];
        g.Column(1).Width = 120;
        var s = wb.AddWorksheet("Size"); s.Cell(1, 1).Value = "Size của mã hàng"; var r = 2; foreach (var z in sizes) s.Cell(r++, 1).Value = z.Code;
        var m = wb.AddWorksheet("NPL"); m.Cell(1, 1).Value = "Mã NPL"; m.Cell(1, 2).Value = "Tên"; m.Cell(1, 3).Value = "ĐVT";
        r = 2; foreach (var x in materials) { m.Cell(r, 1).Value = x.Code; m.Cell(r, 2).Value = x.Name; m.Cell(r, 3).Value = x.Unit; r++; }
        foreach (var ws in wb.Worksheets) ws.Columns().AdjustToContents();
        b.Column(4).Width = 24; b.Column(5).Width = 9;
        NplColumns.Formulas(b, 3, 2, "NPL");   // gõ Mã NPL là hiện tên, ĐVT (sau khi giãn cột: giãn cột trên ô công thức rất chậm)
        wb.SaveAs(output);
    }

    static BomType? ParseType(string t) => t.Trim().ToLowerInvariant() switch
    {
        "tổ cắt" or "to cat" or "cắt" or "to_cat" => BomType.ToCat, "sản xuất" or "san xuat" or "san_xuat" or "may" => BomType.SanXuat,
        "đóng gói" or "dong goi" or "dong_goi" => BomType.DongGoi, _ => null
    };

    static bool Dec(IXLCell cell, out decimal v)
    {
        if (cell.IsEmpty()) { v = 0; return true; }
        if (cell.DataType == XLDataType.Number) { v = (decimal)cell.GetDouble(); return true; }
        return Num.TryQty(cell.GetString(), out v);   // nhận cả 2x28
    }

    public static (List<VariantRow> variants, List<BomRowX> bom) Read(Stream input)
    {
        var (v, b, errs) = ReadAll(input);
        if (errs.Count > 0) throw new BusinessException(string.Join("\n", errs));
        return (v, b);
    }

    /// <summary>Đọc file, gom mọi lỗi định dạng (không dừng ở lỗi đầu) để báo một lần cùng lỗi dữ liệu.</summary>
    static (List<VariantRow> variants, List<BomRowX> bom, List<string> errors) ReadAll(Stream input)
    {
        using var wb = ExcelFile.Load(input);
        IXLWorksheet Sheet(string name) => wb.Worksheets.FirstOrDefault(w => string.Equals(w.Name, name, StringComparison.OrdinalIgnoreCase))
            ?? throw new BusinessException($"File thiếu sheet \"{name}\".");
        var errs = new List<string>(); var vars = new List<VariantRow>(); var bom = new List<BomRowX>();
        foreach (var row in Sheet("Chủng loại").RowsUsed().Skip(1))
        {
            var code = row.Cell(1).GetString().Trim(); var n = row.RowNumber();
            if (code.Length == 0) continue;
            if (!Dec(row.Cell(4), out var q) || q <= 0) { errs.Add($"Chủng loại dòng {n}: SL trong 1 bộ phải là số > 0."); continue; }
            var grp = row.Cell(3).GetString().Trim();
            vars.Add(new(n, code, row.Cell(2).GetString().Trim() is { Length: > 0 } nm ? nm : code, grp.Length == 0 ? "Khác" : grp, q));
        }
        var bomSheet = Sheet("BOM");
        var o = NplColumns.Offset(bomSheet, 3);   // file mẫu mới: D, E = Tên NPL, ĐVT tồn (chỉ đối chiếu)
        IXLCell Cl(IXLRow rw, int k) => rw.Cell(k > 3 ? k + o : k);
        var legacy = bomSheet.Cell(1, 5 + o).GetString().Trim().StartsWith("Định mức", StringComparison.OrdinalIgnoreCase);   // định dạng cũ: …| Phạm vi | Định mức | Hao hụt | Vị trí | SL | KT | ĐV
        foreach (var row in bomSheet.RowsUsed().Skip(1))
        {
            var n = row.RowNumber();
            var mat = Cl(row, 3).GetString().Trim();
            if (mat.Length == 0 && Cl(row, 1).GetString().Trim().Length == 0) continue;
            var type = ParseType(Cl(row, 1).GetString());
            if (type is null) { errs.Add($"BOM dòng {n}: loại BOM \"{Cl(row, 1).GetString()}\" không hợp lệ (Tổ cắt / Sản xuất / Đóng gói)."); continue; }
            var target = Cl(row, 2).GetString().Trim();
            if (string.Equals(target, "bo", StringComparison.OrdinalIgnoreCase) || string.Equals(target, SetTarget, StringComparison.OrdinalIgnoreCase)) target = SetTarget;
            if (target.Length == 0) { errs.Add($"BOM dòng {n}: thiếu cột Áp dụng (mã chủng loại hoặc BỘ)."); continue; }
            if (mat.Length == 0) { errs.Add($"BOM dòng {n}: thiếu mã NPL."); continue; }
            var scope = Cl(row, 4).GetString().Trim(); if (scope.Length == 0) scope = BomScope.Base;
            if (!legacy)
            {   // Loại | Áp dụng | Mã NPL | Size code | Số lượng | Kích thước | Đơn vị kích thước | Vị trí sử dụng | Hao hụt %
                if (Cl(row, 5).IsEmpty() || !Dec(Cl(row, 5), out var q5) || q5 <= 0) { errs.Add($"BOM dòng {n}: số lượng không hợp lệ (phải > 0)."); continue; }
                decimal? d6 = null;
                if (!Cl(row, 6).IsEmpty()) { if (Dec(Cl(row, 6), out var dd)) d6 = dd; else { errs.Add($"BOM dòng {n}: kích thước không hợp lệ."); continue; } }
                var u7 = Cl(row, 7).GetString().Trim();
                if (d6 is not null && u7.Length == 0) { errs.Add($"BOM dòng {n}: có kích thước thì phải có đơn vị kích thước."); continue; }
                if (!Dec(Cl(row, 9), out var w9)) { errs.Add($"BOM dòng {n}: hao hụt không hợp lệ."); continue; }
                foreach (var sc in scope.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                    bom.Add(new(n, type.Value, target, mat, sc, d6 is null ? q5 : 0, w9, Cl(row, 8).GetString().Trim(), q5, d6, u7.Length > 0 ? u7 : null));
                continue;
            }
            decimal? qty = null, dim = null; var dimUnit = Cl(row, 10).GetString().Trim();
            if (!Cl(row, 8).IsEmpty()) { if (Dec(Cl(row, 8), out var qv)) qty = qv; else { errs.Add($"BOM dòng {n}: số lượng không hợp lệ."); continue; } }
            if (!Cl(row, 9).IsEmpty()) { if (Dec(Cl(row, 9), out var dv)) dim = dv; else { errs.Add($"BOM dòng {n}: kích thước không hợp lệ."); continue; } }
            var u = 0m;
            if (qty is null && dim is null && (!Dec(Cl(row, 5), out u) || Cl(row, 5).IsEmpty())) { errs.Add($"BOM dòng {n}: định mức không hợp lệ (hoặc nhập Số lượng / Kích thước)."); continue; }
            if (!Dec(Cl(row, 6), out var w)) { errs.Add($"BOM dòng {n}: hao hụt không hợp lệ."); continue; }
            foreach (var sc in scope.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))   // "110/56;110/60" = nhiều size cùng định mức
                bom.Add(new(n, type.Value, target, mat, sc, u, w, Cl(row, 7).GetString().Trim(), qty, dim, dimUnit.Length > 0 ? dimUnit : null));
        }
        return (vars, bom, errs);
    }

    /// <summary>Tạo (hoặc bổ sung) mã hàng, chủng loại và BOM. Kiểm tra toàn bộ trước khi ghi.</summary>
    public static Result Import(Microsoft.Data.Sqlite.SqliteConnection c, long customerId, string productCode, string productName, long gridId, Stream input, DateTime createdAt)
    {
        var (vars, bom, errs) = ReadAll(input);
        var cat = new CatalogRepository(c); var repo = new BomRepository(c); var q = new Queries(c);
        bom = bom.Select(r => r with { Material = cat.ResolveCode(customerId, r.Material) }).ToList();   // mã chưa có tiền tố khách hàng
        var notes = new List<string>();
        var prod = q.Products().FirstOrDefault(p => string.Equals(p.Code, productCode.Trim(), StringComparison.OrdinalIgnoreCase));
        if (prod is not null && prod.CustomerId != customerId) throw new BusinessException($"Mã hàng {prod.Code} đã có và thuộc khách hàng khác.");
        var items = prod is null ? cat.GridItems(gridId) : cat.ProductSizeItems(prod.Id);
        var existingVars = prod is null ? new List<VariantRow>() : q.Variants(prod.Id).Select(v => new VariantRow(0, v.Code, v.Name, v.Group, v.QtyPerSet)).ToList();
        foreach (var g in vars.GroupBy(v => v.Code, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1)) errs.Add($"Chủng loại {g.Key} lặp ở các dòng {string.Join(", ", g.Select(x => x.Row))}.");
        var newVars = vars.Where(v => existingVars.All(e => !string.Equals(e.Code, v.Code, StringComparison.OrdinalIgnoreCase))).ToList();
        notes.AddRange(vars.Except(newVars).Select(v => $"Chủng loại {v.Code} đã có – giữ nguyên."));
        var allVars = existingVars.Select(v => v.Code).Concat(newVars.Select(v => v.Code)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var mats = q.Materials(customerId).Where(m => m.CustomerId == customerId && m.Active).Select(m => m.Code).ToHashSet();
        bool ValidScope(string s) => s == BomScope.Base || items.Any(i => i.Code == s)
            || (BomScope.IsVoc(s) && items.Any(i => i.Voc == s[2..])) || (BomScope.IsCao(s) && items.Any(i => i.Cao == s[2..]));
        foreach (var r in bom)
        {
            var at = $"BOM dòng {r.Row}";
            if (r.Target != SetTarget && !allVars.Contains(r.Target)) errs.Add($"{at}: chủng loại {r.Target} không có (khai ở sheet Chủng loại).");
            if (r.Type == BomType.DongGoi && r.Target != SetTarget) errs.Add($"{at}: BOM Đóng gói phải áp dụng cho BỘ.");
            if (!mats.Contains(r.Material)) errs.Add($"{at}: mã NPL {r.Material} không có hoặc không thuộc khách hàng này.");
            if (!ValidScope(r.Scope)) errs.Add($"{at}: phạm vi size \"{r.Scope}\" không thuộc lưới size của mã hàng.");
            if (r.Usage < 0 || r.Waste < 0) errs.Add($"{at}: định mức / hao hụt không được âm.");
        }
        foreach (var g in bom.GroupBy(r => (r.Type, r.Target.ToUpperInvariant(), r.Material, r.Scope, Part: r.Part.ToUpperInvariant())).Where(g => g.Count() > 1))
            errs.Add($"BOM: trùng {BomTypes.Label(g.Key.Type)} / {g.Key.Item2} / {g.Key.Material}{(g.Key.Part.Length > 0 ? " / vị trí " + g.First().Part : "")} / {g.Key.Scope} ở các dòng {string.Join(", ", g.Select(x => x.Row))}. " +
                     "NPL dùng ở nhiều vị trí thì ghi cột Vị trí sử dụng khác nhau (các vị trí được cộng dồn).");
        foreach (var g in bom.GroupBy(r => r.Type).Where(g => g.Any(r => r.Target == SetTarget) && g.Any(r => r.Target != SetTarget)))
            errs.Add($"BOM {BomTypes.Label(g.Key)}: không trộn dòng theo BỘ và theo chủng loại trong cùng một loại BOM.");
        if (prod is not null)
            foreach (var g in bom.GroupBy(r => r.Type))
            {
                var perSet = g.First().Target == SetTarget;
                var conflict = q.Boms(prod.Id).Any(b => b.Type == BomTypes.Code(g.Key) && b.PerSet != perSet);
                if (conflict) errs.Add($"BOM {BomTypes.Label(g.Key)}: mã hàng đã khai {(perSet ? "theo chủng loại" : "theo bộ")}, file lại khai {(perSet ? "theo bộ" : "theo chủng loại")}.");
            }
        if (prod is null && vars.Count == 0) errs.Add("Mã hàng mới phải có ít nhất một chủng loại.");
        if (errs.Count > 0) throw new BusinessException(string.Join("\n", errs));

        var created = prod is null;
        using var tx = Db.Begin(c);   // mã hàng + chủng loại + mọi BOM: một giao dịch – BOM sau bị từ chối thì không để mã hàng ghi dở
        var pid = prod?.Id ?? cat.AddProduct(customerId, productCode.Trim(), productName.Trim().Length > 0 ? productName.Trim() : productCode.Trim(), gridId);
        foreach (var v in newVars) cat.AddVariant(pid, v.Code, v.Name, v.Group, v.QtyPerSet);
        var varIds = q.Variants(pid).ToDictionary(v => v.Code, v => v.Id, StringComparer.OrdinalIgnoreCase);
        var versions = 0;
        foreach (var g in bom.GroupBy(r => (r.Type, Target: r.Target.ToUpperInvariant())))
        {
            var bomId = g.Key.Target == SetTarget
                ? repo.FindSet(pid, g.Key.Type) ?? repo.CreateSetBom(pid, g.Key.Type)
                : repo.Find(varIds[g.Key.Target], g.Key.Type) ?? repo.CreateBom(varIds[g.Key.Target], g.Key.Type);
            repo.AddVersion(bomId, createdAt, g.Select(r => new BomLineInput(r.Material, r.Scope, r.Usage, r.Waste, r.Part, r.Qty, r.Dim, r.DimUnit)).ToList(), g.Select(r => r.Row).ToList());
            versions++;
        }
        tx.Commit();
        return new(created, newVars.Count, versions, notes);
    }
}
