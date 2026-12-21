using Avalonia.Controls;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

/// <summary>
/// Gói cấu hình mã hàng và gói tính năng: CÀI gói đã mua (kiểm tra máy, chữ ký, xem trước, sao lưu rồi cài) và XUẤT gói (bản Quản trị, cần khóa ký):
/// gói một / nhiều mã hàng, gói theo khách hàng, gói tính năng (Core, Kho NPL, Kho thành phẩm; vĩnh viễn hoặc có hạn).
/// </summary>
public sealed class ConfigScreen : Screen
{
    public override string Title => "Gói cấu hình mã hàng";
    public override string Subtitle => "Gói cấu hình chứa dữ liệu để chạy mã hàng: khách hàng, NPL, lưới size, mã hàng, chủng loại, BOM – một mã, nhiều mã hoặc cả khách hàng trong một tệp. " +
        "Gói tính năng mở các phần của ứng dụng: Core, Kho NPL, Kho thành phẩm. Mọi gói ký bằng khóa nhà cung cấp và chỉ cài được trên máy được cấp.";

    ConfigPreview? _pv; BundlePreview? _bpv; FeatureLicense? _fpv; byte[]? _fFile; IEnumerable<string>? _trusted;
    long? _prod; string _title = "", _note = "", _newCode = "", _newLabel = ""; string? _machine; bool _trial;
    string _mode = "prod"; long? _cust; readonly HashSet<long> _sel = new();
    readonly Dictionary<string, (bool on, DateTime? until)> _grant = new() { [Features.Core] = (true, null), [Features.Npl] = (true, null), [Features.Tp] = (true, null) };
    string _fTitle = "";

