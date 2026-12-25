using Microsoft.Data.Sqlite;

namespace QuanLyNPL.Data;

/// <summary>Một đợt giao hàng (phiếu xuất thành phẩm chưa hủy): số bộ theo size, thùng / kiện.</summary>
public sealed record FgShipment(long DocId, string DocNo, DateTime At, long OrderId, IReadOnlyList<FgSizeSets> Sets, IReadOnlyList<FgPack> Packs)
{
    public decimal Total => Sets.Sum(s => s.Sets);
}

/// <summary>
/// Báo cáo kho thành phẩm: nhập – xuất theo kỳ (từng phiếu / dòng), tổng hợp theo đơn, giao hàng theo khách (đã giao / còn lại so với đơn).
/// Phiếu đã hủy không tính. Nhập tính theo chiếc (chủng loại × size), xuất tính theo bộ (thùng / kiện + bộ xuất lẻ).
/// </summary>
public sealed class FgReportService(SqliteConnection c, FinishedGoodsService fg)
{
    static DateTime End(DateTime? to) => to?.Date.AddDays(1) ?? DateTime.MaxValue;
    static bool In(DateTime at, DateTime? from, DateTime? to) => at >= (from?.Date ?? DateTime.MinValue) && at < End(to);

    List<OrderRow> Orders(long? customerId, long? orderId) =>
        new Queries(c).Orders(customerId).Where(o => orderId is null || o.Id == orderId).ToList();


    List<string> Filters(DateTime? from, DateTime? to, long? customerId, long? orderId)
    {
        var f = new List<string>();
        f.Add(from is null && to is null ? "Mọi thời gian" : $"Từ {(from is DateTime a ? a.ToString("dd/MM/yyyy") : "…")} đến {(to is DateTime b ? b.ToString("dd/MM/yyyy") : "…")}");
        if (customerId is null && orderId is null) f.Add("Mọi khách hàng, mọi đơn hàng");   // khách / đơn đã chọn: in ở khối thông tin đầu báo cáo (Info)
        return f;
    }

    /// <summary>Các đợt giao (phiếu xuất chưa hủy) của đơn, theo thời gian.</summary>
    public List<FgShipment> Shipments(long orderId)
    {
        var packs = fg.Packs(orderId);
        var order = fg.Sizes(orderId).Select((s, i) => (s.Size, i)).ToDictionary(x => x.Size, x => x.i);
        return fg.Docs(orderId, "OUT").Where(d => !d.Cancelled).OrderBy(d => d.CreatedAt).ThenBy(d => d.Id).Select(d =>
        {
            var mine = packs.Where(p => p.OutDocNo == d.DocNo).ToList();
            var loose = fg.DocLines(d.Id).Select(l => new FgSizeSets(l.Size, l.Qty));
            var sets = mine.SelectMany(p => p.Lines).Concat(loose).GroupBy(l => l.Size).OrderBy(g => order.GetValueOrDefault(g.Key, 999))
                .Select(g => new FgSizeSets(g.Key, g.Sum(l => l.Sets))).ToList();
            return new FgShipment(d.Id, d.DocNo, d.CreatedAt, orderId, sets, mine);
        }).ToList();
    }

    static string PackRanges(IEnumerable<FgPack> packs) =>
        string.Join("; ", packs.GroupBy(p => p.Kind).OrderByDescending(g => g.Key).Select(g => $"{FinishedGoodsService.KindLabel(g.Key)} {FinishedGoodsService.Ranges(g.Select(p => p.No))}"));

