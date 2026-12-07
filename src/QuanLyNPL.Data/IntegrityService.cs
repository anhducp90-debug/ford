using Microsoft.Data.Sqlite;

namespace QuanLyNPL.Data;

/// <summary>Một phát hiện của bước tự kiểm tra dữ liệu. Level: "Lỗi" (số liệu sai, cần xử lý) hoặc "Cảnh báo" (cần xem lại).</summary>
public sealed record IntegrityIssue(string Level, string Area, string Message, string? Ref = null);

/// <summary>
/// Tự kiểm tra toàn vẹn số liệu kho (chạy khi mở phần mềm và khi bấm nút):
/// 1) Giao dịch kho chỉ có ở phiếu đã xác nhận, khớp số lượng từng dòng phiếu;
/// 2) Tồn kho không âm (hiện tại và tại mọi thời điểm);
/// 3) Sổ cân đối từng nơi nhận liên tục (số dư đầu = số dư cuối lần trước; cuối = đầu + cấp − nhu cầu − hao hụt);
/// 4) Phiếu hủy và phiếu đảo khớp nhau;
/// 5) Số liệu kỳ đã khóa sổ không đổi so với lúc khóa;
/// 6) Cấp vượt số lượng đơn không có lý do; đơn đã đóng còn dư phải xử lý; giữ kho của đơn đã đóng.
/// </summary>
public sealed class IntegrityService(SqliteConnection c)
{
    const decimal Eps = 0.0001m;

    /// <summary>Kết quả lần kiểm tra gần nhất (khi mở phần mềm / bấm nút) – trang Việc cần làm dùng để nhắc.</summary>
    public static List<IntegrityIssue>? LastResult { get; private set; }
    public static DateTime? LastRun { get; private set; }
    public static List<IntegrityIssue> Refresh(SqliteConnection c)
    {
        LastResult = new IntegrityService(c).Run(); LastRun = DateTime.Now;
        return LastResult;
    }

