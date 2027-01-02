using Microsoft.Data.Sqlite;
using QuanLyNPL.Data;

namespace QuanLyNPL.App;

/// <summary>Kết nối dữ liệu và các dịch vụ nghiệp vụ dùng chung trong ứng dụng (một người dùng, một tệp SQLite).</summary>
public sealed class Ctx
{
    public string DataDir { get; }
    public string DbPath { get; }
    public SqliteConnection C { get; }
    public CatalogRepository Cat { get; }
    public BomRepository Bom { get; }
    public OrderService Orders { get; }
    public StockService Stock { get; }
    public IssueService Issue { get; }
    public TransferService Transfer { get; }
    public StockCountService Count { get; }
    public ReportService Reports { get; }
    public OrderAdjustmentService Adjust { get; }
    public Queries Q { get; }
    public PinService Pin { get; }
    public BackupService Backup { get; }
    public PlaceService Places { get; }
    public CompanyInfo Company { get; }
    public WorkflowService Flow { get; }
    public ConfigService Config { get; }
    public DeleteService Delete { get; }
    public WarehouseInfoService Wh { get; }
    public OrderPulseService Pulse { get; }
    public DashboardService Dash { get; }
    public FinishedGoodsService Fg { get; }
    public FgReportService FgRep { get; }
    public FgPackPlanner FgPlan { get; }
    public DeliveryService Dlv { get; }
    public PhoneService Phone { get; }
    public BomApplyService BomApply { get; }
    /// <summary>Khóa dữ liệu theo máy (bản Khách hàng / Lite); null = dữ liệu không mã hóa (bản Quản trị, kiểm thử).</summary>
    public DataVault? Vault { get; }
    /// <summary>Thông báo sau khi mã hóa dữ liệu cũ (hiện một lần khi mở).</summary>
    public List<string> StartupNotes { get; } = new();

    /// <summary>
    /// Sau khi đổi bản / cài gói tính năng: bản Khách hàng có Kho TP mà không có Kho NPL thì kho thành phẩm chạy độc lập
    /// (nhập theo số lượng đơn như bản Lite, không cần NPL đã cấp).
    /// </summary>
    public void RefreshFeatures()
    {
        Fg.Standalone = Edition.IsLite || (Features.Enforced && !Features.Has(Features.Npl) && Features.Has(Features.Tp));
        Edition.ApplyRights();
    }

