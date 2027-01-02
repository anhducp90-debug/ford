using Microsoft.Data.Sqlite;

namespace QuanLyNPL.Data;

/// <summary>Một việc cần làm: nhóm, mức (bad/warn/ok/info), nội dung, và đích mở ra (đơn / nơi nhận / phiếu).</summary>
public sealed record TodoItem(string Group, string Severity, string Title, string Detail, string Action,
    long? OrderId = null, long? PlaceId = null, long? DocId = null, string? Target = null);

/// <summary>Bước thiết lập ban đầu.</summary>
public sealed record SetupStep(string Title, bool Done, string Screen, string Hint);

/// <summary>Một chặng trong vòng đời đơn hàng: trạng thái done / active / warn / bad / todo.</summary>
public sealed record OrderStage(string Name, string State, string Detail, string? Action = null, long? DocId = null);

/// <summary>
/// Dẫn đường vận hành: việc cần làm hằng ngày và vòng đời 7 chặng của đơn hàng
/// (Đơn hàng → Nhập kho → Đáp ứng → Cấp phát → Cân đối → Quyết toán → Đóng đơn).
/// </summary>
public sealed class WorkflowService(SqliteConnection c, OrderService orders, StockService stock, IssueService issue)
{
    int Count(string sql) => Convert.ToInt32(Db.Scalar(c, sql));

    /// <summary>Nhóm việc "Hạn giao": đơn quá hạn / sắp đến hạn giao (≤ <see cref="DueSoonDays"/> ngày) mà chưa cấp đủ NPL.</summary>
    public const string DueGroup = "Hạn giao";
    public const int DueSoonDays = 3;

    /// <summary>
    /// Việc thành phẩm còn dở của đơn (còn phải nộp, còn trong kho chưa xuất) – chặn lời nhắc "sẵn sàng đóng đơn" khi xưởng dùng kho thành phẩm
    /// (bản có gói Kho thành phẩm, hoặc đơn đã có chứng từ thành phẩm). Đóng đơn sớm thì không nhập / đóng thùng / xuất tiếp được.
    /// </summary>
    List<string> FgOpenWork(long orderId)
    {
        var fg = new FinishedGoodsService(c, orders, issue);
        var inUse = (Features.Enforced && Features.Has(Features.Tp)) || fg.HasActivity(orderId);
        return inUse ? fg.OpenWork(orderId) : new();
    }

    /// <summary>Tỉ lệ đã cấp (%) của đơn: Σ min(đã cấp, đơn) / Σ đơn theo loại BOM × chủng loại × size – như Tổng quan.</summary>
    static decimal IssuedPct(List<(string Type, IssuableObject Obj, SizeProgress P)> prog)
    {
        var ordered = prog.Sum(p => p.P.Ordered);
        return Num.PctDone(prog.Sum(p => Math.Min(p.P.Issued, p.P.Ordered)), ordered, 1);   // làm tròn xuống: còn thiếu thì không thành 100%
    }

