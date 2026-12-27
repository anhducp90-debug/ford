using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace QuanLyNPL.Data;

/// <summary>Trả lời điện thoại: nhận phiếu chờ, báo tình trạng phiếu đã gửi, gửi danh mục khi có thay đổi.</summary>
public sealed partial class PhoneService
{
    long _catAt = -1; DateTime _catTime; string _cat = "", _catHash = "";

    /// <summary>Tên đơn vị + người vận hành hiện trên điện thoại.</summary>
    public string OrgName { get; set; } = "";

    /// <summary>
    /// Xử lý một lượt đồng bộ. null = từ chối (máy chưa ghép / đã ngắt / sai khóa / gói tin bị sửa) – không nói lý do cho bên ngoài.
    /// </summary>
    public byte[]? Handle(string deviceUid, byte[] body)
    {
        var dev = Db.Query(c, "SELECT id,name,key,inst,created_at,last_seen FROM phone_device WHERE uid=$u AND revoked_at IS NULL",
            r => (id: r.GetInt64(0), name: r.GetString(1), key: r.GetString(2), inst: r.IsDBNull(3) ? null : r.GetString(3), at: Db.Date(r.GetString(4)), seen: r.IsDBNull(5) ? (DateTime?)null : Db.Date(r.GetString(5))), null, ("$u", deviceUid)).SingleOrDefault();
        if (dev == default) return null;
        var key = Convert.FromBase64String(dev.key);
        if (PhoneCrypto.Open(key, body, PhoneCrypto.ReqAad(deviceUid)) is not { } plain) return null;
        JsonObject req; string rid, inst; long phoneNow;
        try
        {
            req = JsonNode.Parse(plain) as JsonObject ?? new();
            rid = (string)req["rid"]!; inst = (string)req["inst"]!; phoneNow = (long)req["now"]!;
            if (rid.Length is < 8 or > 64 || inst.Length is < 8 or > 64) return null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentNullException or FormatException or NullReferenceException) { return null; }
        var res = new JsonObject { ["rid"] = rid };
        try
        {
            if (dev.inst is null)
            {
                if ((DateTime.Now - dev.at).TotalMinutes > PairMinutes) throw new BusinessException("Mã ghép đã quá hạn. Tạo mã mới trên máy tính rồi quét lại.");
                Db.Exec(c, "UPDATE phone_device SET inst=$i WHERE id=$d", null, ("$i", inst), ("$d", dev.id));
                AuditLog.Write(c, "phone", "Ghép điện thoại", dev.name, entityId: dev.id);
            }
            else if (dev.inst != inst) throw new BusinessException("Mã này đã ghép cho điện thoại khác. Tạo mã mới trên máy tính.");
            if (dev.seen is not DateTime seen || (DateTime.Now - seen).TotalMinutes >= 5) Db.Exec(c, "UPDATE phone_device SET last_seen=$t WHERE id=$d", null, ("$t", Db.Date(DateTime.Now)), ("$d", dev.id));

            var status = new JsonObject();
            // đồng hồ điện thoại lệch so với máy tính: quy giờ nhập về giờ máy tính (kiểm kê so giờ với phiếu nhập / xuất)
            var skew = DateTime.Now - DateTimeOffset.FromUnixTimeMilliseconds(phoneNow).LocalDateTime;
            foreach (var n in (req["docs"] as JsonArray ?? new()).Take(MaxDocs))
            {
                var uid = ""; try { uid = (string?)n?["uid"] ?? ""; } catch (InvalidOperationException) { }
                if (uid.Length is < 8 or > 64) continue;
                try { Receive(dev.id, uid, n!, skew); }
                catch (BusinessException ex) when (!MachineLock.ViewOnly) { status[uid] = new JsonObject { ["s"] = "ERR", ["why"] = ex.Message }; }
            }
            foreach (var n in (req["ask"] as JsonArray ?? new()).Take(500))
            {
                string uid; try { uid = (string?)n ?? ""; } catch (InvalidOperationException) { continue; }
                if (status.ContainsKey(uid)) continue;
                var s = Db.Query(c, "SELECT status,rev,doc_no,reason,edited FROM phone_doc WHERE uid=$u",
                    r => new JsonObject { ["s"] = r.GetString(0), ["rev"] = r.GetInt64(1), ["no"] = r.IsDBNull(2) ? null : r.GetString(2), ["why"] = r.IsDBNull(3) ? null : r.GetString(3), ["ed"] = r.GetInt32(4) }, null, ("$u", uid)).SingleOrDefault();
                status[uid] = s ?? new JsonObject { ["s"] = "NONE" };   // máy tính không có (vd. vừa phục hồi bản sao lưu cũ): điện thoại gửi lại
            }
            res["st"] = status;
            var (cat, hash) = Catalog();
            res["name"] = dev.name; res["hash"] = hash;
            if ((string?)req["hash"] != hash) res["cat"] = JsonNode.Parse(cat);
            res["ok"] = true;
        }
        catch (BusinessException ex) { res["ok"] = false; res["err"] = ex.Message; }
        res["now"] = DateTimeOffset.Now.ToUnixTimeMilliseconds();
        return PhoneCrypto.Seal(key, Encoding.UTF8.GetBytes(res.ToJsonString(Json)), PhoneCrypto.ResAad(deviceUid, rid));
    }

