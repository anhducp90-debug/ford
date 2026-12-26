using Microsoft.Data.Sqlite;
using QuanLyNPL.Core;

namespace QuanLyNPL.Data;

public sealed class StockService(SqliteConnection c)
{
    static readonly Dictionary<string, int> Sign = new()
    { ["IN"] = 1, ["RETURN"] = 1, ["ADJUST_UP"] = 1, ["OUT"] = -1, ["ADJUST_DOWN"] = -1 };

    /// <summary>
    /// Phiếu kho thuộc một khách hàng: phiếu theo đơn lấy khách hàng của đơn; phiếu khác lấy theo tham số hoặc suy ra từ NPL.
    /// Mọi NPL trong phiếu phải thuộc khách hàng đó.
    /// </summary>
    public long CreateDraft(string type, string docNo, IReadOnlyList<(string material, decimal qty)> lines, long? orderId = null, string? note = null, long? customerId = null)
    {
        if (!Sign.ContainsKey(type)) throw new BusinessException($"Loại phiếu không hợp lệ: {type}");
        var cat = new CatalogRepository(c);
        foreach (var (m, q) in lines)
            if (q < 0) throw new BusinessException($"Số lượng âm ở NPL {m}");
        long? cust = customerId;
        if (orderId is long oid)
        {
            var oc = Convert.ToInt64(Db.Scalar(c, "SELECT customer_id FROM \"order\" WHERE id=$o", null, ("$o", oid)) ?? throw new BusinessException("Đơn hàng không tồn tại."));
            if (cust is not null && cust != oc) throw new BusinessException("Khách hàng của phiếu khác khách hàng của đơn.");
            cust = oc;
        }
        cust = cat.ResolveDocCustomer(lines.Select(l => l.material), cust);
        var resolved = lines.Select(l => (id: cat.MaterialId(l.material), l.qty)).ToList();   // tra mã trước khi mở transaction
        var custCode = cust is long kc ? Db.Scalar(c, "SELECT code FROM customer WHERE id=$k", null, ("$k", kc)) as string : null;
        using var tx = Db.Begin(c);
        var id = Db.Insert(c, "INSERT INTO stock_doc(type,doc_no,order_id,note,created_at,customer_id) VALUES($t,$n,$o,$note,$d,$k)", tx,
            ("$t", type), ("$n", docNo), ("$o", orderId), ("$note", note), ("$d", Db.Date(DateTime.Now)), ("$k", cust));
        foreach (var (m, q) in resolved)
            Db.Exec(c, "INSERT INTO stock_doc_line(doc_id,material_id,qty) VALUES($d,$m,$q)", tx,
                ("$d", id), ("$m", m), ("$q", Db.D(q)));
        if (type == "OUT" && orderId is long started) OrderService.PlanAgain(c, started, tx);
        AuditLog.Write(c, "stock_doc", "Lập phiếu nháp", docNo, null, $"{type} · KH {custCode} · " + string.Join("; ", lines.Select(l => $"{l.material}: {AuditLog.N(l.qty)}")), note, id, tx);
        tx.Commit();
        return id;
    }

    public decimal OnHand(string materialCode, SqliteTransaction? tx = null) =>
        Db.Query(c, "SELECT t.qty_signed FROM stock_txn t JOIN material m ON m.id=t.material_id WHERE m.code=$c",
            r => Db.D(r.GetString(0)), tx, ("$c", materialCode)).Sum();

    /// <summary>
    /// Lượng NPL đang giữ cho nơi khác: giữ kho của đơn khác + phiếu xuất NHÁP của đơn khác / phiếu không theo đơn (R2: phiếu nháp giữ chỗ).
    /// Phiếu nháp cùng đơn không tính (thủ kho thấy trên cùng đơn). <paramref name="exceptDocId"/> = phiếu đang xét: chỉ phiếu nháp lập TRƯỚC nó mới giữ chỗ (lập trước được trước).
    /// </summary>
    public decimal ReservedForOthers(string materialCode, long? exceptOrderId, SqliteTransaction? tx = null, long? exceptDocId = null) =>
        Db.Query(c, "SELECT r.qty FROM reservation r JOIN material m ON m.id=r.material_id WHERE m.code=$c AND r.active=1 AND ($o IS NULL OR r.order_id<>$o)",
            r => Db.D(r.GetString(0)), tx, ("$c", materialCode), ("$o", exceptOrderId)).Sum()
        + DraftHolders(materialCode, exceptOrderId, exceptDocId, tx).Sum(h => h.Qty);

    /// <summary>Phiếu xuất nháp (của đơn khác hoặc không theo đơn) đang giữ một NPL – để báo rõ phiếu nào giữ.</summary>
    public List<(string DocNo, decimal Qty)> DraftHolders(string materialCode, long? exceptOrderId, long? exceptDocId, SqliteTransaction? tx = null) =>
        Db.Query(c, $@"SELECT d.doc_no,{HeldQty} FROM stock_doc_line l JOIN stock_doc d ON d.id=l.doc_id JOIN material m ON m.id=l.material_id
                       WHERE m.code=$c AND d.type IN ('OUT','ADJUST_DOWN') AND d.status='DRAFT' AND ($x IS NULL OR d.id<$x)
                         AND ($o IS NULL OR d.order_id IS NULL OR d.order_id<>$o)",
            r => (no: r.GetString(0), q: Db.D(r.GetString(1))), tx, ("$c", materialCode), ("$o", exceptOrderId), ("$x", exceptDocId))
            .GroupBy(x => x.no).Select(g => (g.Key, g.Sum(x => x.q))).Where(x => x.Item2 > 0).ToList();

