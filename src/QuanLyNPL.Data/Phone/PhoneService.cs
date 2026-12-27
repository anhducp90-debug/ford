using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace QuanLyNPL.Data;

/// <summary>
/// Mục 83 – phiếu nhập trên điện thoại. Điện thoại chỉ nhập số và gửi phiếu CHỜ; máy tính giữ số liệu chính, bấm Xác nhận mới thành phiếu kho
/// (dùng đúng các dịch vụ nhập, cấp, thành phẩm, kiểm kê đang có, trong một giao dịch).
/// Mỗi phiếu có mã riêng (uid): gửi lại bao nhiêu lần cũng chỉ một phiếu.
/// </summary>
public sealed partial class PhoneService(SqliteConnection c, StockService stock, IssueService issue, StockCountService count, FinishedGoodsService fg, PlaceService places)
{
    public const int PairMinutes = 10, MaxLines = 1000, MaxDocs = 100;
    public const string ReceiptReason = "Khách hàng giao NPL";
    static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    readonly Queries _q = new(c);

    // ---------------- Ghép máy ----------------

    /// <summary>Mã riêng của máy tính này để điện thoại tìm lại trong mạng khi địa chỉ đổi (không phải bí mật).</summary>
    public string PcId
    {
        get
        {
            if (Db.Scalar(c, "SELECT value FROM app_setting WHERE key='phone_pc_id'") is string s) return s;
            s = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
            Db.Exec(c, "INSERT INTO app_setting(key,value) VALUES('phone_pc_id',$v)", null, ("$v", s));
            return s;
        }
    }

    public PhonePairing Pair(string name)
    {
        name = (name ?? "").Trim();
        if (name.Length is 0 or > 60) throw new BusinessException("Đặt tên cho điện thoại (tối đa 60 ký tự), vd. \"Điện thoại Kho 1\".");
        if (Devices().Any(d => d.RevokedAt is null && d.Paired && string.Equals(d.Name, name, StringComparison.CurrentCultureIgnoreCase)))
            throw new BusinessException($"Đã có điện thoại tên \"{name}\" đang dùng – đặt tên khác để biết phiếu do máy nào gửi.");
        var uid = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant(); var key = RandomNumberGenerator.GetBytes(32);
        using var tx = Db.Begin(c);
        Db.Exec(c, "DELETE FROM phone_device WHERE inst IS NULL", tx);   // mã chưa ai quét: bỏ, mỗi lúc chỉ một mã còn hiệu lực
        var id = Db.Insert(c, "INSERT INTO phone_device(uid,name,key,created_at) VALUES($u,$n,$k,$t)", tx, ("$u", uid), ("$n", name), ("$k", Convert.ToBase64String(key)), ("$t", Db.Date(DateTime.Now)));
        AuditLog.Write(c, "phone", "Tạo mã ghép điện thoại", name, entityId: id, tx: tx);
        tx.Commit();
        return new(id, uid, key);
    }

    public List<PhoneDevice> Devices() => Db.Query(c, "SELECT id,uid,name,created_at,last_seen,revoked_at,inst FROM phone_device ORDER BY id DESC",
        r => new PhoneDevice(r.GetInt64(0), r.GetString(1), r.GetString(2), Db.Date(r.GetString(3)), r.IsDBNull(4) ? null : Db.Date(r.GetString(4)), r.IsDBNull(5) ? null : Db.Date(r.GetString(5)), !r.IsDBNull(6)));

    public bool HasDevices => Convert.ToInt64(Db.Scalar(c, "SELECT COUNT(*) FROM phone_device WHERE revoked_at IS NULL AND inst IS NOT NULL")) > 0;

