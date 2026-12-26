using Microsoft.Data.Sqlite;
using QuanLyNPL.Core;

namespace QuanLyNPL.Data;

/// <summary>Xuất bù · Trả NPL · Điều chuyển NPL dư · Thao tác nhanh.</summary>
public sealed partial class IssueService
{
    // ---------------- Xuất bù ----------------

    (long order, string scope, long? place, long? toPlace) SourceIssue(long refDocId)
    {
        var o = Db.Query(c, "SELECT order_id,scope,status,type,issue_place_id,ref_doc_id,to_place_id FROM stock_doc WHERE id=$i",
            r => (order: r.IsDBNull(0) ? (long?)null : r.GetInt64(0), scope: r.IsDBNull(1) ? null : r.GetString(1), st: r.GetString(2), t: r.GetString(3),
                  place: r.IsDBNull(4) ? (long?)null : r.GetInt64(4), refd: !r.IsDBNull(5), to: r.IsDBNull(6) ? (long?)null : r.GetInt64(6)), null, ("$i", refDocId)).SingleOrDefault();
        if (o == default || o.order is null || o.scope is null || o.t != "OUT" || o.st != "CONFIRMED" || o.refd || Db.Scalar(c, "SELECT cancelled_by FROM stock_doc WHERE id=$i", null, ("$i", refDocId)) is long)
            throw new BusinessException("Xuất bù phải liên kết một phiếu cấp phát theo đơn đã xác nhận.");
        return (o.order.Value, IssueScopes.Ledger(o.scope), o.place, o.to);
    }

    /// <summary>Cảnh báo trước khi lập xuất bù. Bù thiếu: không vượt phần đang thiếu của nơi nhận. Bù hao hụt: NPL phải có trong định mức đã cấp cho nơi nhận.</summary>
    public List<string> SupplementWarnings(long refDocId, IReadOnlyList<(string material, decimal qty)> lines, SupplementKind kind)
    {
        var (order, scope, place, _) = SourceIssue(refDocId);
        var cat = new CatalogRepository(c);
        var w = new List<string>();
        foreach (var (m, q) in lines)
        {
            var mid = cat.MaterialId(m);
            if (kind == SupplementKind.BuThieu)
            {
                var shortage = Math.Max(0m, -stock.CarryClosing(order, mid, scope, place));
                if (q > shortage) w.Add($"{m}: bù thiếu {AuditLog.N(q)} vượt phần đang thiếu {AuditLog.N(shortage)} của nơi nhận này.");
            }
            else if (stock.CarryAccountedDemand(order, mid, scope, place) <= 0)
                w.Add($"{m}: không có trong định mức đã cấp cho nơi nhận này.");
        }
        return w;
    }

    /// <summary>
    /// Xuất bù: phiếu bổ sung liên kết phiếu cấp gốc, cùng đơn / nơi nhận / loại BOM. Loại bù quyết định cách ghi sổ cân đối.
    /// Cấp thêm ngoài định mức (<see cref="SupplementKind.BuHaoHut"/>) bắt buộc có lý do (PIN quản lý kiểm ở giao diện, như cấp vượt đơn).
    /// </summary>
    public long CreateSupplement(long refDocId, string docNo, IReadOnlyList<(string material, decimal qty)> lines, SupplementKind kind = SupplementKind.BuThieu, string? reason = null)
    {
        var (order, _, place, toPlace) = SourceIssue(refDocId);
        var scope = (string)Db.Scalar(c, "SELECT scope FROM stock_doc WHERE id=$i", null, ("$i", refDocId))!;   // ghi theo phiếu gốc để hiển thị
        OrderService.RequireOpen(c, order);
        var extra = kind == SupplementKind.BuHaoHut;
        reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (extra && reason is null) throw new BusinessException(ExtraIssue.Label + " phải có lý do (hỏng hóc, mất mát…).");
        using var tx = Db.Begin(c);
        var id = stock.CreateDraft("OUT", docNo, lines, order, extra ? $"{ExtraIssue.Label} – {reason}" : "Bù thiếu");
        Db.Exec(c, "UPDATE stock_doc SET scope=$s, ref_doc_id=$r, issue_place_id=$p, to_place_id=$tp, sub_kind=$k, extra_reason=$x WHERE id=$i", tx,
            ("$s", scope), ("$r", refDocId), ("$p", place), ("$tp", toPlace ?? place), ("$k", extra ? "BU_HAO_HUT" : "BU_THIEU"), ("$x", extra ? reason : null), ("$i", id));
        if (extra)
            AuditLog.Write(c, "stock_doc", ExtraIssue.Label, docNo, null,
                $"{Db.Scalar(c, "SELECT name FROM place WHERE id=$p", tx, ("$p", place)) ?? ""}: " + string.Join("; ", lines.Select(l => $"{l.material} {AuditLog.N(l.qty)}")), reason, id, tx);
        tx.Commit();
        return id;
    }

