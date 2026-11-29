using System.Globalization;

namespace QuanLyNPL.Data;

/// <summary>Đọc số nhập tay / từ Excel: dấu phẩy hoặc chấm thập phân, và biểu thức tích "2x28", "2*37,0", "6×11" (số lượng × chiều dài).</summary>
public static class Num
{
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
}