    /// <summary>Ngắt điện thoại (mất máy, nghỉ việc): không gửi, không lấy số liệu được nữa. Phiếu đã gửi giữ nguyên.</summary>
    public void Revoke(long id)
    {
        using var tx = Db.Begin(c);
        var name = Db.Scalar(c, "SELECT name FROM phone_device WHERE id=$i AND revoked_at IS NULL", tx, ("$i", id)) as string ?? throw new BusinessException("Điện thoại đã ngắt.");
        Db.Exec(c, "UPDATE phone_device SET revoked_at=$t, key='' WHERE id=$i", tx, ("$t", Db.Date(DateTime.Now)), ("$i", id));
        AuditLog.Write(c, "phone", "Ngắt điện thoại", name, entityId: id, tx: tx);
        tx.Commit();
    }

    // ---------------- Hộp chờ ----------------

    static PhonePayload Parse(string json) => JsonSerializer.Deserialize<PhonePayload>(json) ?? new();
    internal static decimal D(string? s) => decimal.Parse(s ?? "0", NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);

    public int Waiting => Convert.ToInt32(Db.Scalar(c, "SELECT COUNT(*) FROM phone_doc WHERE status='WAIT'"));

    /// <summary>Phiếu chờ xác nhận (cũ trước), hoặc phiếu đã xử lý gần đây (mới trước).</summary>
    public List<PhoneDocRow> Docs(bool waiting, int limit = 100) =>
        Db.Query(c, $@"SELECT p.id,p.uid,p.kind,d.name,p.entered_at,p.received_at,p.status,p.edited,p.doc_no,p.reason,p.payload FROM phone_doc p JOIN phone_device d ON d.id=p.device_id
                       WHERE (p.status='WAIT')=$w ORDER BY {(waiting ? "p.entered_at,p.id" : "p.done_at DESC,p.id DESC")} LIMIT $n",
            r => (id: r.GetInt64(0), uid: r.GetString(1), kind: r.GetString(2), dev: r.GetString(3), ent: Db.Date(r.GetString(4)), rec: Db.Date(r.GetString(5)), st: r.GetString(6), ed: r.GetInt32(7) == 1,
                no: r.IsDBNull(8) ? null : r.GetString(8), why: r.IsDBNull(9) ? null : r.GetString(9), pl: Parse(r.GetString(10))), null, ("$w", waiting ? 1 : 0), ("$n", limit))
        .Select(x => new PhoneDocRow(x.id, x.uid, x.kind, x.dev, x.ent, x.rec, x.st, x.ed, x.no, x.why, x.pl, Target(x.kind, x.pl), Summary(x.kind, x.pl))).ToList();

    public PhoneDocRow? Doc(long id) => Db.Scalar(c, "SELECT status FROM phone_doc WHERE id=$i", null, ("$i", id)) is string st ? Docs(st == "WAIT", int.MaxValue).FirstOrDefault(d => d.Id == id) : null;

    string One(string sql, long? id) => id is long i ? Db.Scalar(c, sql, null, ("$i", i)) as string ?? "(không còn)" : "";
    string OrderNo(long? id) => One("SELECT order_no FROM \"order\" WHERE id=$i", id);

    string Target(string kind, PhonePayload p) => kind switch
    {
        PhoneKinds.Issue => One("SELECT d.doc_no||' · '||COALESCE(o.order_no,'') FROM stock_doc d LEFT JOIN \"order\" o ON o.id=d.order_id WHERE d.id=$i", p.Doc),
        PhoneKinds.Fg => OrderNo(p.Order),
        _ => One("SELECT code||' – '||name FROM customer WHERE id=$i", p.Cust) + (p.Order is null ? "" : " · " + OrderNo(p.Order))
    };

    string Summary(string kind, PhonePayload p)
    {
        switch (kind)
        {
            case PhoneKinds.Fg:
                return $"{AuditLog.N(p.Lines.Sum(l => D(l.Q)))} chiếc" + (p.Place is null ? "" : " từ " + One("SELECT name FROM place WHERE id=$i", p.Place));
            case PhoneKinds.Issue:
                var off = p.Lines.Count(l => l.S is not null && D(l.S) != D(l.Q));
                return $"{One("SELECT pl.name FROM stock_doc d JOIN place pl ON pl.id=d.issue_place_id WHERE d.id=$i", p.Doc)} · {p.Lines.Count} mã NPL" + (off > 0 ? $", {off} mã khác số phải cấp" : "");
            case PhoneKinds.Npl:
                var diff = p.Lines.Count(l => l.D is not null && D(l.D) != D(l.Q));
                return $"{p.Lines.Count} mã NPL" + (diff > 0 ? $", {diff} mã lệch chứng từ" : "");
            default: return $"{p.Lines.Count} mã NPL";
        }
    }

