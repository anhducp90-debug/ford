using Microsoft.Data.Sqlite;

namespace QuanLyNPL.Data;

public sealed class CatalogRepository(SqliteConnection c)
{
    public long AddCustomer(string code, string name, string? address = null, string? phone = null)
    {
        MasterData.Require("thêm khách hàng");
        address = Contacts.Clean(address); phone = Contacts.Phone(phone);
        using var tx = Db.Begin(c);   // ghi dữ liệu + nhật ký trong cùng giao dịch
        var id = Db.Insert(c, "INSERT INTO customer(code,name,address,phone) VALUES($c,$n,$a,$p)", null, ("$c", code), ("$n", name), ("$a", address), ("$p", phone));
        AuditLog.Write(c, "customer", "Thêm", code, null, $"{name} {Contacts.Text(address, phone)}".Trim(), entityId: id);
        tx.Commit();
        return id;
    }

    /// <summary>NPL phải thuộc một khách hàng đang sử dụng. Mã NPL duy nhất toàn hệ thống.</summary>
    public long AddMaterial(string code, string name, string unit, long customerId, string? note = null)
    {
        MasterData.Require("thêm NPL");
        RequireActiveCustomer(customerId);
        using var tx = Db.Begin(c);   // ghi dữ liệu + nhật ký trong cùng giao dịch
        var id = Db.Insert(c, "INSERT INTO material(code,name,unit,customer_id,note) VALUES($c,$n,$u,$k,$t)", null,
            ("$c", code), ("$n", name), ("$u", unit), ("$k", customerId), ("$t", note));
        AuditLog.Write(c, "material", "Thêm", code, null, $"{name} ({unit}) · KH {Db.Scalar(c, "SELECT code FROM customer WHERE id=$k", null, ("$k", customerId))}", note, id);
        tx.Commit();
        return id;
    }

    // ---------------- Mã NPL có tiền tố mã khách hàng ----------------

    string CustomerCode(long customerId) => Db.Scalar(c, "SELECT code FROM customer WHERE id=$k", null, ("$k", customerId)) as string ?? throw new BusinessException("Khách hàng không tồn tại.");

    /// <summary>Quy ước mã NPL = &lt;mã KH&gt;-&lt;mã&gt; (vd. KH307-K2C5-61). Mã đã có tiền tố thì giữ nguyên.</summary>
    public string CodeWithPrefix(long customerId, string code)
    {
        code = code.Trim(); var p = CustomerCode(customerId) + "-";
        return code.StartsWith(p, StringComparison.OrdinalIgnoreCase) ? code : p + code;
    }

    /// <summary>Tra mã NPL của khách hàng từ mã trong file: đúng mã nếu có, nếu không thử mã có tiền tố khách hàng.</summary>
    public string ResolveCode(long customerId, string code)
    {
        code = code.Trim();
        bool Exists(string x) => Db.Scalar(c, "SELECT 1 FROM material WHERE code=$c", null, ("$c", x)) is not null;
        if (Exists(code)) return code;
        var p = CodeWithPrefix(customerId, code);
        return Exists(p) ? p : code;
    }

    /// <summary>Thêm tiền tố mã khách hàng cho các NPL cũ chưa có (đổi mã, mọi giao dịch / BOM giữ nguyên vì tham chiếu theo id).</summary>
    public (int renamed, List<string> skipped) PrefixExistingCodes(long customerId)
    {
        MasterData.Require("đổi mã NPL");
        var p = CustomerCode(customerId) + "-";
        var olds = Db.Query(c, "SELECT id,code FROM material WHERE customer_id=$k", r => (id: r.GetInt64(0), code: r.GetString(1)), null, ("$k", customerId))
            .Where(m => !m.code.StartsWith(p, StringComparison.OrdinalIgnoreCase)).ToList();
        var skipped = new List<string>(); var n = 0;
        using var tx = Db.Begin(c);
        foreach (var m in olds)
        {
            var nw = p + m.code;
            if (Db.Scalar(c, "SELECT 1 FROM material WHERE code=$c COLLATE NOCASE", tx, ("$c", nw)) is not null) { skipped.Add($"{m.code} (mã {nw} đã có)"); continue; }
            Db.Exec(c, "UPDATE material SET code=$n WHERE id=$i", tx, ("$n", nw), ("$i", m.id));
            AuditLog.Write(c, "material", "Đổi mã (thêm tiền tố KH)", nw, m.code, nw, entityId: m.id, tx: tx);
            n++;
        }
        tx.Commit();
        return (n, skipped);
    }

