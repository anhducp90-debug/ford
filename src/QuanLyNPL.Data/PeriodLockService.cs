using Microsoft.Data.Sqlite;

namespace QuanLyNPL.Data;

public sealed record PeriodLockRow(long Id, string Action, DateTime? LockedUntil, string? Reason, DateTime CreatedAt);

/// <summary>
/// Khóa sổ theo kỳ: mọi giao dịch kho có ngày ≤ ngày khóa không được lập, xác nhận, lùi ngày vào hay xóa –
/// số liệu Nhập – xuất – tồn của kỳ đã khóa cố định. Hủy phiếu cũ vẫn được (phiếu đảo ghi vào ngày hiện tại, kỳ đang mở).
/// Mỗi lần khóa lưu tồn từng NPL tại ngày khóa để tự kiểm tra về sau.
/// </summary>
public sealed class PeriodLockService(SqliteConnection c)
{
    /// <summary>Ngày đã khóa sổ (hết ngày đó); null = chưa khóa.</summary>
    public static DateTime? LockedUntil(SqliteConnection c, SqliteTransaction? tx = null) =>
        Db.Query(c, "SELECT action,locked_until FROM period_lock ORDER BY id DESC LIMIT 1",
            r => r.GetString(0) == "LOCK" && !r.IsDBNull(1) ? Db.Date(r.GetString(1)) : (DateTime?)null, tx).FirstOrDefault();

    public DateTime? LockedUntil() => LockedUntil(c);

    /// <summary>Chặn ghi giao dịch vào kỳ đã khóa.</summary>
    public static void EnsureOpen(SqliteConnection c, DateTime at, string what, SqliteTransaction? tx = null)
    {
        if (LockedUntil(c, tx) is DateTime l && at.Date <= l.Date)
            throw new BusinessException($"Kỳ đến hết ngày {l:dd/MM/yyyy} đã khóa sổ – không {what} vào ngày {at:dd/MM/yyyy}. Chọn ngày sau {l:dd/MM/yyyy} hoặc nhờ quản lý mở khóa sổ.");
    }

    /// <summary>Khóa sổ đến hết ngày <paramref name="until"/> (không được lùi so với lần khóa hiện tại, không quá hôm nay).</summary>
    public long Lock(DateTime until, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessException("Khóa sổ phải ghi lý do (vd. chốt số liệu tháng 11/2026).");
        if (until.Date > DateTime.Today) throw new BusinessException("Không khóa sổ ngày trong tương lai.");
        if (LockedUntil() is DateTime cur && until.Date <= cur.Date) throw new BusinessException($"Sổ đã khóa đến {cur:dd/MM/yyyy}; ngày khóa mới phải sau ngày đó.");
        var cut = Db.Date(until.Date.AddDays(1));
        using var tx = c.BeginTransaction(deferred: false);
        var id = Db.Insert(c, "INSERT INTO period_lock(action,locked_until,reason,created_at) VALUES('LOCK',$u,$r,$t)", tx,
            ("$u", Db.Date(until.Date)), ("$r", reason.Trim()), ("$t", Db.Date(DateTime.Now)));
        Db.Exec(c, @"INSERT INTO period_lock_balance(lock_id,material_id,qty)
                     SELECT $l, material_id, printf('%s', 0) FROM stock_txn WHERE created_at<$c GROUP BY material_id", tx, ("$l", id), ("$c", cut));
        foreach (var (mid, q) in Db.Query(c, "SELECT material_id,qty_signed FROM stock_txn WHERE created_at<$c", r => (r.GetInt64(0), Db.D(r.GetString(1))), tx, ("$c", cut))
                     .GroupBy(x => x.Item1).Select(g => (g.Key, g.Sum(x => x.Item2))))
            Db.Exec(c, "UPDATE period_lock_balance SET qty=$q WHERE lock_id=$l AND material_id=$m", tx, ("$q", Db.D(q)), ("$l", id), ("$m", mid));
        AuditLog.Write(c, "setting", "Khóa sổ", $"đến {until:dd/MM/yyyy}", null, null, reason.Trim(), id, tx);
        tx.Commit();
        return id;
    }

    /// <summary>Mở khóa sổ (lùi về ngày khóa trước đó hoặc mở hoàn toàn). Bắt buộc lý do; giao diện yêu cầu PIN quản lý.</summary>
    public void Unlock(string reason, DateTime? backTo = null)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessException("Mở khóa sổ phải ghi lý do.");
        var cur = LockedUntil() ?? throw new BusinessException("Sổ chưa khóa.");
        if (backTo is DateTime b && b.Date >= cur.Date) throw new BusinessException("Ngày khóa mới phải trước ngày đang khóa.");
        using var tx = c.BeginTransaction(deferred: false);
        if (backTo is DateTime bt)
            Db.Insert(c, "INSERT INTO period_lock(action,locked_until,reason,created_at) VALUES('LOCK',$u,$r,$t)", tx, ("$u", Db.Date(bt.Date)), ("$r", "Mở khóa lùi về: " + reason.Trim()), ("$t", Db.Date(DateTime.Now)));
        else
            Db.Insert(c, "INSERT INTO period_lock(action,locked_until,reason,created_at) VALUES('UNLOCK',NULL,$r,$t)", tx, ("$r", reason.Trim()), ("$t", Db.Date(DateTime.Now)));
        AuditLog.Write(c, "setting", "Mở khóa sổ", $"đang khóa đến {cur:dd/MM/yyyy}", null, backTo is DateTime x ? $"khóa đến {x:dd/MM/yyyy}" : "mở hoàn toàn", reason.Trim(), null, tx);
        tx.Commit();
    }

    public List<PeriodLockRow> History() =>
        Db.Query(c, "SELECT id,action,locked_until,reason,created_at FROM period_lock ORDER BY id DESC",
            r => new PeriodLockRow(r.GetInt64(0), r.GetString(1), r.IsDBNull(2) ? null : Db.Date(r.GetString(2)), r.IsDBNull(3) ? null : r.GetString(3), Db.Date(r.GetString(4))));

    /// <summary>Phiếu nháp có ngày chứng từ trong kỳ sẽ khóa (sẽ không xác nhận được) – cảnh báo trước khi khóa.</summary>
    public List<string> DraftsUpTo(DateTime until) =>
        Db.Query(c, "SELECT doc_no,COALESCE(doc_date,created_at) FROM stock_doc WHERE status='DRAFT'", r => (no: r.GetString(0), d: Db.Date(r.GetString(1))))
            .Where(x => x.d.Date <= until.Date).Select(x => $"{x.no} ({x.d:dd/MM/yyyy})").ToList();
}
