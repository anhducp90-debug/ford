using Microsoft.Data.Sqlite;

namespace QuanLyNPL.Data;

public sealed record SupplierRow(long Id, string Code, string Name, string? Contact, string? Phone, string? Email, string? Address, string? Groups, int? Rating, string? Note, bool Active);

/// <summary>Thuộc tính vận hành kho của một NPL (không thuộc gói cấu hình, sửa được ở cả bản Khách hàng).</summary>
public sealed record MaterialInfo(string? Group = null, string? Color = null, string? Spec = null, long? SupplierId = null,
    decimal? MinQty = null, decimal? MaxQty = null, string? Location = null);

/// <summary>Kết quả kiểm nhận một dòng phiếu nhập: số lượng theo chứng từ (hóa đơn / phiếu giao) và ghi chú lỗi / thiếu / thừa.</summary>

/// <summary>
/// Danh mục vận hành kho: nhà cung cấp, thuộc tính NPL (nhóm, màu, quy cách, NCC, tồn tối thiểu / tối đa, vị trí),
/// thông tin giao nhận + kiểm nhận của phiếu nhập. Đây là dữ liệu của kho (không phải định mức) nên bản Khách hàng sửa được.
/// </summary>
public sealed class WarehouseInfoService(SqliteConnection c)
{
    static string? T(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    // ---------------- Nhà cung cấp ----------------

    public List<SupplierRow> Suppliers(bool activeOnly = false) =>
        Db.Query(c, "SELECT id,code,name,contact,phone,email,address,groups,rating,note,active FROM supplier WHERE ($a=0 OR active=1) ORDER BY code",
            r => new SupplierRow(r.GetInt64(0), r.GetString(1), r.GetString(2), S(r, 3), S(r, 4), S(r, 5), S(r, 6), S(r, 7), r.IsDBNull(8) ? null : r.GetInt32(8), S(r, 9), r.GetInt32(10) == 1),
            null, ("$a", activeOnly ? 1 : 0));

    static string? S(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);

    static void Validate(string code, string name, int? rating)
    {
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(name)) throw new BusinessException("Nhập đủ mã và tên nhà cung cấp.");
        if (rating is < 1 or > 5) throw new BusinessException("Đánh giá chất lượng từ 1 đến 5 sao.");
    }

    public long AddSupplier(SupplierRow s)
    {
        Validate(s.Code, s.Name, s.Rating);
        if (Db.Scalar(c, "SELECT 1 FROM supplier WHERE code=$c", null, ("$c", s.Code.Trim())) is not null) throw new BusinessException($"Mã nhà cung cấp {s.Code.Trim()} đã có.");
        var id = Db.Insert(c, "INSERT INTO supplier(code,name,contact,phone,email,address,groups,rating,note) VALUES($c,$n,$ct,$p,$e,$a,$g,$r,$t)", null,
            ("$c", s.Code.Trim()), ("$n", s.Name.Trim()), ("$ct", T(s.Contact)), ("$p", T(s.Phone)), ("$e", T(s.Email)), ("$a", T(s.Address)), ("$g", T(s.Groups)), ("$r", s.Rating), ("$t", T(s.Note)));
        AuditLog.Write(c, "supplier", "Thêm", s.Code.Trim(), null, Describe(s), entityId: id);
        return id;
    }

    public void UpdateSupplier(long id, SupplierRow s)
    {
        Validate(s.Code, s.Name, s.Rating);
        var old = Suppliers().FirstOrDefault(x => x.Id == id) ?? throw new BusinessException("Nhà cung cấp không tồn tại.");
        Db.Exec(c, "UPDATE supplier SET name=$n,contact=$ct,phone=$p,email=$e,address=$a,groups=$g,rating=$r,note=$t WHERE id=$i", null,
            ("$n", s.Name.Trim()), ("$ct", T(s.Contact)), ("$p", T(s.Phone)), ("$e", T(s.Email)), ("$a", T(s.Address)), ("$g", T(s.Groups)), ("$r", s.Rating), ("$t", T(s.Note)), ("$i", id));
        AuditLog.Write(c, "supplier", "Sửa", old.Code, Describe(old), Describe(s), entityId: id);
    }

    public void SetSupplierActive(long id, bool active)
    {
        var code = Db.Scalar(c, "SELECT code FROM supplier WHERE id=$i", null, ("$i", id)) as string ?? throw new BusinessException("Nhà cung cấp không tồn tại.");
        Db.Exec(c, "UPDATE supplier SET active=$a WHERE id=$i", null, ("$a", active ? 1 : 0), ("$i", id));
        AuditLog.Write(c, "supplier", active ? "Dùng lại" : "Ngừng sử dụng", code, entityId: id);
    }

