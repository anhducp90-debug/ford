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

    ConfigPreview? _pv; long? _prod; string _title = "", _note = "";

    protected override Control Build()
    {
        var installed = X.Config.Installed();
        return Ui.Col(
            InstallCard(),
            Ui.Card("Gói đã cài", installed.Count == 0 ? Ui.Hint("Chưa cài gói nào.") :
                Ui.List(installed, new (string, Func<InstalledConfig, string>, bool)[]
                {
                    ("Gói (khách hàng/mã hàng)", i => i.ConfigId, false), ("Phiên bản", i => i.Version.ToString(), true), ("Tên gói", i => i.Title, false),
                    ("Cài lúc", i => Ui.DT(i.InstalledAt), false), ("Kết quả", i => i.Summary, false), ("Khóa ký", i => i.KeyId, false)
                }, maxHeight: 300)),
            Edition.IsAdmin ? ExportCard() : null);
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
                Ui.Hint("Chọn tệp gói nhận từ nhà cung cấp. Phần mềm kiểm tra chữ ký (gói bị sửa hoặc không do nhà cung cấp phát hành sẽ bị từ chối), hiện các thay đổi để xem trước, tự sao lưu dữ liệu rồi mới cài."));
        var d = _pv.Data;
        Control? Section(string title, List<string> items, string kind, bool open) => items.Count == 0 ? null :
            new Expander { Header = $"{title} ({items.Count})", IsExpanded = open, Content = new TextBlock { Text = string.Join("\n", items.Select(x => "• " + x)), TextWrapping = Avalonia.Media.TextWrapping.Wrap, Foreground = kind == "bad" ? Ui.Bad : kind == "muted" ? Ui.Muted : Ui.Ink } };
        var status = _pv.Errors.Count > 0 ? Ui.Banner($"Không cài được: {_pv.Errors.Count} xung đột với dữ liệu hiện có (xem bên dưới).", "bad")
            : _pv.SameAsInstalled ? Ui.Banner("Gói này đã được cài, dữ liệu không có gì khác.", "ok")
            : Ui.Banner($"Sẵn sàng cài: thêm {_pv.Adds.Count}, cập nhật {_pv.Updates.Count}, giữ nguyên {_pv.Unchanged.Count}.", "ok");
        return Ui.Card($"Gói {d.Id} – phiên bản {d.Version}",
            Ui.Row(pick, Ui.Btn("Hủy", () => { _pv = null; Reload(); })),
            Ui.Row(Ui.Chip(d.Title, "muted"), Ui.Chip($"Phát hành {Ui.DT(d.CreatedAt)}", "muted"), Ui.Chip($"Khóa ký {_pv.KeyId}", "ok"),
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
                _pv = null; Reload();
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
                Ui.Row(Ui.Label("Mã hàng", true), Ui.Combo(prods, _prod, 380, v => { _prod = v; Reload(); }), Ui.Label("Phiên bản"), ver),
                Ui.Row(Ui.Label("Tên gói"), title, Ui.Label("Ghi chú"), note),
                Ui.Row(Ui.BtnAsync("Xuất gói…", async () =>
                {
                    var p = _prod ?? throw new BusinessException("Chọn mã hàng.");
                    if (!int.TryParse(ver.Text, out var v) || v < 1) throw new BusinessException("Phiên bản phải là số nguyên ≥ 1.");
                    var key = KeyPath is string kp && File.Exists(kp) ? kp : await PickKey();
                    if (key is null) return;
                    var code = X.Q.Products().First(x => x.Id == p);
                    var outPath = await Ui.SavePath("Lưu gói cấu hình", $"{code.CustomerCode}_{code.Code}_v{v}", ConfigService.FileExt, "Gói cấu hình");
                    if (outPath is null) return;
                    ExportTo(p, v, key, outPath);
                }, primary: true)),
                Ui.Hint("Gói gồm khách hàng, NPL dùng trong BOM, lưới size, mã hàng, chủng loại và phiên bản mới nhất của mọi BOM (kèm ngày hiệu lực). " +
                        "Tệp khóa ký là khóa riêng của nhà cung cấp – không gửi cho khách hàng; người khác không tạo được gói cài vào ứng dụng."))
        };
    }

    /// <summary>Đường dẫn tệp khóa ký đã chọn (chỉ nhớ đường dẫn, không lưu nội dung khóa vào dữ liệu).</summary>
    static string? KeyPath
    {
        get => Db.Scalar(X.C, "SELECT value FROM app_setting WHERE key='cfg_key_path'") as string;
        set => Db.Exec(X.C, "INSERT INTO app_setting(key,value) VALUES('cfg_key_path',$v) ON CONFLICT(key) DO UPDATE SET value=$v", null, ("$v", value));
    }

    public void ExportTo(long productId, int version, string keyPath, string outPath)
    {
        var bytes = X.Config.Export(productId, _title, string.IsNullOrWhiteSpace(_note) ? null : _note.Trim(), File.ReadAllText(keyPath), version);
        File.WriteAllBytes(outPath, bytes);
        App.Main.Status($"Đã xuất gói phiên bản {version}: {outPath}", "ok");
        Reload();
    }
}