    public List<SetupStep> Setup() => MasterData.Locked ? new()
    {   // bản Khách hàng: dữ liệu khai báo đến từ gói cấu hình
        new("Khai báo nơi nhận (nhà cắt, tổ may, tổ hoàn thiện…) và kho", Count("SELECT COUNT(*) FROM place WHERE kind<>'XUAT'") > 0, "Nơi xuất / Nơi nhận", "Thiết lập › Nơi xuất / Nơi nhận"),
        new("Gửi Mã máy cho nhà cung cấp, cài gói cấu hình mã hàng (khách hàng, NPL, lưới size, mã hàng, BOM) cấp cho máy này", Count("SELECT COUNT(*) FROM config_install") > 0 || Count("SELECT COUNT(*) FROM bom_version") > 0, "Gói cấu hình mã hàng", "Hệ thống › Gói cấu hình mã hàng"),
        new("Nhập tồn đầu kỳ / nhập kho NPL", Count("SELECT COUNT(*) FROM stock_doc WHERE type='IN' AND status='CONFIRMED'") > 0, "Phiếu nhập", "Kho > Phiếu nhập"),
        new("Lập đơn hàng", Count("SELECT COUNT(*) FROM \"order\"") > 0, "Đơn hàng", "Đơn hàng > Đơn hàng"),
    } : new()
    {
        new("Khai báo nơi nhận (nhà cắt, tổ may, tổ hoàn thiện…) và kho", Count("SELECT COUNT(*) FROM place WHERE kind<>'XUAT'") > 0, "Nơi xuất / Nơi nhận", "Thiết lập › Nơi xuất / Nơi nhận"),
        new("Khai báo khách hàng", Count("SELECT COUNT(*) FROM customer") > 0, "Khách hàng", "Thiết lập › Khách hàng"),
        new("Khai báo nguyên phụ liệu của khách hàng", Count("SELECT COUNT(*) FROM material") > 0, "Nguyên phụ liệu", "Thiết lập › Nguyên phụ liệu"),
        new("Khai báo lưới size", Count("SELECT COUNT(*) FROM size_grid") > 0, "Lưới size", "Thiết lập › Lưới size"),
        new("Khai báo mã hàng", Count("SELECT COUNT(*) FROM product") > 0, "Mã hàng", "Thiết lập › Mã hàng"),
        new("Khai báo chủng loại của mã hàng", Count("SELECT COUNT(*) FROM variant") > 0, "Chủng loại", "Thiết lập › Chủng loại"),
        new("Khai báo BOM (Tổ cắt, Sản xuất, Đóng gói)", Count("SELECT COUNT(*) FROM bom_version") > 0, "BOM & định mức", "Thiết lập › BOM & định mức"),
        new("Nhập kho NPL", Count("SELECT COUNT(*) FROM stock_doc WHERE type='IN' AND status='CONFIRMED'") > 0, "Phiếu nhập", "Kho > Phiếu nhập"),
        new("Lập đơn hàng", Count("SELECT COUNT(*) FROM \"order\"") > 0, "Đơn hàng", "Đơn hàng > Đơn hàng"),
    };

    /// <summary>Việc về an toàn dữ liệu (chỉ xem, lỗi số liệu, sao lưu) – nhẹ, dùng cả cho Tổng quan.</summary>
    public List<TodoItem> Safety()
    {
        var items = new List<TodoItem>();
        var now = DateTime.Now;
        string Age(DateTime t) { var d = (int)(now - t).TotalDays; return d <= 0 ? "hôm nay" : $"{d} ngày trước"; }
        if (MachineLock.ViewOnly)
            items.Add(new("An toàn dữ liệu", "bad", "Chỉ xem: dữ liệu có gói cấu hình không cấp cho máy này", MachineLock.Reason ?? "", "Mở", Target: "config"));
        if (Features.Enforced)
            foreach (var f in Features.States())
            {
                if (!f.Licensed && f.Code == Features.Core)
                    items.Add(new("Gói tính năng", "bad", "Chưa cài gói tính năng – các màn hình chỉ xem", "Gửi Mã máy cho nhà cung cấp để nhận gói tính năng (Core, Kho NPL, Kho thành phẩm).", "Mở", Target: "config"));
                else if (f.Licensed && f.Expired)
                    items.Add(new("Gói tính năng", "bad", $"Tính năng {f.Name} đã hết hạn ngày {f.Expires:dd/MM/yyyy}", "Màn hình của tính năng chỉ xem. Liên hệ nhà cung cấp để gia hạn.", "Mở", Target: "config"));
                else if (f.Licensed && f.DaysLeft is int d && d <= Features.WarnDays)
                    items.Add(new("Gói tính năng", "warn", $"Tính năng {f.Name} sắp hết hạn: còn {d} ngày", $"Dùng được đến hết {f.Expires:dd/MM/yyyy}. Liên hệ nhà cung cấp để gia hạn.", "Mở", Target: "config"));
            }
        if (IntegrityService.LastResult is { } ir && ir.Any(i => i.Level == "Lỗi"))
            items.Add(new("An toàn dữ liệu", "bad", $"Kiểm tra dữ liệu phát hiện {ir.Count(i => i.Level == "Lỗi")} lỗi số liệu",
                string.Join("; ", ir.Where(i => i.Level == "Lỗi").Select(i => i.Message).Take(2)) + (ir.Count(i => i.Level == "Lỗi") > 2 ? " …" : ""), "Xem", Target: "control"));
        var co = new CompanyInfo(c);
        if (Count("SELECT COUNT(*) FROM stock_doc") > 0)
        {
            if (co.ExternalBackupDir.Length == 0)
                items.Add(new("An toàn dữ liệu", "warn", "Chưa chọn nơi sao lưu ra ngoài (USB / ổ mạng / OneDrive)", "Bản sao lưu tự động đang nằm cùng ổ đĩa với dữ liệu.", "Sao lưu", Target: "backup"));
            else if (co.ExternalBackupAt is not DateTime last || (now - last).TotalDays >= 1)
                items.Add(new("An toàn dữ liệu", "warn", "Quá 1 ngày chưa sao lưu ra ngoài", co.ExternalBackupAt is DateTime l ? "Lần gần nhất " + Age(l) : "Chưa sao lưu lần nào – cắm USB / kết nối ổ mạng rồi sao lưu.", "Sao lưu", Target: "backup"));
        }
        return items;
    }

