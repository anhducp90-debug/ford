using Microsoft.Data.Sqlite;
using QuanLyNPL.Core;

namespace QuanLyNPL.Data;

/// <summary>Thu hồi việc về kho.</summary>
public sealed partial class IssueService
{
    // ---------------- Thu hồi việc về kho ----------------

    /// <summary>
    /// Thu hồi việc về kho (vd. đã giao gia công, nay chuyển chuyền nội bộ làm): phiếu RETURN của nơi nhận ghi số sản phẩm chưa làm
    /// (ô chủng loại × size, số âm ở issue_qty) và NPL tương ứng (điền sẵn = định mức × số thu hồi, sửa theo thực trả).
    /// Xác nhận: NPL vào tồn, sổ cân đối của nơi đó giảm đã nhận và giảm nhu cầu (trả chưa đủ NPL thì nơi đó còn dư phải trả),
    /// đã cấp của nơi đó giảm → đơn có lại phần để cấp cho nơi khác; nguồn nhập thành phẩm của nơi đó giảm theo.
    /// Không thu hồi vượt số đã cấp cho nơi đó, không thu hồi phần đã nộp thành phẩm. Lý do bắt buộc.
    /// </summary>
    public long CreateRecall(long orderId, long placeId, IReadOnlyList<string> types, IReadOnlyList<IssueCell> cells, string docNo, string reason)
    {
        OrderService.RequireOpen(c, orderId);
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessException("Thu hồi việc phải có lý do (vd. gia công chậm, chuyển chuyền nội bộ).");
        var (rows, variants, _, errs) = FromCells(orderId, types, cells, null);
        if (errs.Count > 0) throw new BusinessException(string.Join("\n", errs));
        rows = rows.Where(r => r.Qty > 0).ToList();
        // Mỗi ô chỉ thu hồi các loại BOM nơi đó đã nhận cho ô đó (vd. size B chỉ nhận Sản xuất, đã cắt ở nơi khác) – như số "thu hồi được" trên màn hình.
        // Ô không có loại nào đã nhận thì giữ nguyên để báo "vượt số đã cấp".
        var held = Db.Query(c, @"SELECT q.bom_type,q.object,q.size_code,q.qty FROM issue_qty q JOIN stock_doc d ON d.id=q.doc_id
                                 WHERE d.order_id=$o AND d.issue_place_id=$p AND d.ref_doc_id IS NULL AND d.cancelled_by IS NULL AND d.reversal_of IS NULL
                                   AND ((d.type='OUT' AND d.status='CONFIRMED') OR d.type='RETURN')",
                r => (k: (r.GetString(0), r.GetString(1), r.GetString(2)), q: Db.D(r.GetString(3))), null, ("$o", orderId), ("$p", placeId))
            .GroupBy(x => x.k).ToDictionary(g => g.Key, g => g.Sum(x => x.q));
        rows = rows.GroupBy(r => (r.Object, r.Size)).SelectMany(g =>
        {
            var got = g.Where(r => held.GetValueOrDefault((r.Type, r.Object, r.Size)) > 0).ToList();
            return got.Count > 0 ? got : g.ToList();
        }).ToList();
        errs.AddRange(RecallErrors(orderId, placeId, rows, null));
        if (errs.Count > 0) throw new BusinessException(string.Join("\n", errs));
        var raw = new Dictionary<string, decimal>();
        foreach (var g in rows.GroupBy(r => r.Type))
        {
            var (dm, issues) = DemandFor(orderId, g.Key, g.Select(r => new IssueQty(r.Object, r.Size, r.Qty)).ToList());
            if (issues.Count > 0) throw new BusinessException("Dữ liệu chưa đủ: " + string.Join("; ", issues));
            foreach (var kv in dm) raw[kv.Key] = raw.GetValueOrDefault(kv.Key) + kv.Value;
        }
        var demand = raw.Where(kv => kv.Value > 0).ToDictionary(kv => kv.Key, kv => DemandCalculator.Round(kv.Value));
        if (demand.Count == 0) throw new BusinessException("Phần thu hồi không có NPL theo định mức.");
        // NPL điền sẵn = định mức của phần thu hồi, nhưng không quá số nơi đó đang thực giữ (lúc cấp có thể thực cấp ít hơn định mức)
        var cat = new CatalogRepository(c); var ledger = IssueScopes.Ledger(IssueScopes.Place);
        // NPL đếm được (cuộn, cái…): trả nguyên đơn vị – làm tròn xuống (phần lẻ còn lại hiện là dư nhỏ của nơi đó, bỏ qua khi < 1)
        decimal Prefill(string m, decimal q) => NplUnits.IsCount(Db.Scalar(c, "SELECT unit FROM material WHERE code=$m", null, ("$m", m)) as string) ? Math.Floor(Math.Round(q, 4)) : q;
        decimal Holds(string m) => Math.Max(0m, stock.CarryIssued(orderId, cat.MaterialId(m), ledger, placeId));
        // nơi nhận giữ một phần bằng NPL thay thế: điền theo mã thực giữ
        var back = demand.OrderBy(kv => kv.Key, StringComparer.Ordinal).SelectMany(kv => SplitReturn(orderId, placeId, kv.Key, Prefill(kv.Key, Math.Min(kv.Value, Holds(kv.Key)))))
            .GroupBy(x => x.Material).Select(g => (g.Key, g.Sum(x => x.Qty))).ToList();
        var id = stock.CreateDraft("RETURN", docNo, back,
            orderId, "Thu hồi việc: " + reason.Trim());
        using var tx = Db.Begin(c, deferred: false);
        Db.Exec(c, "UPDATE stock_doc SET scope=$s, issue_place_id=$p, from_place_id=$p, to_place_id=$k, issue_variants=$v WHERE id=$i", tx,
            ("$s", IssueScopes.Place), ("$p", placeId), ("$k", new PlaceService(c).DefaultInTo), ("$v", string.Join(",", variants)), ("$i", id));
        Db.Exec(c, "UPDATE stock_doc_line SET entered=1 WHERE doc_id=$i", tx, ("$i", id));
        foreach (var (code, d) in demand)   // nhu cầu của phần thu hồi ghi âm: sổ cân đối giảm nhu cầu khi xác nhận
            Db.Exec(c, "UPDATE stock_doc_line SET demand=$d, qty_suggested=$q, entered=1 WHERE doc_id=$i AND material_id=(SELECT id FROM material WHERE code=$m)", tx,
                ("$d", Db.D(-d)), ("$q", Db.D(d)), ("$i", id), ("$m", code));
        foreach (var r in rows)
            Db.Exec(c, "INSERT INTO issue_qty(doc_id,bom_type,object,size_code,qty) VALUES($d,$t,$o,$s,$q)", tx, ("$d", id), ("$t", r.Type), ("$o", r.Object), ("$s", r.Size), ("$q", Db.D(-r.Qty)));
        AuditLog.Write(c, "stock_doc", "Thu hồi việc", docNo, null, $"{Db.Scalar(c, "SELECT name FROM place WHERE id=$p", tx, ("$p", placeId))} · {CellsText(rows)}", reason.Trim(), id, tx);
        tx.Commit();
        return id;
    }

