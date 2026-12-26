using Microsoft.Data.Sqlite;

namespace QuanLyNPL.Data;

/// <summary>Loại nơi: chỉ làm nơi xuất, chỉ làm nơi nhận, hoặc cả hai (ví dụ kho, tổ cắt).</summary>
public enum PlaceKind { Xuat, Nhan, CaHai }

/// <summary>
/// Khâu của nơi (mục 76, UX-03/04): thay cho ô "Loại" khó hiểu khi khai báo – người dùng chỉ chọn nơi này làm khâu nào.
/// Khâu quyết định loại BOM tích sẵn ở lần cấp đầu (May → BOM Sản xuất…); từ lần sau theo hồ sơ lần cấp trước.
/// Nhà cung cấp / bên giao chỉ là nơi xuất; mọi khâu khác vừa nhận vừa trả (nơi xuất và nơi nhận).
/// </summary>
public enum PlaceStage { Khac, Kho, Cat, May, DongGoi, GiaCong, NhaCungCap }

/// <summary>
/// Danh mục Nơi xuất / Nơi nhận dùng để hoàn thiện chứng từ nhập kho, xuất kho:
/// phiếu nhập: nơi xuất = nhà cung cấp/khách hàng giao, nơi nhận = kho; phiếu xuất: nơi xuất = kho, nơi nhận = tổ cắt/chuyền...
/// </summary>
public sealed class PlaceService(SqliteConnection c)
{
    public static string Code(PlaceKind k) => k switch { PlaceKind.Xuat => "XUAT", PlaceKind.Nhan => "NHAN", _ => "CA_HAI" };
    public static string Label(string code) => code switch { "XUAT" => "Nơi xuất", "NHAN" => "Nơi nhận", _ => "Nơi xuất và nơi nhận" };

