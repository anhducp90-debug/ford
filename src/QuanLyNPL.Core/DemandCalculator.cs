namespace QuanLyNPL.Core;

/// <summary>
/// Phạm vi một dòng định mức BOM: "*" nền (mọi size), "V:110" theo vóc, "C:56" theo chiều cao, hoặc mã size cụ thể "110/56".
/// Thứ tự ưu tiên khi tính cho một size: Size cụ thể → Vóc → Chiều cao → Nền.
/// Size dạng ma trận có mã "Vóc/Chiều cao" (quy tắc lưới size) nên tách được hai trục từ mã size.
/// </summary>
public static class BomScope
{
    public const string Base = "*";
    public static string Voc(string voc) => "V:" + voc;
    public static string Cao(string cao) => "C:" + cao;
    public static bool IsVoc(string code) => code.StartsWith("V:", StringComparison.Ordinal);
    public static bool IsCao(string code) => code.StartsWith("C:", StringComparison.Ordinal);

    /// <summary>Độ ưu tiên của dòng cho size (0 = size cụ thể … 3 = nền); -1 nếu không áp dụng.</summary>
    public static int Rank(string lineScope, string size)
    {
        if (lineScope == size) return 0;
        var p = size.Split('/');
        if (p.Length == 2)
        {
            if (lineScope == Voc(p[0])) return 1;
            if (lineScope == Cao(p[1])) return 2;
        }
        return lineScope == Base ? 3 : -1;
    }

    public static string Label(string code) =>
        code == Base ? "Nền (mọi size)" : IsVoc(code) ? "Vóc " + code[2..] : IsCao(code) ? "Chiều cao " + code[2..] : "Size " + code;
}

public static class DemandCalculator
{
    public const int Decimals = 2;
    /// <summary>Đầu thông báo "chưa có định mức cho chủng loại …" – dùng chung nơi tạo và nơi lọc thông báo (không gõ lại chuỗi).</summary>
    public const string VariantGapPrefix = "Chưa có định mức cho chủng loại";

    public static decimal Round(decimal v) => Math.Round(v, Decimals, MidpointRounding.AwayFromZero);

    /// <summary>Phân rã số bộ theo size mặc định thành số lượng chủng loại/size đích (gộp cùng chủng loại + size). Đơn đặt riêng số chiếc theo chủng loại thì lấy số chiếc đó.</summary>
    public static (List<BreakdownRow> rows, List<Issue> issues) Breakdown(
        IEnumerable<OrderLine> lines, IEnumerable<VariantConfig> variants, SizeMap map)
    {
        var issues = new List<Issue>();
        var acc = new Dictionary<(string, string), decimal>();
        var vlist = variants.ToList();
        foreach (var l in lines)
        {
            if (l.Sets < 0) { issues.Add(new(IssueKind.InvalidData, $"Số bộ âm ở size {l.DefaultSize}")); continue; }
            if (l.Pieces is not null && l.Pieces.Any(p => p.Value < 0)) { issues.Add(new(IssueKind.InvalidData, $"Số chiếc âm ở size {l.DefaultSize}")); continue; }
            foreach (var v in vlist)
            {
                if (v.QtyPerSet < 0) { issues.Add(new(IssueKind.InvalidData, $"Số lượng/bộ âm ở {v.Code}")); continue; }
                var target = map.Resolve(v.Code, l.DefaultSize);
                if (target is null)
                { issues.Add(new(IssueKind.MissingSizeMap, $"Thiếu quy đổi size {l.DefaultSize} cho chủng loại {v.Code}")); continue; }
                var key = (v.Code, target);
                acc[key] = acc.GetValueOrDefault(key) + l.PiecesOf(v.Code, v.QtyPerSet);
            }
        }
        var rows = acc.Select(kv => new BreakdownRow(kv.Key.Item1, kv.Key.Item2, kv.Value))
                      .OrderBy(r => r.Variant, StringComparer.Ordinal).ThenBy(r => r.VariantSize, StringComparer.Ordinal).ToList();
        return (rows, issues);
    }

    /// <summary>Giá trị cột "chủng loại" của nguồn nhu cầu đến từ BOM theo bộ.</summary>
    public const string SetScope = "(Bộ)";

