using Microsoft.Data.Sqlite;

namespace QuanLyNPL.Data;

/// <summary>Nhập thành phẩm.</summary>
public sealed partial class FinishedGoodsService
{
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
}
