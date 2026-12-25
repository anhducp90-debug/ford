using System.Globalization;
using ClosedXML.Excel;
using Microsoft.Data.Sqlite;
using QuanLyNPL.Core;

namespace QuanLyNPL.Data;

/// <summary>Một đơn đọc từ file Excel (chưa ghi).</summary>
public sealed record OrderDraft(string Sheet, int Row, string No, long ProductId, string ProductCode, string CustomerCode, DateTime OrderDate, DateTime? DueDate, List<OrderLine> Lines)
{
    public decimal TotalSets => Lines.Sum(l => l.Sets);
    public bool CustomPieces => Lines.Any(l => l.Pieces is not null);
}

public sealed record OrderImport(List<OrderDraft> Orders, List<string> Errors)
{
    public bool Ok => Errors.Count == 0 && Orders.Count > 0;
}

/// <summary>
/// Nhập đơn hàng loạt từ Excel: mỗi sheet một mã hàng (ô B1 = mã hàng).
/// File mẫu (mục 75) dạng dọc: "Số đơn | Ngày đặt | Ngày giao | Size | Số bộ | &lt;chủng loại&gt; (chiếc)…" – mỗi size của đơn một dòng,
/// chỉ ghi size có trong đơn; cột chủng loại để trống = số bộ × SL/bộ, ghi số khi chủng loại đặt riêng số chiếc.
/// Vẫn đọc file kiểu cũ (size dàn ngang "Số đơn | Ngày đặt | Ngày giao | Chủng loại | &lt;các size&gt;").
/// Kiểm tra toàn bộ file trước khi ghi; có lỗi thì không tạo đơn nào.
/// </summary>
public static class OrderExcel
{
    const string HNo = "Số đơn", HDate = "Ngày đặt", HDue = "Ngày giao", HVar = "Chủng loại", HSize = "Size", HSets = "Số bộ", Guide = "Hướng dẫn";
    static string VarHead(string code) => code + " (chiếc)";

    static string SheetName(string code, HashSet<string> used)
    {
        var n = new string(code.Select(ch => "[]:*?/\\".Contains(ch) ? '_' : ch).ToArray());
        if (n.Length > 31) n = n[..31];
        var b = n; var i = 2; while (!used.Add(n)) n = (b.Length > 28 ? b[..28] : b) + "_" + i++;
        return n;
    }

