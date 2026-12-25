using Microsoft.Data.Sqlite;

namespace QuanLyNPL.Data;

/// <summary>Chủng loại của mã hàng trong đơn (SL trong 1 bộ).</summary>
public sealed record FgVariant(string Code, string Name, decimal QtyPerSet);

/// <summary>Một ô chủng loại × size của một nơi nhận: đã cấp NPL (phải nhập về), đã nhập thành phẩm, còn phải nhập.</summary>
public sealed record FgReceiptCell(string Variant, string Size, decimal Issued, decimal Received)
{
    public decimal Remaining => Issued - Received;
}

/// <summary>Nơi nhận NPL của đơn là nguồn nhập thành phẩm: đã cấp / đã nhập (tổng số chiếc các chủng loại).</summary>
public sealed record FgSource(long PlaceId, string Place, decimal Issued, decimal Received)
{
    public decimal Remaining => Issued - Received;
}

public sealed record FgLineInput(string Variant, string Size, decimal Qty);

/// <summary>Một dòng khai báo / xác nhận đóng: loại, dãy số (1-20 hoặc 1,4,9), size, số bộ mỗi thùng (null = không kiểm số bộ khi xác nhận).</summary>
public sealed record FgPackRow(string Kind, string Numbers, string Size, decimal? Sets);

/// <summary>Một dòng xuất: loại, size, dãy số thùng / kiện.</summary>
public sealed record FgShipRow(string Kind, string Size, string Numbers);

/// <summary>Tình hình dãy số của một loại: đã khai báo, đã đóng, chưa đóng, đã xuất.</summary>
public sealed record FgPackCount(string Kind, IReadOnlyList<int> Declared, IReadOnlyList<int> Packed, IReadOnlyList<int> Pending, IReadOnlyList<int> Shipped)
{
    public string Text => $"{FinishedGoodsService.KindLabel(Kind)}: khai báo {Declared.Count} ({FinishedGoodsService.Ranges(Declared)}) · đã đóng {Packed.Count}"
        + (Packed.Count > 0 ? $" ({FinishedGoodsService.Ranges(Packed)})" : "") + $" · còn phải đóng {Pending.Count}" + (Pending.Count > 0 ? $" ({FinishedGoodsService.Ranges(Pending)})" : "")
        + (Shipped.Count > 0 ? $" · đã xuất {Shipped.Count}" : "");
}
public sealed record FgSizeSets(string Size, decimal Sets);

public sealed record FgDocRow(long Id, string Type, string DocNo, long OrderId, string OrderNo, string Product, string Place, DateTime CreatedAt,
    string? Note, string? Reason, DateTime? CancelledAt, string? CancelReason, decimal Qty, int Packs)
{
    public bool Cancelled => CancelledAt is not null;
}

/// <summary>Một thùng / kiện: số thứ tự trong dãy của đơn, quy cách size × số bộ, đã đóng chưa, đã xuất bằng phiếu nào.</summary>
public sealed record FgPack(long Id, long OrderId, string Kind, int No, IReadOnlyList<FgSizeSets> Lines, DateTime? PackedAt, string? PackReason, string? OutDocNo)
{
    public decimal Sets => Lines.Sum(l => l.Sets);
    public string KindLabel => FinishedGoodsService.KindLabel(Kind);
    public string Status => OutDocNo is not null ? "Đã xuất" : PackedAt is not null ? "Đã đóng" : "Chưa đóng";
    public string SizesText => string.Join(" + ", Lines.Select(l => $"{l.Size} × {AuditLog.N(l.Sets)}"));
}

/// <summary>Tồn theo size của một đơn: số chiếc từng chủng loại còn trong kho (chưa đóng thùng), số bộ đồng bộ, số bộ đã đóng còn trong kho.</summary>
public sealed record FgSizeStock(string Size, decimal OrderedSets, IReadOnlyDictionary<string, decimal> Pieces, decimal Synced, decimal Packed, decimal Shipped,
    decimal ReceivedSynced, decimal? PackagingSets, decimal PackedTotal)
{
    /// <summary>Chủng loại đang làm size này không đồng bộ được (ít nhất).</summary>
    public string Limiting { get; init; } = "";
}

/// <summary>Tiến độ đóng gói của một đơn (đơn vị: bộ).</summary>
public sealed record FgProgress(long OrderId, string OrderNo, string Customer, string Product, DateTime? Due, decimal Ordered,
    decimal Issued, decimal Received, decimal Packed, decimal Shipped, decimal PacksDeclared, decimal PacksPacked, decimal PacksShipped,
    IReadOnlyList<string> Problems, string Severity);

/// <summary>Bản Lite: nhập thành phẩm vượt số lượng đơn – cần lý do + PIN quản lý.</summary>
public sealed class FgOverOrderException(string message) : BusinessException(message);

/// <summary>Đóng thùng khi NPL đóng gói đã cấp không đủ: cần lý do + PIN.</summary>
public sealed class PackagingShortException(string message) : BusinessException(message);

/// <summary>Đóng đơn khi kho thành phẩm còn hàng chưa xuất: cần quản lý duyệt (lý do + PIN).</summary>
public sealed class FgStockOnCloseException(string message) : BusinessException(message);

/// <summary>
/// Kho thành phẩm (đóng gói):
/// 1. Nhập từ nơi nhận NPL theo chủng loại × size; lũy kế không vượt số đã cấp NPL cho nơi đó (khâu Sản xuất, không có thì khâu Cắt).
/// 2. Tồn đồng bộ: theo đơn + size, min(số chiếc chủng loại ÷ SL trong 1 bộ).
/// 3. Thùng / kiện: khai báo trước dãy số và quy cách size; xác nhận đã đóng từng số (trừ tồn đồng bộ, kiểm tra NPL đóng gói đã cấp).
/// 4. Xuất theo thùng / kiện đã đóng; xuất lẻ bộ chưa đóng thùng là ngoại lệ (lý do + PIN).
/// Đơn vị số lượng: chiếc (chủng loại) và bộ (đồng bộ / thùng); size là size của mã hàng.
/// </summary>
public sealed class FinishedGoodsService(SqliteConnection c, OrderService orders, IssueService issue)
{
    /// <summary>
    /// Bản Lite – kho thành phẩm độc lập (không có kho NPL): giới hạn nhập = số lượng đơn theo chủng loại × size cho cả đơn (mọi nơi giao),
    /// nhập vượt cần lý do + PIN; size hoạt động = size có số lượng đơn; không kiểm NPL đóng gói.
    /// </summary>
    public bool Standalone { get; set; }

    public const string Thung = "THUNG", Kien = "KIEN";
    public static string KindLabel(string k) => k == Kien ? "Kiện" : "Thùng";

    // ---------------- Danh mục của đơn ----------------

    public List<FgVariant> Variants(long orderId)
    {
        var names = Db.Query(c, "SELECT v.code,v.name FROM variant v JOIN \"order\" o ON o.product_id=v.product_id WHERE o.id=$o", r => (r.GetString(0), r.GetString(1)), null, ("$o", orderId))
            .ToDictionary(x => x.Item1, x => x.Item2);
        return orders.LoadSnapshot(orderId).Variants.Select(v => new FgVariant(v.Code, names.GetValueOrDefault(v.Code, v.Code), v.QtyPerSet)).ToList();
    }

    /// <summary>Size của đơn theo thứ tự lưới size, kèm số bộ đơn.</summary>
    public List<FgSizeSets> Sizes(long orderId) => orders.LoadLines(orderId).Select(l => new FgSizeSets(l.DefaultSize, l.Sets)).ToList();

    /// <summary>Số chiếc đơn đặt của từng chủng loại × size (số bộ × SL/bộ, hoặc số chiếc đặt riêng).</summary>
    public Dictionary<(string v, string s), decimal> OrderedPieces(long orderId)
    {
        var vars = Variants(orderId);
        return orders.LoadLines(orderId).SelectMany(l => vars.Select(v => (k: (v.Code, l.DefaultSize), q: l.PiecesOf(v.Code, v.QtyPerSet))))
            .GroupBy(x => x.k).ToDictionary(g => g.Key, g => g.Sum(x => x.q));
    }

    /// <summary>Size riêng của chủng loại (bảng quy đổi) khi khác size mã hàng, vd. "32"; trùng thì "".</summary>
    public Dictionary<(string variant, string size), string> VariantSizes(long orderId) =>
        orders.LoadSnapshot(orderId).Maps.Where(m => m.VariantSize != m.DefaultSize).ToDictionary(m => (m.Variant, m.DefaultSize), m => m.VariantSize);

    // ---------------- Nhập thành phẩm ----------------

    Dictionary<(long place, string v, string s), decimal> ReceivedByPlace(long orderId, SqliteTransaction? tx = null) =>
        Db.Query(c, @"SELECT COALESCE(d.place_id,0),l.variant_code,l.size_code,l.qty FROM fg_line l JOIN fg_doc d ON d.id=l.doc_id
                      WHERE d.order_id=$o AND d.type='IN' AND d.cancelled_at IS NULL",
                r => (p: r.GetInt64(0), v: r.GetString(1), s: r.GetString(2), q: Db.D(r.GetString(3))), tx, ("$o", orderId))
            .GroupBy(x => (x.p, x.v, x.s)).ToDictionary(g => g.Key, g => g.Sum(x => x.q));

