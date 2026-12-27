using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

/// <summary>Phiếu từ điện thoại (mục 83): đối chiếu, sửa số, xác nhận thành phiếu kho; ghép và ngắt điện thoại.</summary>
public sealed class PhoneScreen : Screen
{
    public const string ScreenTitle = "Phiếu từ điện thoại";
    public override string Title => ScreenTitle;
    public override string Subtitle => "Phiếu nhập trên điện thoại chờ ở đây, bấm Xác nhận mới tính vào tồn kho.";
    const int Shown = 40;

    long? _sel; DateTime? _date; bool _recount;
    readonly Dictionary<int, string> _edit = new();
    string _name = "";

    /// <summary>Có phiếu mới / điện thoại vừa ghép.</summary>
    public void Arrived()
    {
        if (PhoneLink.PairingUid is string uid && X.Phone.Devices().FirstOrDefault(d => d.Uid == uid) is { Paired: true } dev)
        { PhoneLink.PairingUid = null; App.Main.CloseModal(); _name = ""; App.Main.Status($"Đã ghép {dev.Name}.", "ok"); }
        if (_edit.Count == 0) Reload();   // đang sửa số: không vẽ lại, tránh mất số đang gõ
    }

    static string Kind(PhoneCheck c) => c.Level switch { "ok" => "ok", "bad" => "bad", _ => "warn" };
    static string Short(PhoneCheck c) => c.Level switch { "ok" => "Hợp lệ", "bad" => "Chưa xác nhận được", "over" => "Cần quản lý duyệt", _ => "Cần xem lại" };

    protected override Control Build()
    {
        var docs = X.Phone.Docs(true); var devs = X.Phone.Devices().Where(d => d.RevokedAt is null && d.Paired).ToList();
        if (_sel is not null && docs.All(d => d.Id != _sel)) Pick(null);
        return Ui.Col(
            docs.Count == 0
                ? Ui.Card("Phiếu chờ xác nhận", Ui.Empty(devs.Count == 0 ? "Chưa ghép điện thoại nào. Cài app GarmentStock Kho lên điện thoại rồi ghép ở khung bên dưới." : "Không có phiếu nào chờ xác nhận.", "box"))
                : Ui.Card($"Phiếu chờ xác nhận ({docs.Count})", Waiting(docs.Take(Shown).ToList()), docs.Count > Shown ? Ui.Hint($"Còn {docs.Count - Shown} phiếu nữa, hiện khi xử lý xong các phiếu trên.") : null),
            docs.FirstOrDefault(d => d.Id == _sel) is { } s ? Detail(s) : null,
            Devices(devs),
            X.Phone.Docs(false, 200) is { Count: > 0 } done ? Ui.Card("Đã xử lý gần đây", Ui.List(done, new (string, Func<PhoneDocRow, string>, bool)[]
            {
                ("Loại", d => PhoneKinds.Label(d.Kind), false), ("Khách / đơn", d => d.Target, false), ("Nội dung", d => d.Summary, false), ("Người gửi", d => d.Device, false), ("Nhập lúc", d => Ui.DT(d.EnteredAt), false),
                ("Kết quả", d => d.StatusText, false), ("Số phiếu", d => d.DocNo ?? "", false), ("Lý do", d => d.Reason ?? "", false)
            }, maxHeight: 300, key: "phone|done")) : null);
    }

    void Pick(long? id) { _sel = id; _edit.Clear(); _date = null; _recount = false; if (id is long i && X.Phone.Doc(i) is { } d) _date = PhoneService.DefaultDate(d); }

