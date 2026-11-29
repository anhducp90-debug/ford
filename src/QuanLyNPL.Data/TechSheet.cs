using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using QuanLyNPL.Core;

namespace QuanLyNPL.Data;

/// <summary>
/// Nhập BOM thẳng từ bảng định mức kỹ thuật (dạng ma trận như phòng kỹ thuật vẫn làm):
/// cột Tên NPL | Vị trí SD | ĐVT | Chiều cao (Рост) | các cột vóc (40, 42, … "52*").
/// - Ô gộp được đọc theo ô đầu; tên / vị trí / ĐVT để trống thì lấy theo dòng trên.
/// - Chiều cao: trống = mọi chiều cao; "158"; khoảng "164-170" (mọi chiều cao của lưới trong khoảng).
/// - Giá trị "2x28", "2*28", "3*7,0" = tích (số lượng × chiều dài). Ô trống = không dùng ở size đó.
/// - ĐVT trên bảng khác ĐVT tồn → hệ số (cm → m tự = 0,01). NPL quản lý theo chiều dài (khóa 2 chiều):
///   mẫu mã "K2C5-{L}" → giá trị 61 thành 1 cái mã K2C5-61.
/// - Tự rút gọn mỗi (NPL, vị trí) thành Chung / Theo vóc / Theo chiều cao / Theo size.
/// </summary>
public static class TechSheet
{
    public sealed record CellValue(int Row, string Address, string Name, string Position, string Unit, string Size, decimal Value);
    public sealed record SheetName(string Name, string Key, string Unit);
    public sealed record Parsed(List<CellValue> Cells, List<SheetName> Names, List<string> Notes);
    /// <summary>Ghép tên NPL trên bảng với danh mục. Pattern chứa {L}: mã theo chiều dài.</summary>
    public sealed record Mapping(string? Code, decimal? Factor, string? Pattern);
    public sealed record Plan(List<BomLineInput> Lines, List<string> Notes, List<string> Errors, List<(string Code, string Name)> MissingLengthCodes);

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