    /// <summary>
    /// Nơi nhận NPL là nguồn thành phẩm của đơn (đã cấp NPL khâu ra thành phẩm), kèm đã nhập / còn phải nhập.
    /// Bản Lite: các nơi đã giao thành phẩm cho đơn (Issued = 0, chỉ có đã nhập).
    /// </summary>
    public List<FgSource> Sources(long orderId)
    {
        if (Standalone)
            return ReceivedByPlace(orderId).GroupBy(kv => kv.Key.place)
                .Select(g => new FgSource(g.Key, Db.Scalar(c, "SELECT name FROM place WHERE id=$p", null, ("$p", g.Key)) as string ?? "(không ghi nơi giao)", 0, g.Sum(kv => kv.Value)))
                .OrderBy(s => s.Place, StringComparer.CurrentCulture).ToList();
        var iss = issue.ProductionIssued(orderId);
        var rec = ReceivedByPlace(orderId);
        return iss.GroupBy(x => (x.PlaceId, x.Place))
            .Select(g => new FgSource(g.Key.PlaceId, g.Key.Place, g.Sum(x => x.Qty), rec.Where(kv => kv.Key.place == g.Key.PlaceId).Sum(kv => kv.Value)))
            .OrderBy(s => s.Place, StringComparer.CurrentCulture).ToList();
    }

    /// <summary>
    /// Lưới nhập của một nơi nhận: chủng loại × size với số đã cấp và đã nhập.
    /// Bản Lite: Issued = số lượng đơn, Received = đã nhập của cả đơn (mọi nơi giao) – giới hạn theo đơn.
    /// </summary>
    public List<FgReceiptCell> ReceiptCells(long orderId, long? placeId)
    {
        if (Standalone)
        {
            var ord = OrderedPieces(orderId); var all = Received(orderId);
            var zs = Sizes(orderId).Select(s => s.Size).ToList();
            return Variants(orderId).SelectMany(v => zs.Select(z => new FgReceiptCell(v.Code, z, ord.GetValueOrDefault((v.Code, z)), all.GetValueOrDefault((v.Code, z)))))
                .Where(x => x.Issued > 0 || x.Received > 0).ToList();
        }
        var iss = issue.ProductionIssued(orderId).Where(x => x.PlaceId == placeId).ToDictionary(x => (x.Variant, x.Size), x => x.Qty);
        var rec = ReceivedByPlace(orderId);
        var sizes = Sizes(orderId).Select(s => s.Size).ToList();
        return Variants(orderId).SelectMany(v => sizes.Select(s => new FgReceiptCell(v.Code, s, iss.GetValueOrDefault((v.Code, s)), rec.GetValueOrDefault((placeId ?? 0, v.Code, s)))))
            .Where(x => x.Issued > 0 || x.Received > 0).ToList();
    }

    /// <summary>
    /// Phiếu nhập thành phẩm (ghi sổ luôn). Lũy kế từng chủng loại × size không vượt số đã cấp NPL cho nơi đó.
    /// Bản Lite: không vượt số lượng đơn của cả đơn; vượt thì phải có <paramref name="overReason"/> (giao diện hỏi PIN quản lý).
    /// </summary>
    public long Receive(long orderId, long? placeId, IEnumerable<FgLineInput> lines, string docNo, string? note = null, string? overReason = null)
    {
        RequireOpen(orderId);
        var list = lines.Where(l => l.Qty != 0).ToList();
        if (list.Count == 0) throw new BusinessException("Chưa nhập số lượng thành phẩm.");
        if (list.Any(l => l.Qty < 0)) throw new BusinessException("Số lượng nhập phải lớn hơn 0.");
        if (list.Any(l => l.Qty != Math.Floor(l.Qty))) throw new BusinessException("Số lượng thành phẩm là số chiếc nguyên.");
        if (list.GroupBy(l => (l.Variant, l.Size)).Any(g => g.Count() > 1)) throw new BusinessException("Một chủng loại / size chỉ nhập một dòng trên phiếu.");
        if (Standalone) return ReceiveStandalone(orderId, placeId, list, docNo, note, overReason);
        if (placeId is null) throw new BusinessException("Chọn nơi xuất (nơi đã nhận NPL của đơn).");
        // chủng loại / size phải thuộc đơn (kể cả khi được duyệt vượt)
        var vars = Variants(orderId).Select(v => v.Code).ToHashSet(); var sizes = Sizes(orderId).Select(z => z.Size).ToHashSet();
        if (list.FirstOrDefault(l => !vars.Contains(l.Variant) || !sizes.Contains(l.Size)) is { } bad) throw new BusinessException($"{bad.Variant} size {bad.Size} không thuộc đơn.");
        var cells = ReceiptCells(orderId, placeId).ToDictionary(x => (x.Variant, x.Size));
        var why = string.IsNullOrWhiteSpace(overReason) ? null : overReason.Trim();
        // 12/2026: không chặn cứng nữa – nơi chưa nhận NPL của đơn (làm hộ, gia công) hoặc nộp vượt số NPL đã cấp: quản lý duyệt (lý do + PIN)
        if (cells.Count == 0)
        {
            if (why is null) throw new FgOverOrderException("Nơi này chưa được cấp NPL (khâu Sản xuất / Cắt) cho đơn. Nhập thành phẩm từ nguồn khác (làm hộ, gia công…) cần quản lý duyệt.");
            return Insert("IN", orderId, placeId, docNo, note, "Nhập từ nguồn chưa nhận NPL của đơn: " + why, list);
        }
        var over = list.Where(l => l.Qty > (cells.TryGetValue((l.Variant, l.Size), out var x) ? x.Remaining : 0)).ToList();
        if (over.Count > 0 && why is null)
            throw new FgOverOrderException("Nhập vượt số đã cấp NPL cho nơi này:\n" + string.Join("\n", over.Select(l =>
            {
                var x = cells.GetValueOrDefault((l.Variant, l.Size));
                return $"  {l.Variant} size {l.Size}: nhập {AuditLog.N(l.Qty)}, còn được nhập {AuditLog.N(Math.Max(0, x?.Remaining ?? 0))} (đã cấp {AuditLog.N(x?.Issued ?? 0)}, đã nhập {AuditLog.N(x?.Received ?? 0)})";
            })));
        return Insert("IN", orderId, placeId, docNo, note, over.Count > 0 ? "Nhập vượt số NPL đã cấp: " + why : null, list);
    }

    long ReceiveStandalone(long orderId, long? placeId, List<FgLineInput> list, string docNo, string? note, string? overReason)
    {
        var vars = Variants(orderId).Select(v => v.Code).ToHashSet();
        var sizes = Sizes(orderId).Select(s => s.Size).ToHashSet();
        if (list.FirstOrDefault(l => !vars.Contains(l.Variant) || !sizes.Contains(l.Size)) is { } bad) throw new BusinessException($"{bad.Variant} size {bad.Size} không thuộc đơn.");
        var cells = ReceiptCells(orderId, placeId).ToDictionary(x => (x.Variant, x.Size));
        var over = list.Where(l => l.Qty > (cells.TryGetValue((l.Variant, l.Size), out var x) ? x.Remaining : 0)).ToList();
        if (over.Count > 0 && string.IsNullOrWhiteSpace(overReason))
            throw new FgOverOrderException("Nhập vượt số lượng đơn:\n" + string.Join("\n", over.Select(l =>
            {
                var x = cells.GetValueOrDefault((l.Variant, l.Size));
                return $"  {l.Variant} size {l.Size}: nhập {AuditLog.N(l.Qty)}, đơn {AuditLog.N(x?.Issued ?? 0)}, đã nhập {AuditLog.N(x?.Received ?? 0)}, còn {AuditLog.N(Math.Max(0, x?.Remaining ?? 0))}";
            })));
        var why = over.Count > 0 ? "Nhập vượt đơn: " + overReason!.Trim() : null;
        return Insert("IN", orderId, placeId, docNo, note, why, list);
    }

    long Insert(string type, long orderId, long? placeId, string docNo, string? note, string? reason, IReadOnlyList<FgLineInput> lines, SqliteTransaction? outer = null, long? customerId = null)
    {
        if (string.IsNullOrWhiteSpace(docNo)) throw new BusinessException("Chưa có số phiếu.");
        if (Db.Scalar(c, "SELECT COUNT(*) FROM fg_doc WHERE doc_no=$n", outer, ("$n", docNo.Trim())) is long n && n > 0) throw new BusinessException($"Số phiếu {docNo} đã có.");
        using var tx = Db.Begin(c);
        var id = Db.Insert(c, "INSERT INTO fg_doc(type,doc_no,order_id,place_id,customer_id,note,reason,created_at) VALUES($t,$n,$o,$p,$cu,$note,$r,$at)", tx,
            ("$t", type), ("$cu", customerId), ("$n", docNo.Trim()), ("$o", orderId), ("$p", placeId), ("$note", string.IsNullOrWhiteSpace(note) ? null : note.Trim()),
            ("$r", string.IsNullOrWhiteSpace(reason) ? null : reason.Trim()), ("$at", Db.Date(DateTime.Now)));
        foreach (var l in lines)
            Db.Exec(c, "INSERT INTO fg_line(doc_id,variant_code,size_code,qty) VALUES($d,$v,$s,$q)", tx, ("$d", id), ("$v", l.Variant), ("$s", l.Size), ("$q", Db.D(l.Qty)));
        AuditLog.Write(c, "fg_doc", type == "IN" ? (reason is not null ? "Nhập thành phẩm vượt đơn" : "Nhập thành phẩm") : "Xuất thành phẩm", docNo.Trim(), null,
            string.Join("; ", lines.Select(l => $"{l.Variant} {l.Size}: {AuditLog.N(l.Qty)}")), reason, id, tx);
        tx.Commit();
        return id;
    }

