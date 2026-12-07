using System.Globalization;
using Microsoft.Data.Sqlite;

namespace QuanLyNPL.Data;

public static class Db
{
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<SqliteConnection, Tx> _ambient = new();

    /// <summary>Giao dịch đang mở trên kết nối (lệnh không truyền tx tự chạy trong giao dịch này).</summary>
    static SqliteTransaction? Ambient(SqliteConnection c) => _ambient.TryGetValue(c, out var t) ? t.Inner : null;

    /// <summary>
    /// Mở giao dịch. Nếu kết nối đã có giao dịch bao ngoài (vd. cài gói cấu hình) thì gộp vào đó:
    /// Commit của giao dịch trong không làm gì, chỉ giao dịch ngoài cùng ghi thật – lỗi ở bất kỳ đâu thì hủy toàn bộ.
    /// </summary>
    public static Tx Begin(SqliteConnection c, bool deferred = true)
    {
        if (_ambient.TryGetValue(c, out var outer)) return new Tx(c, outer.Inner, owned: false);
        var t = new Tx(c, c.BeginTransaction(deferred), owned: true);
        _ambient.Add(c, t);
        return t;
    }

    public sealed class Tx : IDisposable
    {
        readonly SqliteConnection _c; readonly bool _owned; bool _done;
        public SqliteTransaction Inner { get; }
        internal Tx(SqliteConnection c, SqliteTransaction inner, bool owned) { _c = c; Inner = inner; _owned = owned; }
        public static implicit operator SqliteTransaction(Tx t) => t.Inner;
        public void Commit() { if (_owned && !_done) { Inner.Commit(); _done = true; _ambient.Remove(_c); } }
        public void Rollback() { if (_owned && !_done) { Inner.Rollback(); _done = true; _ambient.Remove(_c); } }
        public void Dispose()
        {
            if (!_owned || _done) return;
            _done = true; _ambient.Remove(_c);
            Inner.Dispose();   // chưa Commit = hủy
        }
    }

    public static SqliteConnection Open(string path)
    {
        var cs = new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString();
        var c = new SqliteConnection(cs);
        c.Open();
        Exec(c, "PRAGMA foreign_keys=ON; PRAGMA busy_timeout=5000;");
        if (path != ":memory:") Exec(c, "PRAGMA journal_mode=WAL;");
        if (path != ":memory:") BackupBeforeUpgrade(c, path);
        Migrate(c);
        return c;
    }