    /// <summary>Việc cần làm: phiếu nháp chờ xác nhận, đơn thiếu dữ liệu / thiếu NPL, nơi nhận đang dư / thiếu, đơn sẵn sàng đóng.</summary>
    public List<TodoItem> Todos()
    {
        var items = new List<TodoItem>();
        var now = DateTime.Now;
        string Age(DateTime t) { var d = (int)(now - t).TotalDays; return d <= 0 ? "hôm nay" : $"{d} ngày trước"; }
        foreach (var d in new Queries(c).Docs(status: "DRAFT").Where(d => d.Kind != TransferService.Kind))
        {
            var kind = d.Type switch { "IN" => d.SubKind == StockService.OpeningKind ? "Phiếu tồn đầu kỳ" : "Phiếu nhập", "RETURN" => d.Note?.StartsWith("Thu hồi việc") == true ? "Phiếu thu hồi việc" : "Phiếu trả", "OUT" => d.RefDocId is not null ? "Phiếu xuất bù" : d.Scope is not null ? "Phiếu cấp" : "Phiếu xuất khác", _ => "Phiếu" };
            var target = d.Type == "IN" ? "receipt" : d.Type == "RETURN" || d.RefDocId is not null ? "return" : d.Type == "OUT" && d.Scope is null && d.OrderId is null ? "otherout" : "issue";
            items.Add(new("Phiếu nháp chờ xác nhận", (now - d.CreatedAt).TotalDays >= 2 ? "warn" : "info", $"{kind} {d.DocNo}",
                string.Join(" · ", new[] { d.OrderNo, d.IssuePlace, d.CustomerCode, "lập " + Age(d.CreatedAt) }.Where(x => x.Length > 0)) +
                (d.Scope is not null && d.RefDocId is null && d.Type == "OUT" ? " · đang giữ chỗ số lượng cấp" : ""),
                "Mở phiếu", d.OrderId, d.IssuePlaceId, d.Id, target));
        }
        items.AddRange(Safety());
        foreach (var k in new Queries(c).Counts().Where(k => k.Status == "DRAFT"))
            items.Add(new("Phiếu nháp chờ xác nhận", "info", $"Phiếu kiểm kê {k.DocNo}", $"{k.CustomerCode} · lập {Age(k.CreatedAt)}", "Mở phiếu", Target: "count"));
        foreach (var t in new Queries(c).Transfers().Where(t => t.Status == "DRAFT"))
            items.Add(new("Phiếu nháp chờ xác nhận", "info", $"Phiếu chuyển {t.DocNo}", $"{t.FromCustomer} → {t.ToCustomer} · lập {Age(t.CreatedAt)}", "Mở phiếu", Target: "transfer"));

        using var scope = stock.ReadScope();
        var ownShort = new Dictionary<string, decimal>(StringComparer.Ordinal);   // thiếu đã báo theo từng đơn (không báo lại ở việc thiếu chung)
        foreach (var o in new Queries(c).Orders(status: "OPEN"))
        {
            var label = $"{o.No} – {o.ProductCode}";
            var demand = orders.CalculateDemand(o.Id);
            if (demand.OrderComplete && demand.IncompleteMaterials.Count > 0)
                items.Add(new("Đơn hàng cần xử lý", "bad", $"{label}: {demand.IncompleteMaterials.Count} NPL chưa đủ định mức",
                    string.Join("; ", demand.Issues.Select(i => i.Message).Distinct().Take(3)) + (demand.Issues.Count > 3 ? " …" : ""), "Mở đơn", o.Id, Target: "order"));
            if (!demand.OrderComplete)
            {
                items.Add(new("Đơn hàng cần xử lý", "bad", $"{label}: thiếu dữ liệu BOM",
                    string.Join("; ", demand.Issues.Select(i => i.Message).Distinct().Take(3)) + (demand.Issues.Count > 3 ? " …" : ""), "Mở đơn", o.Id, Target: "order"));
                continue;
            }
            var prog = issue.Progress(o.Id);
            if (o.DueDate is DateTime due && prog.Count > 0 && IssuedPct(prog) is var pct && pct < 100)
            {   // đơn quá hạn / sắp đến hạn giao mà chưa cấp đủ NPL: phần còn lại chưa vào chuyền được
                var days = (int)(due.Date - now.Date).TotalDays;
                if (days <= DueSoonDays)
                {
                    var open = prog.Where(p => p.P.Ordered - p.P.Issued > 0).GroupBy(p => p.P.Size).ToList();
                    items.Add(new(DueGroup, days < 0 ? "bad" : "warn",
                        $"{label}: " + (days < 0 ? $"quá hạn giao {due:dd/MM} ({-days} ngày)" : days == 0 ? "hạn giao hôm nay" : $"còn {days} ngày đến hạn giao {due:dd/MM}") + $" – mới cấp {AuditLog.N(pct)}%",
                        "Còn phải cấp: " + string.Join(", ", open.Take(6).Select(g => $"size {g.Key} {AuditLog.N(g.Max(p => p.P.Ordered - p.P.Issued))}")) + (open.Count > 6 ? " …" : ""),
                        "Cấp phát", o.Id, Target: "issue"));
                }
            }
            var chk = stock.CheckOrder(o.Id, demand);
            var shortLines = chk.Lines.Where(l => !l.Incomplete && l.Shortage > 0).ToList();
            if (o.Planned) foreach (var l in shortLines) ownShort[l.MaterialCode] = ownShort.GetValueOrDefault(l.MaterialCode) + l.Shortage;
            if (shortLines.Count > 0)
            {   // thiếu NPL khâu Cắt (chưa cắt thì cả chuyền chờ) hoặc còn ≤ 7 ngày đến hạn giao → Cần làm ngay
                var cutMats = orders.LoadSnapshot(o.Id).Boms.Where(b => b.Type == IssueScopes.ToCat).SelectMany(b => b.Lines.Select(l => l.Material)).ToHashSet();
                var cutShort = shortLines.Any(l => cutMats.Contains(l.MaterialCode));
                var dueDays = o.DueDate is DateTime dd ? (int?)(dd.Date - now.Date).TotalDays : null;
                var soon = dueDays is int dn && dn <= ShortUrgentDays;
                var why = string.Join(", ", new[] { cutShort ? "khâu Cắt" : null, soon ? (dueDays < 0 ? $"quá hạn {-dueDays} ngày" : $"còn {dueDays} ngày đến hạn") : null }.Where(x => x is not null));
                items.Add(new("Đơn hàng cần xử lý", cutShort || soon ? "bad" : "warn", $"{label}: thiếu NPL để cấp" + (why.Length > 0 ? $" ({why})" : ""),
                    string.Join(", ", shortLines.Take(5).Select(l => $"{l.MaterialCode} thiếu {AuditLog.N(l.Shortage)}")) + (shortLines.Count > 5 ? " …" : ""), "Nhập phần thiếu", o.Id, Target: "receipt-short"));
            }
            var settle = issue.Settlement(o.Id).Where(s => s.PlaceId is not null).ToList();
            foreach (var g in settle.Where(s => s.Due < 0).GroupBy(s => (s.PlaceId, s.Place)))
                items.Add(new("Nơi nhận đang thiếu / dư", "bad", $"{g.Key.Place} đang THIẾU NPL – {o.No}",
                    string.Join(", ", g.Select(s => $"{s.Material} {AuditLog.N(-s.Due)} {s.Unit}")), "Bù phần thiếu", o.Id, g.Key.PlaceId, Target: "supplement"));
            foreach (var g in settle.Where(s => s.Due > 0).GroupBy(s => (s.PlaceId, s.Place)))
                items.Add(new("Nơi nhận đang thiếu / dư", "warn", $"{g.Key.Place} đang DƯ NPL – {o.No}",
                    string.Join(", ", g.Select(s => $"{s.Material} {AuditLog.N(s.Due)} {s.Unit}")), "Trả phần dư", o.Id, g.Key.PlaceId, Target: "return"));
            if (prog.Count > 0 && prog.All(p => p.P.Ordered - p.P.Issued <= 0 && p.P.Draft == 0) && settle.All(s => s.Due == 0) && FgOpenWork(o.Id).Count == 0)
                items.Add(new("Đơn sẵn sàng đóng", "ok", $"{label}: đã cấp đủ, cân đối xong", "Quyết toán rồi đóng đơn.", "Quyết toán", o.Id, Target: "settle"));
        }
        items.AddRange(CrossShortage(ownShort));
        items.AddRange(IdleStock());
        items.AddRange(Periodic(now));
        return items;
    }

