using Microsoft.Data.Sqlite;
using QuanLyNPL.Core;

namespace QuanLyNPL.Data;

/// <summary>Phiếu cấp · Cấp theo ô chủng loại × size · Cấp NPL thay thế.</summary>
public sealed partial class IssueService
{
    // ---------------- Phiếu cấp ----------------

    /// <summary>
    /// Phần chung của lập / sửa phiếu cấp: kiểm số lượng còn lại từng loại BOM / đối tượng / size (trừ phần của chính phiếu đang sửa),
    /// tính nhu cầu NPL, ghi phiếu. <paramref name="editDoc"/> có giá trị: ghi đè số lượng + dòng NPL của phiếu nháp đó.
    /// </summary>
    long WriteIssue(long orderId, long placeId, IReadOnlyList<string> types, IReadOnlyList<string> variants, List<IssueQtyRow> rows,
        IReadOnlyList<OrderLine> st, string docNo, string? overReason, long? editDoc)
    {
        var errs = new List<string>();
        rows = rows.Where(r => r.Qty != 0).ToList();
        var own = editDoc is long ed ? DocQuantities(ed).GroupBy(r => (r.Type, r.Object, r.Size)).ToDictionary(g => g.Key, g => g.Sum(r => r.Qty)) : new();
        foreach (var t in rows.Select(r => r.Type).Distinct())
        {
            var objs = Objects(orderId, t).ToDictionary(o => o.Code);
            foreach (var q in rows.Where(r => r.Type == t))
            {
                var ob = objs[q.Object];
                var sp = ob.Sizes.First(x => x.Size == q.Size);
                if (q.Qty > sp.Remaining + own.GetValueOrDefault((t, q.Object, q.Size)) && string.IsNullOrWhiteSpace(overReason))
                    errs.Add($"{IssueScopes.Label(t)} – {ob.Label} size {q.Size}: cấp {AuditLog.N(q.Qty)} vượt số lượng còn lại {AuditLog.N(sp.Remaining)} (đơn {AuditLog.N(sp.Ordered)}, đã cấp {AuditLog.N(sp.Issued)}, đang nháp {AuditLog.N(sp.Draft)}).");
            }
        }
        var (plan, issues) = PlanLines(orderId, placeId, types, rows);
        errs.AddRange(issues.Select(i => "Dữ liệu chưa đủ: " + i));
        if (errs.Count > 0) throw new BusinessException(string.Join("\n", errs));
        if (plan.Count == 0) throw new BusinessException("Chưa nhập số lượng cấp.");
        var scope = IssueScopes.Join(types);

        using var tx = Db.Begin(c, deferred: false);
        var over = string.IsNullOrWhiteSpace(overReason) ? null : overReason.Trim();
        if (editDoc is long eid)
        {   // sửa số lượng phiếu nháp: thay số lượng, dòng NPL theo định mức tính lại (giữ dòng NPL thay thế); thực cấp đặt lại = đề xuất ở màn hình
            Db.Exec(c, "DELETE FROM issue_qty WHERE doc_id=$d", tx, ("$d", eid));
            Db.Exec(c, "DELETE FROM issue_set WHERE doc_id=$d", tx, ("$d", eid));
            Db.Exec(c, "DELETE FROM stock_doc_line WHERE doc_id=$d AND subst_of IS NULL", tx, ("$d", eid));
            Db.Exec(c, "UPDATE stock_doc SET scope=$s, issue_variants=$v, over_reason=COALESCE($ov,over_reason) WHERE id=$d", tx,
                ("$s", scope), ("$v", string.Join(",", variants)), ("$ov", over), ("$d", eid));
            if (over is not null) AuditLog.Write(c, "stock_doc", "Cấp vượt đơn", docNo, null, "Cho phép cấp vượt số lượng đơn", over, null, tx);
            WriteLines(eid, tx);
            AuditLog.Write(c, "stock_doc", "Sửa số lượng phiếu nháp", docNo, null, CellsText(rows), null, eid, tx);
            tx.Commit();
            return eid;
        }
        var id = Db.Insert(c, @"INSERT INTO stock_doc(type,doc_no,order_id,scope,issue_place_id,to_place_id,issue_variants,created_at,customer_id,over_reason)
                                VALUES('OUT',$n,$o,$s,$p,$p,$v,$d,(SELECT customer_id FROM ""order"" WHERE id=$o),$ov)", tx,
            ("$n", docNo), ("$o", orderId), ("$s", scope), ("$p", placeId), ("$v", string.Join(",", variants)), ("$d", Db.Date(DateTime.Now)), ("$ov", over));
        if (over is not null) AuditLog.Write(c, "stock_doc", "Cấp vượt đơn", docNo, null, "Cho phép cấp vượt số lượng đơn", over, null, tx);
        WriteLines(id, tx);
        OrderService.PlanAgain(c, orderId, tx);
        AuditLog.Write(c, "stock_doc", "Lập phiếu nháp", docNo, null,
            $"Cấp phát · {Db.Scalar(c, "SELECT name FROM place WHERE id=$p", tx, ("$p", placeId))} · {IssueScopes.Label(scope)} · chủng loại {string.Join(",", variants)} · " +
            (st.Count > 0 ? string.Join("; ", st.Select(x => $"{x.DefaultSize}: {AuditLog.N(x.Sets)} bộ")) + " · " : "") + CellsText(rows), null, id, tx);
        tx.Commit();
        return id;

        void WriteLines(long docId, Microsoft.Data.Sqlite.SqliteTransaction t)
        {
            foreach (var x in st.Where(x => x.Sets > 0))
                Db.Exec(c, "INSERT INTO issue_set(doc_id,size_code,qty) VALUES($d,$s,$q)", t, ("$d", docId), ("$s", x.DefaultSize), ("$q", Db.D(x.Sets)));
            foreach (var q in rows)
                Db.Exec(c, "INSERT INTO issue_qty(doc_id,bom_type,object,size_code,qty) VALUES($d,$t,$o,$s,$q)", t, ("$d", docId), ("$t", q.Type), ("$o", q.Object), ("$s", q.Size), ("$q", Db.D(q.Qty)));
            foreach (var l in plan)
                Db.Exec(c, "INSERT INTO stock_doc_line(doc_id,material_id,qty,qty_suggested,demand,entered) VALUES($d,$m,'0',$s,$p,0)", t,
                    ("$d", docId), ("$m", l.Id), ("$s", Db.D(l.Suggested)), ("$p", Db.D(l.Demand)));
        }
    }

