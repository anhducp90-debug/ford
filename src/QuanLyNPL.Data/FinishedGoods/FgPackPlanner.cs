using Microsoft.Data.Sqlite;

namespace QuanLyNPL.Data;

/// <summary>Cách đánh số thùng / kiện của một dòng: tự đánh số tiếp, dãy (số bắt đầu → số kết thúc), số cố định (danh sách).</summary>
public enum FgNumbering { Auto, Range, Fixed }

/// <summary>Một size của đơn trên bảng đóng thùng: số bộ đơn, đã khai báo, đã đóng, tồn đồng bộ chưa đóng, đang chờ (khai báo chưa đóng), bộ / thùng nhớ lần trước.</summary>
public sealed record FgPlanSize(string Size, decimal OrderedSets, decimal DeclaredSets, decimal PackedSets, decimal Unpacked, decimal Pending, decimal? Remembered)
{
    /// <summary>Số bộ còn đóng / khai báo được: đóng ngay = min(tồn chưa đóng − đang chờ, đơn − đã khai báo); khai báo trước = đơn − đã khai báo.</summary>
    public decimal Available(bool packNow) => Math.Max(0, packNow ? Math.Min(Unpacked - Pending, OrderedSets - DeclaredSets) : OrderedSets - DeclaredSets);
    public static int CanPack(decimal available, decimal perPack) => perPack <= 0 ? 0 : (int)Math.Floor(available / perPack);
}

/// <summary>Một dòng nhập: size, bộ / thùng, số thùng lần này, cách đánh số (Range: số bắt đầu; Fixed: danh sách số).</summary>
public sealed record FgPlanInput(string Size, decimal SetsPerPack, int Count, FgNumbering Mode = FgNumbering.Auto, int? Start = null, string? Fixed = null);

public sealed record FgPlanPack(int No, IReadOnlyList<FgSizeSets> Lines, bool Mixed)
{
    public decimal Sets => Lines.Sum(l => l.Sets);
}

/// <summary>Kết quả lập kế hoạch: các thùng sẽ khai báo / đóng (số, quy cách), số theo từng dòng, lỗi (rỗng = làm được).</summary>
public sealed record FgPlan(string Kind, IReadOnlyList<FgPlanPack> Packs, IReadOnlyDictionary<string, IReadOnlyList<int>> NumbersBySize, IReadOnlyList<string> Errors)
{
    public bool Ok => Errors.Count == 0 && Packs.Count > 0;
    public decimal Sets => Packs.Sum(p => p.Sets);
}

/// <summary>
/// Bảng đóng thùng theo size: phần mềm tính tồn chưa đóng, số thùng đóng được theo bộ / thùng (nhớ theo mã hàng × size),
/// đánh số thùng (tự tiếp / dãy / cố định), gom phần lẻ vào thùng ghép size (tùy chọn); một bước khai báo + xác nhận đóng
/// (hoặc chỉ khai báo trước). Mọi kiểm tra của <see cref="FinishedGoodsService"/> giữ nguyên.
/// </summary>
public sealed class FgPackPlanner(SqliteConnection c, FinishedGoodsService fg)
{
    long ProductOf(long orderId) => Db.Scalar(c, "SELECT product_id FROM \"order\" WHERE id=$o", null, ("$o", orderId)) as long? ?? throw new BusinessException("Không tìm thấy đơn hàng.");
    static string Key(long productId, string size) => $"fg_ppk|{productId}|{size}";