    /// <summary>Đơn thiếu NPL còn ≤ số ngày này đến hạn giao thì vào Cần làm ngay.</summary>
    public const int ShortUrgentDays = 7;
    /// <summary>Quá số ngày này chưa có phiếu kiểm kê xác nhận thì nhắc kiểm kê.</summary>
    public const int CountReminderDays = 30;
    public const string IdleGroup = "Tồn kho không đơn nào cần", PeriodicGroup = "Việc định kỳ", CrossGroup = "Thiếu khi tính chung các đơn mở";

    /// <summary>
    /// UX-01 (mục 76): mã NPL từng đơn tự đủ nhưng cộng các đơn đang mở thì thiếu – báo sớm để đòi khách giao bù.
    /// Phần thiếu đã báo ở việc "thiếu NPL để cấp" của từng đơn (<paramref name="ownShort"/>) không báo lại.
    /// </summary>
    List<TodoItem> CrossShortage(IReadOnlyDictionary<string, decimal> ownShort)
    {
        var xs = new ReportService(c, orders, stock).CrossOrderShortage().Where(x => x.Short > ownShort.GetValueOrDefault(x.Material)).ToList();
        if (xs.Count == 0) return new();
        return new() { new TodoItem(CrossGroup, "warn", $"{xs.Count} mã NPL thiếu khi tính chung các đơn đang mở",
            string.Join(", ", xs.Take(5).Select(x => $"{x.Material} thiếu {AuditLog.N(x.Short)} {x.Unit} ({string.Join(", ", x.OtherOrders)})")) + (xs.Count > 5 ? " …" : "") +
            " – từng đơn còn đủ nhưng cộng lại không đủ: báo khách giao bù." + (new ReportService(c, orders, stock).ExcludedText() is { Length: > 0 } ex ? " " + ex + "." : ""), "Xem tồn", Target: "stock") };
    }