    /// <summary>
    /// Phiếu phát sinh SAU lúc đếm (kiểm kê): số tồn sổ đã đổi vì các phiếu này nên phải cộng / trừ vào số đếm, nếu không sẽ xóa mất chúng.
    /// Lúc phát sinh = lúc nhập trên điện thoại (phiếu từ điện thoại) hoặc lúc xác nhận trên máy tính. Chỉ xét giao dịch nằm trong tồn sổ dùng để chốt.
    /// Đếm cả kho kéo dài hàng giờ nên xét theo lúc đếm của từng dòng.
    /// </summary>
    Dictionary<string, decimal> MovedAfter(PhoneDocRow d, DateTime? date)
    {
        var at = d.Payload.Lines.ToDictionary(l => l.M, l => Db.Date(l.T is long t ? DateTimeOffset.FromUnixTimeMilliseconds(t).LocalDateTime : d.EnteredAt), StringComparer.Ordinal);
        if (at.Count == 0) return new();
        return Db.Query(c, @"SELECT m.code,t.qty_signed,COALESCE(p.entered_at,d.confirmed_at,t.created_at) FROM stock_txn t JOIN material m ON m.id=t.material_id JOIN stock_doc d ON d.id=t.doc_id
                             LEFT JOIN phone_doc p ON p.stock_doc_id=d.id
                             WHERE COALESCE(p.entered_at,d.confirmed_at,t.created_at) > $a AND ($e IS NULL OR t.created_at < $e)
                               AND d.type NOT IN ('ADJUST_UP','ADJUST_DOWN') AND d.cancelled_by IS NULL AND d.reversal_of IS NULL",   // điều chỉnh, phiếu hủy và phiếu đảo: không có hàng ra vào thật
                r => (m: r.GetString(0), q: Db.D(r.GetString(1)), t: r.GetString(2)), null, ("$a", at.Values.Min(StringComparer.Ordinal)), ("$e", date is DateTime x ? Db.Date(x.Date.AddDays(1)) : null))
            .Where(x => at.TryGetValue(x.m, out var t) && string.CompareOrdinal(x.t, t) > 0).GroupBy(x => x.m).ToDictionary(g => g.Key, g => g.Sum(x => x.q));
    }

    /// <summary>Ngày chứng từ của phiếu: ngày nhập trên điện thoại; hôm nay thì để trống.</summary>
    public static DateTime? DefaultDate(PhoneDocRow d) => d.EnteredAt.Date < DateTime.Today ? d.EnteredAt.Date : null;

