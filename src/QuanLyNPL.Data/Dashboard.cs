using Microsoft.Data.Sqlite;

namespace QuanLyNPL.Data;

public sealed record DashFilter(DateTime From, DateTime To, long? CustomerId = null, string? Group = null, string? Unit = null, bool ByMonth = false, int SlowDays = 90);
public sealed record DashPoint(string Label, decimal In, decimal Out);
public sealed record DashBar(string Label, decimal Value, string? Note = null);

/// <summary>Số liệu Tổng quan kho. Số lượng chỉ cộng trong một ĐVT (Unit) – không cộng lẫn m / cái / cuộn.</summary>
public sealed record DashData(
    int Materials, int MaterialsInStock, IReadOnlyList<(string Unit, decimal Qty, int Codes)> StockByUnit,
    int ReceiptsToday, int IssuesToday, int ReceiptsInPeriod, int IssuesInPeriod, decimal InQty, decimal OutQty,
    int Low, int Out, int Over, int Slow, int NoThreshold,
    int DraftIn, int DraftOut, int DraftOther, int OpenOrders, int OrdersShort,
    string Unit, IReadOnlyList<string> Units, IReadOnlyList<DashPoint> Trend, IReadOnlyList<DashBar> ByGroup, IReadOnlyList<DashBar> TopIssued, IReadOnlyList<DashBar> TopStock);