    /// <summary>"AO 110/56: 100; QUAN 120/60: 50" – số lượng phiếu theo chủng loại × size (nhật ký).</summary>
    static string CellsText(IEnumerable<IssueQtyRow> rows) =>
        string.Join("; ", rows.GroupBy(r => (r.Object, r.Size)).Select(g => $"{g.Key.Object} {g.Key.Size}: {AuditLog.N(g.Max(r => r.Qty))}"));

    // ---------------- Cấp theo ô chủng loại × size ----------------

    /// <summary>
    /// Lưới cấp phát cho các loại BOM đã tích: mỗi chủng loại × size số chiếc đơn và còn cấp được (lấy số còn ít nhất giữa các loại BOM
    /// có BOM cho chủng loại đó); chủng loại thiếu BOM loại bắt buộc (Sản xuất) có <see cref="CellCap.Missing"/>.
    /// Loại BOM khai theo bộ (Đóng gói) có thêm dòng bộ theo size.
    /// </summary>
    public (List<CellCap> Cells, List<CellCap> Sets, List<string> Errors) CellCapacity(long orderId, IReadOnlyList<string> types)
    {
        var errs = new List<string>();
        if (types.Count == 0) return (new(), new(), new() { "Chọn ít nhất một loại BOM (Tổ cắt / Sản xuất / Đóng gói)." });
        foreach (var t in types) IssueScopes.Require(t);
        var snap = orders.LoadSnapshot(orderId); var bt = BomTypes(snap); var lines = orders.LoadLines(orderId);
        var objs = types.Distinct().ToDictionary(t => t, t => Objects(orderId, t).ToDictionary(o => o.Code));
        var boms = types.Distinct().ToDictionary(t => t, t => TypeBoms(snap, bt, t));
        var cells = new List<CellCap>();
        foreach (var v in snap.Variants)
        {
            var cover = types.Where(t => boms[t].Any(b => !b.PerSet && (b.ScopeVariant == v.Code || b.ScopeVariant is null))).ToList();
            var lack = types.Where(t => !IssueScopes.Optional(t) && !boms[t].Any(b => b.PerSet) && !cover.Contains(t)).ToList();
            if (cover.Count == 0 && lack.Count == 0) continue;                                  // chỉ loại BOM theo bộ / không bắt buộc: không có ô chủng loại
            var missing = lack.Count == 0 ? null : $"Chủng loại {v.Code} chưa có BOM {string.Join(", ", lack.Select(IssueScopes.Label))} hiệu lực cho đơn.";
            foreach (var l in lines)
            {
                var ordered = l.PiecesOf(v.Code, v.QtyPerSet);
                var rem = cover.Count == 0 ? 0m : cover.Min(t => objs[t].TryGetValue(v.Code, out var ob) ? ob.Sizes.First(s => s.Size == l.DefaultSize).Remaining : 0m);
                cells.Add(new CellCap(v.Code, l.DefaultSize, ordered, rem, missing));
            }
        }
        var setTypes = types.Where(t => boms[t].Any(b => b.PerSet)).ToList();
        var sets = setTypes.Count == 0 ? new List<CellCap>() : lines.Select(l => new CellCap(IssueScopes.SetObject, l.DefaultSize, l.Sets,
            setTypes.Min(t => objs[t].TryGetValue(IssueScopes.SetObject, out var ob) ? ob.Sizes.First(s => s.Size == l.DefaultSize).Remaining : 0m))).ToList();
        if (cells.Count == 0 && sets.Count == 0)
            errs.Add($"Đơn không có BOM {string.Join(" / ", types.Select(IssueScopes.Label))} – tích loại BOM khác.");
        return (cells, sets, errs);
    }