    void RequireOpen(long orderId)
    {
        var st = Db.Scalar(c, "SELECT status FROM \"order\" WHERE id=$o", null, ("$o", orderId)) as string ?? throw new BusinessException("Không tìm thấy đơn hàng.");
        if (st != "OPEN") throw new BusinessException("Đơn đã đóng – mở lại đơn để nhập / đóng thùng / xuất thành phẩm.");
    }

    // ---------------- Tồn ----------------

    /// <summary>Số chiếc từng chủng loại × size đã nhập (phiếu chưa hủy) – công khai cho bảng tiến độ của đơn.</summary>
    public Dictionary<(string v, string s), decimal> ReceivedPieces(long orderId) => Received(orderId);

    /// <summary>Số chiếc từng chủng loại × size đã nhập (phiếu chưa hủy).</summary>
    Dictionary<(string v, string s), decimal> Received(long orderId) =>
        ReceivedByPlace(orderId).GroupBy(kv => (kv.Key.v, kv.Key.s)).ToDictionary(g => g.Key, g => g.Sum(kv => kv.Value));

    /// <summary>Số bộ đã rời tồn đồng bộ theo size: đã đóng thùng / kiện + xuất lẻ (phiếu xuất chưa hủy).</summary>
    (Dictionary<string, decimal> packed, Dictionary<string, decimal> loose, Dictionary<string, decimal> shipped) Used(long orderId)
    {
        var packs = Packs(orderId);
        var packed = packs.Where(p => p.PackedAt is not null).SelectMany(p => p.Lines).GroupBy(l => l.Size).ToDictionary(g => g.Key, g => g.Sum(l => l.Sets));
        var shippedPacks = packs.Where(p => p.OutDocNo is not null).SelectMany(p => p.Lines).GroupBy(l => l.Size).ToDictionary(g => g.Key, g => g.Sum(l => l.Sets));
        var loose = Db.Query(c, @"SELECT l.size_code,l.qty FROM fg_line l JOIN fg_doc d ON d.id=l.doc_id WHERE d.order_id=$o AND d.type='OUT' AND d.cancelled_at IS NULL",
                r => (r.GetString(0), Db.D(r.GetString(1))), null, ("$o", orderId))
            .GroupBy(x => x.Item1).ToDictionary(g => g.Key, g => g.Sum(x => x.Item2));
        var shipped = shippedPacks.Keys.Union(loose.Keys).ToDictionary(k => k, k => shippedPacks.GetValueOrDefault(k) + loose.GetValueOrDefault(k));
        return (packed, loose, shipped);
    }

    static decimal Sets(decimal pieces, decimal qps) => qps <= 0 ? 0 : Math.Floor(pieces / qps);

    /// <summary>Tồn theo size của đơn: chiếc từng chủng loại (chưa đóng thùng), bộ đồng bộ, bộ đã đóng còn trong kho, đã xuất.</summary>
    public List<FgSizeStock> SizeStock(long orderId)
    {
        var vars = Variants(orderId);
        var rec = Received(orderId);
        var (packed, loose, shipped) = Used(orderId);
        var pkg = Standalone ? null : issue.PackagingIssuedSets(orderId);
        var packs = Packs(orderId);
        return Sizes(orderId).Select(s =>
        {
            var used = packed.GetValueOrDefault(s.Size) + loose.GetValueOrDefault(s.Size);
            var pieces = vars.ToDictionary(v => v.Code, v => rec.GetValueOrDefault((v.Code, s.Size)) - used * v.QtyPerSet);
            var synced = vars.Count == 0 ? 0 : vars.Min(v => Sets(pieces[v.Code], v.QtyPerSet));
            var receivedSynced = vars.Count == 0 ? 0 : vars.Min(v => Sets(rec.GetValueOrDefault((v.Code, s.Size)), v.QtyPerSet));
            var lim = vars.Count < 2 ? "" : string.Join(", ", vars.Where(v => Sets(pieces[v.Code], v.QtyPerSet) == synced && vars.Any(o => Sets(pieces[o.Code], o.QtyPerSet) > synced)).Select(v => v.Code));
            var packedInStock = packs.Where(p => p.PackedAt is not null && p.OutDocNo is null).SelectMany(p => p.Lines).Where(l => l.Size == s.Size).Sum(l => l.Sets);
            return new FgSizeStock(s.Size, s.Sets, pieces, Math.Max(0, synced), packedInStock, shipped.GetValueOrDefault(s.Size), receivedSynced,
                pkg?.GetValueOrDefault(s.Size), packed.GetValueOrDefault(s.Size)) { Limiting = lim };
        }).ToList();
    }

    // ---------------- Thùng / kiện ----------------

