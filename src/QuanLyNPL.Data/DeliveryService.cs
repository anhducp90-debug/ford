using Microsoft.Data.Sqlite;

namespace QuanLyNPL.Data;

/// <summary>Một đợt giao của đơn. <see cref="Remainder"/> = đợt cuối tự sinh: phần chưa chia vào đợt nào, hạn = hạn giao của đơn.</summary>
public sealed record DeliveryPlan(long? Id, int No, DateTime? Due, bool Remainder, IReadOnlyList<FgSizeSets> Sets, string? Note)
{
    public decimal Total => Sets.Sum(s => s.Sets);
    public string Label => $"Đợt {No}" + (Due is DateTime d ? $" – {d:dd/MM/yyyy}" : "") + (Remainder ? " (phần còn lại)" : "");
}

/// <summary>Tình hình một đợt: đã giao theo size (phân bổ từ các phiếu xuất), còn lại, tình trạng.</summary>
public sealed record DeliveryStatus(DeliveryPlan Plan, IReadOnlyDictionary<string, decimal> Shipped)
{
    public decimal ShippedTotal => Shipped.Values.Sum();
    public decimal Left => Math.Max(0, Plan.Total - ShippedTotal);
    public decimal LeftOf(string size) => Math.Max(0, (Plan.Sets.FirstOrDefault(s => s.Size == size)?.Sets ?? 0) - Shipped.GetValueOrDefault(size));
    public string State(DateTime today) => Left == 0 ? "Đã giao đủ" : Plan.Due is DateTime d && d.Date < today ? "Quá hạn" : ShippedTotal > 0 ? "Đang giao" : "Chưa giao";
}

/// <summary>
/// Lịch giao theo đợt trong một đơn (không tách đơn, kho NPL không đổi): mỗi đợt một ngày giao + số bộ theo size;
/// phần chưa chia vào đợt nào là đợt cuối với hạn giao của đơn. Phiếu xuất thành phẩm trừ vào đợt đã chọn, không chọn thì
/// tự trừ đợt sớm nhất còn thiếu (theo từng size; đợt chọn hết thì phần dư tự trừ tiếp).
/// </summary>
public sealed class DeliveryService(SqliteConnection c, OrderService orders, FgReportService rep)
{
    (DateTime? due, string status, string no) OrderInfo(long orderId)
    {
        var l = Db.Query(c, "SELECT due_date,status,order_no FROM \"order\" WHERE id=$o", r => (r.IsDBNull(0) ? (DateTime?)null : Db.Date(r.GetString(0)), r.GetString(1), r.GetString(2)), null, ("$o", orderId));
        return l.Count == 1 ? l[0] : throw new BusinessException("Không tìm thấy đơn hàng.");
    }

    /// <summary>Các đợt của đơn theo ngày (đợt khai báo), cuối cùng là đợt "phần còn lại" nếu còn số bộ chưa chia. Đơn chưa chia đợt: một đợt = cả đơn.</summary>
    public List<DeliveryPlan> Plans(long orderId)
    {
        var (due, _, _) = OrderInfo(orderId);
        var lines = orders.LoadLines(orderId);
        var rows = Db.Query(c, "SELECT d.id,d.due_date,d.note,l.default_size_code,l.sets FROM order_delivery d LEFT JOIN order_delivery_line l ON l.delivery_id=d.id WHERE d.order_id=$o",
            r => (id: r.GetInt64(0), due: Db.Date(r.GetString(1)), note: r.IsDBNull(2) ? null : r.GetString(2), size: r.IsDBNull(3) ? null : r.GetString(3), q: r.IsDBNull(4) ? 0 : Db.D(r.GetString(4))), null, ("$o", orderId));
        var order = lines.Select((l, i) => (l.DefaultSize, i)).ToDictionary(x => x.DefaultSize, x => x.i);
        var plans = rows.GroupBy(r => r.id).Select(g => (id: g.Key, due: g.First().due, note: g.First().note,
                sets: g.Where(r => r.size is not null && r.q > 0).OrderBy(r => order.GetValueOrDefault(r.size!, 999)).Select(r => new FgSizeSets(r.size!, r.q)).ToList()))
            .OrderBy(p => p.due).ThenBy(p => p.id).ToList();
        var res = plans.Select((p, i) => new DeliveryPlan(p.id, i + 1, p.due, false, p.sets, p.note)).ToList();
        var used = plans.SelectMany(p => p.sets).GroupBy(s => s.Size).ToDictionary(g => g.Key, g => g.Sum(s => s.Sets));
        var rest = lines.Select(l => new FgSizeSets(l.DefaultSize, l.Sets - used.GetValueOrDefault(l.DefaultSize))).Where(s => s.Sets > 0).ToList();
        if (rest.Count > 0) res.Add(new DeliveryPlan(null, res.Count + 1, due, true, rest, null));
        return res;
    }