    /// <summary>
    /// Xác nhận phiếu trong một transaction nguyên tử: chỉ lúc này mới ghi stock_txn (và sổ carry nếu là phiếu cấp/trả/bù theo đơn).
    /// Không xác nhận phiếu rỗng/đã xác nhận; xuất không được làm tồn khả dụng âm.
    /// </summary>
    /// <remarks>Mục 79: thực cấp vượt đề xuất (cấp nguyên cây / nguyên cuộn) luôn là DƯ của nơi nhận, phiếu sau của cùng đơn tự trừ.
    /// Hao hụt chỉ ghi qua "Cấp thêm ngoài định mức" hoặc "Duyệt hao hụt" (đều có lý do + PIN quản lý).</remarks>
    public void Confirm(long docId)
    {
        using var tx = Db.Begin(c, deferred: false);   // BEGIN IMMEDIATE: khóa ghi, tránh 2 phiếu cùng dùng 1 lượng tồn
        var doc = Db.Query(c, "SELECT type,status,order_id,scope,ref_doc_id,kind,doc_no,issue_place_id,COALESCE(sub_kind,''),doc_date FROM stock_doc WHERE id=$i",
            r => (type: r.GetString(0), status: r.GetString(1), order: r.IsDBNull(2) ? (long?)null : r.GetInt64(2),
                  scope: r.IsDBNull(3) ? null : r.GetString(3), refDoc: r.IsDBNull(4) ? (long?)null : r.GetInt64(4),
                  kind: r.IsDBNull(5) ? null : r.GetString(5), no: r.GetString(6), place: r.IsDBNull(7) ? (long?)null : r.GetInt64(7),
                  sub: r.GetString(8), date: r.IsDBNull(9) ? (DateTime?)null : Db.Date(r.GetString(9))), tx, ("$i", docId)).SingleOrDefault();
        if (doc == default) throw new BusinessException("Phiếu không tồn tại.");
        if (doc.kind == TransferService.Kind) throw new BusinessException("Phiếu chuyển NPL giữa khách hàng phải xác nhận ở chức năng Chuyển NPL.");
        if (doc.status != "DRAFT") throw new BusinessException("Phiếu đã được xác nhận.");
        var lines = Db.Query(c, "SELECT l.material_id,m.code,l.qty,l.entered,l.demand,l.subst_of,l.subst_factor FROM stock_doc_line l JOIN material m ON m.id=l.material_id WHERE l.doc_id=$d",
            r => (id: r.GetInt64(0), code: r.GetString(1), qty: Db.D(r.GetString(2)), entered: r.GetInt32(3) == 1,
                  demand: r.IsDBNull(4) ? 0m : Db.D(r.GetString(4)), substOf: r.IsDBNull(5) ? (long?)null : r.GetInt64(5),
                  factor: r.IsDBNull(6) ? 1m : Db.D(r.GetString(6))), tx, ("$d", docId));
        var isIssue = doc.type == "OUT" && doc.scope is not null && doc.refDoc is null;   // phiếu cấp theo nhu cầu
        var isSupplement = doc.type == "OUT" && doc.scope is not null && doc.refDoc is not null;
        var isReturn = doc.type == "RETURN" && doc.order is not null && doc.scope is not null;
        var isRecall = isReturn && IssueService.IsRecall(c, docId);   // thu hồi việc: giảm cả nhu cầu (dòng demand âm)
        if (lines.Count == 0) throw new BusinessException("Phiếu rỗng, không thể xác nhận.");
        if (isRecall && new IssueService(c, new OrderService(c), this).RecallErrorsOnConfirm(docId) is { Count: > 0 } recallErrs)   // số liệu có thể đã đổi từ lúc lập nháp
            throw new BusinessException("Không xác nhận được phiếu thu hồi việc " + doc.no + ":\n" + string.Join("\n", recallErrs) + "\nHủy phiếu nháp và lập lại theo số còn thu hồi được.");
        if (isIssue)
        {
            var missing = lines.Where(l => !l.entered).Select(l => l.code).ToList();
            if (missing.Count > 0) throw new BusinessException("Kho chưa nhập thực cấp cho: " + string.Join(", ", missing) + " (nhập 0 nếu không cấp).");
        }
        if ((isIssue || isSupplement) && doc.order is long started) OrderService.PlanAgain(c, started, tx);
        if (!isIssue && lines.All(l => l.qty == 0) && !isRecall) throw new BusinessException("Phiếu rỗng, không thể xác nhận.");
        var sign = Sign[doc.type];

        if (sign < 0)
            foreach (var g in lines.GroupBy(l => l.code))
            {
                var avail = OnHand(g.Key, tx) - ReservedForOthers(g.Key, doc.order, tx, docId);
                var need = g.Sum(x => x.qty);
                if (need > avail)
                {
                    var held = DraftHolders(g.Key, doc.order, docId, tx);
                    throw new BusinessException($"Không đủ tồn khả dụng cho {g.Key}: cần {AuditLog.N(need)}, khả dụng {AuditLog.N(avail)}." +
                        (held.Count == 0 ? "" : $"\nĐang giữ cho phiếu nháp: {string.Join(", ", held.Select(h => $"{h.DocNo} ({AuditLog.N(h.Qty)})"))} – xác nhận hoặc hủy các phiếu đó, hoặc nhập thêm NPL."));
                }
            }
        if (doc.type == "IN" && doc.sub == OpeningKind)
            foreach (var l in lines)
                if (Convert.ToInt32(Db.Scalar(c, "SELECT COUNT(*) FROM stock_txn WHERE material_id=$m", tx, ("$m", l.id))) > 0)
                    throw new BusinessException($"{l.code} đã có giao dịch kho – tồn đầu kỳ chỉ khai một lần cho NPL chưa có giao dịch. Dùng kiểm kê để điều chỉnh.");

        // Sổ cân đối: dòng cấp NPL thay thế ghi vào NPL GỐC (quy đổi theo hệ số); trả NPL thay thế vượt phần đã nhận theo mã của nó thì trừ vào NPL gốc.
        var ledgerLines = new List<(long mid, decimal issued, decimal demand)>();
        if (isIssue || isSupplement)
            foreach (var l in lines)
                ledgerLines.Add(l.substOf is long orig ? (orig, l.qty * l.factor, 0m) : (l.id, l.qty, isIssue ? l.demand : 0m));
        if (isReturn && lines.GroupBy(l => l.id).FirstOrDefault(g => g.Count() > 1) is { } dup)   // mỗi dòng kiểm riêng với số đã nhận → hai dòng cùng mã sẽ trả vượt
            throw new BusinessException($"{dup.First().code} ghi {dup.Count()} dòng trên phiếu trả – gộp thành một dòng rồi xác nhận.");
        if (isReturn)
            foreach (var l in lines)
            {
                var scope = IssueScopes.Ledger(doc.scope!);
                var net = Math.Max(0m, CarryIssued(doc.order!.Value, l.id, scope, doc.place, tx));
                var subs = SubstitutesAt(doc.order!.Value, doc.place, l.id, tx);
                var own = Math.Max(0m, net - subs.Sum(s => s.Qty * s.Factor));   // sổ cân đối của mã gốc gồm cả phần cấp bằng mã thay thế
                if (subs.Count > 0 && l.qty > own)
                    throw new BusinessException($"Nơi này chỉ đang giữ {AuditLog.N(own)} {l.code}; phần còn lại đã cấp bằng NPL thay thế ({string.Join(", ", subs.Select(s => $"{s.Code} {AuditLog.N(s.Qty)}"))}) – ghi trả đúng mã thực nhận.");
                if (l.qty <= net) { ledgerLines.Add((l.id, -l.qty, isRecall ? l.demand : 0m)); continue; }
                var sub = Db.Query(c, @"SELECT l.subst_of,l.subst_factor FROM stock_doc_line l JOIN stock_doc d ON d.id=l.doc_id
                                        WHERE d.order_id=$o AND d.issue_place_id IS $p AND d.status='CONFIRMED' AND d.cancelled_by IS NULL AND l.material_id=$m AND l.subst_of IS NOT NULL
                                        ORDER BY l.id DESC LIMIT 1", r => (orig: r.GetInt64(0), f: Db.D(r.GetString(1))), tx, ("$o", doc.order), ("$p", doc.place), ("$m", l.id)).FirstOrDefault();
                var rest = l.qty - net;
                // Không trả quá số NPL thay thế nơi nhận đã nhận (trừ phần đã trả trước đó)
                decimal Sum(string sql) => Db.Query(c, sql, r => Db.D(r.GetString(0)), tx, ("$o", doc.order), ("$p", doc.place), ("$m", l.id), ("$d", docId)).Sum();
                var substIssued = Sum(@"SELECT l.qty FROM stock_doc_line l JOIN stock_doc d ON d.id=l.doc_id WHERE d.order_id=$o AND d.issue_place_id IS $p
                                        AND d.status='CONFIRMED' AND d.cancelled_by IS NULL AND d.reversal_of IS NULL AND l.material_id=$m AND l.subst_of IS NOT NULL AND d.id<>$d");
                var substReturned = Sum(@"SELECT l.qty FROM stock_doc_line l JOIN stock_doc d ON d.id=l.doc_id WHERE d.order_id=$o AND d.issue_place_id IS $p AND d.type='RETURN'
                                          AND d.status='CONFIRMED' AND d.cancelled_by IS NULL AND d.reversal_of IS NULL AND l.material_id=$m AND d.id<>$d");
                if (sub == default || rest > substIssued - substReturned || rest * sub.f > CarryIssued(doc.order!.Value, sub.orig, scope, doc.place, tx))
                    throw new BusinessException($"Trả {l.code} vượt lượng nơi nhận này đã nhận (đã nhận {AuditLog.N(net)}, trả {AuditLog.N(l.qty)}).");
                if (net > 0) ledgerLines.Add((l.id, -net, isRecall ? l.demand : 0m));
                ledgerLines.Add((sub.orig, -rest * sub.f, 0m));
            }

        var realNow = DateTime.Now;
        var at = BusinessTime(doc.date, realNow);
        PeriodLockService.EnsureOpen(c, at, "xác nhận phiếu " + doc.no, tx);
        var now = Db.Date(at);
        foreach (var l in lines.Where(l => l.qty > 0))
            Db.Exec(c, "INSERT INTO stock_txn(doc_id,material_id,qty_signed,created_at) VALUES($d,$m,$q,$t)", tx,
                ("$d", docId), ("$m", l.id), ("$q", Db.D(sign * l.qty)), ("$t", now));

        foreach (var (mid, issued, demand) in ledgerLines)
        {
            // Khóa sổ = đơn + nơi nhận + phạm vi + mã NPL: số dư nơi nhận này không dùng cho nơi nhận khác.
            // bù/trả không tạo nhu cầu mới; bù hao hụt = tiêu hao, không làm số dư dương
            var ledgerScope = IssueScopes.Ledger(doc.scope!);
            var opening = CarryClosing(doc.order!.Value, mid, ledgerScope, doc.place, tx);
            var loss = isSupplement && doc.sub == "BU_HAO_HUT" ? issued : 0m;
            Db.Exec(c, "INSERT INTO carry_ledger(order_id,material_id,scope,place_id,opening,issued,demand,loss,closing,doc_id,created_at) VALUES($o,$m,$s,$p,$op,$i,$d,$l,$cl,$doc,$t)", tx,
                ("$o", doc.order), ("$m", mid), ("$s", ledgerScope), ("$p", doc.place), ("$op", Db.D(opening)), ("$i", Db.D(issued)), ("$d", Db.D(demand)), ("$l", Db.D(loss)),
                ("$cl", Db.D(opening + issued - demand - loss)), ("$doc", docId), ("$t", now));
        }
        if (sign < 0 && doc.order is not null)   // lượng đã cấp thực tế tiêu thụ phần giữ kho của chính đơn
            foreach (var l in lines.Where(l => l.qty > 0)) ConsumeReservation(doc.order.Value, l.id, l.qty, tx);

        Db.Exec(c, "UPDATE stock_doc SET status='CONFIRMED', confirmed_at=$t WHERE id=$i", tx, ("$t", Db.Date(realNow)), ("$i", docId));
        AuditLog.Write(c, "stock_doc", "Xác nhận", doc.no, null,
            string.Join("; ", lines.Select(l => $"{l.code} {AuditLog.Signed(sign * l.qty)}")),
            doc.type switch { "IN" => doc.sub == OpeningKind ? "Tồn đầu kỳ" : "Nhập kho", "OUT" when OtherOutKinds.Any(k => k.Code == doc.sub) => "Xuất khác – " + OtherOutLabel(doc.sub), "RETURN" => "Trả NPL", "OUT" => isIssue ? "Xuất cấp phát" : isSupplement ? (doc.sub == "BU_HAO_HUT" ? "Cấp thêm ngoài định mức" : "Xuất bù thiếu") : "Xuất kho", "ADJUST_UP" => "Điều chỉnh tăng", _ => "Điều chỉnh giảm" },
            docId, tx);
        tx.Commit();
        // Thu hồi việc đổi lũy kế đã cấp: phần cấp vượt đơn (đơn đã giảm) thay đổi → ghi lại dư của nơi nhận cho khớp (như hủy phiếu)
        if (isRecall) new IssueService(c, new OrderService(c), this).ReconcileOverOrder(doc.order!.Value);
    }

    /// <summary>NPL thay thế nơi nhận đang giữ thay cho mã gốc (đã cấp − đã trả), kèm hệ số quy đổi về mã gốc.</summary>
    public List<(string Code, decimal Qty, decimal Factor)> SubstitutesAt(long orderId, long? placeId, long originalId, SqliteTransaction? tx = null)
    {
        const string Live = "d.order_id=$o AND d.issue_place_id IS $p AND d.status='CONFIRMED' AND d.cancelled_by IS NULL AND d.reversal_of IS NULL";
        var given = Db.Query(c, $"SELECT l.material_id,m.code,l.qty,l.subst_factor FROM stock_doc_line l JOIN stock_doc d ON d.id=l.doc_id JOIN material m ON m.id=l.material_id WHERE {Live} AND d.type='OUT' AND l.subst_of=$m ORDER BY l.id",
            r => (id: r.GetInt64(0), code: r.GetString(1), q: Db.D(r.GetString(2)), f: Db.D(r.GetString(3))), tx, ("$o", orderId), ("$p", placeId), ("$m", originalId));
        var res = new List<(string, decimal, decimal)>();
        foreach (var g in given.GroupBy(x => (x.id, x.code)))
        {
            // hàng cùng mã nhận theo định mức của chính nó được trả trước (như lúc ghi sổ phiếu trả)
            decimal Sum(string cond) => Db.Query(c, $"SELECT l.qty FROM stock_doc_line l JOIN stock_doc d ON d.id=l.doc_id WHERE {Live} AND l.material_id=$m AND {cond}", r => Db.D(r.GetString(0)), tx,
                ("$o", orderId), ("$p", placeId), ("$m", g.Key.id)).Sum();
            var left = g.Sum(x => x.q) - Math.Max(0m, Sum("d.type='RETURN'") - Sum("d.type='OUT' AND l.subst_of IS NULL"));
            if (left > 0) res.Add((g.Key.code, left, g.Last().f));
        }
        return res;
    }

    // ---------------- Ngày chứng từ, tồn đầu kỳ, xuất khác ----------------

    /// <summary>Lùi ngày chứng từ tối đa (ngày). Không cho ngày tương lai.</summary>
    public const int MaxBackDays = 31;
    public const string OpeningKind = "TON_DAU";

    /// <summary>Loại phiếu xuất khác (không theo đơn): trả khách hàng, trả nhà cung cấp, thanh lý / hủy, xuất mẫu, khác.</summary>
    public static readonly (string Code, string Label)[] OtherOutKinds =
        { ("TRA_KH", "Trả khách hàng"), ("TRA_NCC", "Trả nhà cung cấp (hàng lỗi)"), ("THANH_LY", "Thanh lý / hủy"), ("XUAT_MAU", "Xuất mẫu"), ("KHAC", "Khác") };
    public static string OtherOutLabel(string? code) => OtherOutKinds.FirstOrDefault(k => k.Code == code).Label ?? "";

    /// <summary>Thời điểm ghi giao dịch: ngày chứng từ + giờ hiện tại (ngày chứng từ hôm nay hoặc không có → hiện tại).</summary>
    public static DateTime BusinessTime(DateTime? docDate, DateTime now) =>
        docDate is DateTime d && d.Date != now.Date ? d.Date.Add(now.TimeOfDay) : now;

    public static void ValidateDocDate(DateTime date, DateTime? today = null)
    {
        var t = (today ?? DateTime.Today).Date;
        if (date.Date > t) throw new BusinessException("Ngày chứng từ không được sau hôm nay.");
        if (date.Date < t.AddDays(-MaxBackDays)) throw new BusinessException($"Ngày chứng từ lùi tối đa {MaxBackDays} ngày (từ {t.AddDays(-MaxBackDays):dd/MM/yyyy}).");
    }

    /// <summary>Đặt ngày chứng từ cho phiếu nháp (null = ngày lập). Lùi ngày được ghi nhật ký.</summary>
    public void SetDocDate(long docId, DateTime? date)
    {
        var d = Db.Query(c, "SELECT status,doc_no,doc_date FROM stock_doc WHERE id=$i", r => (st: r.GetString(0), no: r.GetString(1), old: r.IsDBNull(2) ? null : r.GetString(2)), null, ("$i", docId)).SingleOrDefault();
        if (d == default) throw new BusinessException("Phiếu không tồn tại.");
        if (d.st != "DRAFT") throw new BusinessException("Phiếu đã xác nhận, không sửa ngày chứng từ.");
        if (date is DateTime dt) { ValidateDocDate(dt); PeriodLockService.EnsureOpen(c, dt, "lập phiếu"); }
        var v = date is DateTime x && x.Date != DateTime.Today ? Db.Date(x.Date) : null;
        if (v == d.old) return;
        Db.Exec(c, "UPDATE stock_doc SET doc_date=$v WHERE id=$i", null, ("$v", v), ("$i", docId));
        if (v is not null) AuditLog.Write(c, "stock_doc", "Lùi ngày chứng từ", d.no, null, $"Ngày chứng từ {date:dd/MM/yyyy}", null, docId);
    }

    /// <summary>Phiếu tồn đầu kỳ (khởi tạo số liệu khi bắt đầu dùng phần mềm): chỉ cho NPL chưa có giao dịch kho.</summary>
    public long CreateOpening(string docNo, IReadOnlyList<(string material, decimal qty)> lines, long customerId, DateTime? date = null)
    {
        using var tx = Db.Begin(c);   // ngày chứng từ sai / kỳ đã khóa: không để phiếu nháp ghi dở
        var id = CreateDraft("IN", docNo, lines, null, "Tồn đầu kỳ (khởi tạo)", customerId);
        Db.Exec(c, "UPDATE stock_doc SET sub_kind=$k WHERE id=$i", null, ("$k", OpeningKind), ("$i", id));
        if (date is not null) SetDocDate(id, date);
        tx.Commit();
        return id;
    }

    /// <summary>Phiếu xuất khác – không theo đơn: trả khách hàng, trả NCC hàng lỗi, thanh lý / hủy, xuất mẫu, khác (bắt buộc ghi lý do).</summary>
    public long CreateOtherOut(string docNo, string kind, IReadOnlyList<(string material, decimal qty)> lines, string? note, long customerId, DateTime? date = null)
    {
        if (OtherOutKinds.All(k => k.Code != kind)) throw new BusinessException("Chọn loại xuất khác.");
        if (kind is "KHAC" or "THANH_LY" && string.IsNullOrWhiteSpace(note)) throw new BusinessException("Xuất " + OtherOutLabel(kind).ToLowerInvariant() + " phải ghi lý do.");
        if (lines.Count == 0 || lines.All(l => l.qty <= 0)) throw new BusinessException("Chưa nhập số lượng xuất.");
        var id = CreateDraft("OUT", docNo, lines.Where(l => l.qty > 0).ToList(), null, note, customerId);
        Db.Exec(c, "UPDATE stock_doc SET sub_kind=$k WHERE id=$i", null, ("$k", kind), ("$i", id));
        if (date is not null) SetDocDate(id, date);
        return id;
    }

    /// <summary>Đổi loại / lý do của phiếu xuất khác còn nháp.</summary>
    public void SetOtherOutKind(long docId, string kind, string? note)
    {
        if (OtherOutKinds.All(k => k.Code != kind)) throw new BusinessException("Chọn loại xuất khác.");
        if (Db.Exec(c, "UPDATE stock_doc SET sub_kind=$k, note=$n WHERE id=$i AND status='DRAFT' AND type='OUT' AND order_id IS NULL", null, ("$k", kind), ("$n", note), ("$i", docId)) == 0)
            throw new BusinessException("Chỉ sửa phiếu xuất khác còn nháp.");
    }

    /// <summary>Tồn tại một thời điểm (giao dịch trước <paramref name="before"/>).</summary>
    public decimal OnHandBefore(string materialCode, DateTime before, SqliteTransaction? tx = null) =>
        Db.Query(c, "SELECT t.qty_signed FROM stock_txn t JOIN material m ON m.id=t.material_id WHERE m.code=$c AND t.created_at<$t",
            r => Db.D(r.GetString(0)), tx, ("$c", materialCode), ("$t", Db.Date(before))).Sum();

    void ConsumeReservation(long orderId, long materialId, decimal qty, SqliteTransaction tx)
    {
        var rs = Db.Query(c, "SELECT id,qty FROM reservation WHERE order_id=$o AND material_id=$m AND active=1", r => (r.GetInt64(0), Db.D(r.GetString(1))), tx, ("$o", orderId), ("$m", materialId));
        foreach (var (id, q) in rs)
        {
            var left = Math.Max(0m, q - qty);
            Db.Exec(c, "UPDATE reservation SET qty=$q, active=$a WHERE id=$i", tx, ("$q", Db.D(left)), ("$a", left > 0 ? 1 : 0), ("$i", id));
        }
    }

    // Khóa sổ cân đối: (đơn, mã NPL, phạm vi, nơi nhận). placeId null = sổ cũ trước khi cân đối theo nơi nhận.
    const string Key = "order_id=$o AND material_id=$m AND scope=$s AND place_id IS $p";

    /// <summary>Số dư cuối của bản ghi MỚI NHẤT trong đúng nơi nhận + phạm vi (không SUM).</summary>
    public decimal CarryClosing(long orderId, long materialId, string scope, long? placeId, SqliteTransaction? tx = null) =>
        Db.Query(c, $"SELECT closing FROM carry_ledger WHERE {Key} ORDER BY id DESC LIMIT 1",
            r => Db.D(r.GetString(0)), tx, ("$o", orderId), ("$m", materialId), ("$s", scope), ("$p", placeId)).FirstOrDefault();

    /// <summary>Tổng nhu cầu đã được tính vào sổ của nơi nhận + phạm vi (cộng các nhu cầu theo kỳ, không phải số dư).</summary>
    public decimal CarryAccountedDemand(long orderId, long materialId, string scope, long? placeId, SqliteTransaction? tx = null) =>
        Db.Query(c, $"SELECT demand FROM carry_ledger WHERE {Key}",
            r => Db.D(r.GetString(0)), tx, ("$o", orderId), ("$m", materialId), ("$s", scope), ("$p", placeId)).Sum();


    /// <summary>Lượng một nơi nhận đã nhận ròng (cấp + bù − trả − chuyển đi) – giới hạn cho phiếu trả.</summary>
    public decimal CarryIssued(long orderId, long materialId, string scope, long? placeId, SqliteTransaction? tx = null) =>
        Db.Query(c, $"SELECT issued FROM carry_ledger WHERE {Key}",
            r => Db.D(r.GetString(0)), tx, ("$o", orderId), ("$m", materialId), ("$s", scope), ("$p", placeId)).Sum();

    /// <summary>Hủy phiếu nháp (chưa phát sinh giao dịch nên được xóa; có ghi nhật ký). Phiếu đã xác nhận thì không xóa.</summary>
    public void DeleteDraft(long docId, string reason)
    {
        using var tx = Db.Begin(c, deferred: false);
        var d = Db.Query(c, "SELECT status,doc_no,COALESCE(kind,'') FROM stock_doc WHERE id=$i", r => (r.GetString(0), r.GetString(1), r.GetString(2)), tx, ("$i", docId)).SingleOrDefault();
        if (d == default) throw new BusinessException("Phiếu không tồn tại.");
        if (d.Item3 == TransferService.Kind) throw new BusinessException("Phiếu chuyển NPL phải hủy ở chức năng Chuyển NPL.");
        if (d.Item1 != "DRAFT") throw new BusinessException("Phiếu đã xác nhận, không xóa; dùng trả/điều chỉnh/phiếu đảo.");
        if (Convert.ToInt32(Db.Scalar(c, "SELECT COUNT(*) FROM stock_doc WHERE ref_doc_id=$i", tx, ("$i", docId))) > 0)
            throw new BusinessException("Phiếu đang được phiếu khác tham chiếu.");
        Db.Exec(c, "DELETE FROM issue_qty WHERE doc_id=$i", tx, ("$i", docId));
        Db.Exec(c, "DELETE FROM issue_set WHERE doc_id=$i", tx, ("$i", docId));
        Db.Exec(c, "DELETE FROM stock_doc_line WHERE doc_id=$i", tx, ("$i", docId));
        Db.Exec(c, "DELETE FROM stock_doc WHERE id=$i", tx, ("$i", docId));
        AuditLog.Write(c, "stock_doc", "Hủy phiếu nháp", d.Item2, reason: reason, entityId: docId, tx: tx);
        tx.Commit();
    }

    /// <summary>Thay toàn bộ dòng của phiếu nháp thường (nhập, xuất tự do, trả, xuất bù). Phiếu cấp theo nhu cầu dùng SetActual; phiếu chuyển dùng chức năng Chuyển NPL.</summary>
    public void ReplaceDraftLines(long docId, IReadOnlyList<(string material, decimal qty)> lines)
    {
        var d = Db.Query(c, "SELECT status,COALESCE(kind,''),customer_id,scope,ref_doc_id,type FROM stock_doc WHERE id=$i",
            r => (st: r.GetString(0), kind: r.GetString(1), cust: r.IsDBNull(2) ? (long?)null : r.GetInt64(2), scope: r.IsDBNull(3) ? null : r.GetString(3), refDoc: !r.IsDBNull(4), type: r.GetString(5)),
            null, ("$i", docId)).SingleOrDefault();
        if (d == default) throw new BusinessException("Phiếu không tồn tại.");
        if (d.st != "DRAFT") throw new BusinessException("Phiếu đã xác nhận, không sửa.");
        if (d.kind == TransferService.Kind) throw new BusinessException("Phiếu chuyển NPL sửa ở chức năng Chuyển NPL.");
        if (d.type == "OUT" && d.scope is not null && !d.refDoc) throw new BusinessException("Phiếu cấp theo nhu cầu: nhập thực cấp từng dòng.");
        if (IssueService.IsRecall(c, docId)) throw new BusinessException("Phiếu thu hồi việc: nhập thực trả từng dòng (dòng NPL theo định mức của phần thu hồi).");
        if (lines.Any(l => l.qty < 0)) throw new BusinessException("Số lượng không được âm.");
        var cat = new CatalogRepository(c);
        var cust = cat.ResolveDocCustomer(lines.Select(l => l.material), d.cust);
        var resolved = lines.Select(l => (id: cat.MaterialId(l.material), l.qty)).ToList();
        using var tx = Db.Begin(c);
        Db.Exec(c, "DELETE FROM stock_doc_line WHERE doc_id=$d", tx, ("$d", docId));
        foreach (var (m, q) in resolved)
            Db.Exec(c, "INSERT INTO stock_doc_line(doc_id,material_id,qty) VALUES($d,$m,$q)", tx, ("$d", docId), ("$m", m), ("$q", Db.D(q)));
        Db.Exec(c, "UPDATE stock_doc SET customer_id=$k WHERE id=$d", tx, ("$k", cust), ("$d", docId));
        AuditLog.Write(c, "stock_doc", "Sửa phiếu nháp", (string?)Db.Scalar(c, "SELECT doc_no FROM stock_doc WHERE id=$d", tx, ("$d", docId)), null,
            string.Join("; ", lines.Select(l => $"{l.material}: {AuditLog.N(l.qty)}")), null, docId, tx);
        tx.Commit();
    }

    public void ReleaseReservation(long reservationId)
    {
        var r = Db.Query(c, "SELECT o.order_no,m.code,r.qty FROM reservation r JOIN \"order\" o ON o.id=r.order_id JOIN material m ON m.id=r.material_id WHERE r.id=$i",
            x => (x.GetString(0), x.GetString(1), Db.D(x.GetString(2))), null, ("$i", reservationId)).SingleOrDefault();
        Db.Exec(c, "UPDATE reservation SET active=0 WHERE id=$i", null, ("$i", reservationId));
        if (r != default) AuditLog.Write(c, "reservation", "Nhả giữ kho", $"{r.Item1} / {r.Item2}", $"Giữ {AuditLog.N(r.Item3)}", "0", entityId: reservationId);
    }

    public void Reserve(long orderId, string materialCode, decimal qty)
    {
        if (qty <= 0) throw new BusinessException("Số lượng giữ phải dương.");
        OrderService.RequireOpen(c, orderId);
        var oc = Convert.ToInt64(Db.Scalar(c, "SELECT customer_id FROM \"order\" WHERE id=$o", null, ("$o", orderId)) ?? throw new BusinessException("Đơn hàng không tồn tại."));
        new CatalogRepository(c).RequireMaterialOfCustomer(materialCode, oc);
        var avail = OnHand(materialCode) - ReservedForOthers(materialCode, orderId);
        if (qty > avail) throw new BusinessException($"Không đủ tồn khả dụng để giữ {materialCode}: khả dụng {AuditLog.N(avail)}.");
        var mid = new CatalogRepository(c).MaterialId(materialCode);
        using var tx = Db.Begin(c);
        Db.Exec(c, "UPDATE reservation SET active=0 WHERE order_id=$o AND material_id=$m AND active=1", tx, ("$o", orderId), ("$m", mid));
        Db.Exec(c, "INSERT INTO reservation(order_id,material_id,qty) VALUES($o,$m,$q)", tx, ("$o", orderId), ("$m", mid), ("$q", Db.D(qty)));
        AuditLog.Write(c, "reservation", "Giữ kho", $"{Db.Scalar(c, "SELECT order_no FROM \"order\" WHERE id=$o", tx, ("$o", orderId))} / {materialCode}", null, AuditLog.N(qty), entityId: orderId, tx: tx);
        tx.Commit();
    }

    /// <summary>Kiểm tra khả năng đáp ứng của đơn: nhu cầu từ snapshot so với tồn khả dụng (trừ phiếu cấp nháp của đơn và lượng giữ cho đơn khác).</summary>
    public AvailabilityResult CheckOrder(long orderId, OrderService orders) => CheckOrder(orderId, orders.CalculateDemand(orderId));

    /// <summary>Số liệu kho đọc một lần cho cả phạm vi: mỗi đơn chỉ còn tra từ điển, không quét lại toàn bộ giao dịch.</summary>
    sealed class ReadCache
    {
        public Dictionary<string, decimal> OnHand = new(StringComparer.Ordinal), Received = new(StringComparer.Ordinal), NonIn = new(StringComparer.Ordinal), Reserved = new(StringComparer.Ordinal);
        public Dictionary<(long order, string code), decimal> OrderOutRet = new(), ReservedOwn = new();
        public List<(string code, decimal q, long? order)> Drafts = new();
        public Dictionary<long, List<(string code, decimal i, decimal l)>> Ledger = new();
    }
    ReadCache? _cache;

    /// <summary>
    /// Phạm vi chỉ đọc khi duyệt nhiều đơn (Tổng quan, Việc cần làm, báo cáo đáp ứng): số liệu kho tính một lần rồi dùng lại.
    /// Không ghi dữ liệu kho trong phạm vi này.
    /// </summary>
    public IDisposable ReadScope()
    {
        if (_cache is not null) return new Scope(null);
        var k = new ReadCache();
        static void Add<TK>(Dictionary<TK, decimal> d, TK key, decimal q) where TK : notnull => d[key] = d.GetValueOrDefault(key) + q;
        foreach (var t in Db.Query(c, "SELECT m.code,t.qty_signed,d.type,d.order_id FROM stock_txn t JOIN stock_doc d ON d.id=t.doc_id JOIN material m ON m.id=t.material_id",
                     r => (code: r.GetString(0), q: Db.D(r.GetString(1)), type: r.GetString(2), order: r.IsDBNull(3) ? (long?)null : r.GetInt64(3))))
        {
            Add(k.OnHand, t.code, t.q);
            if (t.type == "IN") { Add(k.Received, t.code, t.q); continue; }
            Add(k.NonIn, t.code, t.q);
            if (t.type is "OUT" or "RETURN" && t.order is long o) Add(k.OrderOutRet, (o, t.code), t.q);
        }
        foreach (var r in Db.Query(c, "SELECT m.code,r.qty,r.order_id FROM reservation r JOIN material m ON m.id=r.material_id WHERE r.active=1",
                     r => (code: r.GetString(0), q: Db.D(r.GetString(1)), order: r.GetInt64(2))))
        { Add(k.Reserved, r.code, r.q); Add(k.ReservedOwn, (r.order, r.code), r.q); }
        k.Drafts = Db.Query(c, $@"SELECT m.code,{HeldQty},d.order_id FROM stock_doc_line l JOIN stock_doc d ON d.id=l.doc_id JOIN material m ON m.id=l.material_id
                                  WHERE d.type='OUT' AND d.status='DRAFT'", r => (r.GetString(0), Db.D(r.GetString(1)), r.IsDBNull(2) ? (long?)null : r.GetInt64(2)));
        foreach (var g in Db.Query(c, "SELECT l.order_id,m.code,l.issued,l.loss FROM carry_ledger l JOIN material m ON m.id=l.material_id",
                     r => (o: r.GetInt64(0), code: r.GetString(1), i: Db.D(r.GetString(2)), l: Db.D(r.GetString(3)))).GroupBy(x => x.o))
            k.Ledger[g.Key] = g.Select(x => (x.code, x.i, x.l)).ToList();
        _cache = k;
        return new Scope(() => _cache = null);
    }
    sealed class Scope(Action? end) : IDisposable { public void Dispose() => end?.Invoke(); }

    public AvailabilityResult CheckOrder(long orderId, DemandResult demand) => Stock.Check(demand, Positions(orderId, demand.TotalByMaterial.Keys));

    /// <summary>Lượng một dòng phiếu nháp đang giữ: thực cấp nếu kho đã nhập, chưa nhập thì đề xuất.</summary>
    public const string HeldQty = "CASE WHEN l.entered=0 THEN COALESCE(l.qty_suggested,l.qty) ELSE l.qty END";

    /// <summary>Vị thế kho của các NPL đối với một đơn (gộp truy vấn cho cả đơn).</summary>
    public List<StockPosition> Positions(long orderId, IEnumerable<string> materials)
    {
        var mats = materials.ToList();
        if (_cache is ReadCache k)
        {
            var mine = k.Drafts.Where(x => x.order == orderId).GroupBy(x => x.code).ToDictionary(g => g.Key, g => g.Sum(x => x.q));
            var all = k.Drafts.GroupBy(x => x.code).ToDictionary(g => g.Key, g => g.Sum(x => x.q));
            var led = k.Ledger.GetValueOrDefault(orderId) ?? new();
            return mats.Select(m => new StockPosition(m, k.OnHand.GetValueOrDefault(m),
                k.Reserved.GetValueOrDefault(m) - k.ReservedOwn.GetValueOrDefault((orderId, m)) + all.GetValueOrDefault(m) - mine.GetValueOrDefault(m),
                led.Where(x => x.code == m).Sum(x => x.i - x.l), k.Received.GetValueOrDefault(m), mine.GetValueOrDefault(m),
                led.Where(x => x.code == m).Sum(x => x.l), -(k.NonIn.GetValueOrDefault(m) - k.OrderOutRet.GetValueOrDefault((orderId, m))))).ToList();
        }
        var codes = System.Text.Json.JsonSerializer.Serialize(mats);
        Dictionary<string, decimal> Sum(string sql) =>
            Db.Query(c, sql, r => (code: r.GetString(0), q: Db.D(r.GetString(1))), null, ("$codes", codes), ("$o", orderId))
              .GroupBy(x => x.code).ToDictionary(g => g.Key, g => g.Sum(x => x.q));
        const string In = "m.code IN (SELECT value FROM json_each($codes))";
        var onHand = Sum($"SELECT m.code,t.qty_signed FROM stock_txn t JOIN material m ON m.id=t.material_id WHERE {In}");
        var received = Sum($"SELECT m.code,t.qty_signed FROM stock_txn t JOIN stock_doc d ON d.id=t.doc_id JOIN material m ON m.id=t.material_id WHERE d.type='IN' AND {In}");
        var reserved = Sum($"SELECT m.code,r.qty FROM reservation r JOIN material m ON m.id=r.material_id WHERE {In} AND r.active=1 AND r.order_id<>$o");
        var drafts = Db.Query(c, $@"SELECT m.code,{HeldQty},d.order_id IS NOT NULL AND d.order_id=$o FROM stock_doc_line l JOIN stock_doc d ON d.id=l.doc_id JOIN material m ON m.id=l.material_id
                                    WHERE d.type='OUT' AND d.status='DRAFT' AND {In}",
                r => (code: r.GetString(0), q: Db.D(r.GetString(1)), mine: r.GetInt64(2) == 1), null, ("$codes", codes), ("$o", orderId));
        var ledger = Db.Query(c, $"SELECT m.code,l.issued,l.loss FROM carry_ledger l JOIN material m ON m.id=l.material_id WHERE l.order_id=$o AND {In}",
                r => (code: r.GetString(0), i: Db.D(r.GetString(1)), l: Db.D(r.GetString(2))), null, ("$codes", codes), ("$o", orderId));
        // Xuất / điều chỉnh không thuộc phiếu cấp – trả của chính đơn: xuất cho đơn khác, xuất khác, chuyển khách hàng, kiểm kê (dương = giảm tồn)
        var otherIn = Sum($@"SELECT m.code,t.qty_signed FROM stock_txn t JOIN stock_doc d ON d.id=t.doc_id JOIN material m ON m.id=t.material_id
                              WHERE d.type<>'IN' AND NOT (d.type IN ('OUT','RETURN') AND d.order_id IS NOT NULL AND d.order_id=$o) AND {In}");
        decimal Held(string m, bool mine) => drafts.Where(x => x.code == m && x.mine == mine).Sum(x => x.q);
        return mats.Select(m => new StockPosition(m, onHand.GetValueOrDefault(m), reserved.GetValueOrDefault(m) + Held(m, false),
            ledger.Where(x => x.code == m).Sum(x => x.i - x.l), received.GetValueOrDefault(m), Held(m, true),
            ledger.Where(x => x.code == m).Sum(x => x.l), -otherIn.GetValueOrDefault(m))).ToList();
    }

    /// <summary>Ghi số hóa đơn của khách hàng (chứng từ gốc) cho phiếu nhập khi còn nháp; trống = không có hóa đơn. Nhập ở màn Phiếu nhập.</summary>
    public void SetInvoice(long docId, string? invoiceNo)
    {
        var st = Db.Scalar(c, "SELECT status FROM stock_doc WHERE id=$i", null, ("$i", docId)) as string ?? throw new BusinessException("Phiếu không tồn tại.");
        if (st != "DRAFT") throw new BusinessException("Phiếu đã xác nhận, không sửa số hóa đơn.");
        Db.Exec(c, "UPDATE stock_doc SET invoice_no=$n WHERE id=$i", null, ("$n", string.IsNullOrWhiteSpace(invoiceNo) ? null : invoiceNo.Trim()), ("$i", docId));
    }

    /// <summary>Ghi số đơn cho phiếu nhập khi còn nháp (không bắt buộc; null = nhập chung cho khách hàng). Chỉ để lập bảng NPL cho khách theo đơn – tồn kho vẫn dùng chung.</summary>
    public void SetReceiptOrder(long docId, long? orderId)
    {
        var d = Db.Query(c, "SELECT type,status,customer_id,order_id FROM stock_doc WHERE id=$i", r => (type: r.GetString(0), st: r.GetString(1), cust: r.IsDBNull(2) ? (long?)null : r.GetInt64(2),
            order: r.IsDBNull(3) ? (long?)null : r.GetInt64(3)), null, ("$i", docId)).SingleOrDefault();
        if (d == default) throw new BusinessException("Phiếu không tồn tại.");
        if (d.type != "IN") throw new BusinessException("Chỉ ghi số đơn cho phiếu nhập.");
        if (d.st != "DRAFT") throw new BusinessException("Phiếu đã xác nhận, không sửa số đơn.");
        if (d.order == orderId) return;
        if (orderId is long o)
        {
            OrderService.RequireOpen(c, o);
            if (Db.Scalar(c, "SELECT customer_id FROM \"order\" WHERE id=$o", null, ("$o", o)) as long? != d.cust) throw new BusinessException("Đơn hàng không thuộc khách hàng của phiếu nhập.");
        }
        Db.Exec(c, "UPDATE stock_doc SET order_id=$o WHERE id=$i", null, ("$o", orderId), ("$i", docId));
    }

    /// <summary>Ghi chú / lý do của phiếu (khi còn nháp).</summary>
    public void SetNote(long docId, string? note)
    {
        var st = Db.Scalar(c, "SELECT status FROM stock_doc WHERE id=$i", null, ("$i", docId)) as string ?? throw new BusinessException("Phiếu không tồn tại.");
        if (st != "DRAFT") throw new BusinessException("Phiếu đã xác nhận, không sửa ghi chú.");
        Db.Exec(c, "UPDATE stock_doc SET note=$n WHERE id=$i", null, ("$n", string.IsNullOrWhiteSpace(note) ? null : note.Trim()), ("$i", docId));
    }

    /// <summary>
    /// Dòng nhập theo đơn vị phụ (vd. kg): số lượng tồn = số nhập × hệ số (làm tròn 2 số lẻ); lưu số nhập, đơn vị, hệ số để đối chiếu.
    /// Đơn vị phải đúng đơn vị nhập phụ đã khai báo của NPL.
    /// </summary>
    public void ApplyEntries(long docId, IReadOnlyList<(string material, decimal entryQty, string unit, decimal factor)> entries)
    {
        if (entries.Count == 0) return;
        var st = Db.Scalar(c, "SELECT status FROM stock_doc WHERE id=$i", null, ("$i", docId)) as string ?? throw new BusinessException("Phiếu không tồn tại.");
        if (st != "DRAFT") throw new BusinessException("Phiếu đã xác nhận.");
        using var tx = Db.Begin(c);
        foreach (var (m, q, u, f) in entries)
        {
            var alt = Db.Scalar(c, "SELECT alt_unit FROM material WHERE code=$c", tx, ("$c", m)) as string;
            if (!string.Equals(alt, u, StringComparison.OrdinalIgnoreCase)) throw new BusinessException($"{m}: chưa khai báo đơn vị nhập {u} (Thiết lập › Nguyên phụ liệu > Quy đổi).");
            if (q < 0 || f <= 0) throw new BusinessException($"{m}: số nhập không được âm, hệ số phải lớn hơn 0.");
            if (Db.Exec(c, @"UPDATE stock_doc_line SET qty=$q, entry_qty=$e, entry_unit=$u, entry_factor=$f
                             WHERE doc_id=$d AND material_id=(SELECT id FROM material WHERE code=$c)", tx,
                    ("$q", Db.D(Math.Round(q * f, 2, MidpointRounding.AwayFromZero))), ("$e", Db.D(q)), ("$u", alt), ("$f", Db.D(f)), ("$d", docId), ("$c", m)) == 0)
                throw new BusinessException($"{m} không có trong phiếu.");
        }
        tx.Commit();
    }

    /// <summary>
    /// Số lượng theo chứng từ của khách + ghi chú chênh lệch từng dòng phiếu nhập (mục 81), theo ĐVT tồn. Chỉ để đối chiếu và in phiếu:
    /// tồn kho luôn tính theo số thực nhận.
    /// </summary>
    public void SetDocQuantities(long docId, IReadOnlyList<(string material, decimal docQty, string? note)> lines)
    {
        var d = Db.Query(c, "SELECT status,type FROM stock_doc WHERE id=$i", r => (st: r.GetString(0), type: r.GetString(1)), null, ("$i", docId)).SingleOrDefault();
        if (d == default) throw new BusinessException("Phiếu không tồn tại.");
        if (d.type != "IN") throw new BusinessException("Chỉ phiếu nhập mới có số lượng theo chứng từ.");
        if (d.st != "DRAFT") throw new BusinessException("Phiếu đã xác nhận, không sửa số lượng theo chứng từ.");
        using var tx = Db.Begin(c);
        foreach (var (m, q, note) in lines)
        {
            if (q < 0) throw new BusinessException($"{m}: số lượng theo chứng từ không được âm.");
            if (Db.Exec(c, "UPDATE stock_doc_line SET doc_qty=$q, line_note=$n WHERE doc_id=$d AND material_id=(SELECT id FROM material WHERE code=$c)", tx,
                    ("$q", Db.D(q)), ("$n", string.IsNullOrWhiteSpace(note) ? null : note.Trim()), ("$d", docId), ("$c", m)) == 0)
                throw new BusinessException($"{m} không có trong phiếu.");
        }
        tx.Commit();
    }

    public const string ReversalKind = "HUY";

    /// <summary>
    /// Hủy phiếu ĐÃ XÁC NHẬN bằng phiếu đảo (không xóa dữ liệu): đảo tồn kho và sổ cân đối, phiếu gốc đánh dấu "đã hủy"
    /// nên số lượng sản phẩm trên phiếu cấp được trả lại phần còn cấp. Bắt buộc lý do; giao diện yêu cầu PIN quản lý.
    /// </summary>
    public long Reverse(long docId, string reason, string reversalNo)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessException("Hủy phiếu đã xác nhận phải có lý do.");
        var d = Db.Query(c, "SELECT status,doc_no,type,COALESCE(kind,''),order_id,cancelled_by,reversal_of,customer_id FROM stock_doc WHERE id=$i",
            r => (st: r.GetString(0), no: r.GetString(1), type: r.GetString(2), kind: r.GetString(3), order: r.IsDBNull(4) ? (long?)null : r.GetInt64(4),
                  cancelled: !r.IsDBNull(5), isRev: !r.IsDBNull(6), cust: r.IsDBNull(7) ? (long?)null : r.GetInt64(7)), null, ("$i", docId)).SingleOrDefault();
        if (d == default) throw new BusinessException("Phiếu không tồn tại.");
        if (d.st != "CONFIRMED") throw new BusinessException("Phiếu nháp thì hủy nháp, không cần phiếu đảo.");
        if (d.cancelled) throw new BusinessException($"Phiếu {d.no} đã được hủy trước đó.");
        if (d.isRev) throw new BusinessException("Không hủy phiếu hủy; lập lại phiếu đúng nếu cần.");
        if (d.kind == TransferService.Kind) throw new BusinessException("Phiếu chuyển NPL giữa khách hàng: lập phiếu chuyển ngược để hoàn lại.");
        if (d.order is long o) OrderService.RequireOpen(c, o);
        var refs = Db.Query(c, "SELECT doc_no FROM stock_doc WHERE ref_doc_id=$i AND status='CONFIRMED' AND cancelled_by IS NULL", r => r.GetString(0), null, ("$i", docId));
        if (refs.Count > 0) throw new BusinessException($"Phiếu {d.no} đã có phiếu xuất bù {string.Join(", ", refs)} – hủy các phiếu bù đó trước.");
        if (d.type == "OUT" && d.order is long ord0)
        {
            // Phiếu cấp của nơi nhận đã có phiếu thu hồi việc: hủy phiếu cấp làm số đã cấp của nơi đó âm → hủy phiếu thu hồi trước.
            var recalls = Db.Query(c, @"SELECT DISTINCT r.doc_no FROM stock_doc r JOIN issue_qty q ON q.doc_id=r.id JOIN stock_doc s ON s.id=$i
                                        WHERE r.type='RETURN' AND r.order_id=$o AND r.issue_place_id=s.issue_place_id AND r.cancelled_by IS NULL AND r.reversal_of IS NULL",
                r => r.GetString(0), null, ("$i", docId), ("$o", ord0));
            if (recalls.Count > 0) throw new BusinessException($"Nơi nhận của phiếu {d.no} đã có phiếu thu hồi việc {string.Join(", ", recalls)} – hủy phiếu thu hồi trước.");
            // Nơi nhận đã trả kho NPL của phiếu này: hủy phiếu cấp nữa thì NPL đó được cộng vào kho hai lần.
            foreach (var m in Db.Query(c, "SELECT DISTINCT l.material_id,m.code,s.issue_place_id FROM stock_doc_line l JOIN stock_doc s ON s.id=l.doc_id JOIN material m ON m.id=l.material_id WHERE s.id=$i AND s.issue_place_id IS NOT NULL",
                         r => (id: r.GetInt64(0), code: r.GetString(1), place: r.GetInt64(2)), null, ("$i", docId)))
            {
                var at = Db.Query(c, @"SELECT d.doc_no,d.type,l.qty FROM stock_doc_line l JOIN stock_doc d ON d.id=l.doc_id
                                       WHERE d.order_id=$o AND d.issue_place_id=$p AND l.material_id=$m AND d.id<>$i AND d.type IN ('OUT','RETURN') AND d.status='CONFIRMED' AND d.cancelled_by IS NULL AND d.reversal_of IS NULL",
                    r => (no: r.GetString(0), ret: r.GetString(1) == "RETURN", q: Db.D(r.GetString(2))), null, ("$o", ord0), ("$p", m.place), ("$m", m.id), ("$i", docId));
                var back = at.Where(x => x.ret && x.q > 0).ToList();
                if (back.Count == 0) continue;
                decimal Moved(string side) => Db.Query(c, $"SELECT l.qty FROM surplus_transfer_line l JOIN surplus_transfer t ON t.id=l.transfer_id WHERE t.{side}_order_id=$o AND t.{side}_place_id=$p AND l.material_id=$m",
                    r => Db.D(r.GetString(0)), null, ("$o", ord0), ("$p", m.place), ("$m", m.id)).Sum();
                var left = at.Where(x => !x.ret).Sum(x => x.q) + Moved("to") - Moved("from") - back.Sum(x => x.q);
                if (left < 0) throw new BusinessException($"Không hủy được phiếu {d.no}: nơi nhận đã trả kho {m.code} ở phiếu {string.Join(", ", back.Select(x => x.no).Distinct())} – hủy phiếu trả đó trước, nếu không {m.code} bị cộng vào kho hai lần.");
            }
        }
        if (d.order is not null && new IssueService(c, new OrderService(c), this).ReverseBlocks(docId) is { Count: > 0 } blocks)
            throw new BusinessException($"Không hủy được phiếu {d.no}:\n" + string.Join("\n", blocks));
        var txns = Db.Query(c, "SELECT t.material_id,m.code,t.qty_signed FROM stock_txn t JOIN material m ON m.id=t.material_id WHERE t.doc_id=$d",
            r => (mid: r.GetInt64(0), code: r.GetString(1), q: Db.D(r.GetString(2))), null, ("$d", docId));
        // Đảo phiếu làm GIẢM tồn (hủy nhập / trả / điều chỉnh tăng): không được làm tồn khả dụng âm
        foreach (var g in txns.Where(t => t.q > 0).GroupBy(t => t.code))
        {
            var avail = OnHand(g.Key) - ReservedForOthers(g.Key, d.order);
            if (g.Sum(x => x.q) > avail) throw new BusinessException($"Không hủy được: {g.Key} đã dùng một phần (cần đảo {AuditLog.N(g.Sum(x => x.q))}, tồn khả dụng {AuditLog.N(avail)}).");
        }
        var ledger = Db.Query(c, "SELECT order_id,material_id,scope,place_id,issued,demand,loss FROM carry_ledger WHERE doc_id=$d ORDER BY id",
            r => (o: r.GetInt64(0), m: r.GetInt64(1), s: r.GetString(2), p: r.IsDBNull(3) ? (long?)null : r.GetInt64(3), i: Db.D(r.GetString(4)), dm: Db.D(r.GetString(5)), l: Db.D(r.GetString(6))), null, ("$d", docId));
        // Đã điều chuyển dư đi nơi khác: hủy phiếu này làm số dư của nơi nhận âm trong khi NPL dư đã sang đơn khác (tồn sổ sách phình) → bắt điều chuyển ngược trước.
        foreach (var g in ledger.GroupBy(l => (l.o, l.m, l.s, l.p)))
        {
            var after = CarryClosing(g.Key.o, g.Key.m, g.Key.s, g.Key.p) - g.Sum(l => l.i) + g.Sum(l => l.dm) + g.Sum(l => l.l);
            if (after >= 0 || after >= CarryClosing(g.Key.o, g.Key.m, g.Key.s, g.Key.p)) continue;
            if (Db.Query(c, "SELECT doc_no FROM loss_writeoff WHERE order_id=$o AND material_id=$m AND place_id IS $p AND cancelled_by IS NULL AND reversal_of IS NULL",
                    r => r.GetString(0), null, ("$o", g.Key.o), ("$m", g.Key.m), ("$p", g.Key.p)) is { Count: > 0 } wo)
                throw new BusinessException($"Không hủy được phiếu {d.no}: phần dư của nơi nhận đã duyệt hao hụt ({string.Join(", ", wo.Distinct())}). Hủy duyệt hao hụt ở màn Quyết toán & đóng đơn trước.");
            var moved = Db.Scalar(c, @"SELECT COUNT(*) FROM surplus_transfer t JOIN surplus_transfer_line tl ON tl.transfer_id=t.id
                                       WHERE t.from_order_id=$o AND tl.material_id=$m AND (t.from_place_id=$p OR ($p IS NULL AND t.from_place_id IS NULL))", null,
                ("$o", g.Key.o), ("$m", g.Key.m), ("$p", g.Key.p));
            if (Convert.ToInt64(moved) > 0)
                throw new BusinessException($"Không hủy được phiếu {d.no}: phần NPL dư của nơi nhận đã được điều chuyển sang đơn / nơi nhận khác (hủy xong số dư còn {AuditLog.N(after)}). Điều chuyển ngược phần dư về nơi cũ trước, rồi hủy phiếu.");
        }
        PeriodLockService.EnsureOpen(c, DateTime.Now, "hủy phiếu");
        var now = Db.Date(DateTime.Now);
        using var tx = Db.Begin(c, deferred: false);
        var id = Db.Insert(c, @"INSERT INTO stock_doc(type,doc_no,status,order_id,scope,issue_place_id,from_place_id,to_place_id,customer_id,note,created_at,confirmed_at,kind,reversal_of,sub_kind)
                                SELECT type,$n,'CONFIRMED',order_id,scope,issue_place_id,from_place_id,to_place_id,customer_id,$note,$t,$t,$k,id,sub_kind FROM stock_doc WHERE id=$i", tx,
            ("$n", reversalNo), ("$note", $"Hủy phiếu {d.no}: {reason.Trim()}"), ("$t", now), ("$k", ReversalKind), ("$i", docId));
        Db.Exec(c, "INSERT INTO stock_doc_line(doc_id,material_id,qty,entered) SELECT $r,material_id,qty,1 FROM stock_doc_line WHERE doc_id=$i", tx, ("$r", id), ("$i", docId));
        foreach (var t in txns)
            Db.Exec(c, "INSERT INTO stock_txn(doc_id,material_id,qty_signed,created_at) VALUES($d,$m,$q,$t)", tx, ("$d", id), ("$m", t.mid), ("$q", Db.D(-t.q)), ("$t", now));
        foreach (var l in ledger)
        {
            var opening = CarryClosing(l.o, l.m, l.s, l.p, tx);
            Db.Exec(c, "INSERT INTO carry_ledger(order_id,material_id,scope,place_id,opening,issued,demand,loss,closing,doc_id,created_at) VALUES($o,$m,$s,$p,$op,$i,$dm,$l,$cl,$doc,$t)", tx,
                ("$o", l.o), ("$m", l.m), ("$s", l.s), ("$p", l.p), ("$op", Db.D(opening)), ("$i", Db.D(-l.i)), ("$dm", Db.D(-l.dm)), ("$l", Db.D(-l.l)),
                ("$cl", Db.D(opening - l.i + l.dm + l.l)), ("$doc", id), ("$t", now));
        }
        Db.Exec(c, "UPDATE stock_doc SET cancelled_by=$r WHERE id=$i", tx, ("$r", id), ("$i", docId));
        AuditLog.Write(c, "stock_doc", "Hủy phiếu đã xác nhận", d.no, "Đã xác nhận", $"Hủy bằng phiếu {reversalNo}", reason.Trim(), docId, tx);
        tx.Commit();
        // Hủy phiếu cấp của đơn đã giảm: phần cấp vượt đơn thay đổi → ghi lại dư của nơi nhận cho khớp
        if (d.order is long ord && ledger.Count > 0) { var os = new OrderService(c); new IssueService(c, os, this).ReconcileOverOrder(ord); }
        return id;
    }
}