    /// <summary>
    /// Kiểm tra số sản phẩm thu hồi (số dương) của một nơi nhận theo số liệu HIỆN TẠI: không vượt số đã cấp cho nơi đó
    /// (trừ phần đã / đang thu hồi ở phiếu khác), không thu hồi phần đã nộp thành phẩm (trừ cả phần đang ở phiếu thu hồi nháp khác).
    /// Gọi khi lập phiếu và lại khi xác nhận (giữa hai lúc đó nơi đó có thể đã nộp thêm thành phẩm, hoặc có phiếu thu hồi khác).
    /// </summary>
    List<string> RecallErrors(long orderId, long placeId, IReadOnlyList<IssueQtyRow> rows, long? self)
    {
        var errs = new List<string>();
        var others = Db.Query(c, @"SELECT d.id,d.type,d.status,q.bom_type,q.object,q.size_code,q.qty FROM issue_qty q JOIN stock_doc d ON d.id=q.doc_id
                                   WHERE d.order_id=$o AND d.issue_place_id=$p AND d.ref_doc_id IS NULL AND d.cancelled_by IS NULL AND d.reversal_of IS NULL
                                     AND ((d.type='OUT' AND d.status='CONFIRMED') OR d.type='RETURN') AND d.id<>$self",
                r => (doc: r.GetInt64(0), draftRecall: r.GetString(1) == "RETURN" && r.GetString(2) == "DRAFT", t: r.GetString(3), obj: r.GetString(4), size: r.GetString(5), q: Db.D(r.GetString(6))),
                null, ("$o", orderId), ("$p", placeId), ("$self", self ?? -1));
        // đã cấp (thực) cho nơi này, trừ phần đã / đang thu hồi
        var have = others.GroupBy(x => (x.t, x.obj, x.size)).ToDictionary(g => g.Key, g => g.Sum(x => x.q));
        var place = Db.Scalar(c, "SELECT name FROM place WHERE id=$p", null, ("$p", placeId)) as string ?? "";
        foreach (var r in rows)
        {
            var h = have.GetValueOrDefault((r.Type, r.Object, r.Size));
            if (r.Qty > h) errs.Add($"{IssueScopes.Label(r.Type)} – {(r.Object == IssueScopes.SetObject ? "bộ" : r.Object)} size {r.Size}: thu hồi {AuditLog.N(r.Qty)} vượt số đã cấp cho {place} ({AuditLog.N(Math.Max(0, h))}).");
        }
        // không thu hồi phần đã nộp thành phẩm (khâu ra thành phẩm của chủng loại); phần đang ở phiếu thu hồi nháp khác coi như đã thu hồi
        var snap = orders.LoadSnapshot(orderId); var bt = BomTypes(snap);
        var left = ProductionIssued(orderId).Where(x => x.PlaceId == placeId).GroupBy(x => (x.Variant, x.Size)).ToDictionary(g => g.Key, g => g.Sum(x => x.Qty));
        foreach (var d in others.Where(x => x.draftRecall).GroupBy(x => x.doc))
            foreach (var (v, size, q) in StagePieces(snap, bt, d.Select(x => (x.t, x.obj, x.size, x.q)).ToList()))
                left[(v, size)] = left.GetValueOrDefault((v, size)) + q;
        var recv = FgReceivedAt(orderId, placeId);
        foreach (var (v, size, q) in StagePieces(snap, bt, rows.Select(r => (r.Type, r.Object, r.Size, r.Qty)).ToList()))
        {
            var l = left.GetValueOrDefault((v, size)) - recv.GetValueOrDefault((v, size));
            if (q > l) errs.Add($"{v} size {size}: {place} đã nộp {AuditLog.N(recv.GetValueOrDefault((v, size)))} thành phẩm, chỉ thu hồi được {AuditLog.N(Math.Max(0, l))}.");
        }
        return errs;
    }