    public List<FgPack> Packs(long orderId)
    {
        var lines = Db.Query(c, @"SELECT l.pack_id,l.size_code,l.sets FROM fg_pack_line l JOIN fg_pack p ON p.id=l.pack_id WHERE p.order_id=$o",
                r => (id: r.GetInt64(0), s: r.GetString(1), q: Db.D(r.GetString(2))), null, ("$o", orderId))
            .GroupBy(x => x.id).ToDictionary(g => g.Key, g => g.Select(x => (x.s, x.q)).ToList());
        var order = Sizes(orderId).Select((s, i) => (s.Size, i)).ToDictionary(x => x.Size, x => x.i);
        return Db.Query(c, @"SELECT p.id,p.kind,p.no,p.packed_at,p.pack_reason,CASE WHEN d.cancelled_at IS NULL THEN d.doc_no END FROM fg_pack p
                             LEFT JOIN fg_doc d ON d.id=p.out_doc_id WHERE p.order_id=$o ORDER BY p.kind DESC,p.no",
            r => new FgPack(r.GetInt64(0), orderId, r.GetString(1), r.GetInt32(2),
                lines.GetValueOrDefault(r.GetInt64(0), new()).OrderBy(x => order.GetValueOrDefault(x.s, 999)).Select(x => new FgSizeSets(x.s, x.q)).ToList(),
                r.IsDBNull(3) ? null : Db.Date(r.GetString(3)), r.IsDBNull(4) ? null : r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5)),
            null, ("$o", orderId));
    }

    /// <summary>"1-20, 25, 30-32" → các số. Dãy ngược, số ≤ 0 hoặc quá 100.000 số bị từ chối.</summary>
    public static List<int> ParseNumbers(string? text)
    {
        var res = new SortedSet<int>();
        foreach (var part in (text ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var ab = part.Split(new[] { '-', '–', '—' }, StringSplitOptions.RemoveEmptyEntries);
            if (ab.Length is < 1 or > 2 || !int.TryParse(ab[0], out var a) || (ab.Length == 2 ? !int.TryParse(ab[1], out var b0) : false))
                throw new BusinessException($"Số thùng / kiện không hợp lệ: \"{part}\" (ví dụ: 1-20, 25, 30-32).");
            var b = ab.Length == 2 ? int.Parse(ab[1]) : a;
            if (a <= 0 || b < a) throw new BusinessException($"Dãy số không hợp lệ: \"{part}\".");
            if (b - a > 100000 || res.Count > 100000) throw new BusinessException("Dãy số quá dài.");
            for (var i = a; i <= b; i++) res.Add(i);
        }
        if (res.Count == 0) throw new BusinessException("Chưa nhập số thùng / kiện.");
        return res.ToList();
    }

    /// <summary>"1-20, 25" – gọn dãy số liên tiếp.</summary>
    public static string Ranges(IEnumerable<int> nums)
    {
        var l = nums.Distinct().OrderBy(x => x).ToList(); var parts = new List<string>();
        for (var i = 0; i < l.Count;)
        {
            var j = i; while (j + 1 < l.Count && l[j + 1] == l[j] + 1) j++;
            parts.Add(j == i ? l[i].ToString() : $"{l[i]}-{l[j]}"); i = j + 1;
        }
        return string.Join(", ", parts);
    }

    /// <summary>Khách hàng của đơn – nơi nhận của phiếu xuất thành phẩm.</summary>
    public long CustomerOf(long orderId) => Db.Scalar(c, "SELECT p.customer_id FROM \"order\" o JOIN product p ON p.id=o.product_id WHERE o.id=$o", null, ("$o", orderId)) as long?
        ?? throw new BusinessException("Không tìm thấy đơn hàng.");

    public string CustomerName(long orderId) => Db.Query(c, "SELECT k.code||' – '||k.name FROM \"order\" o JOIN product p ON p.id=o.product_id JOIN customer k ON k.id=p.customer_id WHERE o.id=$o",
        r => r.GetString(0), null, ("$o", orderId)).FirstOrDefault() ?? "";

    /// <summary>Size đang hoạt động của đơn: có số bộ đơn và kho NPL đã cấp (khâu ra thành phẩm) cho size đó; theo thứ tự lưới size.</summary>
    public List<string> ActiveSizes(long orderId)
    {
        if (Standalone)
        {
            var ord = OrderedPieces(orderId);
            return Sizes(orderId).Where(s => s.Sets > 0 || ord.Any(kv => kv.Key.s == s.Size && kv.Value > 0)).Select(s => s.Size).ToList();
        }
        var issued = issue.ProductionIssued(orderId).Where(x => x.Qty > 0).Select(x => x.Size).ToHashSet();
        // thành phẩm đã vào kho (kể cả nhập từ nguồn khác có lý do – mục 68) thì size đó đóng thùng / xuất được dù kho NPL chưa cấp
        issued.UnionWith(Received(orderId).Where(kv => kv.Value > 0).Select(kv => kv.Key.s));
        return Sizes(orderId).Where(s => s.Sets > 0 && issued.Contains(s.Size)).Select(s => s.Size).ToList();
    }

    /// <summary>Gom các dòng (loại, dãy số, size, số bộ) thành quy cách từng thùng / kiện. Cùng số trên nhiều dòng = thùng nhiều size.</summary>
    static Dictionary<(string kind, int no), List<FgSizeSets>> Specs(IEnumerable<FgPackRow> rows, bool needSets)
    {
        var res = new Dictionary<(string, int), List<FgSizeSets>>();
        var i = 0;
        foreach (var r in rows)
        {
            i++;
            if (r.Kind is not (Thung or Kien)) throw new BusinessException($"Dòng {i}: loại phải là Thùng hoặc Kiện.");
            if (string.IsNullOrWhiteSpace(r.Size)) throw new BusinessException($"Dòng {i}: chưa chọn size.");
            if (needSets && r.Sets is null) throw new BusinessException($"Dòng {i}: chưa nhập số bộ mỗi {KindLabel(r.Kind).ToLowerInvariant()}.");
            if (r.Sets is decimal q && (q <= 0 || q != Math.Floor(q))) throw new BusinessException($"Dòng {i}: số bộ phải là số nguyên dương.");
            List<int> nums;
            try { nums = ParseNumbers(r.Numbers); } catch (BusinessException ex) { throw new BusinessException($"Dòng {i}: {ex.Message}"); }
            foreach (var n in nums)
            {
                if (!res.TryGetValue((r.Kind, n), out var l)) res[(r.Kind, n)] = l = new();
                if (l.Any(x => x.Size == r.Size)) throw new BusinessException($"{KindLabel(r.Kind)} số {n}: size {r.Size} có ở hai dòng.");
                l.Add(new FgSizeSets(r.Size, r.Sets ?? 0));
            }
        }
        if (res.Count == 0) throw new BusinessException("Chưa có dòng nào.");
        return res;
    }

    /// <summary>
    /// Khai báo nhiều dòng: mỗi dòng một loại, một dãy số, một size, số bộ mỗi thùng. Cùng số thùng ở nhiều dòng = thùng nhiều size.
    /// Size phải là size đang hoạt động của đơn; số đã khai báo bị từ chối.
    /// </summary>
    public int DeclareRows(long orderId, IEnumerable<FgPackRow> rows)
    {
        RequireOpen(orderId);
        var specs = Specs(rows, true);
        var active = ActiveSizes(orderId).ToHashSet();
        var all = Sizes(orderId).Select(s => s.Size).ToHashSet();
        if (specs.Values.SelectMany(l => l).FirstOrDefault(l => !active.Contains(l.Size)) is { } bad)
            throw new BusinessException(!all.Contains(bad.Size) ? $"Size {bad.Size} không có trong đơn." :
                Standalone ? $"Size {bad.Size} không có số lượng trong đơn." : $"Size {bad.Size} chưa cấp NPL Sản xuất (hoặc Cắt) và chưa nhập thành phẩm – chưa khai báo thùng được.");
        var exist = Packs(orderId).Select(p => (p.Kind, p.No)).ToHashSet();
        var dup = specs.Keys.Where(exist.Contains).ToList();
        if (dup.Count > 0) throw new BusinessException("Đã khai báo: " + string.Join("; ", dup.GroupBy(k => k.kind).Select(g => $"{KindLabel(g.Key)} số {Ranges(g.Select(k => k.no))}")));
        RequireWithinOrder(orderId, specs.Values.SelectMany(l => l));
        using var tx = Db.Begin(c);
        foreach (var ((kind, n), lines) in specs)
        {
            var id = Db.Insert(c, "INSERT INTO fg_pack(order_id,kind,no) VALUES($o,$k,$n)", tx, ("$o", orderId), ("$k", kind), ("$n", n));
            foreach (var l in lines) Db.Exec(c, "INSERT INTO fg_pack_line(pack_id,size_code,sets) VALUES($p,$s,$q)", tx, ("$p", id), ("$s", l.Size), ("$q", Db.D(l.Sets)));
        }
        AuditLog.Write(c, "order", "Khai báo thùng / kiện", OrderNo(orderId, tx), null,
            string.Join("; ", specs.GroupBy(kv => (kv.Key.kind, spec: string.Join(" + ", kv.Value.Select(l => $"{l.Size} × {AuditLog.N(l.Sets)}"))))
                .Select(g => $"{KindLabel(g.Key.kind)} {Ranges(g.Select(kv => kv.Key.no))}: {g.Key.spec}")), null, orderId, tx);
        tx.Commit();
        return specs.Count;
    }

    /// <summary>Tình hình dãy số theo loại: khai báo / đã đóng / còn phải đóng / đã xuất.</summary>
    public List<FgPackCount> PackCounts(long orderId) =>
        Packs(orderId).GroupBy(p => p.Kind).OrderByDescending(g => g.Key)
            .Select(g => new FgPackCount(g.Key, g.Select(p => p.No).ToList(), g.Where(p => p.PackedAt is not null).Select(p => p.No).ToList(),
                g.Where(p => p.PackedAt is null).Select(p => p.No).ToList(), g.Where(p => p.OutDocNo is not null).Select(p => p.No).ToList())).ToList();

    /// <summary>
    /// Xác nhận đã đóng theo dòng (loại, số thùng, size, số bộ – số bộ bỏ trống thì chỉ kiểm size).
    /// Chặn: số chưa khai báo (đóng quá số thùng đã khai), số đã đóng, size / số bộ khác quy cách đã khai của số đó.
    /// </summary>
    public int ConfirmRows(long orderId, IEnumerable<FgPackRow> rows, string? reason = null)
    {
        RequireOpen(orderId);
        var specs = Specs(rows, false);
        var packs = Packs(orderId).ToDictionary(p => (p.Kind, p.No));
        var over = specs.Keys.Where(k => !packs.ContainsKey(k)).ToList();
        if (over.Count > 0)
            throw new BusinessException("Đóng quá số đã khai báo: " + string.Join("; ", over.GroupBy(k => k.kind).Select(g =>
            {
                var decl = packs.Keys.Where(k => k.Kind == g.Key).Select(k => k.No).ToList();
                return $"{KindLabel(g.Key)} số {Ranges(g.Select(k => k.no))} chưa khai báo (đã khai {(decl.Count == 0 ? "chưa có số nào" : Ranges(decl))})";
            })));
        var wrong = new List<string>();
        foreach (var ((kind, n), lines) in specs)
        {
            var p = packs[(kind, n)];
            var decl = p.Lines.ToDictionary(l => l.Size, l => l.Sets);
            var miss = decl.Keys.Where(z => lines.All(l => l.Size != z)).ToList();
            var extra = lines.Where(l => !decl.ContainsKey(l.Size)).ToList();
            var qty = lines.Where(l => l.Sets > 0 && decl.TryGetValue(l.Size, out var q) && q != l.Sets).ToList();
            if (miss.Count + extra.Count + qty.Count == 0) continue;
            wrong.Add($"  {KindLabel(kind)} {n}: khai báo {p.SizesText}; xác nhận " + string.Join(" + ", lines.Select(l => l.Sets > 0 ? $"{l.Size} × {AuditLog.N(l.Sets)}" : l.Size)));
        }
        if (wrong.Count > 0) throw new BusinessException("Đóng sai quy cách đã khai báo (size / số bộ):\n" + string.Join("\n", wrong.Take(20)) + (wrong.Count > 20 ? $"\n  … và {wrong.Count - 20} số khác" : ""));
        return ConfirmPacks(orderId, specs.Keys.Select(k => packs[k]).ToList(), reason);
    }

    /// <summary>Chặn khai báo làm tổng số bộ đã khai báo của một size vượt số bộ đơn.</summary>
    void RequireWithinOrder(long orderId, IEnumerable<FgSizeSets> adding)
    {
        var ordered = Sizes(orderId).ToDictionary(s => s.Size, s => s.Sets);
        var have = Packs(orderId).SelectMany(p => p.Lines).GroupBy(l => l.Size).ToDictionary(g => g.Key, g => g.Sum(l => l.Sets));
        var over = adding.GroupBy(l => l.Size).Select(g => (size: g.Key, add: g.Sum(l => l.Sets)))
            .Where(x => have.GetValueOrDefault(x.size) + x.add > ordered.GetValueOrDefault(x.size)).ToList();
        if (over.Count > 0)
            throw new BusinessException("Khai báo vượt số bộ đơn:\n" + string.Join("\n", over.Select(x =>
                $"  Size {x.size}: đơn {AuditLog.N(ordered.GetValueOrDefault(x.size))} bộ, đã khai báo {AuditLog.N(have.GetValueOrDefault(x.size))}, khai thêm {AuditLog.N(x.add)} → còn khai được {AuditLog.N(Math.Max(0, ordered.GetValueOrDefault(x.size) - have.GetValueOrDefault(x.size)))}")));
    }

    /// <summary>Xóa khai báo thùng / kiện chưa đóng (khai báo nhầm).</summary>
    public int DeletePacks(long orderId, string kind, string numbers)
    {
        var nums = ParseNumbers(numbers).ToHashSet();
        var packs = Packs(orderId).Where(p => p.Kind == kind && nums.Contains(p.No)).ToList();
        if (packs.Count == 0) throw new BusinessException($"Không có {KindLabel(kind).ToLowerInvariant()} số {Ranges(nums)}.");
        var done = packs.Where(p => p.PackedAt is not null).ToList();
        if (done.Count > 0) throw new BusinessException($"{KindLabel(kind)} số {Ranges(done.Select(p => p.No))} đã đóng – bỏ xác nhận đóng trước khi xóa khai báo.");
        using var tx = Db.Begin(c);
        foreach (var p in packs)
        {
            Db.Exec(c, "DELETE FROM fg_pack_line WHERE pack_id=$p", tx, ("$p", p.Id));
            Db.Exec(c, "DELETE FROM fg_pack WHERE id=$p", tx, ("$p", p.Id));
        }
        AuditLog.Write(c, "order", "Xóa khai báo " + KindLabel(kind).ToLowerInvariant(), OrderNo(orderId, tx), $"{KindLabel(kind)} {Ranges(packs.Select(p => p.No))}", null, null, orderId, tx);
        tx.Commit();
        return packs.Count;
    }

    string OrderNo(long orderId, SqliteTransaction? tx = null) => Db.Scalar(c, "SELECT order_no FROM \"order\" WHERE id=$o", tx, ("$o", orderId)) as string ?? "";

    /// <summary>
    /// Xác nhận đã đóng các thùng / kiện: số bộ từng size lấy từ tồn đồng bộ (thiếu thì chặn);
    /// NPL đóng gói đã cấp (số bộ theo size) không đủ thì chặn, trừ khi có lý do (giao diện hỏi PIN).
    /// </summary>
    public int ConfirmPacked(long orderId, string kind, string numbers, string? reason = null)
    {
        RequireOpen(orderId);
        var nums = ParseNumbers(numbers).ToHashSet();
        var all = Packs(orderId).Where(p => p.Kind == kind).ToList();
        var missing = nums.Where(n => all.All(p => p.No != n)).ToList();
        if (missing.Count > 0) throw new BusinessException($"{KindLabel(kind)} số {Ranges(missing)} chưa khai báo quy cách – khai báo dãy số trước.");
        return ConfirmPacks(orderId, all.Where(p => nums.Contains(p.No)).ToList(), reason);
    }

    int ConfirmPacks(long orderId, List<FgPack> sel, string? reason)
    {
        var done = sel.Where(p => p.PackedAt is not null).ToList();
        if (done.Count > 0) throw new BusinessException("Đã xác nhận đóng trước đó: " + string.Join("; ", done.GroupBy(p => p.Kind).Select(g => $"{KindLabel(g.Key)} số {Ranges(g.Select(p => p.No))}")));
        var need = sel.SelectMany(p => p.Lines).GroupBy(l => l.Size).ToDictionary(g => g.Key, g => g.Sum(l => l.Sets));
        var stock = SizeStock(orderId).ToDictionary(s => s.Size);
        var shortSync = need.Where(kv => kv.Value > (stock.TryGetValue(kv.Key, out var st) ? st.Synced : 0)).ToList();
        if (shortSync.Count > 0)
            throw new BusinessException("Không đủ hàng đồng bộ để đóng:\n" + string.Join("\n", shortSync.Select(kv =>
            {
                var st = stock.GetValueOrDefault(kv.Key);
                return $"  Size {kv.Key}: cần {AuditLog.N(kv.Value)} bộ, tồn đồng bộ {AuditLog.N(st?.Synced ?? 0)} bộ" + (st?.Limiting is { Length: > 0 } lim ? $" (chờ {lim})" : "");
            })));
        var shortPkg = need.Where(kv => stock.GetValueOrDefault(kv.Key)?.PackagingSets is decimal pk && stock[kv.Key].PackedTotal + kv.Value > pk).ToList();
        if (shortPkg.Count > 0 && string.IsNullOrWhiteSpace(reason))
            throw new PackagingShortException("NPL đóng gói đã cấp không đủ:\n" + string.Join("\n", shortPkg.Select(kv =>
            {
                var st = stock[kv.Key];
                return $"  Size {kv.Key}: đã cấp NPL đóng gói cho {AuditLog.N(st.PackagingSets ?? 0)} bộ, đã đóng {AuditLog.N(st.PackedTotal)}, cần đóng thêm {AuditLog.N(kv.Value)}";
            })));
        var why = shortPkg.Count > 0 ? reason!.Trim() : null;
        using var tx = Db.Begin(c);
        var now = Db.Date(DateTime.Now);
        foreach (var p in sel) Db.Exec(c, "UPDATE fg_pack SET packed_at=$t,pack_reason=$r WHERE id=$p", tx, ("$t", now), ("$r", why), ("$p", p.Id));
        AuditLog.Write(c, "order", "Đóng thùng / kiện", OrderNo(orderId, tx), null,
            string.Join("; ", sel.GroupBy(p => p.Kind).Select(g => $"{KindLabel(g.Key)} {Ranges(g.Select(p => p.No))}")) + ": " + string.Join(" + ", need.Select(kv => $"{kv.Key} × {AuditLog.N(kv.Value)}")), why, orderId, tx);
        tx.Commit();
        return sel.Count;
    }

    /// <summary>Bỏ xác nhận đóng (đóng nhầm): chỉ thùng / kiện chưa xuất; bộ trở lại tồn đồng bộ.</summary>
    public int UndoPacked(long orderId, string kind, string numbers, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessException("Nhập lý do bỏ xác nhận đóng.");
        var nums = ParseNumbers(numbers).ToHashSet();
        var sel = Packs(orderId).Where(p => p.Kind == kind && nums.Contains(p.No) && p.PackedAt is not null).ToList();
        if (sel.Count == 0) throw new BusinessException($"Không có {KindLabel(kind).ToLowerInvariant()} đã đóng trong số {Ranges(nums)}.");
        var shipped = sel.Where(p => p.OutDocNo is not null).ToList();
        if (shipped.Count > 0) throw new BusinessException($"{KindLabel(kind)} số {Ranges(shipped.Select(p => p.No))} đã xuất ({string.Join(", ", shipped.Select(p => p.OutDocNo).Distinct())}) – hủy phiếu xuất trước.");
        using var tx = Db.Begin(c);
        foreach (var p in sel) Db.Exec(c, "UPDATE fg_pack SET packed_at=NULL,pack_reason=NULL,out_doc_id=NULL WHERE id=$p", tx, ("$p", p.Id));
        AuditLog.Write(c, "order", "Bỏ đóng " + KindLabel(kind).ToLowerInvariant(), OrderNo(orderId, tx), $"{KindLabel(kind)} {Ranges(sel.Select(p => p.No))}", null, reason.Trim(), orderId, tx);
        tx.Commit();
        return sel.Count;
    }

    // ---------------- Xuất thành phẩm ----------------

    /// <summary>
    /// Giải các dòng xuất (loại, size, dãy số) thành thùng / kiện: số phải đã khai báo, không lặp giữa các dòng.
    /// Size để trống = xuất theo số thùng (số thùng trong một đơn đã là duy nhất); có size thì kiểm thêm thùng có size đó (đối chiếu chéo).
    /// </summary>
    public List<FgPack> ResolveShipRows(long orderId, IEnumerable<FgShipRow> rows)
    {
        var packs = Packs(orderId).ToDictionary(p => (p.Kind, p.No));
        var res = new List<FgPack>(); var seen = new HashSet<(string, int)>(); var i = 0;
        foreach (var r in rows)
        {
            i++;
            if (string.IsNullOrWhiteSpace(r.Numbers)) continue;
            List<int> nums;
            try { nums = ParseNumbers(r.Numbers); } catch (BusinessException ex) { throw new BusinessException($"Dòng {i}: {ex.Message}"); }
            var missing = nums.Where(n => !packs.ContainsKey((r.Kind, n))).ToList();
            if (missing.Count > 0) throw new BusinessException($"Dòng {i}: {KindLabel(r.Kind).ToLowerInvariant()} số {Ranges(missing)} chưa khai báo.");
            var noSize = string.IsNullOrWhiteSpace(r.Size) ? new List<int>() : nums.Where(n => packs[(r.Kind, n)].Lines.All(l => l.Size != r.Size)).ToList();
            if (noSize.Count > 0)
                throw new BusinessException($"Dòng {i}: {KindLabel(r.Kind).ToLowerInvariant()} số {Ranges(noSize)} không có size {r.Size} (" +
                    string.Join("; ", noSize.Take(5).Select(n => $"số {n}: {packs[(r.Kind, n)].SizesText}")) + ").");
            var twice = nums.Where(n => !seen.Add((r.Kind, n))).ToList();
            if (twice.Count > 0) throw new BusinessException($"Dòng {i}: {KindLabel(r.Kind).ToLowerInvariant()} số {Ranges(twice)} đã có ở dòng khác.");
            res.AddRange(nums.Select(n => packs[(r.Kind, n)]));
        }
        return res;
    }

    /// <summary>Phiếu xuất theo dòng (mỗi dòng một size, dãy số thùng / kiện). Nơi nhận = khách hàng của đơn.</summary>
    public long ShipRows(long orderId, string docNo, IEnumerable<FgShipRow> rows, IEnumerable<FgSizeSets>? loose = null, string? reason = null, string? note = null, long? deliveryId = null) =>
        Ship(orderId, docNo, ResolveShipRows(orderId, rows).Select(p => p.Id), loose, reason, note, deliveryId);

    /// <summary>
    /// Phiếu xuất thành phẩm theo thùng / kiện đã đóng (ghi sổ luôn). Xuất lẻ bộ chưa đóng thùng (loose) là ngoại lệ:
    /// bắt buộc lý do (giao diện hỏi PIN), số bộ mỗi size không vượt tồn đồng bộ.
    /// </summary>
    /// <param name="deliveryId">Đợt giao chọn cho phiếu (null = tự trừ đợt sớm nhất còn thiếu).</param>
    public long Ship(long orderId, string docNo, IEnumerable<long> packIds, IEnumerable<FgSizeSets>? loose = null, string? reason = null, string? note = null, long? deliveryId = null)
    {
        RequireOpen(orderId);
        if (deliveryId is long dv && dv != 0 && Db.Scalar(c, "SELECT order_id FROM order_delivery WHERE id=$d", null, ("$d", dv)) as long? != orderId)   // 0 = đợt "phần còn lại"
            throw new BusinessException("Đợt giao không thuộc đơn này.");
        var ids = packIds.Distinct().ToHashSet();
        var looseL = (loose ?? Array.Empty<FgSizeSets>()).Where(l => l.Sets != 0).ToList();
        if (ids.Count == 0 && looseL.Count == 0) throw new BusinessException("Chưa chọn thùng / kiện để xuất.");
        var packs = Packs(orderId).Where(p => ids.Contains(p.Id)).ToList();
        if (packs.Count != ids.Count) throw new BusinessException("Có thùng / kiện không thuộc đơn này.");
        var notPacked = packs.Where(p => p.PackedAt is null).ToList();
        if (notPacked.Count > 0) throw new BusinessException("Chưa xác nhận đóng: " + string.Join("; ", notPacked.GroupBy(p => p.Kind).Select(g => $"{KindLabel(g.Key)} {Ranges(g.Select(p => p.No))}")));
        var shipped = packs.Where(p => p.OutDocNo is not null).ToList();
        if (shipped.Count > 0) throw new BusinessException("Đã xuất: " + string.Join("; ", shipped.GroupBy(p => p.Kind).Select(g => $"{KindLabel(g.Key)} {Ranges(g.Select(p => p.No))}")));
        if (looseL.Count > 0)
        {
            if (string.IsNullOrWhiteSpace(reason)) throw new BusinessException("Xuất lẻ bộ chưa đóng thùng cần lý do và PIN.");
            if (looseL.Any(l => l.Sets < 0 || l.Sets != Math.Floor(l.Sets))) throw new BusinessException("Số bộ xuất lẻ phải là số nguyên dương.");
            var st = SizeStock(orderId).ToDictionary(s => s.Size);
            var over = looseL.Where(l => l.Sets > (st.TryGetValue(l.Size, out var s) ? s.Synced : 0)).ToList();
            if (over.Count > 0) throw new BusinessException("Xuất lẻ vượt tồn đồng bộ: " + string.Join("; ", over.Select(l => $"size {l.Size} xuất {AuditLog.N(l.Sets)}, tồn {AuditLog.N(st.GetValueOrDefault(l.Size)?.Synced ?? 0)}")));
        }
        using var tx = Db.Begin(c);
        var id = Insert("OUT", orderId, null, docNo, note, looseL.Count > 0 ? reason : null, looseL.Select(l => new FgLineInput(IssueScopes.SetObject, l.Size, l.Sets)).ToList(), tx, CustomerOf(orderId));
        foreach (var p in packs) Db.Exec(c, "UPDATE fg_pack SET out_doc_id=$d WHERE id=$p", tx, ("$d", id), ("$p", p.Id));
        if (deliveryId is not null) Db.Exec(c, "UPDATE fg_doc SET delivery_id=$v WHERE id=$d", tx, ("$v", deliveryId), ("$d", id));
        if (packs.Count > 0)
            AuditLog.Write(c, "fg_doc", "Xuất thùng / kiện", docNo.Trim(), null, string.Join("; ", packs.GroupBy(p => p.Kind).Select(g => $"{KindLabel(g.Key)} {Ranges(g.Select(p => p.No))}")), null, id, tx);
        tx.Commit();
        return id;
    }

    // ---------------- Đóng đơn ----------------

    /// <summary>Hàng còn trong kho thành phẩm của đơn (chưa xuất): thùng / kiện đã đóng, chiếc chưa đóng thùng, số đã khai chưa đóng. Rỗng = không còn.</summary>
    public List<string> StockLeft(long orderId)
    {
        var res = new List<string>();
        var packs = Packs(orderId);
        var inStock = packs.Where(p => p.Status == "Đã đóng").ToList();
        if (inStock.Count > 0)
            res.Add($"{AuditLog.N(inStock.Sum(p => p.Sets))} bộ trong {inStock.Count} thùng / kiện đã đóng chưa xuất (" +
                string.Join("; ", inStock.GroupBy(p => p.Kind).Select(g => $"{KindLabel(g.Key)} {Ranges(g.Select(p => p.No))}")) + ")");
        var pieces = SizeStock(orderId).SelectMany(s => s.Pieces.Where(kv => kv.Value > 0).Select(kv => $"{kv.Key} {s.Size}: {AuditLog.N(kv.Value)}")).ToList();
        if (pieces.Count > 0) res.Add("chiếc chưa đóng thùng: " + string.Join(", ", pieces.Take(12)) + (pieces.Count > 12 ? $" … (+{pieces.Count - 12})" : ""));
        var pending = packs.Where(p => p.PackedAt is null).ToList();
        if (pending.Count > 0) res.Add("số đã khai báo chưa đóng: " + string.Join("; ", pending.GroupBy(p => p.Kind).Select(g => $"{KindLabel(g.Key)} {Ranges(g.Select(p => p.No))}")));
        return res;
    }

    /// <summary>
    /// Việc thành phẩm còn dở của đơn: nơi nhận còn phải nộp thành phẩm (theo NPL đã cấp), hàng còn trong kho chưa xuất,
    /// số đã khai báo chưa đóng. Trống = phần thành phẩm của đơn đã xong (đến lúc quyết toán, đóng đơn).
    /// </summary>
    public List<string> OpenWork(long orderId)
    {
        var res = Sources(orderId).Where(s => s.Remaining > 0).Select(s => $"{s.Place} còn {AuditLog.N(s.Remaining)} chiếc thành phẩm chưa nộp").ToList();
        res.AddRange(StockLeft(orderId));
        return res;
    }

    /// <summary>Đơn đã có chứng từ kho thành phẩm (nhập / xuất) hoặc thùng khai báo.</summary>
    public bool HasActivity(long orderId) =>
        Convert.ToInt64(Db.Scalar(c, "SELECT (SELECT COUNT(*) FROM fg_doc WHERE order_id=$o)+(SELECT COUNT(*) FROM fg_pack WHERE order_id=$o)", null, ("$o", orderId))) > 0;

    /// <summary>
    /// Đóng đơn có kiểm tra kho thành phẩm: còn hàng chưa xuất thì vẫn đóng được nhưng phải có quản lý duyệt (lý do + PIN, ghi nhật ký).
    /// Kiểm tra NPL (dư / thiếu) như IssueService.CloseOrder.
    /// </summary>
    public void CloseOrder(long orderId, bool allowShortage = false, string? fgReason = null)
    {
        var left = StockLeft(orderId);
        if (left.Count > 0 && string.IsNullOrWhiteSpace(fgReason))
            throw new FgStockOnCloseException("Kho thành phẩm của đơn còn hàng chưa xuất:\n" + string.Join("\n", left.Select(x => "  • " + x)));
        if (Standalone) orders.SetStatus(orderId, false);   // bản Lite: không có kho NPL để quyết toán
        else issue.CloseOrder(orderId, allowShortage);
        if (left.Count > 0)
            AuditLog.Write(c, "order", "Đóng đơn – kho thành phẩm còn hàng", OrderNo(orderId), null, string.Join("; ", left), fgReason!.Trim(), orderId);
    }

    // ---------------- Phiếu ----------------

    public List<FgDocRow> Docs(long? orderId = null, string? type = null) =>
        Db.Query(c, @"SELECT d.id,d.type,d.doc_no,d.order_id,o.order_no,pr.code,COALESCE(p.name,k.code||' – '||k.name,''),d.created_at,d.note,d.reason,d.cancelled_at,d.cancel_reason,
                             COALESCE((SELECT SUM(CAST(l.qty AS REAL)) FROM fg_line l WHERE l.doc_id=d.id),0),
                             (SELECT COUNT(*) FROM fg_pack k WHERE k.out_doc_id=d.id)
                      FROM fg_doc d JOIN ""order"" o ON o.id=d.order_id JOIN product pr ON pr.id=o.product_id LEFT JOIN place p ON p.id=d.place_id LEFT JOIN customer k ON k.id=d.customer_id
                      WHERE ($o IS NULL OR d.order_id=$o) AND ($t IS NULL OR d.type=$t) ORDER BY d.id DESC",
            r => new FgDocRow(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetInt64(3), r.GetString(4), r.GetString(5), r.GetString(6), Db.Date(r.GetString(7)),
                r.IsDBNull(8) ? null : r.GetString(8), r.IsDBNull(9) ? null : r.GetString(9), r.IsDBNull(10) ? null : Db.Date(r.GetString(10)),
                r.IsDBNull(11) ? null : r.GetString(11), (decimal)r.GetDouble(12), r.GetInt32(13)),
            null, ("$o", orderId), ("$t", type));

    public List<FgLineInput> DocLines(long docId) =>
        Db.Query(c, "SELECT variant_code,size_code,qty FROM fg_line WHERE doc_id=$d ORDER BY id", r => new FgLineInput(r.GetString(0), r.GetString(1), Db.D(r.GetString(2))), null, ("$d", docId));

    /// <summary>
    /// Hủy phiếu (giữ phiếu, ghi lý do). Phiếu xuất: thùng / kiện trở lại tồn đóng gói.
    /// Phiếu nhập: chặn nếu hàng của phiếu đã đóng thùng / xuất (tồn chủng loại sẽ âm).
    /// </summary>
    public void Cancel(long docId, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessException("Nhập lý do hủy phiếu.");
        var d = Docs().FirstOrDefault(x => x.Id == docId) ?? throw new BusinessException("Không tìm thấy phiếu.");
        if (d.Cancelled) throw new BusinessException($"Phiếu {d.DocNo} đã hủy.");
        RequireOpen(d.OrderId);
        if (d.Type == "IN")
        {
            var lines = DocLines(docId);
            var stock = SizeStock(d.OrderId).ToDictionary(s => s.Size);
            var neg = lines.Where(l => (stock.GetValueOrDefault(l.Size)?.Pieces.GetValueOrDefault(l.Variant) ?? 0) - l.Qty < 0).ToList();
            if (neg.Count > 0)
                throw new BusinessException($"Không hủy được {d.DocNo}: hàng đã đóng thùng / xuất – " + string.Join("; ", neg.Select(l =>
                    $"{l.Variant} size {l.Size}: phiếu {AuditLog.N(l.Qty)}, tồn chưa đóng {AuditLog.N(stock.GetValueOrDefault(l.Size)?.Pieces.GetValueOrDefault(l.Variant) ?? 0)}")) +
                    ". Bỏ xác nhận đóng các thùng liên quan trước.");
        }
        using var tx = Db.Begin(c);
        Db.Exec(c, "UPDATE fg_doc SET cancelled_at=$t,cancel_reason=$r WHERE id=$d", tx, ("$t", Db.Date(DateTime.Now)), ("$r", reason.Trim()), ("$d", docId));
        if (d.Type == "OUT") Db.Exec(c, "UPDATE fg_pack SET out_doc_id=NULL WHERE out_doc_id=$d", tx, ("$d", docId));
        AuditLog.Write(c, "fg_doc", "Hủy phiếu", d.DocNo, null, null, reason.Trim(), docId, tx);
        tx.Commit();
    }

    // ---------------- Bảng tồn (màn hình + Excel / PDF) ----------------

    /// <summary>Đơn có dữ liệu kho thành phẩm (phiếu hoặc thùng / kiện), mới nhất trước.</summary>
    public List<OrderRow> ActiveOrders() =>
        new Queries(c).Orders().Where(o => Db.Scalar(c, "SELECT EXISTS(SELECT 1 FROM fg_doc WHERE order_id=$o) OR EXISTS(SELECT 1 FROM fg_pack WHERE order_id=$o)", null, ("$o", o.Id)) is long n && n == 1)
            .OrderByDescending(o => o.Id).ToList();

    IEnumerable<OrderRow> Scope(long? orderId) => orderId is long id ? new Queries(c).Orders().Where(o => o.Id == id) : ActiveOrders();

    /// <summary>Tồn theo chủng loại × size (chiếc chưa đóng thùng).</summary>
    /// <summary>Báo cáo kho thành phẩm xuất theo mẫu đầy đủ (thông tin đơn vị, ngày lập, STT, dòng Cộng, chữ ký).</summary>
    public const string ReportDept = "Kho thành phẩm";
    public static IReadOnlyList<string> ReportSigners => Signatures.Report;

    /// <summary>Năm cột thông tin đơn đứng đầu mọi báo cáo kho thành phẩm.</summary>
    public static readonly string[] OrderHeads = { "Khách hàng", "Mã hàng", "Đơn hàng", "Ngày đặt", "Hạn giao" };
    public static object?[] OrderCols(OrderRow o) => new object?[] { o.CustomerCode, o.ProductCode, o.No, o.OrderDate.Date, o.DueDate?.Date };

    /// <summary>Khối thông tin đầu báo cáo: một đơn → khách hàng, mã hàng, đơn, ngày đặt, hạn giao, số bộ; một khách → khách hàng.</summary>
    public static List<(string, string)>? ReportInfo(SqliteConnection c, long? customerId, long? orderId)
    {
        string? Q(string sql, long id) => Db.Scalar(c, sql, null, ("$i", id)) as string;
        if (orderId is long oid && new Queries(c).Orders().FirstOrDefault(x => x.Id == oid) is { } o)
            return new()
            {
                ("Khách hàng", Q("SELECT code||' – '||name FROM customer WHERE id=$i", o.CustomerId) ?? o.CustomerCode),
                ("Mã hàng", Q("SELECT code||' – '||name FROM product WHERE id=$i", o.ProductId) ?? o.ProductCode),
                ("Đơn hàng", o.No + (o.Status == "OPEN" ? "" : " (đã đóng)")),
                ("Ngày đặt", o.OrderDate.ToString("dd/MM/yyyy")),
                ("Hạn giao", o.DueDate is DateTime d ? d.ToString("dd/MM/yyyy") : "chưa có"),
                ("Số bộ đơn", AuditLog.N(o.TotalSets) + " bộ"),
            };
        if (customerId is long k) return new() { ("Khách hàng", Q("SELECT code||' – '||name FROM customer WHERE id=$i", k) ?? "") };
        return null;
    }

    ReportTable Form(ReportTable t, long? orderId) => t with
    {
        Dept = ReportDept, Signers = ReportSigners, Info = ReportInfo(c, null, orderId), OrderId = orderId,
        Filters = t.Filters.Prepend(orderId is null ? "Mọi đơn hàng đang mở" : "Một đơn hàng")
            .Prepend($"Số liệu tại thời điểm lập: {DateTime.Now:dd/MM/yyyy HH:mm}").ToList()
    };

    public ReportTable StockByVariant(long? orderId = null)
    {
        var rows = new List<object?[]>();
        foreach (var o in Scope(orderId))
        {
            var vars = Variants(o.Id); var vsz = VariantSizes(o.Id); var rec = Received(o.Id); var ord = OrderedPieces(o.Id);
            foreach (var s in SizeStock(o.Id))
                foreach (var v in vars)
                {
                    var r = rec.GetValueOrDefault((v.Code, s.Size));
                    var ordered = ord.GetValueOrDefault((v.Code, s.Size));
                    if (r == 0 && s.Pieces[v.Code] == 0) continue;
                    rows.Add(OrderCols(o).Concat(new object?[] { v.Code, v.Name, s.Size + (vsz.TryGetValue((v.Code, s.Size), out var vs) ? $" ({vs})" : ""),
                        ordered, r, r - s.Pieces[v.Code], s.Pieces[v.Code] }).ToArray());
                }
        }
        return Form(new("Tồn thành phẩm theo chủng loại", new[] { "Đã đóng thùng / xuất lẻ = số bộ đã đóng × SL trong 1 bộ" },
            OrderHeads.Concat(new[] { "Chủng loại", "Tên", "Size", "Số lượng đơn (chiếc)", "Đã nhập (chiếc)", "Đã đóng thùng / xuất lẻ (chiếc)", "Tồn chưa đóng (chiếc)" }).ToArray(), rows), orderId);
    }

    /// <summary>Tồn đồng bộ theo size: số bộ ghép được từ các chủng loại (min), chủng loại đang thiếu.</summary>
    public ReportTable StockSynced(long? orderId = null)
    {
        var rows = new List<object?[]>();
        foreach (var o in Scope(orderId))
            foreach (var s in SizeStock(o.Id).Where(s => s.ReceivedSynced > 0 || s.Pieces.Values.Any(v => v != 0)))
                rows.Add(OrderCols(o).Concat(new object?[] { s.Size, s.OrderedSets, s.ReceivedSynced, s.PackedTotal, s.Synced,
                    s.Limiting.Length > 0 ? "Lệch – chờ " + s.Limiting : "Đồng bộ" }).ToArray());
        return Form(new("Tồn đồng bộ", new[] { "Tồn đồng bộ = min(tồn chưa đóng của từng chủng loại ÷ SL trong 1 bộ)" },
            OrderHeads.Concat(new[] { "Size", "Số bộ đơn", "Đã nhập (đồng bộ)", "Đã đóng / xuất lẻ (bộ)", "Tồn đồng bộ", "Tình trạng" }).ToArray(), rows), orderId);
    }

    /// <summary>Tồn đóng gói: theo đơn × loại – số thùng / kiện trong kho, số thứ tự, số bộ theo size; đã xuất; chưa đóng.</summary>
    public ReportTable StockPacked(long? orderId = null)
    {
        var rows = new List<object?[]>();
        foreach (var o in Scope(orderId))
            foreach (var g in Packs(o.Id).GroupBy(p => p.Kind))
            {
                var inStock = g.Where(p => p.Status == "Đã đóng").ToList();
                var bySize = inStock.SelectMany(p => p.Lines).GroupBy(l => l.Size).Select(x => $"{x.Key} × {AuditLog.N(x.Sum(l => l.Sets))}");
                rows.Add(OrderCols(o).Concat(new object?[] { KindLabel(g.Key), (decimal)inStock.Count, Ranges(inStock.Select(p => p.No)), string.Join(" · ", bySize),
                    inStock.Sum(p => p.Sets), (decimal)g.Count(p => p.Status == "Đã xuất"), (decimal)g.Count(p => p.Status == "Chưa đóng") }).ToArray());
            }
        return Form(new("Tồn đóng gói", Array.Empty<string>(),
            OrderHeads.Concat(new[] { "Loại", "Trong kho", "Số thứ tự", "Bộ theo size", "Tổng bộ", "Đã xuất", "Chưa đóng" }).ToArray(), rows), orderId);
    }

    /// <summary>
    /// Checklist đóng gói cho bộ phận đóng gói (thay in tem – tem in theo mẫu khách hàng): mỗi thùng / kiện một dòng – size × số bộ,
    /// số chiếc từng chủng loại cần cho vào thùng, cột tích "Đã đóng", "Đã dán tem KH", ghi chú.
    /// </summary>
    public ReportTable PackChecklist(long orderId, bool onlyPending = true)
    {
        var o = new Queries(c).Orders().First(x => x.Id == orderId);
        var vars = Variants(orderId);
        var packs = Packs(orderId).Where(p => !onlyPending || p.Status == "Chưa đóng").OrderByDescending(p => p.Kind).ThenBy(p => p.No).ToList();
        var rows = packs.Select(p => new object?[]
        {
            p.KindLabel, p.No.ToString(), p.SizesText,   // số thùng là nhãn (chữ) – không cộng ở dòng Cộng
            string.Join(" · ", vars.Select(v => $"{v.Code} {AuditLog.N(p.Sets * v.QtyPerSet)}")),
            p.Sets, p.Status == "Chưa đóng" ? "" : p.Status, "", "", ""
        }).ToList();
        return new ReportTable($"Checklist đóng gói – đơn {o.No}",
            new[] { onlyPending ? "Các thùng / kiện đã khai báo, chưa đóng" : "Mọi thùng / kiện đã khai báo của đơn",
                    $"{packs.Count} thùng / kiện · {AuditLog.N(packs.Sum(p => p.Sets))} bộ. Đóng đúng size × số bộ và số chiếc từng chủng loại; dán tem theo mẫu khách hàng; tích ✓ từng thùng." },
            new[] { "Loại", "Số thùng / kiện", "Size × số bộ", "Chủng loại × số chiếc", "Số bộ", "Trạng thái", "Đã đóng (✓)", "Đã dán tem KH (✓)", "Ghi chú" }, rows)
            with { Dept = ReportDept, Signers = Signatures.Handover, Info = ReportInfo(c, null, orderId), OrderId = orderId, CustomerId = o.CustomerId };
    }

    /// <summary>Danh sách từng thùng / kiện (packing list).</summary>
    public ReportTable PackList(long orderId)
    {
        var o = new Queries(c).Orders().First(x => x.Id == orderId);
        var sizes = Sizes(orderId).Select(s => s.Size).ToList();
        var packs = Packs(orderId);
        var headers = new[] { "Loại", "Số" }.Concat(sizes).Concat(new[] { "Số bộ", "Trạng thái", "Phiếu xuất" }).ToArray();
        return Form(new($"Packing list {o.No}", Array.Empty<string>(), headers,
            packs.Select(p => new object?[] { p.KindLabel, (decimal)p.No }
                .Concat(sizes.Select(z => p.Lines.FirstOrDefault(l => l.Size == z)?.Sets is decimal q ? (object?)q : null))
                .Concat(new object?[] { p.Sets, p.Status, p.OutDocNo }).ToArray()).ToList()), orderId);
    }

    // ---------------- Tiến độ đóng gói ----------------

    /// <summary>
    /// Tiến độ đóng gói các đơn đang mở (đơn vị bộ): đã cấp NPL (bộ đồng bộ), đã nhập (đồng bộ), đã đóng, đã xuất;
    /// vấn đề: nơi nhận chưa nhập đủ, size lệch chủng loại, thiếu NPL đóng gói, đến hạn chưa xuất đủ.
    /// </summary>
    public List<FgProgress> Progress(long? customerId = null, int dueSoonDays = 7)
    {
        var today = DateTime.Today;
        var res = new List<FgProgress>();
        foreach (var o in new Queries(c).Orders(customerId, "OPEN"))
        {
            var vars = Variants(o.Id);
            var iss = Standalone ? new() : issue.ProductionIssued(o.Id);
            var issuedBy = iss.GroupBy(x => (x.Variant, x.Size)).ToDictionary(g => g.Key, g => g.Sum(x => x.Qty));
            var sizes = SizeStock(o.Id);
            decimal Synced(Func<string, string, decimal> pieces, string size) => vars.Count == 0 ? 0 : vars.Min(v => Sets(pieces(v.Code, size), v.QtyPerSet));
            var issuedSets = sizes.Sum(s => Synced((v, z) => issuedBy.GetValueOrDefault((v, z)), s.Size));
            var received = sizes.Sum(s => s.ReceivedSynced);
            var packs = Packs(o.Id);
            var packed = sizes.Sum(s => s.PackedTotal);
            var shipped = sizes.Sum(s => s.Shipped);
            var loose = sizes.Any(s => s.Pieces.Values.Any(p => p > 0));   // đã nhập chiếc lẻ chưa ghép đủ bộ (vd. mới có áo, chưa có quần) – vẫn phải hiện
            if (!Standalone && issuedSets == 0 && received == 0 && !loose && packs.Count == 0) continue;   // chưa có gì về thành phẩm (bản Lite: hiện mọi đơn đang mở)
            var problems = new List<string>(); var sev = "ok"; var nBad = 0;
            // việc gấp (đỏ) đứng đầu danh sách: Việc cần làm lấy dòng đầu làm tiêu đề của việc
            void P(string t, string s) { if (s == "bad") problems.Insert(nBad++, t); else problems.Add(t); sev = s == "bad" || sev == "bad" ? "bad" : "warn"; }
            if (Standalone)
            {
                var ord = OrderedPieces(o.Id); var rec = Received(o.Id);
                var left = ord.Sum(kv => Math.Max(0, kv.Value - rec.GetValueOrDefault(kv.Key)));
                var got = rec.Values.Sum();
                if (got > 0 && left > 0) P($"Chờ nhập: còn {AuditLog.N(left)} chiếc so với đơn", "warn");
                var overIn = ord.Keys.Union(rec.Keys).Where(k => rec.GetValueOrDefault(k) > ord.GetValueOrDefault(k)).ToList();
                if (overIn.Count > 0) P("Nhập vượt đơn: " + string.Join(", ", overIn.Take(4).Select(k => $"{k.v} {k.s} +{AuditLog.N(rec.GetValueOrDefault(k) - ord.GetValueOrDefault(k))}")), "warn");
            }
            var waiting = Standalone ? new List<FgSource>() : Sources(o.Id).Where(s => s.Remaining > 0).ToList();
            if (waiting.Count > 0) P("Chờ nhập: " + string.Join(", ", waiting.Select(s => $"{s.Place} còn {AuditLog.N(s.Remaining)} chiếc")), "warn");
            var uneven = sizes.Where(s => s.Limiting.Length > 0 && vars.Any(v => s.Pieces[v.Code] > 0) && !(Standalone && s.PackedTotal + s.Synced >= s.OrderedSets)).ToList();   // Lite: đã đủ bộ đơn – chiếc dư không phải "chờ"
            if (uneven.Count > 0) P("Lệch đồng bộ: " + string.Join(", ", uneven.Take(4).Select(s => $"size {s.Size} chờ {s.Limiting}")), "warn");
            var pkgShort = sizes.Where(s => s.PackagingSets is decimal pk && pk < Math.Min(s.OrderedSets, s.PackedTotal + s.Synced)).ToList();
            if (pkgShort.Count > 0) P("Thiếu NPL đóng gói: " + string.Join(", ", pkgShort.Take(4).Select(s => $"size {s.Size} ({AuditLog.N(s.PackagingSets ?? 0)} / {AuditLog.N(Math.Min(s.OrderedSets, s.PackedTotal + s.Synced))} bộ)")), "warn");
            var declared = packs.Sum(p => p.Sets);
            if (declared > 0 && declared < o.TotalSets && packs.All(p => p.PackedAt is not null)) P($"Đã đóng hết {AuditLog.N(packs.Count)} số đã khai báo – khai báo thêm thùng / kiện", "warn");
            var dlv = new DeliveryService(c, orders, new FgReportService(c, this));
            if (dlv.HasSchedule(o.Id))
                foreach (var ds in dlv.Status(o.Id).Where(x => x.Left > 0 && x.Plan.Due is not null))
                {
                    var d0 = ds.Plan.Due!.Value.Date;
                    if (d0 < today) P($"Quá hạn {ds.Plan.Label}: còn {AuditLog.N(ds.Left)} bộ chưa xuất", "bad");
                    else if ((d0 - today).TotalDays <= dueSoonDays) P($"Sắp đến hạn {ds.Plan.Label}: còn {AuditLog.N(ds.Left)} bộ chưa xuất", "warn");
                }
            else if (o.DueDate is DateTime due && shipped < o.TotalSets)
            {
                if (due.Date < today) P($"Quá hạn giao {Ui0(due)}: còn {AuditLog.N(o.TotalSets - shipped)} bộ chưa xuất", "bad");
                else if ((due.Date - today).TotalDays <= dueSoonDays) P($"Sắp đến hạn {Ui0(due)}: còn {AuditLog.N(o.TotalSets - shipped)} bộ chưa xuất", packed + Math.Max(0, received - packed) < o.TotalSets ? "bad" : "warn");
            }
            res.Add(new FgProgress(o.Id, o.No, o.CustomerCode, o.ProductCode, o.DueDate, o.TotalSets, issuedSets, received, packed, shipped,
                packs.Count, packs.Count(p => p.PackedAt is not null), packs.Count(p => p.OutDocNo is not null), problems, sev));
        }
        return res.OrderBy(r => r.Severity switch { "bad" => 0, "warn" => 1, _ => 2 }).ThenBy(r => r.Due ?? DateTime.MaxValue).ThenBy(r => r.OrderNo, StringComparer.Ordinal).ToList();
    }

    static string Ui0(DateTime d) => d.ToString("dd/MM");
}
