using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using QuanLyNPL.Core;

namespace QuanLyNPL.Data;

/// <summary>
/// Nhập BOM từ bảng định mức Excel với BỐ CỤC BẤT KỲ bằng cách ghép cột:
/// mỗi cột được gán một vai trò (Mã / Tên NPL, Vị trí, ĐVT, Hao hụt, Định mức một cột, Chiều cao / Vóc / Size của dòng,
/// Cột vóc / Cột chiều cao / Cột size). Phần mềm tự đoán theo tiêu đề và lưới size; người dùng sửa, phần mềm nhớ theo khách hàng.
/// Hỗ trợ: bảng ngang (cột là vóc / chiều cao / mã size, tiêu đề size 1 hoặc 2 dòng), bảng dọc (mỗi dòng một NPL + size + định mức),
/// lưới size chữ; ô gộp; dòng nhóm; khoảng "164-170"; danh sách "S;M"; phạm vi "V:110", "C:56", "*"; giá trị "2x28".
/// Ô trống = không dùng ở size đó. Tự rút gọn mỗi (NPL, vị trí) thành Chung / Theo vóc / Theo chiều cao / Theo size.
/// </summary>
public static class TechSheet
{
    public enum Role { Skip, Code, Name, Position, Unit, Waste, Qty, RowHeight, RowVoc, RowSize, ColVoc, ColHeight, ColSize }

    public static readonly (Role Role, string Label)[] Roles =
    {
        (Role.Skip, "Bỏ qua"), (Role.Code, "Mã NPL"), (Role.Name, "Tên NPL"), (Role.Position, "Vị trí / hạng mục"), (Role.Unit, "ĐVT"),
        (Role.Waste, "Hao hụt %"), (Role.Qty, "Định mức (một cột cho mọi size của dòng)"), (Role.RowHeight, "Chiều cao của dòng"),
        (Role.RowVoc, "Vóc của dòng"), (Role.RowSize, "Size / phạm vi size của dòng"),
        (Role.ColVoc, "Cột vóc (tiêu đề = vóc)"), (Role.ColHeight, "Cột chiều cao (tiêu đề = chiều cao)"), (Role.ColSize, "Cột size (tiêu đề = mã size)"),
    };
    public static bool IsSizeCol(Role r) => r is Role.ColVoc or Role.ColHeight or Role.ColSize;

    public sealed record CellValue(int Row, string Address, string Name, string Position, string Unit, string Size, decimal Value, decimal Waste = 0m);
    public sealed record SheetName(string Name, string Key, string Unit);
    public sealed record Parsed(List<CellValue> Cells, List<SheetName> Names, List<string> Notes);
    /// <summary>Ghép tên NPL trên bảng với danh mục. Pattern chứa {L}: mã theo chiều dài.</summary>
    public sealed record Mapping(string? Code, decimal? Factor, string? Pattern);
    public sealed record Plan(List<BomLineInput> Lines, List<string> Notes, List<string> Errors, List<(string Code, string Name)> MissingLengthCodes);
    /// <summary>Bố cục: trang, dòng tiêu đề, dòng tiêu đề size thứ 2 (0 = không có), vai trò từng cột.</summary>
    public sealed record Layout(int Sheet, int HeaderRow, int Header2Row, Dictionary<int, Role> Roles);
    public sealed record Column(int Col, string Header, Role Guess, string Samples);
    public sealed record Analysis(List<string> Sheets, Layout Layout, List<Column> Columns);

