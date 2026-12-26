using System.Globalization;
using System.Text.RegularExpressions;

namespace QuanLyNPL.Data;

/// <summary>
/// Đọc số nhập tay / từ Excel theo cách viết Việt Nam – cùng quy ước phần mềm dùng để HIỂN THỊ (1.234,5):
/// - có cả "." và ",": dấu đứng sau cùng là thập phân, dấu kia là phân cách hàng nghìn đúng nhóm 3 chữ số (1.234,5 = 1234,5; ô chữ kiểu Anh 1,234.5 = 1234,5); sai nhóm (1.23,4) = không hợp lệ;
/// - chỉ có ",": thập phân (1,5);
/// - chỉ có ".": nếu đúng dạng nhóm 3 chữ số (1.000, 12.500, 1.234.567) là phân cách hàng nghìn, còn lại là thập phân (1.5, 13.34, 0.125).
/// Nhờ vậy số phần mềm điền sẵn (vd. "1.000") đọc lại đúng 1000, không thành 1.
/// Biểu thức tích "2x28", "2*37,0", "6×11" (số lượng × kích thước) = tích các số.
/// </summary>
public static class Num
{
    /// <summary>
    /// % hoàn thành (đã cấp / đã giao…) để hiển thị và so ngưỡng: làm tròn XUỐNG, chưa đủ thì không bao giờ ra 100
    /// (199 / 200 = 99,5 → 99, không phải 100 "xong"); đủ hoặc vượt = 100. total ≤ 0 → 0.
    /// </summary>
    public static decimal PctDone(decimal done, decimal total, int decimals = 1)
    {
        if (total <= 0) return 0m;
        if (done >= total) return 100m;
        var f = (decimal)Math.Pow(10, decimals);
        return Math.Max(0m, Math.Floor(done * 100m / total * f) / f);
    }


    static readonly Regex Thousands = new(@"^-?[1-9]\d{0,2}(\.\d{3})+$", RegexOptions.Compiled);

    public static bool TryDec(string? text, out decimal v)
    {
        v = 0;
        var t = (text ?? "").Trim().Replace(" ", "").Replace("\u00a0", "");
        if (t.Length == 0) return false;
        if (t.Contains(',') && t.Contains('.'))
        {   // có cả hai dấu: dấu đứng sau cùng là thập phân, dấu kia phải là nhóm 3 chữ số – sai nhóm thì báo sai, không đoán
            var (dec, grp) = t.LastIndexOf(',') > t.LastIndexOf('.') ? (',', '.') : ('.', ',');
            var at = t.LastIndexOf(dec);
            if (t.IndexOf(dec) != at || !Grouped(t[..at], grp)) return false;
            t = t[..at].Replace(grp.ToString(), "") + "." + t[(at + 1)..];
        }
        else if (t.Contains(',')) t = t.Replace(',', '.');
        else if (Thousands.IsMatch(t)) t = t.Replace(".", "");
        return decimal.TryParse(t, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out v);
    }

    static bool Grouped(string intPart, char sep) =>
        Regex.IsMatch(intPart, @"^-?[1-9]\d{0,2}(" + Regex.Escape(sep.ToString()) + @"\d{3})+$") || Regex.IsMatch(intPart, @"^-?\d{1,3}$");

    public static bool TryQty(string? text, out decimal v)
    {
        v = 0;
        var t = (text ?? "").Trim().Replace('×', 'x').Replace('х', 'x').Replace('X', 'x').Replace('*', 'x').Replace(" ", "");
        if (t.Length == 0) return false;
        var prod = 1m;
        foreach (var part in t.Split('x'))
        {
            if (!TryDec(part, out var x)) return false;
            prod *= x;
        }
        v = prod; return true;
    }
}