    /// <summary>File mẫu dạng dọc: mỗi mã hàng một sheet; ô Size chọn từ danh sách size của lưới (sheet Hướng dẫn); cột số chiếc riêng theo chủng loại.</summary>
    public static void WriteTemplate(SqliteConnection c, Stream output, IEnumerable<long> productIds)
    {
        var q = new Queries(c); var cat = new CatalogRepository(c);
        using var wb = new XLWorkbook();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Guide };
        var guide = new List<string>
        {
            "NHẬP ĐƠN HÀNG LOẠT – mỗi sheet một mã hàng (ô B1 là mã hàng, không sửa).",
            "Mỗi SIZE của đơn một dòng: Số đơn (bắt buộc, ghi lại ở mọi dòng của đơn) | Ngày đặt (dd/MM/yyyy, trống = hôm nay) | Ngày giao (không bắt buộc) | Size | Số bộ.",
            "Chỉ ghi size có trong đơn – size không đặt thì không cần dòng. Ô Size chọn từ danh sách size của lưới (bấm mũi tên ở ô).",
            "Cột <chủng loại> (chiếc): để trống = số bộ × SL/bộ. Chỉ ghi khi chủng loại đó đặt số chiếc khác (vd. áo nhiều hơn quần).",
            "Ngày đặt / Ngày giao ghi ở một dòng bất kỳ của đơn là đủ. Số đơn không trùng đơn đã có và không trùng giữa các sheet.",
            "Có lỗi ở bất kỳ dòng nào thì không tạo đơn nào; phần mềm báo sheet, dòng, cột.",
            "Ví dụ: DH-0501 | 20/12/2026 | 15/01/2027 | S | 100   và   DH-0501 | | | M | 80 | 90 (áo)  → đơn DH-0501: S 100 bộ, M 80 bộ, áo size M 90 chiếc.",
            "",
        };
        var g = wb.AddWorksheet(Guide);
        var listCol = 3;   // danh sách size từng mã hàng: cột C, D… của sheet Hướng dẫn (ô Size tham chiếu tới)
        var sheets = new List<IXLWorksheet>();
        foreach (var pid in productIds.Distinct())
        {
            var p = q.Products().FirstOrDefault(x => x.Id == pid) ?? throw new BusinessException("Mã hàng không tồn tại.");
            var sizes = cat.ProductSizeItems(pid).Select(i => i.Code).ToList();
            var vars = q.Variants(pid);
            var ws = wb.AddWorksheet(SheetName(p.Code, used)); sheets.Add(ws);
            ws.Cell(1, 1).Value = "Mã hàng"; ws.Cell(1, 2).Value = p.Code; ws.Cell(1, 3).Value = "Khách hàng"; ws.Cell(1, 4).Value = p.CustomerCode;
            ws.Cell(1, 5).Value = p.Name; ws.Range(1, 1, 1, 5).Style.Font.Bold = true; ws.Cell(1, 2).Style.Fill.BackgroundColor = XLColor.LightGray;
            ws.Cell(2, 1).Value = "Mỗi size một dòng, chỉ size có trong đơn. Cột chủng loại để trống = số bộ × SL/bộ. Xem sheet Hướng dẫn.";
            ws.Cell(2, 1).Style.Font.Italic = true;
            var heads = new[] { HNo, HDate, HDue, HSize, HSets }.Concat(vars.Select(v => VarHead(v.Code))).ToList();
            for (var i = 0; i < heads.Count; i++) { ws.Cell(3, i + 1).Value = heads[i]; ws.Cell(3, i + 1).Style.Font.Bold = true; ws.Cell(3, i + 1).Style.Fill.BackgroundColor = XLColor.FromHtml("#DDEBF7"); }
            ws.Range(4, 2, 500, 3).Style.NumberFormat.Format = "dd/MM/yyyy";
            ws.Range(4, 4, 500, 4).Style.NumberFormat.Format = "@";   // size dạng chữ (vd. 110/56 không thành ngày)
            g.Cell(1, listCol).Value = p.Code; g.Cell(1, listCol).Style.Font.Bold = true;
            for (var k = 0; k < sizes.Count; k++) g.Cell(k + 2, listCol).SetValue(sizes[k]);
            if (sizes.Count > 0)
            {
                // danh sách qua tên vùng (SIZE_1, SIZE_2…): Excel mọi bản / LibreOffice đọc được (tham chiếu thẳng sang sheet khác thì bản cũ không hiện)
                var name = $"SIZE_{listCol - 2}";
                wb.DefinedNames.Add(name, g.Range(2, listCol, sizes.Count + 1, listCol));
                var dv = ws.Range(4, 4, 500, 4).CreateDataValidation();
                dv.List("=" + name, true);
                dv.ErrorTitle = "Size không có trong lưới"; dv.ErrorMessage = $"Chọn size trong danh sách size của mã hàng {p.Code}.";
            }
            listCol++;
            ws.SheetView.FreezeRows(3);
            ws.Columns(1, heads.Count).AdjustToContents(3, 3);   // theo dòng tiêu đề – câu chú thích ở A2 tràn sang phải, không làm cột A rộng ra
            foreach (var col in ws.Columns(1, heads.Count)) col.Width = Math.Max(12, col.Width + 2);
            guide.Add($"Mã hàng {p.Code} ({p.CustomerCode}) – sheet \"{ws.Name}\": size {string.Join(", ", sizes)}; chủng loại: " + string.Join(", ", vars.Select(v => $"{v.Code} ({v.Name}, {AuditLog.N(v.QtyPerSet)}/bộ)")));
        }
        for (var i = 0; i < guide.Count; i++) g.Cell(i + 1, 1).Value = guide[i];
        g.Column(1).Width = 140; g.Cell(1, 1).Style.Font.Bold = true;
        g.Position = sheets.Count + 1;   // sheet Hướng dẫn đứng sau các sheet mã hàng
        wb.SaveAs(output);
    }

    static string Norm(string? s) => CustomerTotalsCompare.Norm(s);

    static bool Date(IXLCell cell, out DateTime? v)
    {
        v = null;
        if (cell.IsEmpty()) return true;
        if (cell.DataType == XLDataType.DateTime) { v = cell.GetDateTime().Date; return true; }
        if (cell.DataType == XLDataType.Number) { try { v = DateTime.FromOADate(cell.GetDouble()).Date; return true; } catch (ArgumentException) { return false; } }
        var t = cell.GetString().Trim();
        if (DateTime.TryParseExact(t, new[] { "dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "dd.MM.yyyy", "yyyy-MM-dd" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) { v = d; return true; }
        return false;
    }

    static bool Qty(IXLCell cell, out decimal v)
    {
        v = 0;
        if (cell.IsEmpty()) return true;
        if (cell.DataType == XLDataType.Number) v = (decimal)cell.GetDouble();
        else if (!Num.TryDec(cell.GetString(), out v)) return false;
        return v >= 0 && v == Math.Floor(v);
    }

    /// <summary>Đọc và kiểm tra cả file (không ghi). Lỗi gom đủ, báo theo sheet / dòng / cột.</summary>
    public static OrderImport Read(SqliteConnection c, Stream input)
    {
        var q = new Queries(c); var cat = new CatalogRepository(c);
        var errs = new List<string>(); var drafts = new List<OrderDraft>();
        var existing = q.Orders().Select(o => o.No).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var products = q.Products();
        using var wb = ExcelFile.Load(input);
        foreach (var ws in wb.Worksheets.Where(w => !string.Equals(w.Name, Guide, StringComparison.OrdinalIgnoreCase)))
        {
            var used = ws.RangeUsed();
            if (used is null) continue;
            var lastRow = used.LastRow().RowNumber(); var lastCol = used.LastColumn().ColumnNumber();
            string P(string m) => $"Sheet \"{ws.Name}\": {m}";
            // Mã hàng: ô B1 (A1 = "Mã hàng"), không có thì theo tên sheet
            var code = Norm(ws.Cell(1, 1).GetString()) == Norm("Mã hàng") ? ws.Cell(1, 2).GetString().Trim() : ws.Name.Trim();
            var prod = products.FirstOrDefault(p => string.Equals(p.Code, code, StringComparison.OrdinalIgnoreCase));
            var headRow = Enumerable.Range(1, Math.Min(10, lastRow)).FirstOrDefault(r => Norm(ws.Cell(r, 1).GetString()) == Norm(HNo));
            if (headRow == 0) { if (prod is not null) errs.Add(P($"không thấy dòng tiêu đề (cột A = \"{HNo}\").")); continue; }
            if (prod is null) { errs.Add(P($"mã hàng \"{code}\" không có trong danh mục (ô B1).")); continue; }
            if (!prod.Active) { errs.Add(P($"mã hàng {prod.Code} đã ngừng sử dụng.")); continue; }
            var grid = cat.ProductSizeItems(prod.Id).Select(i => i.Code).ToList();
            var vars = q.Variants(prod.Id);
            if (Enumerable.Range(1, lastCol).Any(col => Norm(ws.Cell(headRow, col).GetString()) == Norm(HSize)))
            {   // file mẫu dạng dọc (mục 75)
                ReadVertical(ws, headRow, lastRow, lastCol, prod, grid, vars, existing, seen, drafts, errs);
                continue;
            }
            int cNo = 0, cDate = 0, cDue = 0, cVar = 0; var sizeCols = new List<(int col, string size)>();
            for (var col = 1; col <= lastCol; col++)
            {
                var h = ws.Cell(headRow, col).GetString().Trim();
                if (h.Length == 0) continue;
                var n = Norm(h);
                if (n == Norm(HNo)) cNo = col; else if (n == Norm(HDate)) cDate = col; else if (n == Norm(HDue)) cDue = col; else if (n == Norm(HVar)) cVar = col;
                else if (grid.FirstOrDefault(z => string.Equals(z, h, StringComparison.OrdinalIgnoreCase)) is string z) sizeCols.Add((col, z));
                else errs.Add(P($"cột {ws.Cell(headRow, col).Address.ColumnLetter} \"{h}\": size không có trong lưới size của mã hàng {prod.Code} (thêm size ở Thiết lập › Lưới size)."));
            }
            if (sizeCols.Count == 0) { errs.Add(P("không có cột size nào.")); continue; }
            if (sizeCols.GroupBy(x => x.size).FirstOrDefault(gr => gr.Count() > 1) is { } dupCol) errs.Add(P($"size {dupCol.Key} có ở hai cột."));
            var groups = new Dictionary<string, (int row, DateTime? date, DateTime? due, decimal[]? sets, Dictionary<string, decimal[]> pieces)>(StringComparer.OrdinalIgnoreCase);
            var order = new List<string>();
            for (var r = headRow + 1; r <= lastRow; r++)
            {
                var no = ws.Cell(r, cNo).GetString().Trim();
                var vals = new decimal[sizeCols.Count]; var bad = false; var any = false;
                for (var k = 0; k < sizeCols.Count; k++)
                {
                    var cell = ws.Cell(r, sizeCols[k].col);
                    if (!Qty(cell, out vals[k])) { errs.Add(P($"dòng {r}, size {sizeCols[k].size}: \"{cell.GetString()}\" không phải số nguyên ≥ 0.")); bad = true; }
                    any |= !cell.IsEmpty();
                }
                var vcode = cVar == 0 ? "" : ws.Cell(r, cVar).GetString().Trim();
                if (no.Length == 0) { if (any || vcode.Length > 0) errs.Add(P($"dòng {r}: thiếu Số đơn.")); continue; }
                if (bad) continue;
                DateTime? date = null, due = null;
                if (cDate > 0 && !Date(ws.Cell(r, cDate), out date)) errs.Add(P($"dòng {r}: Ngày đặt \"{ws.Cell(r, cDate).GetString()}\" không hợp lệ (dd/MM/yyyy)."));
                if (cDue > 0 && !Date(ws.Cell(r, cDue), out due)) errs.Add(P($"dòng {r}: Ngày giao \"{ws.Cell(r, cDue).GetString()}\" không hợp lệ (dd/MM/yyyy)."));
                if (!groups.TryGetValue(no, out var gr)) { gr = (r, null, null, null, new(StringComparer.OrdinalIgnoreCase)); order.Add(no); }
                gr.date ??= date; gr.due ??= due;
                if (vcode.Length == 0)
                {
                    if (gr.sets is not null) errs.Add(P($"dòng {r}: đơn {no} có hai dòng số bộ."));
                    gr.sets = vals;
                }
                else
                {
                    var v = vars.FirstOrDefault(x => string.Equals(x.Code, vcode, StringComparison.OrdinalIgnoreCase));
                    if (v is null) errs.Add(P($"dòng {r}: chủng loại \"{vcode}\" không thuộc mã hàng {prod.Code}."));
                    else if (gr.pieces.ContainsKey(v.Code)) errs.Add(P($"dòng {r}: đơn {no} có hai dòng chủng loại {v.Code}."));
                    else gr.pieces[v.Code] = vals;
                }
                groups[no] = gr;
            }
            foreach (var no in order)
            {
                var gr = groups[no];
                if (existing.Contains(no)) { errs.Add(P($"dòng {gr.row}: số đơn {no} đã có trong phần mềm.")); continue; }
                if (seen.TryGetValue(no, out var other)) { errs.Add(P($"dòng {gr.row}: số đơn {no} trùng với sheet \"{other}\".")); continue; }
                seen[no] = ws.Name;
                var lines = new List<OrderLine>();
                for (var k = 0; k < sizeCols.Count; k++)
                {
                    var sets = gr.sets?[k] ?? 0;
                    var pieces = gr.pieces.Where(kv => kv.Value[k] != sets * (vars.First(v => v.Code == kv.Key).QtyPerSet)).ToDictionary(kv => kv.Key, kv => kv.Value[k]);
                    if (sets == 0 && pieces.Values.All(x => x == 0)) continue;
                    lines.Add(new OrderLine(sizeCols[k].size, sets, pieces.Count == 0 ? null : pieces));
                }
                if (lines.Count == 0) { errs.Add(P($"dòng {gr.row}: đơn {no} chưa có số lượng.")); continue; }
                lines = lines.OrderBy(l => grid.IndexOf(l.DefaultSize)).ToList();
                drafts.Add(new OrderDraft(ws.Name, gr.row, no, prod.Id, prod.Code, prod.CustomerCode, gr.date ?? DateTime.Today, gr.due, lines));
            }
        }
        if (drafts.Count == 0 && errs.Count == 0) errs.Add("File không có đơn hàng nào (xem sheet Hướng dẫn của file mẫu).");
        return new(drafts, errs);
    }

    /// <summary>Sheet dạng dọc: mỗi dòng một (số đơn, size); cột "&lt;chủng loại&gt; (chiếc)" để trống = số bộ × SL/bộ.</summary>
    static void ReadVertical(IXLWorksheet ws, int headRow, int lastRow, int lastCol, ProductRow prod, List<string> grid, List<VariantRow> vars,
        HashSet<string> existing, Dictionary<string, string> seen, List<OrderDraft> drafts, List<string> errs)
    {
        string P(string m) => $"Sheet \"{ws.Name}\": {m}";
        int cNo = 0, cDate = 0, cDue = 0, cSize = 0, cSets = 0; var varCols = new List<(int col, VariantRow v)>();
        for (var col = 1; col <= lastCol; col++)
        {
            var h = ws.Cell(headRow, col).GetString().Trim();
            if (h.Length == 0) continue;
            var n = Norm(h);
            if (n == Norm(HNo)) cNo = col; else if (n == Norm(HDate)) cDate = col; else if (n == Norm(HDue)) cDue = col;
            else if (n == Norm(HSize)) cSize = col; else if (n == Norm(HSets)) cSets = col;
            else if (vars.FirstOrDefault(v => n == Norm(VarHead(v.Code)) || n == Norm(v.Code)) is { } v) varCols.Add((col, v));
            else errs.Add(P($"cột {ws.Cell(headRow, col).Address.ColumnLetter} \"{h}\": không phải cột của file mẫu (chủng loại của mã hàng {prod.Code}: {string.Join(", ", vars.Select(x => VarHead(x.Code)))})."));
        }
        if (cSets == 0 && varCols.Count == 0) { errs.Add(P($"không có cột \"{HSets}\".")); return; }
        var orders = new Dictionary<string, (int row, DateTime? date, DateTime? due, List<OrderLine> lines)>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();
        for (var r = headRow + 1; r <= lastRow; r++)
        {
            var no = ws.Cell(r, cNo).GetString().Trim();
            var size = ws.Cell(r, cSize).GetString().Trim();
            var any = size.Length > 0 || (cSets > 0 && !ws.Cell(r, cSets).IsEmpty()) || varCols.Any(x => !ws.Cell(r, x.col).IsEmpty());
            if (no.Length == 0) { if (any) errs.Add(P($"dòng {r}: thiếu Số đơn.")); continue; }
            var bad = false;
            decimal sets = 0;
            if (cSets > 0 && !Qty(ws.Cell(r, cSets), out sets)) { errs.Add(P($"dòng {r}, Số bộ: \"{ws.Cell(r, cSets).GetString()}\" không phải số nguyên ≥ 0.")); bad = true; }
            var pieces = new Dictionary<string, decimal>();
            foreach (var (col, v) in varCols)
            {
                var cell = ws.Cell(r, col);
                if (cell.IsEmpty()) continue;
                if (!Qty(cell, out var pc)) { errs.Add(P($"dòng {r}, {VarHead(v.Code)}: \"{cell.GetString()}\" không phải số nguyên ≥ 0.")); bad = true; continue; }
                if (pc != sets * v.QtyPerSet) pieces[v.Code] = pc;   // bằng số bộ × SL/bộ: không lưu riêng
            }
            DateTime? date = null, due = null;
            if (cDate > 0 && !Date(ws.Cell(r, cDate), out date)) { errs.Add(P($"dòng {r}: Ngày đặt \"{ws.Cell(r, cDate).GetString()}\" không hợp lệ (dd/MM/yyyy).")); bad = true; }
            if (cDue > 0 && !Date(ws.Cell(r, cDue), out due)) { errs.Add(P($"dòng {r}: Ngày giao \"{ws.Cell(r, cDue).GetString()}\" không hợp lệ (dd/MM/yyyy).")); bad = true; }
            if (!orders.TryGetValue(no, out var o)) { o = (r, null, null, new()); order.Add(no); }
            o.date ??= date; o.due ??= due;
            orders[no] = o;
            if (size.Length == 0) { if (sets > 0 || pieces.Count > 0) errs.Add(P($"dòng {r}: thiếu Size.")); continue; }
            var z = grid.FirstOrDefault(x => string.Equals(x, size, StringComparison.OrdinalIgnoreCase));
            if (z is null) { errs.Add(P($"dòng {r}: size \"{size}\" không có trong lưới size của mã hàng {prod.Code} ({string.Join(", ", grid)}).")); continue; }
            if (o.lines.Any(l => l.DefaultSize == z)) { errs.Add(P($"dòng {r}: đơn {no} có hai dòng size {z}.")); continue; }
            if (bad || (sets == 0 && pieces.Values.All(x => x == 0))) continue;
            o.lines.Add(new OrderLine(z, sets, pieces.Count == 0 ? null : pieces));
        }
        foreach (var no in order)
        {
            var o = orders[no];
            if (existing.Contains(no)) { errs.Add(P($"dòng {o.row}: số đơn {no} đã có trong phần mềm.")); continue; }
            if (seen.TryGetValue(no, out var other)) { errs.Add(P($"dòng {o.row}: số đơn {no} trùng với sheet \"{other}\".")); continue; }
            seen[no] = ws.Name;
            if (o.lines.Count == 0) { errs.Add(P($"dòng {o.row}: đơn {no} chưa có số lượng.")); continue; }
            drafts.Add(new OrderDraft(ws.Name, o.row, no, prod.Id, prod.Code, prod.CustomerCode, o.date ?? DateTime.Today, o.due, o.lines.OrderBy(l => grid.IndexOf(l.DefaultSize)).ToList()));
        }
    }

    /// <summary>Tạo mọi đơn trong một giao dịch (lỗi ở đơn nào thì không tạo đơn nào). Trả về id các đơn.</summary>
    public static List<long> Create(SqliteConnection c, OrderService orders, OrderImport imp)
    {
        if (imp.Errors.Count > 0) throw new BusinessException(string.Join("\n", imp.Errors));
        if (imp.Orders.Count == 0) throw new BusinessException("Không có đơn hàng nào để tạo.");
        using var tx = Db.Begin(c, deferred: false);
        var ids = new List<long>();
        foreach (var d in imp.Orders)
            try { ids.Add(orders.CreateOrder(d.ProductId, d.No, d.OrderDate, d.Lines, d.DueDate)); }
            catch (BusinessException ex) { throw new BusinessException($"Sheet \"{d.Sheet}\", đơn {d.No}: {ex.Message}"); }
        AuditLog.Write(c, "order", "Nhập đơn từ Excel", null, null, $"{ids.Count} đơn: " + string.Join(", ", imp.Orders.Select(o => o.No)), null, null, tx);
        tx.Commit();
        return ids;
    }
}