    /// <summary>
    /// Dựng số lượng phiếu từ lưới: mỗi ô chủng loại × size → mỗi loại BOM có BOM cho chủng loại đó; loại khai theo bộ lấy dòng bộ
    /// (<paramref name="setRow"/>; null = tự tính số bộ đồng bộ của các ô). Chủng loại thiếu BOM loại bắt buộc: chặn.
    /// </summary>
    (List<IssueQtyRow> rows, List<string> variants, List<OrderLine> sets, List<string> errs) FromCells(long orderId, IReadOnlyList<string> types,
        IReadOnlyList<IssueCell> cells, IReadOnlyList<OrderLine>? setRow)
    {
        var errs = new List<string>(); var rows = new List<IssueQtyRow>();
        var snap = orders.LoadSnapshot(orderId); var bt = BomTypes(snap); var lines = orders.LoadLines(orderId);
        if (types.Count == 0) errs.Add("Chọn ít nhất một loại BOM (Tổ cắt / Sản xuất / Đóng gói).");
        foreach (var t in types) IssueScopes.Require(t);
        var cs = cells.Where(x => x.Qty != 0).ToList();
        if (cs.Any(x => x.Qty < 0) || (setRow ?? Array.Empty<OrderLine>()).Any(x => x.Sets < 0)) errs.Add("Số lượng không được âm.");
        if (cs.Any(x => x.Qty != Math.Floor(x.Qty))) errs.Add("Số sản phẩm phải là số nguyên.");
        foreach (var x in cs.Where(x => snap.Variants.All(v => v.Code != x.Variant))) errs.Add($"Chủng loại {x.Variant} không thuộc đơn.");
        foreach (var x in cs.Select(x => x.Size).Concat((setRow ?? Array.Empty<OrderLine>()).Select(x => x.DefaultSize)).Distinct().Where(sz => lines.All(l => l.DefaultSize != sz)))
            errs.Add($"Size {x} không có trong đơn.");
        if (cs.GroupBy(x => (x.Variant, x.Size)).Any(g => g.Count() > 1)) errs.Add("Trùng ô chủng loại × size.");
        if (errs.Count > 0) return (rows, new(), new(), errs);
        var qty = cs.ToDictionary(x => (x.Variant, x.Size), x => x.Qty);
        // số bộ đồng bộ của các ô theo size: min(chiếc ÷ SL/bộ) các chủng loại có đặt ở size đó
        var autoSets = lines.ToDictionary(l => l.DefaultSize, l =>
        {
            var vs = snap.Variants.Where(v => l.PiecesOf(v.Code, v.QtyPerSet) > 0).ToList();
            return vs.Count == 0 ? 0m : vs.Min(v => Math.Floor(qty.GetValueOrDefault((v.Code, l.DefaultSize)) / v.QtyPerSet));
        });
        var setBy = setRow?.ToDictionary(x => x.DefaultSize, x => x.Sets);
        var setsOut = lines.Select(l => new OrderLine(l.DefaultSize, setBy is null ? autoSets[l.DefaultSize] : setBy.GetValueOrDefault(l.DefaultSize))).Where(x => x.Sets > 0).ToList();
        foreach (var t in IssueScopes.Types.Where(types.Contains))
        {
            var boms = TypeBoms(snap, bt, t);
            if (boms.Any(b => b.PerSet)) rows.AddRange(setsOut.Select(x => new IssueQtyRow(t, IssueScopes.SetObject, x.DefaultSize, x.Sets)));
            foreach (var g in cs.GroupBy(x => x.Variant))
                if (boms.Any(b => !b.PerSet && (b.ScopeVariant == g.Key || b.ScopeVariant is null)))
                    rows.AddRange(g.Select(x => new IssueQtyRow(t, g.Key, x.Size, x.Qty)));
                else if (!boms.Any(b => b.PerSet) && !IssueScopes.Optional(t))
                    errs.Add($"Chủng loại {g.Key} chưa có BOM {IssueScopes.Label(t)} hiệu lực cho đơn: khai báo BOM (rồi cập nhật cấu hình đơn) hoặc bỏ số lượng của chủng loại này.");
        }
        if (errs.Count == 0 && rows.Count == 0)
            errs.Add(cs.Count == 0 && setsOut.Count == 0 ? "Chưa nhập số lượng cấp."
                : types.Any(t => TypeBoms(snap, bt, t).Any(b => b.PerSet)) ? $"BOM {string.Join(" / ", types.Select(IssueScopes.Label))} khai báo theo bộ: nhập số bộ (cấp đủ các chủng loại)."
                : $"Đơn không có BOM {string.Join(" / ", types.Select(IssueScopes.Label))} cho các ô đã nhập.");
        var variants = snap.Variants.Select(v => v.Code).Where(v => cs.Any(x => x.Variant == v)).ToList();
        if (variants.Count == 0 && rows.Any(r => r.Object == IssueScopes.SetObject)) variants = snap.Variants.Select(v => v.Code).ToList();   // chỉ cấp theo bộ = cả bộ
        return (rows, variants, setsOut, errs);
    }

