using Avalonia.Controls;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

/// <summary>
/// Gói cấu hình mã hàng: CÀI gói đã mua (kiểm tra chữ ký, xem trước thay đổi, sao lưu rồi cài) và XUẤT gói (nhà cung cấp, cần khóa ký).
/// </summary>
public sealed class ConfigScreen : Screen
{
    public override string Title => "Gói cấu hình mã hàng";
    public override string Subtitle => "Mỗi gói chứa đủ dữ liệu để ứng dụng chạy với một mã hàng: khách hàng, NPL, lưới size, mã hàng, chủng loại và mọi BOM. Gói có phiên bản; cài gói = ghi đè mục đã có nhưng khác thông số, ghi thêm mục chưa có (BOM khác thì thêm phiên bản mới, giữ lịch sử).";

    ConfigPreview? _pv; long? _prod; string _title = "", _note = "", _newCode = "", _newLabel = ""; string? _machine; bool _trial;

    protected override Control Build()
    {
        var installed = X.Config.Installed();
        var trial = X.Config.InstalledTrial;
        return Ui.Col(
            Edition.IsAdmin ? null : Ui.Banner(trial is null
                ? "Bản Khách hàng: khai báo khách hàng, NPL, lưới size, mã hàng, chủng loại và BOM chỉ nhận từ gói cấu hình. Mỗi khách hàng được dùng thử 1 gói cho 1 mã hàng đơn giản – gửi Mã máy bên dưới cho nhà cung cấp."
                : $"Đang dùng thử mã hàng {trial}. Mỗi khách hàng được dùng thử 1 gói – liên hệ nhà cung cấp để mua gói chính thức cho các mã hàng khác.", trial is null ? "info" : "warn"),
            MachineCard(),
            InstallCard(),
            Ui.Card("Gói đã cài", installed.Count == 0 ? Ui.Hint("Chưa cài gói nào.") :
                Ui.List(installed, new (string, Func<InstalledConfig, string>, bool)[]
                {
                    ("Gói (khách hàng/mã hàng)", i => i.ConfigId, false), ("Phiên bản", i => i.Version.ToString(), true), ("Tên gói", i => i.Title, false),
                    ("Cài lúc", i => Ui.DT(i.InstalledAt), false), ("Kết quả", i => i.Summary, false), ("Khóa ký", i => i.KeyId, false),
                    ("Cấp cho máy", i => i.Machine is null ? "(không gắn máy)" : MachineIdentity.ShortOf(i.Machine) + (i.Machine == MachineIdentity.Current.Fp ? " – máy này" : " – MÁY KHÁC"), false)
                }, maxHeight: 300)),
            Edition.IsAdmin ? ExportCard() : null);
    }