public sealed class DashboardService(SqliteConnection c, StockService stock)
{
    public DashData Load(DashFilter f, OrderService? orders = null)
    {
        var from = f.From.Date; var toEx = f.To.Date.AddDays(1); var today = DateTime.Today;
        var mats = Db.Query(c, @"SELECT m.id,m.code,m.name,m.unit,COALESCE(m.grp,'(chưa phân nhóm)'),m.min_qty,m.max_qty FROM material m
                                 WHERE m.active=1 AND ($k IS NULL OR m.customer_id=$k) AND ($g IS NULL OR m.grp=$g)",
            r => (id: r.GetInt64(0), code: r.GetString(1), name: r.GetString(2), unit: r.GetString(3), grp: r.GetString(4),
                  min: r.IsDBNull(5) ? (decimal?)null : Db.D(r.GetString(5)), max: r.IsDBNull(6) ? (decimal?)null : Db.D(r.GetString(6))), null, ("$k", f.CustomerId), ("$g", f.Group));
        var ids = mats.Select(m => m.id).ToHashSet();
        var txns = Db.Query(c, @"SELECT t.material_id,d.id,d.type,t.qty_signed,t.created_at,COALESCE(d.kind,''),COALESCE(d.sub_kind,'') FROM stock_txn t JOIN stock_doc d ON d.id=t.doc_id",
            r => (mid: r.GetInt64(0), doc: r.GetInt64(1), type: r.GetString(2), q: Db.D(r.GetString(3)), at: Db.Date(r.GetString(4)), kind: r.GetString(5), sub: r.GetString(6)))
            .Where(t => ids.Contains(t.mid)).ToList();
        var onHand = txns.GroupBy(t => t.mid).ToDictionary(g => g.Key, g => g.Sum(t => t.q));
        decimal OH(long id) => onHand.GetValueOrDefault(id);

        var stockByUnit = mats.GroupBy(m => m.unit).Select(g => (g.Key, g.Sum(m => OH(m.id)), g.Count(m => OH(m.id) > 0))).OrderByDescending(x => x.Item3).ToList();
        var units = mats.Select(m => m.unit).Distinct().OrderBy(u => u).ToList();
        var unit = f.Unit is not null && units.Contains(f.Unit) ? f.Unit : stockByUnit.FirstOrDefault().Key ?? "";

        // Phiếu thật (không tính phiếu đảo / tồn đầu kỳ) – đếm theo ngày chứng từ
        bool Real(string kind, string sub) => kind != StockService.ReversalKind && sub != StockService.OpeningKind;
        var inTx = txns.Where(t => t.type == "IN" && Real(t.kind, t.sub)).ToList();
        var outTx = txns.Where(t => t.type == "OUT" && Real(t.kind, t.sub)).ToList();
        int Docs(IEnumerable<(long mid, long doc, string type, decimal q, DateTime at, string kind, string sub)> l, DateTime a, DateTime b) => l.Where(t => t.at >= a && t.at < b).Select(t => t.doc).Distinct().Count();
        var unitIds = mats.Where(m => m.unit == unit).Select(m => m.id).ToHashSet();
        var inP = inTx.Where(t => t.at >= from && t.at < toEx && unitIds.Contains(t.mid)).Sum(t => t.q);
        var outP = -outTx.Where(t => t.at >= from && t.at < toEx && unitIds.Contains(t.mid)).Sum(t => t.q);

        // Ngưỡng tồn: sắp hết theo khả dụng (tồn − giữ kho − phiếu xuất nháp), vượt tối đa theo tồn thực tế
        var held = Db.Query(c, $@"SELECT l.material_id,{StockService.HeldQty} FROM stock_doc_line l JOIN stock_doc d ON d.id=l.doc_id WHERE d.type='OUT' AND d.status='DRAFT'
                                  UNION ALL SELECT material_id,qty FROM reservation WHERE active=1", r => (mid: r.GetInt64(0), q: Db.D(r.GetString(1))))
            .GroupBy(x => x.mid).ToDictionary(g => g.Key, g => g.Sum(x => x.q));
        int low = 0, outOfStock = 0, over = 0, none = 0;
        foreach (var m in mats)
        {
            var lv = ReportService.Level(OH(m.id) - held.GetValueOrDefault(m.id), OH(m.id), m.min, m.max);
            if (lv == "Sắp hết") low++; else if (lv == "Hết hàng") outOfStock++; else if (lv == "Vượt tối đa") over++; else if (lv == "") none++;
        }
        // Chậm luân chuyển: còn tồn, không xuất trong SlowDays ngày (chưa xuất bao giờ: tính từ lần nhập đầu)
        var lastOut = outTx.GroupBy(t => t.mid).ToDictionary(g => g.Key, g => g.Max(t => t.at));
        var firstTx = txns.GroupBy(t => t.mid).ToDictionary(g => g.Key, g => g.Min(t => t.at));
        var slow = mats.Count(m => OH(m.id) > 0 && (lastOut.TryGetValue(m.id, out var lo) ? lo : firstTx.GetValueOrDefault(m.id, today)) < today.AddDays(-f.SlowDays));

        // Việc chờ xử lý
        var drafts = Db.Query(c, "SELECT type,COUNT(*) FROM stock_doc WHERE status='DRAFT' AND ($k IS NULL OR customer_id=$k) GROUP BY type", r => (t: r.GetString(0), n: r.GetInt32(1)), null, ("$k", f.CustomerId));
        var openOrders = Db.Query(c, "SELECT id FROM \"order\" WHERE status='OPEN' AND ($k IS NULL OR customer_id=$k)", r => r.GetInt64(0), null, ("$k", f.CustomerId));
        var ordersShort = 0;
        if (orders is not null)
        {
            using var scope = stock.ReadScope();
            foreach (var o in openOrders)
                try { if (stock.CheckOrder(o, orders).Lines.Any(l => !l.Incomplete && l.Shortage > 0)) ordersShort++; }
                catch (BusinessException) { ordersShort++; }   // không tính được nhu cầu (thiếu cấu hình) cũng là đơn cần xem, không bỏ qua im lặng
        }

        // Biểu đồ (theo ĐVT đang chọn)
        var trend = new List<DashPoint>();
        if (f.ByMonth)
            for (var d = new DateTime(from.Year, from.Month, 1); d < toEx; d = d.AddMonths(1))
            {
                var e = d.AddMonths(1);
                trend.Add(new(d.ToString("MM/yy"), inTx.Where(t => t.at >= d && t.at < e && unitIds.Contains(t.mid)).Sum(t => t.q), -outTx.Where(t => t.at >= d && t.at < e && unitIds.Contains(t.mid)).Sum(t => t.q)));
            }
        else
            for (var d = from; d < toEx; d = d.AddDays(1))
            {
                var e = d.AddDays(1);
                trend.Add(new(d.ToString("dd/MM"), inTx.Where(t => t.at >= d && t.at < e && unitIds.Contains(t.mid)).Sum(t => t.q), -outTx.Where(t => t.at >= d && t.at < e && unitIds.Contains(t.mid)).Sum(t => t.q)));
            }
        var um = mats.Where(m => m.unit == unit).ToList();
        var byGroup = um.GroupBy(m => m.grp).Select(g => new DashBar(g.Key, g.Sum(m => OH(m.id)), $"{g.Count()} mã")).Where(b => b.Value != 0).OrderByDescending(b => b.Value).ToList();
        var issued = outTx.Where(t => t.at >= from && t.at < toEx).GroupBy(t => t.mid).ToDictionary(g => g.Key, g => -g.Sum(t => t.q));
        var topIssued = um.Select(m => new DashBar(m.code, issued.GetValueOrDefault(m.id), m.name)).Where(b => b.Value > 0).OrderByDescending(b => b.Value).Take(10).ToList();
        var topStock = um.Select(m => new DashBar(m.code, OH(m.id), m.name)).Where(b => b.Value > 0).OrderByDescending(b => b.Value).Take(10).ToList();

        return new DashData(mats.Count, mats.Count(m => OH(m.id) > 0), stockByUnit,
            Docs(inTx, today, today.AddDays(1)), Docs(outTx, today, today.AddDays(1)), Docs(inTx, from, toEx), Docs(outTx, from, toEx), inP, outP,
            low, outOfStock, over, slow, none,
            drafts.Where(d => d.t == "IN").Sum(d => d.n), drafts.Where(d => d.t == "OUT").Sum(d => d.n), drafts.Where(d => d.t is not ("IN" or "OUT")).Sum(d => d.n),
            openOrders.Count, ordersShort, unit, units, trend, byGroup, topIssued, topStock);
    }
}