    /// <summary>
    /// UX-14 (mục 77): xem trước "NPL sẽ cấp" của lưới đang nhập (chưa lập phiếu) – cùng cách tính với phiếu nháp:
    /// nhu cầu theo định mức, dư / thiếu phiếu cũ của nơi nhận, đề xuất, tồn khả dụng, đủ / thiếu. Số lượng chưa hợp lệ → rỗng.
    /// </summary>
    public List<IssuePreviewLine> PreviewCells(long orderId, long placeId, IReadOnlyList<string> types, IReadOnlyList<IssueCell> cells, IReadOnlyList<OrderLine>? setRow)
    {
        var (rows, _, _, errs) = FromCells(orderId, types, cells, setRow);
        rows = rows.Where(r => r.Qty != 0).ToList();
        if (rows.Count == 0) return new();
        var order = MaterialOrder(orders.LoadSnapshot(orderId), types, BomTypes(orders.LoadSnapshot(orderId)));
        return PlanLines(orderId, placeId, types, rows).lines
            .Select(l => new IssuePreviewLine(l.Code, l.Name, l.Unit, l.Demand, l.Previous, l.Suggested, stock.OnHand(l.Code) - stock.ReservedForOthers(l.Code, orderId)))
            .OrderBy(l => order.IndexOf(l.Material) is var i && i >= 0 ? i : int.MaxValue).ThenBy(l => l.Material, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// NPL của một phiếu cấp – MỘT cách tính cho cả xem trước lẫn lập / sửa phiếu: nhu cầu = định mức × số lượng, trừ dư / cộng thiếu của nơi nhận.
    /// NPL nơi nhận đang thiếu từ lần trước cũng được đưa vào để cấp bù, chỉ khi thuộc BOM của các loại BOM trên phiếu.
    /// </summary>
    (List<(long Id, string Code, string Name, string Unit, decimal Demand, decimal Previous, decimal Suggested)> lines, List<string> issues) PlanLines(
        long orderId, long placeId, IReadOnlyList<string> types, IReadOnlyList<IssueQtyRow> rows)
    {
        var snap = orders.LoadSnapshot(orderId); var bt = BomTypes(snap);
        var raw = new Dictionary<string, decimal>(); var issues = new List<string>();
        foreach (var g in rows.GroupBy(r => r.Type))
        {
            var (dm, miss) = DemandFor(snap, bt, g.Key, g.Select(r => new IssueQty(r.Object, r.Size, r.Qty)).ToList());
            issues.AddRange(miss);
            foreach (var kv in dm) raw[kv.Key] = raw.GetValueOrDefault(kv.Key) + kv.Value;
        }
        var mats = new Queries(c).Materials().ToDictionary(m => m.Code);
        decimal Previous(string m) => stock.CarryClosing(orderId, mats[m].Id, IssueScopes.Place, placeId);
        var inBom = MaterialOrder(snap, types, bt).ToHashSet();
        var owed = Db.Query(c, "SELECT DISTINCT m.code FROM carry_ledger l JOIN material m ON m.id=l.material_id WHERE l.order_id=$o AND l.place_id=$p AND l.scope=$s",
                r => r.GetString(0), null, ("$o", orderId), ("$p", placeId), ("$s", IssueScopes.Place))
            .Where(m => !raw.ContainsKey(m) && inBom.Contains(m) && Previous(m) < 0);
        return (raw.Keys.Union(owed).OrderBy(x => x, StringComparer.Ordinal).Select(code =>
        {
            var m = mats[code]; var need = DemandCalculator.Round(raw.GetValueOrDefault(code)); var prev = Previous(code);
            return (m.Id, code, m.Name, m.Unit, need, prev, NplUnits.Suggest(Math.Max(0m, need - prev), m.Unit));
        }).ToList(), issues);
    }

    /// <summary>Phiếu cấp nháp theo ô chủng loại × size (số chiếc) + dòng bộ cho BOM khai theo bộ (null = tự tính).</summary>
    public long CreateIssueDraftCells(long orderId, long placeId, IReadOnlyList<string> types, IReadOnlyList<IssueCell> cells, IReadOnlyList<OrderLine>? setRow,
        string docNo, string? overReason = null)
    {
        OrderService.RequireOpen(c, orderId);
        RequireReceiver(placeId);
        var drafts = Convert.ToInt32(Db.Scalar(c, "SELECT COUNT(*) FROM stock_doc WHERE order_id=$o AND issue_place_id=$p AND type='OUT' AND status='DRAFT' AND ref_doc_id IS NULL AND scope IS NOT NULL",
            null, ("$o", orderId), ("$p", placeId)));
        if (drafts > 0) throw new BusinessException("Nơi nhận này đã có phiếu cấp nháp chưa xác nhận – sửa số lượng trên phiếu nháp đó.");
        var (rows, variants, sets, errs) = FromCells(orderId, types, cells, setRow);
        if (errs.Count > 0) throw new BusinessException(string.Join("\n", errs));
        return WriteIssue(orderId, placeId, types, variants, rows, sets, docNo, overReason, null);
    }

    /// <summary>Sửa số lượng (ô chủng loại × size, dòng bộ) của phiếu cấp nháp: kiểm lại phần còn lại (trừ phần của chính phiếu), tính lại NPL.</summary>
    public void UpdateIssueDraftCells(long docId, IReadOnlyList<IssueCell> cells, IReadOnlyList<OrderLine>? setRow, string? overReason = null)
    {
        var d = Db.Query(c, "SELECT order_id,issue_place_id,status,doc_no,scope FROM stock_doc WHERE id=$i AND type='OUT' AND scope IS NOT NULL AND ref_doc_id IS NULL",
            r => (o: r.GetInt64(0), p: r.GetInt64(1), st: r.GetString(2), no: r.GetString(3), scope: r.GetString(4)), null, ("$i", docId)).SingleOrDefault();
        if (d == default) throw new BusinessException("Không phải phiếu cấp phát.");
        if (d.st != "DRAFT") throw new BusinessException("Chỉ sửa số lượng phiếu nháp.");
        OrderService.RequireOpen(c, d.o);
        var types = IssueScopes.Split(d.scope);
        var (rows, variants, sets, errs) = FromCells(d.o, types, cells, setRow);
        if (errs.Count > 0) throw new BusinessException(string.Join("\n", errs));
        WriteIssue(d.o, d.p, types, variants, rows, sets, d.no, overReason, docId);
    }

    /// <summary>Lập + xác nhận ngay phiếu cấp theo ô (thực cấp = đề xuất).</summary>
    public long IssueNowCells(long orderId, long placeId, IReadOnlyList<string> types, IReadOnlyList<IssueCell> cells, IReadOnlyList<OrderLine>? setRow,
        string docNo, string? overReason = null, Action<long>? beforeConfirm = null)
    {
        var id = CreateIssueDraftCells(orderId, placeId, types, cells, setRow, docNo, overReason);
        SaveProfile(placeId, types, IssueScopes.Split(Db.Scalar(c, "SELECT issue_variants FROM stock_doc WHERE id=$i", null, ("$i", id)) as string ?? ""));
        FillActualFromSuggested(id);
        beforeConfirm?.Invoke(id);
        try { stock.Confirm(id); }
        catch (BusinessException ex) { throw new BusinessException($"Đã lập phiếu nháp {docNo} nhưng chưa xác nhận được: {ex.Message}\nSửa thực cấp trên phiếu nháp rồi xác nhận."); }
        return id;
    }

    /// <summary>
    /// Số lượng phiếu cấp theo ô chủng loại × size (chiếc; lấy số lớn nhất giữa các loại BOM của phiếu – cùng một số sản phẩm)
    /// và dòng bộ ("(Bộ)", số bộ của BOM khai theo bộ). Màn hình, phiếu in dùng để hiện khung số lượng.
    /// </summary>
    public static List<IssueCell> DocCells(SqliteConnection c, long docId) =>
        Db.Query(c, "SELECT object,size_code,qty FROM issue_qty WHERE doc_id=$d ORDER BY id", r => (o: r.GetString(0), s: r.GetString(1), q: Db.D(r.GetString(2))), null, ("$d", docId))
            .GroupBy(x => (x.o, x.s)).Select(g => new IssueCell(g.Key.o, g.Key.s, g.Max(x => x.q))).ToList();

    void RequireReceiver(long placeId)
    {
        var place = Db.Query(c, "SELECT kind,active,name FROM place WHERE id=$i", r => (kind: r.GetString(0), active: r.GetInt32(1) == 1, name: r.GetString(2)), null, ("$i", placeId)).SingleOrDefault();
        if (place == default) throw new BusinessException("Nơi nhận không tồn tại.");
        if (!place.active) throw new BusinessException($"{place.name} đã ngừng sử dụng.");
        if (place.kind == "XUAT") throw new BusinessException($"{place.name} chỉ là nơi xuất, không nhận cấp phát.");
    }

    /// <summary>Kho nhập thực cấp. 0 được giữ nguyên (không tự thay bằng đề xuất). Trả về các cảnh báo (không chặn).</summary>
    public List<string> SetActual(long docId, string materialCode, decimal actual)
    {
        if (actual < 0) throw new BusinessException("Thực cấp không được âm.");
        var doc = Db.Query(c, "SELECT status,order_id FROM stock_doc WHERE id=$i", r => (st: r.GetString(0), o: r.IsDBNull(1) ? (long?)null : r.GetInt64(1)), null, ("$i", docId)).SingleOrDefault();
        if (doc == default || doc.st != "DRAFT") throw new BusinessException("Chỉ nhập thực cấp cho phiếu nháp.");
        var mid = new CatalogRepository(c).MaterialId(materialCode);
        var line = Db.Query(c, "SELECT id,qty_suggested FROM stock_doc_line WHERE doc_id=$d AND material_id=$m AND subst_of IS NULL",
            r => (id: r.GetInt64(0), sug: r.IsDBNull(1) ? (decimal?)null : Db.D(r.GetString(1))), null, ("$d", docId), ("$m", mid)).SingleOrDefault();
        if (line == default) throw new BusinessException($"NPL {materialCode} không có trong phiếu.");
        Db.Exec(c, "UPDATE stock_doc_line SET qty=$q, entered=1 WHERE id=$i", null, ("$q", Db.D(actual)), ("$i", line.id));
        var warns = new List<string>();
        if (line.sug is decimal s && actual > s) warns.Add($"{materialCode}: thực cấp {AuditLog.N(actual)} vượt đề xuất {AuditLog.N(s)}.");
        var avail = stock.OnHand(materialCode) - stock.ReservedForOthers(materialCode, doc.o, exceptDocId: docId);
        if (actual > avail) warns.Add($"{materialCode}: thực cấp {AuditLog.N(actual)} vượt tồn khả dụng {AuditLog.N(avail)}.");
        return warns;
    }

    /// <summary>
    /// Với mỗi NPL của phiếu cấp: nhu cầu của phiếu (định mức × số SP, gồm hao hụt) và số dư của nơi nhận TRƯỚC phiếu này
    /// (dương = dư phiếu cũ, được trừ; âm = thiếu phiếu cũ, được cộng). Phiếu đã xác nhận lấy từ sổ cân đối; phiếu nháp lấy số dư hiện tại.
    /// </summary>
    public Dictionary<string, (decimal demand, decimal previous)> CarryInfo(long docId)
    {
        var d = Db.Query(c, "SELECT order_id,issue_place_id,status FROM stock_doc WHERE id=$i AND type='OUT' AND scope IS NOT NULL AND ref_doc_id IS NULL",
            r => (o: r.IsDBNull(0) ? 0L : r.GetInt64(0), p: r.IsDBNull(1) ? (long?)null : r.GetInt64(1), st: r.GetString(2)), null, ("$i", docId)).FirstOrDefault();
        if (d == default) return new();
        var lines = Db.Query(c, "SELECT m.code,l.material_id,COALESCE(l.demand,'0') FROM stock_doc_line l JOIN material m ON m.id=l.material_id WHERE l.doc_id=$d AND l.subst_of IS NULL",
            r => (code: r.GetString(0), mid: r.GetInt64(1), demand: Db.D(r.GetString(2))), null, ("$d", docId));
        var opening = d.st == "CONFIRMED"
            ? Db.Query(c, "SELECT material_id,opening FROM carry_ledger WHERE doc_id=$d ORDER BY id", r => (mid: r.GetInt64(0), op: Db.D(r.GetString(1))), null, ("$d", docId))
                .GroupBy(x => x.mid).ToDictionary(g => g.Key, g => g.First().op)
            : lines.ToDictionary(l => l.mid, l => stock.CarryClosing(d.o, l.mid, IssueScopes.Place, d.p));
        return lines.ToDictionary(l => l.code, l => (l.demand, opening.GetValueOrDefault(l.mid)));
    }

    // ---------------- Cấp NPL thay thế ----------------

    /// <summary>
    /// Cấp NPL thay thế trên phiếu cấp nháp (vd. thiếu khóa 61 cm → cấp khóa 64 cm): thêm dòng xuất NPL thay thế,
    /// sổ cân đối ghi vào NPL GỐC theo hệ số (1 đơn vị thay thế = <paramref name="factor"/> đơn vị gốc). Thực cấp NPL gốc nhập riêng (thường giảm tương ứng).
    /// </summary>
    public long AddSubstitute(long docId, string originalCode, string substituteCode, decimal qty, decimal factor = 1m, string? reason = null)
    {
        if (qty <= 0) throw new BusinessException("Số lượng thay thế phải lớn hơn 0.");
        if (factor <= 0) throw new BusinessException("Hệ số quy đổi phải lớn hơn 0.");
        if (originalCode == substituteCode) throw new BusinessException("NPL thay thế phải khác NPL gốc.");
        var d = Db.Query(c, "SELECT status,type,scope,ref_doc_id,customer_id,doc_no FROM stock_doc WHERE id=$i",
            r => (st: r.GetString(0), t: r.GetString(1), scope: r.IsDBNull(2) ? null : r.GetString(2), refd: !r.IsDBNull(3), cust: r.IsDBNull(4) ? (long?)null : r.GetInt64(4), no: r.GetString(5)), null, ("$i", docId)).SingleOrDefault();
        if (d == default || d.t != "OUT" || d.scope is null || d.refd) throw new BusinessException("Chỉ cấp NPL thay thế trên phiếu cấp phát theo đơn.");
        if (d.st != "DRAFT") throw new BusinessException("Phiếu đã xác nhận.");
        var cat = new CatalogRepository(c);
        var orig = cat.MaterialId(originalCode); var sub = cat.MaterialId(substituteCode);
        if (Convert.ToInt32(Db.Scalar(c, "SELECT COUNT(*) FROM stock_doc_line WHERE doc_id=$d AND material_id=$m AND subst_of IS NULL", null, ("$d", docId), ("$m", orig))) == 0)
            throw new BusinessException($"{originalCode} không có trong phiếu cấp này.");
        if (d.cust is long k) cat.RequireMaterialOfCustomer(substituteCode, k);
        var id = Db.Insert(c, "INSERT INTO stock_doc_line(doc_id,material_id,qty,entered,subst_of,subst_factor) VALUES($d,$m,$q,1,$o,$f)", null,
            ("$d", docId), ("$m", sub), ("$q", Db.D(qty)), ("$o", orig), ("$f", Db.D(factor)));
        AuditLog.Write(c, "stock_doc", "Cấp NPL thay thế", d.no, null, $"{substituteCode} {AuditLog.N(qty)} thay cho {originalCode} (hệ số {AuditLog.N(factor)})", reason, docId);
        return id;
    }

    public void RemoveSubstitute(long docId, long lineId)
    {
        if (Db.Scalar(c, "SELECT status FROM stock_doc WHERE id=$i", null, ("$i", docId)) as string != "DRAFT") throw new BusinessException("Phiếu đã xác nhận.");
        if (Db.Exec(c, "DELETE FROM stock_doc_line WHERE id=$l AND doc_id=$d AND subst_of IS NOT NULL", null, ("$l", lineId), ("$d", docId)) == 0)
            throw new BusinessException("Không thấy dòng thay thế.");
    }
}