    public static string DefaultDataDir() =>
        Environment.GetEnvironmentVariable("QLNPL_DATA_DIR") is { Length: > 0 } d ? d
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Edition.DataFolder);

    /// <summary>Bản Khách hàng và bản Lite mã hóa dữ liệu theo máy (bản Quản trị của nhà cung cấp giữ như cũ).</summary>
    public static bool EncryptData => !Edition.IsAdmin;

    public Ctx(string dataDir, DataVault? vault = null)
    {
        DataDir = dataDir;
        Directory.CreateDirectory(dataDir);
        DataVault.Hide(dataDir);
        DbPath = Path.Combine(dataDir, "data.db");
        Vault = vault;
        C = Db.Open(DbPath, vault?.Key);
        Cat = new(C); Bom = new(C); Orders = new(C); Stock = new(C);
        Issue = new(C, Orders, Stock); Transfer = new(C, Stock); Count = new(C, Stock);
        Reports = new(C, Orders, Stock); Adjust = new(C, Orders, Stock);
        Q = new(C); Pin = new(C); Backup = new(C); Places = new(C); Company = new(C);
        Flow = new(C, Orders, Stock, Issue);
        Config = new(C); Delete = new(C); Wh = new(C); Dash = new(C, Stock); Pulse = new(C, Orders, Stock, Issue, Reports);
        Fg = new(C, Orders, Issue) { Standalone = Edition.IsLite };
        FgRep = new(C, Fg); FgPlan = new(C, Fg); Dlv = new(C, Orders, FgRep);
        Phone = new(C, Stock, Issue, Count, Fg, Places); BomApply = new(C, Orders, Stock, Issue);
        Features.Load(C);
        RefreshFeatures();
        if (vault is not null)
        {
            var migrated = vault.MigrationNotes.Count > 0;
            if (migrated && Company.ExternalBackupDir is { Length: > 0 } ext && Directory.Exists(ext))
            {   // bản sao lưu cũ (chưa mã hóa) ở thư mục sao lưu ngoài cũng mã hóa luôn
                var n = vault.EncryptFolder(ext);
                if (n > 0) vault.MigrationNotes.Add($"Đã mã hóa {n} bản sao lưu ở thư mục sao lưu ngoài.");
            }
            StartupNotes.AddRange(vault.MigrationNotes);
            if (vault.MigrationNotes.Any(x => x.StartsWith("Đã mã hóa dữ liệu")))
                StartupNotes.Add("Các bản sao lưu đã chép ra USB / máy khác TRƯỚC khi cập nhật vẫn chưa mã hóa – hãy tự xóa các bản đó.");
        }
    }

    public string BackupDir => Path.Combine(DataDir, "backups");

    /// <summary>Thời điểm bản sao lưu gần nhất (tự động hoặc thủ công trong thư mục sao lưu).</summary>
    public DateTime? LastBackup => Directory.Exists(BackupDir) ? Directory.GetFiles(BackupDir, "*.db").Select(File.GetLastWriteTime).DefaultIfEmpty().Max() is var t && t != default ? t : null : null;

    DateTime _backupDay = DateTime.Today;

    /// <summary>Tự sao lưu mỗi ngày một bản khi mở phần mềm; giữ 14 bản gần nhất.</summary>
    public void AutoBackup(DateTime? now = null)
    {
        var t = now ?? DateTime.Now;
        _backupDay = t.Date;
        try
        {
            Directory.CreateDirectory(BackupDir);
            var today = Path.Combine(BackupDir, $"TuDong_{t:yyyy-MM-dd}.db");
            if (!File.Exists(today)) Backup.Backup(today);
            foreach (var old in Directory.GetFiles(BackupDir, "TuDong_*.db").OrderByDescending(f => f).Skip(14)) File.Delete(old);
            DeleteJunk(BackupDir);
        }
        catch (Exception ex) { Log.Error("AutoBackup", ex); }
        TryExternalBackup();
    }

    /// <summary>
    /// Máy kho để phần mềm chạy liên tục qua đêm: sang ngày mới thì tự sao lưu như lúc mở máy (trước 12/2026 chỉ sao lưu khi mở –
    /// không tắt phần mềm là không có bản sao lưu mới). Trả về true nếu đã chạy sao lưu.
    /// </summary>
    public bool DailyBackup(DateTime? now = null)
    {
        var t = now ?? DateTime.Now;
        if (t.Date == _backupDay) return false;
        AutoBackup(t);
        return true;
    }

    /// <summary>
    /// Sao lưu ra thư mục ngoài (USB / ổ mạng / OneDrive) – bảo vệ khi hỏng ổ đĩa máy kho. Giữ 30 bản gần nhất.
    /// Trả về đường dẫn tệp đã ghi; lỗi (chưa chọn thư mục, rút USB…) ném BusinessException.
    /// </summary>
    public string ExternalBackup()
    {
        var dir = Company.ExternalBackupDir;
        if (dir.Length == 0) throw new BusinessException("Chưa chọn thư mục sao lưu ra ngoài (Hệ thống › Sao lưu / Phục hồi).");
        if (!Directory.Exists(dir)) throw new BusinessException($"Không thấy thư mục sao lưu ngoài {dir} (USB chưa cắm / ổ mạng chưa kết nối?).");
        var path = Path.Combine(dir, $"QuanLyNPL_{DateTime.Now:yyyy-MM-dd_HHmm}.db");
        Backup.Backup(path);
        Company.ExternalBackupAt = DateTime.Now;
        foreach (var old in Directory.GetFiles(dir, "QuanLyNPL_*.db").OrderByDescending(f => f).Skip(30)) File.Delete(old);
        DeleteJunk(dir);
        return path;
    }

    /// <summary>Xóa tệp phụ (-wal / -shm của tệp tạm) các bản trước 2.22 để lại sau mỗi lần sao lưu.</summary>
    static void DeleteJunk(string dir)
    {
        foreach (var f in Directory.GetFiles(dir, "*.db.tmp-*"))
            try { File.Delete(f); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Sao lưu ra ngoài khi mở / đóng phần mềm (bỏ qua lặng lẽ nếu chưa chọn thư mục hoặc USB không cắm).</summary>
    public void TryExternalBackup()
    {
        try { if (Company.ExternalBackupDir.Length > 0 && Directory.Exists(Company.ExternalBackupDir)) ExternalBackup(); }
        catch (Exception ex) { Log.Error("ExternalBackup", ex); }
    }
}