    /// <summary>Phiếu cấp gốc để gắn phiếu bù / cấp thêm: phiếu cấp phát đã xác nhận, chưa hủy, mới nhất của nơi nhận (sổ cân đối theo nơi nhận, không tách khâu).</summary>
    public long? LatestIssueDoc(long orderId, long placeId) => Db.Scalar(c,
        @"SELECT id FROM stock_doc WHERE order_id=$o AND issue_place_id=$p AND type='OUT' AND status='CONFIRMED' AND scope IS NOT NULL AND ref_doc_id IS NULL
          AND cancelled_by IS NULL AND reversal_of IS NULL ORDER BY id DESC LIMIT 1", null, ("$o", orderId), ("$p", placeId)) is long id ? id : null;

    /// <summary>Nơi nhận đã nhận cấp phát (đã xác nhận) của đơn – nơi được bù thiếu / cấp thêm.</summary>
    public List<(long Id, string Name)> IssuedPlaces(long orderId) => Db.Query(c,
        @"SELECT DISTINCT p.id,p.name FROM stock_doc d JOIN place p ON p.id=d.issue_place_id WHERE d.order_id=$o AND d.type='OUT' AND d.status='CONFIRMED'
          AND d.scope IS NOT NULL AND d.ref_doc_id IS NULL AND d.cancelled_by IS NULL AND d.reversal_of IS NULL ORDER BY p.name",
        r => (r.GetInt64(0), r.GetString(1)), null, ("$o", orderId));

    long SourceFor(long orderId, long placeId) => LatestIssueDoc(orderId, placeId)
        ?? throw new BusinessException("Nơi nhận này chưa nhận cấp phát nào (đã xác nhận) của đơn – chưa bù / cấp thêm được.");

    /// <summary>Bù thiếu / cấp thêm theo nơi nhận: không phải chọn phiếu cấp gốc, hệ thống gắn phiếu cấp mới nhất của nơi nhận đó.</summary>
    public long CreateSupplementForPlace(long orderId, long placeId, string docNo, IReadOnlyList<(string material, decimal qty)> lines, SupplementKind kind, string? reason = null) =>
        CreateSupplement(SourceFor(orderId, placeId), docNo, lines, kind, reason);

    public List<string> SupplementWarningsForPlace(long orderId, long placeId, IReadOnlyList<(string material, decimal qty)> lines, SupplementKind kind) =>
        SupplementWarnings(SourceFor(orderId, placeId), lines, kind);

    // ---------------- Trả NPL ----------------

    /// <summary>
    /// Trả NPL từ một nơi nhận về kho: khi xác nhận vừa tăng tồn vừa giảm lượng đã cấp của ĐÚNG nơi nhận/loại BOM
    /// (một nghiệp vụ, không tính hai lần). Không trả vượt lượng nơi đó đã nhận.
    /// </summary>
    public long CreateReturn(long orderId, long placeId, string docNo, IReadOnlyList<(string material, decimal qty)> lines)
    {
        OrderService.RequireOpen(c, orderId);
        const string scope = IssueScopes.Place;
        var id = stock.CreateDraft("RETURN", docNo, lines, orderId);
        // Trả từ nơi nhận về kho: nơi nhận của phiếu = kho nhập mặc định (nếu đã khai báo)
        Db.Exec(c, "UPDATE stock_doc SET scope=$s, issue_place_id=$p, from_place_id=$p, to_place_id=$k WHERE id=$i", null,
            ("$s", scope), ("$p", placeId), ("$k", new PlaceService(c).DefaultInTo), ("$i", id));
        return id;
    }

    // ---------------- Điều chuyển NPL dư ----------------

    /// <summary>
    /// Điều chuyển NPL DƯ đang ở một nơi nhận (đơn / nơi nhận / loại BOM) sang nơi nhận khác hoặc đơn khác cùng khách hàng.
    /// Chỉ trong phạm vi số dư dương của nguồn; NPL phải có trong BOM loại đích của đơn nhận; không đổi tồn kho; ghi sổ hai phía trong một giao dịch.
    /// Phần dư được trừ vào đề xuất các lần cấp sau của nơi nhận đích.
    /// </summary>
    public long TransferSurplus(string docNo, long fromOrderId, long fromPlaceId, long toOrderId, long toPlaceId,
        IReadOnlyList<SurplusLine> lines, string? reason = null)
    {
        const string fromScope = IssueScopes.Place, toScope = IssueScopes.Place;
        if (fromOrderId == toOrderId && fromPlaceId == toPlaceId) throw new BusinessException("Nơi chuyển và nơi nhận phải khác nhau.");
        if (lines.Count == 0) throw new BusinessException("Chưa có dòng nào.");
        if (lines.GroupBy(l => l.Material).FirstOrDefault(g => g.Count() > 1) is { } dup)   // mỗi dòng kiểm riêng với số dư → hai dòng cùng mã sẽ chuyển vượt
            throw new BusinessException($"{dup.Key} ghi {dup.Count()} dòng – gộp thành một dòng.");
        OrderService.RequireOpen(c, fromOrderId); OrderService.RequireOpen(c, toOrderId);
        RequireReceiver(toPlaceId);
        long Cust(long o) => Convert.ToInt64(Db.Scalar(c, "SELECT customer_id FROM \"order\" WHERE id=$o", null, ("$o", o)));
        if (Cust(fromOrderId) != Cust(toOrderId)) throw new BusinessException("Chỉ điều chuyển giữa các đơn cùng khách hàng; khác khách hàng dùng Chuyển NPL giữa khách hàng.");
        var snap = orders.LoadSnapshot(toOrderId);
        var targetMats = snap.Boms.SelectMany(b => b.Lines.Select(l => l.Material)).ToHashSet();
        var cat = new CatalogRepository(c);
        var errs = new List<string>();
        foreach (var (l, i) in lines.Select((l, i) => (l, i + 1)))
        {
            if (l.Qty <= 0) { errs.Add($"Dòng {i}: số lượng phải dương."); continue; }
            if (!targetMats.Contains(l.Material)) { errs.Add($"Dòng {i}: {l.Material} không có trong BOM của đơn nhận."); continue; }
            var surplus = stock.CarryClosing(fromOrderId, cat.MaterialId(l.Material), fromScope, fromPlaceId);
            if (l.Qty > surplus) errs.Add($"Dòng {i}: {l.Material} chuyển {AuditLog.N(l.Qty)} vượt số dư {AuditLog.N(Math.Max(0, surplus))} của nơi chuyển.");
            else if (SplitReturn(fromOrderId, fromPlaceId, l.Material, l.Qty) is { Count: > 0 } held && held[0].Qty < l.Qty)
                errs.Add($"Dòng {i}: nơi chuyển chỉ giữ {AuditLog.N(held[0].Qty)} {l.Material}, phần còn lại là NPL thay thế ({string.Join(", ", held.Skip(1).Select(h => $"{h.Material} {AuditLog.N(h.Qty)}"))}) – trả phần đó về kho rồi cấp lại.");
        }
        if (errs.Count > 0) throw new BusinessException(string.Join("\n", errs));
        var now = Db.Date(DateTime.Now);
        var mids = lines.Select(l => l.Material).Distinct().ToDictionary(m => m, cat.MaterialId);   // tra mã trước khi mở transaction
        using var tx = Db.Begin(c, deferred: false);
        var id = Db.Insert(c, @"INSERT INTO surplus_transfer(doc_no,from_order_id,from_place_id,from_scope,to_order_id,to_place_id,to_scope,reason,created_at)
                                VALUES($n,$fo,$fp,$fs,$to,$tp,$ts,$r,$t)", tx,
            ("$n", docNo), ("$fo", fromOrderId), ("$fp", fromPlaceId), ("$fs", fromScope), ("$to", toOrderId), ("$tp", toPlaceId), ("$ts", toScope), ("$r", reason), ("$t", now));
        foreach (var l in lines)
        {
            var mid = mids[l.Material];
            Db.Exec(c, "INSERT INTO surplus_transfer_line(transfer_id,material_id,qty) VALUES($i,$m,$q)", tx, ("$i", id), ("$m", mid), ("$q", Db.D(l.Qty)));
            Ledger(fromOrderId, mid, fromScope, fromPlaceId, -l.Qty, id, now, tx);
            Ledger(toOrderId, mid, toScope, toPlaceId, l.Qty, id, now, tx);
        }
        string Key(long o, long p, string _) => $"{Db.Scalar(c, "SELECT order_no FROM \"order\" WHERE id=$o", tx, ("$o", o))}/{Db.Scalar(c, "SELECT code FROM place WHERE id=$p", tx, ("$p", p))}";
        AuditLog.Write(c, "stock_doc", "Điều chuyển dư", docNo, Key(fromOrderId, fromPlaceId, fromScope),
            Key(toOrderId, toPlaceId, toScope) + " · " + string.Join("; ", lines.Select(l => $"{l.Material}: {AuditLog.N(l.Qty)}")), reason, id, tx);
        tx.Commit();
        return id;
    }

    void Ledger(long order, long mid, string scope, long place, decimal issued, long transferId, string now, SqliteTransaction tx)
    {
        var opening = stock.CarryClosing(order, mid, scope, place, tx);
        Db.Exec(c, @"INSERT INTO carry_ledger(order_id,material_id,scope,place_id,opening,issued,demand,loss,closing,surplus_transfer_id,created_at)
                     VALUES($o,$m,$s,$p,$op,$i,'0','0',$cl,$st,$t)", tx,
            ("$o", order), ("$m", mid), ("$s", scope), ("$p", place), ("$op", Db.D(opening)), ("$i", Db.D(issued)), ("$cl", Db.D(opening + issued)), ("$st", transferId), ("$t", now));
    }

    /// <summary>Số dư đang DƯ (dương) của một đơn theo nơi nhận / loại BOM / mã NPL – nguồn cho điều chuyển và trả kho.</summary>
    public List<(long PlaceId, string Place, string Scope, string Material, decimal Surplus)> Surpluses(long orderId) =>
        Settlement(orderId).Where(s => s.Due > 0 && s.PlaceId is not null).Select(s => (s.PlaceId!.Value, s.Place, s.Scope, s.Material, s.Due)).ToList();

    // ---------------- Thao tác nhanh ----------------

    /// <summary>Hồ sơ nơi nhận: loại BOM và chủng loại nơi đó hay làm (nhớ từ lần cấp gần nhất).</summary>
    public (List<string> types, List<string> variants) Profile(long placeId)
    {
        var v = Db.Scalar(c, "SELECT value FROM app_setting WHERE key=$k", null, ("$k", $"place_profile:{placeId}")) as string;
        if (v is null) return (PlaceService.BomTypesOf(new PlaceService(c).Stage(placeId)).ToList(), new());   // chưa cấp lần nào: theo khâu của nơi (UX-03)
        var p = v.Split('|');
        return (IssueScopes.Split(p[0]).ToList(), p.Length > 1 ? p[1].Split(',', StringSplitOptions.RemoveEmptyEntries).ToList() : new());
    }

    public void SaveProfile(long placeId, IEnumerable<string> types, IEnumerable<string> variants) =>
        Db.Exec(c, "INSERT INTO app_setting(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=$v", null,
            ("$k", $"place_profile:{placeId}"), ("$v", IssueScopes.Join(types) + "|" + string.Join(",", variants)));

    /// <summary>Đặt thực cấp = đề xuất cho mọi dòng chưa nhập của phiếu nháp.</summary>
    public void FillActualFromSuggested(long docId)
    {
        foreach (var l in new Queries(c).DocLines(docId).Where(l => !l.Entered)) SetActual(docId, l.Material, l.Suggested ?? 0);
    }


    /// <summary>
    /// Lượng phải trả (tính theo mã gốc) tách thành các mã nơi nhận THỰC GIỮ: mã gốc trước, thiếu thì mã thay thế (quy đổi theo hệ số).
    /// Dòng đầu luôn là mã gốc (có thể = 0).
    /// </summary>
    public List<(string Material, decimal Qty)> SplitReturn(long orderId, long placeId, string material, decimal qty)
    {
        var mid = new CatalogRepository(c).MaterialId(material);
        var subs = stock.SubstitutesAt(orderId, placeId, mid);
        if (subs.Count == 0) return new() { (material, qty) };
        var own = Math.Min(qty, Math.Max(0m, stock.CarryIssued(orderId, mid, IssueScopes.Place, placeId) - subs.Sum(s => s.Qty * s.Factor)));
        var res = new List<(string, decimal)> { (material, own) }; var rest = qty - own;
        foreach (var s in subs)
        {
            var isCount = NplUnits.IsCount(Db.Scalar(c, "SELECT unit FROM material WHERE code=$m", null, ("$m", s.Code)) as string);
            var q = Math.Min(s.Qty, rest / s.Factor); q = isCount ? Math.Floor(Math.Round(q, 4)) : Math.Round(q, 4, MidpointRounding.ToZero);
            if (q <= 0) continue;
            res.Add((s.Code, q)); rest -= q * s.Factor;
        }
        return res;
    }

    /// <summary>Phần đang dư của nơi nhận, ghi theo mã thực giữ (gộp dòng cùng mã).</summary>
    public List<(string Material, decimal Qty)> SurplusToReturn(long orderId, long placeId) =>
        Settlement(orderId).Where(s => s.PlaceId == placeId && s.Due > 0).SelectMany(s => SplitReturn(orderId, placeId, s.Material, s.Due))
            .Where(x => x.Qty > 0).GroupBy(x => x.Material).Select(g => (g.Key, g.Sum(x => x.Qty))).ToList();

    /// <summary>Trả toàn bộ phần đang dư của nơi nhận về kho (lập + xác nhận).</summary>
    public long ReturnSurplus(long orderId, long placeId, string docNo)
    {
        var lines = SurplusToReturn(orderId, placeId);
        if (lines.Count == 0) throw new BusinessException("Nơi nhận này không có NPL dư.");
        var id = CreateReturn(orderId, placeId, docNo, lines);
        stock.Confirm(id);
        return id;
    }

    /// <summary>Bù toàn bộ phần đang thiếu của nơi nhận (gắn phiếu cấp gần nhất của nơi đó; lập + xác nhận).</summary>
    public long SupplementShortage(long orderId, long placeId, string docNo)
    {
        var lines = Settlement(orderId).Where(s => s.PlaceId == placeId && s.Due < 0).Select(s => (s.Material, -s.Due)).ToList();
        if (lines.Count == 0) throw new BusinessException("Nơi nhận này không thiếu NPL.");
        var src = Db.Scalar(c, @"SELECT id FROM stock_doc WHERE order_id=$o AND issue_place_id=$p AND type='OUT' AND status='CONFIRMED' AND ref_doc_id IS NULL
                                 AND scope IS NOT NULL AND cancelled_by IS NULL AND reversal_of IS NULL ORDER BY id DESC LIMIT 1", null, ("$o", orderId), ("$p", placeId))
            ?? throw new BusinessException("Nơi nhận chưa có phiếu cấp đã xác nhận để bù.");
        var id = CreateSupplement(Convert.ToInt64(src), docNo, lines, SupplementKind.BuThieu);
        var srcDoc = new Queries(c).Docs().First(x => x.Id == Convert.ToInt64(src));
        new PlaceService(c).SetDocPlaces(id, srcDoc.FromPlaceId, srcDoc.ToPlaceId ?? placeId);
        stock.Confirm(id);
        return id;
    }
}
