using Microsoft.Data.Sqlite;
using QuanLyNPL.Core;

namespace QuanLyNPL.Data;

/// <summary>
/// Loại BOM. Tổ cắt và Sản xuất: theo bộ hoặc theo chủng loại. Đóng gói: bắt buộc theo bộ.
/// Với một mã hàng và một loại, chỉ chọn một cách: theo bộ HOẶC theo chủng loại (tránh tính trùng).
/// </summary>
public enum BomType { ToCat, SanXuat, DongGoi }

public static class BomTypes
{
    public static string Code(BomType t) => t switch { BomType.ToCat => "TO_CAT", BomType.SanXuat => "SAN_XUAT", _ => "DONG_GOI" };
    public static string Label(BomType t) => t switch { BomType.ToCat => "Tổ cắt", BomType.SanXuat => "Sản xuất", _ => "Đóng gói" };
    public static bool AllowsPerVariant(BomType t) => t != BomType.DongGoi;
}

/// <summary>Dòng định mức của một BOM (BOM đã gắn chủng loại nên dòng không cần mã chủng loại). Size "*" là định mức nền.</summary>
/// <summary>
/// Dòng nhập BOM. Part = VỊ TRÍ sử dụng (vd. Túi sườn, Nách thông gió): một NPL dùng ở nhiều vị trí trên một chủng loại thì cộng dồn; "" = mặc định.
/// Qty = số lượng (chiếc) ở vị trí đó, Dim = kích thước mỗi chiếc, DimUnit = đơn vị kích thước (cm / mm / m / inch / yard).
/// Có Qty / Dim thì định mức tự tính = Qty × Dim quy về ĐVT tồn của NPL (vd. 2 × 28 cm = 0,56 m); NPL tồn theo cái / bộ thì định mức = Qty (kích thước để mô tả).
/// </summary>
public sealed record BomLineInput(string MaterialCode, string SizeCode, decimal Usage, decimal WastePercent = 0m, string Part = "",
    decimal? Qty = null, decimal? Dim = null, string? DimUnit = null);

/// <summary>Số lượng × kích thước → định mức theo ĐVT tồn.</summary>
public static class BomQty
{
    /// <summary>Số mét của 1 đơn vị độ dài; null nếu không phải đơn vị độ dài.</summary>
    public static decimal? Meters(string? unit) => (unit ?? "").Trim().ToLowerInvariant() switch
    {
        "m" or "mét" or "met" or "mét." => 1m, "cm" => 0.01m, "mm" => 0.001m, "inch" or "in" or "\"" => 0.0254m, "yd" or "yard" or "yds" => 0.9144m, _ => null
    };

    public static bool IsLength(string? unit) => Meters(unit) is not null;

    public static decimal Usage(decimal? qty, decimal? dim, string? dimUnit, string stockUnit)
    {
        var q = qty ?? 1m;
        if (dim is null) return q;
        if (Meters(dimUnit) is decimal a && Meters(stockUnit) is decimal b) return Math.Round(q * dim.Value * a / b, 6);
        return q;   // NPL tồn theo cái / bộ…: kích thước chỉ mô tả
    }

    public static string Text(decimal? qty, decimal? dim, string? dimUnit) =>
        dim is null ? AuditLog.N(qty ?? 0) : $"{AuditLog.N(qty ?? 1)} × {AuditLog.N(dim.Value)} {dimUnit}".Trim();
}

/// <summary>VariantId = 0 khi BOM theo bộ (PerSet).</summary>
public sealed record BomInfo(long Id, long VariantId, string VariantCode, long ProductId, long CustomerId, string Type, string Name, bool PerSet);