    /// <summary>Không xóa dữ liệu đã phát sinh: chỉ chuyển trạng thái ngừng sử dụng / dùng lại.</summary>
    public void SetCustomerActive(long id, bool active) => SetActive("customer", id, active);
    public void SetProductActive(long id, bool active) => SetActive("product", id, active);
    public void SetGridActive(long id, bool active) => SetActive("size_grid", id, active);
    public void SetMaterialActive(string code, bool active) => SetActive("material", MaterialId(code), active);

    void SetActive(string table, long id, bool active)
    {
        MasterData.Require(active ? "dùng lại mục khai báo" : "ngừng sử dụng mục khai báo");
        using var tx = Db.Begin(c);   // ghi dữ liệu + nhật ký trong cùng giao dịch
        if (Db.Exec(c, $"UPDATE {table} SET active=$a WHERE id=$i", null, ("$a", active ? 1 : 0), ("$i", id)) == 0)
            throw new BusinessException("Không tìm thấy đối tượng.");
        AuditLog.Write(c, table, active ? "Dùng lại" : "Ngừng sử dụng", Db.Scalar(c, $"SELECT code FROM {table} WHERE id=$i", null, ("$i", id)) as string, entityId: id);
        tx.Commit();
    }

    public void UpdateMaterial(string code, string name, string unit, string? note)
    {
        MasterData.Require("sửa NPL");
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(unit)) throw new BusinessException("Nhập đủ tên và đơn vị tính.");
        var used = Convert.ToInt32(Db.Scalar(c, "SELECT (SELECT COUNT(*) FROM stock_doc_line l JOIN material m ON m.id=l.material_id WHERE m.code=$c)", null, ("$c", code)));
        var oldUnit = (string?)Db.Scalar(c, "SELECT unit FROM material WHERE code=$c", null, ("$c", code)) ?? throw new BusinessException($"Mã NPL không tồn tại: {code}");
        if (used > 0 && oldUnit != unit) throw new BusinessException("NPL đã phát sinh giao dịch, không đổi đơn vị tính.");
        var old = Db.Query(c, "SELECT name,unit,COALESCE(note,'') FROM material WHERE code=$c", r => $"{r.GetString(0)} ({r.GetString(1)}) {r.GetString(2)}".Trim(), null, ("$c", code)).Single();
        using var tx = Db.Begin(c);   // ghi dữ liệu + nhật ký trong cùng giao dịch
        Db.Exec(c, "UPDATE material SET name=$n, unit=$u, note=$t WHERE code=$c", null, ("$n", name), ("$u", unit), ("$t", note), ("$c", code));
        AuditLog.Write(c, "material", "Sửa", code, old, $"{name} ({unit}) {note}".Trim());
        tx.Commit();
    }

    public long? MaterialCustomerId(string code)
    {
        var v = Db.Scalar(c, "SELECT customer_id FROM material WHERE code=$c", null, ("$c", code));
        return v is null || v is DBNull ? null : Convert.ToInt64(v);
    }

    /// <summary>Gán/đổi khách hàng cho NPL. Đã phát sinh BOM hoặc giao dịch kho thì không đổi (chỉ gán được khi chưa có khách hàng).</summary>
    public void AssignMaterialCustomer(string code, long customerId)
    {
        MasterData.Require("gán khách hàng cho NPL");
        var current = MaterialCustomerId(code);
        if (current == customerId) return;
        if (current is not null)
        {
            var used = Convert.ToInt32(Db.Scalar(c,
                "SELECT (SELECT COUNT(*) FROM bom_line l JOIN material m ON m.id=l.material_id WHERE m.code=$c)+(SELECT COUNT(*) FROM stock_doc_line l JOIN material m ON m.id=l.material_id WHERE m.code=$c)", null, ("$c", code)));
            if (used > 0) throw new BusinessException($"NPL {code} đã được sử dụng, không đổi khách hàng.");
        }
        using var tx = Db.Begin(c);   // ghi dữ liệu + nhật ký trong cùng giao dịch
        MaterialId(code);   // kiểm tra tồn tại
        Db.Exec(c, "UPDATE material SET customer_id=$k WHERE code=$c", null, ("$k", customerId), ("$c", code));
        AuditLog.Write(c, "material", "Gán khách hàng", code, current is long cur ? Db.Scalar(c, "SELECT code FROM customer WHERE id=$k", null, ("$k", cur)) as string : "(chưa gán)",
            Db.Scalar(c, "SELECT code FROM customer WHERE id=$k", null, ("$k", customerId)) as string);
        tx.Commit();
    }

    /// <summary>NPL cũ (trước khi có khai báo theo khách hàng) chưa gán khách hàng.</summary>
    public List<string> UnassignedMaterials() =>
        Db.Query(c, "SELECT code FROM material WHERE customer_id IS NULL ORDER BY code", r => r.GetString(0));

    /// <summary>
    /// Khách hàng của một phiếu: lấy theo tham số nếu có, nếu không thì suy ra từ NPL.
    /// Mọi NPL trong phiếu phải thuộc cùng khách hàng đó.
    /// </summary>
    public long? ResolveDocCustomer(IEnumerable<string> materialCodes, long? customerId)
    {
        var codes = materialCodes.Distinct().ToList();
        if (customerId is long k) { RequireActiveCustomer(k); foreach (var m in codes) RequireMaterialOfCustomer(m, k); return k; }
        var owners = codes.Select(m => (m, owner: MaterialCustomerId(MaterialIdCheck(m)))).ToList();
        var unassigned = owners.Where(o => o.owner is null).Select(o => o.m).ToList();
        if (unassigned.Count > 0) throw new BusinessException("NPL chưa gán khách hàng: " + string.Join(", ", unassigned));
        var distinct = owners.Select(o => o.owner).Distinct().ToList();
        if (distinct.Count > 1) throw new BusinessException("Một phiếu chỉ gồm NPL của một khách hàng. Dùng phiếu chuyển NPL nếu cần dùng NPL của khách hàng khác.");
        return distinct.SingleOrDefault();
    }

    string MaterialIdCheck(string code) { MaterialId(code); return code; }

    public void RequireMaterialOfCustomer(string code, long customerId)
    {
        MaterialId(code);   // mã không có trong danh mục → "Mã NPL không tồn tại"
        var owner = MaterialCustomerId(code);
        if (owner is null) throw new BusinessException($"NPL {code} chưa gán khách hàng.");
        if (owner != customerId) throw new BusinessException($"NPL {code} thuộc khách hàng khác.");
    }

    public long MaterialId(string code) =>
        Convert.ToInt64(Db.Scalar(c, "SELECT id FROM material WHERE code=$c", null, ("$c", code)) ?? throw new BusinessException($"Mã NPL không tồn tại: {code}"));

    /// <summary>Tạo lưới size cùng các size (không trùng mã size trong lưới).</summary>
    public long AddGrid(string code, string name, IEnumerable<(string size, string? voc, string? cao)> items)
    {
        MasterData.Require("thêm lưới size");
        var list = items.Select(i => (size: i.size?.Trim() ?? "", voc: i.voc?.Trim(), cao: i.cao?.Trim())).ToList();
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(name)) throw new BusinessException("Nhập mã và tên lưới size.");
        SizeRules.Validate(list.Select(i => new SizeItem(i.size, i.voc, i.cao)).ToList());
        items = list;
        using var tx = Db.Begin(c);
        var id = Db.Insert(c, "INSERT INTO size_grid(code,name) VALUES($c,$n)", tx, ("$c", code), ("$n", name));
        foreach (var (s, voc, cao) in items)
            Db.Exec(c, "INSERT INTO size_grid_item(grid_id,size_code,voc,chieu_cao) VALUES($g,$s,$v,$h)", tx, ("$g", id), ("$s", s), ("$v", voc), ("$h", cao));
        AuditLog.Write(c, "size_grid", "Thêm", code, null, $"{name}: {string.Join(", ", list.Select(i => i.size))}", entityId: id, tx: tx);
        tx.Commit();
        return id;
    }

    public bool IsGridUsed(long gridId) =>
        Convert.ToInt32(Db.Scalar(c, "SELECT (SELECT COUNT(*) FROM product WHERE default_grid_id=$g)+(SELECT COUNT(*) FROM variant WHERE grid_id=$g)", null, ("$g", gridId))) > 0;

    /// <summary>
    /// Thêm size vào lưới – được cả khi lưới đang dùng (thêm size không làm sai đơn / BOM cũ; size đã có thì không xóa, không đổi).
    /// Đúng kiểu lưới (Vóc/Chiều cao hoặc size chữ), không trùng size đã có.
    /// </summary>
    public void AddGridItem(long gridId, string size) => AddGridItems(gridId, new[] { size });

    /// <summary>Thêm nhiều size một lần (một giao dịch, một dòng nhật ký). Trả về số size đã thêm.</summary>
    public int AddGridItems(long gridId, IEnumerable<string> sizes)
    {
        MasterData.Require("sửa lưới size");
        var items = sizes.SelectMany(s => SizeRules.ParseList(s)).ToList();
        if (items.Count == 0) throw new BusinessException("Chưa nhập size cần thêm.");
        var have = GridItems(gridId);
        var dup = items.Where(i => have.Any(h => string.Equals(h.Code, i.Code, StringComparison.OrdinalIgnoreCase))).Select(i => i.Code).ToList();
        if (dup.Count > 0) throw new BusinessException("Lưới đã có size: " + string.Join(", ", dup));
        SizeRules.Validate(have.Concat(items).ToList());
        var used = IsGridUsed(gridId);
        using var tx = Db.Begin(c);   // ghi dữ liệu + nhật ký trong cùng giao dịch
        foreach (var item in items)
            Db.Exec(c, "INSERT INTO size_grid_item(grid_id,size_code,voc,chieu_cao) VALUES($g,$s,$v,$h)", tx, ("$g", gridId), ("$s", item.Code), ("$v", item.Voc), ("$h", item.Cao));
        AuditLog.Write(c, "size_grid", used ? "Thêm size (lưới đang dùng)" : "Thêm size", Db.Scalar(c, "SELECT code FROM size_grid WHERE id=$g", tx, ("$g", gridId)) as string, null,
            string.Join("; ", items.Select(i => i.Code)), entityId: gridId, tx: tx);
        tx.Commit();
        return items.Count;
    }

    public long CopyGrid(long gridId, string newCode, string newName)
    {
        var items = Db.Query(c, "SELECT size_code,voc,chieu_cao FROM size_grid_item WHERE grid_id=$g",
            r => (r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2)), null, ("$g", gridId));
        return AddGrid(newCode, newName, items);
    }

    public List<SizeItem> GridItems(long gridId) =>
        Db.Query(c, "SELECT size_code,voc,chieu_cao FROM size_grid_item WHERE grid_id=$g ORDER BY id",
            r => new SizeItem(r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2)), null, ("$g", gridId));

    /// <summary>Size của mã hàng (theo lưới của mã hàng), kèm trục Vóc / Chiều cao nếu có.</summary>
    public List<SizeItem> ProductSizeItems(long productId) =>
        GridItems(Convert.ToInt64(Db.Scalar(c, "SELECT default_grid_id FROM product WHERE id=$p", null, ("$p", productId)) ?? throw new BusinessException("Mã hàng không tồn tại.")));

    public List<string> GridSizes(long gridId) =>
        Db.Query(c, "SELECT size_code FROM size_grid_item WHERE grid_id=$g ORDER BY id", r => r.GetString(0), null, ("$g", gridId));

    /// <summary>Khai báo mã hàng: chọn khách hàng sở hữu và lưới size (dùng cho đơn hàng, mọi chủng loại và BOM).</summary>
    public long AddProduct(long customerId, string code, string name, long defaultGridId)
    {
        MasterData.Require("thêm mã hàng");
        RequireActiveCustomer(customerId);
        using var tx = Db.Begin(c);   // ghi dữ liệu + nhật ký trong cùng giao dịch
        var id = Db.Insert(c, "INSERT INTO product(customer_id,code,name,default_grid_id) VALUES($c,$k,$n,$g)", null,
            ("$c", customerId), ("$k", code), ("$n", name), ("$g", defaultGridId));
        AuditLog.Write(c, "product", "Thêm", code, null,
            $"{name} · KH {Db.Scalar(c, "SELECT code FROM customer WHERE id=$k", null, ("$k", customerId))} · lưới {Db.Scalar(c, "SELECT code FROM size_grid WHERE id=$g", null, ("$g", defaultGridId))}", entityId: id);
        tx.Commit();
        return id;
    }

    void RequireActiveCustomer(long customerId)
    {
        var active = Db.Scalar(c, "SELECT active FROM customer WHERE id=$i", null, ("$i", customerId));
        if (active is null) throw new BusinessException("Khách hàng không tồn tại.");
        if (Convert.ToInt32(active) != 1) throw new BusinessException("Khách hàng đã ngừng sử dụng.");
    }

    /// <summary>Khai báo chủng loại: chọn mã hàng, khách hàng tự kế thừa theo mã hàng.</summary>
    /// <remarks>
    /// Chủng loại dùng lưới size của mã hàng; hệ thống không quy đổi size.
    /// Định mức theo quy ước size khác phải được quy đổi ngoài hệ thống trước khi khai báo BOM.
    /// </remarks>
    public long AddVariant(long productId, string code, string name, string group, decimal qtyPerSet)
    {
        MasterData.Require("thêm chủng loại");
        if (qtyPerSet <= 0) throw new BusinessException("Số lượng trong bộ phải lớn hơn 0.");
        var pActive = Db.Scalar(c, "SELECT active FROM product WHERE id=$p", null, ("$p", productId)) ?? throw new BusinessException("Mã hàng không tồn tại.");
        if (Convert.ToInt32(pActive) != 1) throw new BusinessException("Mã hàng đã ngừng sử dụng.");
        var grid = Convert.ToInt64(Db.Scalar(c, "SELECT default_grid_id FROM product WHERE id=$p", null, ("$p", productId)));
        using var tx = Db.Begin(c);   // ghi dữ liệu + nhật ký trong cùng giao dịch
        var id = Db.Insert(c, "INSERT INTO variant(product_id,code,name,group_name,qty_per_set,grid_id) VALUES($p,$k,$n,$g,$q,$gr)", null,
            ("$p", productId), ("$k", code), ("$n", name), ("$g", group), ("$q", Db.D(qtyPerSet)), ("$gr", grid));
        AuditLog.Write(c, "variant", "Thêm", $"{Db.Scalar(c, "SELECT code FROM product WHERE id=$p", null, ("$p", productId))} / {code}", null, $"{name} · {group} · SL/bộ {AuditLog.N(qtyPerSet)}", entityId: id);
        tx.Commit();
        return id;
    }


    // ---------------- Nhập NPL từ Excel ----------------

    /// <summary>
    /// Nhập danh mục NPL cho một khách hàng: mã mới thì thêm, mã đã có (cùng khách hàng) thì cập nhật tên / ĐVT / ghi chú / quy đổi.
    /// Kiểm tra toàn bộ trước; có lỗi thì không ghi dòng nào. Trả về số dòng thêm mới và cập nhật.
    /// </summary>
    /// <param name="prefix">true: mã trong file chưa có tiền tố mã khách hàng thì tự thêm (quy ước mã NPL).</param>
    public (int added, int updated) ImportMaterials(long customerId, IReadOnlyList<MaterialExcelLine> rows, bool prefix = false)
    {
        MasterData.Require("nhập danh mục NPL");
        RequireActiveCustomer(customerId);
        if (prefix) rows = rows.Select(r => r with { Code = CodeWithPrefix(customerId, r.Code) }).ToList();
        var existing = Db.Query(c, "SELECT code,customer_id,unit,(SELECT COUNT(*) FROM stock_doc_line l WHERE l.material_id=m.id) FROM material m",
            r => (code: r.GetString(0), cust: r.IsDBNull(1) ? (long?)null : r.GetInt64(1), unit: r.GetString(2), used: r.GetInt64(3) > 0)).ToDictionary(x => x.code, StringComparer.Ordinal);
        var errs = new List<string>();
        foreach (var g in rows.GroupBy(r => r.Code, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            errs.Add($"Mã {g.Key} lặp ở các dòng {string.Join(", ", g.Select(x => x.Row))}.");
        foreach (var r in rows)
        {
            var at = $"Dòng {r.Row} ({r.Code})";
            if (r.Code.Any(char.IsWhiteSpace)) errs.Add($"{at}: mã NPL không được có khoảng trắng.");
            if (string.IsNullOrWhiteSpace(r.Name)) errs.Add($"{at}: thiếu tên.");
            if (string.IsNullOrWhiteSpace(r.Unit)) errs.Add($"{at}: thiếu đơn vị tính.");
            if (r.AltUnit is not null && (r.AltFactor is not > 0 || string.Equals(r.AltUnit, r.Unit, StringComparison.OrdinalIgnoreCase)))
                errs.Add($"{at}: đơn vị nhập phụ {r.AltUnit} cần hệ số > 0 và khác đơn vị tồn.");
            if (existing.TryGetValue(r.Code, out var ex))
            {
                if (ex.cust is long k && k != customerId) errs.Add($"{at}: mã đã có và thuộc khách hàng khác (mã NPL là duy nhất toàn hệ thống).");
                else if (ex.used && !string.Equals(ex.unit, r.Unit, StringComparison.Ordinal)) errs.Add($"{at}: NPL đã phát sinh giao dịch, không đổi đơn vị tính {ex.unit} → {r.Unit}.");
            }
            else if (existing.Keys.FirstOrDefault(k => string.Equals(k, r.Code, StringComparison.OrdinalIgnoreCase)) is string near)
                errs.Add($"{at}: trùng mã {near} đã có (khác chữ hoa/thường).");
        }
        if (errs.Count > 0) throw new BusinessException(string.Join("\n", errs));
        int added = 0, updated = 0;
        using var tx = Db.Begin(c);   // cả file một giao dịch: lỗi ở dòng nào (kể cả lỗi bất ngờ khi ghi) thì không ghi dòng nào
        foreach (var r in rows)
        {
            if (existing.TryGetValue(r.Code, out var ex))
            {
                if (ex.cust is null) AssignMaterialCustomer(r.Code, customerId);
                UpdateMaterial(r.Code, r.Name, r.Unit, r.Note); updated++;
            }
            else { AddMaterial(r.Code, r.Name, r.Unit, customerId, r.Note); added++; }
            if (r.AltUnit is not null) SetMaterialConversion(r.Code, r.AltUnit, r.AltFactor);
            if (r.HasInfo)
            {   // UX-25 (mục 78): thông tin kho trong cùng file NPL – không phải sửa từng mã trên màn
                long? sup = r.Supplier is null ? null : Db.Scalar(c, "SELECT id FROM supplier WHERE code=$c", null, ("$c", r.Supplier)) as long?
                    ?? throw new BusinessException($"Dòng {r.Row} ({r.Code}): mã nhà cung cấp {r.Supplier} chưa có (Thiết lập › Nhà cung cấp).");
                new WarehouseInfoService(c).SetMaterialInfo(r.Code, new MaterialInfo(r.Group, r.Color, r.Spec, sup, r.MinQty, r.MaxQty, r.Location));
            }
        }
        tx.Commit();
        return (added, updated);
    }

    // ---------------- Sửa danh mục ----------------

    public void UpdateCustomer(long id, string name)
    {
        MasterData.Require("sửa khách hàng");
        if (string.IsNullOrWhiteSpace(name)) throw new BusinessException("Chưa nhập tên khách hàng.");
        var old = Db.Scalar(c, "SELECT name FROM customer WHERE id=$i", null, ("$i", id)) as string ?? throw new BusinessException("Khách hàng không tồn tại.");
        using var tx = Db.Begin(c);   // ghi dữ liệu + nhật ký trong cùng giao dịch
        Db.Exec(c, "UPDATE customer SET name=$n WHERE id=$i", null, ("$n", name.Trim()), ("$i", id));
        AuditLog.Write(c, "customer", "Sửa", Db.Scalar(c, "SELECT code FROM customer WHERE id=$i", null, ("$i", id)) as string, old, name.Trim(), entityId: id);
        tx.Commit();
    }

    /// <summary>
    /// Địa chỉ, điện thoại liên hệ của khách hàng (in trên chứng từ). Là thông tin vận hành nên sửa được ở cả hai bản,
    /// không qua gói cấu hình.
    /// </summary>
    public void UpdateCustomerContact(long id, string? address, string? phone)
    {
        address = Contacts.Clean(address); phone = Contacts.Phone(phone);
        var old = Db.Query(c, "SELECT code,address,phone FROM customer WHERE id=$i", r => (code: r.GetString(0), text: Contacts.Text(r.IsDBNull(1) ? null : r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2))), null, ("$i", id))
            .FirstOrDefault();
        if (old.code is null) throw new BusinessException("Khách hàng không tồn tại.");
        using var tx = Db.Begin(c);
        Db.Exec(c, "UPDATE customer SET address=$a,phone=$p WHERE id=$i", tx, ("$a", address), ("$p", phone), ("$i", id));
        AuditLog.Write(c, "customer", "Sửa liên hệ", old.code, old.text, Contacts.Text(address, phone), entityId: id, tx: tx);
        tx.Commit();
    }

    public void UpdateProduct(long id, string name)
    {
        MasterData.Require("sửa mã hàng");
        if (string.IsNullOrWhiteSpace(name)) throw new BusinessException("Chưa nhập tên mã hàng.");
        var old = Db.Scalar(c, "SELECT name FROM product WHERE id=$i", null, ("$i", id)) as string ?? throw new BusinessException("Mã hàng không tồn tại.");
        using var tx = Db.Begin(c);   // ghi dữ liệu + nhật ký trong cùng giao dịch
        Db.Exec(c, "UPDATE product SET name=$n WHERE id=$i", null, ("$n", name.Trim()), ("$i", id));
        AuditLog.Write(c, "product", "Sửa", Db.Scalar(c, "SELECT code FROM product WHERE id=$i", null, ("$i", id)) as string, old, name.Trim(), entityId: id);
        tx.Commit();
    }

    /// <summary>Sửa chủng loại. SL/bộ chỉ đổi được khi mã hàng chưa có đơn (đơn đã lập giữ cấu hình đã chụp).</summary>
    public void UpdateVariant(long id, string name, string group, decimal qtyPerSet)
    {
        MasterData.Require("sửa chủng loại");
        if (string.IsNullOrWhiteSpace(name)) throw new BusinessException("Chưa nhập tên chủng loại.");
        if (qtyPerSet <= 0) throw new BusinessException("Số lượng trong bộ phải lớn hơn 0.");
        var old = Db.Query(c, "SELECT v.code,v.name,COALESCE(v.group_name,''),v.qty_per_set,v.product_id,p.code FROM variant v JOIN product p ON p.id=v.product_id WHERE v.id=$i",
            r => (code: r.GetString(0), name: r.GetString(1), group: r.GetString(2), qty: Db.D(r.GetString(3)), prod: r.GetInt64(4), pcode: r.GetString(5)), null, ("$i", id)).SingleOrDefault();
        if (old == default) throw new BusinessException("Chủng loại không tồn tại.");
        if (old.qty != qtyPerSet && Convert.ToInt32(Db.Scalar(c, "SELECT COUNT(*) FROM \"order\" WHERE product_id=$p", null, ("$p", old.prod))) > 0)
            throw new BusinessException("Mã hàng đã có đơn hàng: không đổi SL/bộ (khai báo chủng loại mới nếu cấu thành bộ thay đổi).");
        using var tx = Db.Begin(c);   // ghi dữ liệu + nhật ký trong cùng giao dịch
        Db.Exec(c, "UPDATE variant SET name=$n, group_name=$g, qty_per_set=$q WHERE id=$i", null, ("$n", name.Trim()), ("$g", group), ("$q", Db.D(qtyPerSet)), ("$i", id));
        AuditLog.Write(c, "variant", "Sửa", $"{old.pcode} / {old.code}", $"{old.name} · {old.group} · SL/bộ {AuditLog.N(old.qty)}", $"{name.Trim()} · {group} · SL/bộ {AuditLog.N(qtyPerSet)}", entityId: id);
        tx.Commit();
    }

    // ---------------- Quy đổi đơn vị nhập ----------------

    /// <summary>
    /// Đơn vị nhập phụ của NPL (vd. vải nhập theo kg, tồn và cấp theo m) và hệ số: 1 đơn vị nhập = hệ số × đơn vị tồn.
    /// altUnit rỗng = bỏ quy đổi. Hệ số mặc định, sửa được theo từng lô khi nhập.
    /// </summary>
    public void SetMaterialConversion(string code, string? altUnit, decimal? factor)
    {
        MasterData.Require("sửa quy đổi đơn vị NPL");
        var unit = Db.Scalar(c, "SELECT unit FROM material WHERE code=$c", null, ("$c", code)) as string ?? throw new BusinessException($"Mã NPL không tồn tại: {code}");
        altUnit = string.IsNullOrWhiteSpace(altUnit) ? null : altUnit.Trim();
        if (altUnit is not null)
        {
            if (string.Equals(altUnit, unit, StringComparison.OrdinalIgnoreCase)) throw new BusinessException("Đơn vị nhập phụ phải khác đơn vị tồn.");
            if (factor is not > 0) throw new BusinessException($"Hệ số quy đổi phải lớn hơn 0 ({unit}/{altUnit}).");
        }
        var old = Db.Query(c, "SELECT alt_unit,alt_factor FROM material WHERE code=$c", r => r.IsDBNull(0) ? "" : $"1 {r.GetString(0)} = {(r.IsDBNull(1) ? "" : AuditLog.N(Db.D(r.GetString(1))))} {unit}", null, ("$c", code)).Single();
        using var tx = Db.Begin(c);   // ghi dữ liệu + nhật ký trong cùng giao dịch
        Db.Exec(c, "UPDATE material SET alt_unit=$a, alt_factor=$f WHERE code=$c", null, ("$a", altUnit), ("$f", altUnit is null ? null : Db.D(factor!.Value)), ("$c", code));
        AuditLog.Write(c, "material", "Quy đổi đơn vị", code, old, altUnit is null ? "(bỏ quy đổi)" : $"1 {altUnit} = {AuditLog.N(factor!.Value)} {unit}");
        tx.Commit();
    }

    /// <summary>Số mét vải trong 1 kg từ định lượng (g/m²) và khổ (cm): m/kg = 1000 / (GSM × khổ m). Làm tròn 4 số lẻ.</summary>
    public static decimal MetersPerKg(decimal gsm, decimal widthCm)
    {
        if (gsm <= 0 || widthCm <= 0) throw new BusinessException("Định lượng và khổ vải phải lớn hơn 0.");
        return Math.Round(1000m / (gsm * widthCm / 100m), 4);
    }
}