    /// <summary>Xóa nhà cung cấp chưa dùng ở phiếu nhập / NPL; đã dùng thì chỉ chuyển ngừng sử dụng.</summary>
    public void DeleteSupplier(long id)
    {
        var code = Db.Scalar(c, "SELECT code FROM supplier WHERE id=$i", null, ("$i", id)) as string ?? throw new BusinessException("Nhà cung cấp không tồn tại.");
        if (Db.Scalar(c, "SELECT 1 FROM stock_doc WHERE supplier_id=$i UNION ALL SELECT 1 FROM material WHERE supplier_id=$i LIMIT 1", null, ("$i", id)) is not null)
            throw new BusinessException($"Nhà cung cấp {code} đã dùng ở phiếu nhập / NPL: không xóa, chỉ chuyển ngừng sử dụng.");
        Db.Exec(c, "DELETE FROM supplier WHERE id=$i", null, ("$i", id));
        AuditLog.Write(c, "supplier", "Xóa", code, entityId: id);
    }

    static string Describe(SupplierRow s) => string.Join(" · ", new[] { s.Name, s.Contact, s.Phone, s.Email, s.Address, s.Groups, s.Rating is int r ? r + "★" : null, s.Note }.Where(x => !string.IsNullOrWhiteSpace(x)));

    // ---------------- Thuộc tính NPL ----------------

    public void SetMaterialInfo(string code, MaterialInfo info)
    {
        var id = Db.Scalar(c, "SELECT id FROM material WHERE code=$c", null, ("$c", code)) is long v ? v : throw new BusinessException($"Mã NPL không tồn tại: {code}");
        if (info.MinQty is < 0 || info.MaxQty is < 0) throw new BusinessException("Tồn tối thiểu / tối đa không âm.");
        if (info.MinQty is decimal mn && info.MaxQty is decimal mx && mx < mn) throw new BusinessException("Tồn tối đa phải lớn hơn hoặc bằng tồn tối thiểu.");
        if (info.SupplierId is long sid && Db.Scalar(c, "SELECT 1 FROM supplier WHERE id=$i", null, ("$i", sid)) is null) throw new BusinessException("Nhà cung cấp không tồn tại.");
        var old = Info(code);
        Db.Exec(c, "UPDATE material SET grp=$g,color=$co,spec=$s,supplier_id=$sp,min_qty=$mn,max_qty=$mx,location=$l WHERE id=$i", null,
            ("$g", T(info.Group)), ("$co", T(info.Color)), ("$s", T(info.Spec)), ("$sp", info.SupplierId),
            ("$mn", info.MinQty is decimal a ? Db.D(a) : null), ("$mx", info.MaxQty is decimal b ? Db.D(b) : null), ("$l", T(info.Location)), ("$i", id));
        AuditLog.Write(c, "material", "Thông tin kho", code, Describe(old), Describe(info), entityId: id);
    }

    public MaterialInfo Info(string code) =>
        Db.Query(c, "SELECT grp,color,spec,supplier_id,min_qty,max_qty,location FROM material WHERE code=$c",
            r => new MaterialInfo(S(r, 0), S(r, 1), S(r, 2), r.IsDBNull(3) ? null : r.GetInt64(3), r.IsDBNull(4) ? null : Db.D(r.GetString(4)), r.IsDBNull(5) ? null : Db.D(r.GetString(5)), S(r, 6)),
            null, ("$c", code)).SingleOrDefault() ?? throw new BusinessException($"Mã NPL không tồn tại: {code}");

    string Describe(MaterialInfo i) => string.Join(" · ", new[]
    {
        i.Group is null ? null : "Nhóm " + i.Group, i.Color is null ? null : "Màu " + i.Color, i.Spec is null ? null : "Quy cách " + i.Spec,
        i.SupplierId is long s ? "NCC " + Db.Scalar(c, "SELECT code FROM supplier WHERE id=$i", null, ("$i", s)) : null,
        i.MinQty is decimal mn ? "Min " + AuditLog.N(mn) : null, i.MaxQty is decimal mx ? "Max " + AuditLog.N(mx) : null, i.Location is null ? null : "Vị trí " + i.Location
    }.Where(x => x is not null));

    /// <summary>Danh sách nhóm NPL đã dùng (gợi ý khi khai báo, lọc báo cáo).</summary>
    public List<string> Groups() => Db.Query(c, "SELECT DISTINCT grp FROM material WHERE grp IS NOT NULL ORDER BY grp", r => r.GetString(0));

    // ---------------- Phiếu nhập: giao nhận (chỉ đọc dữ liệu cũ) ----------------

    public (long? supplierId, string? deliverer, string? receiver) ReceiptParties(long docId) =>
        Db.Query(c, "SELECT supplier_id,deliverer,receiver FROM stock_doc WHERE id=$i", r => (r.IsDBNull(0) ? (long?)null : r.GetInt64(0), S(r, 1), S(r, 2)), null, ("$i", docId)).Single();
}