    // ---------- Đọc ----------
    public static Parsed Read(Stream input, IReadOnlyList<SizeItem> grid)
    {
        if (grid.Count == 0 || !grid.All(i => i.IsMatrix)) throw new BusinessException("Bảng định mức kỹ thuật cần mã hàng dùng lưới size Vóc × Chiều cao.");
        var vocs = grid.Select(i => i.Voc!).ToHashSet();
        var heights = grid.Select(i => i.Cao!).Distinct().ToList();
        using var wb = new XLWorkbook(input);
        IXLWorksheet? ws = null; int hr = 0; int cName = 0, cPos = 0, cUnit = 0, cH = 0; var sizeCols = new Dictionary<int, string>();
        foreach (var sh in wb.Worksheets)
        {
            var last = Math.Min(sh.LastRowUsed()?.RowNumber() ?? 0, 40);
            for (var r = 1; r <= last && ws is null; r++)
            {
                var row = sh.Row(r);
                var lastCol = sh.LastColumnUsed()?.ColumnNumber() ?? 0;
                int name = 0, pos = 0, unit = 0, h = 0;
                for (var c = 1; c <= lastCol; c++)
                {
                    var raw = sh.Cell(r, c).GetString().Trim(); var k = Key(raw);
                    if (name == 0 && (k.Contains("TEN NPL") || k == "TEN" || k.Contains("NGUYEN PHU LIEU") || k.Contains("NAME"))) name = c;
                    else if (pos == 0 && (k.Contains("VI TRI") || k.Contains("POSITION"))) pos = c;
                    else if (unit == 0 && (k.Contains("DVT") || k.Contains("DON VI") || raw.StartsWith("Ед", StringComparison.OrdinalIgnoreCase) || k == "UNIT")) unit = c;
                    else if (h == 0 && (raw.Equals("Рост", StringComparison.OrdinalIgnoreCase) || k.Contains("CHIEU CAO") || k == "CAO" || k == "HEIGHT")) h = c;
                }
                if (name == 0) continue;
                var cols = new Dictionary<int, string>();
                for (var c = Math.Max(Math.Max(name, pos), Math.Max(unit, h)) + 1; c <= lastCol; c++)
                {
                    var v = Text(sh.Cell(r, c)).Replace("*", "").Trim();
                    if (vocs.Contains(v)) cols[c] = v;
                }
                if (cols.Count == 0) continue;
                ws = sh; hr = r; cName = name; cPos = pos; cUnit = unit; cH = h; sizeCols = cols;
            }
            if (ws is not null) break;
        }
        if (ws is null) throw new BusinessException("Không tìm thấy dòng tiêu đề: cần cột \"Tên NPL\" và các cột vóc của lưới size (vd. 40, 42, … 52*).");

        var errors = new List<string>(); var notes = new List<string>();
        var cells = new List<CellValue>(); var names = new List<SheetName>();
        string pName = "", pPos = "", pUnit = ""; var outside = 0;
        var lastRow = ws.LastRowUsed()?.RowNumber() ?? hr;
        var seen = new Dictionary<(string, string, string), (decimal v, string addr)>();
        for (var r = hr + 1; r <= lastRow; r++)
        {
            var raw = sizeCols.ToDictionary(kv => kv.Key, kv => ws.Cell(r, kv.Key).IsMerged() && !ws.Cell(r, kv.Key).MergedRange().FirstCell().Address.Equals(ws.Cell(r, kv.Key).Address) ? "" : Text(ws.Cell(r, kv.Key)));
            var filled = raw.Where(kv => kv.Value.Length > 0).ToList();
            if (filled.Count == 0) continue;
            if (filled.All(kv => kv.Value.Replace("*", "").Trim() == sizeCols[kv.Key])) continue;   // dòng nhóm lặp lại tiêu đề vóc
            var name = Text(ws.Cell(r, cName)); var pos = cPos > 0 ? Text(ws.Cell(r, cPos)) : ""; var unit = cUnit > 0 ? Text(ws.Cell(r, cUnit)) : "";
            if (name.Length == 0) name = pName;
            if (name.Length == 0) { errors.Add($"Dòng {r}: chưa có tên NPL."); continue; }
            if (pos.Length == 0 && name == pName) pos = pPos;
            if (unit.Length == 0 && name == pName) unit = pUnit;
            pName = name; pPos = pos; pUnit = unit;
            if (names.All(n => n.Key != Key(name))) names.Add(new(name, Key(name), unit));

            var hText = cH > 0 ? Text(ws.Cell(r, cH)) : "";
            List<string> hs;
            if (hText.Length == 0) hs = heights;
            else
            {
                var parts = hText.Replace('–', '-').Split('-', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                var lo = Num(parts[0]); var hi = parts.Length > 1 ? Num(parts[^1]) : lo;
                if (lo == decimal.MinValue || hi == decimal.MinValue) { errors.Add($"Dòng {r}: chiều cao \"{hText}\" không hợp lệ (vd. 158 hoặc 164-170)."); continue; }
                hs = heights.Where(h => Num(h) >= lo && Num(h) <= hi).ToList();
                if (hs.Count == 0) { errors.Add($"Dòng {r}: chiều cao \"{hText}\" không có trong lưới size."); continue; }
            }
            foreach (var (col, text) in filled)
            {
                var addr = ws.Cell(r, col).Address.ToString()!;
                if (!TryQty(text, out var v)) { errors.Add($"Ô {addr}: \"{text}\" không phải số (vd. 61, 2x28, 3*7,0)."); continue; }
                foreach (var h in hs)
                {
                    var item = grid.FirstOrDefault(i => i.Voc == sizeCols[col] && i.Cao == h);
                    if (item is null) { outside++; continue; }
                    var key = (Key(name), Key(pos), item.Code);
                    if (seen.TryGetValue(key, out var prev))
                    {
                        if (prev.v != v) errors.Add($"Ô {addr}: {name} / {pos} size {item.Code} đã có giá trị {prev.v.ToString(CultureInfo.InvariantCulture)} ở ô {prev.addr}.");
                        continue;
                    }
                    seen[key] = (v, addr);
                    cells.Add(new(r, addr, name, pos, unit, item.Code, v));
                }
            }
        }
        if (errors.Count > 0) throw new BusinessException(string.Join("\n", errors.Take(40)) + (errors.Count > 40 ? $"\n… và {errors.Count - 40} lỗi khác" : ""));
        if (cells.Count == 0) throw new BusinessException("Bảng không có ô định mức nào.");
        if (outside > 0) notes.Add($"Bỏ qua {outside} ô thuộc size không có trong lưới size của mã hàng.");
        return new(cells, names, notes);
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
        var values = new List<(string code, string part, string size, decimal usage, string label)>();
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
                    values.Add((code, x.Position, x.Size, 1m, n.Name));
                }
                continue;
            }
            if (m?.Code is null) { errors.Add($"Chưa chọn mã NPL cho \"{n.Name}\"."); continue; }
            if (!mats.TryGetValue(m.Code, out var mat)) { errors.Add($"Mã NPL {m.Code} (ghép với \"{n.Name}\") không có hoặc không thuộc khách hàng."); continue; }
            var f = m.Factor ?? AutoFactor(n.Unit, mat.Unit);
            if (f is null) { errors.Add($"\"{n.Name}\": ĐVT trên bảng \"{n.Unit}\" khác ĐVT tồn \"{mat.Unit}\" – nhập hệ số quy đổi (1 {n.Unit} = ? {mat.Unit})."); continue; }
            foreach (var x in mine) values.Add((mat.Code, x.Position, x.Size, Math.Round(x.Value * f.Value, 6), n.Name));
        }
        if (missingLen.Count > 0) errors.Add($"Chưa có {missingLen.Count} mã theo chiều dài: {string.Join(", ", missingLen.Take(12).Select(t => t.Item1))}{(missingLen.Count > 12 ? " …" : "")} – bấm \"Tạo các mã còn thiếu\".");

        var lines = new List<BomLineInput>();
        var bySize = grid.ToDictionary(i => i.Code);
        foreach (var g in values.GroupBy(v => (v.code, part: v.part.Trim())))
        {
            var dup = g.GroupBy(v => v.size).FirstOrDefault(x => x.Count() > 1);
            if (dup is not null) { errors.Add($"{g.Key.code} / {g.Key.part}: size {dup.Key} có nhiều giá trị (nhiều tên NPL trên bảng cùng ghép vào một mã?)."); continue; }
            var val = g.ToDictionary(v => v.size, v => v.usage);
            List<BomLineInput> Axis(Func<SizeItem, string> axis, Func<string, string> scope)
            {
                var res = new List<BomLineInput>();
                foreach (var a in grid.GroupBy(axis))
                {
                    var present = a.Where(i => val.ContainsKey(i.Code)).ToList();
                    if (present.Count == 0) continue;
                    if (present.Count != a.Count() || present.Select(i => val[i.Code]).Distinct().Count() > 1) return new();   // không gom được theo trục này
                    res.Add(new(g.Key.code, scope(a.Key), val[present[0].Code], 0m, g.Key.part));
                }
                return res;
            }
            List<BomLineInput> chosen; string how;
            if (val.Count == grid.Count && val.Values.Distinct().Count() == 1) { chosen = new() { new(g.Key.code, BomScope.Base, val.Values.First(), 0m, g.Key.part) }; how = "dùng chung"; }
            else if (Axis(i => i.Voc!, BomScope.Voc) is { Count: > 0 } byV) { chosen = byV; how = $"theo vóc ({byV.Count} dòng)"; }
            else if (Axis(i => i.Cao!, BomScope.Cao) is { Count: > 0 } byC) { chosen = byC; how = $"theo chiều cao ({byC.Count} dòng)"; }
            else { chosen = grid.Where(i => val.ContainsKey(i.Code)).Select(i => new BomLineInput(g.Key.code, i.Code, val[i.Code], 0m, g.Key.part)).ToList(); how = $"theo size ({chosen.Count} ô)"; }
            var unused = grid.Count - val.Count;
            notes.Add($"{g.First().label}{(g.Key.part.Length > 0 ? " / " + g.Key.part : "")} → {g.Key.code}: {how}{(unused > 0 ? $"; không dùng ở {unused} size (ô trống)" : "")}");
            lines.AddRange(chosen);
        }
        return new(lines, notes, errors, missingLen);
    }
}