    /// <summary>Số thành phẩm (chiếc) một nơi đã nộp cho đơn theo chủng loại × size (phiếu nhập chưa hủy).</summary>
    Dictionary<(string Variant, string Size), decimal> FgReceivedAt(long orderId, long placeId) =>
        Db.Query(c, @"SELECT l.variant_code,l.size_code,l.qty FROM fg_line l JOIN fg_doc d ON d.id=l.doc_id
                      WHERE d.order_id=$o AND d.place_id=$p AND d.type='IN' AND d.cancelled_at IS NULL",
                r => (k: (r.GetString(0), r.GetString(1)), q: Db.D(r.GetString(2))), null, ("$o", orderId), ("$p", placeId))
            .GroupBy(x => x.k).ToDictionary(g => g.Key, g => g.Sum(x => x.q));

    /// <summary>Kiểm tra lại phiếu thu hồi việc (nháp) ngay lúc xác nhận – xem <see cref="RecallErrors"/>. Rỗng = hợp lệ.</summary>
    public List<string> RecallErrorsOnConfirm(long docId)
    {
        var d = Db.Query(c, "SELECT order_id,issue_place_id FROM stock_doc WHERE id=$i AND type='RETURN'", r => (o: r.GetInt64(0), p: r.GetInt64(1)), null, ("$i", docId)).SingleOrDefault();
        if (d == default) return new();
        return RecallErrors(d.o, d.p, DocQuantities(docId).Select(r => r with { Qty = -r.Qty }).ToList(), docId);
    }