    /// <summary>Lưu một phiếu gửi về. Đã có: chỉ thay khi bản mới hơn, còn chờ và máy tính chưa sửa.</summary>
    void Receive(long device, string uid, JsonNode n, TimeSpan skew)
    {
        PhonePayload p; string kind; long rev; DateTime at;
        try
        {
            kind = (string)n["kind"]!; rev = (long)n["rev"]!;
            at = DateTimeOffset.FromUnixTimeMilliseconds((long)n["at"]!).LocalDateTime + skew;
            p = n["data"].Deserialize<PhonePayload>() ?? throw new BusinessException("Phiếu rỗng.");
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException or NullReferenceException or FormatException) { throw new BusinessException("Phiếu không đúng dạng."); }
        if (at > DateTime.Now) at = DateTime.Now;
        p.Lines ??= new();
        if (p.Lines.Count is 0 or > MaxLines) throw new BusinessException($"Phiếu phải có từ 1 đến {MaxLines} dòng.");
        foreach (var l in p.Lines)
        {
            if (l is null || string.IsNullOrWhiteSpace(l.M) || l.M.Length > 100 || l.Z?.Length > 100) throw new BusinessException("Phiếu có dòng thiếu mã.");
            l.Q = Num(l.Q, l.M); if (l.D is not null) l.D = Num(l.D, l.M); if (l.S is not null) l.S = Num(l.S, l.M);
            if (l.T is long t) l.T = Math.Clamp(t + (long)skew.TotalMilliseconds, 0, DateTimeOffset.Now.ToUnixTimeMilliseconds());
            if (kind == PhoneKinds.Fg && l.Z is null) throw new BusinessException("Phiếu có dòng thiếu size.");
        }
        if (p.Lines.GroupBy(l => (l.M, l.Z)).Any(g => g.Count() > 1)) throw new BusinessException("Một mã ghi hai dòng trên phiếu.");
        var need = kind switch { PhoneKinds.Npl or PhoneKinds.Count => p.Cust, PhoneKinds.Issue => p.Doc, PhoneKinds.Fg => p.Order, _ => throw new BusinessException("Loại phiếu không hỗ trợ – cập nhật phần mềm trên máy tính.") };
        if (need is null) throw new BusinessException("Phiếu thiếu khách hàng / đơn hàng.");
        using var tx = Db.Begin(c);
        var old = Db.Query(c, "SELECT rev,status,edited FROM phone_doc WHERE uid=$u", r => (rev: r.GetInt64(0), st: r.GetString(1), ed: r.GetInt32(2)), tx, ("$u", uid)).Select(x => ((long rev, string st, int ed)?)x).SingleOrDefault();
        var json = JsonSerializer.Serialize(p, Json);
        if (old is null)
            Db.Exec(c, "INSERT INTO phone_doc(uid,device_id,rev,kind,payload,entered_at,received_at) VALUES($u,$d,$r,$k,$p,$a,$t)", tx,
                ("$u", uid), ("$d", device), ("$r", rev), ("$k", kind), ("$p", json), ("$a", Db.Date(at)), ("$t", Db.Date(DateTime.Now)));
        else if (old.Value.st == "WAIT" && old.Value.ed == 0 && rev > old.Value.rev)
            Db.Exec(c, "UPDATE phone_doc SET rev=$r, payload=$p, entered_at=$a, received_at=$t WHERE uid=$u", tx,
                ("$r", rev), ("$p", json), ("$a", Db.Date(at)), ("$t", Db.Date(DateTime.Now)), ("$u", uid));
        tx.Commit();
    }

