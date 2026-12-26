using QuanLyNPL.Core;
using QuanLyNPL.Data;

/// <summary>
/// Viết kịch bản kiểm thử theo "số bộ mỗi size" cho gọn; bên dưới gọi ĐÚNG đường phần mềm đang dùng (lưới ô chủng loại × size).
/// </summary>
public static class IssueBySets
{
    static (List<IssueCell> Cells, List<OrderLine> Sets) Grid(IssueService iss, long order, IReadOnlyList<string> variants, IReadOnlyList<OrderLine> sets)
    {
        var all = iss.Variants(order);
        foreach (var v in variants.Where(v => all.All(x => x.Code != v))) throw new BusinessException($"Chủng loại {v} không thuộc đơn.");
        var cells = all.Where(v => variants.Contains(v.Code)).SelectMany(v => sets.Where(s => s.Sets != 0).Select(s => new IssueCell(v.Code, s.DefaultSize, s.Sets * v.QtyPerSet))).ToList();
        return (cells, all.All(v => variants.Contains(v.Code)) ? sets.Where(s => s.Sets != 0).ToList() : new());
    }

    public static long CreateIssueDraft(this IssueService iss, long order, long place, IReadOnlyList<string> types, IReadOnlyList<string> variants, IReadOnlyList<OrderLine> sets, string no, string? overReason = null)
    {
        var (cells, row) = Grid(iss, order, variants, sets);
        return iss.CreateIssueDraftCells(order, place, types, cells, row, no, overReason);
    }

    public static long IssueNow(this IssueService iss, long order, long place, IReadOnlyList<string> types, IReadOnlyList<string> variants, IReadOnlyList<OrderLine> sets, string no, string? overReason = null, Action<long>? beforeConfirm = null)
    {
        var (cells, row) = Grid(iss, order, variants, sets);
        return iss.IssueNowCells(order, place, types, cells, row, no, overReason, beforeConfirm);
    }

    /// <summary>Số bộ còn cấp được mỗi size cho các chủng loại đã chọn, suy từ lưới cấp phát.</summary>
    public static (List<(string Size, decimal MaxSets)> sizes, List<string> errors) Capacity(this IssueService iss, long order, IReadOnlyList<string> types, IReadOnlyList<string> variants)
    {
        var (cells, sets, errs) = iss.CellCapacity(order, types);
        errs = errs.Concat(cells.Where(x => variants.Contains(x.Variant) && x.Missing is not null).Select(x => x.Missing!).Distinct()).ToList();
        if (errs.Count > 0) return (new(), errs);
        var per = iss.Variants(order).ToDictionary(v => v.Code, v => v.QtyPerSet); var all = per.Keys.All(variants.Contains);
        return (cells.Select(x => x.Size).Concat(sets.Select(x => x.Size)).Distinct().Select(z => (z, cells.Where(x => x.Size == z && variants.Contains(x.Variant)).Select(x => x.Remaining / per[x.Variant])
            .Concat(all ? sets.Where(x => x.Size == z).Select(x => x.Remaining) : Array.Empty<decimal>()).Select(q => Math.Max(0m, Math.Floor(q * 100m) / 100m)).DefaultIfEmpty(0m).Min())).ToList(), errs);
    }
}