    /// <summary>Mã máy của máy đang chạy: khách gửi cho nhà cung cấp để nhận gói cấp riêng cho máy này.</summary>
    Control MachineCard()
    {
        var me = MachineIdentity.Current;
        var box = new TextBox { Text = me.Code, IsReadOnly = true, FontFamily = new Avalonia.Media.FontFamily("Consolas, Menlo, monospace"), FontSize = 14, MinWidth = 300, MaxWidth = 720, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        return Ui.Card("Mã máy của máy này",
            MachineLock.ViewOnly ? Ui.Banner("CHỈ XEM – " + MachineLock.Reason, "bad") : null,
            Ui.Row(box, Ui.BtnAsync("Sao chép mã máy", async () =>
            {
                if (TopLevel.GetTopLevel(this)?.Clipboard is { } cb) await cb.SetTextAsync(me.Code);
                App.Main.Status("Đã sao chép mã máy – dán vào Zalo / email gửi nhà cung cấp.", "ok");
            }, primary: !Edition.IsAdmin)),
            Ui.Hint($"Dấu máy {me.Short}. Mỗi gói cấu hình chỉ cài được trên đúng một máy: gửi mã này cho nhà cung cấp để nhận gói cho máy này. " +
                    "Cài lại Windows hoặc thay ổ cứng chứa Windows thì mã máy đổi – cần xin gói mới. Phiếu và báo cáo PDF in kèm dấu máy ở chân trang."));
    }

    Control InstallCard()
    {
        var pick = Ui.BtnAsync(_pv is null ? "Chọn gói cấu hình (.qlnpl)…" : "Chọn gói khác…", async () =>
        {
            var path = await Ui.OpenPath("Chọn gói cấu hình mã hàng", ConfigService.FileExt, "Gói cấu hình");
            if (path is null) return;
            LoadPackage(path);
        }, primary: _pv is null);
        if (_pv is null)
            return Ui.Card("Cài gói cấu hình", Ui.Row(pick),
                Ui.Hint("Chọn tệp gói nhận từ nhà cung cấp. Phần mềm kiểm tra gói có cấp cho máy này không và chữ ký (gói bị sửa, của máy khác hoặc không do nhà cung cấp phát hành sẽ bị từ chối), hiện các thay đổi để xem trước, tự sao lưu dữ liệu rồi mới cài."));
        var d = _pv.Data;
        Control? Section(string title, List<string> items, string kind, bool open) => items.Count == 0 ? null :
            new Expander { Header = $"{title} ({items.Count})", IsExpanded = open, Content = new TextBlock { Text = string.Join("\n", items.Select(x => "• " + x)), TextWrapping = Avalonia.Media.TextWrapping.Wrap, Foreground = kind == "bad" ? Ui.Bad : kind == "muted" ? Ui.Muted : Ui.Ink } };
        var status = _pv.Errors.Count > 0 ? Ui.Banner($"Không cài được: {_pv.Errors.Count} xung đột với dữ liệu hiện có (xem bên dưới).", "bad")
            : _pv.SameAsInstalled ? Ui.Banner("Gói này đã được cài, dữ liệu không có gì khác.", "ok")
            : Ui.Banner($"Sẵn sàng cài: thêm {_pv.Adds.Count}, cập nhật {_pv.Updates.Count}, giữ nguyên {_pv.Unchanged.Count}.", "ok");
        return Ui.Card($"Gói {d.Id} – phiên bản {d.Version}",
            Ui.Row(pick, Ui.Btn("Hủy", () => { _pv = null; Reload(); })),
            Ui.Row(Ui.Chip(d.Title, "muted"), Ui.Chip($"Phát hành {Ui.DT(d.CreatedAt)}", "muted"), Ui.Chip($"Khóa ký {_pv.KeyId}", "ok"), d.Trial ? Ui.Chip("Gói dùng thử", "warn") : null,
                Ui.Chip(d.Machine is null ? "Không gắn máy" : $"Cấp cho máy này ({MachineIdentity.ShortOf(d.Machine)})", d.Machine is null ? "warn" : "ok"),
                Ui.Chip(_pv.InstalledVersion is int iv ? $"Đang cài phiên bản {iv}" : "Chưa cài gói này", "muted")),
            string.IsNullOrWhiteSpace(d.Note) ? null : Ui.Hint(d.Note),
            Ui.Hint($"Khách hàng {d.CustomerCode} · mã hàng {d.ProductCode} – {d.ProductName} · lưới size {d.GridCode} ({d.GridItems.Count} size) · {d.Variants.Count} chủng loại · {d.Materials.Count} NPL · {d.Boms.Count} BOM"),
            status,
            Section("Xung đột – phải xử lý trước khi cài", _pv.Errors, "bad", true),
            Section("Ghi thêm", _pv.Adds, "ink", true),
            Section("Ghi đè (khác thông số)", _pv.Updates, "ink", true),
            Section("Lưu ý", _pv.Notes, "muted", false),
            Section("Giữ nguyên (đã giống)", _pv.Unchanged, "muted", false),
            _pv.Errors.Count > 0 ? null : Ui.Row(Ui.BtnAsync(_pv.SameAsInstalled ? "Cài lại" : "Cài gói", async () =>
            {
                var msg = $"Cài gói {d.Id} phiên bản {d.Version}?\nThêm {_pv.Adds.Count} mục, ghi đè {_pv.Updates.Count} mục. Dữ liệu được sao lưu trước khi cài.";
                if (_pv.InstalledVersion is int old && d.Version < old) msg += $"\n\nLƯU Ý: đang cài phiên bản {old}, gói này cũ hơn.";
                if (!await Dialog.Confirm("Cài gói cấu hình", msg, "Cài gói")) return;
                Directory.CreateDirectory(X.BackupDir);
                X.Backup.Backup(Path.Combine(X.BackupDir, $"TruocCaiCauHinh_{DateTime.Now:yyyy-MM-dd_HHmmss}.db"));
                var done = X.Config.Apply(_pv);
                _pv = null; Reload(); App.Main.RefreshMachineLock();
                App.Main.Status($"Đã cài gói {done.Data.Id} phiên bản {done.Data.Version}: thêm {done.Adds.Count}, cập nhật {done.Updates.Count}.", "ok");
            }, primary: true)));
    }

    /// <summary>Đọc và kiểm tra gói (dùng cả cho kiểm thử tự động).</summary>
    public void LoadPackage(string path, IEnumerable<string>? trusted = null)
    {
        try { _pv = X.Config.Preview(File.ReadAllBytes(path), trusted); }
        catch (BusinessException ex) { _pv = null; Reload(); Ui.ShowError(ex); return; }
        Reload();
    }

    Control ExportCard()
    {
        var prods = Opts.Products();
        if (_prod is null || prods.All(p => p.Value != _prod)) _prod = prods.FirstOrDefault()?.Value;
        var ver = Ui.Input(70, null, _prod is long pid ? X.Config.NextVersion(pid).ToString() : "");
        var title = Ui.Input(320, "Tên gói (để trống = mã + tên mã hàng)", _title); title.TextChanged += (_, _) => _title = title.Text ?? "";
        var note = Ui.Input(420, "Ghi chú phát hành (vd. đổi định mức khóa)", _note); note.TextChanged += (_, _) => _note = note.Text ?? "";
        var keyPath = KeyPath;
        var machines = X.Config.Machines();
        if (_machine is not null && machines.All(m => m.Code != _machine)) _machine = null;
        _machine ??= machines.FirstOrDefault()?.Code;
        var mOpts = machines.Select(m => new Opt<string>($"{m.Label} · máy {m.Short}", m.Code)).ToList();
        var newCode = Ui.Input(460, "Dán mã máy khách gửi (56 ký tự)", _newCode); newCode.TextChanged += (_, _) => _newCode = newCode.Text ?? "";
        var newLabel = Ui.Input(240, "Tên gợi nhớ (vd. 307 – máy kho)", _newLabel); newLabel.TextChanged += (_, _) => _newLabel = newLabel.Text ?? "";
        async Task<string?> PickKey()
        {
            var k = await Ui.OpenPath("Chọn tệp khóa ký (khóa riêng)", "pem", "Khóa ký PEM");
            if (k is not null) KeyPath = k;
            return k;
        }
        return new Expander
        {
            Header = "Xuất gói cấu hình (bản Quản trị – cần tệp khóa ký)", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch, IsExpanded = true,
            Content = Ui.Col(
                Ui.Row(Ui.Label("Tệp khóa ký"), Ui.Text(keyPath is not null && File.Exists(keyPath) ? keyPath : "(chưa chọn – hoặc không thấy tệp, vd. USB chưa cắm)", keyPath is not null && File.Exists(keyPath) ? null : Ui.Warn),
                    Ui.BtnAsync("Chọn / đổi tệp khóa…", async () => { if (await PickKey() is not null) Reload(); })),
                Ui.Row(Ui.Label("Cấp cho máy", true), machines.Count == 0 ? Ui.Text("(chưa có máy – thêm bên dưới)", Ui.Warn) : Ui.Combo(mOpts, _machine, 380, v => { _machine = v; Reload(); }),
                    _machine is null ? null : Ui.Btn("Xóa máy khỏi danh sách", () => { X.Config.DeleteMachine(_machine); _machine = null; Reload(); })),
                Ui.Row(Ui.Label("Thêm máy"), newCode, newLabel, Ui.Btn("Lưu máy", () =>
                {
                    var m = X.Config.SaveMachine(_newCode, _newLabel);
                    _machine = m.Code; _newCode = ""; _newLabel = "";
                    App.Main.Status($"Đã lưu máy {m.Label} (dấu máy {m.Short}).", "ok"); Reload();
                })),
                Ui.Row(Ui.Label("Mã hàng", true), Ui.Combo(prods, _prod, 380, v => { _prod = v; Reload(); }), Ui.Label("Phiên bản"), ver),
                Ui.Row(Ui.Label("Tên gói"), title, Ui.Label("Ghi chú"), note),
                Ui.Row(TrialBox()),
                Ui.Row(Ui.BtnAsync(_trial ? "Xuất gói dùng thử…" : "Xuất gói…", async () =>
                {
                    var p = _prod ?? throw new BusinessException("Chọn mã hàng.");
                    var mc = X.Config.Machines().FirstOrDefault(m => m.Code == _machine) ?? throw new BusinessException("Chọn máy được cấp gói (mỗi gói chỉ dùng cho một máy). Chưa có thì dán mã máy khách gửi và bấm Lưu máy.");
                    if (!int.TryParse(ver.Text, out var v) || v < 1) throw new BusinessException("Phiên bản phải là số nguyên ≥ 1.");
                    var key = KeyPath is string kp && File.Exists(kp) ? kp : await PickKey();
                    if (key is null) return;
                    var code = X.Q.Products().First(x => x.Id == p);
                    var outPath = await Ui.SavePath("Lưu gói cấu hình", $"{(_trial ? "DungThu_" : "")}{code.CustomerCode}_{code.Code}_v{v}_{SafeName(mc.Label)}_{mc.Short}", ConfigService.FileExt, "Gói cấu hình");
                    if (outPath is null) return;
                    ExportTo(p, v, key, outPath, mc.Code);
                }, primary: true)),
                Ui.Hint("Mỗi gói chỉ cài được trên máy được chọn: dấu máy nằm trong nội dung đã ký và gói được mã hóa riêng cho máy đó (máy khác không mở được). " +
                        "Gói gồm khách hàng, NPL dùng trong BOM, lưới size, mã hàng, chủng loại và phiên bản mới nhất của mọi BOM (kèm ngày hiệu lực). " +
                        "Tệp khóa ký là khóa riêng của nhà cung cấp – không gửi cho khách hàng; người khác không tạo được gói cài vào ứng dụng."))
        };
    }

    /// <summary>Đường dẫn tệp khóa ký đã chọn (chỉ nhớ đường dẫn, không lưu nội dung khóa vào dữ liệu).</summary>
    static string? KeyPath
    {
        get => Db.Scalar(X.C, "SELECT value FROM app_setting WHERE key='cfg_key_path'") as string;
        set => Db.Exec(X.C, "INSERT INTO app_setting(key,value) VALUES('cfg_key_path',$v) ON CONFLICT(key) DO UPDATE SET value=$v", null, ("$v", value));
    }

    static string SafeName(string s) => string.Concat(s.Select(ch => char.IsLetterOrDigit(ch) ? ch : '-')).Trim('-') is { Length: > 0 } x ? (x.Length > 30 ? x[..30] : x) : "may";

    Control TrialBox()
    {
        var cb = new CheckBox { IsChecked = _trial, Content = $"Gói dùng thử – 1 mã hàng đơn giản cho mỗi khách hàng (≤ {TrialLimits.MaxVariants} chủng loại, ≤ {TrialLimits.MaxMaterials} NPL, ≤ {TrialLimits.MaxSizes} size; mỗi khách hàng / máy chỉ được 1 gói)" };
        cb.IsCheckedChanged += (_, _) => { _trial = cb.IsChecked == true; Reload(); };
        return cb;
    }

    public void ExportTo(long productId, int version, string keyPath, string outPath, string machineCode, bool? trial = null)
    {
        if (trial is bool t) _trial = t;
        var bytes = X.Config.Export(productId, _title, string.IsNullOrWhiteSpace(_note) ? null : _note.Trim(), File.ReadAllText(keyPath), version, machineCode, _trial);
        File.WriteAllBytes(outPath, bytes);
        App.Main.Status($"Đã xuất gói phiên bản {version} cho máy {MachineIdentity.ShortOf(MachineIdentity.ParseCode(machineCode).fp)}: {outPath}", "ok");
        Reload();
    }
}