    /// <summary>Thêm đợt giao: ngày + số bộ theo size, không vượt phần chưa chia của từng size.</summary>
    public long Add(long orderId, DateTime due, IEnumerable<FgSizeSets> sets, string? note = null)
    {
        var (_, st, no) = OrderInfo(orderId);
        if (st != "OPEN") throw new BusinessException("Đơn đã đóng – không thêm đợt giao.");
        var list = sets.Where(s => s.Sets != 0).ToList();
        if (list.Count == 0) throw new BusinessException("Chưa nhập số bộ cho đợt giao.");
        if (list.Any(s => s.Sets < 0 || s.Sets != Math.Floor(s.Sets))) throw new BusinessException("Số bộ của đợt phải là số nguyên dương.");
        if (list.GroupBy(s => s.Size).Any(g => g.Count() > 1)) throw new BusinessException("Mỗi size một dòng.");
        var rest = Plans(orderId).FirstOrDefault(p => p.Remainder)?.Sets.ToDictionary(s => s.Size, s => s.Sets) ?? new();
        var sizes = orders.LoadLines(orderId).Select(l => l.DefaultSize).ToHashSet();
        var errs = list.Where(s => !sizes.Contains(s.Size)).Select(s => $"Size {s.Size} không có trong đơn.")
            .Concat(list.Where(s => sizes.Contains(s.Size) && s.Sets > rest.GetValueOrDefault(s.Size))
                .Select(s => $"Size {s.Size}: đợt {AuditLog.N(s.Sets)} bộ, còn chia được {AuditLog.N(rest.GetValueOrDefault(s.Size))} bộ.")).ToList();
        if (errs.Count > 0) throw new BusinessException("Đợt giao vượt số bộ đơn:\n" + string.Join("\n", errs));
        using var tx = Db.Begin(c);
        var id = Db.Insert(c, "INSERT INTO order_delivery(order_id,due_date,note,created_at) VALUES($o,$d,$n,$t)", tx,
            ("$o", orderId), ("$d", Db.Date(due.Date)), ("$n", string.IsNullOrWhiteSpace(note) ? null : note.Trim()), ("$t", Db.Date(DateTime.Now)));
        foreach (var s in list) Db.Exec(c, "INSERT INTO order_delivery_line(delivery_id,default_size_code,sets) VALUES($d,$s,$q)", tx, ("$d", id), ("$s", s.Size), ("$q", Db.D(s.Sets)));
        AuditLog.Write(c, "order", "Thêm đợt giao", no, null, $"{due:dd/MM/yyyy}: " + string.Join(", ", list.Select(s => $"{s.Size} × {AuditLog.N(s.Sets)}")), note, orderId, tx);
        tx.Commit();
        return id;
    }

    /// <summary>Xóa đợt giao (số bộ trở về phần còn lại). Phiếu xuất đã chọn đợt này chuyển về tự trừ.</summary>
    public void Delete(long deliveryId)
    {
        var d = Db.Query(c, "SELECT d.order_id,o.order_no,d.due_date,o.status FROM order_delivery d JOIN \"order\" o ON o.id=d.order_id WHERE d.id=$d",
            r => (o: r.GetInt64(0), no: r.GetString(1), due: Db.Date(r.GetString(2)), st: r.GetString(3)), null, ("$d", deliveryId)).SingleOrDefault();
        if (d.no is null) throw new BusinessException("Không tìm thấy đợt giao.");
        if (d.st != "OPEN") throw new BusinessException("Đơn đã đóng – không sửa lịch giao.");
        using var tx = Db.Begin(c);
        Db.Exec(c, "UPDATE fg_doc SET delivery_id=NULL WHERE delivery_id=$d", tx, ("$d", deliveryId));
        Db.Exec(c, "DELETE FROM order_delivery_line WHERE delivery_id=$d", tx, ("$d", deliveryId));
        Db.Exec(c, "DELETE FROM order_delivery WHERE id=$d", tx, ("$d", deliveryId));
        AuditLog.Write(c, "order", "Xóa đợt giao", d.no, $"Đợt {d.due:dd/MM/yyyy}", null, null, d.o, tx);
        tx.Commit();
    }

    /// <summary>Tổng số bộ đã chia vào các đợt khai báo, theo size (để chặn giảm đơn dưới số đã chia).</summary>
    public Dictionary<string, decimal> Scheduled(long orderId) =>
        Db.Query(c, "SELECT l.default_size_code,l.sets FROM order_delivery_line l JOIN order_delivery d ON d.id=l.delivery_id WHERE d.order_id=$o",
            r => (r.GetString(0), Db.D(r.GetString(1))), null, ("$o", orderId)).GroupBy(x => x.Item1).ToDictionary(g => g.Key, g => g.Sum(x => x.Item2));

