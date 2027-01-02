using Microsoft.Data.Sqlite;
using QuanLyNPL.Core;

namespace QuanLyNPL.Data;

/// <summary>Tình trạng một đơn đang mở theo các "nỗi đau" của xưởng: thiếu NPL, may được bao nhiêu bộ, size chưa cấp đủ, tổ dư / thiếu, hao hụt vượt, cấp vượt đơn.</summary>
public sealed record OrderPulseRow(long Id, string No, string Customer, string Product, DateTime? Due, decimal OrderedSets,
    decimal IssuedPct, int SizesOpen, string SizesText, decimal? MaxSets, string Limiting,
    int ShortMaterials, string ShortText, int PlacesShort, int PlacesSurplus, string PlaceText,
    int LossLines, decimal LossQtyMaxPct, int OverIssues, bool Incomplete, string Status, string Severity, int Risk,
    string ShortStage = "", MaxSetsSummary? Max = null, string ShortSeverity = "", string ShortStatus = "", string IssuedText = "")
{
    /// <summary>Khâu quyết định số bộ làm hết được ("" = đủ mọi khâu hoặc chưa tính được).</summary>
    public string LimitStage => Max?.Binding?.Name ?? "";
    public string StageText => Max?.StageText ?? "";
}

/// <summary>Mã NPL đang thiếu cho các đơn đang mở: thiếu theo từng đơn và thiếu khi tính chung (nhiều đơn dùng chung một mã).</summary>
public sealed record ShortMaterialRow(string Code, string Name, string Unit, decimal OnHand, decimal RemainingNeed, decimal ShortCombined, decimal ShortByOrders, string Orders);

/// <summary>Tổ / nơi nhận đang dư hoặc thiếu NPL theo đơn (phải bù hoặc thu hồi).</summary>
public sealed record PlaceBalanceRow(long OrderId, string Order, long PlaceId, string Place, bool Short, int Materials, string Text);

/// <summary>Phiếu cấp vượt số lượng đơn (đã cho phép bằng lý do + PIN).</summary>
public sealed record OverIssueRow(string DocNo, string Order, string Place, DateTime At, string Reason);

public sealed record OrderPulse(
    IReadOnlyList<OrderPulseRow> Orders, IReadOnlyList<ShortMaterialRow> ShortMaterials, IReadOnlyList<PlaceBalanceRow> Places,
    int OpenOrders, int OrdersShort, int OrdersCannotFinish, decimal SetsAtRisk, int Incomplete, int PlacesShort, int PlacesSurplus,
    int LossLines, int LossOrders, int OverIssues, int ReadyToSettle, int DueSoonBehind, int Overdue, IReadOnlyList<OverIssueRow> OverDocs);

/// <summary>
/// Số liệu cho Tổng quan: lấy đơn hàng làm trung tâm. Dùng lại đúng các phép tính của màn Kiểm tra đáp ứng, Số bộ tối đa,
/// Tiến độ cấp phát theo size, Cân đối tổ, Hao hụt vượt định mức – không có công thức riêng để số liệu luôn khớp với màn chi tiết.
/// </summary>
public sealed class OrderPulseService(SqliteConnection c, OrderService orders, StockService stock, IssueService issue, ReportService reports)
{
    public const int DueSoonDays = 7;

    /// <summary>"Cắt: VAI 242,6 · Đóng gói: THE 400" – mã thiếu ghi theo khâu đầu tiên dùng nó.</summary>
    static string ShortByStage(IReadOnlyDictionary<string, List<string>> byMat, List<AvailabilityLine> lines)
    {
        var groups = lines.GroupBy(l => OrderStages.Name(OrderStages.Earliest(byMat, new[] { l.MaterialCode })))
            .OrderBy(g => Array.IndexOf(new[] { "Cắt", "Sản xuất", "Đóng gói", "" }, g.Key)).ToList();
        var shown = 0;
        var parts = groups.Select(g =>
        {
            var items = g.Take(Math.Max(1, 4 - shown)).Select(l => $"{l.MaterialCode} {AuditLog.N(l.Shortage)}").ToList();
            shown += items.Count;
            return (g.Key.Length > 0 ? g.Key + ": " : "") + string.Join(", ", items) + (g.Count() > items.Count ? " …" : "");
        });
        return string.Join(" · ", parts);
    }

