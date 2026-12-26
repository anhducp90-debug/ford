using Microsoft.Data.Sqlite;

namespace QuanLyNPL.Data;

/// <summary>Thùng / kiện.</summary>
public sealed partial class FinishedGoodsService
{
    // ---------------- Thùng / kiện ----------------

    public List<FgPack> Packs(long orderId)
    {
        var lines = Db.Query(c, @"SELECT l.pack_id,l.size_code,l.sets FROM fg_pack_line l JOIN fg_pack p ON p.id=l.pack_id WHERE p.order_id=$o",
                r => (id: r.GetInt64(0), s: r.GetString(1), q: Db.D(r.GetString(2))), null, ("$o", orderId))
            .GroupBy(x => x.id).ToDictionary(g => g.Key, g => g.Select(x => (x.s, x.q)).ToList());
        var order = Sizes(orderId).Select((s, i) => (s.Size, i)).ToDictionary(x => x.Size, x => x.i);
        return Db.Query(c, @"SELECT p.id,p.kind,p.no,p.packed_at,p.pack_reason,CASE WHEN d.cancelled_at IS NULL THEN d.doc_no END FROM fg_pack p
                             LEFT JOIN fg_doc d ON d.id=p.out_doc_id WHERE p.order_id=$o ORDER BY p.kind DESC,p.no",
            r => new FgPack(r.GetInt64(0), orderId, r.GetString(1), r.GetInt32(2),
                lines.GetValueOrDefault(r.GetInt64(0), new()).OrderBy(x => order.GetValueOrDefault(x.s, 999)).Select(x => new FgSizeSets(x.s, x.q)).ToList(),
                r.IsDBNull(3) ? null : Db.Date(r.GetString(3)), r.IsDBNull(4) ? null : r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5)),
            null, ("$o", orderId));
    }

    /// <summary>"1-20, 25, 30-32" → các số. Dãy ngược, số ≤ 0 hoặc quá 100.000 số bị từ chối.</summary>
    public static List<int> ParseNumbers(string? text)
    {
        var res = new SortedSet<int>();
        foreach (var part in (text ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var ab = part.Split(new[] { '-', '–', '—' }, StringSplitOptions.RemoveEmptyEntries);
            if (ab.Length is < 1 or > 2 || !int.TryParse(ab[0], out var a) || (ab.Length == 2 ? !int.TryParse(ab[1], out var b0) : false))
                throw new BusinessException($"Số thùng / kiện không hợp lệ: \"{part}\" (ví dụ: 1-20, 25, 30-32).");
            var b = ab.Length == 2 ? int.Parse(ab[1]) : a;
            if (a <= 0 || b < a) throw new BusinessException($"Dãy số không hợp lệ: \"{part}\".");
            if (b - a > 100000 || res.Count > 100000) throw new BusinessException("Dãy số quá dài.");
            for (var i = a; i <= b; i++) res.Add(i);
        }
        if (res.Count == 0) throw new BusinessException("Chưa nhập số thùng / kiện.");
        return res.ToList();
    }

    /// <summary>"1-20, 25" – gọn dãy số liên tiếp.</summary>
    public static string Ranges(IEnumerable<int> nums)
    {
        var l = nums.Distinct().OrderBy(x => x).ToList(); var parts = new List<string>();
        for (var i = 0; i < l.Count;)
        {
            var j = i; while (j + 1 < l.Count && l[j + 1] == l[j] + 1) j++;
            parts.Add(j == i ? l[i].ToString() : $"{l[i]}-{l[j]}"); i = j + 1;
        }
        return string.Join(", ", parts);
    }

    /// <summary>Khách hàng của đơn – nơi nhận của phiếu xuất thành phẩm.</summary>
    public long CustomerOf(long orderId) => Db.Scalar(c, "SELECT p.customer_id FROM \"order\" o JOIN product p ON p.id=o.product_id WHERE o.id=$o", null, ("$o", orderId)) as long?
        ?? throw new BusinessException("Không tìm thấy đơn hàng.");

    public string CustomerName(long orderId) => Db.Query(c, "SELECT k.code||' – '||k.name FROM \"order\" o JOIN product p ON p.id=o.product_id JOIN customer k ON k.id=p.customer_id WHERE o.id=$o",
        r => r.GetString(0), null, ("$o", orderId)).FirstOrDefault() ?? "";

    /// <summary>Size đang hoạt động của đơn: có số bộ đơn và kho NPL đã cấp (khâu ra thành phẩm) cho size đó; theo thứ tự lưới size.</summary>
    public List<string> ActiveSizes(long orderId)
    {
        if (Standalone)
        {
            var ord = OrderedPieces(orderId);
            return Sizes(orderId).Where(s => s.Sets > 0 || ord.Any(kv => kv.Key.s == s.Size && kv.Value > 0)).Select(s => s.Size).ToList();
        }
        var issued = issue.ProductionIssued(orderId).Where(x => x.Qty > 0).Select(x => x.Size).ToHashSet();
        // thành phẩm đã vào kho (kể cả nhập từ nguồn khác có lý do – mục 68) thì size đó đóng thùng / xuất được dù kho NPL chưa cấp
        issued.UnionWith(Received(orderId).Where(kv => kv.Value > 0).Select(kv => kv.Key.s));
        return Sizes(orderId).Where(s => s.Sets > 0 && issued.Contains(s.Size)).Select(s => s.Size).ToList();
    }

    /// <summary>Gom các dòng (loại, dãy số, size, số bộ) thành quy cách từng thùng / kiện. Cùng số trên nhiều dòng = thùng nhiều size.</summary>
    static Dictionary<(string kind, int no), List<FgSizeSets>> Specs(IEnumerable<FgPackRow> rows, bool needSets)
    {
        var res = new Dictionary<(string, int), List<FgSizeSets>>();
        var i = 0;
        foreach (var r in rows)
        {
            i++;
            if (r.Kind is not (Thung or Kien)) throw new BusinessException($"Dòng {i}: loại phải là Thùng hoặc Kiện.");
            if (string.IsNullOrWhiteSpace(r.Size)) throw new BusinessException($"Dòng {i}: chưa chọn size.");
            if (needSets && r.Sets is null) throw new BusinessException($"Dòng {i}: chưa nhập số bộ mỗi {KindLabel(r.Kind).ToLowerInvariant()}.");
            if (r.Sets is decimal q && (q <= 0 || q != Math.Floor(q))) throw new BusinessException($"Dòng {i}: số bộ phải là số nguyên dương.");
            List<int> nums;
            try { nums = ParseNumbers(r.Numbers); } catch (BusinessException ex) { throw new BusinessException($"Dòng {i}: {ex.Message}"); }
            foreach (var n in nums)
            {
                if (!res.TryGetValue((r.Kind, n), out var l)) res[(r.Kind, n)] = l = new();
                if (l.Any(x => x.Size == r.Size)) throw new BusinessException($"{KindLabel(r.Kind)} số {n}: size {r.Size} có ở hai dòng.");
                l.Add(new FgSizeSets(r.Size, r.Sets ?? 0));
            }
        }
        if (res.Count == 0) throw new BusinessException("Chưa có dòng nào.");
        return res;
    }

    /// <summary>
    /// Khai báo nhiều dòng: mỗi dòng một loại, một dãy số, một size, số bộ mỗi thùng. Cùng số thùng ở nhiều dòng = thùng nhiều size.
    /// Size phải là size đang hoạt động của đơn; số đã khai báo bị từ chối.
    /// </summary>
    public int DeclareRows(long orderId, IEnumerable<FgPackRow> rows)
    {
        RequireOpen(orderId);
        var specs = Specs(rows, true);
        var active = ActiveSizes(orderId).ToHashSet();
        var all = Sizes(orderId).Select(s => s.Size).ToHashSet();
        if (specs.Values.SelectMany(l => l).FirstOrDefault(l => !active.Contains(l.Size)) is { } bad)
            throw new BusinessException(!all.Contains(bad.Size) ? $"Size {bad.Size} không có trong đơn." :
                Standalone ? $"Size {bad.Size} không có số lượng trong đơn." : $"Size {bad.Size} chưa cấp NPL Sản xuất (hoặc Cắt) và chưa nhập thành phẩm – chưa khai báo thùng được.");
        var exist = Packs(orderId).Select(p => (p.Kind, p.No)).ToHashSet();
        var dup = specs.Keys.Where(exist.Contains).ToList();
        if (dup.Count > 0) throw new BusinessException("Đã khai báo: " + string.Join("; ", dup.GroupBy(k => k.kind).Select(g => $"{KindLabel(g.Key)} số {Ranges(g.Select(k => k.no))}")));
        RequireWithinOrder(orderId, specs.Values.SelectMany(l => l));
        using var tx = Db.Begin(c);
        foreach (var ((kind, n), lines) in specs)
        {
            var id = Db.Insert(c, "INSERT INTO fg_pack(order_id,kind,no) VALUES($o,$k,$n)", tx, ("$o", orderId), ("$k", kind), ("$n", n));
            foreach (var l in lines) Db.Exec(c, "INSERT INTO fg_pack_line(pack_id,size_code,sets) VALUES($p,$s,$q)", tx, ("$p", id), ("$s", l.Size), ("$q", Db.D(l.Sets)));
        }
        AuditLog.Write(c, "order", "Khai báo thùng / kiện", OrderNo(orderId, tx), null,
            string.Join("; ", specs.GroupBy(kv => (kv.Key.kind, spec: string.Join(" + ", kv.Value.Select(l => $"{l.Size} × {AuditLog.N(l.Sets)}"))))
                .Select(g => $"{KindLabel(g.Key.kind)} {Ranges(g.Select(kv => kv.Key.no))}: {g.Key.spec}")), null, orderId, tx);
        tx.Commit();
        return specs.Count;
    }

    /// <summary>Tình hình dãy số theo loại: khai báo / đã đóng / còn phải đóng / đã xuất.</summary>
    public List<FgPackCount> PackCounts(long orderId) =>
        Packs(orderId).GroupBy(p => p.Kind).OrderByDescending(g => g.Key)
            .Select(g => new FgPackCount(g.Key, g.Select(p => p.No).ToList(), g.Where(p => p.PackedAt is not null).Select(p => p.No).ToList(),
                g.Where(p => p.PackedAt is null).Select(p => p.No).ToList(), g.Where(p => p.OutDocNo is not null).Select(p => p.No).ToList())).ToList();

    /// <summary>
    /// Xác nhận đã đóng theo dòng (loại, số thùng, size, số bộ – số bộ bỏ trống thì chỉ kiểm size).
    /// Chặn: số chưa khai báo (đóng quá số thùng đã khai), số đã đóng, size / số bộ khác quy cách đã khai của số đó.
    /// </summary>
    public int ConfirmRows(long orderId, IEnumerable<FgPackRow> rows, string? reason = null)
    {
        RequireOpen(orderId);
        var specs = Specs(rows, false);
        var packs = Packs(orderId).ToDictionary(p => (p.Kind, p.No));
        var over = specs.Keys.Where(k => !packs.ContainsKey(k)).ToList();
        if (over.Count > 0)
            throw new BusinessException("Đóng quá số đã khai báo: " + string.Join("; ", over.GroupBy(k => k.kind).Select(g =>
            {
                var decl = packs.Keys.Where(k => k.Kind == g.Key).Select(k => k.No).ToList();
                return $"{KindLabel(g.Key)} số {Ranges(g.Select(k => k.no))} chưa khai báo (đã khai {(decl.Count == 0 ? "chưa có số nào" : Ranges(decl))})";
            })));
        var wrong = new List<string>();
        foreach (var ((kind, n), lines) in specs)
        {
            var p = packs[(kind, n)];
            var decl = p.Lines.ToDictionary(l => l.Size, l => l.Sets);
            var miss = decl.Keys.Where(z => lines.All(l => l.Size != z)).ToList();
            var extra = lines.Where(l => !decl.ContainsKey(l.Size)).ToList();
            var qty = lines.Where(l => l.Sets > 0 && decl.TryGetValue(l.Size, out var q) && q != l.Sets).ToList();
            if (miss.Count + extra.Count + qty.Count == 0) continue;
            wrong.Add($"  {KindLabel(kind)} {n}: khai báo {p.SizesText}; xác nhận " + string.Join(" + ", lines.Select(l => l.Sets > 0 ? $"{l.Size} × {AuditLog.N(l.Sets)}" : l.Size)));
        }
        if (wrong.Count > 0) throw new BusinessException("Đóng sai quy cách đã khai báo (size / số bộ):\n" + string.Join("\n", wrong.Take(20)) + (wrong.Count > 20 ? $"\n  … và {wrong.Count - 20} số khác" : ""));
        return ConfirmPacks(orderId, specs.Keys.Select(k => packs[k]).ToList(), reason);
    }

    /// <summary>Chặn khai báo làm tổng số bộ đã khai báo của một size vượt số bộ đơn.</summary>
    void RequireWithinOrder(long orderId, IEnumerable<FgSizeSets> adding)
    {
        var ordered = Sizes(orderId).ToDictionary(s => s.Size, s => s.Sets);
        var have = Packs(orderId).SelectMany(p => p.Lines).GroupBy(l => l.Size).ToDictionary(g => g.Key, g => g.Sum(l => l.Sets));
        var over = adding.GroupBy(l => l.Size).Select(g => (size: g.Key, add: g.Sum(l => l.Sets)))
            .Where(x => have.GetValueOrDefault(x.size) + x.add > ordered.GetValueOrDefault(x.size)).ToList();
        if (over.Count > 0)
            throw new BusinessException("Khai báo vượt số bộ đơn:\n" + string.Join("\n", over.Select(x =>
                $"  Size {x.size}: đơn {AuditLog.N(ordered.GetValueOrDefault(x.size))} bộ, đã khai báo {AuditLog.N(have.GetValueOrDefault(x.size))}, khai thêm {AuditLog.N(x.add)} → còn khai được {AuditLog.N(Math.Max(0, ordered.GetValueOrDefault(x.size) - have.GetValueOrDefault(x.size)))}")));
    }

    /// <summary>Xóa khai báo thùng / kiện chưa đóng (khai báo nhầm).</summary>
    public int DeletePacks(long orderId, string kind, string numbers)
    {
        var nums = ParseNumbers(numbers).ToHashSet();
        var packs = Packs(orderId).Where(p => p.Kind == kind && nums.Contains(p.No)).ToList();
        if (packs.Count == 0) throw new BusinessException($"Không có {KindLabel(kind).ToLowerInvariant()} số {Ranges(nums)}.");
        var done = packs.Where(p => p.PackedAt is not null).ToList();
        if (done.Count > 0) throw new BusinessException($"{KindLabel(kind)} số {Ranges(done.Select(p => p.No))} đã đóng – bỏ xác nhận đóng trước khi xóa khai báo.");
        using var tx = Db.Begin(c);
        foreach (var p in packs)
        {
            Db.Exec(c, "DELETE FROM fg_pack_line WHERE pack_id=$p", tx, ("$p", p.Id));
            Db.Exec(c, "DELETE FROM fg_pack WHERE id=$p", tx, ("$p", p.Id));
        }
        AuditLog.Write(c, "order", "Xóa khai báo " + KindLabel(kind).ToLowerInvariant(), OrderNo(orderId, tx), $"{KindLabel(kind)} {Ranges(packs.Select(p => p.No))}", null, null, orderId, tx);
        tx.Commit();
        return packs.Count;
    }

    string OrderNo(long orderId, SqliteTransaction? tx = null) => Db.Scalar(c, "SELECT order_no FROM \"order\" WHERE id=$o", tx, ("$o", orderId)) as string ?? "";

    /// <summary>
    /// Xác nhận đã đóng các thùng / kiện: số bộ từng size lấy từ tồn đồng bộ (thiếu thì chặn);
    /// NPL đóng gói đã cấp (số bộ theo size) không đủ thì chặn, trừ khi có lý do (giao diện hỏi PIN).
    /// </summary>
    public int ConfirmPacked(long orderId, string kind, string numbers, string? reason = null)
    {
        RequireOpen(orderId);
        var nums = ParseNumbers(numbers).ToHashSet();
        var all = Packs(orderId).Where(p => p.Kind == kind).ToList();
        var missing = nums.Where(n => all.All(p => p.No != n)).ToList();
        if (missing.Count > 0) throw new BusinessException($"{KindLabel(kind)} số {Ranges(missing)} chưa khai báo quy cách – khai báo dãy số trước.");
        return ConfirmPacks(orderId, all.Where(p => nums.Contains(p.No)).ToList(), reason);
    }

    int ConfirmPacks(long orderId, List<FgPack> sel, string? reason)
    {
        var done = sel.Where(p => p.PackedAt is not null).ToList();
        if (done.Count > 0) throw new BusinessException("Đã xác nhận đóng trước đó: " + string.Join("; ", done.GroupBy(p => p.Kind).Select(g => $"{KindLabel(g.Key)} số {Ranges(g.Select(p => p.No))}")));
        var need = sel.SelectMany(p => p.Lines).GroupBy(l => l.Size).ToDictionary(g => g.Key, g => g.Sum(l => l.Sets));
        var stock = SizeStock(orderId).ToDictionary(s => s.Size);
        var shortSync = need.Where(kv => kv.Value > (stock.TryGetValue(kv.Key, out var st) ? st.Synced : 0)).ToList();
        if (shortSync.Count > 0)
            throw new BusinessException("Không đủ hàng đồng bộ để đóng:\n" + string.Join("\n", shortSync.Select(kv =>
            {
                var st = stock.GetValueOrDefault(kv.Key);
                return $"  Size {kv.Key}: cần {AuditLog.N(kv.Value)} bộ, tồn đồng bộ {AuditLog.N(st?.Synced ?? 0)} bộ" + (st?.Limiting is { Length: > 0 } lim ? $" (chờ {lim})" : "");
            })));
        var shortPkg = need.Where(kv => stock.GetValueOrDefault(kv.Key)?.PackagingSets is decimal pk && stock[kv.Key].PackedTotal + kv.Value > pk).ToList();
        if (shortPkg.Count > 0 && string.IsNullOrWhiteSpace(reason))
            throw new PackagingShortException("NPL đóng gói đã cấp không đủ:\n" + string.Join("\n", shortPkg.Select(kv =>
            {
                var st = stock[kv.Key];
                return $"  Size {kv.Key}: đã cấp NPL đóng gói cho {AuditLog.N(st.PackagingSets ?? 0)} bộ, đã đóng {AuditLog.N(st.PackedTotal)}, cần đóng thêm {AuditLog.N(kv.Value)}";
            })));
        var why = shortPkg.Count > 0 ? reason!.Trim() : null;
        using var tx = Db.Begin(c);
        var now = Db.Date(DateTime.Now);
        foreach (var p in sel) Db.Exec(c, "UPDATE fg_pack SET packed_at=$t,pack_reason=$r WHERE id=$p", tx, ("$t", now), ("$r", why), ("$p", p.Id));
        AuditLog.Write(c, "order", "Đóng thùng / kiện", OrderNo(orderId, tx), null,
            string.Join("; ", sel.GroupBy(p => p.Kind).Select(g => $"{KindLabel(g.Key)} {Ranges(g.Select(p => p.No))}")) + ": " + string.Join(" + ", need.Select(kv => $"{kv.Key} × {AuditLog.N(kv.Value)}")), why, orderId, tx);
        tx.Commit();
        return sel.Count;
    }

    /// <summary>Bỏ xác nhận đóng (đóng nhầm): chỉ thùng / kiện chưa xuất; bộ trở lại tồn đồng bộ.</summary>
    public int UndoPacked(long orderId, string kind, string numbers, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessException("Nhập lý do bỏ xác nhận đóng.");
        var nums = ParseNumbers(numbers).ToHashSet();
        var sel = Packs(orderId).Where(p => p.Kind == kind && nums.Contains(p.No) && p.PackedAt is not null).ToList();
        if (sel.Count == 0) throw new BusinessException($"Không có {KindLabel(kind).ToLowerInvariant()} đã đóng trong số {Ranges(nums)}.");
        var shipped = sel.Where(p => p.OutDocNo is not null).ToList();
        if (shipped.Count > 0) throw new BusinessException($"{KindLabel(kind)} số {Ranges(shipped.Select(p => p.No))} đã xuất ({string.Join(", ", shipped.Select(p => p.OutDocNo).Distinct())}) – hủy phiếu xuất trước.");
        using var tx = Db.Begin(c);
        foreach (var p in sel) Db.Exec(c, "UPDATE fg_pack SET packed_at=NULL,pack_reason=NULL,out_doc_id=NULL WHERE id=$p", tx, ("$p", p.Id));
        AuditLog.Write(c, "order", "Bỏ đóng " + KindLabel(kind).ToLowerInvariant(), OrderNo(orderId, tx), $"{KindLabel(kind)} {Ranges(sel.Select(p => p.No))}", null, reason.Trim(), orderId, tx);
        tx.Commit();
        return sel.Count;
    }
}