    public long Add(string code, string name, PlaceKind kind, string? address = null, string? phone = null)
    {
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(name)) throw new BusinessException("Nhập mã và tên nơi xuất/nơi nhận.");
        address = Contacts.Clean(address); phone = Contacts.Phone(phone);
        var id = Db.Insert(c, "INSERT INTO place(code,name,address,phone,kind) VALUES($c,$n,$a,$ph,$k)", null, ("$c", code.Trim()), ("$n", name.Trim()), ("$a", address), ("$ph", phone), ("$k", Code(kind)));
        AuditLog.Write(c, "place", "Thêm", code.Trim(), null, $"{name.Trim()} · {Label(Code(kind))} {Contacts.Text(address, phone)}".Trim(), null, id);
        return id;
    }

    public void Update(long id, string name, PlaceKind kind, string? address, string? phone = null)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new BusinessException("Nhập tên.");
        address = Contacts.Clean(address); phone = Contacts.Phone(phone);
        var old = Db.Query(c, "SELECT code,name,kind,address,phone FROM place WHERE id=$i",
            r => (code: r.GetString(0), text: $"{r.GetString(1)} · {Label(r.GetString(2))} {Contacts.Text(r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4))}".Trim()), null, ("$i", id)).SingleOrDefault();
        if (Db.Exec(c, "UPDATE place SET name=$n,address=$a,phone=$ph,kind=$k WHERE id=$i", null, ("$n", name.Trim()), ("$a", address), ("$ph", phone), ("$k", Code(kind)), ("$i", id)) == 0)
            throw new BusinessException("Không tìm thấy nơi xuất/nơi nhận.");
        AuditLog.Write(c, "place", "Sửa", old.code, old.text, $"{name.Trim()} · {Label(Code(kind))} {Contacts.Text(address, phone)}".Trim(), entityId: id);
    }

    public void SetActive(long id, bool active)
    {
        Db.Exec(c, "UPDATE place SET active=$a WHERE id=$i", null, ("$a", active ? 1 : 0), ("$i", id));
        AuditLog.Write(c, "place", active ? "Dùng lại" : "Ngừng sử dụng", Db.Scalar(c, "SELECT code FROM place WHERE id=$i", null, ("$i", id)) as string, entityId: id);
    }

    public static readonly (PlaceStage Stage, string Label)[] Stages =
    {
        (PlaceStage.Cat, "Tổ cắt"), (PlaceStage.May, "May (chuyền / tổ may)"), (PlaceStage.DongGoi, "Hoàn thiện – đóng gói"), (PlaceStage.GiaCong, "Gia công (xưởng ngoài)"),
        (PlaceStage.Kho, "Kho"), (PlaceStage.NhaCungCap, "Nhà cung cấp / bên giao"), (PlaceStage.Khac, "Khác"),
    };
    public static string StageLabel(PlaceStage s) => Stages.First(x => x.Stage == s).Label;
    public static PlaceKind KindOf(PlaceStage s) => s == PlaceStage.NhaCungCap ? PlaceKind.Xuat : PlaceKind.CaHai;
    /// <summary>Loại BOM tích sẵn ở lần cấp đầu cho nơi thuộc khâu này (rỗng = không tích sẵn).</summary>
    public static string[] BomTypesOf(PlaceStage s) => s switch
    {
        PlaceStage.Cat => new[] { IssueScopes.ToCat }, PlaceStage.May or PlaceStage.GiaCong => new[] { IssueScopes.SanXuat },
        PlaceStage.DongGoi => new[] { IssueScopes.DongGoi }, _ => Array.Empty<string>()
    };

    /// <summary>Khâu đã khai của nơi (chưa khai: nơi chỉ xuất = nhà cung cấp, còn lại = Khác).</summary>
    public PlaceStage Stage(long placeId)
    {
        if (Db.Scalar(c, "SELECT value FROM app_setting WHERE key=$k", null, ("$k", $"place_stage:{placeId}")) is string v && Enum.TryParse<PlaceStage>(v, out var st)) return st;
        return Db.Scalar(c, "SELECT kind FROM place WHERE id=$i", null, ("$i", placeId)) as string == "XUAT" ? PlaceStage.NhaCungCap : PlaceStage.Khac;
    }

    public void SetStage(long placeId, PlaceStage stage) =>
        Db.Exec(c, "INSERT INTO app_setting(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=$v", null, ("$k", $"place_stage:{placeId}"), ("$v", stage.ToString()));

    /// <summary>Thêm nơi theo khâu (loại nơi tự suy ra từ khâu).</summary>
    public long AddStage(string code, string name, PlaceStage stage, string? address = null, string? phone = null)
    {
        var id = Add(code, name, KindOf(stage), address, phone);
        SetStage(id, stage);
        return id;
    }

    public void UpdateStage(long id, string name, PlaceStage stage, string? address, string? phone = null)
    {
        Update(id, name, KindOf(stage), address, phone);
        SetStage(id, stage);
    }

    /// <summary>
    /// Máy trống (chưa có nơi nào): tự tạo "KHO – Kho NPL" và đặt làm nơi nhận của phiếu nhập / nơi xuất của phiếu xuất – người dùng không phải tự
    /// khai kho rồi đặt 2 ô mặc định (UX-04). Đã có nơi (dữ liệu cũ) thì không tự tạo gì. Trả về true nếu vừa tạo.
    /// </summary>
    public bool EnsureWarehouse()
    {
        if (Convert.ToInt64(Db.Scalar(c, "SELECT COUNT(*) FROM place")) > 0) return false;
        var id = AddStage("KHO", "Kho NPL", PlaceStage.Kho);
        DefaultInTo = id; DefaultOutFrom = id;
        return true;
    }

    /// <summary>Nơi mặc định khi lập phiếu: nơi nhận của phiếu nhập (kho) và nơi xuất của phiếu xuất (kho).</summary>
    public long? DefaultInTo { get => GetId("place_in_to"); set => SetId("place_in_to", value); }
    public long? DefaultOutFrom { get => GetId("place_out_from"); set => SetId("place_out_from", value); }

    /// <summary>Ghi nơi xuất / nơi nhận cho phiếu NHÁP (phiếu đã xác nhận là chứng từ khóa, không sửa).</summary>
    public void SetDocPlaces(long docId, long? fromPlaceId, long? toPlaceId)
    {
        var d = Db.Query(c, "SELECT status,COALESCE(kind,'') FROM stock_doc WHERE id=$i", r => (st: r.GetString(0), kind: r.GetString(1)), null, ("$i", docId)).SingleOrDefault();
        if (d == default) throw new BusinessException("Phiếu không tồn tại.");
        if (d.st != "DRAFT") throw new BusinessException("Phiếu đã xác nhận, không sửa nơi xuất/nơi nhận.");
        if (fromPlaceId is long f) Require(f, fromSide: true);
        if (toPlaceId is long t) Require(t, fromSide: false);
        if (fromPlaceId is not null && fromPlaceId == toPlaceId) throw new BusinessException("Nơi xuất và nơi nhận phải khác nhau.");
        string Name(long? p) => p is long x ? (string)Db.Scalar(c, "SELECT name FROM place WHERE id=$i", null, ("$i", x))! : "—";
        var old = Db.Query(c, "SELECT doc_no,from_place_id,to_place_id FROM stock_doc WHERE id=$i", r => (no: r.GetString(0), f: r.IsDBNull(1) ? (long?)null : r.GetInt64(1), t: r.IsDBNull(2) ? (long?)null : r.GetInt64(2)), null, ("$i", docId)).Single();
        Db.Exec(c, "UPDATE stock_doc SET from_place_id=$f, to_place_id=$t WHERE id=$i", null, ("$f", fromPlaceId), ("$t", toPlaceId), ("$i", docId));
        if (old.f != fromPlaceId || old.t != toPlaceId)
            AuditLog.Write(c, "stock_doc", "Nơi xuất / nhận", old.no, $"{Name(old.f)} → {Name(old.t)}", $"{Name(fromPlaceId)} → {Name(toPlaceId)}", entityId: docId);
    }

    void Require(long id, bool fromSide)
    {
        var p = Db.Query(c, "SELECT kind,active,name FROM place WHERE id=$i", r => (kind: r.GetString(0), active: r.GetInt32(1) == 1, name: r.GetString(2)), null, ("$i", id)).SingleOrDefault();
        if (p == default) throw new BusinessException("Nơi xuất/nơi nhận không tồn tại.");
        if (!p.active) throw new BusinessException($"{p.name} đã ngừng sử dụng.");
        if (fromSide && p.kind == "NHAN") throw new BusinessException($"{p.name} chỉ là nơi nhận, không dùng làm nơi xuất.");
        if (!fromSide && p.kind == "XUAT") throw new BusinessException($"{p.name} chỉ là nơi xuất, không dùng làm nơi nhận.");
    }

    long? GetId(string key) => long.TryParse(Db.Scalar(c, "SELECT value FROM app_setting WHERE key=$k", null, ("$k", key)) as string, out var v) ? v : null;
    void SetId(string key, long? v)
    {
        if (GetId(key) != v)
            AuditLog.Write(c, "setting", "Đổi nơi mặc định", key == "place_in_to" ? "Nơi nhận của phiếu nhập" : "Nơi xuất của phiếu xuất", null,
                v is long x ? Db.Scalar(c, "SELECT name FROM place WHERE id=$i", null, ("$i", x)) as string : "(không)");
        if (v is null) Db.Exec(c, "DELETE FROM app_setting WHERE key=$k", null, ("$k", key));
        else Db.Exec(c, "INSERT INTO app_setting(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=$v", null, ("$k", key), ("$v", v.Value.ToString()));
    }
}