    protected override Control Build()
    {
        var installed = X.Config.Installed();
        var trial = X.Config.InstalledTrial;
        return Ui.Col(
            Edition.IsAdmin ? null : Ui.Banner(trial is null
                ? (Edition.CanDeclare
                    ? $"Đã có gói tính năng: tự khai báo khách hàng, mã hàng, chủng loại, lưới size{(Edition.CanDeclareNpl ? ", NPL và BOM" : "")} trên máy này, hoặc cài gói cấu hình của nhà cung cấp."
                    : "Bản Khách hàng: khai báo khách hàng, NPL, lưới size, mã hàng, chủng loại và BOM nhận từ gói cấu hình, hoặc tự khai báo khi có gói tính năng. Gửi Mã máy bên dưới cho nhà cung cấp.")
                : $"Đang dùng thử mã hàng {trial}. Mỗi khách hàng được dùng thử 1 gói – liên hệ nhà cung cấp để mua gói chính thức cho các mã hàng khác.", trial is null ? "info" : "warn"),
            MachineCard(),
            Edition.IsAdmin ? null : FeatureCard(),
            InstallCard(),
            Ui.Card("Gói cấu hình đã cài", installed.Count == 0 ? Ui.Hint("Chưa cài gói nào.") :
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
            Ui.Hint($"Dấu máy {me.Short}. Mỗi gói (cấu hình, tính năng) chỉ cài được trên đúng một máy: gửi mã này cho nhà cung cấp để nhận gói cho máy này. " +
                    "Cài lại Windows hoặc thay ổ cứng chứa Windows thì mã máy đổi – cần xin gói mới. Phiếu và báo cáo PDF in kèm dấu máy ở chân trang."));
    }

    /// <summary>Tình trạng gói tính năng trên máy này (bản Khách hàng).</summary>
    Control FeatureCard()
    {
        var lic = Features.Current;
        var rows = Features.States();
        return Ui.Card("Tính năng được cấp phép",
            lic is null ? Ui.Banner("Chưa cài gói tính năng: mọi màn hình chỉ xem. Gửi Mã máy cho nhà cung cấp để nhận gói tính năng.", "warn") : null,
            Ui.List(rows, new (string, Func<FeatureState, string>, bool)[]
            {
                ("Tính năng", f => f.Name, false), ("Gồm", f => Features.All.First(a => a.Code == f.Code).Scope, false),
                ("Tình trạng", f => f.Text, false), ("Dùng được", f => Features.Has(f.Code) ? "Có" : "Không – chỉ xem", false)
            }, maxHeight: 200, key: "features"),
            lic is null ? null : Ui.Hint($"Gói tính năng số {lic.Serial} · {lic.Title} · phát hành {Ui.DT(lic.CreatedAt)}. Tính năng chưa cấp / hết hạn vẫn hiện trên menu (mờ), mở được màn hình để xem nhưng không lập / sửa chứng từ."));
    }

    Control InstallCard()
    {
        var pick = Ui.BtnAsync(_pv is null && _bpv is null && _fpv is null ? "Chọn gói cấu hình (.qlnpl)…" : "Chọn gói khác…", async () =>
        {
            var path = await Ui.OpenPath("Chọn gói cấu hình / gói tính năng", ConfigService.FileExt, "Gói cấu hình");
            if (path is null) return;
            LoadPackage(path);
        }, primary: _pv is null && _bpv is null && _fpv is null);
        var cancel = Ui.Btn("Hủy", () => { _pv = null; _bpv = null; _fpv = null; _fFile = null; Reload(); });
        if (_fpv is { } f) return FeaturePreview(f, pick, cancel);
        if (_bpv is { } b) return BundleView(b, pick, cancel);
        if (_pv is null)
            return Ui.Card("Cài gói", Ui.Row(pick),
                Ui.Hint("Chọn tệp gói nhận từ nhà cung cấp (gói một mã hàng, nhiều mã hàng / khách hàng, hoặc gói tính năng). Phần mềm kiểm tra gói có cấp cho máy này không và chữ ký " +
                        "(gói bị sửa, của máy khác hoặc không do nhà cung cấp phát hành sẽ bị từ chối), hiện các thay đổi để xem trước, tự sao lưu dữ liệu rồi mới cài."));
        var d = _pv.Data;
        return Ui.Card($"Gói {d.Id} – phiên bản {d.Version}",
            Ui.Row(pick, cancel),
            Ui.Row(Ui.Chip(d.Title, "muted"), Ui.Chip($"Phát hành {Ui.DT(d.CreatedAt)}", "muted"), Ui.Chip($"Khóa ký {_pv.KeyId}", "ok"), d.Trial ? Ui.Chip("Gói dùng thử", "warn") : null,
                Ui.Chip(d.Machine is null ? "Không gắn máy" : $"Cấp cho máy này ({MachineIdentity.ShortOf(d.Machine)})", d.Machine is null ? "warn" : "ok"),
                Ui.Chip(_pv.InstalledVersion is int iv ? $"Đang cài phiên bản {iv}" : "Chưa cài gói này", "muted")),
            string.IsNullOrWhiteSpace(d.Note) ? null : Ui.Hint(d.Note),
            Ui.Hint(Summary(d)),
            Status(_pv),
            Details(_pv),
            _pv.Errors.Count > 0 ? null : Ui.Row(Ui.BtnAsync(_pv.SameAsInstalled ? "Cài lại" : "Cài gói", async () =>
            {
                var msg = $"Cài gói {d.Id} phiên bản {d.Version}?\nThêm {_pv.Adds.Count} mục, ghi đè {_pv.Updates.Count} mục. Dữ liệu được sao lưu trước khi cài.";
                if (_pv.InstalledVersion is int old && d.Version < old) msg += $"\n\nLƯU Ý: đang cài phiên bản {old}, gói này cũ hơn.";
                if (!await Dialog.Confirm("Cài gói cấu hình", msg, "Cài gói")) return;
                BackupBefore();
                var done = X.Config.Apply(_pv);
                _pv = null; Reload(); App.Main.RefreshMachineLock();
                App.Main.Status($"Đã cài gói {done.Data.Id} phiên bản {done.Data.Version}: thêm {done.Adds.Count}, cập nhật {done.Updates.Count}.", "ok");
            }, primary: true)));
    }

    static string Summary(ConfigData d) =>
        $"Khách hàng {d.CustomerCode} · mã hàng {d.ProductCode} – {d.ProductName} · lưới size {d.GridCode} ({d.GridItems.Count} size) · {d.Variants.Count} chủng loại · {d.Materials.Count} NPL · {d.Boms.Count} BOM";

    static Control Status(ConfigPreview p) =>
        p.Errors.Count > 0 ? Ui.Banner($"Không cài được: {p.Errors.Count} xung đột với dữ liệu hiện có (xem bên dưới).", "bad")
        : p.SameAsInstalled ? Ui.Banner("Gói này đã được cài, dữ liệu không có gì khác.", "ok")
        : Ui.Banner($"Sẵn sàng cài: thêm {p.Adds.Count}, cập nhật {p.Updates.Count}, giữ nguyên {p.Unchanged.Count}.", "ok");

    static Control Details(ConfigPreview p)
    {
        Control? Section(string title, List<string> items, string kind, bool open) => items.Count == 0 ? null :
            new Expander { Header = $"{title} ({items.Count})", IsExpanded = open, Content = new TextBlock { Text = string.Join("\n", items.Select(x => "• " + x)), TextWrapping = Avalonia.Media.TextWrapping.Wrap, Foreground = kind == "bad" ? Ui.Bad : kind == "muted" ? Ui.Muted : Ui.Ink } };
        return Ui.Col(
            Section("Xung đột – phải xử lý trước khi cài", p.Errors, "bad", true),
            Section("Ghi thêm", p.Adds, "ink", true),
            Section("Ghi đè (khác thông số)", p.Updates, "ink", true),
            Section("Lưu ý", p.Notes, "muted", false),
            Section("Giữ nguyên (đã giống)", p.Unchanged, "muted", false));
    }

    void BackupBefore()
    {
        Directory.CreateDirectory(X.BackupDir);
        X.Backup.Backup(Path.Combine(X.BackupDir, $"TruocCaiCauHinh_{DateTime.Now:yyyy-MM-dd_HHmmss}.db"));
    }

    /// <summary>Xem trước gói nhiều mã hàng: từng mã một khung; cài tất cả hoặc không mã nào.</summary>
    Control BundleView(BundlePreview b, Control pick, Control cancel)
    {
        var bad = b.Items.Count(i => !i.CanApply);
        string State(ConfigPreview p) => !p.CanApply ? $"LỖI ({p.Errors.Count})" : p.SameAsInstalled ? "giống bản đã cài"
            : p.InstalledVersion is int iv ? $"cập nhật v{iv} → v{p.Data.Version}" : $"mới (v{p.Data.Version})";
        var list = new StackPanel { Spacing = 6 };
        foreach (var p in b.Items)
            list.Children.Add(new Expander
            {
                Header = $"{p.Data.Id} – {p.Data.ProductName} · {State(p)} · thêm {p.Adds.Count}, cập nhật {p.Updates.Count}",
                IsExpanded = !p.CanApply, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
                Content = Ui.Col(Ui.Hint(Summary(p.Data)), Details(p))
            });
        return Ui.Card($"Gói {b.Items.Count} mã hàng – {b.Bundle.Title}",
            Ui.Row(pick, cancel),
            Ui.Row(Ui.Chip($"Phát hành {Ui.DT(b.Bundle.CreatedAt)}", "muted"), Ui.Chip($"Khóa ký {b.KeyId}", "ok"),
                Ui.Chip(b.Bundle.Machine is null ? "Không gắn máy" : $"Cấp cho máy này ({MachineIdentity.ShortOf(b.Bundle.Machine)})", b.Bundle.Machine is null ? "warn" : "ok"),
                b.Bundle.CustomerCode is null ? null : Ui.Chip($"Theo khách hàng {b.Bundle.CustomerCode}", "muted")),
            string.IsNullOrWhiteSpace(b.Bundle.Note) ? null : Ui.Hint(b.Bundle.Note),
            bad > 0 ? Ui.Banner($"Không cài được: {bad} mã hàng có xung đột (mở khung mã đó để xem). Gói nhiều mã cài tất cả hoặc không mã nào.", "bad")
                : Ui.Banner($"Sẵn sàng cài {b.Items.Count} mã hàng: thêm {b.Items.Sum(i => i.Adds.Count)}, cập nhật {b.Items.Sum(i => i.Updates.Count)} mục.", "ok"),
            list,
            bad > 0 ? null : Ui.Row(Ui.BtnAsync($"Cài {b.Items.Count} mã hàng", async () =>
            {
                if (!await Dialog.Confirm("Cài gói nhiều mã hàng", $"Cài {b.Items.Count} mã hàng ({string.Join(", ", b.Items.Select(i => i.Data.ProductCode))})?\nDữ liệu được sao lưu trước khi cài; mã nào lỗi thì không cài mã nào.", "Cài gói")) return;
                BackupBefore();
                var done = X.Config.ApplyMany(b.Items);
                _bpv = null; Reload(); App.Main.RefreshMachineLock();
                App.Main.Status($"Đã cài {done.Count} mã hàng: thêm {done.Sum(d => d.Adds.Count)}, cập nhật {done.Sum(d => d.Updates.Count)}.", "ok");
            }, primary: true)));
    }

    /// <summary>Xem trước gói tính năng: các tính năng + hạn dùng, so với gói đang dùng.</summary>
    Control FeaturePreview(FeatureLicense f, Control pick, Control cancel)
    {
        var cur = Features.Current;
        var older = cur is not null && f.Serial < cur.Serial;
        var rows = Features.All.Select(a =>
        {
            var g = f.Grants.FirstOrDefault(x => x.Code == a.Code);
            var now = Features.State(a.Code);
            return (a.Name, New: g is null ? "Không có" : g.Expires is DateTime e ? $"Đến hết {e:dd/MM/yyyy}" : "Vĩnh viễn", Old: now.Text);
        }).ToList();
        return Ui.Card($"Gói tính năng số {f.Serial} – {f.Title}",
            Ui.Row(pick, cancel),
            Ui.Row(Ui.Chip($"Phát hành {Ui.DT(f.CreatedAt)}", "muted"), Ui.Chip($"Cấp cho máy này ({MachineIdentity.ShortOf(f.Machine)})", "ok"),
                Ui.Chip(cur is null ? "Chưa cài gói tính năng" : $"Đang dùng gói số {cur.Serial}", "muted")),
            string.IsNullOrWhiteSpace(f.Note) ? null : Ui.Hint(f.Note),
            older ? Ui.Banner($"Gói này (số {f.Serial}) cũ hơn gói đang dùng (số {cur!.Serial}) – không cài được.", "bad") : Ui.Banner("Gói tính năng mới thay toàn bộ gói đang dùng.", "ok"),
            Ui.List(rows, new (string, Func<(string Name, string New, string Old), string>, bool)[] { ("Tính năng", r => r.Name, false), ("Theo gói này", r => r.New, false), ("Hiện tại", r => r.Old, false) },
                maxHeight: 200, key: "fprev"),
            older ? null : Ui.Row(Ui.Btn("Cài gói tính năng", () => Ui.Try(() =>
            {
                Features.Install(X.C, _fFile!, _trusted);
                X.RefreshFeatures();
                _fpv = null; _fFile = null;
                App.Main.Go("Gói cấu hình mã hàng");   // vẽ lại menu (mục bị khóa / mở khóa)
                App.Main.Status("Đã cài gói tính năng: " + Features.Describe(f) + ".", "ok");
            }), primary: true)));
    }

    /// <summary>Đọc và kiểm tra gói (dùng cả cho kiểm thử tự động): tự nhận loại gói (một mã / nhiều mã / tính năng).</summary>
    public void LoadPackage(string path, IEnumerable<string>? trusted = null)
    {
        _pv = null; _bpv = null; _fpv = null; _fFile = null; _trusted = trusted;
        try
        {
            var bytes = File.ReadAllBytes(path);
            var fmt = ConfigService.Open(bytes, trusted).Format;
            if (fmt == Features.FormatName)
            {
                if (Edition.IsAdmin) throw new BusinessException("Bản Quản trị dùng đủ mọi tính năng – gói tính năng chỉ cài ở bản Khách hàng.");
                _fpv = Features.Verify(bytes, trusted).lic; _fFile = bytes;
            }
            else if (fmt == ConfigService.BundleFormat) _bpv = X.Config.PreviewBundle(bytes, trusted);
            else _pv = X.Config.Preview(bytes, trusted);
        }
        catch (BusinessException ex) { _pv = null; _bpv = null; _fpv = null; Reload(); Ui.ShowError(ex); return; }
        Reload();
    }

    // ---------------- Xuất (bản Quản trị) ----------------
    Control ExportCard()
    {
        var keyPath = KeyPath;
        var machines = X.Config.Machines();
        if (_machine is not null && machines.All(m => m.Code != _machine)) _machine = null;
        _machine ??= machines.FirstOrDefault()?.Code;
        var mOpts = machines.Select(m => new Opt<string>($"{m.Label} · máy {m.Short}", m.Code)).ToList();
        var newCode = Ui.Input(460, "Dán mã máy khách gửi (56 ký tự)", _newCode); newCode.TextChanged += (_, _) => _newCode = newCode.Text ?? "";
        var newLabel = Ui.Input(240, "Tên gợi nhớ (vd. 307 – máy kho)", _newLabel); newLabel.TextChanged += (_, _) => _newLabel = newLabel.Text ?? "";
        return Ui.Col(
            Ui.Card("Xuất gói (bản Quản trị – cần tệp khóa ký)",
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
                Ui.Hint("Mỗi gói chỉ cài được trên máy được chọn: dấu máy nằm trong nội dung đã ký và gói được mã hóa riêng cho máy đó (máy khác không mở được). " +
                        "Tệp khóa ký là khóa riêng của nhà cung cấp – không gửi cho khách hàng; người khác không tạo được gói cài vào ứng dụng.")),
            ConfigExport(),
            FeatureExport());
    }

    async Task<string?> PickKey()
    {
        var k = await Ui.OpenPath("Chọn tệp khóa ký (khóa riêng)", "pem", "Khóa ký PEM");
        if (k is not null) KeyPath = k;
        return k;
    }

    async Task<(string key, ConfigMachine m)?> KeyAndMachine()
    {
        var mc = X.Config.Machines().FirstOrDefault(m => m.Code == _machine) ?? throw new BusinessException("Chọn máy được cấp gói (mỗi gói chỉ dùng cho một máy). Chưa có thì dán mã máy khách gửi và bấm Lưu máy.");
        var key = KeyPath is string kp && File.Exists(kp) ? kp : await PickKey();
        return key is null ? null : (key, mc);
    }

    /// <summary>Gói cấu hình: theo mã hàng (chọn một hoặc nhiều mã) hoặc theo khách hàng (mọi mã hàng, NPL, liên hệ của khách).</summary>
    Control ConfigExport()
    {
        var seg = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 6 };
        foreach (var (k, label) in new[] { ("prod", "Theo mã hàng"), ("cust", "Theo khách hàng") })
            seg.Children.Add(Ui.Btn(label, () => { _mode = k; Reload(); }, primary: _mode == k));
        var custOpts = Opts.Customers(true, _mode == "prod" ? "Tất cả khách hàng" : null);
        if (_mode == "cust" && (_cust is null || custOpts.All(o => o.Value != _cust))) _cust = custOpts.FirstOrDefault()?.Value;
        var custBox = Ui.Combo(custOpts, _cust, 320, v => { _cust = v; Reload(); });
        var title = Ui.Input(320, "Tên gói (để trống = tự đặt)", _title); title.TextChanged += (_, _) => _title = title.Text ?? "";
        var note = Ui.Input(420, "Ghi chú phát hành (vd. đổi định mức khóa)", _note); note.TextChanged += (_, _) => _note = note.Text ?? "";
        var prods = X.Q.Products(_cust, true);
        bool HasBom(long pid) => X.Q.Boms(pid).Any(b => X.Q.BomVersions(b.Id).Count > 0);
        Control body;
        if (_mode == "prod")
        {
            _sel.RemoveWhere(id => X.Q.Products(null, true).All(p => p.Id != id));
            var list = new StackPanel { Spacing = 2 };
            foreach (var p in prods)
            {
                var ok = HasBom(p.Id);
                var cb = new CheckBox { IsChecked = _sel.Contains(p.Id), IsEnabled = ok, Tag = p.Code,
                    Content = $"{p.CustomerCode} · {p.Code} – {p.Name} · " + (ok ? $"sẽ xuất phiên bản {X.Config.NextVersion(p.Id)}" : "chưa có BOM – chưa xuất được") };
                cb.Classes.Add("cfg-prod");
                var id = p.Id;
                cb.IsCheckedChanged += (_, _) => { if (cb.IsChecked == true) _sel.Add(id); else _sel.Remove(id); Reload(); };
                list.Children.Add(cb);
            }
            var one = _sel.Count == 1 ? _sel.First() : (long?)null;
            _prod = one;
            var ver = Ui.Input(70, null, one is long pid ? X.Config.NextVersion(pid).ToString() : "");
            body = Ui.Col(
                Ui.Row(Ui.Label("Khách hàng"), custBox, Ui.Btn("Chọn tất cả", () => { foreach (var p in prods.Where(p => HasBom(p.Id))) _sel.Add(p.Id); Reload(); }),
                    Ui.Btn("Bỏ chọn", () => { _sel.Clear(); Reload(); })),
                prods.Count == 0 ? Ui.Hint("Không có mã hàng.") : new ScrollViewer { MaxHeight = 260, Content = list },
                Ui.Hint(_sel.Count == 0 ? "Tích các mã hàng cần xuất." : _sel.Count == 1 ? "1 mã hàng: xuất gói một mã (có thể là gói dùng thử)." : $"{_sel.Count} mã hàng: xuất một tệp gói nhiều mã; mỗi mã tăng phiên bản riêng, khách cài một lần."),
                one is null ? null : Ui.Row(Ui.Label("Phiên bản"), ver),
                Ui.Row(Ui.Label("Tên gói"), title, Ui.Label("Ghi chú"), note),
                one is null ? null : Ui.Row(TrialBox()),
                Ui.Row(Ui.BtnAsync(_trial && one is not null ? "Xuất gói dùng thử…" : "Xuất gói…", async () =>
                {
                    if (_sel.Count == 0) throw new BusinessException("Tích ít nhất một mã hàng.");
                    if (await KeyAndMachine() is not { } km) return;
                    if (one is long p1)
                    {
                        if (!int.TryParse(ver.Text, out var v) || v < 1) throw new BusinessException("Phiên bản phải là số nguyên ≥ 1.");
                        var code = X.Q.Products().First(x => x.Id == p1);
                        var outPath = await Ui.SavePath("Lưu gói cấu hình", $"{(_trial ? "DungThu_" : "")}{code.CustomerCode}_{code.Code}_v{v}_{SafeName(km.m.Label)}_{km.m.Short}", ConfigService.FileExt, "Gói cấu hình");
                        if (outPath is null) return;
                        ExportTo(p1, v, km.key, outPath, km.m.Code);
                    }
                    else
                    {
                        var outPath = await Ui.SavePath("Lưu gói cấu hình nhiều mã hàng", $"{_sel.Count}-ma-hang_{SafeName(km.m.Label)}_{km.m.Short}", ConfigService.FileExt, "Gói cấu hình");
                        if (outPath is null) return;
                        ExportBundleTo(_sel.ToList(), null, km.key, outPath, km.m.Code);
                    }
                }, primary: true)));
        }
        else
        {
            var withBom = prods.Where(p => HasBom(p.Id)).ToList();
            var noBom = prods.Where(p => !HasBom(p.Id)).ToList();
            var mats = _cust is long k ? X.Q.Materials(k).Count(m => m.Active) : 0;
            var cust = _cust is long k2 ? X.Q.Customers().FirstOrDefault(c => c.Id == k2) : null;
            body = Ui.Col(
                Ui.Row(Ui.Label("Khách hàng", true), custBox),
                cust is null ? Ui.Hint("Chưa có khách hàng.") : Ui.Hint($"Gói gồm: khách hàng {cust.Code} – {cust.Name}{(cust.Address is null && cust.Phone is null ? "" : " (kèm " + Contacts.Text(cust.Address, cust.Phone) + ")")}; " +
                    $"{withBom.Count} mã hàng có BOM ({string.Join(", ", withBom.Select(p => $"{p.Code} v{X.Config.NextVersion(p.Id)}"))}); mọi NPL của khách ({mats} mã, kể cả chưa dùng trong BOM); lưới size, chủng loại, BOM của các mã."),
                noBom.Count == 0 ? null : Ui.Banner($"Bỏ qua {noBom.Count} mã hàng chưa có BOM: {string.Join(", ", noBom.Select(p => p.Code))}.", "warn"),
                Ui.Hint("Liên hệ khách hàng chỉ điền vào máy khách khi máy đó chưa có (khách tự sửa liên hệ được, không bị ghi đè). Đơn hàng, tồn kho, chứng từ không nằm trong gói."),
                Ui.Row(Ui.Label("Tên gói"), title, Ui.Label("Ghi chú"), note),
                Ui.Row(Ui.BtnAsync("Xuất gói khách hàng…", async () =>
                {
                    var k = _cust ?? throw new BusinessException("Chọn khách hàng.");
                    if (await KeyAndMachine() is not { } km) return;
                    var outPath = await Ui.SavePath("Lưu gói cấu hình khách hàng", $"{cust!.Code}_tat-ca_{SafeName(km.m.Label)}_{km.m.Short}", ConfigService.FileExt, "Gói cấu hình");
                    if (outPath is null) return;
                    ExportBundleTo(Array.Empty<long>(), k, km.key, outPath, km.m.Code);
                }, primary: true)));
        }
        return Ui.Card("Gói cấu hình mã hàng", seg, body);
    }

