using System.Globalization;
using Microsoft.Data.Sqlite;

namespace QuanLyNPL.Data;

/// <summary>
/// Một dòng BOM theo nguyên tắc mới (giống hệt file mẫu và màn khai báo):
/// Mã NPL | Size code | Số lượng | Kích thước | Đơn vị kích thước | Vị trí sử dụng | Hao hụt %.
/// Size code: một size, nhiều size cách nhau bằng ";", hoặc * (mọi size), V:vóc, C:chiều cao.
/// Có kích thước: định mức = số lượng × kích thước quy về ĐVT tồn. Không có kích thước: định mức = số lượng (theo ĐVT tồn).
/// </summary>
public sealed record BomFlatRow(string Material, string Sizes, decimal Qty, decimal? Dim, string? DimUnit, string Part, decimal Waste);

public static class BomFlat
{
    public static readonly string[] Headers = { "Mã NPL", "Size code", "Số lượng", "Kích thước", "Đơn vị kích thước", "Vị trí sử dụng", "Hao hụt % (tùy chọn)" };
    public static readonly string[] DimUnits = { "cm", "mm", "m", "inch", "yard" };

    static string N(decimal d) => d.ToString("0.######", CultureInfo.InvariantCulture);

    /// <summary>Dòng phẳng của một phiên bản: gộp các size cùng NPL / vị trí / số lượng / kích thước / hao hụt thành một dòng.</summary>
    public static List<BomFlatRow> FromVersion(SqliteConnection c, long versionId)
    {
        var bomId = Convert.ToInt64(Db.Scalar(c, "SELECT bom_id FROM bom_version WHERE id=$v", null, ("$v", versionId)));
        var sizeOrder = new BomRepository(c).Sizes(bomId).Select((z, i) => (z, i)).ToDictionary(x => x.z, x => x.i);
        int Rank(string s) => s == "*" ? -3 : s.StartsWith("V:", StringComparison.Ordinal) ? -2 : s.StartsWith("C:", StringComparison.Ordinal) ? -1 : sizeOrder.GetValueOrDefault(s, int.MaxValue);
        var lines = Db.Query(c, "SELECT m.code,l.size_code,l.usage,l.waste_percent,l.part,l.qty,l.dim,l.dim_unit FROM bom_line l JOIN material m ON m.id=l.material_id WHERE l.bom_version_id=$v ORDER BY l.id",
            r => (mat: r.GetString(0), size: r.GetString(1), usage: Db.D(r.GetString(2)), waste: Db.D(r.GetString(3)), part: r.GetString(4),
                  qty: r.IsDBNull(5) ? (decimal?)null : Db.D(r.GetString(5)), dim: r.IsDBNull(6) ? (decimal?)null : Db.D(r.GetString(6)), unit: r.IsDBNull(7) ? null : r.GetString(7)),
            null, ("$v", versionId));
        return lines.GroupBy(l => (l.mat, l.part, q: l.dim is null ? (l.qty ?? l.usage) : (l.qty ?? 1), l.dim, l.unit, l.waste))
            .Select(g => new BomFlatRow(g.Key.mat, string.Join(";", g.Select(l => l.size).Distinct().OrderBy(Rank).ThenBy(s => s, StringComparer.Ordinal)),
                g.Key.q, g.Key.dim, g.Key.unit, g.Key.part, g.Key.waste)).ToList();
    }

    /// <summary>Tách dòng phẳng thành dòng BOM (mỗi size một dòng). Lỗi cú pháp báo theo nhãn dòng.</summary>
    public static (List<BomLineInput> lines, List<int> rows, List<string> errors) ToLines(IEnumerable<(int row, BomFlatRow r)> rows)
    {
        var lines = new List<BomLineInput>(); var labels = new List<int>(); var errors = new List<string>();
        var seen = new HashSet<(string, string, string)>();
        foreach (var (row, r) in rows)
        {
            var sizes = r.Sizes.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (r.Material.Trim().Length == 0) { errors.Add($"Dòng {row}: thiếu mã NPL."); continue; }
            if (sizes.Length == 0) { errors.Add($"Dòng {row}: thiếu size code (một size, nhiều size cách nhau bằng ;, hoặc *)."); continue; }
            if (r.Qty <= 0) { errors.Add($"Dòng {row}: số lượng phải > 0."); continue; }
            if (r.Dim is not null && string.IsNullOrWhiteSpace(r.DimUnit)) { errors.Add($"Dòng {row}: có kích thước thì phải có đơn vị kích thước (cm, mm, m…)."); continue; }
            if (r.Dim is null && !string.IsNullOrWhiteSpace(r.DimUnit)) { errors.Add($"Dòng {row}: có đơn vị kích thước nhưng chưa nhập kích thước."); continue; }
            foreach (var sz in sizes)
            {
                if (!seen.Add((r.Material.Trim(), r.Part.Trim().ToUpperInvariant(), sz)))
                { errors.Add($"Dòng {row}: trùng NPL {r.Material} / {(r.Part.Trim().Length > 0 ? "vị trí " + r.Part.Trim() + " / " : "")}size {sz} với dòng trước – NPL dùng ở nhiều vị trí thì ghi vị trí khác nhau."); continue; }
                lines.Add(new BomLineInput(r.Material.Trim(), sz, r.Dim is null ? r.Qty : 0, r.Waste, r.Part.Trim(), r.Qty, r.Dim, string.IsNullOrWhiteSpace(r.DimUnit) ? null : r.DimUnit.Trim()));
                labels.Add(row);
            }
        }
        if (lines.Count == 0 && errors.Count == 0) errors.Add("Chưa có dòng định mức nào.");
        return (lines, labels, errors);
    }

    public static string Text(BomFlatRow r) => $"{r.Material} | {r.Sizes} | {N(r.Qty)} | {(r.Dim is decimal d ? N(d) + " " + r.DimUnit : "")} | {r.Part}";
}
