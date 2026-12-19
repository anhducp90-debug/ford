using System.Globalization;

namespace QuanLyNPL.Data;

/// <summary>Một size của lưới: mã size và (nếu là size dạng Vóc/Chiều cao) hai trục.</summary>
public sealed record SizeItem(string Code, string? Voc, string? Cao)
{
    public bool IsMatrix => Voc is not null && Cao is not null;
}

/// <summary>
/// Quy tắc size: size dạng ma trận có mã "Vóc/Chiều cao" (vd. 110/56), sinh từ dải vóc × dải chiều cao;
/// size chữ (S, M, L…) không có trục. Một lưới không trộn hai kiểu.
/// </summary>
public static class SizeRules
{
    /// <summary>
    /// Đọc một trục: danh sách "110; 120; 130" hoặc dải "110-150/10" (từ 110 đến 150, bước 10). Có thể kết hợp: "100; 110-130/10".
    /// Không có "/bước" thì là một giá trị (vd. vóc "80-84" = nhãn vòng ngực 80–84, size "80-84/146").
    /// </summary>
    public static List<string> ParseAxis(string? text, string name)
    {
        var result = new List<string>();
        foreach (var raw in (text ?? "").Split(new[] { ';', ',', ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var m = System.Text.RegularExpressions.Regex.Match(raw, @"^(\d+(?:\.\d+)?)-(\d+(?:\.\d+)?)/(\d+(?:\.\d+)?)$");
            if (m.Success)
            {
                decimal a = decimal.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), b = decimal.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), step = decimal.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
                if (step <= 0 || b < a) throw new BusinessException($"{name}: dải \"{raw}\" không hợp lệ (viết từ-đến/bước, vd. 110-150/10).");
                if ((b - a) / step > 60) throw new BusinessException($"{name}: dải \"{raw}\" sinh quá nhiều giá trị.");
                for (var v = a; v <= b; v += step) result.Add(v.ToString("0.##", CultureInfo.InvariantCulture));
            }
            else if (IsValue(raw)) result.Add(raw);   // giá trị đơn, kể cả nhãn dạng khoảng như "80-84" (không có /bước)
            else throw new BusinessException($"{name}: giá trị \"{raw}\" không hợp lệ (chữ số, chữ cái, dấu . - +; không dùng / * – dải số viết 110-150/10).");
        }
        if (result.Count == 0) throw new BusinessException($"Chưa nhập {name}.");
        var dup = result.GroupBy(x => x).FirstOrDefault(g => g.Count() > 1);
        if (dup is not null) throw new BusinessException($"{name}: trùng giá trị {dup.Key}.");
        return result;
    }

    /// <summary>Một giá trị trục: chữ số / chữ cái và . - + (vd. 110, 80-84, 3XL, 5+); không có /, *, khoảng trắng; không bắt đầu / kết thúc bằng dấu.</summary>
    static bool IsValue(string v) => v.Length > 0 && v.All(ch => char.IsLetterOrDigit(ch) || ch is '.' or '-' or '+')
        && char.IsLetterOrDigit(v[0]) && (char.IsLetterOrDigit(v[^1]) || v[^1] == '+');

    public static string Code(string voc, string cao) => $"{voc}/{cao}";

    /// <summary>Các size đã chọn của ma trận, theo thứ tự vóc rồi chiều cao.</summary>
    public static List<SizeItem> Matrix(IReadOnlyList<string> vocs, IReadOnlyList<string> caos, Func<string, string, bool> selected) =>
        vocs.SelectMany(v => caos.Where(h => selected(v, h)).Select(h => new SizeItem(Code(v, h), v, h))).ToList();

    /// <summary>Kiểm tra quy tắc của một lưới trước khi lưu.</summary>
    public static void Validate(IReadOnlyList<SizeItem> items)
    {
        if (items.Count == 0) throw new BusinessException("Lưới size chưa có size nào.");
        var errs = new List<string>();
        if (items.Any(i => i.IsMatrix) && items.Any(i => !i.IsMatrix)) errs.Add("Một lưới không trộn size Vóc/Chiều cao với size chữ.");
        foreach (var i in items)
        {
            if (string.IsNullOrWhiteSpace(i.Code) || i.Code.Trim() == "*" || i.Code.Any(char.IsWhiteSpace)) errs.Add($"Mã size \"{i.Code}\" không hợp lệ (không để trống, không có khoảng trắng, không dùng *).");
            else if (i.IsMatrix && i.Code != Code(i.Voc!, i.Cao!)) errs.Add($"Size {i.Code}: mã phải đúng dạng Vóc/Chiều cao = {Code(i.Voc!, i.Cao!)}.");
            else if (!i.IsMatrix && i.Code.Contains('/')) errs.Add($"Size {i.Code}: có dấu / thì phải là size Vóc/Chiều cao.");
        }
        foreach (var g in items.GroupBy(i => i.Code, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1)) errs.Add($"Trùng size {g.Key}.");
        if (errs.Count > 0) throw new BusinessException(string.Join("\n", errs.Distinct()));
    }

    /// <summary>Tách danh sách size chữ / dạng a/b (dùng cho kiểu nhập danh sách).</summary>
    public static List<SizeItem> ParseList(string? text) =>
        (text ?? "").Split(new[] { ';', ',', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => { var p = s.Split('/'); return p.Length == 2 ? new SizeItem(s, p[0].Trim(), p[1].Trim()) : new SizeItem(s, null, null); }).ToList();
}