    /// <summary>NPL của khách tồn kho vượt phần các đơn đang mở còn phải cấp: trả khách hoặc chuyển sang đơn sau (mỗi khách một việc).</summary>
    List<TodoItem> IdleStock()
    {
        var rep = new ReportService(c, orders, stock);
        var all = rep.OpenPlan(all: true); var (need, unknown) = (all.Need, all.Unknown);   // mọi đơn mở, kể cả đơn chưa sản xuất: NPL của đơn đó không phải hàng thừa để trả khách
        var mats = Db.Query(c, "SELECT m.code,m.unit,COALESCE(k.code,'(chưa gán)') FROM material m LEFT JOIN customer k ON k.id=m.customer_id",
            r => (code: r.GetString(0), unit: r.GetString(1), cust: r.GetString(2))).ToDictionary(x => x.code);
        var idle = rep.OnHandAll().Where(kv => kv.Value > 0 && !unknown.Contains(kv.Key) && mats.ContainsKey(kv.Key))
            .Select(kv => (m: mats[kv.Key], q: kv.Value - need.GetValueOrDefault(kv.Key))).Where(x => x.q > 0).ToList();
        return idle.GroupBy(x => x.m.cust).OrderBy(g => g.Key).Select(g => new TodoItem(IdleGroup, "warn",
            $"{g.Key}: {g.Count()} mã NPL tồn vượt nhu cầu các đơn đang mở",
            string.Join(", ", g.OrderByDescending(x => x.q).Take(5).Select(x => $"{x.m.code} dư {AuditLog.N(x.q)} {x.m.unit}")) + (g.Count() > 5 ? " …" : "") +
            " – trả khách (Xuất khác) hoặc giữ cho đơn sau.", "Xem tồn", Target: "stock")).ToList();
    }