    /// <summary>
    /// Nhập – xuất thành phẩm theo kỳ: mỗi dòng nhập = chủng loại × size (chiếc); mỗi dòng xuất = size (bộ) kèm dãy thùng / kiện chứa size đó.
    /// <paramref name="type"/>: "IN" / "OUT" / null (cả hai).
    /// </summary>
    public ReportTable Movements(DateTime? from = null, DateTime? to = null, long? customerId = null, long? orderId = null, string? type = null)
    {
        var rows = new List<(DateTime at, long id, object?[] r)>();
        foreach (var o in Orders(customerId, orderId))
        {
            var names = fg.Variants(o.Id).ToDictionary(v => v.Code, v => v.Name);
            var order = fg.Sizes(o.Id).Select((s, i) => (s.Size, i)).ToDictionary(x => x.Size, x => x.i);
            if (type is null or "IN")
                foreach (var d in fg.Docs(o.Id, "IN").Where(d => !d.Cancelled && In(d.CreatedAt, from, to)))
                    foreach (var l in fg.DocLines(d.Id).OrderBy(l => l.Variant).ThenBy(l => order.GetValueOrDefault(l.Size, 999)))
                        rows.Add((d.CreatedAt, d.Id, new object?[] { d.CreatedAt.Date, d.DocNo, "Nhập" }.Concat(FinishedGoodsService.OrderCols(o)).Concat(new object?[] {
                            $"{l.Variant} – {names.GetValueOrDefault(l.Variant, l.Variant)}", l.Size, l.Qty, null, null, d.Place, d.Reason ?? d.Note }).ToArray()));
            if (type is null or "OUT")
            {
                var docs = fg.Docs(o.Id, "OUT").ToDictionary(d => d.Id);
                foreach (var s in Shipments(o.Id).Where(s => In(s.At, from, to)))
                    foreach (var z in s.Sets)
                        rows.Add((s.At, s.DocId, new object?[] { s.At.Date, s.DocNo, "Xuất" }.Concat(FinishedGoodsService.OrderCols(o)).Concat(new object?[] {
                            "(Bộ)", z.Size, null, z.Sets, PackRanges(s.Packs.Where(p => p.Lines.Any(l => l.Size == z.Size))), docs[s.DocId].Place, docs[s.DocId].Reason ?? docs[s.DocId].Note }).ToArray()));
            }
        }
        var label = type switch { "IN" => "Nhập thành phẩm", "OUT" => "Xuất thành phẩm", _ => "Nhập – xuất thành phẩm" };
        return new ReportTable(label, Filters(from, to, customerId, orderId).Append("Nhập tính theo chiếc; xuất tính theo bộ (thùng / kiện + xuất lẻ); không tính phiếu đã hủy").ToList(),
            new[] { "Ngày", "Số phiếu", "Loại" }.Concat(FinishedGoodsService.OrderHeads).Concat(new[] { "Chủng loại", "Size", "Nhập (chiếc)", "Xuất (bộ)", "Thùng / kiện", "Nơi giao / nhận", "Ghi chú / lý do" }).ToArray(),
            rows.OrderBy(x => x.at).ThenBy(x => x.id).Select(x => x.r).ToList()) with { Dept = FinishedGoodsService.ReportDept, Signers = FinishedGoodsService.ReportSigners, Info = FinishedGoodsService.ReportInfo(c, customerId, orderId), OrderId = orderId, CustomerId = customerId };
    }

    /// <summary>Tổng hợp nhập – xuất theo đơn trong kỳ.</summary>
    public ReportTable Summary(DateTime? from = null, DateTime? to = null, long? customerId = null, long? orderId = null)
    {
        var rows = new List<object?[]>();
        foreach (var o in Orders(customerId, orderId))
        {
            var ins = fg.Docs(o.Id, "IN").Where(d => !d.Cancelled && In(d.CreatedAt, from, to)).ToList();
            var outs = Shipments(o.Id).Where(s => In(s.At, from, to)).ToList();
            if (ins.Count == 0 && outs.Count == 0) continue;
            rows.Add(FinishedGoodsService.OrderCols(o).Concat(new object?[] { o.TotalSets, (decimal)ins.Count, ins.Sum(d => d.Qty), (decimal)outs.Count, outs.Sum(s => s.Total),
                (decimal)outs.Sum(s => s.Packs.Count), o.Status == "OPEN" ? "Đang mở" : "Đã đóng" }).ToArray());
        }
        return new ReportTable("Tổng hợp nhập – xuất thành phẩm theo đơn", Filters(from, to, customerId, orderId),
            FinishedGoodsService.OrderHeads.Concat(new[] { "Số bộ đơn", "Phiếu nhập", "Nhập (chiếc)", "Phiếu xuất", "Xuất (bộ)", "Thùng / kiện xuất", "Trạng thái đơn" }).ToArray(), rows) with { Dept = FinishedGoodsService.ReportDept, Signers = FinishedGoodsService.ReportSigners, Info = FinishedGoodsService.ReportInfo(c, customerId, orderId), OrderId = orderId, CustomerId = customerId };
    }

