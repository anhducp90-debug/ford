using Microsoft.Data.Sqlite;

namespace QuanLyNPL.Data;

/// <summary>Xuất thành phẩm · Đóng đơn · Phiếu.</summary>
public sealed partial class FinishedGoodsService
{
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
}