    // ---------- Chuẩn hóa ----------
    public static string Key(string s)
    {
        var d = (s ?? "").Replace('đ', 'd').Replace('Đ', 'D').Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var ch in d) if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch);
        return string.Join(' ', sb.ToString().ToUpperInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>Đơn vị chuẩn: cm, mm, m, pc (cái/шт), hoặc chính chuỗi đã chuẩn hóa.</summary>
    public static string Unit(string u)
    {
        var t = (u ?? "").Trim().ToLowerInvariant().Replace(" ", "").Replace('×', 'x').Replace('х', 'x').Replace('*', 'x');
        if (t.Contains("см") || t.Contains("cm")) return "cm";          // cả "шт*см" (số lượng × cm) = cm
        if (t.Contains("mm") || t.Contains("мм")) return "mm";
        return t switch
        {
            "м" or "m" or "mét" or "met" or "mét." => "m",
            "шт" or "cái" or "cai" or "chiếc" or "chiec" or "pcs" or "pc" or "bộ" or "con" => "pc",
            _ => t
        };
    }

    /// <summary>Hệ số từ ĐVT trên bảng sang ĐVT tồn; null nếu không tự suy ra được.</summary>
    public static decimal? AutoFactor(string sheetUnit, string stockUnit)
    {
        var a = Unit(sheetUnit); var b = Unit(stockUnit);
        if (a.Length == 0 || a == b) return 1m;
        return (a, b) switch { ("cm", "m") => 0.01m, ("mm", "m") => 0.001m, ("m", "cm") => 100m, ("cm", "mm") => 10m, ("mm", "cm") => 0.1m, _ => null };
    }

    /// <summary>Đọc số hoặc biểu thức tích "2x28", "2*37,0", "6×11". Trống → null.</summary>
    public static bool TryQty(string? text, out decimal v)
    {
        v = 0;
        var t = (text ?? "").Trim().Replace('×', 'x').Replace('х', 'x').Replace('X', 'x').Replace('*', 'x').Replace(" ", "");
        if (t.Length == 0) return false;
        var prod = 1m;
        foreach (var part in t.Split('x'))
        {
            var p = part;
            if (p.Contains(',') && p.Contains('.')) p = p.Replace(".", "").Replace(',', '.'); else p = p.Replace(',', '.');
            if (!decimal.TryParse(p, NumberStyles.Number, CultureInfo.InvariantCulture, out var x)) return false;
            prod *= x;
        }
        v = prod; return true;
    }

    static string Text(IXLCell c)
    {
        var cell = c.IsMerged() ? c.MergedRange().FirstCell() : c;
        return cell.DataType == XLDataType.Number ? cell.GetDouble().ToString(CultureInfo.InvariantCulture) : cell.GetString().Trim();
    }

    static decimal Num(string s) => decimal.TryParse(s.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : decimal.MinValue;

    /// <summary>Mẫu bảng định mức kỹ thuật theo lưới size của mã hàng (cột vóc, dòng ví dụ).</summary>
    public static void WriteTemplate(Stream output, IReadOnlyList<SizeItem> grid)
    {
        var vocs = grid.Where(i => i.IsMatrix).Select(i => i.Voc!).Distinct().OrderBy(Num).ToList();
        if (vocs.Count == 0) vocs = grid.Select(i => i.Code).ToList();   // lưới size chữ: mỗi size một cột
        var hs = grid.Where(i => i.IsMatrix).Select(i => i.Cao!).Distinct().OrderBy(Num).ToList();
        using var wb = new XLWorkbook(); var ws = wb.AddWorksheet("Bảng NPL");
        string[] hdr = { "STT", "TÊN NPL", "VỊ TRÍ SD", "ĐVT", "Chiều cao" };
        for (var i = 0; i < hdr.Length; i++) ws.Cell(1, i + 1).Value = hdr[i];
        for (var i = 0; i < vocs.Count; i++) ws.Cell(1, 6 + i).Value = vocs[i];
        ws.Row(1).Style.Font.Bold = true;
        void Row(int r, string name, string pos, string unit, string h, Func<int, string> val)
        {
            ws.Cell(r, 2).Value = name; ws.Cell(r, 3).Value = pos; ws.Cell(r, 4).Value = unit; ws.Cell(r, 5).Value = h;
            for (var i = 0; i < vocs.Count; i++) ws.Cell(r, 6 + i).Value = val(i);
        }
        if (hs.Count > 0) Row(2, "KHÓA 2 CHIỀU #5 (ví dụ)", "NẸP", "cm", hs[0], i => "61");
        if (hs.Count > 1) Row(3, "", "", "", hs.Count > 2 ? $"{hs[1]}-{hs[^1]}" : hs[1], i => "64");
        Row(4, "KHÓA CUỘN #5 (ví dụ)", "TÚI SƯỜN", "cm", "", i => "2x29");
        Row(5, "MẮT MÈO (ví dụ)", "GẤU ÁO", "cái", "", i => i < 2 ? "" : "2");
        var g = wb.AddWorksheet("Hướng dẫn");
        var guide = new[]
        {
            "Giữ nguyên bố cục bảng định mức kỹ thuật: Tên NPL | Vị trí SD | ĐVT | Chiều cao (Рост) | các cột vóc. Có thể nhập thẳng bảng đang dùng (ô gộp, dòng tiêu đề nhóm đều được).",
            "Chiều cao: để trống = mọi chiều cao; 158; hoặc khoảng 164-170.",
            "Giá trị: số (61), hoặc số lượng × chiều dài (2x28, 3*7,0). Ô trống = không dùng ở size đó.",
            "ĐVT trên bảng (cm, шт*см…) khác ĐVT tồn kho thì phần mềm hỏi hệ số một lần (cm → m tự = 0,01) và nhớ cho các lần sau.",
            "NPL tồn theo chiều dài (khóa 2 chiều): chọn \"Mã theo chiều dài\" và mẫu mã, vd. K2C5-{L} → ô 61 = 1 cái mã K2C5-61.",
            "Tên trên bảng được ghép với mã NPL; ghép một lần, phần mềm nhớ cho khách hàng đó.",
        };
        for (var i = 0; i < guide.Length; i++) g.Cell(i + 1, 1).Value = guide[i];
        g.Column(1).Width = 140;
        ws.Columns().AdjustToContents();
        wb.SaveAs(output);
    }

    // ---------- Phân tích bố cục ----------
    sealed class Axes
    {
        public readonly IReadOnlyList<SizeItem> Grid; public readonly bool Matrix;
        public readonly List<string> Vocs, Heights; public readonly HashSet<string> Codes;
        public Axes(IReadOnlyList<SizeItem> grid)
        {
            Grid = grid; Matrix = grid.Count > 0 && grid.All(i => i.IsMatrix);
            Vocs = Matrix ? grid.Select(i => i.Voc!).Distinct().ToList() : new();
            Heights = Matrix ? grid.Select(i => i.Cao!).Distinct().ToList() : new();
            Codes = grid.Select(i => i.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
    }

    static string Clean(string h) => h.Replace("*", "").Trim();

    static Role GuessKeyword(string raw)
    {
        var k = Key(raw);
        if (k.Length == 0) return Role.Skip;
        bool Has(params string[] w) => w.Any(x => k == x || k.StartsWith(x + " ") || k.EndsWith(" " + x) || k.Contains(" " + x + " ") || (x.Length > 3 && k.Contains(x)));
        if (raw.StartsWith("Рост", StringComparison.OrdinalIgnoreCase) || Has("CHIEU CAO", "HEIGHT")) return Role.RowHeight;
        if (raw.StartsWith("Ед", StringComparison.OrdinalIgnoreCase) || Has("DVT", "DON VI", "UNIT", "UOM")) return Role.Unit;
        if (Has("HAO HUT", "WASTE", "HH %", "% HH", "WASTE_PERCENT")) return Role.Waste;
        if (Has("MA NPL", "MA VT", "MA VAT TU", "MATERIAL_CODE", "MATERIAL CODE", "ITEM CODE", "MA NGUYEN PHU LIEU", "CODE")) return Role.Code;
        if (Has("VI TRI", "BO PHAN", "POSITION", "HANG MUC", "PART", "CHI TIET")) return Role.Position;
        if (Has("TEN NPL", "TEN VAT TU", "NGUYEN PHU LIEU", "DESCRIPTION", "MATERIAL", "TEN", "NAME", "NPL")) return Role.Name;
        if (Has("DINH MUC", "USAGE", "CONSUMPTION", "SO LUONG", "QTY", "DM")) return Role.Qty;
        if (Has("SIZE_CODE", "SIZE", "CO")) return Role.RowSize;
        if (Has("VOC")) return Role.RowVoc;
        return Role.Skip;
    }

    static (Role role, string value) Classify(IXLWorksheet ws, int hr, int h2, int c, Axes ax)
    {
        var top = Clean(Text(ws.Cell(hr, c)));
        if (h2 > 0)
        {
            var bot = Clean(Text(ws.Cell(h2, c)));
            if (ax.Matrix && bot.Length > 0)
            {
                var it = ax.Grid.FirstOrDefault(i => i.Voc == top && i.Cao == bot) ?? ax.Grid.FirstOrDefault(i => i.Cao == top && i.Voc == bot);
                if (it is not null) return (Role.ColSize, it.Code);
            }
            if (ax.Codes.Contains(bot)) return (Role.ColSize, bot);
        }
        if (ax.Codes.Contains(top)) return (Role.ColSize, ax.Grid.First(i => string.Equals(i.Code, top, StringComparison.OrdinalIgnoreCase)).Code);
        if (ax.Vocs.Contains(top)) return (Role.ColVoc, top);
        if (ax.Heights.Contains(top)) return (Role.ColHeight, top);
        return (GuessKeyword(Text(ws.Cell(hr, c))), "");
    }

    static int LastCol(IXLWorksheet ws) => ws.LastColumnUsed()?.ColumnNumber() ?? 0;

    static int Detect2(IXLWorksheet ws, int hr, Axes ax)
    {
        if (!ax.Matrix) return 0;
        var n = 0;
        for (var c = 1; c <= LastCol(ws); c++)
        {
            var top = Clean(Text(ws.Cell(hr, c))); var bot = Clean(Text(ws.Cell(hr + 1, c)));
            if (ax.Grid.Any(i => (i.Voc == top && i.Cao == bot) || (i.Cao == top && i.Voc == bot))) n++;
        }
        return n >= 2 ? hr + 1 : 0;
    }

    /// <summary>Tìm trang + dòng tiêu đề, đoán vai trò cột. remembered: vai trò người dùng đã chọn trước đây theo tiêu đề cột.</summary>
    public static Analysis Analyze(byte[] data, IReadOnlyList<SizeItem> grid, int? sheet = null, int? headerRow = null, int? header2Row = null,
        IReadOnlyDictionary<string, Role>? remembered = null)
    {
        var ax = new Axes(grid);
        using var wb = new XLWorkbook(new MemoryStream(data));
        var sheets = wb.Worksheets.Select(w => w.Name).ToList();
        (int s, int r, int score) best = (sheet ?? 1, headerRow ?? 1, -1);
        for (var si = 1; si <= sheets.Count; si++)
        {
            if (sheet is int fs && fs != si) continue;
            var ws = wb.Worksheet(si);
            var last = Math.Min(ws.LastRowUsed()?.RowNumber() ?? 0, 40);
            for (var r = 1; r <= last; r++)
            {
                if (headerRow is int fr && fr != r) continue;
                var h2 = Detect2(ws, r, ax);
                var roles = Enumerable.Range(1, LastCol(ws)).Select(c =>
                {
                    var role = Classify(ws, r, h2, c, ax).role;
                    return !IsSizeCol(role) && remembered is not null && remembered.TryGetValue(Key(Text(ws.Cell(r, c))), out var rr) ? rr : role;
                }).ToList();
                if (!roles.Contains(Role.Name) && !roles.Contains(Role.Code)) { if (headerRow is null) continue; }
                var score = roles.Count(x => x is not Role.Skip && !IsSizeCol(x)) * 2 + Math.Min(roles.Count(IsSizeCol), 3) + (roles.Contains(Role.Qty) ? 2 : 0);
                if (score > best.score) best = (si, r, score);
            }
        }
        if (best.score < 0) throw new BusinessException("Không tìm thấy dòng tiêu đề: cần một cột tên hoặc mã NPL (vd. \"Tên NPL\", \"Mã NPL\"). Chọn trang / dòng tiêu đề bằng tay nếu tiêu đề đặt tên khác.");
        var wsb = wb.Worksheet(best.s);
        var hr2 = header2Row ?? Detect2(wsb, best.r, ax);
        var cols = new List<Column>(); var map = new Dictionary<int, Role>();
        var firstData = Math.Max(best.r, hr2) + 1;
        for (var c = 1; c <= LastCol(wsb); c++)
        {
            var head = Text(wsb.Cell(best.r, c)); if (hr2 > 0 && Text(wsb.Cell(hr2, c)) is { Length: > 0 } b2) head = head.Length > 0 ? head + " / " + b2 : b2;
            var (role, _) = Classify(wsb, best.r, hr2, c, ax);
            if (!IsSizeCol(role) && remembered is not null && remembered.TryGetValue(Key(head), out var rr)) role = rr;
            var samples = new List<string>();
            for (var r = firstData; r <= (wsb.LastRowUsed()?.RowNumber() ?? 0) && samples.Count < 3; r++) if (Text(wsb.Cell(r, c)) is { Length: > 0 } t) samples.Add(t);
            if (head.Length == 0 && samples.Count == 0) continue;
            cols.Add(new(c, head, role, string.Join(" · ", samples)));
            map[c] = role;
        }
        return new(sheets, new(best.s, best.r, hr2, map), cols);
    }

    // ---------- Đọc theo bố cục ----------
    static List<string>? AxisSpec(string text, List<string> values, string what, List<string> errors, int row)
    {
        var t = text.Trim();
        if (t.Length == 0 || t == "*") return null;   // mọi giá trị
        var res = new List<string>();
        foreach (var part in t.Split(new[] { ';', ',' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var exact = values.FirstOrDefault(v => string.Equals(v, part, StringComparison.OrdinalIgnoreCase));
            if (exact is not null) { res.Add(exact); continue; }
            var rg = part.Replace('–', '-').Split('-', StringSplitOptions.TrimEntries);
            if (rg.Length == 2 && Num(rg[0]) != decimal.MinValue && Num(rg[1]) != decimal.MinValue)
            {
                var hit = values.Where(v => Num(v) >= Num(rg[0]) && Num(v) <= Num(rg[1])).ToList();
                if (hit.Count > 0) { res.AddRange(hit); continue; }
            }
            errors.Add($"Dòng {row}: {what} \"{part}\" không có trong lưới size."); return new();
        }
        return res;
    }

    static List<SizeItem>? SizeSpec(string text, Axes ax, List<string> errors, int row)
    {
        var t = text.Trim();
        if (t.Length == 0 || t == BomScope.Base) return null;
        var res = new List<SizeItem>();
        foreach (var part in t.Split(new[] { ';', ',' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == BomScope.Base) return null;
            if (BomScope.IsVoc(part) && ax.Matrix) { res.AddRange(ax.Grid.Where(i => i.Voc == part[2..])); continue; }
            if (BomScope.IsCao(part) && ax.Matrix) { res.AddRange(ax.Grid.Where(i => i.Cao == part[2..])); continue; }
            var it = ax.Grid.FirstOrDefault(i => string.Equals(i.Code, part, StringComparison.OrdinalIgnoreCase));
            if (it is not null) { res.Add(it); continue; }
            var rg = part.Split('-', StringSplitOptions.TrimEntries);
            if (rg.Length == 2)
            {
                var a = ax.Grid.ToList().FindIndex(i => string.Equals(i.Code, rg[0], StringComparison.OrdinalIgnoreCase));
                var b = ax.Grid.ToList().FindIndex(i => string.Equals(i.Code, rg[1], StringComparison.OrdinalIgnoreCase));
                if (a >= 0 && b >= a) { res.AddRange(ax.Grid.Skip(a).Take(b - a + 1)); continue; }
            }
            errors.Add($"Dòng {row}: size \"{part}\" không có trong lưới size (dùng mã size, S-L, V:110, C:56 hoặc *)."); return new();
        }
        return res;
    }

    /// <summary>Đọc với bố cục tự đoán (tiện dùng khi bảng có tiêu đề rõ ràng).</summary>
    public static Parsed Read(Stream input, IReadOnlyList<SizeItem> grid)
    {
        using var ms = new MemoryStream(); input.CopyTo(ms); var data = ms.ToArray();
        return Read(data, grid, Analyze(data, grid).Layout);
    }

    public static Parsed Read(byte[] data, IReadOnlyList<SizeItem> grid, Layout L)
    {
        var ax = new Axes(grid);
        if (grid.Count == 0) throw new BusinessException("Mã hàng chưa có lưới size.");
        using var wb = new XLWorkbook(new MemoryStream(data));
        var ws = wb.Worksheet(L.Sheet);
        int Col(Role r) => L.Roles.FirstOrDefault(kv => kv.Value == r).Key;
        int cCode = Col(Role.Code), cName = Col(Role.Name), cPos = Col(Role.Position), cUnit = Col(Role.Unit), cWaste = Col(Role.Waste),
            cH = Col(Role.RowHeight), cV = Col(Role.RowVoc), cS = Col(Role.RowSize);
        if (cCode == 0 && cName == 0) throw new BusinessException("Chưa chọn cột Mã NPL hoặc Tên NPL.");
        var errors = new List<string>();
        if (!ax.Matrix && L.Roles.Values.Any(r => r is Role.ColVoc or Role.ColHeight or Role.RowVoc or Role.RowHeight))
            errors.Add("Lưới size của mã hàng không phải Vóc × Chiều cao: không dùng được vai trò vóc / chiều cao.");
        // Cột giá trị và ràng buộc size của từng cột
        var valueCols = new Dictionary<int, (Func<SizeItem, bool> fits, string label)>();
        foreach (var (c, r) in L.Roles.OrderBy(kv => kv.Key))
        {
            var top = Clean(Text(ws.Cell(L.HeaderRow, c))); var bot = L.Header2Row > 0 ? Clean(Text(ws.Cell(L.Header2Row, c))) : "";
            switch (r)
            {
                case Role.Qty: valueCols[c] = (_ => true, top); break;
                case Role.ColVoc:
                    if (!ax.Vocs.Contains(top)) errors.Add($"Cột {ws.Cell(L.HeaderRow, c).Address.ColumnLetter}: tiêu đề \"{top}\" không phải vóc của lưới size.");
                    else valueCols[c] = (i => i.Voc == top, top); break;
                case Role.ColHeight:
                    var h = bot.Length > 0 && ax.Heights.Contains(bot) ? bot : top;
                    if (!ax.Heights.Contains(h)) errors.Add($"Cột {ws.Cell(L.HeaderRow, c).Address.ColumnLetter}: tiêu đề \"{h}\" không phải chiều cao của lưới size.");
                    else valueCols[c] = (i => i.Cao == h, h); break;
                case Role.ColSize:
                    var (cr, code) = Classify(ws, L.HeaderRow, L.Header2Row, c, ax);
                    if (cr != Role.ColSize) errors.Add($"Cột {ws.Cell(L.HeaderRow, c).Address.ColumnLetter}: tiêu đề \"{top}{(bot.Length > 0 ? " / " + bot : "")}\" không phải mã size của lưới.");
                    else valueCols[c] = (i => i.Code == code, code); break;
            }
        }
        if (valueCols.Count == 0) errors.Add("Chưa có cột giá trị: chọn một cột \"Định mức\" hoặc các cột vóc / chiều cao / size.");
        if (errors.Count > 0) throw new BusinessException(string.Join("\n", errors));

        var notes = new List<string>(); var cells = new List<CellValue>(); var names = new List<SheetName>();
        string pId = "", pName = "", pPos = "", pUnit = "", pWaste = ""; var outside = 0;
        var lastRow = ws.LastRowUsed()?.RowNumber() ?? 0;
        var seen = new Dictionary<(string, string, string), (decimal v, string addr)>();
        for (var r = Math.Max(L.HeaderRow, L.Header2Row) + 1; r <= lastRow; r++)
        {
            var raw = valueCols.Keys.ToDictionary(c => c, c =>
            {
                var cell = ws.Cell(r, c);
                return cell.IsMerged() && !cell.MergedRange().FirstCell().Address.Equals(cell.Address) ? "" : Text(cell);
            });
            var filled = raw.Where(kv => kv.Value.Length > 0).ToList();
            if (filled.Count == 0) continue;
            if (filled.All(kv => Clean(kv.Value) == Clean(Text(ws.Cell(L.HeaderRow, kv.Key))) || (L.Header2Row > 0 && Clean(kv.Value) == Clean(Text(ws.Cell(L.Header2Row, kv.Key)))))) continue;   // dòng lặp tiêu đề
            var code = cCode > 0 ? Text(ws.Cell(r, cCode)) : ""; var name = cName > 0 ? Text(ws.Cell(r, cName)) : "";
            var id = code.Length > 0 ? code : name;
            if (id.Length == 0) { id = pId; name = pName; }
            if (id.Length == 0) { errors.Add($"Dòng {r}: chưa có mã / tên NPL."); continue; }
            var same = Key(id) == Key(pId);
            var pos = cPos > 0 ? Text(ws.Cell(r, cPos)) : ""; if (pos.Length == 0 && same) pos = pPos;
            var unit = cUnit > 0 ? Text(ws.Cell(r, cUnit)) : ""; if (unit.Length == 0 && same) unit = pUnit;
            var wTxt = cWaste > 0 ? Text(ws.Cell(r, cWaste)) : ""; if (wTxt.Length == 0 && same) wTxt = pWaste;
            if (!same && name.Length == 0) name = id;
            pId = id; pName = name.Length > 0 ? name : pName; pPos = pos; pUnit = unit; pWaste = wTxt;
            var waste = 0m;
            if (wTxt.Length > 0 && !TryQty(wTxt.Replace("%", ""), out waste)) { errors.Add($"Dòng {r}: hao hụt \"{wTxt}\" không phải số."); continue; }
            var display = code.Length > 0 && name.Length > 0 && Key(code) != Key(name) ? $"{code} – {name}" : id;
            if (names.All(n => n.Key != Key(id))) names.Add(new(display, Key(id), unit));

            var hs = cH > 0 ? AxisSpec(Text(ws.Cell(r, cH)), ax.Heights, "chiều cao", errors, r) : null;
            var vs = cV > 0 ? AxisSpec(Text(ws.Cell(r, cV)), ax.Vocs, "vóc", errors, r) : null;
            var ss = cS > 0 ? SizeSpec(Text(ws.Cell(r, cS)), ax, errors, r) : null;
            if (hs is { Count: 0 } || vs is { Count: 0 } || ss is { Count: 0 }) continue;
            bool RowFits(SizeItem i) => (hs is null || hs.Contains(i.Cao!)) && (vs is null || vs.Contains(i.Voc!)) && (ss is null || ss.Contains(i));
            foreach (var (col, text) in filled)
            {
                var addr = ws.Cell(r, col).Address.ToString()!;
                if (!TryQty(text, out var v)) { errors.Add($"Ô {addr}: \"{text}\" không phải số (vd. 61, 2x28, 3*7,0)."); continue; }
                var sizes = grid.Where(i => RowFits(i) && valueCols[col].fits(i)).ToList();
                if (sizes.Count == 0) { outside++; continue; }
                foreach (var item in sizes)
                {
                    var key = (Key(id), Key(pos), item.Code);
                    if (seen.TryGetValue(key, out var prev))
                    {
                        if (prev.v != v) errors.Add($"Ô {addr}: {display} / {pos} size {item.Code} đã có giá trị {prev.v.ToString(CultureInfo.InvariantCulture)} ở ô {prev.addr}.");
                        continue;
                    }
                    seen[key] = (v, addr);
                    cells.Add(new(r, addr, id, pos, unit, item.Code, v, waste));
                }
            }
        }
        if (errors.Count > 0) throw new BusinessException(string.Join("\n", errors.Take(40)) + (errors.Count > 40 ? $"\n… và {errors.Count - 40} lỗi khác" : ""));
        if (cells.Count == 0) throw new BusinessException("Bảng không có ô định mức nào với bố cục đã chọn.");
        if (outside > 0) notes.Add($"Bỏ qua {outside} ô thuộc size không có trong lưới size của mã hàng.");
        return new(cells, names, notes);
    }

    // ---------- Nhớ vai trò cột theo tiêu đề ----------
    public static Dictionary<string, Role> LoadRoles(Microsoft.Data.Sqlite.SqliteConnection c, long customerId) =>
        Db.Query(c, "SELECT key,value FROM app_setting WHERE key LIKE $k", r => (k: r.GetString(0), v: r.GetString(1)), null, ("$k", $"colrole:{customerId}:%"))
          .Where(x => Enum.TryParse<Role>(x.v, out _)).ToDictionary(x => x.k[$"colrole:{customerId}:".Length..], x => Enum.Parse<Role>(x.v));

    public static void SaveRoles(Microsoft.Data.Sqlite.SqliteConnection c, long customerId, Analysis a, Layout l)
    {
        foreach (var col in a.Columns.Where(x => !IsSizeCol(x.Guess) && x.Header.Length > 0))
            if (l.Roles.TryGetValue(col.Col, out var r) && !IsSizeCol(r))
                Db.Exec(c, "INSERT INTO app_setting(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=$v", null,
                    ("$k", $"colrole:{customerId}:{Key(col.Header)}"), ("$v", r.ToString()));
    }

    // ---------- Ghép tên NPL (nhớ theo khách hàng) ----------
    static string SettingKey(long customerId, string key) => $"techmap:{customerId}:{key}";

    public static Dictionary<string, Mapping> LoadMappings(Microsoft.Data.Sqlite.SqliteConnection c, long customerId, IEnumerable<SheetName> names)
    {
        var mats = new Queries(c).Materials(customerId).Where(m => m.CustomerId == customerId && m.Active).ToList();
        var res = new Dictionary<string, Mapping>();
        foreach (var n in names)
        {
            if (Db.Scalar(c, "SELECT value FROM app_setting WHERE key=$k", null, ("$k", SettingKey(customerId, n.Key))) is string saved)
            {
                var p = saved.Split('|');
                res[n.Key] = new(p[0].Length > 0 ? p[0] : null, p.Length > 1 && decimal.TryParse(p[1], NumberStyles.Number, CultureInfo.InvariantCulture, out var f) ? f : null, p.Length > 2 && p[2].Length > 0 ? p[2] : null);
                continue;
            }
            var m = mats.FirstOrDefault(x => Key(x.Name) == n.Key || Key(x.Code) == n.Key)
                    ?? mats.Where(x => Key(x.Name).StartsWith(n.Key) || n.Key.StartsWith(Key(x.Name))).OrderBy(x => x.Name.Length).FirstOrDefault();
            res[n.Key] = new(m?.Code, m is null ? null : AutoFactor(n.Unit, m.Unit), null);
        }
        return res;
    }

    public static void SaveMappings(Microsoft.Data.Sqlite.SqliteConnection c, long customerId, Dictionary<string, Mapping> map)
    {
        foreach (var (k, m) in map)
            Db.Exec(c, "INSERT INTO app_setting(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=$v", null, ("$k", SettingKey(customerId, k)),
                ("$v", $"{m.Code}|{m.Factor?.ToString(CultureInfo.InvariantCulture)}|{m.Pattern}"));
    }

    // ---------- Lập dòng BOM ----------
    static string L(decimal v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    public static Plan Build(Parsed p, IReadOnlyList<SizeItem> grid, Dictionary<string, Mapping> map, IReadOnlyList<MaterialRow> materials)
    {
        var errors = new List<string>(); var notes = new List<string>(p.Notes); var missingLen = new List<(string, string)>();
        var mats = materials.ToDictionary(m => m.Code);
        var values = new List<(string code, string part, string size, decimal usage, decimal waste, string label)>();
        foreach (var n in p.Names)
        {
            var m = map.GetValueOrDefault(n.Key);
            var mine = p.Cells.Where(x => Key(x.Name) == n.Key).ToList();
            if (m?.Pattern is { } pat && pat.Contains("{L}"))
            {
                foreach (var x in mine)
                {
                    var code = pat.Replace("{L}", L(x.Value));
                    if (!mats.ContainsKey(code)) { if (missingLen.All(t => t.Item1 != code)) missingLen.Add((code, $"{n.Name} {L(x.Value)}cm")); continue; }
                    values.Add((code, x.Position, x.Size, 1m, x.Waste, n.Name));
                }
                continue;
            }
            if (m?.Code is null) { errors.Add($"Chưa chọn mã NPL cho \"{n.Name}\"."); continue; }
            if (!mats.TryGetValue(m.Code, out var mat)) { errors.Add($"Mã NPL {m.Code} (ghép với \"{n.Name}\") không có hoặc không thuộc khách hàng."); continue; }
            var f = m.Factor ?? AutoFactor(n.Unit, mat.Unit);
            if (f is null) { errors.Add($"\"{n.Name}\": ĐVT trên bảng \"{n.Unit}\" khác ĐVT tồn \"{mat.Unit}\" – nhập hệ số quy đổi (1 {n.Unit} = ? {mat.Unit})."); continue; }
            foreach (var x in mine) values.Add((mat.Code, x.Position, x.Size, Math.Round(x.Value * f.Value, 6), x.Waste, n.Name));
        }
        if (missingLen.Count > 0) errors.Add($"Chưa có {missingLen.Count} mã theo chiều dài: {string.Join(", ", missingLen.Take(12).Select(t => t.Item1))}{(missingLen.Count > 12 ? " …" : "")} – bấm \"Tạo các mã còn thiếu\".");

        var lines = new List<BomLineInput>();
        var bySize = grid.ToDictionary(i => i.Code);
        foreach (var g in values.GroupBy(v => (v.code, part: v.part.Trim())))
        {
            var dup = g.GroupBy(v => v.size).FirstOrDefault(x => x.Count() > 1);
            if (dup is not null) { errors.Add($"{g.Key.code} / {g.Key.part}: size {dup.Key} có nhiều giá trị (nhiều tên NPL trên bảng cùng ghép vào một mã?)."); continue; }
            var val = g.ToDictionary(v => v.size, v => (u: v.usage, w: v.waste));
            List<BomLineInput> Axis(Func<SizeItem, string> axis, Func<string, string> scope)
            {
                var res = new List<BomLineInput>();
                foreach (var a in grid.GroupBy(axis))
                {
                    var present = a.Where(i => val.ContainsKey(i.Code)).ToList();
                    if (present.Count == 0) continue;
                    if (present.Count != a.Count() || present.Select(i => val[i.Code]).Distinct().Count() > 1) return new();   // không gom được theo trục này
                    res.Add(new(g.Key.code, scope(a.Key), val[present[0].Code].u, val[present[0].Code].w, g.Key.part));
                }
                return res;
            }
            List<BomLineInput> chosen; string how;
            var matrix = grid.All(i => i.IsMatrix);
            if (val.Count == grid.Count && val.Values.Distinct().Count() == 1) { chosen = new() { new(g.Key.code, BomScope.Base, val.Values.First().u, val.Values.First().w, g.Key.part) }; how = "dùng chung"; }
            else if (matrix && Axis(i => i.Voc!, BomScope.Voc) is { Count: > 0 } byV) { chosen = byV; how = $"theo vóc ({byV.Count} dòng)"; }
            else if (matrix && Axis(i => i.Cao!, BomScope.Cao) is { Count: > 0 } byC) { chosen = byC; how = $"theo chiều cao ({byC.Count} dòng)"; }
            else { chosen = grid.Where(i => val.ContainsKey(i.Code)).Select(i => new BomLineInput(g.Key.code, i.Code, val[i.Code].u, val[i.Code].w, g.Key.part)).ToList(); how = $"theo size ({chosen.Count} ô)"; }
            var unused = grid.Count - val.Count;
            notes.Add($"{g.First().label}{(g.Key.part.Length > 0 ? " / " + g.Key.part : "")} → {g.Key.code}: {how}{(unused > 0 ? $"; không dùng ở {unused} size (ô trống)" : "")}");
            lines.AddRange(chosen);
        }
        return new(lines, notes, errors, missingLen);
    }
}