    /// <summary>Việc định kỳ: chưa khóa sổ tháng trước (khi tháng đó có phát sinh); quá 30 ngày chưa kiểm kê (khi kho có hàng).</summary>
    List<TodoItem> Periodic(DateTime now)
    {
        var res = new List<TodoItem>();
        var first = now.Date.AddDays(1 - now.Day); var prevEnd = first.AddDays(-1);
        var firstTxn = Db.Scalar(c, "SELECT MIN(created_at) FROM stock_txn") is string ft ? Db.Date(ft) : (DateTime?)null;
        if (firstTxn is DateTime f0 && f0 < first && !(PeriodLockService.LockedUntil(c) is DateTime lu && lu.Date >= prevEnd))
            res.Add(new(PeriodicGroup, "warn", $"Chưa khóa sổ tháng {prevEnd:MM/yyyy}",
                "Khóa sổ để số liệu tháng trước không bị sửa (Quản trị › Khóa sổ & kiểm tra dữ liệu).", "Khóa sổ", Target: "control"));
        var lastCount = Db.Scalar(c, "SELECT MAX(confirmed_at) FROM stock_count WHERE status='CONFIRMED'") is string lc ? Db.Date(lc) : (DateTime?)null;
        var since = lastCount ?? firstTxn;
        if (since is DateTime s0 && (now - s0).TotalDays > CountReminderDays && new ReportService(c, orders, stock).OnHandAll().Any(kv => kv.Value > 0))
            res.Add(new(PeriodicGroup, "warn", lastCount is null ? "Chưa kiểm kê lần nào" : $"Đã {(int)(now - s0).TotalDays} ngày chưa kiểm kê",
                $"Nên kiểm kê ít nhất {CountReminderDays} ngày một lần để phát hiện chênh lệch sớm (in phiếu kiểm kê để đếm).", "Kiểm kê", Target: "count"));
        return res;
    }