    /// <summary>
    /// Phân bổ các phiếu xuất (theo thời gian) vào đợt: phiếu chọn đợt thì trừ đợt đó trước, phần vượt (và phiếu không chọn) trừ đợt sớm nhất còn thiếu của size đó.
    /// </summary>
    public List<DeliveryStatus> Status(long orderId) => Allocate(orderId).status;

    /// <summary>Phiếu xuất được trừ vào đợt nào (theo phân bổ): các nhãn đợt, vd. "Đợt 1 – 25/12/2026".</summary>
    public List<string> DocDeliveries(long orderId, long docId) => DocPlans(orderId, docId).Select(p => p.Label).ToList();

    /// <summary>Mọi phiếu xuất của đơn → nhãn đợt được trừ (tính một lần cho cả danh sách phiếu).</summary>
    public Dictionary<long, List<DeliveryPlan>> DocMap(long orderId)
    {
        var plans = Plans(orderId);
        return Allocate(orderId).byDoc.ToDictionary(kv => kv.Key, kv => kv.Value.Distinct().OrderBy(i => i).Select(i => plans[i]).ToList());
    }

    public List<DeliveryPlan> DocPlans(long orderId, long docId)
    {
        var plans = Plans(orderId);
        return Allocate(orderId).byDoc.GetValueOrDefault(docId)?.Distinct().OrderBy(i => i).Select(i => plans[i]).ToList() ?? new();
    }

    (List<DeliveryStatus> status, Dictionary<long, List<int>> byDoc) Allocate(long orderId)
    {
        var byDoc = new Dictionary<long, List<int>>();
        var plans = Plans(orderId);
        var chosen = Db.Query(c, "SELECT id,delivery_id FROM fg_doc WHERE order_id=$o AND type='OUT' AND delivery_id IS NOT NULL", r => (r.GetInt64(0), r.GetInt64(1)), null, ("$o", orderId))
            .ToDictionary(x => x.Item1, x => x.Item2);
        var shipped = plans.Select(_ => new Dictionary<string, decimal>()).ToList();
        decimal Cap(int i, string z) => (plans[i].Sets.FirstOrDefault(s => s.Size == z)?.Sets ?? 0) - shipped[i].GetValueOrDefault(z);
        long docNow = 0;
        void Put(int i, string z, decimal q) { shipped[i][z] = shipped[i].GetValueOrDefault(z) + q; (byDoc.TryGetValue(docNow, out var l) ? l : byDoc[docNow] = new()).Add(i); }
        foreach (var s in rep.Shipments(orderId))
            foreach (var z in s.Sets)
            {
                docNow = s.DocId;
                var q = z.Sets;
                if (chosen.TryGetValue(s.DocId, out var dv) && plans.FindIndex(p => dv == 0 ? p.Remainder : p.Id == dv) is var ci && ci >= 0)
                { var t = Math.Min(q, Math.Max(0, Cap(ci, z.Size))); if (t > 0) { Put(ci, z.Size, t); q -= t; } }
                for (var i = 0; i < plans.Count && q > 0; i++) { var t = Math.Min(q, Math.Max(0, Cap(i, z.Size))); if (t > 0) { Put(i, z.Size, t); q -= t; } }
                if (q > 0 && plans.Count > 0) Put(plans.Count - 1, z.Size, q);   // vượt kế hoạch (không xảy ra khi khai báo đúng đơn)
            }
        return (plans.Select((p, i) => new DeliveryStatus(p, shipped[i])).ToList(), byDoc);
    }

    /// <summary>Mã đợt dùng khi chọn ở phiếu xuất: id đợt, hoặc 0 = đợt "phần còn lại".</summary>
    public static long ChoiceId(DeliveryPlan p) => p.Id ?? 0;

    /// <summary>Đợt sớm nhất còn thiếu (gợi ý khi xuất).</summary>
    public DeliveryStatus? NextOpen(long orderId) => Status(orderId).FirstOrDefault(s => s.Left > 0);

    /// <summary>Có chia đợt chưa (ít nhất một đợt khai báo).</summary>
    public bool HasSchedule(long orderId) => Db.Scalar(c, "SELECT COUNT(*) FROM order_delivery WHERE order_id=$o", null, ("$o", orderId)) is long n && n > 0;

    /// <summary>Đợt giao đã chọn của một phiếu xuất (null = tự trừ).</summary>
    public string? DocDeliveryLabel(long docId)
    {
        var r = Db.Query(c, "SELECT delivery_id,order_id FROM fg_doc WHERE id=$d", x => (x.IsDBNull(0) ? (long?)null : x.GetInt64(0), x.GetInt64(1)), null, ("$d", docId)).FirstOrDefault();
        return r.Item1 is long dv ? Plans(r.Item2).FirstOrDefault(p => dv == 0 ? p.Remainder : p.Id == dv)?.Label : null;
    }
}
