namespace QuanLyNPL.Data;

/// <summary>
/// ĐVT đếm được (cái, bộ, cuộn…): kho cấp nguyên đơn vị. Đề xuất cấp làm tròn lên số nguyên;
/// số dư lẻ dưới 1 đơn vị (phần lẻ do làm tròn) bỏ qua khi trả dư / đóng đơn.
/// </summary>
public static class NplUnits
{
    static readonly HashSet<string> Count = new(StringComparer.OrdinalIgnoreCase)
    {
        "cái", "chiếc", "bộ", "đôi", "cuộn", "cây", "tấm", "hộp", "gói", "thùng", "con", "sợi", "quả", "viên", "túi", "tờ", "cặp",
        "cai", "chiec", "bo", "doi", "cuon", "pcs", "pc", "set", "roll", "cone", "ea", "unit", "units", "pair", "prs"
    };

    public static bool IsCount(string? unit) => unit is not null && Count.Contains(unit.Trim().TrimEnd('.'));

    /// <summary>Số đề xuất cấp: ĐVT đếm được → làm tròn lên số nguyên; còn lại → 2 số lẻ.</summary>
    public static decimal Suggest(decimal qty, string? unit) => IsCount(unit) ? Math.Ceiling(Math.Round(qty, 4)) : Core.DemandCalculator.Round(qty);

    /// <summary>
    /// Số dư cần xử lý: ĐVT đếm được → dư lấy phần nguyên (dư lẻ &lt; 1 bỏ qua), thiếu làm tròn lên; còn lại → 2 số lẻ.
    /// </summary>
    public static decimal Due(decimal balance, string? unit)
    {
        if (!IsCount(unit)) return Math.Round(balance, 2);
        var b = Math.Round(balance, 4);
        return b > 0 ? Math.Floor(b) : -Math.Ceiling(-b);
    }
}