    public decimal? Remembered(long productId, string size) =>
        Db.Scalar(c, "SELECT value FROM app_setting WHERE key=$k", null, ("$k", Key(productId, size))) is string s && decimal.TryParse(s, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : null;

    void Remember(long productId, string size, decimal perPack, SqliteTransaction? tx) =>
        Db.Exec(c, "INSERT INTO app_setting(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=$v", tx,
            ("$k", Key(productId, size)), ("$v", perPack.ToString(System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>Các size đang hoạt động của đơn với số liệu cho bảng đóng thùng.</summary>
    public List<FgPlanSize> Sizes(long orderId)
    {
        var prod = ProductOf(orderId);
        var active = fg.ActiveSizes(orderId).ToHashSet();
        var packs = fg.Packs(orderId);
        decimal Sum(Func<FgPack, bool> f, string z) => packs.Where(f).SelectMany(p => p.Lines).Where(l => l.Size == z).Sum(l => l.Sets);
        var bomDefault = new Lazy<decimal?>(() => CartonFromBom(orderId));
        return fg.SizeStock(orderId).Where(s => active.Contains(s.Size)).Select(s => new FgPlanSize(s.Size, s.OrderedSets, Sum(_ => true, s.Size), s.PackedTotal, s.Synced,
            Sum(p => p.PackedAt is null, s.Size), Remembered(prod, s.Size) ?? bomDefault.Value)).ToList();
    }

    /// <summary>
    /// UX-18 (mục 76): bộ / thùng gợi ý từ BOM đóng gói theo bộ của đơn – NPL thùng carton (ĐVT thùng / kiện, hoặc tên có "thùng" / "carton")
    /// định mức 0,1 / bộ → 10 bộ / thùng. Chỉ khi số chia ra là số nguyên (± 0,01). Chưa nhớ quy cách của size thì dùng số này.
    /// </summary>
    decimal? CartonFromBom(long orderId)
    {
        var snap = new OrderService(c).LoadSnapshot(orderId);
        var mats = Db.Query(c, "SELECT code,unit,name FROM material", r => (code: r.GetString(0), unit: r.GetString(1).Trim().ToLowerInvariant(), name: r.GetString(2).ToLowerInvariant()))
            .ToDictionary(x => x.code, StringComparer.Ordinal);
        static bool Carton((string code, string unit, string name) m) => m.unit is "thùng" or "kiện" or "carton" or "ctn" || m.name.Contains("thùng") || m.name.Contains("carton");
        foreach (var l in snap.Boms.Where(b => b.PerSet && b.Type == IssueScopes.DongGoi).SelectMany(b => b.Lines))
        {
            if (l.Usage <= 0 || !mats.TryGetValue(l.Material, out var m) || !Carton(m)) continue;
            var per = 1m / l.Usage; var r = Math.Round(per);
            if (r >= 1 && Math.Abs(per - r) <= 0.01m) return r;
        }
        return null;
    }

    public int NextNo(long orderId, string kind) => fg.Packs(orderId).Where(p => p.Kind == kind).Select(p => p.No).DefaultIfEmpty(0).Max() + 1;

    /// <summary>
    /// Lập kế hoạch (không ghi): kiểm tra số bộ không vượt phần còn đóng / khai báo được, cấp số thùng, gom phần lẻ (nếu chọn) vào thùng ghép size
    /// với sức chứa <paramref name="mixCapacity"/> (mặc định = bộ / thùng lớn nhất của các dòng).
    /// </summary>
    public FgPlan Plan(long orderId, string kind, IReadOnlyList<FgPlanInput> inputs, bool packNow, bool mixLeftover = false, decimal? mixCapacity = null)
    {
        var errs = new List<string>();
        var info = Sizes(orderId).ToDictionary(s => s.Size);
        var used = fg.Packs(orderId).Where(p => p.Kind == kind).Select(p => p.No).ToHashSet();
        var taken = new HashSet<int>(used);
        var cursor = NextNo(orderId, kind);
        int NextFree() { while (taken.Contains(cursor)) cursor++; return cursor; }
        var packs = new List<FgPlanPack>();
        var bySize = new Dictionary<string, IReadOnlyList<int>>();
        var leftovers = new List<FgSizeSets>();
        foreach (var r in inputs)
        {
            if (!info.TryGetValue(r.Size, out var s)) { errs.Add($"Size {r.Size} không đóng được cho đơn này."); continue; }
            var avail = s.Available(packNow);
            if (r.Count < 0) { errs.Add($"Size {r.Size}: số thùng âm."); continue; }
            if (r.Count > 0 && (r.SetsPerPack <= 0 || r.SetsPerPack != Math.Floor(r.SetsPerPack))) { errs.Add($"Size {r.Size}: bộ / thùng phải là số nguyên dương."); continue; }
            var need = r.Count * r.SetsPerPack;
            if (need > avail)
                errs.Add($"Size {r.Size}: {r.Count} thùng × {AuditLog.N(r.SetsPerPack)} = {AuditLog.N(need)} bộ, vượt {(packNow ? "tồn chưa đóng còn đóng được" : "số bộ đơn còn khai báo được")} {AuditLog.N(avail)} bộ.");
            if (r.Count > 0)
            {
                List<int> nums;
                switch (r.Mode)
                {
                    case FgNumbering.Range:
                        if (r.Start is not int st || st <= 0) { errs.Add($"Size {r.Size}: chưa nhập số bắt đầu."); continue; }
                        nums = Enumerable.Range(st, r.Count).ToList(); break;
                    case FgNumbering.Fixed:
                        try { nums = FinishedGoodsService.ParseNumbers(r.Fixed); } catch (BusinessException ex) { errs.Add($"Size {r.Size}: {ex.Message}"); continue; }
                        if (nums.Count != r.Count) { errs.Add($"Size {r.Size}: nhập {nums.Count} số cố định cho {r.Count} thùng."); continue; }
                        break;
                    default:
                        nums = new List<int>(); for (var i = 0; i < r.Count; i++) { var n = NextFree(); nums.Add(n); taken.Add(n); }
                        break;
                }
                if (r.Mode != FgNumbering.Auto && nums.Count > 0) cursor = nums[^1] + 1;   // dòng tự đánh số sau tiếp nối chuỗi của dòng này
                var clash = nums.Where(n => used.Contains(n) || (r.Mode != FgNumbering.Auto && taken.Contains(n))).ToList();
                if (clash.Count > 0) errs.Add($"Size {r.Size}: {FinishedGoodsService.KindLabel(kind).ToLowerInvariant()} số {FinishedGoodsService.Ranges(clash)} đã có.");
                foreach (var n in nums) taken.Add(n);
                bySize[r.Size] = nums;
                packs.AddRange(nums.Select(n => new FgPlanPack(n, new[] { new FgSizeSets(r.Size, r.SetsPerPack) }, false)));
            }
            var left = Math.Max(0, avail - need);
            if (left > 0) leftovers.Add(new FgSizeSets(r.Size, left));
        }
        if (mixLeftover && leftovers.Count > 0)
        {
            var cap = mixCapacity ?? inputs.Where(i => i.SetsPerPack > 0).Select(i => i.SetsPerPack).DefaultIfEmpty(0).Max();
            if (cap <= 0 || cap != Math.Floor(cap)) errs.Add("Thùng ghép size: nhập sức chứa (bộ / thùng) là số nguyên dương.");
            else
            {
                var queue = new Queue<FgSizeSets>(leftovers);
                var cur = new List<FgSizeSets>(); decimal room = cap;
                void Flush() { if (cur.Count == 0) return; var n = NextFree(); taken.Add(n); packs.Add(new FgPlanPack(n, cur.ToList(), true)); cur.Clear(); room = cap; }
                while (queue.Count > 0)
                {
                    var x = queue.Dequeue();
                    var take = Math.Min(room, x.Sets);
                    cur.Add(new FgSizeSets(x.Size, take)); room -= take;
                    if (x.Sets > take) queue = new Queue<FgSizeSets>(new[] { new FgSizeSets(x.Size, x.Sets - take) }.Concat(queue));
                    if (room == 0) Flush();
                }
                Flush();
            }
        }
        return new FgPlan(kind, packs.OrderBy(p => p.No).ToList(), bySize, errs);
    }

    /// <summary>
    /// Ghi kế hoạch: khai báo các thùng; <paramref name="packNow"/> thì xác nhận đã đóng luôn trong cùng giao dịch (lỗi ở bước đóng thì không khai báo gì).
    /// Nhớ bộ / thùng theo mã hàng × size. NPL đóng gói không đủ (bản full): cần <paramref name="reason"/> (giao diện hỏi PIN).
    /// </summary>
    public int Execute(long orderId, FgPlan plan, IReadOnlyList<FgPlanInput> inputs, bool packNow, string? reason = null)
    {
        if (plan.Errors.Count > 0) throw new BusinessException(string.Join("\n", plan.Errors));
        if (plan.Packs.Count == 0) throw new BusinessException("Chưa có thùng / kiện nào để đóng.");
        var rows = plan.Packs.SelectMany(p => p.Lines.Select(l => new FgPackRow(plan.Kind, p.No.ToString(), l.Size, l.Sets))).ToList();
        var prod = ProductOf(orderId);
        using var tx = Db.Begin(c, deferred: false);
        fg.DeclareRows(orderId, rows);
        if (packNow) fg.ConfirmPacked(orderId, plan.Kind, FinishedGoodsService.Ranges(plan.Packs.Select(p => p.No)), reason);
        foreach (var r in inputs.Where(i => i.Count > 0 && i.SetsPerPack > 0)) Remember(prod, r.Size, r.SetsPerPack, tx);
        tx.Commit();
        return plan.Packs.Count;
    }

    /// <summary>Dãy số đã khai báo chưa đóng đầu tiên (gợi ý cho xác nhận nhanh): (từ, đến) liên tiếp.</summary>
    public (int from, int to)? FirstPending(long orderId, string kind)
    {
        var p = fg.Packs(orderId).Where(x => x.Kind == kind && x.PackedAt is null).Select(x => x.No).OrderBy(x => x).ToList();
        if (p.Count == 0) return null;
        var end = p[0]; foreach (var n in p.Skip(1)) { if (n == end + 1) end = n; else break; }
        return (p[0], end);
    }
}