    /// <summary>
    /// Giao hàng theo khách: mỗi đơn – số bộ đơn, đã giao (lũy kế), còn lại, giao trong kỳ, các đợt giao, tình trạng (đã giao đủ / đang giao / chưa giao / quá hạn).
    /// Gồm đơn đang mở và đơn đã đóng có giao trong kỳ.
    /// </summary>
    public ReportTable Deliveries(DateTime? from = null, DateTime? to = null, long? customerId = null, long? orderId = null)
    {
        var rows = new List<object?[]>();
        var today = DateTime.Today;
        foreach (var o in Orders(customerId, orderId).OrderBy(o => o.CustomerCode, StringComparer.Ordinal).ThenBy(o => o.DueDate ?? DateTime.MaxValue))
        {
            var sh = Shipments(o.Id);
            var inPeriod = sh.Where(s => In(s.At, from, to)).ToList();
            if (o.Status != "OPEN" && inPeriod.Count == 0) continue;
            var done = sh.Sum(s => s.Total);
            var left = Math.Max(0, o.TotalSets - done);
            var dlv = new DeliveryService(c, new OrderService(c), this);
            var st = dlv.HasSchedule(o.Id) ? dlv.Status(o.Id) : null;
            var late = st?.FirstOrDefault(x => x.Left > 0 && x.Plan.Due is DateTime pd && pd.Date < today);
            var next = st?.FirstOrDefault(x => x.Left > 0);
            var status = left == 0 && o.TotalSets > 0 ? "Đã giao đủ" : late is not null ? "Quá hạn đợt" : st is null && o.DueDate is DateTime due && due.Date < today ? "Quá hạn" : done > 0 ? "Đang giao" : "Chưa giao";
            // Trễ hạn (ngày): chưa giao đủ → hôm nay − hạn (đợt quá hạn sớm nhất nếu có lịch giao); đã giao đủ → ngày giao cuối − hạn giao (0 = đúng hạn)
            decimal? lateDays = left > 0
                ? (late?.Plan.Due ?? (st is null ? o.DueDate : null)) is DateTime ld && ld.Date < today ? (today - ld.Date).Days : null
                : o.TotalSets > 0 && sh.Count > 0 && o.DueDate is DateTime fd ? Math.Max(0, (sh[^1].At.Date - fd.Date).Days) : null;
            // Đợt kế tiếp đứng cạnh Tình trạng ("Quá hạn đợt" đọc liền đợt nào); Các đợt giao (đã gồm lần giao gần nhất) để cuối – thấy ở khổ 1366
            rows.Add(FinishedGoodsService.OrderCols(o).Concat(new object?[] { status,
                next is null ? (st is null ? "" : "Đã giao đủ mọi đợt") : $"{next.Plan.Label}: còn {AuditLog.N(next.Left)} / {AuditLog.N(next.Plan.Total)} bộ",
                lateDays, o.TotalSets, done, left,
                o.TotalSets == 0 ? null : Num.PctDone(done, o.TotalSets), (decimal)sh.Count, inPeriod.Sum(s => s.Total),
                string.Join("; ", sh.Select(s => $"{s.At:dd/MM}: {AuditLog.N(s.Total)} bộ ({s.DocNo})")) }).ToArray());
        }
        return new ReportTable("Giao hàng theo khách", Filters(from, to, customerId, orderId).Append("Đã giao, còn lại tính lũy kế; \"Giao trong kỳ\" theo khoảng ngày đã chọn; Trễ hạn: chưa giao đủ tính đến hôm nay, đã giao đủ tính đến lần giao cuối (0 = đúng hạn)").ToList(),
            FinishedGoodsService.OrderHeads.Concat(new[] { "Tình trạng", "Đợt kế tiếp (lịch giao)", "Trễ hạn (ngày)", "Số bộ đơn", "Đã giao (bộ)", "Còn lại (bộ)", "Đã giao %", "Số đợt", "Giao trong kỳ (bộ)", "Các đợt giao" }).ToArray(), rows) with { Dept = FinishedGoodsService.ReportDept, Signers = FinishedGoodsService.ReportSigners, Info = FinishedGoodsService.ReportInfo(c, customerId, orderId), OrderId = orderId, CustomerId = customerId };
    }
}