    Control Waiting(List<PhoneDocRow> docs)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("110,1.2*,1.5*,1.2*,150,Auto") };
        void Put(Control c, int r, int col) { while (g.RowDefinitions.Count <= r) g.RowDefinitions.Add(new RowDefinition(GridLength.Auto)); c.Margin = new Thickness(0, 7, 12, 7); c.VerticalAlignment = VerticalAlignment.Center; Grid.SetRow(c, r); Grid.SetColumn(c, col); g.Children.Add(c); }
        TextBlock T(string t, bool bold = false) => new() { Text = t, Foreground = bold ? Ui.Navy : Ui.Ink, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, TextWrapping = TextWrapping.Wrap };
        var heads = new[] { "Loại", "Khách / đơn", "Nội dung", "Người gửi, lúc nhập", "Kiểm tra", "" };
        for (var j = 0; j < heads.Length; j++) Put(new TextBlock { Text = heads[j], Foreground = Ui.Muted, FontWeight = FontWeight.SemiBold, FontSize = 12.5 }, 0, j);
        for (var i = 0; i < docs.Count; i++)
        {
            var d = docs[i]; var r = i + 1; var chk = X.Phone.Check(d, PhoneService.DefaultDate(d));
            var line = new Border { BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 1, 0, 0), Background = d.Id == _sel ? Ui.TealSoft : null };
            while (g.RowDefinitions.Count <= r) g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Grid.SetRow(line, r); Grid.SetColumnSpan(line, heads.Length); g.Children.Add(line);
            var kind = T(PhoneKinds.Label(d.Kind), true); kind.Margin = new Thickness(6, 7, 12, 7); Put(kind, r, 0); kind.Margin = new Thickness(6, 7, 12, 7);
            Put(T(d.Target), r, 1); Put(T(d.Summary + (d.Edited ? " · đã sửa trên máy tính" : "")), r, 2); Put(T($"{d.Device} · {When(d.EnteredAt)}"), r, 3);
            var chip = Ui.Chip(Short(chk), Kind(chk)); chip.HorizontalAlignment = HorizontalAlignment.Left; ToolTip.SetTip(chip, chk.Text); Put(chip, r, 4);
            var view = Ui.Btn("Xem / sửa", () => { Pick(d.Id); Reload(); }); view.Classes.Add("phone-view");
            var ok = Ui.BtnAsync("Xác nhận", async () => { if (_sel != d.Id) Pick(d.Id); await Confirm(d.Id); }, primary: true); ok.IsEnabled = chk.Level != "bad"; ok.Classes.Add("phone-ok");
            Put(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { view, ok } }, r, 5);
        }
        return g;
    }

    static string When(DateTime t) => t.Date == DateTime.Today ? t.ToString("HH:mm") : t.ToString("HH:mm dd/MM");

    Control Detail(PhoneDocRow d)
    {
        var chk = X.Phone.Check(d, _date); var lines = X.Phone.Lines(d, _date); var fgKind = d.Kind == PhoneKinds.Fg; var count = d.Kind == PhoneKinds.Count;
        var heads = d.Kind switch
        {
            PhoneKinds.Npl => new[] { "Mã NPL", "Tên", "ĐVT", "Theo chứng từ", "Thực nhận", "" },
            PhoneKinds.Issue => new[] { "Mã NPL", "Tên", "ĐVT", "Phải cấp", "Thực cấp", "" },
            PhoneKinds.Fg => new[] { "Chủng loại", "Size", "ĐVT", "Còn phải nhập", "Số nhập", "" },
            _ => new[] { "Mã NPL", "Tên", "ĐVT", "Tồn sổ hiện tại", "Số đếm", "Phiếu ghi sau lúc đếm" }
        };
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,Auto,Auto,Auto"), HorizontalAlignment = HorizontalAlignment.Left };
        void Put(Control c, int r, int col) { while (g.RowDefinitions.Count <= r) g.RowDefinitions.Add(new RowDefinition(GridLength.Auto)); c.Margin = new Thickness(0, 3, 22, 3); c.VerticalAlignment = VerticalAlignment.Center; Grid.SetRow(c, r); Grid.SetColumn(c, col); g.Children.Add(c); }
        TextBlock T(string t, bool right = false, IBrush? fg = null) => new() { Text = t, Foreground = fg ?? Ui.Ink, TextAlignment = right ? TextAlignment.Right : TextAlignment.Left };
        for (var j = 0; j < 6; j++) Put(new TextBlock { Text = heads[j], Foreground = Ui.Muted, FontWeight = FontWeight.SemiBold, TextAlignment = j is 3 or 4 ? TextAlignment.Right : TextAlignment.Left }, 0, j);
        foreach (var l in lines)
        {
            var r = l.Index + 1;
            Put(T(fgKind ? (l.Name.Length > 0 ? $"{l.Code} – {l.Name}" : l.Code) : l.Code), r, 0); Put(T(fgKind ? l.Size : l.Name), r, 1); Put(T(l.Unit), r, 2);
            Put(T(l.Compare is decimal cp ? Ui.N(cp) : d.Kind == PhoneKinds.Npl ? "như thực nhận" : "–", true), r, 3);
            var tb = Ui.Input(110, null, _edit.GetValueOrDefault(l.Index, Ui.N(l.Qty))); tb.HorizontalContentAlignment = HorizontalAlignment.Right; tb.Classes.Add("phone-qty"); tb.Tag = l.Index.ToString();
            var note = T("");
            void Note()
            {
                if (!Num.TryDec(tb.Text, out var q)) { note.Text = "không phải số"; note.Foreground = Ui.Bad; return; }
                var after = _recount && _edit.ContainsKey(l.Index) ? 0 : l.After;
                (note.Text, note.Foreground) = count ? (after != 0 ? $"{AuditLog.Signed(after)} → chốt {Ui.N(q + after)}" : "không có", after != 0 ? Ui.Warn : Ui.Muted)
                    : l.Compare is not decimal c ? ("", Ui.Muted)
                    : d.Kind == PhoneKinds.Fg ? (q > c ? $"vượt {Ui.N(q - c)}" : "", Ui.Bad)
                    : q == c ? ("", Ui.Muted) : ($"{(d.Kind == PhoneKinds.Npl ? "lệch" : "khác")} {AuditLog.Signed(q - c)}", Ui.Bad);
            }
            Note();
            tb.TextChanged += (_, _) => { if (Num.TryDec(tb.Text, out var q) && q == l.Qty) _edit.Remove(l.Index); else _edit[l.Index] = tb.Text ?? ""; Note(); };
            Put(tb, r, 4); Put(note, r, 5);
        }
        CheckBox? again = null;
        if (count && lines.Any(l => l.After != 0))
        {
            again = new CheckBox { Content = Ui.Text("Số vừa sửa là số đếm lại lúc này (không cộng trừ các phiếu ghi trước đó nữa)"), IsChecked = _recount };
            again.IsCheckedChanged += (_, _) => _recount = again.IsChecked == true;
        }
        var date = Ui.DateBox(_date ?? DateTime.Today);
        date.SelectedDateChanged += (_, _) => { var v = date.SelectedDate is DateTime x && x.Date < DateTime.Today ? x.Date : (DateTime?)null; if (v == _date) return; _date = v; if (_edit.Count == 0) Reload(); };
        var form = Ui.Form($"{PhoneKinds.Label(d.Kind)} · {d.Target}", Short(chk), Kind(chk), Ui.ActionBar(Ui.Text(d.Summary, Ui.Navy, true),
                Ui.BtnAsync("Không nhận…", () => Reject(d), danger: true),
                Ui.Btn("Đóng", () => { Pick(null); Reload(); }),
                Ui.Btn("Lưu số đã sửa", () => { if (_edit.Count == 0) { App.Main.Status("Chưa sửa số nào.", "muted"); return; } SaveEdit(d); Reload(); App.Main.Status("Đã lưu số đã sửa. Kiểm tra rồi bấm Xác nhận.", "ok"); }),
                Ui.BtnAsync("Xác nhận", () => Confirm(d.Id), primary: true)),
            chk.Level == "ok" ? null : Ui.Banner(chk.Text, Kind(chk)),
            Ui.Section("Thông tin phiếu", Ui.Row(Ui.Text($"{d.Device} nhập lúc {Ui.DT(d.EnteredAt)}, về máy tính lúc {Ui.DT(d.ReceivedAt)}"), fgKind ? null : Ui.Label("Ngày chứng từ"), fgKind ? null : date)),
            Ui.Section("Số lượng", new ScrollViewer { Content = g, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled }, again));
        form.BorderBrush = Ui.Teal; form.BorderThickness = new Thickness(1.5);
        return form;
    }

    void SaveEdit(PhoneDocRow d)
    {
        if (_edit.Count == 0) return;
        X.Phone.SaveLines(d.Id, _edit.ToDictionary(e => e.Key, e => Ui.Dec(e.Value, $"số lượng {d.Payload.Lines[e.Key].M}")), _recount);
        _edit.Clear(); _recount = false;
    }

    async Task Confirm(long id)
    {
        var d = X.Phone.Doc(id) ?? throw new BusinessException("Không tìm thấy phiếu.");
        SaveEdit(d); d = X.Phone.Doc(id)!;
        var chk = X.Phone.Check(d, _date); string? why = null;
        if (chk.Level == "bad") { Reload(); throw new BusinessException(chk.Text); }
        if (chk.Level == "over")
        {
            if (await Dialog.ReasonAndPin("Nhập vượt số NPL đã cấp", chk.Text + "\n\nVẫn nhập: ghi lý do và PIN quản lý.") is not string r) { Reload(); return; }
            why = r;
        }
        else if (!await Dialog.Confirm("Xác nhận phiếu từ điện thoại", $"{PhoneKinds.Label(d.Kind)} · {d.Target}\n{d.Summary}\n{d.Device}, nhập lúc {Ui.DT(d.EnteredAt)}{(_date is DateTime dt ? $"\nNgày chứng từ {Ui.D(dt)}" : "")}" +
                     (chk.Level == "warn" ? "\n\n" + chk.Text : "") + "\n\nXác nhận xong thì tính vào tồn kho, không sửa được.", "Xác nhận")) { Reload(); return; }
        var (no, doc) = X.Phone.Confirm(id, _date, why);
        Pick(null); Reload(); App.Main.PhoneChanged(0);
        if (d.Kind == PhoneKinds.Count) App.Main.Status($"Đã chốt phiếu kiểm kê {no}.", "ok");
        else App.Main.StatusAction($"Đã xác nhận phiếu {no}.", ("In phiếu", () => d.Kind == PhoneKinds.Fg ? Fg.Pdf(Fg.S.Docs(d.Payload.Order, "IN").First(x => x.Id == doc), FgVoucherPdf.Vi) : DocText.Print(doc)));
    }

    async Task Reject(PhoneDocRow d)
    {
        var box = Ui.Input(420, "vd. Trùng phiếu NK-0012"); box.Classes.Add("phone-why");
        if (Dialog.AutoAnswer is bool auto) { if (auto) { X.Phone.Reject(d.Id, "Kiểm thử tự động"); Pick(null); Reload(); App.Main.PhoneChanged(0); } return; }
        App.Main.ShowModal("Không nhận phiếu", $"{PhoneKinds.Label(d.Kind)} · {d.Target} · {d.Summary}. Phiếu không tính vào kho; điện thoại hiện lý do này.",
            Ui.Row(Ui.Label("Lý do", true), box),
            Ui.Btn("Không nhận phiếu này", () => { X.Phone.Reject(d.Id, box.Text ?? ""); App.Main.CloseModal(); Pick(null); Reload(); App.Main.PhoneChanged(0); App.Main.Status("Đã bỏ phiếu, điện thoại sẽ báo lý do.", "ok"); }, danger: true));
        await Task.CompletedTask;
    }

    // ---------------- Điện thoại ----------------
    Control Devices(List<PhoneDevice> devs)
    {
        var name = Ui.Input(240, "vd. Điện thoại Kho 1", _name); name.TextChanged += (_, _) => _name = name.Text ?? ""; name.Classes.Add("phone-name");
        return Ui.Card("Điện thoại đã ghép",
            devs.Count == 0 ? Ui.Hint("Chưa có điện thoại nào. Điện thoại Android cài tệp GarmentStock_Kho.apk do nhà cung cấp gửi.") : DeviceList(devs),
            Ui.Row(Ui.Label("Ghép thêm điện thoại, đặt tên"), name, Ui.Btn("Ghép điện thoại", () => { _name = name.Text ?? ""; ShowPair(); })),
            Ui.Hint("Phiếu chỉ về khi phần mềm trên máy tính đang mở và điện thoại cùng mạng. Mất điện thoại thì bấm Ngắt: máy đó không gửi, không lấy số liệu được nữa."));
    }

    Control DeviceList(List<PhoneDevice> devs)
    {
        var p = new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 0, 8) };
        foreach (var d in devs)
            p.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, Children = {
                new TextBlock { Text = d.Name, FontWeight = FontWeight.SemiBold, Foreground = Ui.Navy, VerticalAlignment = VerticalAlignment.Center, Width = 240, TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock { Text = d.LastSeen is DateTime t ? "liên lạc gần nhất " + Ui.DT(t) : "", Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center },
                Ui.BtnAsync("Ngắt", async () =>
                {
                    if (!await Dialog.Confirm("Ngắt điện thoại", $"Ngắt {d.Name}? Phiếu còn chờ trên điện thoại đó chưa gửi sẽ không về máy tính cho đến khi ghép lại.", "Ngắt", danger: true)) return;
                    X.Phone.Revoke(d.Id); Reload(); App.Main.Status($"Đã ngắt {d.Name}.", "ok");
                }, danger: true) } });
        return p;
    }

    void ShowPair()
    {
        var hosts = PhoneLink.Hosts();
        if (hosts.Count == 0) throw new BusinessException("Máy tính chưa vào mạng nội bộ nào. Nối Wi-Fi hoặc dây mạng của xưởng rồi bấm lại.");
        var pair = X.Phone.Pair(_name); PhoneLink.Start(); PhoneLink.PairingUid = pair.DeviceUid;
        App.Main.Status("Đang chờ điện thoại quét mã…", "muted");
        var img = new Image { Source = PhoneLink.QrImage(PhoneLink.QrText(pair)), Width = 370, Height = 370 };
        RenderOptions.SetBitmapInterpolationMode(img, Avalonia.Media.Imaging.BitmapInterpolationMode.None); img.Classes.Add("phone-qr");
        TextBlock Step(string t) => new() { Text = t, TextWrapping = TextWrapping.Wrap, Foreground = Ui.Ink, MaxWidth = 440, LineHeight = 21 };
        App.Main.ShowModal($"Ghép {_name.Trim()}", $"Mã dùng một lần cho một điện thoại, hết hạn sau {PhoneService.PairMinutes} phút. Không chụp gửi cho người khác.",
            new WrapPanel { Children = { new Border { Background = Brushes.White, Padding = new Thickness(6), Margin = new Thickness(0, 0, 24, 0), Child = img },
                new StackPanel { Spacing = 12, VerticalAlignment = VerticalAlignment.Center, Children = {
                    Step("1. Windows hỏi cho phép GarmentStock dùng mạng: tích Mạng riêng (Private) và bấm Cho phép (Allow)."),
                    Step("2. Điện thoại vào cùng mạng Wi-Fi với máy tính này."),
                    Step("3. Mở app GarmentStock Kho trên điện thoại, bấm Quét mã QR, đưa máy ảnh vào mã bên cạnh."),
                    Step("Quét xong khung này tự đóng."),
                    Ui.Hint($"Địa chỉ máy tính: {string.Join(", ", hosts)} · cổng {PhoneLink.Port}") } } } });
    }
}