public sealed class BomRepository(SqliteConnection c)
{
    /// <summary>
    /// Khai báo BOM theo CHỦNG LOẠI (Tổ cắt hoặc Sản xuất): chọn chủng loại, mã hàng và khách hàng tự kế thừa.
    /// Mỗi chủng loại có tối đa một BOM mỗi loại; định mức thay đổi thì thêm phiên bản.
    /// </summary>
    public long CreateBom(long variantId, BomType type)
    {
        MasterData.Require("tạo BOM");
        if (!BomTypes.AllowsPerVariant(type)) throw new BusinessException("BOM Đóng gói phải khai báo theo bộ.");
        var v = Db.Query(c, "SELECT v.product_id, v.code, p.active FROM variant v JOIN product p ON p.id=v.product_id WHERE v.id=$v",
            r => (prod: r.GetInt64(0), code: r.GetString(1), active: r.GetInt32(2) == 1), null, ("$v", variantId)).SingleOrDefault();
        if (v == default) throw new BusinessException("Chủng loại không tồn tại.");
        if (!v.active) throw new BusinessException("Mã hàng đã ngừng sử dụng.");
        if (FindSet(v.prod, type) is not null)
            throw new BusinessException($"Mã hàng đã có BOM {BomTypes.Label(type)} theo bộ; một loại BOM chỉ khai báo theo bộ hoặc theo chủng loại.");
        if (Find(variantId, type) is not null)
            throw new BusinessException($"Chủng loại {v.code} đã có BOM {BomTypes.Label(type)}; hãy thêm phiên bản mới.");
        var id = Db.Insert(c, "INSERT INTO bom(product_id,name,type,scope_variant_id,per_set) VALUES($p,$n,$t,$s,0)", null,
            ("$p", v.prod), ("$n", $"{v.code} – {BomTypes.Label(type)}"), ("$t", BomTypes.Code(type)), ("$s", variantId));
        AuditLog.Write(c, "bom", "Thêm", $"{v.code} – {BomTypes.Label(type)}", null, "Theo chủng loại", entityId: id);
        return id;
    }

    /// <summary>
    /// Khai báo BOM THEO BỘ (Tổ cắt, Sản xuất hoặc Đóng gói): chọn mã hàng, khách hàng tự kế thừa.
    /// Số lượng tính theo số bộ, size theo lưới size mặc định của mã hàng.
    /// </summary>
    public long CreateSetBom(long productId, BomType type)
    {
        MasterData.Require("tạo BOM");
        var p = Db.Query(c, "SELECT code, active FROM product WHERE id=$p", r => (code: r.GetString(0), active: r.GetInt32(1) == 1), null, ("$p", productId)).SingleOrDefault();
        if (p == default) throw new BusinessException("Mã hàng không tồn tại.");
        if (!p.active) throw new BusinessException("Mã hàng đã ngừng sử dụng.");
        if (FindSet(productId, type) is not null)
            throw new BusinessException($"Mã hàng {p.code} đã có BOM {BomTypes.Label(type)} theo bộ; hãy thêm phiên bản mới.");
        if (Convert.ToInt32(Db.Scalar(c, "SELECT COUNT(*) FROM bom WHERE product_id=$p AND type=$t AND scope_variant_id IS NOT NULL", null, ("$p", productId), ("$t", BomTypes.Code(type)))) > 0)
            throw new BusinessException($"Mã hàng đã có BOM {BomTypes.Label(type)} theo chủng loại; một loại BOM chỉ khai báo theo bộ hoặc theo chủng loại.");
        var id = Db.Insert(c, "INSERT INTO bom(product_id,name,type,scope_variant_id,per_set) VALUES($p,$n,$t,NULL,1)", null,
            ("$p", productId), ("$n", $"{p.code} – {BomTypes.Label(type)} (theo bộ)"), ("$t", BomTypes.Code(type)));
        AuditLog.Write(c, "bom", "Thêm", $"{p.code} – {BomTypes.Label(type)} (theo bộ)", null, "Theo bộ", entityId: id);
        return id;
    }

    public long? Find(long variantId, BomType type)
    {
        var v = Db.Scalar(c, "SELECT id FROM bom WHERE scope_variant_id=$v AND type=$t", null, ("$v", variantId), ("$t", BomTypes.Code(type)));
        return v is null ? null : Convert.ToInt64(v);
    }