    public List<PhoneLineView> Lines(PhoneDocRow d, DateTime? date = null)
    {
        var p = d.Payload; var i = 0;
        if (d.Kind == PhoneKinds.Fg)
        {
            var left = p.Order is long o && d.Status == "WAIT" ? Safe(() => fg.ReceiptCells(o, p.Place).ToDictionary(x => (x.Variant, x.Size), x => x.Remaining)) ?? new() : new();
            var names = p.Order is long o2 ? Safe(() => fg.Variants(o2).ToDictionary(v => v.Code, v => v.Name)) ?? new() : new();
            return p.Lines.Select(l => { var q = D(l.Q); var rem = left.GetValueOrDefault((l.M, l.Z ?? "")); return new PhoneLineView(i++, l.M, names.GetValueOrDefault(l.M, ""), "chiếc", l.Z ?? "", q, rem, 0, d.Status == "WAIT" && q > rem); }).ToList();
        }
        var mats = Db.Query(c, "SELECT code,name,unit FROM material", r => (c: r.GetString(0), n: r.GetString(1), u: r.GetString(2))).ToDictionary(x => x.c, x => (x.n, x.u), StringComparer.Ordinal);
        (string n, string u) M(string code) => mats.TryGetValue(code, out var v) ? v : ("(không còn trong danh mục)", "");
        if (d.Kind == PhoneKinds.Issue)
        {
            var sug = p.Doc is long doc ? _q.DocLines(doc).ToDictionary(l => l.Material, l => l.Suggested ?? 0) : new();
            return p.Lines.Select(l => new PhoneLineView(i++, l.M, M(l.M).n, M(l.M).u, "", D(l.Q), sug.TryGetValue(l.M, out var s) ? s : null, 0, sug.TryGetValue(l.M, out var s2) && s2 != D(l.Q))).ToList();
        }
        if (d.Kind == PhoneKinds.Npl)
            return p.Lines.Select(l => new PhoneLineView(i++, l.M, M(l.M).n, M(l.M).u, "", D(l.Q), l.D is null ? null : D(l.D), 0, l.D is not null && D(l.D) != D(l.Q))).ToList();
        var moved = d.Status == "WAIT" ? MovedAfter(d, date) : new();
        return p.Lines.Select(l =>
        {
            decimal? book = d.Status == "WAIT" && mats.ContainsKey(l.M) ? Book(l.M, date) : null;
            var mv = moved.GetValueOrDefault(l.M);
            return new PhoneLineView(i++, l.M, M(l.M).n, M(l.M).u, "", D(l.Q), book, mv, mv != 0);
        }).ToList();
    }

    decimal Book(string code, DateTime? date) => date is DateTime d ? stock.OnHandBefore(code, d.Date.AddDays(1)) : stock.OnHand(code);
    static T? Safe<T>(Func<T> f) where T : class { try { return f(); } catch (BusinessException) { return null; } }

    /// <summary>Sửa số trên máy tính trước khi xác nhận (gõ nhầm, đếm lại). Từ lúc này bản sửa trên điện thoại không ghi đè được.</summary>
    /// <param name="recounted">Kiểm kê: số vừa sửa là số ĐẾM LẠI lúc này → không cộng trừ phiếu ghi trước lúc này nữa. false = chỉ sửa số gõ nhầm.</param>
    public void SaveLines(long id, IReadOnlyDictionary<int, decimal> qty, bool recounted = false)
    {
        using var tx = Db.Begin(c);
        var d = Waiting1(id); var before = new List<string>(); var after = new List<string>();
        foreach (var (i, q) in qty)
        {
            if (i < 0 || i >= d.Payload.Lines.Count) throw new BusinessException("Dòng không có trong phiếu.");
            var l = d.Payload.Lines[i]; var old = D(l.Q); if (old == q) continue;
            if (q < 0) throw new BusinessException($"{l.M}: số lượng không được âm.");
            var name = l.M + (l.Z is null ? "" : " " + l.Z);
            before.Add($"{name}: {AuditLog.N(old)}"); after.Add($"{name}: {AuditLog.N(q)}{(recounted && d.Kind == PhoneKinds.Count ? " (đếm lại)" : "")}");
            l.Q = Db.D(q);
            if (recounted && d.Kind == PhoneKinds.Count) l.T = DateTimeOffset.Now.ToUnixTimeMilliseconds();
        }
        if (after.Count == 0) return;
        Db.Exec(c, "UPDATE phone_doc SET payload=$p, edited=1 WHERE id=$i", tx, ("$p", JsonSerializer.Serialize(d.Payload, Json)), ("$i", id));
        AuditLog.Write(c, "phone", "Sửa số phiếu điện thoại", $"{PhoneKinds.Label(d.Kind)} · {d.Target}", string.Join("; ", before), string.Join("; ", after), entityId: id, tx: tx);
        tx.Commit();
    }