    static string Num(string? s, string what)
    {
        if (s is null || s.Length > 20 || !decimal.TryParse(s, System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var v)) throw new BusinessException($"{what}: số lượng không đúng.");
        return Db.D(v);
    }

    /// <summary>Danh mục cho điện thoại: chỉ những gì cần để nhập. Không gửi tồn kho, định mức, số liệu của đơn đã đóng. Giữ lại đến khi dữ liệu thay đổi.</summary>
    public (string Json, string Hash) Catalog()
    {
        var changes = Convert.ToInt64(Db.Scalar(c, "SELECT total_changes()"));
        if (changes == _catAt && (DateTime.UtcNow - _catTime).TotalMinutes < 5) return (_cat, _catHash);
        static JsonArray A(params object?[] xs) => new(xs.Select(x => (JsonNode?)(x switch { null => null, long l => JsonValue.Create(l), int i => JsonValue.Create(i), decimal d => JsonValue.Create(Db.D(d)), _ => JsonValue.Create(x.ToString()) })).ToArray());
        static JsonArray L(IEnumerable<JsonNode?> xs) => new(xs.ToArray());
        bool npl = Features.Has(Features.Npl), tp = Features.Has(Features.Tp);
        var names = Db.Query(c, "SELECT id,name FROM product", r => (r.GetInt64(0), r.GetString(1))).ToDictionary(x => x.Item1, x => x.Item2);
        var orders = _q.Orders(status: "OPEN");
        var o = new JsonObject
        {
            ["org"] = OrgName, ["npl"] = npl ? 1 : 0, ["tp"] = tp ? 1 : 0,
            ["cust"] = L(_q.Customers(true).Select(k => A(k.Id, k.Code, k.Name))),
            ["ord"] = L(orders.Select(x => A(x.Id, x.No, x.ProductCode, names.GetValueOrDefault(x.ProductId, ""), x.CustomerId, x.CustomerCode))),
            ["mat"] = npl ? L(_q.Materials(null, true).Where(m => m.CustomerId is not null).Select(m => A(m.Code, m.Name, m.Unit, m.CustomerId))) : new JsonArray(),
            ["iss"] = npl ? L(_q.Docs("OUT", status: "DRAFT").Where(d => d.Scope is not null && d.RefDocId is null && d.OrderId is not null).Select(d => (JsonNode)new JsonObject
            {
                ["id"] = d.Id, ["no"] = d.DocNo, ["order"] = d.OrderNo, ["place"] = d.IssuePlace,
                ["lines"] = L(_q.DocLines(d.Id).Select(l => A(l.Material, l.MaterialName, l.Unit, l.Suggested ?? 0, l.Entered ? l.Qty : null)))
            })) : new JsonArray(),
            ["fg"] = tp ? L(orders.Select(x => FgNode(x.Id)).Where(x => x is not null)) : new JsonArray(),
        };
        JsonNode? FgNode(long id)
        {
            List<(long id, string name)> from; Func<long, List<FgReceiptCell>> cells;
            if (fg.Standalone) { from = _q.Places(true, true).Select(p => (p.Id, p.Name)).Prepend((0L, "(không ghi nơi giao)")).ToList(); var all = fg.ReceiptCells(id, null); cells = _ => all; }
            else { from = fg.Sources(id).Select(s => (s.PlaceId, s.Place)).ToList(); cells = p => fg.ReceiptCells(id, p); }
            if (from.Count == 0) return null;   // chưa cấp NPL cho nơi nào: chưa có thành phẩm để nhập
            return new JsonObject
            {
                ["o"] = id, ["v"] = L(fg.Variants(id).Select(v => A(v.Code, v.Name))), ["s"] = L(fg.Sizes(id).Select(s => (JsonNode)JsonValue.Create(s.Size)!)),
                ["p"] = L(from.Select(p => (JsonNode)new JsonObject { ["id"] = p.id, ["n"] = p.name, ["c"] = L(cells(p.id).Where(x => x.Issued > 0).Select(x => A(x.Variant, x.Size, x.Remaining))) }))
            };
        }
        _cat = o.ToJsonString(Json); _catHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(_cat)))[..16];
        _catAt = changes; _catTime = DateTime.UtcNow;
        return (_cat, _catHash);
    }
}