    public long? FindSet(long productId, BomType type)
    {
        var v = Db.Scalar(c, "SELECT id FROM bom WHERE product_id=$p AND type=$t AND per_set=1", null, ("$p", productId), ("$t", BomTypes.Code(type)));
        return v is null ? null : Convert.ToInt64(v);
    }

    public BomInfo Info(long bomId) =>
        Db.Query(c, @"SELECT b.id, b.scope_variant_id, v.code, b.product_id, p.customer_id, COALESCE(b.type,''), b.name, b.per_set
                      FROM bom b JOIN product p ON p.id=b.product_id LEFT JOIN variant v ON v.id=b.scope_variant_id WHERE b.id=$b",
            r => new BomInfo(r.GetInt64(0), r.IsDBNull(1) ? 0 : r.GetInt64(1), r.IsDBNull(2) ? "" : r.GetString(2), r.GetInt64(3), r.GetInt64(4), r.GetString(5), r.GetString(6), r.GetInt32(7) == 1),
            null, ("$b", bomId)).SingleOrDefault() ?? throw new BusinessException("BOM không tồn tại.");

    /// <summary>Size hợp lệ cho mọi BOM (theo bộ hay theo chủng loại) = lưới size của mã hàng. Không quy đổi size trong hệ thống.</summary>
    public List<string> Sizes(long bomId)
    {
        var info = Info(bomId);
        return Db.Query(c, "SELECT i.size_code FROM size_grid_item i JOIN product p ON p.default_grid_id=i.grid_id WHERE p.id=$p ORDER BY i.id",
            r => r.GetString(0), null, ("$p", info.ProductId));
    }