    /// <summary>
    /// Trước khi nâng cấp cấu trúc dữ liệu của tệp ĐÃ CÓ dữ liệu: chép nguyên bản cũ sang backups/TruocNangCap_v{phiên bản cũ}_{ngày}.db
    /// (nâng cấp có thể tính lại sổ cân đối, không đảo ngược được). Không sao lưu được thì dừng, không nâng cấp. Giữ 5 bản gần nhất.
    /// </summary>
    static void BackupBeforeUpgrade(SqliteConnection c, string path)
    {
        var v = Convert.ToInt32(Scalar(c, "PRAGMA user_version;"));
        if (v < 1 || v >= Schema.Migrations.Length) return;   // tệp mới (chưa có dữ liệu) hoặc đã ở bản mới nhất
        try
        {
            var dir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, "backups");
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, $"TruocNangCap_v{v}_{DateTime.Now:yyyy-MM-dd_HHmmss}.db");
            using (var dest = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ToString()))
            {
                dest.Open(); c.BackupDatabase(dest);
            }
            foreach (var old in Directory.GetFiles(dir, "TruocNangCap_*.db")
                .OrderByDescending(File.GetLastWriteTimeUtc).ThenByDescending(f => f, StringComparer.Ordinal).Skip(5)) File.Delete(old);
        }
        catch (Exception ex)
        {
            c.Dispose();
            throw new BusinessException($"Không sao lưu được dữ liệu trước khi nâng cấp phần mềm nên chưa nâng cấp (dữ liệu giữ nguyên). Kiểm tra dung lượng ổ đĩa rồi mở lại. Chi tiết: {ex.Message}");
        }
    }

    public static void Migrate(SqliteConnection c)
    {
        var v = Convert.ToInt32(Scalar(c, "PRAGMA user_version;"));
        using var _ = MachineLock.Unlock();   // nâng cấp cấu trúc dữ liệu luôn được chạy (kể cả khi chỉ xem)
        for (var i = v; i < Schema.Migrations.Length; i++)
        {
            using var tx = Db.Begin(c);
            Exec(c, Schema.Migrations[i], tx);
            if (i == 10) RechainPlaceLedger(c, tx);
            Exec(c, $"PRAGMA user_version={i + 1};", tx);
            tx.Commit();
        }
    }

    /// <summary>Gộp sổ cân đối theo nơi nhận (migration 11): tính lại số dư đầu/cuối theo thứ tự ghi sổ của từng (đơn, nơi nhận, mã NPL).</summary>
    static void RechainPlaceLedger(SqliteConnection c, SqliteTransaction tx)
    {
        var rows = Query(c, "SELECT id,order_id,material_id,place_id,issued,demand,loss FROM carry_ledger WHERE scope='NOI_NHAN' ORDER BY id",
            r => (id: r.GetInt64(0), key: (r.GetInt64(1), r.GetInt64(2), r.GetInt64(3)), delta: D(r.GetString(4)) - D(r.GetString(5)) - D(r.GetString(6))), tx);
        var bal = new Dictionary<(long, long, long), decimal>();
        foreach (var r in rows)
        {
            var op = bal.GetValueOrDefault(r.key);
            bal[r.key] = op + r.delta;
            Exec(c, "UPDATE carry_ledger SET opening=$o, closing=$c WHERE id=$i", tx, ("$o", D(op)), ("$c", D(op + r.delta)), ("$i", r.id));
        }
    }

    public static int Exec(SqliteConnection c, string sql, SqliteTransaction? tx = null, params (string, object?)[] p)
    {
        MachineLock.Guard(sql);
        using var cmd = Cmd(c, sql, tx, p);
        try { return cmd.ExecuteNonQuery(); }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19 && ex.Message.Contains("UNIQUE"))
        {
            throw new BusinessException(Duplicate(ex.Message));
        }
    }

    /// <summary>Lỗi trùng khóa của SQLite → thông báo nghiệp vụ dễ hiểu (mã / số phiếu đã tồn tại).</summary>
    static string Duplicate(string msg)
    {
        var what = msg switch
        {
            _ when msg.Contains("customer.code") => "Mã khách hàng",
            _ when msg.Contains("material.code") => "Mã NPL",
            _ when msg.Contains("size_grid.code") => "Mã lưới size",
            _ when msg.Contains("size_grid_item") => "Size trong lưới",
            _ when msg.Contains("place.code") => "Mã nơi xuất / nơi nhận",
            _ when msg.Contains("order.order_no") => "Số đơn hàng",
            _ when msg.Contains("product.customer_id") || msg.Contains("product.code") => "Mã hàng (của khách hàng này)",
            _ when msg.Contains("variant.product_id") || msg.Contains("variant.code") => "Mã chủng loại (của mã hàng này)",
            _ when msg.Contains("bom.") => "BOM cùng loại cho chủng loại / mã hàng này",
            _ when msg.Contains("doc_no") => "Số phiếu",
            _ when msg.Contains("order_line") => "Size trong đơn",
            _ => "Dữ liệu"
        };
        return $"{what} đã tồn tại – dùng mã / số khác.";
    }

    public static object? Scalar(SqliteConnection c, string sql, SqliteTransaction? tx = null, params (string, object?)[] p)
    {
        using var cmd = Cmd(c, sql, tx, p);
        return cmd.ExecuteScalar();
    }

    public static long Insert(SqliteConnection c, string sql, SqliteTransaction? tx = null, params (string, object?)[] p)
    {
        Exec(c, sql, tx, p);
        return Convert.ToInt64(Scalar(c, "SELECT last_insert_rowid();", tx));
    }

    public static List<T> Query<T>(SqliteConnection c, string sql, Func<SqliteDataReader, T> map, SqliteTransaction? tx = null, params (string, object?)[] p)
    {
        using var cmd = Cmd(c, sql, tx, p);
        using var r = cmd.ExecuteReader();
        var list = new List<T>();
        while (r.Read()) list.Add(map(r));
        return list;
    }

    static SqliteCommand Cmd(SqliteConnection c, string sql, SqliteTransaction? tx, (string, object?)[] p)
    {
        var cmd = c.CreateCommand();
        cmd.Transaction = tx ?? Ambient(c);
        cmd.CommandText = sql;
        foreach (var (n, v) in p) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        return cmd;
    }

    // Số lượng lưu dạng TEXT (invariant) để không mất chính xác như REAL.
    public static string D(decimal d) => (d / 1.0000000000000000000000000000m).ToString(CultureInfo.InvariantCulture);   // bỏ số 0 thừa: 10.0 -> 10
    public static decimal D(string s) => decimal.Parse(s, CultureInfo.InvariantCulture);
    public static string Date(DateTime d) => d.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
    public static DateTime Date(string s) => DateTime.Parse(s, CultureInfo.InvariantCulture);
}

public class BusinessException(string message) : Exception(message);