    /// <summary>
    /// Phần thu hồi được của một nơi nhận: các loại BOM nơi đó đã nhận, và theo ô (chủng loại, size) số sản phẩm
    /// = đã cấp − đã / đang thu hồi (nhỏ nhất qua các loại BOM), trừ phần đã nộp thành phẩm.
    /// </summary>
    public (List<string> Types, Dictionary<(string Variant, string Size), decimal> Cells) RecallCapacity(long orderId, long placeId)
    {
        var have = Db.Query(c, @"SELECT q.bom_type,q.object,q.size_code,q.qty FROM issue_qty q JOIN stock_doc d ON d.id=q.doc_id
                                 WHERE d.order_id=$o AND d.issue_place_id=$p AND d.ref_doc_id IS NULL AND d.cancelled_by IS NULL AND d.reversal_of IS NULL
                                   AND ((d.type='OUT' AND d.status='CONFIRMED') OR d.type='RETURN')",
                r => (k: (r.GetString(0), r.GetString(1), r.GetString(2)), q: Db.D(r.GetString(3))), null, ("$o", orderId), ("$p", placeId))
            .GroupBy(x => x.k).ToDictionary(g => g.Key, g => g.Sum(x => x.q));
        var types = IssueScopes.Types.Where(t => have.Any(kv => kv.Key.Item1 == t && kv.Value > 0)).ToList();
        var snap = orders.LoadSnapshot(orderId); var lines = orders.LoadLines(orderId);
        var recv = FgReceivedAt(orderId, placeId);
        var cells = new Dictionary<(string, string), decimal>();
        foreach (var v in snap.Variants)
            foreach (var l in lines)
            {
                var per = types.Select(t => have.TryGetValue((t, v.Code, l.DefaultSize), out var q) ? q
                                          : have.GetValueOrDefault((t, IssueScopes.SetObject, l.DefaultSize)) * v.QtyPerSet)
                               .Where(q => q > 0).ToList();
                if (per.Count == 0) continue;
                var left = per.Min() - recv.GetValueOrDefault((v.Code, l.DefaultSize));
                if (left > 0) cells[(v.Code, l.DefaultSize)] = left;
            }
        return (types, cells);
    }

    /// <summary>Số sản phẩm ghi trên phiếu thu hồi (số dương), vd. "AO 110/56: 40".</summary>
    public string RecallText(long docId) => CellsText(DocQuantities(docId).Select(r => r with { Qty = -r.Qty }));

    /// <summary>Phiếu RETURN có số sản phẩm thu hồi (issue_qty) = phiếu thu hồi việc.</summary>
    public static bool IsRecall(SqliteConnection c, long docId) => Convert.ToInt64(Db.Scalar(c, "SELECT COUNT(*) FROM issue_qty q JOIN stock_doc d ON d.id=q.doc_id WHERE d.id=$d AND d.type='RETURN'", null, ("$d", docId))) > 0;

    /// <summary>Các khóa (nơi nhận, loại BOM) đã có trong sổ cân đối của đơn.</summary>
    public List<(long? place, string placeName, string scope)> LedgerKeys(long orderId) =>
        Db.Query(c, @"SELECT DISTINCT l.place_id,COALESCE(p.name,'(chưa có nơi nhận)'),l.scope FROM carry_ledger l LEFT JOIN place p ON p.id=l.place_id WHERE l.order_id=$o ORDER BY 2,3",
            r => (r.IsDBNull(0) ? (long?)null : r.GetInt64(0), r.GetString(1), r.GetString(2)), null, ("$o", orderId));
}