    public List<IntegrityIssue> Run()
    {
        var res = new List<IntegrityIssue>();
        void Err(string area, string msg, string? r = null) => res.Add(new("Lỗi", area, msg, r));
        void Warn(string area, string msg, string? r = null) => res.Add(new("Cảnh báo", area, msg, r));

        // 1. Giao dịch ↔ phiếu
        foreach (var no in Db.Query(c, "SELECT DISTINCT d.doc_no FROM stock_txn t JOIN stock_doc d ON d.id=t.doc_id WHERE d.status<>'CONFIRMED'", r => r.GetString(0)))
            Err("Giao dịch kho", $"Phiếu nháp {no} đã có giao dịch kho (phiếu nháp không được đổi tồn).", no);
        foreach (var n in Db.Query(c, "SELECT COUNT(*) FROM stock_txn t LEFT JOIN stock_doc d ON d.id=t.doc_id WHERE d.id IS NULL", r => r.GetInt64(0)).Where(n => n > 0))
            Err("Giao dịch kho", $"{n} giao dịch kho không thuộc phiếu nào.");
        var sign = new Dictionary<string, int> { ["IN"] = 1, ["RETURN"] = 1, ["ADJUST_UP"] = 1, ["OUT"] = -1, ["ADJUST_DOWN"] = -1 };
        var lineSum = Db.Query(c, @"SELECT d.id,d.doc_no,d.type,l.material_id,l.qty,COALESCE(d.kind,'') FROM stock_doc d JOIN stock_doc_line l ON l.doc_id=d.id WHERE d.status='CONFIRMED'",
                r => (id: r.GetInt64(0), no: r.GetString(1), type: r.GetString(2), mid: r.GetInt64(3), q: Db.D(r.GetString(4)), rev: r.GetString(5) == StockService.ReversalKind))
            .GroupBy(x => (x.id, x.no, type: x.rev ? "R" + x.type : x.type, x.mid)).ToDictionary(g => g.Key, g => g.Sum(x => x.q));
        var txnSum = Db.Query(c, "SELECT doc_id,material_id,qty_signed FROM stock_txn", r => (doc: r.GetInt64(0), mid: r.GetInt64(1), q: Db.D(r.GetString(2))))
            .GroupBy(x => (x.doc, x.mid)).ToDictionary(g => g.Key, g => g.Sum(x => x.q));
        var mat = Db.Query(c, "SELECT id,code FROM material", r => (r.GetInt64(0), r.GetString(1))).ToDictionary(x => x.Item1, x => x.Item2);
        foreach (var ((id, no, type, mid), q) in lineSum)
        {
            var rev = type.StartsWith('R');
            if (!sign.TryGetValue(rev ? type[1..] : type, out var sg)) continue;
            if (rev) sg = -sg;   // phiếu đảo: cùng loại với phiếu gốc, giao dịch ngược dấu
            var t = txnSum.GetValueOrDefault((id, mid));
            if (Math.Abs(t - sg * q) > Eps) Err("Giao dịch kho", $"Phiếu {no} / {mat.GetValueOrDefault(mid)}: dòng phiếu {AuditLog.N(q)} nhưng giao dịch kho {AuditLog.Signed(t)}.", no);
        }

        // 2. Tồn không âm (hiện tại và theo thời gian)
        var txns = Db.Query(c, "SELECT material_id,qty_signed,created_at,id FROM stock_txn ORDER BY created_at,id",
            r => (mid: r.GetInt64(0), q: Db.D(r.GetString(1)), at: r.GetString(2)));
        foreach (var g in txns.GroupBy(t => t.mid))
        {
            decimal bal = 0; string? firstNeg = null;
            foreach (var t in g) { bal += t.q; if (bal < -Eps && firstNeg is null) firstNeg = t.at; }
            if (bal < -Eps) Err("Tồn kho", $"{mat.GetValueOrDefault(g.Key)}: tồn hiện tại âm {AuditLog.N(bal)}.", mat.GetValueOrDefault(g.Key));
            else if (firstNeg is not null) Warn("Tồn kho", $"{mat.GetValueOrDefault(g.Key)}: tồn bị âm tạm thời ngày {Db.Date(firstNeg):dd/MM/yyyy} (thường do phiếu lùi ngày chứng từ) – kiểm tra thứ tự chứng từ.", mat.GetValueOrDefault(g.Key));
        }

        // 3. Sổ cân đối liên tục
        var ledger = Db.Query(c, @"SELECT l.id,l.order_id,l.material_id,l.scope,l.place_id,l.opening,l.issued,l.demand,l.loss,l.closing,COALESCE(o.order_no,''),COALESCE(p.name,'')
                                   FROM carry_ledger l LEFT JOIN ""order"" o ON o.id=l.order_id LEFT JOIN place p ON p.id=l.place_id ORDER BY l.id",
            r => (id: r.GetInt64(0), o: r.GetInt64(1), m: r.GetInt64(2), s: r.GetString(3), p: r.IsDBNull(4) ? (long?)null : r.GetInt64(4),
                  op: Db.D(r.GetString(5)), iss: Db.D(r.GetString(6)), dem: Db.D(r.GetString(7)), loss: Db.D(r.GetString(8)), cl: Db.D(r.GetString(9)), no: r.GetString(10), pl: r.GetString(11)));
        foreach (var g in ledger.GroupBy(x => (x.o, x.m, x.s, x.p)))
        {
            decimal prev = 0;
            foreach (var x in g)
            {
                var where = $"Đơn {x.no} / {x.pl} / {mat.GetValueOrDefault(x.m)}";
                if (Math.Abs(x.op - prev) > Eps) { Err("Sổ cân đối", $"{where}: số dư đầu {AuditLog.N(x.op)} khác số dư cuối lần trước {AuditLog.N(prev)}.", x.no); }
                if (Math.Abs(x.cl - (x.op + x.iss - x.dem - x.loss)) > Eps) Err("Sổ cân đối", $"{where}: số dư cuối {AuditLog.N(x.cl)} ≠ đầu + cấp − nhu cầu − hao hụt.", x.no);
                prev = x.cl;
            }
        }

        // 4. Phiếu hủy ↔ phiếu đảo
        foreach (var (no, revNo, ok) in Db.Query(c, @"SELECT d.doc_no,COALESCE(r.doc_no,'?'),CASE WHEN r.reversal_of=d.id THEN 1 ELSE 0 END FROM stock_doc d LEFT JOIN stock_doc r ON r.id=d.cancelled_by WHERE d.cancelled_by IS NOT NULL",
                     r => (r.GetString(0), r.GetString(1), r.GetInt32(2) == 1)))
        {
            if (!ok) { Err("Hủy phiếu", $"Phiếu {no} ghi đã hủy nhưng không có phiếu đảo hợp lệ ({revNo}).", no); continue; }
        }
        foreach (var no in Db.Query(c, @"SELECT d.doc_no FROM stock_doc d WHERE d.cancelled_by IS NOT NULL AND
                     ABS((SELECT COALESCE(SUM(CAST(qty_signed AS REAL)),0) FROM stock_txn WHERE doc_id=d.id) + (SELECT COALESCE(SUM(CAST(qty_signed AS REAL)),0) FROM stock_txn WHERE doc_id=d.cancelled_by)) > 0.0001",
                     r => r.GetString(0)))
            Err("Hủy phiếu", $"Phiếu {no} và phiếu đảo không triệt tiêu nhau về tồn kho.", no);

        // 5. Kỳ đã khóa sổ không đổi
        var lk = Db.Query(c, "SELECT id,locked_until FROM period_lock WHERE action='LOCK' ORDER BY id DESC LIMIT 1", r => (id: r.GetInt64(0), u: Db.Date(r.GetString(1)))).FirstOrDefault();
        if (lk != default && PeriodLockService.LockedUntil(c) is not null)
        {
            var cut = Db.Date(lk.u.Date.AddDays(1));
            var now = Db.Query(c, "SELECT material_id,qty_signed FROM stock_txn WHERE created_at<$c", r => (r.GetInt64(0), Db.D(r.GetString(1))), null, ("$c", cut))
                .GroupBy(x => x.Item1).ToDictionary(g => g.Key, g => g.Sum(x => x.Item2));
            var snap = Db.Query(c, "SELECT material_id,qty FROM period_lock_balance WHERE lock_id=$l", r => (r.GetInt64(0), Db.D(r.GetString(1))), null, ("$l", lk.id)).ToDictionary(x => x.Item1, x => x.Item2);
            foreach (var m in now.Keys.Union(snap.Keys))
                if (Math.Abs(now.GetValueOrDefault(m) - snap.GetValueOrDefault(m)) > Eps)
                    Err("Khóa sổ", $"{mat.GetValueOrDefault(m)}: tồn đến {lk.u:dd/MM/yyyy} là {AuditLog.N(now.GetValueOrDefault(m))}, khác lúc khóa sổ ({AuditLog.N(snap.GetValueOrDefault(m))}) – số liệu kỳ đã khóa bị thay đổi.", mat.GetValueOrDefault(m));
        }

        // 6. Nghiệp vụ đơn hàng
        var orders = new OrderService(c); var stock = new StockService(c); var iss = new IssueService(c, orders, stock);
        foreach (var o in new Queries(c).Orders())
        {
            List<(string Type, IssuableObject Obj, SizeProgress P)> prog;
            try { prog = iss.Progress(o.Id); } catch (Exception ex) { Err("Đơn hàng", $"Đơn {o.No}: không tính được tiến độ cấp ({ex.Message}).", o.No); continue; }
            var overReason = Db.Scalar(c, "SELECT COUNT(*) FROM stock_doc WHERE order_id=$o AND over_reason IS NOT NULL AND cancelled_by IS NULL", null, ("$o", o.Id)) is long n && n > 0;
            var adjusted = Db.Scalar(c, "SELECT COUNT(*) FROM audit_log WHERE entity='order' AND entity_id=$o AND action='Điều chỉnh'", null, ("$o", o.Id)) is long an && an > 0;
            foreach (var p in prog.Where(p => p.P.Issued > p.P.Ordered + Eps))
            {
                var what = $"Đơn {o.No}: {IssueScopes.Label(p.Type)} / {p.Obj.Label} size {p.P.Size} đã cấp {AuditLog.N(p.P.Issued)} > đơn {AuditLog.N(p.P.Ordered)}";
                if (overReason) Warn("Đơn hàng", what + " (cấp vượt có lý do).", o.No);
                else if (adjusted) { if (o.Status == "OPEN") Warn("Đơn hàng", what + " do giảm đơn sau khi cấp – NPL của phần vượt đã tính là dư của nơi nhận: trả kho hoặc điều chuyển.", o.No); }
                else Err("Đơn hàng", what + " mà không có lý do cấp vượt.", o.No);
            }
            if (o.Status == "CLOSED")
            {
                var tol = iss.ToleratedOnClose(o.Id);
                foreach (var s in iss.Settlement(o.Id).Where(s => s.Due > 0 && !iss.ToleratedAtClose(s, tol)))
                    Warn("Đơn hàng", $"Đơn {o.No} đã đóng nhưng {s.Place} còn dư {AuditLog.N(s.Due)} {s.Unit} {s.Material}.", o.No);
                if (Db.Scalar(c, "SELECT COUNT(*) FROM reservation WHERE order_id=$o AND active=1", null, ("$o", o.Id)) is long rn && rn > 0)
                    Warn("Giữ kho", $"Đơn {o.No} đã đóng nhưng còn {rn} dòng giữ kho – nhả giữ để NPL dùng cho đơn khác.", o.No);
            }
        }
        return res;
    }
}