    public OrderPulse Load(long? customerId, DateTime from, DateTime to)
    {
        var today = DateTime.Today;
        var toEx = to.Date.AddDays(1);
        var rows = new List<OrderPulseRow>();
        var places = new List<PlaceBalanceRow>();
        var need = new Dictionary<string, (decimal remaining, decimal shortByOrders, List<string> orders)>(StringComparer.Ordinal);

        var loss = reports.LossReport(new ReportFilter(from, to, CustomerId: customerId)).Rows
            .GroupBy(r => (string)r[0]!).ToDictionary(g => g.Key, g => (n: g.Count(), pct: g.Max(r => r[8] is decimal p ? p : 0m)));
        var overDocs = Db.Query(c, @"SELECT d.order_id,d.created_at,d.doc_no,o.order_no,COALESCE(p.name,''),d.over_reason,o.customer_id FROM stock_doc d
                                 JOIN ""order"" o ON o.id=d.order_id LEFT JOIN place p ON p.id=d.issue_place_id
                                 WHERE d.over_reason IS NOT NULL AND d.status='CONFIRMED' AND d.cancelled_by IS NULL",
                r => (order: r.GetInt64(0), at: Db.Date(r.GetString(1)), doc: r.GetString(2), no: r.GetString(3), place: r.GetString(4), reason: r.GetString(5), cust: r.GetInt64(6)))
            .Where(x => x.at >= from.Date && x.at < toEx && (customerId is null || x.cust == customerId)).OrderByDescending(x => x.at).ToList();
        var over = overDocs.GroupBy(x => x.order).ToDictionary(g => g.Key, g => g.Count());

        using var scope = stock.ReadScope();
        foreach (var o in new Queries(c).Orders(status: "OPEN").Where(o => customerId is null || o.CustomerId == customerId))
        {
            var snap = orders.LoadSnapshot(o.Id);
            var demand = OrderService.Calculate(snap, orders.LoadLines(o.Id));
            var byMat = OrderStages.ByMaterial(demand, orders.BomTypes(snap));
            var incomplete = !demand.OrderComplete || demand.IncompleteMaterials.Count > 0;

            // Thiếu NPL để cấp (như Kiểm tra đáp ứng)
            var shortLines = new List<AvailabilityLine>();
            var pos = stock.Positions(o.Id, demand.TotalByMaterial.Keys.Union(demand.Sources.Select(x => x.MaterialCode)).Distinct()).ToDictionary(p => p.MaterialCode);
            if (demand.OrderComplete)
            {
                var chk = Stock.Check(demand, demand.TotalByMaterial.Keys.Select(k => pos[k]).ToList());
                shortLines = chk.Lines.Where(l => !l.Incomplete && l.Shortage > 0).OrderByDescending(l => l.Shortage).ToList();
                foreach (var l in chk.Lines.Where(l => !l.Incomplete))
                {
                    var rem = Math.Max(0m, l.Demand - l.Issued);
                    if (rem <= 0 && l.Shortage <= 0) continue;
                    need.TryGetValue(l.MaterialCode, out var cur);
                    cur.orders ??= new();
                    if (l.Shortage > 0 && o.Planned) cur.orders.Add($"{o.No} thiếu {AuditLog.N(l.Shortage)}");
                    need[l.MaterialCode] = (cur.remaining + (o.Planned ? rem : 0m), cur.shortByOrders + l.Shortage, cur.orders);
                }
            }

            // Số bộ may được tối đa từ đã cấp + tồn khả dụng (như màn Số bộ tối đa)
            decimal? maxSets = null; var limiting = ""; MaxSetsSummary? max = null;
            if (!incomplete)
            {
                var m = ReportService.MaxSetsSummaryOf(demand, o.TotalSets, pos, byMat);
                if (m.Complete) { maxSets = m.MaxSets; max = m; limiting = string.Join(", ", m.Limiting.Take(3)); }
            }
            // Thiếu NPL của BOM khâu nào thì báo khâu đó; nhiều khâu cùng thiếu thì báo khâu sớm nhất (thiếu NPL cắt là chưa bắt đầu được)
            var shortType = OrderStages.Earliest(byMat, shortLines.Select(l => l.MaterialCode));
            var shortStage = OrderStages.Name(shortType);
            // Màu: Đóng gói vàng; Cắt / Sản xuất theo % số bộ làm được / tổng đơn – khâu nào thiếu đỏ thì cả đơn đỏ
            var shortTypes = shortLines.SelectMany(l => byMat.TryGetValue(l.MaterialCode, out var st) ? st : new List<string>()).Distinct().ToList();
            var shortSev = shortLines.Count == 0 ? "ok" : max is null || shortTypes.Count == 0 ? "bad" : max.SeverityOf(shortTypes);
            var shortPct = OrderStages.PctText(shortType, max);
            var shortStatus = shortStage.Length > 0 ? $"Thiếu NPL khâu {shortStage}" + (shortPct.Length > 0 ? $" ({shortPct})" : "") : "Thiếu NPL";
            var stageRank = shortStage switch { "Cắt" => 2, "Sản xuất" => 1, _ => 0 };

            // Tiến độ cấp theo size (như Tiến độ cấp phát theo size)
            var prog = issue.Progress(o.Id);
            var ordered = prog.Sum(p => p.P.Ordered); var issued = prog.Sum(p => Math.Min(p.P.Issued, p.P.Ordered));
            var pct = Num.PctDone(issued, ordered);   // còn thiếu thì < 100 (cảnh báo quá hạn / sắp đến hạn chưa cấp đủ)
            var open = prog.Where(p => p.P.Ordered - p.P.Issued > 0).ToList();
            var sizesText = string.Join(", ", open.GroupBy(p => p.P.Size).Take(6).Select(g => $"{g.Key} còn {AuditLog.N(g.Max(p => p.P.Ordered - p.P.Issued))}"))
                            + (open.Select(p => p.P.Size).Distinct().Count() > 6 ? " …" : "");

            // Tổ dư / thiếu (như Cân đối tổ)
            var settle = issue.Settlement(o.Id).Where(s => s.PlaceId is not null).ToList();
            foreach (var g in settle.Where(s => s.Due != 0).GroupBy(s => (s.PlaceId, s.Place, isShort: s.Due < 0)))
                places.Add(new(o.Id, o.No, g.Key.PlaceId!.Value, g.Key.Place, g.Key.isShort, g.Count(),
                    string.Join(", ", g.Take(4).Select(s => $"{s.Material} {AuditLog.N(Math.Abs(s.Due))} {s.Unit}")) + (g.Count() > 4 ? " …" : "")));
            var pShort = settle.Where(s => s.Due < 0).Select(s => s.PlaceId).Distinct().Count();
            var pSurplus = settle.Where(s => s.Due > 0).Select(s => s.PlaceId).Distinct().Count();
            var placeText = string.Join("; ", places.Where(p => p.OrderId == o.Id).Select(p => $"{p.Place} {(p.Short ? "thiếu" : "dư")} {p.Materials} mã"));

            var (lossN, lossPct) = loss.TryGetValue(o.No, out var lv) ? lv : (0, 0m);
            var overN = over.GetValueOrDefault(o.Id);
            var ready = prog.Count > 0 && prog.All(p => p.P.Ordered - p.P.Issued <= 0 && p.P.Draft == 0) && settle.All(s => s.Due == 0);
            var late = o.DueDate is DateTime due && pct < 100 && due.Date < today;
            var soon = o.DueDate is DateTime due2 && pct < 100 && due2.Date >= today && (due2.Date - today).TotalDays <= DueSoonDays;
            var cannotFinish = maxSets is decimal mx && mx < o.TotalSets;

            var (status, sev, risk) =
                incomplete ? ("Thiếu dữ liệu BOM", "bad", 90) :
                late ? ("Quá hạn giao, chưa cấp đủ", "bad", 85) :
                shortLines.Count > 0 && shortSev == "bad" ? (shortStatus, "bad", 80 + stageRank) :
                pShort > 0 ? ("Tổ đang thiếu NPL", "bad", 70) :
                shortLines.Count > 0 ? (shortStatus, "warn", 62 + stageRank) :
                soon ? ("Sắp đến hạn, chưa cấp đủ", "warn", 60) :
                pSurplus > 0 ? ("Tổ đang dư NPL", "warn", 50) :
                lossN > 0 || overN > 0 ? ("Có hao hụt / cấp vượt", "warn", 40) :
                ready ? ("Sẵn sàng quyết toán", "ok", 10) :
                issued == 0 ? ("Chưa cấp", "muted", 20) : ("Đang cấp", "ok", 30);

            rows.Add(new(o.Id, o.No, o.CustomerCode, o.ProductCode, o.DueDate, o.TotalSets, pct, open.Select(p => p.P.Size).Distinct().Count(), sizesText,
                maxSets, limiting, shortLines.Count,
                ShortByStage(byMat, shortLines),
                pShort, pSurplus, placeText, lossN, lossPct, overN, incomplete, status, sev, risk + (cannotFinish ? 5 : 0), shortStage, max,
                shortLines.Count > 0 ? shortSev : "", shortLines.Count > 0 ? shortStatus : "", StageIssued.Line(StageIssued.Of(prog))));
        }

        var mats = Db.Query(c, "SELECT code,name,unit FROM material", r => (code: r.GetString(0), name: r.GetString(1), unit: r.GetString(2)))
            .ToDictionary(m => m.code, StringComparer.Ordinal);
        var onHand = reports.OnHandAll(); var free = reports.PlanFree(reports.OpenPlan());
        var shortMats = need.Select(kv =>
            {
                var oh = onHand.GetValueOrDefault(kv.Key);
                var comb = Math.Max(0m, kv.Value.remaining - Math.Max(0m, free.GetValueOrDefault(kv.Key)));
                var m = mats.GetValueOrDefault(kv.Key);
                return new ShortMaterialRow(kv.Key, m.name ?? "", m.unit ?? "", oh, kv.Value.remaining, comb, kv.Value.shortByOrders, string.Join("; ", kv.Value.orders));
            })
            .Where(x => x.ShortCombined > 0 || x.ShortByOrders > 0)
            .OrderByDescending(x => Math.Max(x.ShortCombined, x.ShortByOrders) / Math.Max(1m, x.RemainingNeed)).ThenBy(x => x.Code, StringComparer.Ordinal).ToList();

        rows = rows.OrderByDescending(r => r.Risk).ThenBy(r => r.Due ?? DateTime.MaxValue).ThenBy(r => r.No, StringComparer.Ordinal).ToList();
        return new(rows, shortMats, places.OrderByDescending(p => p.Short).ThenBy(p => p.Order, StringComparer.Ordinal).ToList(),
            rows.Count, rows.Count(r => r.ShortMaterials > 0), rows.Count(r => r.MaxSets is decimal m && m < r.OrderedSets),
            rows.Where(r => r.MaxSets is decimal m && m < r.OrderedSets).Sum(r => r.OrderedSets - r.MaxSets!.Value),
            rows.Count(r => r.Incomplete), places.Count(p => p.Short), places.Count(p => !p.Short),
            rows.Sum(r => r.LossLines), rows.Count(r => r.LossLines > 0), rows.Sum(r => r.OverIssues), rows.Count(r => r.Status == "Sẵn sàng quyết toán"),
            rows.Count(r => r.Status == "Sắp đến hạn, chưa cấp đủ" || (r.Due is DateTime d && d.Date >= today && (d.Date - today).TotalDays <= DueSoonDays && r.IssuedPct < 100)),
            rows.Count(r => r.Due is DateTime d && d.Date < today && r.IssuedPct < 100),
            overDocs.Select(x => new OverIssueRow(x.doc, x.no, x.place, x.at, x.reason)).ToList());
    }
}
