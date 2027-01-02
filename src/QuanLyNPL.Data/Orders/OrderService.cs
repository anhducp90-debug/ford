using System.Text.Json;
using Microsoft.Data.Sqlite;
using QuanLyNPL.Core;

namespace QuanLyNPL.Data;

public sealed record SnapshotVariant(string Code, decimal QtyPerSet);
public sealed record SnapshotMap(string Variant, string DefaultSize, string VariantSize);
public sealed record SnapshotBomLine(string Material, string Size, decimal Usage, decimal Waste, string? Variant, string? Part = null);
public sealed record SnapshotBom(string Id, string Name, string? ScopeVariant, long? VersionId, int? VersionNo, List<SnapshotBomLine> Lines, bool PerSet = false, string? Type = null);
public sealed record OrderSnapshot(List<SnapshotVariant> Variants, List<SnapshotMap> Maps, List<SnapshotBom> Boms);

public sealed class OrderService(SqliteConnection c)
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    /// <summary>Mục 82: tính / không tính đơn vào nhu cầu chung khi kiểm tra đáp ứng. Không đổi trạng thái đơn, không đụng tồn kho.</summary>
    public void SetPlanned(long orderId, bool on) => SetPlanned(c, orderId, on, on ? "Tính vào đáp ứng" : "Không tính vào đáp ứng", null);

    /// <summary>Đơn đã lập / xác nhận phiếu cấp là đã bắt đầu sản xuất: tự tính lại vào nhu cầu chung.</summary>
    public static void PlanAgain(SqliteConnection c, long orderId, SqliteTransaction? tx) => SetPlanned(c, orderId, true, "Tính lại vào đáp ứng (đã lập phiếu cấp)", tx);

    static void SetPlanned(SqliteConnection c, long orderId, bool on, string action, SqliteTransaction? tx)
    {
        if (Convert.ToInt32(Db.Scalar(c, "SELECT plan_off FROM \"order\" WHERE id=$o", tx, ("$o", orderId))) == (on ? 0 : 1)) return;
        Db.Exec(c, "UPDATE \"order\" SET plan_off=$v WHERE id=$o", tx, ("$v", on ? 0 : 1), ("$o", orderId));
        AuditLog.Write(c, "order", action, Db.Scalar(c, "SELECT order_no FROM \"order\" WHERE id=$o", tx, ("$o", orderId)) as string, entityId: orderId, tx: tx);
    }

    /// <summary>Lập đơn: chọn mã hàng, khách hàng tự lấy theo mã hàng.</summary>
    public long CreateOrder(long productId, string orderNo, DateTime orderDate,
        IReadOnlyList<OrderLine> lines, DateTime? dueDate = null)
    {
        var prod = Db.Query(c, "SELECT p.customer_id, p.default_grid_id, p.active, k.active FROM product p JOIN customer k ON k.id=p.customer_id WHERE p.id=$p",
            r => (cust: r.GetInt64(0), grid: r.GetInt64(1), pActive: r.GetInt32(2) == 1, kActive: r.GetInt32(3) == 1), null, ("$p", productId)).SingleOrDefault();
        if (prod == default) throw new BusinessException("Mã hàng không tồn tại.");
        if (!prod.pActive) throw new BusinessException("Mã hàng đã ngừng sử dụng.");
        if (!prod.kActive) throw new BusinessException("Khách hàng của mã hàng đã ngừng sử dụng.");
        var customerId = prod.cust;
        if (lines.Count == 0) throw new BusinessException("Đơn hàng chưa có dòng nào.");
        ValidateLines(prod.grid, lines, productId);

        var snapshot = BuildSnapshot(productId);   // luôn BOM mới nhất lúc lập đơn, kể cả ngày đặt ghi lùi (mục 84)

        using var tx = Db.Begin(c);
        var id = Db.Insert(c, "INSERT INTO \"order\"(customer_id,product_id,order_no,order_date,due_date) VALUES($c,$p,$n,$d,$du)", tx,
            ("$c", customerId), ("$p", productId), ("$n", orderNo), ("$d", Db.Date(orderDate)), ("$du", dueDate is null ? null : Db.Date(dueDate.Value)));
        SaveLines(c, id, lines, snapshot, tx);
        Db.Exec(c, "INSERT INTO order_snapshot(order_id,created_at,config_json) VALUES($o,$t,$j)", tx,
            ("$o", id), ("$t", Db.Date(DateTime.Now)), ("$j", JsonSerializer.Serialize(snapshot, Json)));
        AuditLog.Write(c, "order", "Lập đơn", orderNo, null,
            $"Mã hàng {Db.Scalar(c, "SELECT code FROM product WHERE id=$p", tx, ("$p", productId))}; " + LinesText(lines, snapshot) +
            $"; BOM: {string.Join(", ", snapshot.Boms.Select(b => $"{b.Name} v{b.VersionNo?.ToString() ?? "–"}"))}", null, id, tx);
        tx.Commit();
        return id;
    }

    /// <summary>Ghi dòng đơn: số bộ theo size + số chiếc riêng của chủng loại (chỉ chủng loại đặt khác số bộ × SL/bộ).</summary>
    internal static void SaveLines(SqliteConnection c, long orderId, IReadOnlyList<OrderLine> lines, OrderSnapshot snap, SqliteTransaction? tx)
    {
        Db.Exec(c, "DELETE FROM order_line WHERE order_id=$o", tx, ("$o", orderId));
        Db.Exec(c, "DELETE FROM order_variant_qty WHERE order_id=$o", tx, ("$o", orderId));
        foreach (var l in lines)
        {
            Db.Exec(c, "INSERT INTO order_line(order_id,default_size_code,sets_qty) VALUES($o,$s,$q)", tx, ("$o", orderId), ("$s", l.DefaultSize), ("$q", Db.D(l.Sets)));
            foreach (var v in snap.Variants)
            {
                var q = l.PiecesOf(v.Code, v.QtyPerSet);
                if (q != l.Sets * v.QtyPerSet)
                    Db.Exec(c, "INSERT INTO order_variant_qty(order_id,default_size_code,variant_code,qty) VALUES($o,$s,$v,$q)", tx,
                        ("$o", orderId), ("$s", l.DefaultSize), ("$v", v.Code), ("$q", Db.D(q)));
            }
        }
    }

    /// <summary>"110/56: 100 (AO 120, QUAN 100)" – số bộ theo size, kèm số chiếc chủng loại khi khác số bộ × SL/bộ (nhật ký).</summary>
    public static string LinesText(IEnumerable<OrderLine> lines, OrderSnapshot snap) => string.Join("; ", lines.Select(l =>
    {
        var custom = snap.Variants.Where(v => l.PiecesOf(v.Code, v.QtyPerSet) != l.Sets * v.QtyPerSet).ToList();
        return $"{l.DefaultSize}: {AuditLog.N(l.Sets)}" + (custom.Count == 0 ? "" : " (" + string.Join(", ", snap.Variants.Select(v => $"{v.Code} {AuditLog.N(l.PiecesOf(v.Code, v.QtyPerSet))}")) + ")");
    }));

    /// <summary>Có size nào đặt số chiếc khác số bộ × SL/bộ không.</summary>
    public static bool HasCustomPieces(OrderSnapshot snap, IEnumerable<OrderLine> lines)
    {
        var vs = snap.Variants.Select(v => new VariantConfig(v.Code, v.QtyPerSet)).ToList();
        return lines.Any(l => l.HasCustomPieces(vs));
    }

    /// <summary>
    /// Lưu ý khi đơn đặt số chiếc riêng theo chủng loại mà mã hàng có BOM Tổ cắt / Sản xuất khai theo bộ:
    /// BOM theo bộ tính theo số bộ, phần chiếc lệch số bộ không có NPL của BOM đó.
    /// </summary>
    public static List<string> PieceNotes(OrderSnapshot snap, IReadOnlyList<OrderLine> lines) =>
        !HasCustomPieces(snap, lines) ? new() :
        snap.Boms.Where(b => b.PerSet && b.VersionId is not null && b.Type != IssueScopes.DongGoi).Select(b =>
            $"BOM {b.Name} khai theo bộ: tính theo số bộ, phần chiếc chủng loại đặt lệch số bộ không được tính NPL của BOM này.").ToList();

    public void ValidateLines(long defaultGridId, IReadOnlyList<OrderLine> lines, long? productId = null)
    {
        if (lines.Count == 0) throw new BusinessException("Đơn hàng chưa có dòng nào.");
        var grid = new CatalogRepository(c).GridSizes(defaultGridId);
        var errs = new List<string>();
        var variants = productId is long pid ? Db.Query(c, "SELECT code FROM variant WHERE product_id=$p", r => r.GetString(0), null, ("$p", pid)).ToHashSet() : null;
        foreach (var l in lines)
        {
            if (l.Sets < 0) errs.Add($"Số bộ âm ở size {l.DefaultSize}");
            if (l.Sets != Math.Floor(l.Sets) && l.Pieces is not null) errs.Add($"Số bộ size {l.DefaultSize} phải là số nguyên khi đặt số chiếc theo chủng loại");
            if (!grid.Contains(l.DefaultSize)) errs.Add($"Size {l.DefaultSize} không thuộc lưới mặc định");
            foreach (var (v, q) in l.Pieces ?? new Dictionary<string, decimal>())
            {
                if (q < 0) errs.Add($"Số chiếc âm: {v} size {l.DefaultSize}");
                else if (q != Math.Floor(q)) errs.Add($"Số chiếc phải là số nguyên: {v} size {l.DefaultSize}");
                if (variants is not null && !variants.Contains(v)) errs.Add($"Chủng loại {v} không thuộc mã hàng");
            }
        }
        if (lines.GroupBy(l => l.DefaultSize).Any(g => g.Count() > 1)) errs.Add("Trùng size trong đơn hàng");
        if (errs.Count > 0) throw new BusinessException(string.Join("\n", errs));
    }

    /// <summary>Chụp cấu hình bộ và BOM của mã hàng: phiên bản MỚI NHẤT của mỗi BOM; có <paramref name="asOf"/> thì phiên bản hiệu lực tại ngày đó.</summary>
    public OrderSnapshot BuildSnapshot(long productId, DateTime? asOf = null)
    {
        var variants = Db.Query(c, "SELECT id,code,qty_per_set FROM variant WHERE product_id=$p ORDER BY code",
            r => (id: r.GetInt64(0), code: r.GetString(1), qty: Db.D(r.GetString(2))), null, ("$p", productId));
        var code = variants.ToDictionary(v => v.id, v => v.code);
        // Không quy đổi size: mọi chủng loại dùng size của mã hàng (size của chủng loại = size trên đơn).
        var gridSizes = new CatalogRepository(c).GridSizes(Convert.ToInt64(Db.Scalar(c, "SELECT default_grid_id FROM product WHERE id=$p", null, ("$p", productId))));
        var maps = variants.SelectMany(v => gridSizes.Select(s => new SnapshotMap(v.code, s, s))).ToList();

        var boms = new List<SnapshotBom>();
        var bomRows = Db.Query(c, "SELECT id,name,scope_variant_id,per_set,COALESCE(type,'') FROM bom WHERE product_id=$p ORDER BY id",
            r => (id: r.GetInt64(0), name: r.GetString(1), scope: r.IsDBNull(2) ? (long?)null : r.GetInt64(2), perSet: r.GetInt32(3) == 1, type: r.GetString(4)), null, ("$p", productId));
        foreach (var b in bomRows)
        {
            var versions = Db.Query(c, "SELECT id,version_no,created_at FROM bom_version WHERE bom_id=$b",
                r => (id: r.GetInt64(0), no: r.GetInt32(1), at: Db.Date(r.GetString(2))), null, ("$b", b.id));
            var all = versions.Select(v => new BomVersion(b.id.ToString(), v.no, v.at));
            var pick = asOf is DateTime at ? BomVersioning.Pick(all, at) : all.MaxBy(v => v.VersionNo);   // theo số phiên bản: không phụ thuộc đồng hồ máy
            var scope = b.scope is long s ? code[s] : null;
            if (pick is null) { boms.Add(new(b.id.ToString(), b.name, scope, null, null, new(), b.perSet, b.type)); continue; }
            var vid = versions.First(v => v.no == pick.VersionNo).id;
            var lines = Db.Query(c, "SELECT m.code,l.size_code,l.usage,l.waste_percent,l.variant_id,l.part FROM bom_line l JOIN material m ON m.id=l.material_id WHERE l.bom_version_id=$v",
                r => new SnapshotBomLine(r.GetString(0), r.GetString(1), Db.D(r.GetString(2)), Db.D(r.GetString(3)),
                    r.IsDBNull(4) ? null : code[r.GetInt64(4)], r.GetString(5) is { Length: > 0 } pt ? pt : null), null, ("$v", vid));
            boms.Add(new(b.id.ToString(), b.name, scope, vid, pick.VersionNo, lines, b.perSet, b.type));
        }
        return new(variants.Select(v => new SnapshotVariant(v.code, v.qty)).ToList(), maps, boms);
    }

    /// <summary>Đóng đơn (không cấp phát/điều chỉnh tiếp) hoặc mở lại. Đơn còn phiếu nháp thì không đóng.</summary>
    public void SetStatus(long orderId, bool open)
    {
        if (!open && Convert.ToInt32(Db.Scalar(c, "SELECT COUNT(*) FROM stock_doc WHERE order_id=$o AND status='DRAFT'", null, ("$o", orderId))) > 0)
            throw new BusinessException("Đơn còn phiếu nháp chưa xác nhận: xác nhận hoặc hủy trước khi đóng đơn.");
        if (Db.Exec(c, "UPDATE \"order\" SET status=$s WHERE id=$o", null, ("$s", open ? "OPEN" : "CLOSED"), ("$o", orderId)) == 0)
            throw new BusinessException("Đơn hàng không tồn tại.");
        if (!open) Db.Exec(c, "UPDATE reservation SET active=0 WHERE order_id=$o", null, ("$o", orderId));
        AuditLog.Write(c, "order", open ? "Mở lại đơn" : "Đóng đơn", (string?)Db.Scalar(c, "SELECT order_no FROM \"order\" WHERE id=$o", null, ("$o", orderId)),
            open ? "Đã đóng" : "Đang mở", open ? "Đang mở" : "Đã đóng", entityId: orderId);
    }

    /// <summary>
    /// Sửa thông tin đơn: ngày đặt, hạn giao (bắt buộc lý do, ghi nhật ký trước / sau). Đơn đang mở mới sửa được.
    /// Đổi ngày đặt không đổi cấu hình / phiên bản BOM đã chụp của đơn (muốn áp dụng BOM mới: Điều chỉnh đơn › áp dụng BOM mới).
    /// </summary>
    public void UpdateInfo(long orderId, DateTime orderDate, DateTime? dueDate, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessException("Phải nhập lý do sửa thông tin đơn.");
        RequireOpen(c, orderId);
        var old = Db.Query(c, "SELECT order_no,order_date,due_date FROM \"order\" WHERE id=$o", r => (no: r.GetString(0), d: Db.Date(r.GetString(1)), due: r.IsDBNull(2) ? (DateTime?)null : Db.Date(r.GetString(2))), null, ("$o", orderId)).Single();
        if (dueDate is DateTime du && du.Date < orderDate.Date) throw new BusinessException("Hạn giao không được trước ngày đặt.");
        if (old.d.Date == orderDate.Date && old.due?.Date == dueDate?.Date) throw new BusinessException("Thông tin đơn không thay đổi.");
        static string T(DateTime d, DateTime? du) => $"Ngày đặt {d:dd/MM/yyyy}; hạn giao {(du is DateTime x ? x.ToString("dd/MM/yyyy") : "chưa có")}";
        using var tx = Db.Begin(c);
        Db.Exec(c, "UPDATE \"order\" SET order_date=$d, due_date=$du WHERE id=$o", tx, ("$d", Db.Date(orderDate.Date)), ("$du", dueDate is DateTime v ? Db.Date(v.Date) : null), ("$o", orderId));
        AuditLog.Write(c, "order", "Sửa thông tin đơn", old.no, T(old.d, old.due), T(orderDate, dueDate), reason.Trim(), orderId, tx);
        tx.Commit();
    }

    public static void RequireOpen(SqliteConnection c, long orderId)
    {
        var st = Db.Scalar(c, "SELECT status FROM \"order\" WHERE id=$o", null, ("$o", orderId)) as string ?? throw new BusinessException("Đơn hàng không tồn tại.");
        if (st != "OPEN") throw new BusinessException("Đơn hàng đã đóng.");
    }

    /// <summary>
    /// Bản chụp cấu hình mới nhất của đơn. Bản chụp không bao giờ bị sửa (điều chỉnh đơn ghi thêm bản mới) nên được nhớ đệm theo
    /// (mã bản chụp, thời điểm, độ dài) cho từng kết nối – tránh giải nén JSON lớn mỗi lần (màn Việc cần làm, tiến độ, báo cáo gọi rất nhiều lần).
    /// </summary>
    public OrderSnapshot LoadSnapshot(long orderId)
    {
        var key = Db.Query(c, "SELECT id,created_at,length(config_json) FROM order_snapshot WHERE order_id=$o ORDER BY id DESC LIMIT 1",
            r => (r.GetInt64(0), r.GetString(1), r.GetInt64(2)), null, ("$o", orderId)).FirstOrDefault();
        var cache = SnapCache.GetValue(c, _ => new());
        lock (cache)
            if (cache.TryGetValue(key, out var hit)) return hit;
        var snap = JsonSerializer.Deserialize<OrderSnapshot>((string)Db.Scalar(c, "SELECT config_json FROM order_snapshot WHERE id=$i", null, ("$i", key.Item1))!, Json)!;
        lock (cache) cache[key] = snap;
        return snap;
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<SqliteConnection, Dictionary<(long, string, long), OrderSnapshot>> SnapCache = new();

    /// <summary>Bỏ bộ nhớ đệm bản chụp của kết nối (sau khi phục hồi dữ liệu: nội dung thay toàn bộ).</summary>
    public static void ClearCache(SqliteConnection c) => SnapCache.Remove(c);

    /// <summary>Dòng đơn theo thứ tự lưới size; size có chủng loại đặt riêng số chiếc thì kèm số chiếc mọi chủng loại của size đó.</summary>
    public List<OrderLine> LoadLines(long orderId)
    {
        var custom = Db.Query(c, "SELECT default_size_code,variant_code,qty FROM order_variant_qty WHERE order_id=$o",
                r => (s: r.GetString(0), v: r.GetString(1), q: Db.D(r.GetString(2))), null, ("$o", orderId))
            .GroupBy(x => x.s).ToDictionary(g => g.Key, g => g.ToDictionary(x => x.v, x => x.q));
        var lines = Db.Query(c, @"SELECT l.default_size_code,l.sets_qty FROM order_line l JOIN ""order"" o ON o.id=l.order_id JOIN product p ON p.id=o.product_id
                      LEFT JOIN size_grid_item i ON i.grid_id=p.default_grid_id AND i.size_code=l.default_size_code
                      WHERE l.order_id=$o ORDER BY COALESCE(i.id, 1e18), l.id", r => new OrderLine(r.GetString(0), Db.D(r.GetString(1))), null, ("$o", orderId));
        if (custom.Count == 0) return lines;
        var vars = LoadSnapshot(orderId).Variants;
        return lines.Select(l => custom.TryGetValue(l.DefaultSize, out var m)
            ? l with { Pieces = vars.ToDictionary(v => v.Code, v => m.TryGetValue(v.Code, out var q) ? q : l.Sets * v.QtyPerSet) } : l).ToList();
    }

    /// <summary>Tính nhu cầu hoàn toàn từ snapshot: đổi BOM/cấu hình về sau không ảnh hưởng đơn cũ.</summary>
    public DemandResult CalculateDemand(long orderId) => Calculate(LoadSnapshot(orderId), LoadLines(orderId));

    /// <summary>Loại BOM (TO_CAT / SAN_XUAT / DONG_GOI) của từng BOM trong cấu hình đơn; cấu hình chụp từ bản cũ chưa ghi loại thì đọc từ danh mục BOM.</summary>
    public Dictionary<string, string?> BomTypes(OrderSnapshot snap) => snap.Boms.GroupBy(b => b.Id).ToDictionary(g => g.Key, g => g.First().Type ??
        Db.Scalar(c, "SELECT type FROM bom WHERE id=$i", null, ("$i", long.TryParse(g.Key, out var id) ? id : 0)) as string);

    public static DemandResult Calculate(OrderSnapshot snap, IReadOnlyList<OrderLine> lines)
    {
        // BOM Tổ cắt / Đóng gói không bắt buộc: chưa có phiên bản hiệu lực = không dùng
        snap = snap with { Boms = snap.Boms.Where(b => b.VersionId is not null || !IssueScopes.Optional(b.Type)).ToList() };
        var map = new SizeMap();
        foreach (var m in snap.Maps) map.Add(m.Variant, m.DefaultSize, m.VariantSize);
        // Size thêm vào lưới sau khi lập đơn (cấu hình đơn chụp trước đó chưa có): dùng đúng size của mã hàng (hệ thống không quy đổi size)
        foreach (var l in lines) foreach (var v in snap.Variants) if (map.Resolve(v.Code, l.DefaultSize) is null) map.Add(v.Code, l.DefaultSize, l.DefaultSize);
        var result = DemandCalculator.Calculate(lines,
            snap.Variants.Select(v => new VariantConfig(v.Code, v.QtyPerSet)), map,
            snap.Boms.Select(b => new Bom(b.Id, b.ScopeVariant, b.PerSet, b.Name)),
            snap.Boms.SelectMany(b => b.Lines.Select(l => new BomLine(b.Id, l.Material, l.Size, l.Usage, l.Waste, l.Variant, l.Part ?? ""))));
        var extra = GlobalBomIssues(snap).Select(m => new Issue(IssueKind.MissingBom, m)).ToList();
        return extra.Count == 0 ? result : result with { Issues = result.Issues.Concat(extra).ToList() };
    }

    /// <summary>
    /// Size nào thiếu dữ liệu BOM (tính riêng từng size, 1 bộ): size → các thông báo. Size không thiếu không có trong kết quả.
    /// Dùng để cảnh báo ngay khi nhập số lượng ở size đó (đơn hàng), không cảnh báo size không đặt.
    /// </summary>
    /// <summary>Đầu thông báo BOM không có phiên bản hiệu lực – tạo ở GlobalBomIssues, lọc ở MissingBySize.</summary>
    const string GlobalBomPrefix = "BOM '";

    public static Dictionary<string, List<string>> MissingBySize(OrderSnapshot snap, IEnumerable<string> sizes)
    {
        var res = new Dictionary<string, List<string>>();
        foreach (var s in sizes.Distinct())
        {
            var iss = Calculate(snap, new[] { new OrderLine(s, 1m) }).Issues.Where(i => i.Kind != IssueKind.InvalidData)
                .Select(i => i.Message).Where(m => !m.StartsWith(GlobalBomPrefix, StringComparison.Ordinal)).Distinct().ToList();
            if (iss.Count > 0) res[s] = Trim(iss);
        }
        return res;
    }

    /// <summary>
    /// UX-02 (mục 77): size → NPL khai theo size chưa có định mức ở size đó (tính 0) – vd. thun lưng / mác size khai S…2XL, đơn thêm XS.
    /// Không phải lỗi (mục 17), chỉ cảnh báo vàng ở Lập đơn, Điều chỉnh đơn, Kiểm tra đáp ứng, Cấp phát.
    /// </summary>
    public static Dictionary<string, List<string>> GapsBySize(OrderSnapshot snap, IEnumerable<string> sizes)
    {
        var res = new Dictionary<string, List<string>>();
        foreach (var s in sizes.Distinct())
        {
            var g = Calculate(snap, new[] { new OrderLine(s, 1m) }).Gaps.Select(x => x.Material).Distinct().ToList();
            if (g.Count > 0) res[s] = g;
        }
        return res;
    }

    /// <summary>Câu cảnh báo size thiếu định mức NPL theo size của một đơn (rỗng = không có).</summary>
    public static string GapText(IReadOnlyList<SizeGap> gaps) =>
        gaps.Count == 0 ? "" : string.Join(" · ", gaps.GroupBy(g => g.Size).Select(g => $"size {g.Key}: {string.Join(", ", g.Select(x => x.Material).Distinct())}")) +
            " chưa có định mức trong BOM – tính 0 ở size đó. Nếu size đó không dùng NPL này thì ghi 0 trong BOM để hết cảnh báo; nếu có dùng thì khai định mức trước khi cấp.";

    /// <summary>Bỏ thông báo chung "Chưa có định mức cho chủng loại …" khi đã có thông báo cụ thể theo BOM.</summary>
    public static List<string> Trim(List<string> msgs) =>
        msgs.Count > 1 && msgs.Any(m => !m.StartsWith(DemandCalculator.VariantGapPrefix, StringComparison.Ordinal)) ? msgs.Where(m => !m.StartsWith(DemandCalculator.VariantGapPrefix, StringComparison.Ordinal)).ToList() : msgs;

    /// <summary>Thông báo BOM không theo size (vd. BOM Sản xuất chưa có phiên bản hiệu lực).</summary>
    public static List<string> GlobalBomIssues(OrderSnapshot snap) =>
        snap.Boms.Where(b => b.VersionId is null && !IssueScopes.Optional(b.Type)).Select(b => $"{GlobalBomPrefix}{b.Name}' chưa có phiên bản hiệu lực tại ngày lập đơn").ToList();
}