    public static DemandResult Calculate(IEnumerable<OrderLine> orderLines, IEnumerable<VariantConfig> variants,
        SizeMap map, IEnumerable<Bom> boms, IEnumerable<BomLine> bomLines)
    {
        var lines = orderLines.ToList(); var vlist = variants.ToList();
        var (rows, issues) = Breakdown(lines, vlist, map);
        var bomList = boms.ToList();
        var linesByBom = bomLines.GroupBy(l => l.BomId).ToDictionary(g => g.Key, g => g.ToList());
        var sources = new List<DemandSource>();

        // Chọn dòng định mức cho một size theo ưu tiên Size → Vóc → Chiều cao → Nền của từng (BOM, NPL, hạng mục);
        // các hạng mục của cùng NPL được cộng dồn.
        // NPL / hạng mục không có dòng nào áp dụng cho size = KHÔNG DÙNG ở size đó (như ô trống trên bảng định mức kỹ thuật,
        // vd. khóa 61 cm chỉ dùng cho chiều cao 158). Chỉ khi cả BOM không có dòng nào áp dụng cho size mới báo thiếu định mức.
        // Chỉ mục mỗi BOM (và chủng loại): nhóm (NPL, vị trí) → phạm vi size → các dòng. Lập một lần, tra theo ưu tiên
        // Size → Vóc → Chiều cao → Nền (cùng kết quả với BomScope.Rank nhưng không duyệt lại mọi dòng cho từng size).
        var idxCache = new Dictionary<(string, string?), List<Dictionary<string, List<BomLine>>>>();
        List<Dictionary<string, List<BomLine>>> Index(string bomId, string? variant, Func<IEnumerable<BomLine>> src)
        {
            if (!idxCache.TryGetValue((bomId, variant), out var idx))
                idxCache[(bomId, variant)] = idx = src().GroupBy(l => (l.MaterialCode, l.Part))
                    .Select(g => g.GroupBy(l => l.SizeCode).ToDictionary(x => x.Key, x => x.ToList())).ToList();
            return idx;
        }
        var gaps = new HashSet<SizeGap>();
        List<BomLine> Pick(List<Dictionary<string, List<BomLine>>> idx, string size, List<string>? missed = null)
        {
            var p = size.Split('/');
            var keys = p.Length == 2 ? new[] { size, BomScope.Voc(p[0]), BomScope.Cao(p[1]), BomScope.Base } : new[] { size, BomScope.Base };
            var chosen = new List<BomLine>();
            foreach (var g in idx)
            {
                var found = false;
                foreach (var k in keys)
                    if (g.TryGetValue(k, out var hit)) { chosen.AddRange(hit); found = true; break; }   // không dòng nào áp dụng = không dùng ở size này
                if (!found) missed?.Add(g.Values.First()[0].MaterialCode);   // NPL theo size không có dòng cho size này (UX-02)
            }
            return chosen;
        }
        bool Add(Bom bom, string variant, string size, decimal qty, IEnumerable<BomLine> chosen)
        {
            var any = false;
            foreach (var l in chosen)
            {
                if (l.Usage < 0 || l.WastePercent < 0)
                { issues.Add(new(IssueKind.InvalidData, $"Định mức/hao hụt âm: BOM {bom.Label}, NPL {l.MaterialCode}")); continue; }
                any = true;
                sources.Add(new(bom.Id, variant, size, l.MaterialCode, qty * l.Usage * (1 + l.WastePercent / 100m)));
            }
            return any;
        }

        // 1) BOM theo bộ: số bộ × định mức theo size mặc định.
        var setCovered = new HashSet<string>();
        foreach (var bom in bomList.Where(b => b.PerSet))
        {
            var idx = Index(bom.Id, null, () => linesByBom.GetValueOrDefault(bom.Id) ?? new());
            foreach (var ol in lines.Where(l => l.Sets > 0))
            {
                var missed = new List<string>();
                var picked = Pick(idx, ol.DefaultSize, missed);
                if (Add(bom, SetScope, ol.DefaultSize, ol.Sets, picked)) { setCovered.Add(ol.DefaultSize); foreach (var m in missed) gaps.Add(new(bom.Label, m, ol.DefaultSize)); }
                else issues.Add(new(IssueKind.MissingBom, $"BOM {bom.Label} chưa có định mức cho size {ol.DefaultSize}"));
            }
        }

        // Chủng loại/size đã có định mức nhờ BOM theo bộ (không báo thiếu cho các dòng này).
        var coveredBySet = new HashSet<(string, string)>();
        foreach (var ol in lines.Where(l => l.Sets > 0 && setCovered.Contains(l.DefaultSize)))
            foreach (var v in vlist)
                if (map.Resolve(v.Code, ol.DefaultSize) is string t) coveredBySet.Add((v.Code, t));

        // 2) BOM theo chủng loại (và BOM cũ áp dụng mọi chủng loại): số sản phẩm × định mức theo size quy đổi.
        foreach (var r in rows.Where(r => r.Qty != 0))   // size không đặt (0) thì không tính, không cảnh báo
        {
            var any = false;
            foreach (var bom in bomList.Where(b => !b.PerSet && (b.ScopeVariant is null || b.ScopeVariant == r.Variant)))
            {
                var idx = Index(bom.Id, r.Variant, () => (linesByBom.GetValueOrDefault(bom.Id) ?? new()).Where(l => l.VariantCode is null || l.VariantCode == r.Variant));
                var missed = new List<string>();
                var added = Add(bom, r.Variant, r.VariantSize, r.Qty, Pick(idx, r.VariantSize, missed));
                if (added) foreach (var m in missed) gaps.Add(new(bom.Label, m, r.VariantSize));
                any |= added;
                if (!added && bom.ScopeVariant is not null)
                    issues.Add(new(IssueKind.MissingBom, $"BOM {bom.Label} chưa có định mức cho size {r.VariantSize}"));
            }
            if (!any && !coveredBySet.Contains((r.Variant, r.VariantSize)))
                issues.Add(new(IssueKind.MissingBom, $"{VariantGapPrefix} {r.Variant} size {r.VariantSize}"));
        }

        var totals = sources.GroupBy(s => s.MaterialCode)
            .ToDictionary(g => g.Key, g => Round(g.Sum(s => s.Qty)));
        return new DemandResult(rows, sources, totals, issues) { Gaps = gaps.OrderBy(g => g.Size, StringComparer.Ordinal).ThenBy(g => g.Material, StringComparer.Ordinal).ToList() };
    }
}