    PhoneDocRow Waiting1(long id)
    {
        var d = Doc(id) ?? throw new BusinessException("Không tìm thấy phiếu.");
        return d.Status == "WAIT" ? d : throw new BusinessException($"Phiếu này đã xử lý ({d.StatusText.ToLowerInvariant()}{(d.DocNo is null ? "" : " – " + d.DocNo)}).");
    }

    public void Reject(long id, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessException("Ghi lý do không nhận phiếu – điện thoại sẽ hiện lý do này.");
        using var tx = Db.Begin(c);
        var d = Waiting1(id);
        Db.Exec(c, "UPDATE phone_doc SET status='REJ', reason=$r, done_at=$t WHERE id=$i", tx, ("$r", reason.Trim()), ("$t", Db.Date(DateTime.Now)), ("$i", id));
        AuditLog.Write(c, "phone", "Không nhận phiếu điện thoại", $"{PhoneKinds.Label(d.Kind)} · {d.Target}", d.Summary, null, reason.Trim(), id, tx);
        tx.Commit();
    }

    /// <summary>Chạy thử đúng bước xác nhận rồi hủy: biết trước phiếu có xác nhận được không, không ghi gì.</summary>
    public PhoneCheck Check(PhoneDocRow d, DateTime? date = null)
    {
        try
        {
            using var tx = Db.Begin(c, deferred: false);   // không Commit = hủy hết
            Apply(d, date, null);
        }
        catch (FgOverOrderException ex) { return new("over", ex.Message); }
        catch (BusinessException ex) { return new("bad", ex.Message); }
        var look = Lines(d, date).Where(l => l.NeedLook).Select(l => l.Code + (l.Size.Length > 0 ? " " + l.Size : "")).ToList();
        if (d.Kind == PhoneKinds.Count && look.Count > 0)
            return new("warn", $"Có phiếu nhập / xuất ghi sau lúc đếm: {string.Join(", ", look)}. Phần mềm tự cộng trừ các phiếu này vào số đếm; nếu hàng đã ra / vào kho TRƯỚC khi đếm thì đếm lại.");
        if (d.Kind == PhoneKinds.Issue && d.Payload.Doc is long doc)
        {
            var now = _q.DocLines(doc).ToDictionary(l => l.Material, l => l.Suggested ?? 0);
            var changed = d.Payload.Lines.Where(l => l.S is not null && now.TryGetValue(l.M, out var s) && s != D(l.S)).Select(l => l.M).ToList();
            if (changed.Count > 0) return new("warn", $"Phiếu nháp trên máy tính đã sửa sau khi soạn: {string.Join(", ", changed)} đổi số phải cấp.");
        }
        return new("ok", "Hợp lệ");
    }

    /// <summary>Xác nhận: lập phiếu kho và ghi sổ trong một giao dịch. Trả về số phiếu + id chứng từ.</summary>
    public (string DocNo, long DocId) Confirm(long id, DateTime? date = null, string? overReason = null)
    {
        using var tx = Db.Begin(c, deferred: false);
        var d = Waiting1(id);
        var (no, doc) = Apply(d, date, overReason);
        Db.Exec(c, "UPDATE phone_doc SET status='DONE', done_at=$t, doc_no=$n, stock_doc_id=$d WHERE id=$i", tx,
            ("$t", Db.Date(DateTime.Now)), ("$n", no), ("$d", d.Kind is PhoneKinds.Npl or PhoneKinds.Issue ? doc : null), ("$i", id));
        AuditLog.Write(c, "phone", "Xác nhận phiếu điện thoại", no, null, $"{PhoneKinds.Label(d.Kind)} · {d.Target} · {d.Summary} · {d.Device}, nhập lúc {d.EnteredAt:HH:mm dd/MM/yyyy}", overReason, id, tx);
        tx.Commit();
        return (no, doc);
    }