/// <summary>Thông tin đơn vị in trên đầu chứng từ.</summary>
public sealed class CompanyInfo(SqliteConnection c)
{
    public string Name { get => Get("company_name") ?? ""; set => Set("company_name", value); }
    public string Address { get => Get("company_address") ?? ""; set => Set("company_address", value); }
    public string Phone { get => Get("company_phone") ?? ""; set => Set("company_phone", value); }
    /// <summary>Người vận hành phần mềm: in tên dưới chữ ký "Người lập" trên phiếu và báo cáo.</summary>
    public string Operator { get => Get("company_operator") ?? ""; set => Set("company_operator", value); }
    /// <summary>Thư mục lưu tài liệu xuất (phiếu, báo cáo…): phần mềm tự tạo thư mục con theo khách hàng / mã hàng / đơn / loại tài liệu.</summary>
    public string ExportRoot { get => Get("export_root") ?? ""; set => Set("export_root", value); }
    /// <summary>Tỉ lệ hiển thị giao diện: "auto" (theo kích thước màn hình) hoặc phần trăm, vd. "110".</summary>
    public string UiScale { get => Get("ui_scale") ?? "auto"; set => Set("ui_scale", value); }
    /// <summary>
    /// Dung sai khi đóng đơn (% nhu cầu của dòng quyết toán; 0 = tắt, mặc định). Số dư nhỏ hơn ngưỡng được coi là hao hụt tự nhiên:
    /// không chặn đóng đơn, đơn đóng ghi nhật ký từng dòng dư được bỏ qua.
    /// </summary>
    public decimal CloseTolerancePct
    {
        get => decimal.TryParse(Get("close_tolerance_pct"), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0m;
        set
        {
            if (value < 0 || value > 5) throw new BusinessException("Dung sai đóng đơn từ 0 đến 5 (% nhu cầu).");
            Set("close_tolerance_pct", value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    }
    /// <summary>Thư mục sao lưu ra ngoài (USB / ổ mạng / OneDrive…) – khác ổ chứa dữ liệu.</summary>
    public string ExternalBackupDir { get => Get("backup_external_dir") ?? ""; set => Set("backup_external_dir", value); }
    /// <summary>Lần sao lưu ra ngoài gần nhất (null = chưa có).</summary>
    public DateTime? ExternalBackupAt
    {
        get => Get("backup_external_at") is { Length: > 0 } s ? Db.Date(s) : null;
        set => Db.Exec(c, "INSERT INTO app_setting(key,value) VALUES('backup_external_at',$v) ON CONFLICT(key) DO UPDATE SET value=$v", null, ("$v", value is DateTime d ? Db.Date(d) : ""));
    }
    string? Get(string k) => Db.Scalar(c, "SELECT value FROM app_setting WHERE key=$k", null, ("$k", k)) as string;
    void Set(string k, string v)
    {
        var old = Get(k) ?? "";
        if (old == (v ?? "")) return;
        Db.Exec(c, "INSERT INTO app_setting(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=$v", null, ("$k", k), ("$v", v ?? ""));
        AuditLog.Write(c, "setting", "Sửa", k switch
        {
            "company_name" => "Tên đơn vị", "company_address" => "Địa chỉ đơn vị", "company_phone" => "Điện thoại đơn vị", "company_operator" => "Người vận hành",
            "export_root" => "Thư mục lưu tài liệu", "close_tolerance_pct" => "Dung sai đóng đơn (%)", "backup_external_dir" => "Thư mục sao lưu ra ngoài",
            "ui_scale" => "Tỉ lệ hiển thị", _ => k
        }, old, v);
    }
}

/// <summary>Liên hệ (địa chỉ, điện thoại) của nơi xuất / nơi nhận / khách hàng – in trên chứng từ.</summary>
public static class Contacts
{
    public static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>Điện thoại: chữ số, khoảng trắng, + - . ( ) / ; nhiều số cách nhau bằng dấu phẩy hoặc "/".</summary>
    public static string? Phone(string? s)
    {
        s = Clean(s);
        if (s is null) return null;
        if (s.Any(ch => !(char.IsDigit(ch) || " +-.()/,;".Contains(ch))) || s.Count(char.IsDigit) < 6)
            throw new BusinessException($"Số điện thoại không hợp lệ: \"{s}\" (chỉ gồm chữ số, + - . ( ), ít nhất 6 số; nhiều số cách nhau bằng dấu phẩy).");
        return s;
    }

    public static string Text(string? address, string? phone) =>
        string.Join(" · ", new[] { Clean(address), Clean(phone) is string p ? "ĐT: " + p : null }.Where(x => x is not null));

    public static (string? address, string? phone) OfPlace(SqliteConnection c, long? placeId) => placeId is long id
        ? Db.Query(c, "SELECT address,phone FROM place WHERE id=$i", r => (r.IsDBNull(0) ? null : r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1)), null, ("$i", id)).FirstOrDefault()
        : (null, null);

    public static (string? address, string? phone) OfCustomer(SqliteConnection c, long? customerId) => customerId is long id
        ? Db.Query(c, "SELECT address,phone FROM customer WHERE id=$i", r => (r.IsDBNull(0) ? null : r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1)), null, ("$i", id)).FirstOrDefault()
        : (null, null);
}