    /// <summary>Gói tính năng: Core (bắt buộc), Kho NPL, Kho thành phẩm – mỗi tính năng vĩnh viễn hoặc đến ngày.</summary>
    Control FeatureExport()
    {
        var grid = new StackPanel { Spacing = 6 };
        foreach (var a in Features.All)
        {
            var code = a.Code; var (on, until) = _grant[code];
            var cb = new CheckBox { Content = $"{a.Name} – {a.Scope}", IsChecked = on, IsEnabled = code != Features.Core, MinWidth = 520 };
            cb.Classes.Add("feat-" + code);
            cb.IsCheckedChanged += (_, _) => { _grant[code] = (cb.IsChecked == true, _grant[code].until); Reload(); };
            var forever = new CheckBox { Content = "Vĩnh viễn", IsChecked = until is null, IsEnabled = on };
            forever.Classes.Add("feat-forever-" + code);
            forever.IsCheckedChanged += (_, _) => { _grant[code] = (_grant[code].on, forever.IsChecked == true ? null : DateTime.Today.AddYears(1)); Reload(); };
            var date = Ui.DateBox(until); date.IsEnabled = on && until is not null; date.Classes.Add("feat-until-" + code);
            date.SelectedDateChanged += (_, _) => { if (date.SelectedDate is DateTime d) _grant[code] = (_grant[code].on, d.Date); };
            grid.Children.Add(Ui.Row(cb, forever, until is null ? null : Ui.Label("Đến hết ngày"), until is null ? null : date));
        }
        var title = Ui.Input(320, "Tên gói (vd. Năm 2027 – đủ tính năng)", _fTitle); title.TextChanged += (_, _) => _fTitle = title.Text ?? "";
        var mfp = X.Config.Machines().FirstOrDefault(m => m.Code == _machine);
        return Ui.Card("Gói tính năng",
            grid,
            Ui.Row(Ui.Label("Tên gói"), title),
            Ui.Hint(mfp is null ? "Chọn máy ở trên." : $"Gói tính năng số {Features.NextSerial(X.C, mfp.Fp)} cho máy {mfp.Label}. Gói mới thay toàn bộ gói cũ của máy đó (gia hạn, mua thêm, bớt tính năng: xuất gói mới). " +
                "Khách cài ở màn này. Tính năng chưa cấp / hết hạn: menu vẫn hiện, màn hình chỉ xem. Kho TP không có Kho NPL: kho thành phẩm nhập theo số lượng đơn (như bản Lite)."),
            Ui.Row(Ui.BtnAsync("Xuất gói tính năng…", async () =>
            {
                if (await KeyAndMachine() is not { } km) return;
                var outPath = await Ui.SavePath("Lưu gói tính năng", $"TinhNang_{SafeName(km.m.Label)}_{km.m.Short}", ConfigService.FileExt, "Gói tính năng");
                if (outPath is null) return;
                ExportFeaturesTo(km.key, outPath, km.m.Code);
            }, primary: true)));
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

    /// <summary>Xuất gói nhiều mã hàng (hoặc theo khách hàng khi có <paramref name="customerId"/>) – dùng cả cho kiểm thử tự động.</summary>
    public void ExportBundleTo(IReadOnlyCollection<long> productIds, long? customerId, string keyPath, string outPath, string machineCode)
    {
        var (bytes, items, skipped) = X.Config.ExportBundle(productIds, _title, string.IsNullOrWhiteSpace(_note) ? null : _note.Trim(), File.ReadAllText(keyPath), machineCode, customerId);
        File.WriteAllBytes(outPath, bytes);
        App.Main.Status($"Đã xuất gói {items.Count} mã hàng ({string.Join(", ", items.Select(i => $"{i.ProductCode} v{i.Version}"))})" +
            (skipped.Count > 0 ? $"; bỏ qua {skipped.Count} mã chưa có BOM" : "") + $": {outPath}", skipped.Count > 0 ? "warn" : "ok");
        _sel.Clear(); Reload();
    }

    /// <summary>Xuất gói tính năng theo lựa chọn hiện tại (dùng cả cho kiểm thử tự động).</summary>
    public void ExportFeaturesTo(string keyPath, string outPath, string machineCode, IEnumerable<FeatureGrant>? grants = null)
    {
        var g = grants?.ToList() ?? _grant.Where(kv => kv.Value.on).Select(kv => new FeatureGrant(kv.Key, kv.Value.until)).ToList();
        var bytes = Features.Export(X.C, machineCode, g, _fTitle, null, File.ReadAllText(keyPath));
        File.WriteAllBytes(outPath, bytes);
        App.Main.Status($"Đã xuất gói tính năng ({string.Join(", ", g.Select(x => Features.Name(x.Code) + (x.Expires is DateTime e ? $" đến {e:dd/MM/yyyy}" : " vĩnh viễn")))}): {outPath}", "ok");
        Reload();
    }
}