    (string no, long id) Apply(PhoneDocRow d, DateTime? date, string? overReason)
    {
        var p = d.Payload;
        switch (d.Kind)
        {
            case PhoneKinds.Npl:
            {
                Own(p);
                var no = _q.NextNo("NK");
                var id = stock.CreateDraft("IN", no, p.Lines.Select(l => (l.M, D(l.Q))).ToList(), null, ReceiptReason, p.Cust);
                places.SetDocPlaces(id, null, places.DefaultInTo);
                stock.SetNote(id, ReceiptReason); stock.SetDocDate(id, date); stock.SetReceiptOrder(id, p.Order);
                stock.SetDocQuantities(id, p.Lines.Select(l => (l.M, D(l.D ?? l.Q), (string?)null)).ToList());
                stock.Confirm(id);
                return (no, id);
            }
            case PhoneKinds.Issue:
            {
                var doc = _q.Docs("OUT").FirstOrDefault(x => x.Id == p.Doc) ?? throw new BusinessException("Phiếu cấp nháp không còn trên máy tính (đã hủy).");
                if (doc.Status != "DRAFT") throw new BusinessException($"Phiếu {doc.DocNo} đã xác nhận trên máy tính.");
                foreach (var l in p.Lines) issue.SetActual(doc.Id, l.M, D(l.Q));
                var had = p.Lines.Select(l => l.M).ToHashSet();
                var miss = _q.DocLines(doc.Id).Where(l => !had.Contains(l.Material)).Select(l => l.Material).ToList();
                if (miss.Count > 0) throw new BusinessException($"Phiếu nháp {doc.DocNo} đã sửa sau khi soạn, thêm: {string.Join(", ", miss)}. Nhập thực cấp ở màn Cấp phát cho tổ.");
                if (date is not null && doc.DocDate is null) stock.SetDocDate(doc.Id, date);
                stock.Confirm(doc.Id);
                return (doc.DocNo, doc.Id);
            }
            case PhoneKinds.Fg:
            {
                var no = _q.NextNo("NTP");
                return (no, fg.Receive(p.Order ?? 0, p.Place, p.Lines.Select(l => new FgLineInput(l.M, l.Z ?? "", D(l.Q))).ToList(), no, null, overReason));
            }
            default:
            {
                Own(p);
                var moved = MovedAfter(d, date);
                var neg = p.Lines.Where(l => D(l.Q) + moved.GetValueOrDefault(l.M) < 0).Select(l => l.M).ToList();
                if (neg.Count > 0) throw new BusinessException($"{string.Join(", ", neg)}: số đếm trừ các phiếu xuất sau lúc đếm bị âm – đếm lại.");
                var why = $"Đếm trên {d.Device} lúc {d.EnteredAt:HH:mm dd/MM/yyyy}" + (moved.Any(m => m.Value != 0)
                    ? "; cộng trừ phiếu ghi sau lúc đếm: " + string.Join(", ", p.Lines.Where(l => moved.GetValueOrDefault(l.M) != 0).Select(l => $"{l.M} {AuditLog.N(D(l.Q))} {AuditLog.Signed(moved[l.M])}")) : "");
                var no = _q.NextNo("KK");
                var id = count.Create(no, p.Lines.Select(l => (l.M, D(l.Q) + moved.GetValueOrDefault(l.M))).ToList(), why, p.Cust);
                count.SetDate(id, date);
                count.Confirm(id);
                return (no, id);
            }
        }
    }

    /// <summary>NPL phải còn trong danh mục và đúng khách hàng của phiếu.</summary>
    void Own(PhonePayload p)
    {
        if (p.Lines.Count == 0) throw new BusinessException("Phiếu không có dòng nào.");
        var mine = _q.Materials(p.Cust ?? 0, activeOnly: true).Select(m => m.Code).ToHashSet(StringComparer.Ordinal);
        var bad = p.Lines.Where(l => !mine.Contains(l.M)).Select(l => l.M).ToList();
        if (bad.Count > 0) throw new BusinessException($"NPL không thuộc khách hàng này hoặc đã ngừng dùng: {string.Join(", ", bad)}.");
    }
}