    /// <summary>7 chặng của đơn hàng kèm trạng thái và việc tiếp theo.</summary>
    public List<OrderStage> Stages(long orderId)
    {
        var o = new Queries(c).Orders().First(x => x.Id == orderId);
        var closed = o.Status != "OPEN";
        var demand = orders.CalculateDemand(orderId);
        var list = new List<OrderStage>();
        list.Add(demand.IsComplete
            ? new("Đơn hàng", "done", $"{AuditLog.N(o.TotalSets)} bộ · BOM đủ")
            : demand.OrderComplete
            ? new("Đơn hàng", "warn", $"{demand.IncompleteMaterials.Count} NPL chưa đủ định mức: " + string.Join(", ", demand.IncompleteMaterials.Take(3)), "bom")
            : new("Đơn hàng", "bad", "BOM chưa đủ: " + demand.Issues.Select(i => i.Message).Distinct().First(), "bom"));
        var chk = demand.OrderComplete ? stock.CheckOrder(orderId, orders) : null;
        var shortLines = chk?.Lines.Where(l => !l.Incomplete && l.Shortage > 0).ToList() ?? new();
        // UX-13 (mục 78): Nhập kho đứng trước Đáp ứng – đúng thứ tự việc của thủ kho (khách giao NPL rồi mới xét đủ / thiếu)
        list.Add(chk is null ? new("Nhập kho", "todo", "")
            : shortLines.Count == 0 ? new("Nhập kho", "done", "Không cần nhập thêm")
            : new("Nhập kho", "active", "Cần nhập: " + string.Join(", ", shortLines.Take(3).Select(l => $"{l.MaterialCode} {AuditLog.N(l.Shortage)}")) + (shortLines.Count > 3 ? " …" : ""), "receipt-short"));
        list.Add(chk is null ? new("Đáp ứng", "todo", "Chờ đủ dữ liệu BOM")
            : shortLines.Count == 0 && chk.Lines.Any(l => l.Incomplete) ? new("Đáp ứng", "warn", $"{chk.Lines.Count(l => l.Incomplete)} NPL chưa đủ dữ liệu", "check")
            : shortLines.Count == 0 && new ReportService(c, orders, stock).CrossOrderShortage(orderId) is { Count: > 0 } cx
                ? new("Đáp ứng", "warn", $"Đủ cho đơn này nhưng thiếu {cx.Count} mã khi tính chung các đơn mở", "check")
            : shortLines.Count == 0 ? new("Đáp ứng", "done", "Tồn khả dụng đủ cho phần chưa cấp")
            : new("Đáp ứng", "warn", $"Thiếu {shortLines.Count} mã NPL", "check"));
        var prog = issue.Progress(orderId);
        var ordered = prog.Sum(p => p.P.Ordered); var issued = prog.Sum(p => Math.Min(p.P.Issued, p.P.Ordered)); var drafts = prog.Sum(p => p.P.Draft);
        var pct = Num.PctDone(issued, ordered, 1);   // chưa cấp đủ thì không hiện 100% / không "xong"; một số lẻ để đợt cấp nhỏ không thành 0%
        var draftDocs = Count($"SELECT COUNT(*) FROM stock_doc WHERE order_id={orderId} AND status='DRAFT' AND type<>'IN'");   // phiếu nhập nháp ghi số đơn không phải phiếu cấp
        // phiếu cấp nháp chưa trừ tồn nên chưa tính vào %: nói rõ phiếu nào, của tổ nào đang chờ – không chỉ "Đã cấp 0%"
        var wait = Db.Query(c, @"SELECT d.id,d.doc_no,COALESCE(p.name,'') FROM stock_doc d LEFT JOIN place p ON p.id=d.issue_place_id
                                 WHERE d.order_id=$o AND d.status='DRAFT' AND d.type='OUT' AND d.scope IS NOT NULL ORDER BY d.id",
            r => (id: r.GetInt64(0), no: r.GetString(1), place: r.GetString(2)), null, ("$o", orderId));
        var pctText = issued > 0 && pct == 0 ? "Đã cấp dưới 0,1%" : $"Đã cấp {AuditLog.N(pct)}%";
        var waitText = wait.Count == 0 ? (draftDocs > 0 ? $"{draftDocs} phiếu nháp" : "")
            : string.Join(", ", wait.Take(2).Select(w => w.no + (w.place.Length > 0 ? $" ({w.place})" : ""))) + (wait.Count > 2 ? $" và {wait.Count - 2} phiếu khác" : "") + " chờ xác nhận xuất";
        list.Add(ordered == 0 ? new("Cấp phát", "todo", "")
            : pct >= 100 && draftDocs == 0 ? new("Cấp phát", "done", "Đã cấp 100% số lượng")
            : new("Cấp phát", issued + drafts == 0 && wait.Count == 0 ? "todo" : "active",
                issued == 0 && wait.Count > 0 ? "Chưa xuất kho: " + waitText : pctText + (waitText.Length > 0 ? " · " + waitText : ""),
                wait.Count > 0 ? "issue-draft" : "issue", wait.Count > 0 ? wait[0].id : null));
        var settle = issue.Settlement(orderId);
        var dư = settle.Where(s => s.Due > 0).ToList(); var thiếu = settle.Where(s => s.Due < 0).ToList();
        list.Add(settle.Count == 0 ? new("Cân đối", "todo", "")
            : dư.Count + thiếu.Count == 0 ? new("Cân đối", "done", "Mọi nơi nhận cân đối")
            : new("Cân đối", thiếu.Count > 0 ? "bad" : "warn", $"{dư.Select(s => s.Place).Distinct().Count()} nơi dư · {thiếu.Select(s => s.Place).Distinct().Count()} nơi thiếu", "settle"));
        var ready = list.Take(5).All(s => s.State == "done");
        var fgLeft = ready && !closed ? FgOpenWork(orderId) : new();
        if (fgLeft.Count > 0) ready = false;   // thành phẩm còn đang làm / chưa xuất: chưa đến lúc đóng đơn
        list.Add(closed ? new("Quyết toán", "done", "Đã quyết toán") : ready ? new("Quyết toán", "active", "Sẵn sàng quyết toán", "settle")
            : fgLeft.Count > 0 ? new("Quyết toán", "todo", "Chờ kho thành phẩm: " + fgLeft[0] + (fgLeft.Count > 1 ? " …" : ""))
            : new("Quyết toán", "todo", "Chờ cấp đủ và cân đối"));
        list.Add(closed ? new("Đóng đơn", "done", "Đã đóng") : new("Đóng đơn", ready ? "active" : "todo", ready ? "Có thể đóng đơn" : "", ready ? "close" : null));
        return list;
    }
}