    /// <summary>
    /// Tạo phiên bản BOM mới (bất biến). Kiểm tra toàn bộ trước, lỗi thì không ghi dòng nào và báo rõ số dòng/nguyên nhân.
    /// NPL phải thuộc khách hàng của mã hàng; size phải thuộc lưới của chủng loại.
    /// </summary>
    public long AddVersion(long bomId, DateTime createdAt, IReadOnlyList<BomLineInput> lines, IReadOnlyList<int>? rowLabels = null)
    {
        MasterData.Require("lưu phiên bản BOM");
        var info = Info(bomId);
        var sizes = Sizes(bomId);
        var axes = new CatalogRepository(c).ProductSizeItems(info.ProductId);
        bool ValidScope(string code) => code == BomScope.Base || sizes.Contains(code)
            || (BomScope.IsVoc(code) && axes.Any(a => a.Voc == code[2..])) || (BomScope.IsCao(code) && axes.Any(a => a.Cao == code[2..]));
        var mats = Db.Query(c, "SELECT code,id,active,customer_id,unit FROM material",
                r => (code: r.GetString(0), id: r.GetInt64(1), active: r.GetInt32(2) == 1, cust: r.IsDBNull(3) ? (long?)null : r.GetInt64(3), unit: r.GetString(4)))
            .ToDictionary(x => x.code);
        var errors = new List<string>();
        if (lines.Count == 0) errors.Add("BOM chưa có dòng định mức nào.");
        var seen = new HashSet<(string, string, string)>();
        var cat = new CatalogRepository(c);   // mã trong file chưa có tiền tố khách hàng → tự tra mã có tiền tố
        var work = lines.Select(l => l with { MaterialCode = mats.ContainsKey(l.MaterialCode) ? l.MaterialCode : cat.ResolveCode(info.CustomerId, l.MaterialCode),
            Part = (l.Part ?? "").Trim(), DimUnit = string.IsNullOrWhiteSpace(l.DimUnit) ? null : l.DimUnit.Trim() }).ToList();
        lines = work;
        // Số lượng × kích thước → định mức theo ĐVT tồn
        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i]; var row = rowLabels?[i] ?? i + 1;
            if (l.Qty is null && l.Dim is null) continue;
            if (l.Qty is <= 0) errors.Add($"Dòng {row}: số lượng phải > 0");
            if (l.Dim is <= 0) errors.Add($"Dòng {row}: kích thước phải > 0");
            if (l.Dim is not null && l.DimUnit is null) errors.Add($"Dòng {row}: thiếu đơn vị kích thước (cm, mm, m…)");
            else if (l.Dim is not null && !BomQty.IsLength(l.DimUnit)) errors.Add($"Dòng {row}: đơn vị kích thước \"{l.DimUnit}\" không hợp lệ (cm, mm, m, inch, yard)");
            if (mats.TryGetValue(l.MaterialCode, out var mu)) work[i] = l with { Usage = BomQty.Usage(l.Qty, l.Dim, l.DimUnit, mu.unit) };
        }
        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i]; var row = rowLabels?[i] ?? i + 1;
            if (!mats.TryGetValue(l.MaterialCode, out var m)) errors.Add($"Dòng {row}: mã NPL '{l.MaterialCode}' không tồn tại");
            else if (!m.active) errors.Add($"Dòng {row}: mã NPL '{l.MaterialCode}' đã ngừng sử dụng");
            else if (m.cust is null) errors.Add($"Dòng {row}: mã NPL '{l.MaterialCode}' chưa gán khách hàng");
            else if (m.cust != info.CustomerId) errors.Add($"Dòng {row}: mã NPL '{l.MaterialCode}' thuộc khách hàng khác với mã hàng");
            if (l.Usage < 0) errors.Add($"Dòng {row}: định mức âm");
            if (l.WastePercent < 0) errors.Add($"Dòng {row}: hao hụt âm");
            if (!ValidScope(l.SizeCode)) errors.Add(axes.Any(a => a.Voc is not null)
                ? $"Dòng {row}: '{l.SizeCode}' không thuộc lưới size của mã hàng (dùng *, V:<vóc>, C:<chiều cao> hoặc mã size)"
                : $"Dòng {row}: size '{l.SizeCode}' không có trong lưới size của mã hàng – dùng * (mọi size) hoặc: {string.Join(", ", sizes.Take(20))}{(sizes.Count > 20 ? " …" : "")}");   // UX-09: lưới size chữ không nhắc vóc / chiều cao
            if (!seen.Add((l.MaterialCode, l.Part.ToUpperInvariant(), l.SizeCode)))
                errors.Add($"Dòng {row}: trùng NPL {l.MaterialCode}{(l.Part.Length > 0 ? " / vị trí " + l.Part : "")} / {BomScope.Label(l.SizeCode)} với dòng trước. " +
                           "NPL dùng ở nhiều vị trí (vd. túi sườn, túi tay, nách) thì ghi tên vị trí khác nhau cho từng dòng – các vị trí được cộng dồn.");
        }
        // Không bắt buộc phủ mọi size của lưới: thiếu định mức chỉ bị báo khi đơn / phiếu cấp có size đó (theo từng dòng NPL).
        if (errors.Count > 0) throw new BusinessException(string.Join("\n", errors));

        using var tx = Db.Begin(c);
        var next = Convert.ToInt32(Db.Scalar(c, "SELECT COALESCE(MAX(version_no),0)+1 FROM bom_version WHERE bom_id=$b", tx, ("$b", bomId)));
        var vidNew = Db.Insert(c, "INSERT INTO bom_version(bom_id,version_no,created_at) VALUES($b,$n,$d)", tx,
            ("$b", bomId), ("$n", next), ("$d", Db.Date(createdAt)));
        foreach (var l in lines)
            Db.Exec(c, "INSERT INTO bom_line(bom_version_id,material_id,size_code,usage,waste_percent,part,qty,dim,dim_unit) VALUES($v,$m,$s,$u,$w,$p,$q,$d,$du)", tx,
                ("$v", vidNew), ("$m", mats[l.MaterialCode].id), ("$s", l.SizeCode), ("$u", Db.D(l.Usage)), ("$w", Db.D(l.WastePercent)), ("$p", l.Part),
                ("$q", l.Qty is decimal q ? Db.D(q) : null), ("$d", l.Dim is decimal dd ? Db.D(dd) : null), ("$du", l.DimUnit));
        AuditLog.Write(c, "bom", "Tạo phiên bản", $"{info.Name} v{next}", null,
            string.Join("; ", lines.Select(l => $"{l.MaterialCode}{(l.Part.Length > 0 ? "[" + l.Part + "]" : "")}/{l.SizeCode}: {(l.Qty is not null || l.Dim is not null ? BomQty.Text(l.Qty, l.Dim, l.DimUnit) + " = " : "")}{AuditLog.N(l.Usage)}" + (l.WastePercent != 0 ? $" (+{AuditLog.N(l.WastePercent)}%)" : ""))), entityId: bomId, tx: tx);
        tx.Commit();
        return vidNew;
    }

    /// <summary>
    /// Chép BOM (phiên bản mới nhất) từ mã hàng nguồn sang mã hàng đích cùng khách hàng: BOM theo bộ chép theo loại;
    /// BOM theo chủng loại ghép theo MÃ chủng loại. Mỗi BOM đích nhận một phiên bản mới; dòng size không có trong lưới đích bị bỏ và báo lại.
    /// </summary>
    public (int copied, List<string> notes) CopyFromProduct(long fromProductId, long toProductId, DateTime createdAt)
    {
        if (fromProductId == toProductId) throw new BusinessException("Chọn mã hàng nguồn khác mã hàng đích.");
        long Cust(long p) => Convert.ToInt64(Db.Scalar(c, "SELECT customer_id FROM product WHERE id=$p", null, ("$p", p)) ?? throw new BusinessException("Mã hàng không tồn tại."));
        if (Cust(fromProductId) != Cust(toProductId)) throw new BusinessException("Chỉ chép BOM giữa các mã hàng cùng khách hàng (NPL thuộc khách hàng).");
        var targetSizes = Db.Query(c, "SELECT i.size_code FROM size_grid_item i JOIN product p ON p.default_grid_id=i.grid_id WHERE p.id=$p", r => r.GetString(0), null, ("$p", toProductId)).ToHashSet();
        var targetVars = Db.Query(c, "SELECT code,id FROM variant WHERE product_id=$p", r => (r.GetString(0), r.GetInt64(1)), null, ("$p", toProductId)).ToDictionary(x => x.Item1, x => x.Item2);
        var src = Db.Query(c, @"SELECT b.id,b.type,b.per_set,v.code FROM bom b LEFT JOIN variant v ON v.id=b.scope_variant_id WHERE b.product_id=$p ORDER BY b.id",
            r => (id: r.GetInt64(0), type: r.GetString(1), perSet: r.GetInt32(2) == 1, variant: r.IsDBNull(3) ? null : r.GetString(3)), null, ("$p", fromProductId));
        var notes = new List<string>(); var plan = new List<(long? target, Func<long> create, List<BomLineInput> lines, string label)>();
        foreach (var b in src)
        {
            var type = b.type switch { "TO_CAT" => BomType.ToCat, "SAN_XUAT" => BomType.SanXuat, "DONG_GOI" => BomType.DongGoi, _ => (BomType?)null };
            if (type is null) { notes.Add($"Bỏ qua BOM kiểu cũ #{b.id}."); continue; }
            var vid = Db.Scalar(c, "SELECT id FROM bom_version WHERE bom_id=$b ORDER BY version_no DESC LIMIT 1", null, ("$b", b.id));
            if (vid is null) continue;
            var raw = Db.Query(c, "SELECT m.code,l.size_code,l.usage,l.waste_percent,l.part,l.qty,l.dim,l.dim_unit FROM bom_line l JOIN material m ON m.id=l.material_id WHERE l.bom_version_id=$v ORDER BY l.id",
                r => new BomLineInput(r.GetString(0), r.GetString(1), Db.D(r.GetString(2)), Db.D(r.GetString(3)), r.GetString(4),
                    r.IsDBNull(5) ? null : Db.D(r.GetString(5)), r.IsDBNull(6) ? null : Db.D(r.GetString(6)), r.IsDBNull(7) ? null : r.GetString(7)), null, ("$v", Convert.ToInt64(vid)));
            var label = $"{BomTypes.Label(type.Value)} {(b.perSet ? "theo bộ" : "chủng loại " + b.variant)}";
            bool Fits(string code) => code == BomScope.Base || targetSizes.Contains(code)
                || (BomScope.IsVoc(code) && targetSizes.Any(z => z.Split('/')[0] == code[2..])) || (BomScope.IsCao(code) && targetSizes.Any(z => z.Split('/') is { Length: 2 } p && p[1] == code[2..]));
            var dropped = raw.Where(l => !Fits(l.SizeCode)).Select(l => $"{l.MaterialCode}/{l.SizeCode}").ToList();
            if (dropped.Count > 0) notes.Add($"{label}: bỏ {dropped.Count} dòng không có ở lưới size đích ({string.Join(", ", dropped)}).");
            var lines = raw.Where(l => Fits(l.SizeCode)).ToList();
            if (lines.Count == 0) continue;
            if (b.perSet) plan.Add((FindSet(toProductId, type.Value), () => CreateSetBom(toProductId, type.Value), lines, label));
            else if (b.variant is not null && targetVars.TryGetValue(b.variant, out var tv)) plan.Add((Find(tv, type.Value), () => CreateBom(tv, type.Value), lines, label));
            else notes.Add($"{label}: mã hàng đích không có chủng loại {b.variant}, bỏ qua.");
        }
        if (plan.Count == 0) throw new BusinessException("Không có BOM nào chép được." + (notes.Count > 0 ? "\n" + string.Join("\n", notes) : ""));
        var copied = 0;
        foreach (var (target, create, lines, label) in plan)
        {
            try { AddVersion(target ?? create(), createdAt, lines); copied++; }
            catch (BusinessException ex) { notes.Add($"{label}: KHÔNG chép được – {ex.Message.Replace("\n", "; ")}"); }
        }
        if (copied == 0) throw new BusinessException("Không chép được BOM nào.\n" + string.Join("\n", notes));
        return (copied, notes);
    }

    /// <summary>Định mức đã tra cho từng NPL × hạng mục × size của một phiên bản (để hiển thị ma trận và kiểm tra thiếu).</summary>
    public List<(string Material, string Size, decimal? Usage, decimal Waste, string Scope, string Part)> Resolve(long versionId)
    {
        var bomId = Convert.ToInt64(Db.Scalar(c, "SELECT bom_id FROM bom_version WHERE id=$v", null, ("$v", versionId)));
        var sizes = Sizes(bomId);
        var lines = Db.Query(c, "SELECT m.code,l.size_code,l.usage,l.waste_percent,l.part FROM bom_line l JOIN material m ON m.id=l.material_id WHERE l.bom_version_id=$v ORDER BY l.id",
            r => (mat: r.GetString(0), scope: r.GetString(1), usage: Db.D(r.GetString(2)), waste: Db.D(r.GetString(3)), part: r.GetString(4)), null, ("$v", versionId));
        var res = new List<(string, string, decimal?, decimal, string, string)>();
        foreach (var g in lines.GroupBy(l => (l.mat, l.part)))
            foreach (var z in sizes)
            {
                var best = g.Select(l => (l, r: BomScope.Rank(l.scope, z))).Where(x => x.r >= 0).OrderBy(x => x.r).Select(x => x.l).FirstOrDefault();
                res.Add(best.mat is null ? (g.Key.mat, z, null, 0m, "", g.Key.part) : (g.Key.mat, z, best.usage, best.waste, best.scope, g.Key.part));
            }
        return res;
    }
}
