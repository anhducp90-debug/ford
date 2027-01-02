// Chạy thử giao diện không cần màn hình: tạo dữ liệu mẫu, mở mọi màn hình, chụp ảnh, ghi lỗi.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using QuanLyNPL.App;
using QuanLyNPL.Core;
using QuanLyNPL.Data;
using Microsoft.Data.Sqlite;

Console.Error.WriteLine("start");
var outDir = args.Length > 0 ? args[0] : "shots";
Directory.CreateDirectory(outDir);
var dataDir = Path.Combine(Path.GetTempPath(), "qlnpl_smoke_" + Guid.NewGuid().ToString("N"));
Environment.SetEnvironmentVariable("QLNPL_DATA_DIR", dataDir);

Edition.IsAdmin = true; Edition.Apply();   // kịch bản khai báo dữ liệu: chạy như bản Quản trị
AppBuilder.Configure<App>().UseSkia().WithInterFont()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .SetupWithoutStarting();

Console.WriteLine("setup ok");
var logErrors = new List<string>();   // mọi lỗi bất ngờ phần mềm ghi nhật ký trong lượt chạy – có là không đạt
QuanLyNPL.App.Log.Written += (where, ex) => logErrors.Add($"{where}: {ex?.GetType().Name} {ex?.Message} @ {ex?.StackTrace?.Split('\n').FirstOrDefault()?.Trim()}");
var x = new Ctx(dataDir);
App.X = x;
Seed(x); Console.WriteLine("seed ok");
x.Pin.SetPin("1234");
var size = (Environment.GetEnvironmentVariable("QLNPL_SMOKE_SIZE") ?? "1366x860").Split('x').Select(double.Parse).ToArray();
var w = new MainWindow { Width = size[0], Height = size[1] };
App.Main = w;
Console.WriteLine("window ok");
w.Show(); Console.WriteLine("show ok");
Pump(); Console.WriteLine("pump ok");
Shot(w, "00_khoa_pin"); Console.WriteLine("shot ok");
if (!w.TryUnlock("1234")) throw new Exception("Không mở khóa được");
Pump();
var firstScreen = w.CurrentScreen?.Title;
var docRoot = Path.Combine(outDir, "tai_lieu"); x.Company.ExportRoot = docRoot;   // thư mục lưu tài liệu (lần đầu mở: hộp chọn thư mục – kiểm thử đặt sẵn)

var errors = new List<string>();
var layout = new List<string>();
var align = new List<string>();
var workPages = 0;
for (var m = 0; m < MainWindow.Modules.Length; m++)
    for (var i = 0; i < MainWindow.Modules[m].Items.Length; i++)
    {
        w.Navigate(m, i);
        Pump();
        var name = $"{m + 1}{i:00}_{Slug(MainWindow.Modules[m].Items[i].Title)}";
        Shot(w, name);
        var texts = w.GetVisualDescendantsTexts();
        if (texts.Any(t => t.StartsWith("Không hiển thị được màn hình"))) errors.Add(name + ": " + texts.First(t => t.StartsWith("Không hiển thị")));
        foreach (var o in LayoutAudit(w)) layout.Add($"{name}: {o}");
        foreach (var o in AlignAudit(w)) align.Add($"{name}: {o}");
        if (TopbarAudit(w, MainWindow.Modules[m].Items[i].Title) is string tb) errors.Add($"{name}: {tb}");
        foreach (var o in HeaderAudit(w)) errors.Add($"{name}: {o}");
        foreach (var o in WorkAudit(w)) errors.Add($"{name}: {o}");
        if (All<TextBlock>().FirstOrDefault(t => t.Classes.Contains("screen-sub")) is { } sub && sub.TextLayout.TextLines.Any(l => l.HasCollapsed))
            errors.Add($"{name}: dòng mô tả đầu màn bị cắt \"…\" ({sub.Text})");
        Console.WriteLine("ok " + name);
    }
if (Environment.GetEnvironmentVariable("QLNPL_SMOKE_WALK_ONLY") == "1")
{   // chạy nhanh khi sửa giao diện: chỉ lượt mở mọi màn (cổng phát hành luôn chạy đủ)
    Console.WriteLine(errors.Count == 0 ? "KHÔNG CÓ LỖI (chỉ lượt mở mọi màn)" : "LỖI:\n" + string.Join("\n", errors));
    return errors.Count == 0 ? 0 : 1;
}
if (workPages != 6) errors.Add($"bố cục nhập liệu (mục 86): cần đủ 6 màn, đang có {workPages}");
// ---------- Thao tác thật trên giao diện ----------
Environment.SetEnvironmentVariable("QLNPL_UITEST", "1");   // bật hook kiểm thử (bản chạy thật không có)
Dialog.AutoAnswer = true;
void Go(string title) { if (MainWindow.FindItem(title) is null) throw new Exception("Không thấy mục menu: " + title); w.Go(title); Pump(); }   // đúng đường người dùng đi: mục là thẻ con thì mở màn gom đúng thẻ
IEnumerable<T> All<T>() => Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(w).OfType<T>();
void PickRadio(string text) { var rb = All<RadioButton>().First(r => (r.Content as string) == text); rb.IsChecked = true; Pump(); }
void Click(string text, int nth = 0) { var b = All<Button>().Where(b => (b.Content as string) == text).ElementAtOrDefault(nth) ?? throw new Exception("Không thấy nút: " + text); b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Pump(); }

// ---- Bố cục màn nhập liệu (mục 86): đầu phiếu một hàng, thanh nút luôn thấy ở đáy, bảng số không tràn ngang ----
List<string> WorkAudit(MainWindow win)
{
    var res = new List<string>();
    if (win.CurrentScreen is not { Wider: true } s) return res;
    if (s.Content is not WorkPage p) { res.Add("màn nhập liệu chưa dùng khung mới"); return res; }
    workPages++;
    if (p.Scroll.Extent.Width > p.Scroll.Viewport.Width + 1) res.Add($"bảng tràn ngang {p.Scroll.Extent.Width:0} > {p.Scroll.Viewport.Width:0}");
    var at = Avalonia.VisualExtensions.TranslatePoint(p.Scroll, default, p)!.Value;
    if (at.Y > 128) res.Add($"đầu phiếu cao {at.Y:0} px (quá một hàng ô)");
    var bar = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(p).OfType<Border>().FirstOrDefault(b => b.Classes.Contains("action-bar") && KeyNav.CardOf(b) == p);
    if (bar is not null)
    {
        var y = Avalonia.VisualExtensions.TranslatePoint(bar, default, win)!.Value.Y + bar.Bounds.Height;
        if (y > win.ClientSize.Height || bar.Bounds.Height > 64 || Avalonia.VisualTree.VisualExtensions.GetVisualAncestors(bar).Contains(p.Scroll)) res.Add($"thanh nút không ghim đáy (đáy {y:0}, cao {bar.Bounds.Height:0})");
    }
    return res;
}

// ---- Bàn phím (mục 85) và BOM mới cho đơn đang mở (mục 84): bấm PHÍM THẬT qua cửa sổ, không gọi thẳng hàm ----
void Press(Avalonia.Input.Key k, Avalonia.Input.RawInputModifiers m = Avalonia.Input.RawInputModifiers.None, Window? on = null)
{
    var t = on ?? w; t.KeyPress(k, m, Avalonia.Input.PhysicalKey.None, null); Pump(); if (t.IsVisible) t.KeyRelease(k, m, Avalonia.Input.PhysicalKey.None, null); Pump();
}
void Keys(string s) { foreach (var ch in s) { w.KeyTextInput(ch.ToString()); Pump(); } }
Control? Foc() => w.FocusManager?.GetFocusedElement() as Control;
void KeyboardAndBom(string shotDir)
{
    const Avalonia.Input.RawInputModifiers Ctrl = Avalonia.Input.RawInputModifiers.Control;
    var K = Avalonia.Input.Key.Enter;
    Expect(KeyNav.Match(new[] { "VAI_DO – Vải đỏ", "CHI – Chỉ đen", "VAI_DEN – Vải đen" }, "den") == 1 && KeyNav.Match(new[] { "VAI_DO – Vải đỏ", "VAI_DEN – Vải đen" }, "vai_de") == 1
        && KeyNav.Match(new[] { "A" }, "zz") == -1, "phím: tìm trong ô chọn không cần dấu, khớp đầu dòng rồi đầu từ");

    // ----- Phiếu nhập: F3 → gõ số, Enter xuống dòng, không tự lưu -----
    Go("Việc cần làm"); var docs0 = x.Q.Docs("IN").Count;
    Press(Avalonia.Input.Key.F3);
    var qtys = All<TextBox>().Where(t => t.Classes.Contains("rc-qty")).ToList();
    Expect(w.CurrentScreen is QuanLyNPL.App.Screens.ReceiptScreen && qtys.Count >= 3 && Foc() == qtys[0], "phím: F3 mở Phiếu nhập, đứng ở ô thực nhận đầu tiên");
    Keys("12"); Press(K);
    Expect(qtys[0].Text == "12" && Foc() == qtys[1] && x.Q.Docs("IN").Count == docs0, "phím: gõ 12, Enter → xuống ô dòng kế, KHÔNG lưu phiếu");
    TextBox DocOf(TextBox q) => All<TextBox>().First(t => t.Classes.Contains("rc-docqty") && (string?)t.Tag == (string?)q.Tag);
    Expect(DocOf(qtys[0]).Text == "12" && !All<TextBox>().Any(t => t.Classes.Contains("rc-note") && t.IsEffectivelyVisible), "phiếu nhập: gõ từng chữ số 1, 2 ở Thực nhận → Theo chứng từ cũng là 12, không báo lệch giả (trước đây dừng ở 1)");
    Keys("7"); Press(Avalonia.Input.Key.Down); Expect(Foc() == qtys[2], "phím: mũi tên xuống → dòng dưới, cùng cột");
    Press(Avalonia.Input.Key.Up); Expect(Foc() == qtys[1] && qtys[1].Text == "7", "phím: mũi tên lên → dòng trên");
    Keys("8"); Expect(qtys[1].Text == "8", "phím: vào ô đã có số là bôi đen – gõ số mới thay số cũ");
    Press(Avalonia.Input.Key.Left); Expect(qtys[1].CaretIndex == 0 && Foc() == qtys[1], "phím: mũi tên trái giữa chữ số chỉ dời con trỏ trong ô"); Press(Avalonia.Input.Key.Right);
    Press(Avalonia.Input.Key.Right); Expect(Foc() is TextBox dq0 && dq0.Classes.Contains("rc-docqty") && (string?)dq0.Tag == (string?)qtys[1].Tag, "phím: ở mép ô, mũi tên phải → ô Theo chứng từ cùng dòng");
    qtys[^1].Focus(); Pump(); Press(K);
    Expect(Foc() is Button { Content: "Xác nhận nhập" } && x.Q.Docs("IN").Count == docs0, "phím: Enter ở ô cuối → đứng ở nút Xác nhận nhập, chưa thực hiện");
    Shot(w, shotDir + "_phim_phieu_nhap");
    var no0 = All<TextBox>().First(t => t.Text?.StartsWith("NK") == true); no0.Focus(); Pump(); Press(K);
    Expect(x.Q.Docs("IN").Count == docs0 && Foc() != no0, "phím: Enter ở ô Số phiếu → ô kế tiếp, không lưu phiếu (trước đây bấm luôn nút Xác nhận nhập)");
    qtys[0].Focus(); Pump(); Press(Avalonia.Input.Key.S, Ctrl);
    var made = x.Q.Docs("IN").FirstOrDefault(d => d.Status == "DRAFT" && x.Q.DocLines(d.Id).Count == 2);
    Expect(x.Q.Docs("IN").Count == docs0 + 1 && made is not null, "phím: Ctrl+S lưu nháp phiếu nhập 2 dòng");
    Expect(made is not null && x.Q.DocLines(made.Id).All(l => l.DocQty is null || l.DocQty == l.Qty), "phiếu nhập: lưu xong số theo chứng từ = thực nhận ở mọi dòng");
    Expect(Foc() is TextBox ft && ft.Classes.Contains("rc-qty") && ft.Text == "12", "phím: lưu xong màn vẽ lại, con trỏ vẫn ở đúng ô đang làm");
    Press(Avalonia.Input.Key.Enter, Ctrl);
    Expect(made is not null && x.Q.Docs("IN").First(d => d.Id == made.Id).Status == "CONFIRMED", "phím: Ctrl+Enter xác nhận nhập");

    // ----- Gõ để tìm trong ô chọn: chưa Enter thì chưa đổi -----
    var prod = x.Q.Products().First(p => p.Code == "MH-2204"); var sz = x.Q.ProductSizes(prod.Id);
    var oid = x.Orders.CreateOrder(prod.Id, "DH-PHIM", DateTime.Today, new[] { new OrderLine(sz[0], 20), new OrderLine(sz[1], 30) }, DateTime.Today.AddDays(3));
    Go("Cấp phát cho tổ");
    var cbO = All<ComboBox>().First(c => c.Items.Count > 1 && c.Items.Cast<object>().Any(o => o.ToString()!.StartsWith("DH-0412")));
    Pick(cbO, "DH-0412"); cbO = All<ComboBox>().First(c => c.SelectedItem?.ToString()?.StartsWith("DH-0412") == true);
    var target = cbO.Items.Cast<object>().Select(o => o.ToString()!).First(s => !s.StartsWith("DH-0412")); var code = target.Split(' ')[0];
    cbO.Focus(); Pump(); Keys(code.ToLowerInvariant());
    Expect(cbO.IsDropDownOpen && cbO.SelectedItem?.ToString()?.StartsWith("DH-0412") == true, "phím: gõ chữ ở ô đơn hàng → mở danh sách, chưa đổi đơn");
    Press(K);
    Expect(All<ComboBox>().Any(c => c.SelectedItem?.ToString() == target), $"phím: Enter chọn đúng đơn vừa gõ ({code})");
    Expect(Foc() is ComboBox { SelectedItem: { } si } && si.ToString() == target, "phím: chọn đơn xong màn vẽ lại, con trỏ vẫn ở ô đơn hàng");

    // ----- Cấp phát: lưới chủng loại × size, điền nhanh, lập nháp → đứng ở thực cấp -----
    w.Open("Cấp phát cho tổ", new QuanLyNPL.App.Screens.IssueScreen(oid)); Pump();
    var cells = All<TextBox>().Where(t => t.Classes.Contains("cell-input")).ToList();
    Expect(cells.Count >= 4, "phím: lưới cấp phát có ô nhập");
    cells[0].Focus(); Pump(); cells[0].SelectAll(); Press(Avalonia.Input.Key.Right); Expect(Foc() == cells[1], "phím: mũi tên phải → size kế tiếp");
    Press(K); Expect(Foc() == cells[2], "phím: Enter ở size cuối → chủng loại dưới");
    Press(Avalonia.Input.Key.Up); Expect(Foc() == cells[0], "phím: mũi tên lên trong lưới size");
    var qs = All<TextBox>().First(t => t.Classes.Contains("quick-sets")); qs.Focus(); Pump(); Keys("12");
    Press(K); Expect(cells[0].Text == "12" && Foc() is TextBox q2 && q2.Classes.Contains("quick-sets"), "phím: Điền nhanh theo bộ gõ 12, Enter → mọi chủng loại 12, sang size kế tiếp");
    Expect(All<TextBlock>().First(t => t.Classes.Contains("issue-summary")).Text!.Contains(" mã NPL"), "cấp phát: thanh đáy ghi số mã NPL của phiếu");
    var back = DateTime.Today.AddDays(-2); All<CalendarDatePicker>().First().SelectedDate = back; Pump();
    cells[^1].Focus(); Pump(); Press(K);
    Expect(Foc() is Button { Content: "Lập phiếu nháp" }, "phím: Enter ở ô cuối của lưới → nút Lập phiếu nháp (bỏ qua ô điền nhanh)");
    qs = All<TextBox>().First(t => t.Classes.Contains("quick-sets")); qs.Focus(); Pump(); Keys("15"); Press(K, Ctrl);   // Ctrl+Enter ngay khi đang gõ dở: số vừa gõ phải vào phiếu
    var dq0id = x.Q.Docs("OUT", oid).FirstOrDefault(d => d.Status == "DRAFT")?.Id ?? 0;
    Expect(dq0id > 0 && Convert.ToDecimal(Db.Scalar(x.C, "SELECT MIN(qty) FROM issue_qty WHERE doc_id=$d AND size_code=$s", null, ("$d", dq0id), ("$s", sz[0]))) == 15, "phím: Ctrl+Enter khi đang gõ dở ô điền nhanh → phiếu có đúng số vừa gõ");
    Shot(w, shotDir + "_phim_lap_nhap");
    Expect(Foc() is TextBox fa && fa.Classes.Contains("issue-actual"), "phím: lập phiếu nháp xong → đứng sẵn ở ô thực cấp đầu tiên");
    Expect(x.Q.Docs("OUT", oid).First(d => d.Id == dq0id) is { } bd && bd.DocDate?.Date == back && bd.FromPlaceId == x.Places.DefaultOutFrom, "cấp phát: ngày và nơi xuất chọn lúc lập vào đúng phiếu nháp");
    All<CalendarDatePicker>().First().SelectedDate = DateTime.Today; Pump();
    Expect(x.Q.Docs("OUT", oid).First(d => d.Id == dq0id).DocDate is null, "cấp phát: đổi ngày trên phiếu nháp là lưu ngay (hôm nay = theo ngày xác nhận)");
    All<TextBox>().First(t => t.Classes.Contains("issue-actual")).Focus(); Pump();
    Press(Avalonia.Input.Key.D, Ctrl);
    Expect(All<TextBox>().Where(t => t.Classes.Contains("issue-actual")).All(t => !string.IsNullOrEmpty(t.Text)), "phím: Ctrl+D điền thực cấp = đề xuất");
    Expect(All<TextBlock>().Any(t => t.Classes.Contains("key-hint") && t.Text!.Contains("Ctrl+Enter Xác nhận xuất")), "phím: thanh nút có dòng nhắc phím tắt");
    Press(Avalonia.Input.Key.S, Ctrl);   // lưu thực cấp để phần BOM dưới kiểm "giữ thực cấp đã nhập"

    // ----- Sửa BOM: hỏi áp dụng; từ chối thì báo trên màn của đơn; bấm áp dụng thì phiếu nháp tính lại -----
    var did = x.Q.Docs("OUT", oid).First(d => d.Status == "DRAFT").Id; var old = x.Q.DocLines(did).ToDictionary(l => l.Material);
    Expect(x.BomApply.Outdated(orderId: oid).Count == 0, "BOM: đơn mới lập dùng BOM mới nhất");
    Go("BOM & định mức"); Pick(All<ComboBox>().First(c => c.Items.Cast<object>().Any(o => o.ToString()!.StartsWith("MH-2204"))), "MH-2204");
    foreach (var t in All<TextBox>().Where(t => t.Classes.Contains("bom-qty")).ToList()) if (Num2(t.Text) is decimal q0) t.Text = Ui.N(q0 * 2);
    Pump(); Dialog.AutoAnswer = false; Click("Lưu phiên bản mới");
    Expect((Dialog.LastMessage ?? "").Contains("DH-PHIM") && x.BomApply.Outdated(orderId: oid).Count == 1 && w.StatusText.Contains("vẫn tính theo BOM cũ"), "BOM: lưu bản mới → hỏi áp dụng cho đơn đang mở; từ chối thì nói rõ đơn vẫn theo BOM cũ");
    Dialog.AutoAnswer = true;
    w.Open("Cấp phát cho tổ", new QuanLyNPL.App.Screens.IssueScreen(oid)); Pump();
    Expect(w.GetVisualDescendantsTexts().Any(t => t.StartsWith("ĐƠN ĐANG TÍNH THEO BOM CŨ")), "BOM: màn Cấp phát báo đơn đang tính theo BOM cũ");
    Shot(w, shotDir + "_bom_cu_canh_bao");
    w.Open("Kiểm tra đáp ứng", new QuanLyNPL.App.Screens.CheckScreen(oid)); Pump(); Expect(All<Button>().Any(b => b.Classes.Contains("bom-apply")), "BOM: màn Kiểm tra đáp ứng cũng báo");
    QuanLyNPL.App.Screens.OrderScreen.OpenDetail(oid); Pump(); Expect(All<Button>().Any(b => b.Classes.Contains("bom-apply")), "BOM: màn Chi tiết đơn cũng báo");
    Expect(w.GetVisualDescendantsTexts().Any(t => t.StartsWith("Tổ cắt: ") && t.Contains("chờ xác nhận)")) && All<Button>().Any(b => b.Content as string == "Mở phiếu nháp"),
        "chi tiết đơn, chặng 4: ghi riêng từng khâu, khâu có phiếu nháp → nói rõ phiếu nào chờ xác nhận, có nút mở phiếu");
    All<Button>().First(b => b.Content as string == "Mở phiếu nháp").BringIntoView(); Pump(); Shot(w, shotDir + "_chang4_phieu_nhap");
    Click("Mở phiếu nháp"); Expect(w.CurrentScreen is QuanLyNPL.App.Screens.IssueScreen && All<TextBox>().Any(t => t.Classes.Contains("issue-actual")), "chi tiết đơn: nút Mở phiếu nháp mở đúng phiếu để nhập thực cấp");
    Go("Tổng quan đơn hàng & NPL"); All<QuanLyNPL.App.Screens.DashboardScreen>().First().OpenAlert("Quá hạn / sắp hạn giao"); Pump(); Shot(w, shotDir + "_sap_han_theo_khau");
    var khau = All<TextBlock>().Where(t => t.IsEffectivelyVisible && (t.Text ?? "").Contains("Tổ cắt: ") && t.Text!.Contains("Đóng gói: ")).ToList();
    Expect(khau.Count > 0 && khau.All(t => !t.TextLayout.TextLines.Any(l => l.HasCollapsed)), "tổng quan, sắp hạn giao: thấy đủ cả ba khâu đã cấp, không bị cắt chữ");
    {   // bảng "Các size còn phải cấp": đủ mọi dòng chưa cấp đủ, đúng cột (trước đây lệch một cột: "chiếc" nằm ở Số lượng đơn, và chỉ hiện dòng có phiếu nháp)
        var open = x.Issue.Progress(oid).Where(p => p.P.Ordered > p.P.Issued).ToList();
        var got = All<TextBlock>().Where(t => t.Parent is Grid && t.IsEffectivelyVisible).GroupBy(t => (t.Parent, Grid.GetRow(t))).Select(g => string.Join("|", g.OrderBy(Grid.GetColumn).Select(t => t.Text))).ToHashSet();
        var want = open.Select(p => string.Join("|", IssueScopes.Label(p.Type), p.Obj.Label, p.P.Size, Ui.N(p.P.Ordered), Ui.N(p.P.Issued), Ui.N(p.P.Ordered - p.P.Issued))).ToList();
        var miss = want.Where(r => !got.Contains(r)).ToList();
        Expect(open.Count > 0 && miss.Count == 0, $"tổng quan, sắp hạn giao: bảng đủ {open.Count} dòng, đúng cột" + (miss.Count > 0 ? $" – sai {miss.Count}, vd. {miss[0]}" : ""));
    }
    w.CloseModal(); Pump();
    QuanLyNPL.App.Screens.OrderScreen.OpenDetail(oid); Pump();
    Click("Áp dụng BOM mới cho đơn");
    var now = x.Q.DocLines(did).ToDictionary(l => l.Material);
    Expect(x.BomApply.Outdated(orderId: oid).Count == 0 && !All<Button>().Any(b => b.Classes.Contains("bom-apply")) && now.Any(kv => old.TryGetValue(kv.Key, out var ol) && kv.Value.Suggested > ol.Suggested),
        "BOM: bấm áp dụng → hết cảnh báo, phiếu nháp có đề xuất theo BOM mới");
    Expect(now.All(kv => !old.ContainsKey(kv.Key) || kv.Value.Qty == old[kv.Key].Qty && kv.Value.Entered), "BOM: thực cấp đã nhập trên phiếu nháp giữ nguyên");

    // ----- Hộp thoại: Esc bỏ; Enter đồng ý; Enter còn giữ tay không tính; nút nguy hiểm không nhận Enter -----
    Dialog.AutoAnswer = null;
    Window Dlg() => w.OwnedWindows.Single();
    var d1 = Dialog.Confirm("Thử", "Đồng ý?"); Pump(); Press(K, on: Dlg()); Expect(!d1.IsCompleted, "phím: Enter trong 0,4 giây đầu (còn giữ từ lần trước) không tính là đồng ý");
    Thread.Sleep(450); Press(K, Ctrl, Dlg()); Expect(!d1.IsCompleted, "phím: Ctrl+Enter còn giữ không tính là đồng ý");
    Press(K, on: Dlg()); Expect(d1.IsCompleted && d1.Result, "phím: Enter = đồng ý");
    var d2 = Dialog.Confirm("Thử", "Đồng ý?"); Pump(); Press(Avalonia.Input.Key.Escape, on: Dlg()); Expect(d2.IsCompleted && !d2.Result, "phím: Esc = bỏ");
    var d3 = Dialog.Confirm("Xóa", "Xóa?", "Xóa", danger: true); Pump(); Thread.Sleep(450); Press(K, on: Dlg()); Expect(!d3.IsCompleted, "phím: hộp thoại xóa không nhận Enter");
    Press(Avalonia.Input.Key.Escape, on: Dlg()); Dialog.AutoAnswer = true;
    Expect(w.OwnedWindows.Count == 0, "phím: hộp thoại đóng hết");

    // ----- Các phím mở màn -----
    foreach (var (k, t) in new[] { (Avalonia.Input.Key.F6, "Cấp phát cho tổ"), (Avalonia.Input.Key.F7, "Nhập thành phẩm"), (Avalonia.Input.Key.F8, "Đóng thùng / kiện"), (Avalonia.Input.Key.F9, "Xuất thành phẩm") })
    { Press(k); Expect(w.CurrentScreen?.NavTitle == t, $"phím: {k} mở {t} ({w.CurrentScreen?.NavTitle})"); }
    Go("Tồn hiện tại"); Press(Avalonia.Input.Key.F, Ctrl); Expect(Foc() is TextBox ff && ff.Watermark?.StartsWith("Tìm") == true, "phím: Ctrl+F đến ô tìm của màn");
    x.Stock.DeleteDraft(did, "kiểm thử"); x.Delete.DeleteOrder(oid);
    LongTable(shotDir);
}
// ---- Bảng dài (mục 86): thấy từ 11 dòng không phải cuộn; cuộn thì tên cột và thanh nút vẫn đứng yên; ô đang gõ không bị che ----
void LongTable(string shotDir)
{
    var kh = x.Cat.AddCustomer("KH_DAI", "Khách nhiều NPL"); var mats = Enumerable.Range(1, 30).Select(n => $"DAI_{n:00}").ToList();
    foreach (var m in mats) x.Cat.AddMaterial(m, "Nguyên phụ liệu " + m, "cái", kh);
    Go("Phiếu nhập"); Pick(All<ComboBox>().First(c => c.Items.Cast<object>().Any(o => o.ToString()!.StartsWith("KH_DAI"))), "KH_DAI");
    var sv = w.CurrentScreen!.Scroller!; var q = All<TextBox>().Where(t => t.Classes.Contains("rc-qty")).ToList();
    var head = All<Border>().First(b => b.Classes.Contains("sticky-head"));
    double Y(Control c) => Avalonia.VisualExtensions.TranslatePoint(c, default, sv)!.Value.Y;
    var seen = q.Count(t => Y(t) >= 0 && Y(t) + t.Bounds.Height <= sv.Viewport.Height);
    Expect(q.Count == 30 && seen >= 11, $"bố cục: Phiếu nhập thấy {seen} dòng NPL không phải cuộn (cửa sổ {w.ClientSize.Width:0}×{w.ClientSize.Height:0}, cần ≥ 11)");
    KeyNav.Focus(q[0]); Pump();
    foreach (var _ in Enumerable.Range(0, 24)) { Keys("5"); Press(Avalonia.Input.Key.Enter); }
    Expect(Foc() == q[24] && sv.Offset.Y > 0 && Y(q[24]) + q[24].Bounds.Height <= sv.Viewport.Height, "bố cục: gõ tới dòng 25 màn tự cuộn theo, ô đang đứng không bị thanh nút che");
    Expect(Math.Abs(Y(head)) < 1, $"bố cục: cuộn bảng dài, hàng tên cột vẫn ở trên đầu (lệch {Y(head):0})");
    Expect(HasTextAny("24 / 30 dòng có số lượng"), "bố cục: thanh đáy đếm dòng ngay khi gõ");
    Shot(w, shotDir + "_bang_dai_cuon");
    foreach (var _ in Enumerable.Range(0, 24)) Press(Avalonia.Input.Key.Up);
    Expect(Foc() == q[0] && Y(q[0]) >= head.Bounds.Height - 1, "bố cục: mũi tên lên về dòng đầu, ô không khuất sau tên cột");
    // đối chiếu chứng từ: sửa số chứng từ → cột Lệch, nền màu, ô ghi chú, thanh đáy báo
    var dq = All<TextBox>().Where(t => t.Classes.Contains("rc-docqty")).ToList(); KeyNav.Focus(dq[1]); Pump(); Keys("8");
    Expect(HasTextAny("1 dòng lệch chứng từ") && w.GetVisualDescendantsTexts().Contains("-3") && All<TextBox>().Count(t => t.Classes.Contains("rc-note") && t.IsEffectivelyVisible) == 1,
        "phiếu nhập: thực nhận 5, chứng từ 8 → Lệch -3, mở ô ghi chú đúng dòng đó");
    Shot(w, shotDir + "_bang_dai_lech");
    Go("Cấp phát cho tổ");   // menu: màn cần rộng tự thu gọn khi cửa sổ hẹp, sang màn thường thì mở lại; người dùng tự chọn thì giữ theo ý người dùng
    var auto = w.MenuCollapsed; Go("Tồn hiện tại"); var back = w.MenuCollapsed;
    Expect(auto && !back, "menu: tự thu gọn ở màn nhập liệu, mở lại ở màn khác");
    x.Delete.DeleteUnusedMaterials(kh); x.Delete.DeleteCustomer(kh);
}
decimal? Num2(string? t) { try { return string.IsNullOrWhiteSpace(t) ? null : Ui.Dec(t, "số"); } catch (BusinessException) { return null; } }
if (Environment.GetEnvironmentVariable("QLNPL_SMOKE_KEYS_ONLY") == "1")
{   // chạy nhanh khi sửa phím tắt (cổng phát hành chạy cùng khối này trong lượt đầy đủ)
    KeyboardAndBom("k"); errors.AddRange(logErrors);
    Console.WriteLine(errors.Count == 0 ? "KHÔNG CÓ LỖI (chỉ phần bàn phím)" : "LỖI:\n" + string.Join("\n", errors));
    return errors.Count == 0 ? 0 : 1;
}

// ---- Chế độ KIỂM TRA NÂNG CẤP: mở dữ liệu do các bản đã phát hành tạo ra (tests/fixtures/nang_cap) bằng bản mới ----
if (Environment.GetEnvironmentVariable("QLNPL_UPGRADE_DIR") is { Length: > 0 } upDir)
{
    var latest = Schema.Migrations.Length;
    var fixtures = Directory.GetFiles(upDir, "*.db.gz").OrderBy(f => f).ToList();
    Expect(fixtures.Count > 0, $"nâng cấp: có {fixtures.Count} tệp dữ liệu mẫu");
    long Count(SqliteConnection c, string t) => Convert.ToInt64(Db.Scalar(c, $"SELECT COUNT(*) FROM \"{t}\""));
    foreach (var gz in fixtures)
    {
        var tag = Path.GetFileName(gz).Replace(".db.gz", "");
        foreach (var customer in new[] { false, true })
        {
            var ed = customer ? "bản Khách hàng (mã hóa theo máy)" : "bản Quản trị";
            var dir = Path.Combine(Path.GetTempPath(), "qlnpl_upg_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
            var db = Path.Combine(dir, "data.db");
            using (var gi = new System.IO.Compression.GZipStream(File.OpenRead(gz), System.IO.Compression.CompressionMode.Decompress)) using (var fo = File.Create(db)) gi.CopyTo(fo);
            int oldVer; Dictionary<string, long> before;
            using (var c0 = Db.Connect(db, null))
            {
                oldVer = Convert.ToInt32(Db.Scalar(c0, "PRAGMA user_version"));
                before = Db.Query(c0, "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'", r => r.GetString(0)).ToDictionary(t => t, t => Count(c0, t));
            }
            SqliteConnection.ClearAllPools();
            Edition.IsLite = false; Edition.IsAdmin = !customer; Edition.Apply(); MachineLock.Reset();
            var logAt = logErrors.Count;
            try { x = App.OpenData(dir, customer ? DataVault.Prepare(dir, MachineIdentity.Current) : null); App.X = x; }
            catch (Exception ex) { Expect(false, $"nâng cấp {tag} – {ed}: mở được dữ liệu cũ (v{oldVer}) | {ex.GetType().Name}: {ex.Message}"); continue; }
            var ver = Convert.ToInt32(Db.Scalar(x.C, "PRAGMA user_version"));
            var integ = string.Join(";", Db.Query(x.C, "PRAGMA integrity_check", r => r.GetString(0)));
            var fk = Db.Query(x.C, "PRAGMA foreign_key_check", r => r.GetString(0)).Count;
            var lost = before.Where(kv => Count(x.C, kv.Key) < kv.Value).Select(kv => $"{kv.Key} {kv.Value}→{Count(x.C, kv.Key)}").ToList();
            var bad = (IntegrityService.LastResult ?? new()).Where(i => i.Level == "Lỗi").Select(i => i.Message).ToList();
            var backedUp = oldVer >= latest || (Directory.Exists(Path.Combine(dir, "backups")) && Directory.GetFiles(Path.Combine(dir, "backups"), "TruocNangCap_*").Length > 0);
            Expect(ver == latest && integ == "ok" && fk == 0 && lost.Count == 0 && bad.Count == 0 && backedUp && logErrors.Count == logAt,
                $"nâng cấp {tag} – {ed}: v{oldVer} → v{ver}/{latest}, toàn vẹn {integ}, khóa ngoại hỏng {fk}, " +
                $"mất dòng [{string.Join(", ", lost)}], lỗi số liệu [{string.Join("; ", bad.Take(3))}], sao lưu trước nâng cấp {(backedUp ? "có" : "KHÔNG")}" +
                (logErrors.Count > logAt ? $", nhật ký lỗi: {logErrors[^1]}" : ""));
            w = new MainWindow { Width = size[0], Height = size[1] }; App.Main = w; w.Show(); Pump();
            if (!x.Pin.HasPin) x.Pin.SetPin("1234");
            Expect(w.TryUnlock("1234"), $"nâng cấp {tag} – {ed}: mở khóa bằng PIN cũ");
            Pump();
            Crawl($"nâng cấp {tag} – {ed}");
            w.Close(); x.C.Dispose(); SqliteConnection.ClearAllPools(); MachineLock.Reset();
        }
    }
    Console.WriteLine(logErrors.Count == 0 ? "NHẬT KÝ LỖI: trống" : $"NHẬT KÝ LỖI: {logErrors.Count} lỗi bất ngờ");
    errors.AddRange(logErrors.Distinct().Select(e => "NHẬT KÝ LỖI: " + e));
    Console.WriteLine(errors.Count == 0 ? "KHÔNG CÓ LỖI" : "LỖI:\n" + string.Join("\n", errors));
    return errors.Count == 0 ? 0 : 1;
}
TextBox Box(string watermark, int nth = 0) => All<TextBox>().Where(t => t.Watermark == watermark).ElementAt(nth);
void Type(string watermark, string text, int nth = 0) { Box(watermark, nth).Text = text; Pump(); }
void Pick(ComboBox cb, string startsWith) { cb.SelectedItem = cb.Items.Cast<object>().First(o => o.ToString()!.StartsWith(startsWith)); Pump(); }
void Expect(bool cond, string what) { if (!cond) errors.Add("SAI: " + what + " | trạng thái: " + w.StatusText + " | hộp thoại: " + Dialog.LastMessage); else Console.WriteLine("đúng: " + what); }

Go("Khách hàng"); Type("Mã", "KH03"); Type("Tên khách hàng", "Thời trang An Phú"); Click("Lưu khách hàng");
Expect(x.Q.Customers().Any(c => c.Code == "KH03"), "lưu khách hàng KH03");
Type("Mã", "KH04"); Type("Tên khách hàng", "Khách thử"); Type("Địa chỉ", "12 Nguyễn Huệ, Q.1, TP.HCM"); Type("Điện thoại", "abc");
Click("Lưu khách hàng"); Expect(!x.Q.Customers().Any(c => c.Code == "KH04") && (Dialog.LastMessage ?? "").Contains("Số điện thoại không hợp lệ"), "khách hàng: chặn điện thoại sai định dạng");
Type("Điện thoại", "0909 123 456");
foreach (var cu in x.Q.Customers()) x.Cat.UpdateCustomerContact(cu.Id, "12 Nguyễn Huệ, Q.1, TP.HCM", "0909 123 456");
Expect(x.Q.Customers().Any(c => c.Code == "KH03"), "thêm khách hàng");

Go("Nguyên phụ liệu"); Pick(All<ComboBox>().First(), "KH03"); Type("Mã NPL", "AP_VAI"); Type("Tên", "Vải An Phú"); Type("ĐVT", "m"); Click("Lưu NPL mới");
Expect(x.Q.Materials().Any(m => m.Code == "KH03-AP_VAI" && m.CustomerCode == "KH03"), "thêm NPL gắn khách hàng: mã tự thêm tiền tố mã KH (AP_VAI → KH03-AP_VAI)");
Type("Mã NPL", "AP_CHI"); Type("Tên", "Chỉ"); Type("ĐVT", "cuộn");
Pick(All<ComboBox>().First(), "KH03"); Click("Lưu NPL mới");

Go("Đơn hàng");
var sizeBoxes = All<TextBox>().Where(t => t.Watermark == "0").ToList();
// Dán thật qua clipboard (Ctrl+V): khối 2 × 2 ô vào lưới vóc (110, 120) × chiều cao (56, 60) từ ô 110/56
var clip = TopLevel.GetTopLevel(w)?.Clipboard;
if (clip is not null)
{
    var setT = clip.SetTextAsync("10\t\r\n\t5\r\n");
    for (var k = 0; k < 200 && !setT.IsCompleted; k++) Pump();
    sizeBoxes[0].Focus(); sizeBoxes[0].Paste();
    for (var k = 0; k < 500 && sizeBoxes[2].Text != "5"; k++) { Pump(); Thread.Sleep(5); }   // clipboard bất đồng bộ: chờ đến khi dán xong (tối đa ~3 giây)
    Expect(sizeBoxes[0].Text == "10" && sizeBoxes[2].Text == "5", $"dán Excel qua clipboard vào lưới size của đơn (ô 1 = {sizeBoxes[0].Text}, ô 3 = {sizeBoxes[2].Text})");
}
else Console.WriteLine("(bỏ qua: môi trường không có clipboard)");
sizeBoxes[0].Text = "10"; sizeBoxes[2].Text = "5"; Pump();
Click("Lưu đơn");
Expect(x.Q.Orders().Count == 2 && x.Q.Orders().First().TotalSets == 15, "lập đơn từ giao diện (15 bộ)");
Shot(w, "900_don_moi");
// Lưới size dạng ma trận Vóc × Chiều cao
Go("Lưới size"); PickRadio("Vóc × Chiều cao (ma trận)"); Type("Mã lưới", "G_MT"); Type("Tên lưới", "Trẻ em ma trận");   // mục 78 UX-06: kiểu lưới mặc định theo lưới khai gần nhất
Type("vd. 100-150/10 hoặc 100; 110; 120", "110-130/10"); Type("vd. 52-68/4 hoặc 52; 56; 60", "56-64/4"); Click("Tạo ma trận");
var off = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(w).OfType<CheckBox>().First(c => (c.Content as TextBlock)?.Text == "130/56"); off.IsChecked = false; Pump();
Shot(w, "900b_luoi_size_ma_tran");
Click("Lưu lưới mới");
var mt = x.Q.Grids().FirstOrDefault(g => g.Code == "G_MT");
Expect(mt is not null && x.Cat.GridItems(mt.Id).Count == 8 && x.Cat.GridItems(mt.Id).All(i => i.IsMatrix), "tạo lưới ma trận 3 vóc × 3 chiều cao bỏ 130/56 → 8 size");
// Vóc dạng khoảng (vòng ngực 80-84)
Go("Lưới size"); PickRadio("Vóc × Chiều cao (ma trận)"); Type("Mã lưới", "G_KHOANG"); Type("Tên lưới", "Vóc khoảng");
Type("vd. 100-150/10 hoặc 100; 110; 120", "80-84;88-92;136-140"); Type("vd. 52-68/4 hoặc 52; 56; 60", "146;152"); Click("Tạo ma trận");
Click("Lưu lưới mới");
var gk = x.Q.Grids().FirstOrDefault(g => g.Code == "G_KHOANG");
Expect(gk is not null && x.Cat.GridItems(gk.Id).Count == 6 && x.Cat.GridItems(gk.Id).Any(i => i.Code == "80-84/146"), "lưới size: vóc dạng khoảng 80-84 → size 80-84/146 (6 size)");
// Thêm size vào lưới đang dùng (G_VOC của MH-2204)
{
    Go("Lưới size");
    var gg = All<DataGrid>().First();
    for (var i = 0; i < 20 && !All<TextBlock>().Any(t => t.Text == "Thêm size vào lưới G_VOC"); i++) { gg.SelectedIndex = i; Pump(); gg = All<DataGrid>().First(); }
    Expect(All<TextBlock>().Any(t => t.Text == "Thêm size vào lưới G_VOC") && All<TextBlock>().Any(t => (t.Text ?? "").StartsWith("Lưới đang dùng: chỉ thêm")), "lưới size: lưới đang dùng có thẻ Thêm size");
    Type("vd. 112-116 hoặc 140; 150", "140"); Type("vd. 146-152; 158-164", "60;64");
    Expect(All<TextBlock>().Any(t => t.Text == "Sẽ thêm 2 size: 140/60, 140/64"), "lưới size: xem trước size sẽ thêm");
    { var h0 = w.Height; w.Height = 1700; Pump(); Shot(w, "900b2_them_size_luoi_dang_dung"); w.Height = h0; Pump(); }
    Click("Thêm size");
    var gv = x.Q.Grids().First(g => g.Code == "G_VOC");
    Expect(x.Cat.GridSizes(gv.Id).Contains("140/64") && x.Cat.GridSizes(gv.Id).Count == 6, "lưới size: thêm 2 size vào lưới đang dùng (G_VOC → 6 size)");
    var o13 = x.Q.Orders().First(o => o.No == "DH-0413");
    var lines13 = x.Orders.LoadLines(o13.Id).Append(new OrderLine("140/64", 3)).ToList();
    Expect(x.Adjust.Preview(o13.Id, lines13).CanApply, "lưới size: đơn lập trước đặt thêm size mới được (điều chỉnh đơn)");
}
Go("Đơn hàng"); Shot(w, "900c_don_hang_ma_tran");

Go("BOM & định mức"); Click("Lưu phiên bản mới");
Expect(x.Q.BomVersions(x.Bom.Find(x.Q.Variants(x.Q.Products().First(p => p.Code == "MH-2204").Id)[0].Id, BomType.ToCat)!.Value).Count == 2, "lưu phiên bản BOM mới từ các dòng nạp sẵn");
// Bảng dòng giống file mẫu: Mã NPL | Size code | Số lượng | Kích thước | Đơn vị | Vị trí | Hao hụt
TextBox Cell(string cls, int i) => All<TextBox>().Where(t => t.Classes.Contains(cls)).ElementAt(i);
void SetCell(string cls, int i, string v) { Cell(cls, i).Text = v; Pump(); }
var mat0 = All<ComboBox>().First(cb => cb.Classes.Contains("bom-mat")).SelectedItem!.ToString()!.Split(' ')[0];
var nRows = All<ComboBox>().Count(cb => cb.Classes.Contains("bom-mat"));
while (All<ComboBox>().Count(cb => cb.Classes.Contains("bom-mat")) > 1) { All<Button>().Last(b => (b.Content as string) == "✕").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Pump(); }
SetCell("bom-size", 0, "V:110"); SetCell("bom-qty", 0, "1,2"); SetCell("bom-dim", 0, "");
Click("+ Thêm dòng"); Click("+ Thêm dòng");
var bm = All<ComboBox>().Where(cb => cb.Classes.Contains("bom-mat")).ToList();
Pick(bm[1], mat0); Pick(bm[2], mat0);
SetCell("bom-size", 1, "V:120"); SetCell("bom-qty", 1, "1,3"); SetCell("bom-size", 2, "V:130"); SetCell("bom-qty", 2, "1,4");
Shot(w, "900a_bom_theo_voc");
Click("Lưu phiên bản mới");
var aoBom = x.Bom.Find(x.Q.Variants(x.Q.Products().First(p => p.Code == "MH-2204").Id)[0].Id, BomType.ToCat)!.Value;
var lastV = x.Q.BomVersions(aoBom).First().Id;
Expect(x.Q.BomLines(lastV).Count == 3 && x.Q.BomLines(lastV).All(l => l.Size.StartsWith("V:")) && x.Bom.Resolve(lastV).Single(r => r.Size == "130/64").Usage == 1.4m,
    "khai BOM theo vóc bằng size code V:110/V:120/V:130: size 130/64 tra ra 1,4");
var exp = All<Expander>().First(e => (e.Header as string)?.StartsWith("Xem định mức đã tra") == true);
exp.IsExpanded = true; Pump();
Shot(w, "900a2_bom_ma_tran_da_tra");
// Cùng một NPL ở 3 vị trí: Thân theo vóc + Tay theo chiều cao (2 chiếc × 25 cm) + Túi dùng chung (1 chiếc × 5 cm) → cộng dồn
Click("+ Thêm dòng"); Click("+ Thêm dòng");
bm = All<ComboBox>().Where(cb => cb.Classes.Contains("bom-mat")).ToList();
Pick(bm[3], mat0); Pick(bm[4], mat0);
SetCell("bom-qty", 3, "2"); SetCell("bom-qty", 4, "1");
Click("Lưu phiên bản mới");
Expect(w.StatusText.Contains("vị trí") && (Dialog.LastMessage ?? "").Contains("trùng"), "cùng NPL, cùng size, chưa ghi vị trí → báo trùng và hướng dẫn ghi vị trí (không lưu sai)");
for (var i = 0; i < 3; i++) SetCell("bom-part", i, "Thân");
SetCell("bom-part", 3, "Tay"); SetCell("bom-size", 3, "C:56;C:60;C:64"); SetCell("bom-dim", 3, "25");
SetCell("bom-part", 4, "Túi"); SetCell("bom-dim", 4, "5");
var units = All<ComboBox>().Where(cb => cb.Classes.Contains("bom-unit")).ToList();
Pick(units[3], "cm"); units = All<ComboBox>().Where(cb => cb.Classes.Contains("bom-unit")).ToList(); Pick(units[4], "cm");
Shot(w, "900a3_bom_mot_npl_nhieu_vi_tri");
Click("Lưu phiên bản mới");
var pv = x.Q.BomVersions(aoBom).First().Id;
var tay = x.Q.BomLines(pv).Where(l => l.Part == "Tay").ToList();
Expect(x.Q.BomLines(pv).Select(l => l.Part).Distinct().Count() == 3 && tay.Count == 3 && tay.All(l => l.Qty == 2 && l.Dim == 25 && l.DimUnit == "cm") &&
       x.Bom.Resolve(pv).Where(r => r.Size == "130/64").Sum(r => r.Usage ?? 0) == 1.4m + 0.5m + 0.05m,
    "một NPL 3 vị trí (vóc + chiều cao 2×25 cm + chung 1×5 cm): size 130/64 = 1,4 + 0,5 + 0,05; lưu số lượng và kích thước");
Expect(All<ComboBox>().Count(cb => cb.Classes.Contains("bom-mat")) == 5 && Cell("bom-size", 3).Text == "C:56;C:60;C:64",
    "sau khi lưu, bảng dòng nạp lại gộp size cùng số liệu (Tay: C:56;C:60;C:64 một dòng)");
Shot(w, "900a4_bom_hang_muc_da_tra");


// ---- Bộ lọc kiểu Excel (FilterGrid) ----
{
    var rows = new[]
    {
        new GridRow(new[] { "KH01-VAI", "Vải chính", "1.234,5", "02/12/2026" }), new GridRow(new[] { "KH01-CHI", "Chỉ may", "80", "30/11/2026" }),
        new GridRow(new[] { "KH01-KHOA", "Khóa", "1.000", "01/12/2026" }), new GridRow(new[] { "KH02-NUT", "Nút", "", "15/10/2026" }),
        new GridRow(new[] { "KH01-CUC", "Cúc", "9,5", "02/12/2026" })
    };
    var fg = new FilterGrid("test|loc", new[] { "Mã", "Tên", "Tồn", "Ngày" }, rows, new HashSet<int> { 2 }, totals: true);
    Expect(fg.VisibleRows.Count == 5, "bộ lọc: ban đầu hiện đủ 5 dòng");
    fg.State.SortCol = 2; fg.State.SortDesc = true; fg.Refresh();
    Expect(string.Join(",", fg.VisibleRows.Select(r => r.C[2])) == "1.234,5,1.000,80,9,5,", "bộ lọc: sắp xếp cột số theo giá trị (1.234,5 > 1.000 > 80 > 9,5), ô trống cuối");
    fg.State.SortCol = 3; fg.State.SortDesc = false; fg.Refresh();
    Expect(fg.VisibleRows.First().C[3] == "15/10/2026" && fg.VisibleRows.Last().C[3] == "02/12/2026", "bộ lọc: sắp xếp ngày dd/MM/yyyy theo thời gian");
    fg.State.Range[2] = (50m, 2000m); fg.Refresh();
    Expect(fg.VisibleRows.Count == 3, "bộ lọc: khoảng số 50 – 2.000 (bỏ ô trống)");
    fg.State.Range.Clear(); fg.State.Excluded[0] = new HashSet<string> { "KH02-NUT", "KH01-CHI" }; fg.Refresh();
    Expect(fg.VisibleRows.Count == 3 && fg.VisibleRows.All(r => r.C[0] != "KH02-NUT"), "bộ lọc: bỏ chọn giá trị");
    fg.State.Contains[1] = "c"; fg.Refresh();
    Expect(fg.VisibleRows.Count == 2, "bộ lọc: có chứa chữ (không phân biệt hoa thường)");
    fg.State.Clear(); fg.State.DateRange[3] = (new DateTime(2026, 12, 1), new DateTime(2026, 12, 2)); fg.Refresh();
    Expect(fg.VisibleRows.Count == 3, "bộ lọc: khoảng ngày 01/12 – 02/12/2026");
    fg.State.Clear(); fg.State.Search = "khóa"; fg.Refresh();
    Expect(fg.VisibleRows.Count == 1, "bộ lọc: tìm nhanh mọi cột");
    var again = new FilterGrid("test|loc", new[] { "Mã", "Tên", "Tồn", "Ngày" }, rows, new HashSet<int> { 2 });
    Expect(again.VisibleRows.Count == 1, "bộ lọc: giữ trạng thái khi màn hình vẽ lại");
    var host = new Window { Content = again.View, Width = 800, Height = 600 }; host.Show(); Pump();
    try { again.OpenFilterForTest(0); again.OpenFilterForTest(2); again.OpenFilterForTest(3); Pump(); Expect(true, "bộ lọc: mở được hộp lọc cột chữ, cột số, cột ngày"); }
    catch (Exception ex) { Expect(false, "bộ lọc: mở hộp lọc lỗi " + ex.Message); }
    host.Close(); FilterGrid.ResetAll();
    // Phân trang + ẩn/hiện cột + nhãn trạng thái
    var many = Enumerable.Range(1, 130).Select(i => new GridRow(new[] { $"M{i:000}", "NPL " + i, i.ToString(), "02/12/2026", i % 3 == 0 ? "Sắp hết" : "Bình thường" })).ToList();
    var pg = new FilterGrid("test|trang", new[] { "Mã", "Tên", "Tồn", "Ngày", "Mức tồn" }, many, new HashSet<int> { 2 });
    var host2 = new Window { Content = pg.View, Width = 900, Height = 700 }; host2.Show(); Pump();
    Expect(pg.VisibleRows.Count == 130 && pg.PageRows.Count == 100 && pg.PageText.StartsWith("Trang 1 / 2"), $"phân trang: 130 dòng → trang 1 có 100 dòng ({pg.PageText})");
    pg.State.Page = 1; pg.Refresh();
    Expect(pg.PageRows.Count == 30 && pg.PageRows[0].C[0] == "M101", "phân trang: trang 2 bắt đầu từ dòng 101");
    pg.State.PageSize = 25; pg.State.Page = 0; pg.Refresh();
    Expect(pg.PageRows.Count == 25 && pg.PageText.Contains("/ 6"), "phân trang: 25 dòng/trang → 6 trang");
    pg.State.Search = "M12"; pg.State.Page = 3; pg.Refresh();
    Expect(pg.PageRows.Count == 10 && pg.PageText == "10 dòng", $"phân trang: lọc còn 10 dòng → về 1 trang ({pg.PageRows.Count}, {pg.PageText})");
    try { pg.OpenColumnsForTest(); Pump(); Expect(true, "ẩn/hiện cột: mở được hộp chọn cột"); } catch (Exception ex) { Expect(false, "ẩn/hiện cột lỗi " + ex.Message); }
    pg.State.Hidden.Add(3); host2.Close();
    var pg2 = new FilterGrid("test|trang", new[] { "Mã", "Tên", "Tồn", "Ngày", "Mức tồn" }, many, new HashSet<int> { 2 });
    Expect(!pg2.ColumnVisible(3) && pg2.ColumnVisible(4), "ẩn/hiện cột: cột đã ẩn giữ nguyên khi vẽ lại");
    Expect(FilterGrid.StatusKind("Sắp hết") == "warn" && FilterGrid.StatusKind("Hết hàng") == "bad" && FilterGrid.StatusKind("Bình thường") == "ok", "nhãn trạng thái: màu theo mức tồn");
    FilterGrid.ResetAll();
}
// ---- Dán từ Excel ----
{
    var items = new List<SizeItem> { new("110/56", "110", "56"), new("110/60", "110", "60"), new("120/60", "120", "60") };
    var vals = new Dictionary<string, string>();
    var pn = SizeMatrix.ApplyPaste(items, vals, "110/56", "10\t20\r\n5\t6\r\n");
    Expect(pn == 3 && vals["110/56"] == "10" && vals["110/60"] == "20" && vals["120/60"] == "6" && !vals.ContainsKey("120/56"), "dán Excel: vùng ô vào lưới vóc × chiều cao (bỏ ô không có size)");
    vals.Clear();
    pn = SizeMatrix.ApplyPaste(items, vals, "110/56", "Size\tSố bộ\n110/60\t7\n120/60\t1.200\n");
    Expect(pn == 2 && vals["110/60"] == "7" && vals["120/60"] == "1.200", "dán Excel: 2 cột mã size | số bộ (bỏ dòng tiêu đề)");
    var sml = new List<SizeItem> { new("S", null, null), new("M", null, null), new("L", null, null) };
    vals.Clear(); pn = SizeMatrix.ApplyPaste(sml, vals, "S", "5\n6\n7");
    Expect(pn == 3 && vals["L"] == "7", "dán Excel: một cột số vào lưới size chữ (điền sang phải)");
    var pmats = new List<Opt<string>> { new("KH01-VAI – Vải", "KH01-VAI"), new("KH01-CHI – Chỉ", "KH01-CHI") };
    var plines = new List<LineState> { new() };
    var (f1, unk) = LinesEditor.ApplyPaste(plines, plines[0], "Mã NPL\tSL\nVAI\t12\nKH01-CHI\t3,5\nXYZ\t1\n", pmats);
    Expect(f1 == 2 && unk.SequenceEqual(new[] { "XYZ" }) && plines.Single(l => l.Mat == "KH01-VAI").Qty == "12" && plines.Single(l => l.Mat == "KH01-CHI").Qty == "3,5",
        "dán Excel: bảng dòng 'mã | số lượng' (mã ngắn tự khớp tiền tố KH, báo mã không có)");
    var (f2, _) = LinesEditor.ApplyPaste(plines, plines[0], "100\n200\n", pmats);
    Expect(f2 == 2 && plines[0].Qty == "100" && plines[1].Qty == "200", "dán Excel: một cột số điền từ dòng đang đứng xuống");
    var bl = new List<QuanLyNPL.App.Screens.BomScreen.LineEdit> { new() };
    var (f3, u3) = QuanLyNPL.App.Screens.BomScreen.ApplyPaste(bl, 0, "Mã NPL\tSize code\tSố lượng\tKích thước\tĐơn vị\tVị trí\tHao hụt\nVAI\t*\t2\t29\tCM\tTúi sườn\t5\nCHI\tV:110\t0,08\t\t\tMay\t\n", pmats);
    Expect(f3 == 2 && u3.Count == 0 && bl[0].Mat == "KH01-VAI" && bl[0].Dim == "29" && bl[0].Unit == "cm" && bl[0].Part == "Túi sườn" && bl[1].Sizes == "V:110",
        "dán Excel: nhiều dòng BOM đủ cột như file mẫu (bỏ tiêu đề, thêm dòng)");
}

Go("Phiếu nhập");
Pick(All<ComboBox>().First(cb => cb.Items.Cast<object>().Any(o => o.ToString()!.StartsWith("KH01"))), "KH01");
// Chọn khách hàng → điền sẵn mọi NPL; chỉ gõ số lượng dòng CHI, các dòng khác để trống
var matRows = All<TextBox>().Where(t => t.Classes.Contains("rc-qty")).ToList();
Expect(matRows.Count == x.Q.Materials(x.Q.Customers().First(c => c.Code == "KH01").Id).Count(m => m.Active), $"phiếu nhập điền sẵn {matRows.Count} NPL của KH01");
Expect(HasTextAny("Bên giao (khách hàng)") && HasTextAny("Lý do nhập") && !All<TextBox>().Any(t => t.Watermark as string == "Người giao"), "phiếu nhập gọn: bên giao = khách hàng, bên nhận = kho mặc định, lý do nhập");
matRows.First(t => t.Tag as string == "CHI").Text = "12"; Pump();
Click("Xác nhận nhập");
Expect(x.Stock.OnHand("CHI") == 16m, "nhập + xác nhận phiếu nhập (CHI 4 → 16)");

Go("Cấp phát cho tổ"); Pick(All<ComboBox>().First(), "DH-0412");
var actual = All<TextBox>().Where(t => t.Classes.Contains("issue-actual")).ToList();
foreach (var a in actual) a.Text = "0"; Pump();
actual[0].Text = "4,8"; Pump();
// Ctrl+S khi đang gõ thực cấp: lưu THỰC CẤP (nút Lưu của phiếu), không phải nút "Lưu nơi xuất/nhận" đứng trước trong khung
actual[0].Focus(); Pump();
w.Shortcut(Avalonia.Input.Key.S, Avalonia.Input.KeyModifiers.Control); Pump();
{
    var pxd = x.Q.Docs("OUT").First(d => d.Status == "DRAFT" && d.OrderNo == "DH-0412");
    Expect(x.Q.DocLines(pxd.Id).Any(l => l.Entered && l.Qty == 4.8m) , "phím tắt: Ctrl+S ở phiếu cấp nháp lưu thực cấp (không bấm nhầm Lưu nơi xuất/nhận)");
}
Click("Xác nhận xuất");
Expect(x.Stock.OnHand("CHI") == 11.2m, "xác nhận phiếu xuất (CHI 16 − 4,8)");
// Lập phiếu bằng lưới chủng loại × size: tổ cắt 2 tự điền phần còn lại cả bộ; chuyền may 2 may lẻ quần
TextBox? CellBox(string variant, string size) => All<TextBox>().FirstOrDefault(t => t.Classes.Contains("cell-input") && t.Tag as string == variant + "|" + size);
ComboBox ComboWith(string item, int nth = 0) => All<ComboBox>().Where(cb => cb.Items.Cast<object>().Any(o => o.ToString()!.StartsWith(item)) && !cb.Items.Cast<object>().Any(o => o.ToString() == "(chưa chọn)")).ElementAt(nth);   // bỏ qua ô nơi xuất/nhận của phiếu nháp
void Check(string content, bool on) { var cb = All<CheckBox>().First(c => (c.Content as TextBlock)?.Text == content); cb.IsChecked = on; Pump(); }
var dh0 = x.Q.Orders().First(o => o.No == "DH-0412").Id;
void NewIssue() { if (All<Button>().Any(b => b.Classes.Contains("doc-tab") && b.Classes.Contains("active") && (b.Content as string) != "Phiếu mới")) Click("Phiếu mới"); }   // đang ở phiếu nháp → sang phiếu mới (mục 86)
NewIssue(); Pick(ComboWith("TO-CAT-2"), "TO-CAT-2");
Shot(w, "901b_phieu_cap_to_cat_ca_bo");
Expect(All<TextBlock>().Any(t => (t.Text ?? "").Contains("lập phiếu nháp được, chưa xác nhận") || (t.Text ?? "").Contains("đủ tồn cho phiếu này")) && HasTextAny("NPL sẽ cấp") && HasTextAny("Sau cấp"),
    "cấp phát: bảng NPL sẽ cấp hiện trước khi lập phiếu (mục 77 UX-14)");
{ var h0 = w.Height; w.Height = 2300; Pump(); Shot(w, "901b2_npl_se_cap"); w.Height = h0; Pump(); }
Click("Lập phiếu nháp");
var pxCat2 = x.Q.Docs("OUT", dh0).FirstOrDefault(d => d.IssuePlace == "Tổ cắt 2" && d.Status == "DRAFT");
Expect(pxCat2 is not null && x.Issue.DocQuantities(pxCat2.Id).Sum(q => q.Qty) == 150m, "phiếu tổ cắt 2 cả bộ phần size còn lại (3 chủng loại × 50)");
Expect(x.Issue.Objects(dh0, IssueScopes.ToCat).All(ob => ob.Sizes.All(p => p.Remaining == 0)), "tổ cắt đã nhận đủ số lượng đơn");
NewIssue(); Pick(ComboWith("CHUYEN-2"), "CHUYEN-2");
Check("Tổ cắt", false); Check("Sản xuất", true);
Click("Xóa số lượng");
var aoCell = CellBox("AO_DO", "110/56");
Expect(aoCell is not null && w.GetVisualDescendantsTexts().Any(t => t == "còn 0"), "lưới cấp phát: ô áo đỏ 110/56 hiện còn 0 (chuyền 1 đã nhận đủ)");
aoCell!.Text = "5"; Pump();
Expect(aoCell.Classes.Contains("over") && w.GetVisualDescendantsTexts().Any(t => t == "vượt +5"), "lưới cấp phát: gõ vượt → ô đỏ \"vượt +5\"");
Click("Lập phiếu nháp");
var overDraft = x.Q.Docs("OUT", dh0).FirstOrDefault(d => d.IssuePlace == "Chuyền may 2" && d.Status == "DRAFT");
Expect(overDraft is not null && (Db.Scalar(x.C, "SELECT over_reason FROM stock_doc WHERE id=$i", null, ("$i", overDraft.Id)) as string) == "Kiểm thử tự động",
    "cấp vượt ô: hỏi lý do + PIN quản lý, ghi lý do lên phiếu");
if (overDraft is not null) { x.Stock.DeleteDraft(overDraft.Id, "kiểm thử"); Go("Kiểm tra đáp ứng"); Go("Cấp phát cho tổ"); NewIssue(); Pick(ComboWith("CHUYEN-2"), "CHUYEN-2"); }
Click("Xóa số lượng");
Pick(All<ComboBox>().First(cb => cb.Items.Cast<object>().Any(o => o.ToString()!.StartsWith("Điền chủng loại"))), "Điền chủng loại QUAN_DEN");
Shot(w, "901c_phieu_cap_san_xuat_le_chung_loai");
Click("Lập phiếu nháp");
Expect(x.Q.Docs("OUT", dh0).Any(d => d.IssuePlace == "Chuyền may 2" && d.Status == "DRAFT"), "lập phiếu chuyền may 2 lẻ chủng loại quần (120 quần)");
// Trọn gói A–Z cho tổ hoàn thiện ở đơn mới lập trên giao diện
Pick(All<ComboBox>().First(), x.Q.Orders().First(o => o.No != "DH-0412").No);
NewIssue(); Pick(ComboWith("HT"), "HT");
Check("Tổ cắt", true); Check("Sản xuất", true); Check("Đóng gói", true);
Shot(w, "901d_phieu_cap_tron_goi_A_Z");
Expect(w.GetVisualDescendantsTexts().Contains("Bộ (BOM theo bộ)"), "trọn gói có Đóng gói (theo bộ) → lưới có dòng bộ");
// Chủng loại chưa có BOM: hiện ⚠, cảnh báo và chặn lập phiếu (không bỏ qua âm thầm)
var mh5 = x.Cat.AddProduct(x.Q.Customers().First(c => c.Code == "KH01").Id, "MH-2205", "Bộ thể thao", x.Q.Products().First(pp => pp.Code == "MH-2204").GridId);
var aoTt = x.Cat.AddVariant(mh5, "AO_TT", "Áo thể thao", "Áo", 1); var quanTt = x.Cat.AddVariant(mh5, "QUAN_TT", "Quần thể thao", "Quần", 1);
x.Bom.AddVersion(x.Bom.CreateBom(aoTt, BomType.ToCat), new DateTime(2026, 1, 5), new[] { new BomLineInput("VAI_DO", "*", 1m) });
x.Bom.AddVersion(x.Bom.CreateBom(quanTt, BomType.ToCat), new DateTime(2026, 1, 5), new[] { new BomLineInput("VAI_DEN", "*", 1m) });
x.Bom.AddVersion(x.Bom.CreateBom(aoTt, BomType.SanXuat), new DateTime(2026, 1, 5), new[] { new BomLineInput("CHI", "*", 0.02m) });   // quần thể thao CHƯA khai báo BOM sản xuất
x.Orders.CreateOrder(mh5, "DH-0414", new DateTime(2026, 4, 5), new[] { new OrderLine("110/56", 10) });
Go("Kiểm tra đáp ứng"); Go("Cấp phát cho tổ");
Pick(All<ComboBox>().First(), "DH-0414");
NewIssue(); Pick(ComboWith("CHUYEN-2"), "CHUYEN-2");
Check("Tổ cắt", false); Check("Sản xuất", true);
Shot(w, "901e_canh_bao_chung_loai_chua_co_BOM");
Expect(w.GetVisualDescendantsTexts().Any(t => t.StartsWith("QUAN_TT – Quần thể thao") && t.EndsWith("⚠")), "hiện chủng loại thiếu BOM kèm ⚠");
Expect(w.GetVisualDescendantsTexts().Any(t => t.Contains("QUAN_TT chưa có BOM Sản xuất")) && CellBox("QUAN_TT", "110/56") is null, "chủng loại thiếu BOM: cảnh báo, ô không nhập được (không bỏ qua âm thầm)");
Expect(All<Button>().Any(b => (b.Content as string) == "Lập phiếu nháp") && CellBox("AO_TT", "110/56") is not null, "áo (đủ BOM) vẫn lập phiếu được");
Shot(w, "901_sau_xuat");
// Chi tiết đơn: bảng số lượng chủng loại × size (chiếc) có tổng sản phẩm theo size / chủng loại, số bộ đồng bộ; tiến độ theo ô từng khâu
w.Open("Chi tiết đơn hàng", new QuanLyNPL.App.Screens.OrderDetailScreen(dh0)); Pump();
Expect(All<Control>().Any(c => c.Classes.Contains("order-matrix")) && w.GetVisualDescendantsTexts().Contains("Tổng sản phẩm") && w.GetVisualDescendantsTexts().Contains("Số bộ đồng bộ")
    && w.GetVisualDescendantsTexts().Any(t => t.StartsWith("360 sản phẩm (3 chủng loại × 4 size)")), "chi tiết đơn: bảng chủng loại × size có tổng sản phẩm (360) và số bộ đồng bộ");
All<Button>().First(b => b.Content as string == "Đã cấp Tổ cắt").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Pump();
Expect(All<Control>().Any(c => c.Classes.Contains("order-progress")) && w.GetVisualDescendantsTexts().Any(t => t.StartsWith("Đã cấp Tổ cắt: 210 / 360 sản phẩm") && t.EndsWith("đang ở phiếu nháp: 150")),
    "chi tiết đơn: tiến độ đã cấp Tổ cắt theo ô (210/360 đã xác nhận, 150 đang ở phiếu nháp tổ cắt 2)");
Shot(w, "901g2_chi_tiet_don_chung_loai_size");

w.Open("Tra cứu nhanh", new QuanLyNPL.App.Screens.SearchScreen("DH-0412")); Pump();
Expect(All<Button>().Any(b => b.GetVisualDescendantsTexts().Contains("DH-0412")), "tra cứu nhanh tìm thấy đơn DH-0412");
Shot(w, "901f_tra_cuu_nhanh");
QuanLyNPL.App.Screens.SearchScreen.Go(x.Q.Search("DH-0412").First(h => h.Kind == "Đơn hàng")); Pump();
Expect(w.GetVisualDescendantsTexts().Any(t => t.Contains("DH-0412")), "bấm kết quả → mở màn đơn hàng");
Go("Cân đối tổ"); Shot(w, "901g_can_doi_to");
// Thu hồi việc về kho (gia công / chuyền → kho → cấp lại chuyền khác): trả số sản phẩm chưa làm + NPL theo định mức, đơn có lại phần đó để cấp
{
    decimal RemAo() => x.Issue.Objects(dh0, IssueScopes.SanXuat).First(ob => ob.Code == "AO_DO").Sizes.First(p => p.Size == "110/56").Remaining;
    var rem0 = RemAo(); var chi0 = x.Stock.OnHand("CHI");
    Go(QuanLyNPL.App.Screens.ReturnScreen.TabTra); Pick(All<ComboBox>().First(), "DH-0412");
    Expect(!HasTextAny("Thu hồi việc về kho") && All<Button>().Count(b => b.Classes.Contains("tab")) == 5, "dư – thiếu của tổ: 5 thẻ, mỗi lần một biểu mẫu");
    Click(QuanLyNPL.App.Screens.ReturnScreen.TabThuHoi);
    Pick(All<ComboBox>().Last(cb => cb.Items.Cast<object>().Any(o => o.ToString()!.StartsWith("Chuyền may 1"))), "Chuyền may 1");
    var rc = CellBox("AO_DO", "110/56");
    Expect(rc is not null && HasTextAny("Thu hồi việc về kho"), "thu hồi việc: lưới chủng loại × size của nơi đã nhận (ô áo đỏ 110/56)");
    rc!.Text = "10"; Pump();
    Type("vd. Gia công chậm, chuyển chuyền nội bộ", "Chuyền 1 quá tải, chuyển chuyền 2 làm");
    rc.BringIntoView(); Pump();
    Shot(w, "901h_thu_hoi_viec_lap");
    Click("Tạo phiếu thu hồi nháp");
    var th = x.Q.Docs("RETURN", dh0).FirstOrDefault(d => d.Status == "DRAFT" && d.Note?.StartsWith("Thu hồi việc") == true);
    Expect(th is not null && All<TextBox>().Any(t => t.Classes.Contains("recall-actual")) && HasTextAny("Sản phẩm thu hồi"),
        "thu hồi việc: phiếu nháp điền sẵn NPL theo định mức, sửa được NPL thực trả");
    Shot(w, "901i_thu_hoi_viec_nhap");
    Click("Xác nhận");
    Expect(x.Q.Docs("RETURN", dh0).Any(d => d.Id == th!.Id && d.Status == "CONFIRMED") && RemAo() == rem0 + 10 && x.Stock.OnHand("CHI") == chi0,
        $"thu hồi việc: xác nhận → đơn có lại 10 áo để cấp ({rem0} → {RemAo()}); CHI đếm được 0,2 cuộn làm tròn xuống 0 (không nhập số lẻ vào kho)");
    Expect(x.Q.Docs("RETURN", dh0).Any(d => d.Id == th!.Id) && w.GetVisualDescendantsTexts().Any(t => t == "Thu hồi việc"), "danh sách phiếu ghi loại Thu hồi việc");
    Shot(w, "901j_thu_hoi_viec_xong");
    // việc tiếp theo sau thu hồi: cấp lại phần vừa thu hồi cho nơi khác – một nút ngay trên thanh trạng thái, mở đúng đơn
    Expect(All<Button>().Any(b => (b.Content as string) == "Cấp lại cho nơi khác"), "thu hồi việc: thanh trạng thái có nút Cấp lại cho nơi khác");
    if (All<Button>().Any(b => (b.Content as string) == "Cấp lại cho nơi khác"))
    {
        Click("Cấp lại cho nơi khác");
        Expect(w.CurrentScreen is QuanLyNPL.App.Screens.IssueScreen && All<ComboBox>().Any(cb => cb.SelectedItem?.ToString()?.StartsWith("DH-0412") == true),
            "thu hồi việc: nút Cấp lại mở Cấp phát cho tổ đúng đơn");
    }
    x.Stock.Reverse(th!.Id, "kiểm thử: trả lại như cũ", "HUY-TH");   // hoàn nguyên để các bước sau giữ số liệu cũ
    Expect(RemAo() == rem0 && x.Stock.OnHand("CHI") == chi0, "hủy phiếu thu hồi: số đã cấp và tồn trở lại như cũ");
    // Hai phiếu thu hồi nháp: số "thực trả" đang sửa dở của phiếu này không được mang sang phiếu khác khi đổi phiếu đang chọn
    var pl1 = x.Issue.IssuedPlaces(dh0).First(p => p.Name.StartsWith("Chuyền may 1")).Id;
    var tys = x.Issue.RecallCapacity(dh0, pl1).Types;
    var r1 = x.Issue.CreateRecall(dh0, pl1, tys, new[] { new IssueCell("AO_DO", "110/56", 10) }, "TH-T1", "kiểm thử phiếu 1");
    var r2 = x.Issue.CreateRecall(dh0, pl1, tys, new[] { new IssueCell("AO_DO", "110/56", 4) }, "TH-T2", "kiểm thử phiếu 2");
    var chi2 = x.Q.DocLines(r2).First(l => l.Material == "CHI").Qty;
    Go(QuanLyNPL.App.Screens.ReturnScreen.TabThuHoi); Pick(All<ComboBox>().First(), "DH-0412");
    void SelDoc(long id) { var dg = All<DataGrid>().First(g => g.ItemsSource is IEnumerable<GridRow> rs && rs.Any(r => (r.Tag as DocRow)?.Id == id)); dg.SelectedItem = dg.ItemsSource!.Cast<GridRow>().First(r => (r.Tag as DocRow)?.Id == id); Pump(); }
    SelDoc(r1);
    All<TextBox>().First(t => t.Classes.Contains("recall-actual")).Text = "0,15"; Pump();   // sửa dở, chưa lưu
    SelDoc(r2);
    Expect(All<TextBox>().First(t => t.Classes.Contains("recall-actual")).Text == Ui.N(chi2), $"thu hồi việc: đổi sang phiếu nháp khác → ô thực trả hiện số của phiếu đó ({Ui.N(chi2)}), không mang số sửa dở của phiếu trước");
    Click("Xác nhận");
    Expect(x.Q.Docs("RETURN", dh0).Any(d => d.Id == r2 && d.Status == "CONFIRMED") && x.Q.DocLines(r2).First(l => l.Material == "CHI").Qty == chi2,
        $"thu hồi việc: xác nhận phiếu 2 ghi đúng NPL thực trả của phiếu 2 (CHI {Ui.N(x.Q.DocLines(r2).First(l => l.Material == "CHI").Qty)}, đúng {Ui.N(chi2)})");
    x.Stock.Reverse(r2, "kiểm thử: trả lại như cũ", "HUY-TH2"); x.Stock.DeleteDraft(r1, "kiểm thử"); Pump();
    Expect(RemAo() == rem0 && x.Stock.OnHand("CHI") == chi0, "hủy hai phiếu thu hồi thử: số đã cấp và tồn trở lại như cũ");
}
// Gói cấu hình mã hàng: xuất (ký bằng khóa thử) rồi cài
{
    var (priv, pub) = ConfigService.NewKeyPair();
    var keyPath = Path.Combine(dataDir, "khoa_thu.pem"); File.WriteAllText(keyPath, priv);
    var pkgPath = Path.Combine(dataDir, "goi.qlnpl");
    Go("Gói cấu hình mã hàng");
    var cs = All<QuanLyNPL.App.Screens.ConfigScreen>().First();
    var p04 = x.Q.Products().First(p => p.Code == "MH-2204");
    var mThis = x.Config.SaveMachine(MachineIdentity.Current.Code.Replace("-", " ").ToLowerInvariant(), "Máy thử nghiệm");
    Expect(x.Config.Machines().Single().Fp == MachineIdentity.Current.Fp, "lưu máy khách từ mã máy dán vào (chấp nhận khoảng trắng / chữ thường)");
    cs.ExportTo(p04.Id, 1, keyPath, pkgPath, mThis.Code); Pump();
    Expect(File.Exists(pkgPath) && w.StatusText.Contains("Đã xuất gói phiên bản 1"), "xuất gói cấu hình mã hàng MH-2204 (đã ký)");
    cs.LoadPackage(pkgPath, new[] { pub }); Pump();
    Shot(w, "907a_goi_cau_hinh_xem_truoc");
    Click("Cài gói");
    Expect(x.Config.Installed().Any(i => i.ConfigId.EndsWith("/MH-2204") && i.Version == 1), "cài gói cấu hình, ghi vào danh sách gói đã cài");
    cs.LoadPackage(pkgPath); Pump();   // khóa phát hành thật không khớp khóa thử → từ chối
    Expect((Dialog.LastMessage ?? w.StatusText).Contains("không do nhà cung cấp phát hành"), "gói ký bằng khóa không tin cậy bị từ chối");
    Shot(w, "907b_goi_cau_hinh_da_cai");

    // Gói nhiều mã hàng: tích nhiều mã → một tệp; khách cài một lần (tất cả hoặc không mã nào)
    Go("Gói cấu hình mã hàng"); cs = All<QuanLyNPL.App.Screens.ConfigScreen>().First();
    var withBom = x.Q.Products().Where(p => x.Q.Boms(p.Id).Any(b => x.Q.BomVersions(b.Id).Count > 0)).ToList();
    foreach (var cb in All<CheckBox>().Where(c => c.Classes.Contains("cfg-prod") && c.IsEnabled).Take(2).ToList()) { cb.IsChecked = true; Pump(); }
    Expect(All<Button>().Any(b => b.Content as string == "Xuất gói…") && w.GetVisualDescendantsTexts().Any(t => t.StartsWith("2 mã hàng: xuất một tệp gói nhiều mã")), "gói nhiều mã: tích 2 mã hàng → xuất một tệp");
    Shot(w, "907c_xuat_goi_nhieu_ma");
    var multiPath = Path.Combine(dataDir, "goi_nhieu_ma.qlnpl");
    var two = withBom.Take(2).Select(p => p.Id).ToList();
    cs = All<QuanLyNPL.App.Screens.ConfigScreen>().First();
    cs.ExportBundleTo(two, null, keyPath, multiPath, mThis.Code); Pump();
    Expect(File.Exists(multiPath) && w.StatusText.StartsWith("Đã xuất gói 2 mã hàng"), "gói nhiều mã: đã xuất " + w.StatusText);
    cs.LoadPackage(multiPath, new[] { pub }); Pump();
    Shot(w, "907d_goi_nhieu_ma_xem_truoc");
    var before = x.Config.Installed().Count;
    Click("Cài 2 mã hàng");
    Expect(x.Config.Installed().Count == before + 2, "gói nhiều mã: cài một lần, ghi lịch sử từng mã");
    // Gói theo khách hàng: mọi mã hàng có BOM + mọi NPL + liên hệ của khách
    Click("Theo khách hàng"); Pick(All<ComboBox>().First(cb => cb.Items.Cast<object>().Any(o => o.ToString()!.StartsWith("KH01"))), "KH01");
    Expect(w.GetVisualDescendantsTexts().Any(t => t.StartsWith("Gói gồm: khách hàng KH01")), "gói theo khách hàng: tóm tắt nội dung gói");
    { var (w0, h0) = (w.Width, w.Height); w.Height = 2600; Pump(); Shot(w, "907e_xuat_goi_khach_hang"); w.Width = w0; w.Height = h0; Pump(); }
    var custPath = Path.Combine(dataDir, "goi_khach_hang.qlnpl");
    cs = All<QuanLyNPL.App.Screens.ConfigScreen>().First();
    cs.ExportBundleTo(Array.Empty<long>(), x.Q.Customers().First(k => k.Code == "KH01").Id, keyPath, custPath, mThis.Code); Pump();
    cs.LoadPackage(custPath, new[] { pub }); Pump();
    Expect(w.GetVisualDescendantsTexts().Any(t => t.StartsWith("Gói ") && t.Contains("mã hàng – Khách hàng KH01")), "gói theo khách hàng: xem trước từng mã hàng");
    Click("Hủy");
    // Gói tính năng: chọn tính năng + hạn dùng (bản Quản trị)
    Expect(All<CheckBox>().Any(c => c.Classes.Contains("feat-" + Features.Core) && !c.IsEnabled && c.IsChecked == true), "gói tính năng: Core bắt buộc");
    { var (w0, h0) = (w.Width, w.Height); w.Height = 2600; Pump(); Shot(w, "907f_xuat_goi_tinh_nang"); w.Width = w0; w.Height = h0; Pump(); }
    File.WriteAllText(Path.Combine(dataDir, "khoa_thu.pub"), pub);
}
// Xóa dữ liệu khai báo: NPL chưa dùng xóa được; NPL đã dùng bị chặn, nêu lý do
{
    x.Cat.AddMaterial("XOA_THU", "NPL nhập nhầm", "cái", x.Q.Customers().First(k => k.Code == "KH01").Id);
    Go("Nguyên phụ liệu");
    void SelectMat(string code)
    {
        All<TextBox>().First(t => t.Watermark == "Tìm (mã, tên, số phiếu…)").Text = code; Pump();
        var dg = All<DataGrid>().First(g => g.ItemsSource is System.Collections.IEnumerable e && e.Cast<object>().Any(o => (o as GridRow)?.Tag is MaterialRow));
        dg.SelectedItem = dg.ItemsSource!.Cast<GridRow>().First(r => (r.Tag as MaterialRow)?.Code == code); Pump();
    }
    SelectMat("XOA_THU");
    Click("Xóa NPL đang chọn");
    Expect(x.Q.Materials().All(m => m.Code != "XOA_THU"), "xóa NPL chưa dùng");
    SelectMat("VAI_DO");
    Click("Xóa NPL đang chọn");
    Expect(x.Q.Materials().Any(m => m.Code == "VAI_DO") && ((Dialog.LastMessage ?? "") + w.StatusText).Contains("Không xóa được"), "NPL đã dùng: chặn xóa, báo lý do");
    Shot(w, "901h_xoa_npl_dang_dung");
    All<TextBox>().First(t => t.Watermark == "Tìm (mã, tên, số phiếu…)").Text = ""; Pump();
}
Go("Kiểm tra đáp ứng"); Shot(w, "902_kiem_tra");
Go("Điều chỉnh đơn"); Type("Lý do điều chỉnh (bắt buộc)", "Khách tăng đơn"); Click("Xem chênh lệch"); Shot(w, "903_dieu_chinh");
Click("Lưu điều chỉnh");
Expect(x.Adjust.History(x.Q.Orders().Last().Id).Count >= 1, "điều chỉnh đơn");

Go("Chuyển NPL giữa khách hàng"); Shot(w, "904_chuyen");
Go("Kiểm kê & điều chỉnh tồn");
var cnt = x.Q.Counts().First(); 
x.Count.Confirm(cnt.Id);
Expect(x.Stock.OnHand("KHOA") == 498m, "chốt kiểm kê (KHOA 500 → 498)");
Go("Nhập – xuất – tồn"); Shot(w, "905_nxt");
Go("Lịch sử giao dịch"); Shot(w, "906_lich_su");

// ---------- Mẫu báo cáo chụp từ ứng dụng ----------
var repDir = Path.Combine(outDir, "mau_bao_cao"); Directory.CreateDirectory(repDir);
w.Height = 1000; Pump();
void RShot(string name) { using var f = w.CaptureRenderedFrame(); f?.Save(Path.Combine(repDir, name + ".png")); Console.WriteLine("mẫu " + name); }
void Toggle(string content) { var cb = All<CheckBox>().First(c => (c.Content as string) == content); cb.IsChecked = true; Pump(); }
var n = 1;
string Num() => (n++).ToString("00");
Go("Tồn hiện tại"); RShot(Num() + "_ton_hien_tai");
Go("Nhập – xuất – tồn"); RShot(Num() + "_nhap_xuat_ton");
Go("Định mức một bộ"); RShot(Num() + "_dinh_muc_mot_bo"); Toggle("Chi tiết nguồn"); RShot(Num() + "_dinh_muc_mot_bo_chi_tiet");
Go("Nhu cầu theo đơn"); Pick(All<ComboBox>().First(), "DH-0412"); RShot(Num() + "_nhu_cau_theo_don"); Toggle("Chi tiết nguồn"); RShot(Num() + "_nhu_cau_chi_tiet_nguon");
Go("Kiểm tra đáp ứng"); Pick(All<ComboBox>().First(), "DH-0412"); RShot(Num() + "_canh_bao_thieu");
Go("Số bộ tối đa sản xuất được"); Pick(All<ComboBox>().First(), "DH-0412"); RShot(Num() + "_so_bo_toi_da_theo_co_cau_don"); Toggle("Riêng từng size"); RShot(Num() + "_so_bo_toi_da_tung_size");
Go("Đáp ứng đơn hàng"); RShot(Num() + "_dap_ung_don_hang");
Go("Lịch sử giao dịch"); RShot(Num() + "_lich_su_giao_dich");
Go("Lịch sử cấu hình"); Pick(All<ComboBox>().First(), "DH-0413"); RShot(Num() + "_lich_su_cau_hinh");
Go("Kiểm tra đáp ứng"); Pick(All<ComboBox>().First(), "DH-0412"); RShot(Num() + "_man_kiem_tra_dap_ung");
{   // mục 82: nhiều đơn của khách – bỏ tích / tích lại, bảng tính theo, xuất Excel; trả lại nguyên trạng để các bước sau không đổi số
    Click("Nhiều đơn của khách");
    var o412p = x.Q.Orders().First(o => o.No == "DH-0412"); var cust82 = o412p.CustomerId;
    CheckBox PlanBox(string no) => All<CheckBox>().First(c => c.Classes.Contains("plan-order") && (string?)c.Tag == no);
    Grid? Mx() => All<Grid>().FirstOrDefault(g => g.Classes.Contains("plan-matrix"));
    bool InMx(string t) => Mx() is { } g && Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(g).OfType<TextBlock>().Any(b => b.Text == t);
    var p0 = x.Reports.PlanCheck(cust82);
    Expect(All<CheckBox>().Count(c => c.Classes.Contains("plan-order")) == p0.Orders.Count && p0.Orders.All(o => o.On) && InMx("DH-0412"), $"đáp ứng nhiều đơn: hiện {p0.Orders.Count} đơn mở, mặc định tính hết");
    RShot("76_dap_ung_nhieu_don");
    PlanBox("DH-0412").IsChecked = false; Pump();
    Expect(!x.Q.Orders().First(o => o.No == "DH-0412").Planned && !InMx("DH-0412") && All<TextBlock>().Any(t => (t.Text ?? "").Contains("Không tính: DH-0412")), "đáp ứng nhiều đơn: bỏ tích DH-0412 → không còn cột, có ghi đơn không tính, lưu lại lựa chọn");
    RShot("77_dap_ung_bo_tich");
    var px = Path.Combine(repDir, "dap_ung_nhieu_don.xlsx"); Ui.NextPath = px; Click("Xuất Excel");
    for (var k = 0; k < 400 && !File.Exists(px); k++) { Pump(); Thread.Sleep(5); }
    Expect(File.Exists(px), "đáp ứng nhiều đơn: xuất Excel");
    Go("Tồn hiện tại"); Go("Kiểm tra đáp ứng");
    Expect(PlanBox("DH-0412").IsChecked == false, "đáp ứng nhiều đơn: mở lại màn vẫn nhớ đơn đã bỏ tích");
    Click("Chọn tất cả"); Expect(x.Q.Orders(status: "OPEN").All(o => o.Planned) && InMx("DH-0412"), "đáp ứng nhiều đơn: Chọn tất cả tính lại mọi đơn");
    Click("Một đơn"); Expect(All<ComboBox>().First().Items.Cast<object>().Any(o => o.ToString()!.StartsWith("DH-0412")), "đáp ứng: quay lại chế độ một đơn");
}
{   // liên hệ nơi xuất / nơi nhận (in kèm trên phiếu); để trống một nơi để thấy dòng chấm ghi tay
    var ps = new PlaceService(x.C); var all = x.Q.Places();
    foreach (var pl in all.Skip(1)) ps.Update(pl.Id, pl.Name, pl.Kind == "XUAT" ? PlaceKind.Xuat : pl.Kind == "NHAN" ? PlaceKind.Nhan : PlaceKind.CaHai, "Lô B2, KCN Tân Bình, TP.HCM", "028 3815 " + (1000 + pl.Id));
    x.Company.Phone = "028 3815 9999";
}
Go("Nơi xuất / Nơi nhận"); RShot(Num() + "_quan_tri_noi_xuat_noi_nhan");
Expect(HasTextAny("028 3815"), "nơi xuất / nơi nhận: cột Điện thoại");
Go("Cấp phát cho tổ"); Pick(All<ComboBox>().First(), "DH-0412"); RShot(Num() + "_phieu_xuat_noi_xuat_nhan");
foreach (var d in x.Q.Docs().Where(d => d.DocNo is "NK-0001" or "PX-0001"))
{
    var pdf = Path.Combine(repDir, $"phieu_{d.DocNo}.pdf");
    using (var fs = File.Create(pdf)) VoucherPdf.Generate(x.C, d.Id, fs);
    Console.WriteLine("phiếu " + pdf);
}
Go("Thẻ kho"); Pick(All<ComboBox>().First(cb => cb.Items.Cast<object>().Any(o => o.ToString()!.StartsWith("VAI_DO"))), "VAI_DO"); RShot(Num() + "_the_kho_VAI_DO");
var card = x.Reports.StockCard("VAI_DO", new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1), DateTime.Today);
Expect((decimal)card.Rows.Last()[5]! == x.Stock.OnHand("VAI_DO"), $"thẻ kho VAI_DO: tồn cuối {card.Rows.Last()[5]} = tồn thực tế {x.Stock.OnHand("VAI_DO")}");
Go("Lịch sử giao dịch"); RShot(Num() + "_lich_su_giao_dich_day_du");
Go("Nhật ký thay đổi"); RShot(Num() + "_nhat_ky_thay_doi");
Pick(All<ComboBox>().First(cb => cb.Items.Cast<object>().Any(o => o.ToString() == "Phiếu kho")), "Phiếu kho"); RShot(Num() + "_nhat_ky_loc_phieu_kho");
Expect(x.Q.Audit().Count > 40, $"nhật ký có {x.Q.Audit().Count} dòng");
// ---- Cấp phát theo nơi nhận ----
var dh = x.Q.Orders().First(o => o.No == "DH-0412").Id;
Go("Tiến độ cấp phát theo size"); Pick(All<ComboBox>().First(), "DH-0412"); RShot(Num() + "_tien_do_cap_theo_size");
Go("Điều chuyển NPL dư"); Pick(All<ComboBox>().First(), "DH-0412"); RShot(Num() + "_dieu_chuyen_du_chon");
var surplusGrid = All<DataGrid>().First(); surplusGrid.SelectedIndex = 0; Pump();
Pick(All<ComboBox>().First(cb => cb.Items.Cast<object>().Any(o => o.ToString()!.StartsWith("TO-CAT-2"))), "TO-CAT-2");
RShot(Num() + "_dieu_chuyen_du_form");
var before2 = x.Stock.CarryClosing(dh, x.Cat.MaterialId("VAI_DO"), IssueScopes.ToCat, x.Q.Places().First(p => p.Code == "TO-CAT-2").Id);
var surplus1 = x.Issue.Surpluses(dh).First();
Click("Điều chuyển");
Expect(x.Q.SurplusTransfers(dh).Count == 1, "điều chuyển dư từ giao diện (" + surplus1.Material + " " + surplus1.Surplus + " từ " + surplus1.Place + ")");
Go("Sổ dư thiếu theo phiếu cấp"); RShot(Num() + "_can_doi_theo_noi_nhan");
Go("Quyết toán & đóng đơn"); Pick(All<ComboBox>().First(), "DH-0412"); RShot(Num() + "_quyet_toan_don");
Go("Hao hụt vượt định mức"); RShot(Num() + "_hao_hut_vuot_dinh_muc");
Go("Cấp phát cho tổ"); Pick(All<ComboBox>().First(), "DH-0412"); RShot(Num() + "_phieu_xuat_theo_noi_nhan");
Expect(x.Issue.Settlement(dh).Any(s => s.Loss == 3m && s.Material == "VAI_XANH"), "quyết toán ghi cấp thêm ngoài định mức VAI_XANH 3");
{
    var lr = x.Reports.LossReport(new ReportFilter());
    Expect(lr.Headers.Last() == "Lý do" && lr.Rows.Any(r => (string?)r[3] == "VAI_XANH" && (string?)r[^1] == "Hỏng hóc: cắt hỏng 1 lá"), "báo cáo hao hụt có cột Lý do (Hỏng hóc: cắt hỏng 1 lá)");
}
var mx = x.Reports.MaxSets(x.Q.Orders().First(o => o.No == "DH-0412").Id).Summary;
Expect(mx.Complete && mx.MaxSets > 0, $"số bộ tối đa DH-0412 = {mx.MaxSets}/{mx.OrderedSets}, giới hạn {string.Join(",", mx.Limiting)}");
Expect(x.Q.Docs().First(d => d.DocNo == "PX-0001").ToPlace == "Chuyền may 1", "phiếu xuất có nơi nhận");

// ---- Kiến trúc menu mới (SaaS) + màn mới ----
{
    var titles = MainWindow.Modules.SelectMany(m => m.Items.Select(i => i.Title)).ToList();
    Expect(titles.Count == titles.Distinct().Count(), $"menu: {titles.Count} mục, không trùng tên");
    Expect(MainWindow.Modules.Select(m => m.Title).SequenceEqual(new[] { "Tổng quan", "Đơn hàng", "Kho NPL", "Kho thành phẩm", "Báo cáo", "Thiết lập", "Hệ thống" }),
        "menu: 7 phân hệ theo trình tự công việc");
    Expect(MainWindow.Modules.Sum(m => m.Items.Count(i => !i.Hidden)) <= 31,   // tinh gọn: báo cáo ít dùng vào Thư viện báo cáo, danh mục gom thẻ con
           $"menu: {MainWindow.Modules.Sum(m => m.Items.Count(i => !i.Hidden))} mục hiện");
    // màn gom thẻ con: mở thẻ bằng tên → mở màn gom đúng thẻ, menu không mọc thêm mục
    w.Go("Chủng loại");
    Expect(w.CurrentScreen is QuanLyNPL.App.Screens.TabsScreen ts1 && ts1.Title == "Mã hàng & size" && ts1.Current == "Chủng loại" && ts1.CurrentChild is QuanLyNPL.App.Screens.VariantScreen,
        "thẻ con: Go(\"Chủng loại\") mở Mã hàng & size, thẻ Chủng loại");
    RShot(Num() + "_the_con_ma_hang_size");
    All<Button>().First(b => b.Classes.Contains("tab") && b.Content as string == "Lưới size").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Pump();
    Expect(w.CurrentScreen is QuanLyNPL.App.Screens.TabsScreen ts2 && ts2.CurrentChild is QuanLyNPL.App.Screens.GridScreen, "thẻ con: bấm thẻ Lưới size");
    {   // lỗi "already has a visual parent": quay lại thẻ đã mở / dựng lại thẻ đang mở – quét mọi màn gom và mọi mục menu
        bool Broken() => All<TextBlock>().Any(t => (t.Text ?? "").Contains("Không hiển thị được màn hình"));
        var bad = new List<string>();
        bool Tab(string t)
        {   // lỗi dựng màn gom thì cả thanh thẻ mất (chỉ còn dòng báo lỗi)
            var b = All<Button>().FirstOrDefault(b => b.Classes.Contains("tab") && b.Content as string == t);
            if (b is null) return false;
            b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Pump(); return true;
        }
        foreach (var (host, _, _) in MainWindow.Hubs.Where(h => MainWindow.FindItem(h.Host) is not null))
        {
            Go(host);
            var tabs = ((QuanLyNPL.App.Screens.TabsScreen)w.CurrentScreen!).Tabs.ToList();
            foreach (var t in tabs.Concat(Enumerable.Reverse(tabs)).Concat(tabs))   // đi tới, đi lùi, đi tới lại
            {
                if (!Tab(t)) { bad.Add($"{host} › {t} (mất thanh thẻ)"); Go(host); continue; }
                if (Broken()) bad.Add($"{host} › {t}");
                w.CurrentScreen!.Reload(); Pump(); if (Broken()) bad.Add($"{host} › {t} (dựng lại)");
            }
            var active = All<Button>().Where(b => b.Classes.Contains("tab") && b.Classes.Contains("active")).ToList();
            if (active.Count != 1 || !active[0].Classes.Contains("primary")) bad.Add($"{host}: thẻ đang mở không nổi bật");
        }
        for (var m = 0; m < MainWindow.Modules.Length; m++)
            for (var i = 0; i < MainWindow.Modules[m].Items.Length; i++)
            {
                w.Navigate(m, i); Pump(); w.Navigate(m, i); Pump(); w.CurrentScreen?.Reload(); Pump();
                if (Broken()) bad.Add(MainWindow.Modules[m].Items[i].Title);
            }
        Expect(bad.Count == 0, "chuyển qua lại thẻ con, mở lại / dựng lại mọi màn: không lỗi hiển thị" + (bad.Count > 0 ? " – lỗi ở: " + string.Join("; ", bad.Distinct().Take(12)) : ""));
        Go("Mã hàng & size"); RShot(Num() + "_the_con_noi_bat");
    }
    w.Go(QuanLyNPL.App.Screens.ReportLibraryScreen.ScreenTitle); RShot(Num() + "_thu_vien_bao_cao");
    Expect(All<Button>().Count(b => b.Classes.Contains("report-tile")) >= 15, $"thư viện báo cáo: {All<Button>().Count(b => b.Classes.Contains("report-tile"))} báo cáo");
    All<Button>().First(b => b.Classes.Contains("report-tile") && ToolTip.GetTip(b) is string tip && tip.StartsWith("Hàng sắp hết")).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Pump();
    Expect(w.CurrentScreen?.Title == "Hàng sắp hết", "thư viện báo cáo: bấm thẻ mở đúng báo cáo");
    Expect(!titles.Contains("Cảnh báo thiếu") && !titles.Contains("Quyết toán NPL theo đơn"), "menu: bỏ mục trùng (Cảnh báo thiếu, Quyết toán NPL theo đơn)");
    Go("Tổng quan đơn hàng & NPL"); RShot(Num() + "_tong_quan_don_hang_npl");
    var pu = x.Pulse.Load(null, DateTime.Today.AddDays(-30), DateTime.Today);
    Expect(pu.OpenOrders == x.Q.Orders(status: "OPEN").Count && pu.Orders.Count == pu.OpenOrders, $"tổng quan: {pu.OpenOrders} đơn đang mở, {pu.OrdersShort} đơn thiếu NPL, {pu.ShortMaterials.Count} mã thiếu, {pu.PlacesShort} tổ thiếu / {pu.PlacesSurplus} tổ dư");
    var o412 = pu.Orders.First(o => o.No == "DH-0412");
    var mx412 = x.Reports.MaxSets(o412.Id).Summary;
    Expect(o412.MaxSets == mx412.MaxSets, $"tổng quan: số bộ may được của DH-0412 = {o412.MaxSets} khớp màn Số bộ tối đa ({mx412.MaxSets})");
    var chk412 = x.Stock.CheckOrder(o412.Id, x.Orders).Lines.Count(l => !l.Incomplete && l.Shortage > 0);
    Expect(o412.ShortMaterials == chk412, $"tổng quan: số mã thiếu của DH-0412 = {o412.ShortMaterials} khớp Kiểm tra đáp ứng ({chk412})");
    var shortPlaces = x.Q.Orders(status: "OPEN").Sum(o => x.Issue.Settlement(o.Id).Where(s => s.PlaceId is not null && s.Due < 0).Select(s => s.PlaceId).Distinct().Count());
    Expect(pu.PlacesShort == shortPlaces, $"tổng quan: tổ thiếu = {pu.PlacesShort} khớp Cân đối tổ ({shortPlaces})");
    Expect(pu.Orders.Zip(pu.Orders.Skip(1)).All(z => z.First.Risk >= z.Second.Risk), "tổng quan: đơn rủi ro nhất xếp trên cùng");
    var dash = All<QuanLyNPL.App.Screens.DashboardScreen>().First();
    Expect(dash.AlertTitles.Contains("Đơn đang thiếu NPL") && dash.AlertTitles.Contains("Không đủ NPL làm hết đơn") && dash.AlertTitles.Contains("Tổ đang thiếu NPL") && dash.AlertTitles.Contains("Tổ đang dư NPL"),
        "tổng quan: chỉ hiện cảnh báo đang có (" + string.Join(", ", dash.AlertTitles) + ")");
    Expect(!dash.AlertTitles.Contains("Cấp vượt số lượng đơn") && HasTextAny("đã kiểm tra, không có vấn đề"), "tổng quan: cảnh báo không phát sinh thì không hiện thẻ, chỉ ghi dòng đã kiểm tra");
    Expect(!All<DataGrid>().Any(), "tổng quan: không hiện bảng chi tiết trên màn chính");
    var safety = x.Flow.Safety().Select(t => t.Title).ToHashSet();
    Expect(safety.All(dash.AlertTitles.Contains), $"tổng quan: hiện cảnh báo an toàn dữ liệu ({safety.Count}) – trước nằm riêng ở Việc cần làm");
    foreach (var t in dash.AlertTitles.Where(t => !safety.Contains(t)).ToList())
    {
        dash.OpenAlert(t); Pump();
        Expect(w.ModalOpen && w.ModalTitle == t && !All<DataGrid>().Any() && All<TextBlock>().Count(b => b.Text is "Mã NPL" or "Phiếu" or "Loại BOM" or "Nơi nhận" or "Tổ / nơi nhận") + (HasTextAny("•  ") ? 1 : 0) > 0,
            $"cảnh báo \"{t}\": mở modal danh sách – chi tiết, bảng gọn");
        RShot(Num() + "_modal_" + Slug(t));
        {   // bảng gọn trong modal: cột mã (Mã NPL, Đơn…) đứng đầu không được cắt "…" (cột số rộng cố định chiếm hết chỗ)
            var cut = All<TextBlock>().Where(b => b.Parent is Grid && Grid.GetColumn(b) == 0 && b.TextTrimming != Avalonia.Media.TextTrimming.None && b.IsEffectivelyVisible
                && b.TextLayout.TextLines.Any(l => l.HasCollapsed)).Select(b => b.Text).Take(3).ToList();
            Expect(cut.Count == 0, $"cảnh báo \"{t}\": cột đầu bảng modal không bị cắt chữ" + (cut.Count > 0 ? " – " + string.Join(", ", cut) : ""));
            if (t == "Tổ đang dư NPL")   // Tổ cắt 1 có VAI_XANH cấp thêm ngoài ĐM 3 m: Đã nhận 90, định mức 86,52, dư 0,48 – phải thấy cột cấp thêm để số cộng trừ khớp
                Expect(HasTextAny("Cấp thêm ngoài ĐM"), "cảnh báo Tổ đang dư NPL: có cột Cấp thêm ngoài ĐM (Đã nhận − cấp thêm − định mức = dư)");
        }
        if (All<Button>().FirstOrDefault(b => (b.Content as string ?? "").StartsWith("Theo mã NPL")) is { } alt)
        { alt.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Pump(); RShot(Num() + "_modal_theo_ma_npl"); }
        w.CloseModal(); Pump();
    }
    Expect(!w.ModalOpen, "modal: đóng được");
    dash.OpenAlert("Đơn đang thiếu NPL"); Pump();
    Click("Lập phiếu nhập phần thiếu");
    Expect(!w.ModalOpen && All<QuanLyNPL.App.Screens.ReceiptScreen>().Any(), "modal: nút Lập phiếu nhập phần thiếu → mở Phiếu nhập, đóng modal");

    Go("Nhà cung cấp"); Type("Mã NCC", "NCC01"); Type("Tên nhà cung cấp", "Dệt Phong Phú"); Type("Điện thoại", "0909000111"); Click("Lưu nhà cung cấp");
    var sup = x.Wh.Suppliers().FirstOrDefault(s => s.Code == "NCC01");
    Expect(sup is not null, "nhà cung cấp: thêm từ giao diện"); RShot(Num() + "_nha_cung_cap");

    Go("Nguyên phụ liệu");
    var mat = x.Q.Materials().First(m => m.Code == "VAI_DO");
    x.Wh.SetMaterialInfo(mat.Code, new MaterialInfo("Vải", "Đỏ", "Khổ 1m5", sup?.Id, 50m, 100000m, "Kệ A1"));
    Go("Nguyên phụ liệu");
    var mdg = All<DataGrid>().First(g => g.ItemsSource is IEnumerable<GridRow> rs && rs.Any(r => r.C[0] == "VAI_DO"));
    mdg.SelectedItem = ((IEnumerable<GridRow>)mdg.ItemsSource!).First(r => r.C[0] == "VAI_DO"); Pump();
    RShot(Num() + "_npl_thong_tin_kho");
    Expect(All<Button>().Any(b => b.Content as string == "Lưu thông tin kho"), "NPL: có thẻ Thông tin kho (nhóm, màu, quy cách, NCC, tồn min/max, vị trí)");

    Go("Phiếu nhập");
    RShot(Num() + "_phieu_nhap");
    foreach (var r in new[] { "Báo cáo nhập kho", "Báo cáo xuất kho", "Tồn theo nhóm NPL", "Hàng sắp hết", "Tồn vượt tối đa", "Tồn lâu ngày", "Theo nhà cung cấp" })
    { Go(r); RShot(Num() + "_" + Slug(r)); }
    Go("Tồn hiện tại");
    Expect(x.Reports.CurrentStock(new ReportFilter()).Headers.Contains("Mức tồn"), "tồn hiện tại: có Đã giữ, Khả dụng, Tối thiểu/tối đa, Mức tồn, Vị trí");

    Expect(!w.MenuCollapsed, "menu đang mở rộng");
    var tg = All<Button>().First(b => ToolTip.GetTip(b) as string == "Thu gọn / mở rộng menu");
    tg.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Pump();
    Expect(w.MenuCollapsed, "menu: thu gọn còn icon"); RShot(Num() + "_menu_thu_gon");
    tg = All<Button>().First(b => ToolTip.GetTip(b) as string == "Thu gọn / mở rộng menu");
    tg.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Pump();
    Expect(!w.MenuCollapsed, "menu: mở rộng lại");
}
void TypeBox(TextBox b, string text) { b.Text = text; Pump(); }
bool HasTextAny(string t) => All<TextBlock>().Any(b => (b.Text ?? "").Contains(t));

// ---- Kho thành phẩm: nhập theo nơi nhận NPL → đóng thùng / kiện → xuất → tồn ba góc nhìn ----
{
    var o = x.Q.Orders().First(o => o.No == "DH-0412").Id;
    var src = x.Fg.Sources(o).OrderByDescending(s => s.Remaining).First();
    Expect(src.Remaining > 0, $"thành phẩm: nơi xuất {src.Place} đã cấp NPL sản xuất {src.Issued} chiếc, còn nhập {src.Remaining}");

    Go("Nhập thành phẩm"); Pick(ComboWith("DH-0412"), "DH-0412"); Pick(ComboWith(src.Place), src.Place);
    RShot(Num() + "_tp_nhap_thanh_pham");
    var cell = All<TextBox>().First(t => t.Watermark == "0"); cell.Text = "9999"; Pump();
    Dialog.AutoAnswer = false;   // quản lý từ chối duyệt
    Click("Nhập kho");
    Dialog.AutoAnswer = true;
    Expect(x.Fg.Docs(o, "IN").Count == 0 && (w.StatusText + Dialog.LastMessage).Contains("còn được nhập"), "thành phẩm: nhập vượt số NPL đã cấp → hỏi lý do + PIN; quản lý từ chối thì không nhập");
    cell = All<TextBox>().First(t => t.Watermark == "0"); cell.Text = "";
    Click("Điền đủ phần còn lại"); Click("Nhập kho");
    var st = x.Fg.SizeStock(o);
    Expect(x.Fg.Docs(o, "IN").Count == 1 && x.Fg.Sources(o).First(s => s.PlaceId == src.PlaceId).Remaining == 0 && st.Sum(z => z.Synced) == 0,
        "thành phẩm: nhập đủ phần còn lại (chỉ có áo, chưa có quần → chưa đồng bộ) " + string.Join(", ", st.Select(z => $"{z.Size}: {z.Synced}")));
    RShot(Num() + "_tp_nhap_xong");

    // Quần đen may ở chuyền khác: cấp NPL sản xuất rồi nhập thành phẩm từ chuyền đó → mới ghép đủ bộ
    var ch3 = x.Places.Add("CHUYEN-3", "Chuyền may 3", PlaceKind.CaHai);
    x.Issue.IssueNow(o, ch3, new[] { IssueScopes.SanXuat }, new[] { "QUAN_DEN" }, new[] { new OrderLine("110/56", 20), new OrderLine("110/60", 10) }, "PX-TP01", "Kiểm thử: phiếu nháp cũ chưa xác nhận");
    x.Fg.Receive(o, ch3, x.Fg.ReceiptCells(o, ch3).Where(c => c.Remaining > 0).Select(c => new FgLineInput(c.Variant, c.Size, c.Remaining)), "NTP-SMOKE");
    st = x.Fg.SizeStock(o);
    Expect(st.Sum(z => z.Synced) == 30, "thành phẩm: đủ áo đỏ + áo xanh + quần đen → tồn đồng bộ " + string.Join(", ", st.Select(z => $"{z.Size}: {z.Synced}")));
    var withStock = st.Where(z => z.Synced > 0).OrderByDescending(z => z.Synced).ToList();
    var z1 = withStock[0].Size; var z2 = withStock.Count > 1 ? withStock[1].Size : z1;
    var per = Math.Max(1, Math.Floor(withStock[0].Synced / 4));
    TextBox Nth(string cls, int i) => All<TextBox>().Where(t => t.Classes.Contains(cls)).ElementAt(i);
    ComboBox SizeBox(int i) => All<ComboBox>().Where(cb => cb.Classes.Contains("fg-size")).ElementAt(i);
    Go("Đóng thùng / kiện"); Pick(ComboWith("DH-0412"), "DH-0412");
    foreach (var ex in All<Expander>()) ex.IsExpanded = true; Pump();   // khai báo nâng cao (dòng tự do)
    // Khai báo 3 dòng: thùng 1-2 size z1; thùng 3 hai size (z1 + z2, cùng số ở 2 dòng); kiện 1 size z1
    TypeBox(Nth("fg-nums", 0), "1-2"); Pick(SizeBox(0), z1); TypeBox(Nth("fg-sets", 0), per.ToString());
    Click("+ Thêm dòng"); TypeBox(Nth("fg-nums", 1), "3"); Pick(SizeBox(1), z1); TypeBox(Nth("fg-sets", 1), "1");
    Click("+ Thêm dòng"); TypeBox(Nth("fg-nums", 2), "3"); Pick(SizeBox(2), z2); TypeBox(Nth("fg-sets", 2), "1");
    Click("+ Thêm dòng"); Pick(ComboWith("Kiện", 4), "Kiện"); TypeBox(Nth("fg-nums", 3), "1"); Pick(SizeBox(3), z1); TypeBox(Nth("fg-sets", 3), per.ToString());
    RShot(Num() + "_tp_khai_bao_nhieu_dong");
    Click("Khai báo");
    var packs = x.Fg.Packs(o);
    Expect(packs.Count(p => p.Kind == "THUNG") == 3 && packs.Count(p => p.Kind == "KIEN") == 1 && packs.First(p => p.Kind == "THUNG" && p.No == 3).Lines.Count == (z1 == z2 ? 1 : 2),
        $"thành phẩm: khai báo nhiều dòng – thùng 1-2 ({z1} × {per}), thùng 3 nhiều size, kiện 1");
    // Xác nhận: đóng quá số đã khai và sai size đều bị chặn
    TypeBox(Nth("fg-nums", 1), "1-5"); Pick(SizeBox(1), z1); Click("Xác nhận đã đóng");
    Expect(x.Fg.Packs(o).All(p => p.PackedAt is null) && Dialog.LastMessage!.Contains("Đóng quá số đã khai báo"), "thành phẩm: xác nhận đóng quá số thùng đã khai bị chặn");
    if (z2 != z1)
    {
        TypeBox(Nth("fg-nums", 1), "1"); Pick(SizeBox(1), z2); Click("Xác nhận đã đóng");
        Expect(x.Fg.Packs(o).All(p => p.PackedAt is null) && Dialog.LastMessage!.Contains("sai quy cách"), "thành phẩm: xác nhận đóng sai size so với khai báo bị chặn");
    }
    TypeBox(Nth("fg-nums", 1), "1-2"); Pick(SizeBox(1), z1); TypeBox(Nth("fg-sets", 1), per.ToString());
    Click("+ Thêm dòng", 1); Pick(ComboWith("Kiện", 3), "Kiện"); TypeBox(Nth("fg-nums", 2), "1"); Pick(SizeBox(2), z1);
    Click("Xác nhận đã đóng");
    Expect(x.Fg.Packs(o).Count(p => p.PackedAt is not null) == 3 && HasTextAny("còn phải đóng 1 (3)"), "thành phẩm: xác nhận đóng thùng 1-2, kiện 1; báo còn phải đóng thùng 3");
    RShot(Num() + "_tp_dong_thung_kien");

    // Lịch giao: khách muốn nhận sớm một phần → thêm đợt giao ở Chi tiết đơn hàng; phần còn lại tự thành đợt cuối theo hạn giao
    w.Open(QuanLyNPL.App.Screens.OrderDetailScreen.ScreenTitle, new QuanLyNPL.App.Screens.OrderDetailScreen(o)); Pump();
    Expect(All<TextBlock>().Any(t => t.Text == "Lịch giao (đợt giao)") && !x.Dlv.HasSchedule(o), "lịch giao: chi tiết đơn có thẻ Lịch giao, đơn chưa chia đợt");
    All<CalendarDatePicker>().First(d => d.Classes.Contains("dlv-date")).SelectedDate = DateTime.Today.AddDays(5); Pump();
    TypeBox(All<TextBox>().First(t => t.Classes.Contains("dlv-q") && (string?)t.Tag == z1), "999999");
    Click("Thêm đợt giao");
    Expect(!x.Dlv.HasSchedule(o) && (w.StatusText + Dialog.LastMessage).Contains("còn chia được"), "lịch giao: đợt vượt số bộ chưa chia bị chặn");
    TypeBox(All<TextBox>().First(t => t.Classes.Contains("dlv-q") && (string?)t.Tag == z1), (per * 2).ToString());
    Click("Thêm đợt giao");
    var plans0 = x.Dlv.Plans(o);
    Expect(plans0.Count == 2 && plans0[0].Total == per * 2 && plans0[1].Remainder && plans0[0].Total + plans0[1].Total == x.Q.Orders().First(q => q.Id == o).TotalSets,
        $"lịch giao: thêm đợt 1 ({z1} × {per * 2}), phần còn lại {plans0[1].Total} bộ thành đợt 2 theo hạn giao");
    RShot(Num() + "_lich_giao_chi_tiet_don");

    Go("Xuất thành phẩm"); Pick(ComboWith("DH-0412"), "DH-0412");
    var dlvPick = All<ComboBox>().FirstOrDefault(cb => cb.Classes.Contains("dlv-pick"));
    Expect(dlvPick?.SelectedItem?.ToString()?.StartsWith("Tự động – Đợt 1") == true, "lịch giao: phiếu xuất mặc định tự trừ đợt sớm nhất còn thiếu (Đợt 1)");
    var custName = x.Fg.CustomerName(o);
    Expect(HasTextAny(custName), $"thành phẩm: nơi nhận phiếu xuất = khách hàng ({custName})");
    TypeBox(Nth("fg-nums", 0), "1"); Pick(SizeBox(0), z1);
    Click("+ Thêm dòng"); Pick(ComboWith("Kiện", 1), "Kiện"); TypeBox(Nth("fg-nums", 1), "1"); Pick(SizeBox(1), z1);
    Expect(HasTextAny($"1 thùng, 1 kiện · {per * 2} bộ"), $"thành phẩm: xem trước 1 thùng, 1 kiện = {per * 2} bộ");
    RShot(Num() + "_tp_xuat_thanh_pham");
    Click("Xuất kho");
    var outDoc = x.Fg.Docs(o, "OUT").SingleOrDefault();
    Expect(x.Dlv.Status(o)[0].ShippedTotal == per * 2, $"lịch giao: phiếu xuất tự trừ vào đợt 1 ({x.Dlv.Status(o)[0].ShippedTotal} / {per * 2} bộ)");
    Expect(outDoc is not null && outDoc.Place == custName && x.Fg.Packs(o).Count(p => p.OutDocNo is not null) == 2, "thành phẩm: xuất kho theo dòng size + số thùng, nơi nhận khách hàng");
    foreach (var lang in new[] { FgVoucherPdf.Vi, FgVoucherPdf.Ru })
        using (var fs = File.Create(Path.Combine(repDir, $"phieu_xuat_thanh_pham_{lang}.pdf"))) FgVoucherPdf.Generate(x.C, x.Fg, outDoc!.Id, lang, fs);
    Expect(All<Button>().Any(b => b.Content as string == "In PDF tiếng Nga"), "thành phẩm: có nút in PDF tiếng Việt / tiếng Nga");
    RShot(Num() + "_tp_xuat_xong");

    Go("Tồn thành phẩm"); RShot(Num() + "_tp_ton_dong_bo");
    Click("Theo chủng loại"); RShot(Num() + "_tp_ton_theo_chung_loai");
    {   // cột kết quả "Tồn chưa đóng" phải thấy ngay (không bị cột thông tin đơn lặp lại đẩy ra ngoài, phải cuộn ngang)
        var dg = All<DataGrid>().First(g => g.Columns.Count >= 10);
        var h = All<DataGridColumnHeader>().FirstOrDefault(h => h.GetVisualDescendantsTexts().Contains("Tồn chưa đóng (chiếc)"));
        var right = h?.TranslatePoint(new Point(h.Bounds.Width, 0), dg)?.X ?? 9999;
        Expect(right <= dg.Bounds.Width + 1, $"tồn thành phẩm theo chủng loại: cột Tồn chưa đóng thấy ngay ở {size[0]} px (mép phải {Math.Round(right)} / {Math.Round(dg.Bounds.Width)})");
    }
    Pick(ComboWith("Tất cả đơn"), "DH-0412"); Click("Đóng gói"); RShot(Num() + "_tp_ton_dong_goi");
    Expect(x.Fg.StockPacked(o).Rows.Count > 0, "thành phẩm: tồn đóng gói còn thùng 2");

    Go("Tiến độ đóng gói"); RShot(Num() + "_tp_tien_do_dong_goi");
    var pr = x.Fg.Progress().First(r => r.OrderId == o);
    Expect(pr.Packed == per * 3 && pr.Shipped == per * 2, $"thành phẩm: tiến độ DH-0412 nhập {pr.Received} / đóng {pr.Packed} / xuất {pr.Shipped} bộ");
    {   // thanh Đã đóng thùng ghi rõ "x/y thùng đã đóng" (không phải "x/y số" khó hiểu), không bị cắt chữ
        var bar = All<TextBlock>().FirstOrDefault(t => (t.Text ?? "").StartsWith($"{Ui.N(pr.Packed)} / ") && (t.Text ?? "").Contains("thùng"));
        Expect(bar is not null && bar.Text!.Contains($"{Ui.N(pr.PacksPacked)}/{Ui.N(pr.PacksDeclared)} thùng đã đóng") && !bar.TextLayout.TextLines.Any(l => l.HasCollapsed),
            $"tiến độ đóng gói: thanh Đã đóng thùng ghi rõ số thùng đã đóng / đã khai báo ({bar?.Text})");
    }
    Click("Chi tiết theo size"); Expect(w.ModalOpen, "thành phẩm: mở chi tiết theo size"); RShot(Num() + "_tp_chi_tiet_size"); w.CloseModal(); Pump();
    Go("Báo cáo thành phẩm");
    All<CalendarDatePicker>().First().SelectedDate = null; Pump();
    RShot(Num() + "_tp_bao_cao_nhap_xuat");
    var mv = x.FgRep.Movements(orderId: o);
    Expect(mv.Rows.Any(r => (string)r[2]! == "Nhập") && mv.Rows.Any(r => (string)r[2]! == "Xuất") && mv.Info?.Any(i => i.Label == "Hạn giao") == true && All<TextBlock>().Any(t => t.Text == "Nhập – xuất thành phẩm"),
        $"báo cáo thành phẩm: nhập – xuất theo kỳ ({mv.Rows.Count} dòng)");
    Click("Tổng hợp theo đơn"); RShot(Num() + "_tp_bao_cao_tong_hop");
    Click("Giao hàng theo khách"); RShot(Num() + "_tp_bao_cao_giao_hang");
    var dlt = x.FgRep.Deliveries(orderId: o); var dl = dlt.Rows.Single();
    decimal DV(string h) => (decimal)dlt.Val(dl, h)!;
    Expect(DV("Đã giao (bộ)") == pr.Shipped && DV("Còn lại (bộ)") == pr.Ordered - pr.Shipped, $"báo cáo thành phẩm: giao hàng DH-0412 đã giao {DV("Đã giao (bộ)")} / còn {DV("Còn lại (bộ)")} bộ khớp tiến độ");
    Pick(All<ComboBox>().First(cb => cb.Items.Cast<object>().Any(oo => oo.ToString()!.StartsWith("DH-0412"))), "DH-0412");
    Expect(All<Button>().Any(b => b.Content as string == "Packing list tiếng Việt") && All<Button>().Any(b => b.Content as string == "Packing list tiếng Nga"), "báo cáo thành phẩm: nút packing list tiếng Việt / Nga");
    RShot(Num() + "_tp_bao_cao_theo_don");
    using (var ms = new MemoryStream()) { FgVoucherPdf.GeneratePacking(x.C, x.Fg, o, FgVoucherPdf.Ru, ms); File.WriteAllBytes(Path.Combine(repDir, "packing_list_DH-0412_RU.pdf"), ms.ToArray()); }
    using (var ms = new MemoryStream()) { FgVoucherPdf.GeneratePacking(x.C, x.Fg, o, FgVoucherPdf.Vi, ms); File.WriteAllBytes(Path.Combine(repDir, "packing_list_DH-0412.pdf"), ms.ToArray()); }
    // Mẫu báo cáo kho NPL khi xuất file: cùng mẫu đầy đủ (bộ phận Kho NPL), báo cáo theo đơn có khung thông tin đơn
    {
        var org = new ReportOrg("CÔNG TY TNHH MAY MẶC HOÀNG LONG", "Lô B2, KCN Phố Nối A, Hưng Yên", "0221 3 999 888");
        foreach (var (t, file) in new[] { (QuanLyNPL.App.Ui.Form(x.Reports.CurrentStock()), "bc_npl_ton_hien_tai"), (QuanLyNPL.App.Ui.Form(x.Reports.SettlementReport(o), o), "bc_npl_quyet_toan"),
            (QuanLyNPL.App.Ui.Form(x.Reports.IssueProgress(o), o), "bc_npl_tien_do_cap") })
        {
            Expect(t.Dept == "Kho NPL" && t.Signers!.SequenceEqual(Signatures.Report), $"mẫu báo cáo kho NPL: {t.Title} xuất theo mẫu đầy đủ");
            using (var fs = File.Create(Path.Combine(repDir, file + ".pdf"))) ReportExporter.ToPdf(t, fs, org);
            using (var fs = File.Create(Path.Combine(repDir, file + ".xlsx"))) ReportExporter.ToExcel(t, fs, org);
        }
        var qt = QuanLyNPL.App.Ui.Form(x.Reports.SettlementReport(o), o);
        Expect(qt.Info?.Any(i => i.Label == "Hạn giao") == true && !qt.Filters.Any(f => f.StartsWith("Đơn hàng:")), "mẫu báo cáo kho NPL: quyết toán theo đơn có khung thông tin đơn, không lặp dòng lọc");
    }
    // Mẫu báo cáo kho thành phẩm khi xuất file: thông tin đơn vị, ngày lập, STT, dòng Cộng, chữ ký
    {
        var org = new ReportOrg("CÔNG TY TNHH MAY MẶC HOÀNG LONG", "Lô B2, KCN Phố Nối A, Hưng Yên", "0221 3 999 888");   // thông tin đơn vị mẫu (khai báo ở Quản trị)
        foreach (var (t, file) in new[] { (x.FgRep.Movements(orderId: o), "bc_tp_nhap_xuat"), (x.FgRep.Summary(), "bc_tp_tong_hop"), (x.FgRep.Deliveries(), "bc_tp_giao_hang"),
            (x.Fg.StockSynced(), "bc_tp_ton_dong_bo"), (x.Fg.StockByVariant(o), "bc_tp_ton_chung_loai") })
        {
            Expect(t.Dept == FinishedGoodsService.ReportDept, $"mẫu báo cáo kho thành phẩm: {t.Title} xuất theo mẫu đầy đủ");
            using (var fs = File.Create(Path.Combine(repDir, file + ".pdf"))) ReportExporter.ToPdf(t, fs, org);
            using (var fs = File.Create(Path.Combine(repDir, file + ".xlsx"))) ReportExporter.ToExcel(t, fs, org);
        }
    }

    // Bảng đóng thùng theo size: bộ / thùng + số thùng → đóng ngay, nhớ bộ / thùng
    Go("Đóng thùng / kiện"); Pick(ComboWith("DH-0412"), "DH-0412");
    var info = x.FgPlan.Sizes(o).Where(z => z.Available(true) > 0).ToList();
    Expect(info.Count > 0 && All<TextBlock>().Any(t => t.Text == "1. Đóng thùng theo size"), $"đóng thùng theo size: bảng size của đơn ({info.Count} size còn tồn chưa đóng)");
    if (info.Count > 0)
    {
        var zz = info[0]; var before = x.Fg.Packs(o).Count; var next = x.FgPlan.NextNo(o, "THUNG");
        TypeBox(All<TextBox>().First(t => t.Classes.Contains("plan-pp") && (string?)t.Tag == zz.Size), "1");
        var pcnt = All<TextBox>().First(t => t.Classes.Contains("plan-count") && (string?)t.Tag == zz.Size);
        Expect(pcnt.Text == FgPlanSize.CanPack(zz.Available(true), 1).ToString(), $"đóng thùng theo size: gõ bộ / thùng = 1 → tự điền đóng được {pcnt.Text} thùng (tồn {zz.Available(true)})");
        TypeBox(pcnt, "1");
        Expect(All<TextBlock>().Any(t => (t.Text ?? "").StartsWith($"Sẽ đóng 1 thùng ({next})")), $"đóng thùng theo size: xem trước thùng số {next}");
        RShot(Num() + "_tp_dong_thung_theo_size");
        Click("Đóng thùng");
        var np = x.Fg.Packs(o).FirstOrDefault(p => p.Kind == "THUNG" && p.No == next);
        Expect(x.Fg.Packs(o).Count == before + 1 && np?.PackedAt is not null && x.FgPlan.Remembered(x.Q.Orders().First(q => q.Id == o).ProductId, zz.Size) == 1,
            $"đóng thùng theo size: đóng ngay thùng {next} (khai báo + xác nhận một bước), nhớ bộ / thùng");
    }
    // Đánh số: size đầu chọn "Dãy" bắt đầu 500 → size sau "Tự đánh số tiếp" nối chuỗi 50x (chỉ xem trước, không ghi)
    Go("Đóng thùng / kiện"); Pick(ComboWith("DH-0412"), "DH-0412");
    var info2 = x.FgPlan.Sizes(o).Where(z => z.Available(true) >= 1).ToList();
    if (info2.Count >= 2)
    {
        foreach (var zz in info2.Take(2))
        {
            TypeBox(All<TextBox>().First(t => t.Classes.Contains("plan-pp") && (string?)t.Tag == zz.Size), "1");
            TypeBox(All<TextBox>().First(t => t.Classes.Contains("plan-count") && (string?)t.Tag == zz.Size), "1");
        }
        Pick(All<ComboBox>().First(cb => cb.Classes.Contains("plan-mode") && (string?)cb.Tag == info2[0].Size), "Dãy");
        TypeBox(All<TextBox>().First(t => t.Classes.Contains("plan-start")), "500");
        string NumsOf(string z) => All<TextBlock>().First(t => t.Classes.Contains("plan-nums") && (string?)t.Tag == z).Text ?? "";
        Expect(NumsOf(info2[0].Size) == "500" && NumsOf(info2[1].Size) == "501", $"đóng thùng theo size: dãy bắt đầu 500 ở size {info2[0].Size} → size {info2[1].Size} tự đánh số tiếp {NumsOf(info2[1].Size)}");
        RShot(Num() + "_tp_danh_so_noi_chuoi");
    }
    else Console.WriteLine("bỏ qua kiểm tra nối chuỗi số thùng: chưa đủ 2 size còn tồn");

    // Lịch giao: chọn đợt khi xuất (thùng 2 giao theo đợt phần còn lại dù đợt 1 đã đủ)
    Go("Xuất thành phẩm"); Pick(ComboWith("DH-0412"), "DH-0412");
    Pick(All<ComboBox>().First(cb => cb.Classes.Contains("dlv-pick")), "Đợt 2");
    TypeBox(Nth("fg-nums", 0), "2"); Pick(SizeBox(0), z1);
    RShot(Num() + "_lich_giao_chon_dot_khi_xuat");
    Click("Xuất kho");
    var st2 = x.Dlv.Status(o);
    Expect(x.Fg.Docs(o, "OUT").Count == 2 && st2[1].ShippedTotal == per && st2[0].ShippedTotal == per * 2, $"lịch giao: phiếu xuất chọn Đợt 2 → trừ đợt 2 ({st2[1].ShippedTotal} bộ)");
    Expect(All<TextBlock>().Any(t => t.Text == "Đợt 2") , "lịch giao: danh sách phiếu xuất hiện cột đợt giao");
    RShot(Num() + "_lich_giao_phieu_xuat");
    w.Open(QuanLyNPL.App.Screens.OrderDetailScreen.ScreenTitle, new QuanLyNPL.App.Screens.OrderDetailScreen(o)); Pump();
    RShot(Num() + "_lich_giao_tinh_trang");
    { var (w0, h0) = (w.Width, w.Height); w.Width = 1366; w.Height = 1900; Pump(); using (var fr = w.CaptureRenderedFrame()) fr?.Save(Path.Combine(repDir, Num() + "_lich_giao_form_day_du.png")); w.Width = w0; w.Height = h0; Pump(); }
}

// ---- Cải tiến cho thủ kho: mở máy biết việc, phím tắt, số hóa đơn KH, người vận hành, số lần in, checklist, phiếu kiểm kê, báo cáo ngày, thư mục tài liệu ----
{
    Expect(firstScreen == "Việc cần làm", $"mở máy: màn đầu tiên là Việc cần làm ({firstScreen})");
    var oid = x.Q.Orders().First(o => o.No == "DH-0412").Id;
    Go("Việc cần làm");
    var items = QuanLyNPL.App.Screens.HomeScreen.Items();
    Expect(items.Any(i => i.Bucket == QuanLyNPL.App.Screens.HomeScreen.Pending) && w.GetVisualDescendantsTexts().Any(t => t.StartsWith("Đang dở dang (")),
        $"Việc cần làm: nhóm cần làm ngay {items.Count(i => i.Bucket == "Cần làm ngay")}, đang dở dang {items.Count(i => i.Bucket == "Đang dở dang")}, cần lưu ý {items.Count(i => i.Bucket == "Cần lưu ý")}");
    Expect(items.Any(i => i.Item.Target is "fgpack" or "fgship"), "Việc cần làm: có việc kho thành phẩm (thùng chưa đóng / chờ xuất)");
    RShot(Num() + "_viec_can_lam");
    // đơn còn 2 ngày đến hạn giao mà chưa cấp đủ NPL: Cần làm ngay, nút Cấp phát mở đúng đơn (trước đây không báo)
    {
        var late = x.Q.Orders(status: "OPEN").FirstOrDefault(o => x.Issue.Progress(o.Id) is { Count: > 0 } pg && pg.Any(p => p.P.Ordered > p.P.Issued));
        Expect(late is not null, "Việc cần làm: có đơn chưa cấp đủ để thử hạn giao");
        if (late is not null)
        {
            var oldDue = Db.Scalar(x.C, "SELECT due_date FROM \"order\" WHERE id=$o", null, ("$o", late.Id));
            Db.Exec(x.C, "UPDATE \"order\" SET due_date=$d WHERE id=$o", null, ("$d", Db.Date(DateTime.Today.AddDays(2))), ("$o", late.Id));
            var due = QuanLyNPL.App.Screens.HomeScreen.Items().FirstOrDefault(i => i.Item.Group == WorkflowService.DueGroup && i.Item.OrderId == late.Id);
            Expect(due.Bucket == QuanLyNPL.App.Screens.HomeScreen.Urgent, $"Việc cần làm: đơn {late.No} còn 2 ngày đến hạn giao, chưa cấp đủ → Cần làm ngay ({due.Item?.Title})");
            if (due.Item is not null)
            {
                QuanLyNPL.App.Screens.HomeScreen.Open(due.Item); Pump();
                Expect(w.CurrentScreen is QuanLyNPL.App.Screens.IssueScreen && All<ComboBox>().Any(cb => cb.SelectedItem?.ToString()?.StartsWith(late.No) == true), "Việc cần làm: nút Cấp phát mở màn Cấp phát đúng đơn sắp hạn");
            }
            Db.Exec(x.C, "UPDATE \"order\" SET due_date=$d WHERE id=$o", null, ("$d", oldDue), ("$o", late.Id));
            Go("Việc cần làm");
        }
    }
    // phím tắt
    w.Shortcut(Avalonia.Input.Key.F1, Avalonia.Input.KeyModifiers.None); Pump();
    Expect(w.ModalOpen && w.ModalTitle == "Phím tắt", "phím tắt: F1 mở bảng phím tắt");
    RShot(Num() + "_phim_tat"); w.CloseModal(); Pump();
    w.Shortcut(Avalonia.Input.Key.D3, Avalonia.Input.KeyModifiers.Alt); Pump();
    Expect(w.CurrentScreen?.Title == MainWindow.Modules[2].Items[0].Make().Title, "phím tắt: Alt+3 mở phân hệ thứ 3");
    w.Shortcut(Avalonia.Input.Key.F2, Avalonia.Input.KeyModifiers.None); Pump();
    Expect(w.CurrentScreen is QuanLyNPL.App.Screens.HomeScreen, "phím tắt: F2 về Việc cần làm");
    Go("Tồn hiện tại");
    w.Shortcut(Avalonia.Input.Key.E, Avalonia.Input.KeyModifiers.Control); Pump();
    Expect(w.LastFile is string lf && File.Exists(lf) && lf.StartsWith(Path.Combine(docRoot, "Báo cáo")), "phím tắt: Ctrl+E xuất Excel, lưu vào thư mục tài liệu › Báo cáo (" + w.LastFile + ")");
    // đơn đang làm: chọn đơn ở một màn → màn khác mở với đúng đơn đó
    var other = x.Q.Orders(status: "OPEN").First(o => o.No != "DH-0412");
    Go("Nhập thành phẩm"); Pick(ComboWith(other.No), other.No);
    Go("Đóng thùng / kiện");
    Expect((ComboWith(other.No).SelectedItem?.ToString() ?? "").StartsWith(other.No), $"đơn đang làm: chọn {other.No} ở Nhập TP → Đóng thùng mở sẵn {other.No}");
    Go("Cấp phát cho tổ");
    Expect((ComboWith(other.No).SelectedItem?.ToString() ?? "").StartsWith(other.No), $"đơn đang làm: Cấp phát cho tổ cũng mở sẵn {other.No}");
    // xuất thành phẩm không cần chọn size (số thùng là duy nhất trong đơn) + nút in phiếu vừa xuất
    var waitPack = x.Fg.Packs(oid).FirstOrDefault(p => p.Status == "Đã đóng");
    if (waitPack is not null)
    {
        Go("Xuất thành phẩm"); Pick(ComboWith("DH-0412"), "DH-0412");
        Expect(All<ComboBox>().First(cb => cb.Classes.Contains("fg-size")).SelectedItem?.ToString() == "(mọi size)", "xuất thành phẩm: dòng xuất mặc định (mọi size)");
        TypeBox(All<TextBox>().First(t => t.Classes.Contains("fg-nums")), waitPack.No.ToString());
        if (waitPack.Kind != FinishedGoodsService.Thung) Pick(All<ComboBox>().First(cb => cb.Items.Cast<object>().Any(o => o.ToString() == "Kiện")), "Kiện");
        var before = x.Fg.Docs(oid, "OUT").Count;
        Click("Xuất kho");
        Expect(x.Fg.Docs(oid, "OUT").Count == before + 1 && All<Button>().Any(b => b.Classes.Contains("status-action") && b.Content as string == "In phiếu (tiếng Việt)"),
            "xuất thành phẩm: xuất theo số thùng không chọn size; thanh trạng thái có nút In phiếu / Packing list");
        RShot(Num() + "_xuat_tp_in_ngay");
        All<Button>().First(b => b.Classes.Contains("status-action") && b.Content as string == "In phiếu (tiếng Việt)").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Pump();
        Expect(w.LastFile is string xf && File.Exists(xf) && xf.Contains("Phiếu xuất thành phẩm"), "xuất thành phẩm: bấm In phiếu vừa xuất → PDF lưu vào thư mục đơn (" + w.LastFile + ")");
    }
    // dải quy trình ở Việc cần làm: bấm bước Xuất hàng mở màn Xuất thành phẩm; màn nhập liệu không có dải (mục 86), menu có số việc chờ
    Go("Việc cần làm");
    var steps = All<Button>().Where(b => b.Classes.Contains("flow-step")).ToList();
    Expect(steps.Count == 5, "dải quy trình: 5 bước ở Việc cần làm");
    steps.Last().RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Pump();
    Expect(w.CurrentScreen is QuanLyNPL.App.Screens.FgShipScreen && !All<Button>().Any(b => b.Classes.Contains("flow-step")), "dải quy trình: bấm bước Xuất hàng → mở Xuất thành phẩm, màn nhập liệu không có dải");
    Expect(All<Border>().Any(b => b.Classes.Contains("nav-badge")), "menu: bước đang ùn việc có số việc chờ");

    // phiếu cấp: số lượng ở khung riêng chủng loại × size (chiếc) + tổng, không dồn một dòng chữ
    Go("Cấp phát cho tổ");
    {
        var m = All<Control>().FirstOrDefault(p => p.Classes.Contains("issue-matrix"));
        Expect(m is not null && HasTextAny("SỐ LƯỢNG CẤP – CHỦNG LOẠI × SIZE") && w.GetVisualDescendantsTexts().Contains("Tổng sản phẩm"),
            "phiếu cấp: khung số lượng chủng loại × size riêng, có Tổng sản phẩm");
    }

    // khóa nút khi đang xử lý: bấm hai lần liên tiếp chỉ chạy một lần; xong thì mở lại
    {
        var tcs = new TaskCompletionSource(); var runs = 0;
        var bb = Ui.BtnAsync("Thử khóa", async () => { runs++; await tcs.Task; });
        bb.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); bb.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Pump();
        var locked = !bb.IsEnabled && runs == 1;
        tcs.SetResult(); Pump();
        Expect(locked && bb.IsEnabled && runs == 1, "nút đang xử lý: khóa đến khi xong (bấm 2 lần chỉ chạy 1 lần), xong mở lại");
    }

    // Ctrl+S ưu tiên khung đang nhập: ô người vận hành → nút Lưu của khung Thông tin đơn vị
    Go("Nơi xuất / Nơi nhận");
    var op2 = All<TextBox>().First(t => t.Classes.Contains("company-operator")); op2.Focus(); TypeBox(op2, "Lê Thủ Kho");
    w.Shortcut(Avalonia.Input.Key.S, Avalonia.Input.KeyModifiers.Control); Pump();
    Expect(x.Company.Operator == "Lê Thủ Kho", "phím tắt: Ctrl+S bấm nút Lưu của khung đang nhập (Thông tin đơn vị)");

    // người vận hành + số hóa đơn KH ở phiếu nhập
    Go("Nơi xuất / Nơi nhận");
    var opBox = All<TextBox>().First(t => t.Classes.Contains("company-operator"));
    TypeBox(opBox, "Trần Văn Thủ Kho");
    var coCard = Avalonia.VisualTree.VisualExtensions.GetVisualAncestors(opBox).OfType<Border>().First(b => Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(b).OfType<Button>().Any(x => x.Content as string == "Lưu"));
    Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(coCard).OfType<Button>().First(x => x.Content as string == "Lưu").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Pump();
    Expect(x.Company.Operator == "Trần Văn Thủ Kho", "thông tin đơn vị: lưu người vận hành");
    RShot(Num() + "_thong_tin_don_vi");
    Go("Phiếu nhập");
    Pick(All<ComboBox>().First(cb => cb.Items.Cast<object>().Any(o => o.ToString()!.StartsWith("KH01"))), "KH01");
    TypeBox(All<TextBox>().First(t => t.Watermark as string == "0"), "3");
    TypeBox(All<TextBox>().First(t => t.Classes.Contains("receipt-invoice")), "HD-KH-778899");
    // mục 81: "Theo chứng từ" tự bằng thực nhận; sửa khi lệch thì hiện ô ghi chú, tồn vẫn theo thực nhận
    TextBox Rc(string cls, string mat) => All<TextBox>().First(t => t.Classes.Contains(cls) && t.Tag as string == mat);
    TypeBox(Rc("rc-qty", "NUT"), "950");
    Expect(Rc("rc-docqty", "NUT").Text == "950" && !Rc("rc-note", "NUT").IsVisible, "phiếu nhập: Theo chứng từ tự điền bằng thực nhận");
    TypeBox(Rc("rc-docqty", "NUT"), "1.000"); TypeBox(Rc("rc-qty", "NUT"), "960");
    Expect(Rc("rc-docqty", "NUT").Text == "1.000" && Rc("rc-note", "NUT").IsVisible, "phiếu nhập: đã sửa chứng từ thì không đổi theo thực nhận, lệch thì hiện ô ghi chú");
    TypeBox(Rc("rc-note", "NUT"), "Khách giao bù");
    TypeBox(Rc("rc-docqty", "NHAN"), "20");
    Click("Lưu nháp");
    Expect(HasTextAny("chưa nhập số thực nhận") && !x.Q.Docs("IN").Any(d => d.InvoiceNo == "HD-KH-778899"), "phiếu nhập: có số chứng từ mà quên thực nhận thì báo, không bỏ sót dòng");
    TypeBox(Rc("rc-qty", "NHAN"), "0");
    RShot(Num() + "_phieu_nhap_so_hoa_don");
    Click("Lưu nháp");
    var rd = x.Q.Docs("IN").OrderByDescending(d => d.Id).First();
    var rl = x.Q.DocLines(rd.Id).ToDictionary(l => l.Material);
    Expect(rl["NUT"].Qty == 960 && rl["NUT"].DocQty == 1000 && rl["NUT"].LineNote == "Khách giao bù" && rl["NHAN"].Qty == 0 && rl["NHAN"].DocQty == 20 && rl.Values.Count(l => l.DocQty == l.Qty) == 1, "phiếu nhập: lưu số chứng từ, ghi chú lệch");
    Expect(Rc("rc-docqty", "NUT").Text == "1.000" && Rc("rc-note", "NUT").Text == "Khách giao bù", "phiếu nhập: mở lại nháp còn số chứng từ và ghi chú");
    Expect(rd.InvoiceNo == "HD-KH-778899", "phiếu nhập: lưu số hóa đơn của khách hàng (" + rd.InvoiceNo + ")");
    // số lần in + thư mục tự xếp theo khách hàng
    var p1 = Path.Combine(outDir, "in_lan_1.pdf"); var p2 = Path.Combine(outDir, "in_lan_2.pdf");
    using (var f1 = File.Create(p1)) VoucherPdf.Generate(x.C, rd.Id, f1);
    using (var f2 = File.Create(p2)) VoucherPdf.Generate(x.C, rd.Id, f2);
    Expect(PrintLog.Count(x.C, "NPL", rd.Id) == 2, "in phiếu: đếm số lần in (lần 2 = bản in lại)");
    Click("In phiếu (PDF)");
    Expect(w.LastFile is string vf && vf.Contains(Path.Combine("Phiếu nhập NPL")) && vf.Contains("KH01") && File.Exists(vf), "in phiếu: tự lưu vào thư mục Khách hàng › Phiếu nhập NPL (" + w.LastFile + ")");
    // checklist đóng gói
    Go("Đóng thùng / kiện"); Pick(ComboWith("DH-0412"), "DH-0412");
    var all = All<CheckBox>().First(c => (c.Content as string ?? "").StartsWith("Gồm cả thùng")); all.IsChecked = true; Pump();
    RShot(Num() + "_checklist_dong_goi_man_hinh");
    Click("In checklist (PDF)");
    Expect(w.LastFile is string cf && File.Exists(cf) && cf.Contains(Path.Combine("MH-2204", "DH-0412", "Checklist đóng gói")), "checklist đóng gói: PDF lưu vào Khách hàng › Mã hàng › Đơn › Checklist đóng gói (" + w.LastFile + ")");
    var cl = x.Fg.PackChecklist(oid, false);
    using (var fs = File.Create(Path.Combine(repDir, "checklist_dong_goi.pdf"))) ReportExporter.ToPdf(cl, fs, QuanLyNPL.App.Ui.Org);
    // phiếu kiểm kê
    Go("Kiểm kê & điều chỉnh tồn");
    Click("Xuất phiếu kiểm kê Excel");
    Expect(w.LastFile is string kf && File.Exists(kf) && kf.Contains("Kiểm kê"), "phiếu kiểm kê: xuất Excel vào thư mục Kiểm kê (" + w.LastFile + ")");
    using (var fs = File.Create(Path.Combine(repDir, "phieu_kiem_ke.pdf"))) ReportExporter.ToPdf(x.Reports.CountSheet(x.Q.Customers().First(k => k.Code == "KH01").Id, true), fs, QuanLyNPL.App.Ui.Org);
    RShot(Num() + "_kiem_ke_in_phieu");
    // báo cáo ngày
    Go(QuanLyNPL.App.Screens.DailyScreen.ScreenTitle);
    Expect(x.Reports.Daily(DateTime.Today).Rows.Count > 0 && w.GetVisualDescendantsTexts().Any(t => t.StartsWith("Báo cáo ngày ")), "báo cáo ngày: phiếu NPL + thành phẩm trong ngày");
    RShot(Num() + "_bao_cao_ngay");
    using (var fs = File.Create(Path.Combine(repDir, "bao_cao_ngay.pdf"))) ReportExporter.ToPdf(x.Reports.Daily(DateTime.Today), fs, QuanLyNPL.App.Ui.Org);
}

// Khóa tự động
x.Pin.IdleMinutes = 1; w.ResetIdle();
Expect(!w.IsLocked, "đang mở khóa");
foreach (var o in LockAudit(w)) errors.Add("SAI: " + o);
// Máy kho để phần mềm chạy qua đêm: sang ngày mới tự sao lưu (trước chỉ sao lưu khi mở phần mềm)
{
    var tomorrow = DateTime.Now.AddDays(1);
    var f = Path.Combine(x.BackupDir, $"TuDong_{tomorrow:yyyy-MM-dd}.db");
    Expect(!x.DailyBackup(DateTime.Now) && x.DailyBackup(tomorrow) && File.Exists(f) && !x.DailyBackup(tomorrow.AddMinutes(5)),
        "chạy qua đêm: sang ngày mới tự sao lưu một lần (TuDong_<ngày mới>)");
    File.Delete(f);
}

var logDir = Path.Combine(dataDir, "logs");
if (Directory.Exists(logDir)) foreach (var f in Directory.GetFiles(logDir)) errors.Add(File.ReadAllText(f));
File.WriteAllLines(Path.Combine(outDir, "bo_cuc.txt"), layout);
// ---- Bản Khách hàng: dữ liệu khai báo chỉ xem, chỉ cập nhật bằng gói cấu hình ----
{
    Edition.IsAdmin = false; Edition.Apply();
    bool HasBtn(string t) => All<Button>().Any(b => b.Content as string == t);
    bool HasText(string t) => All<TextBlock>().Any(b => (b.Text ?? "").Contains(t));
    Go("Khách hàng"); Expect(!HasBtn("Lưu khách hàng") && HasText("bản Khách hàng chỉ xem"), "bản Khách hàng: màn Khách hàng chỉ xem"); Expect(HasBtn("Lưu liên hệ"), "bản Khách hàng: vẫn sửa được liên hệ khách hàng");
    Go("Nguyên phụ liệu"); Expect(!HasBtn("Lưu NPL mới") && !HasBtn("Nhập từ Excel") && HasText("bản Khách hàng chỉ xem"), "bản Khách hàng: danh mục NPL chỉ xem");
    Expect(!HasBtn("Lưu quy đổi"), "bản Khách hàng: quy đổi đơn vị NPL nhận từ gói, không sửa");
    Expect(MainWindow.Modules.Any(m => m.Title == "Thiết lập" && m.Items.Any(i => i.Title == "Gói cấu hình mã hàng") && m.Items.Any(i => i.Title == "Mã hàng")) && MainWindow.Modules.Select(m => m.Title).SequenceEqual(MainWindow.Modules.Select(m => m.Title).Distinct()),
        "bản Khách hàng: cùng cây menu theo phân hệ, có Gói cấu hình mã hàng và Mã hàng trong Thiết lập");
    Go("Lưới size"); Expect(!HasBtn("Lưu lưới mới"), "bản Khách hàng: lưới size chỉ xem");
    Go("Mã hàng"); Expect(!HasBtn("Lưu mã hàng") && HasBtn("Cài gói cấu hình mã hàng (.qlnpl)…"), "bản Khách hàng: mã hàng chỉ xem, có nút cài gói");
    Go("Chủng loại"); Expect(!HasBtn("Lưu chủng loại"), "bản Khách hàng: chủng loại chỉ xem");
    Go("BOM & định mức"); RShot(Num() + "_ban_khach_hang_bom");
    Expect(!HasBtn("Lưu phiên bản mới") && !HasBtn("Nhập từ Excel → phiên bản mới") && !HasBtn("Tạo BOM"), "bản Khách hàng: BOM chỉ xem (bảng định mức + xuất Excel)");
    Go("Gói cấu hình mã hàng"); RShot(Num() + "_ban_khach_hang_goi_cau_hinh");
    Expect(!HasBtn("Xuất gói…") && HasBtn("Chọn gói cấu hình (.qlnpl)…"), "bản Khách hàng: chỉ cài gói, không có xuất gói");
    Go("Cấp phát cho tổ"); RShot(Num() + "_ban_khach_hang_cap_phat");
    // ---- Gói tính năng: chưa cài → mọi phần hiện trên menu nhưng màn hình chỉ xem ----
    var fpub = File.ReadAllText(Path.Combine(dataDir, "khoa_thu.pub")); var fkey = File.ReadAllText(Path.Combine(dataDir, "khoa_thu.pem"));
    Features.Load(x.C, new[] { fpub }); x.RefreshFeatures(); w.RefreshMachineLock();
    Go("Phiếu nhập");
    Expect(HasText("KHÓA TÍNH NĂNG") && All<Button>().Where(b => (b.Content as string ?? "").StartsWith("Lưu") || (b.Content as string ?? "").StartsWith("Xác nhận")).All(b => !b.IsEnabled)
        && All<Button>().Any(b => b.Classes.Contains("primary") && !b.IsEnabled)
        && All<Button>().Any(b => b.Classes.Contains("feature-locked")), "gói tính năng: chưa cài → menu vẫn hiện (mờ), màn hình chỉ xem, nút thao tác bị khóa");
    if (x.Q.Docs("OUT").FirstOrDefault(d => d.Status == "DRAFT" && d.OrderId is not null && d.Scope is not null && d.RefDocId is null) is { } lockedDraft)
    {
        w.Open("Cấp phát cho tổ", new QuanLyNPL.App.Screens.IssueScreen(lockedDraft.OrderId!.Value, lockedDraft.Id)); Pump();
        Expect(HasText("Phiếu nháp " + lockedDraft.DocNo) && All<CalendarDatePicker>().All(c => !c.IsEnabled), "gói tính năng: chưa cài → không đổi được ngày của phiếu nháp");
    }
    else Expect(false, "gói tính năng: cần có phiếu cấp nháp để thử khóa ô ngày");
    RShot(Num() + "_tinh_nang_chua_cai");
    Go("Tồn thành phẩm");
    Expect(All<Button>().Where(b => b.Classes.Contains("view-toggle")).All(b => b.IsEnabled) && All<Button>().Any(b => b.Classes.Contains("view-toggle")),
        "khóa tính năng: vẫn đổi được kiểu xem (Theo chủng loại / Đồng bộ / Đóng gói) để xem số liệu");
    try { x.Stock.CreateDraft("IN", "TN-01", new[] { (x.Q.Materials().First().Code, 1m) }); Expect(false, "gói tính năng: tầng dữ liệu chặn"); }
    catch (BusinessException ex) { Expect(ex.Message.Contains("chưa được cấp phép"), "gói tính năng: tầng dữ liệu chặn lập phiếu NPL khi chưa có gói"); }
    string InstallLicense(IEnumerable<FeatureGrant> g, string file)
    {
        var path = Path.Combine(dataDir, file);
        File.WriteAllBytes(path, Features.Export(x.C, MachineIdentity.Current.Code, g, "Gói thử", null, fkey));
        Go("Gói cấu hình mã hàng");
        All<QuanLyNPL.App.Screens.ConfigScreen>().First().LoadPackage(path, new[] { fpub }); Pump();
        return path;
    }
    // Core + Kho TP (TP còn 10 ngày), chưa có Kho NPL
    InstallLicense(new[] { new FeatureGrant(Features.Core, null), new FeatureGrant(Features.Tp, DateTime.Today.AddDays(10)) }, "tn1.qlnpl");
    RShot(Num() + "_tinh_nang_xem_truoc");
    Click("Cài gói tính năng");
    Expect(Features.Has(Features.Core) && Features.Has(Features.Tp) && !Features.Has(Features.Npl) && x.Fg.Standalone,
        "gói tính năng Core + Kho TP: cài xong; không có Kho NPL → kho thành phẩm nhập theo số lượng đơn");
    RShot(Num() + "_tinh_nang_da_cai");
    Expect(x.Flow.Safety().Any(t => t.Title.Contains("Kho thành phẩm sắp hết hạn: còn 10 ngày")), "gói tính năng: Việc cần làm báo sắp hết hạn");
    Go("Nhập thành phẩm"); Expect(!HasText("KHÓA TÍNH NĂNG"), "gói tính năng: Kho TP dùng được");
    Go("Phiếu nhập"); Expect(HasText("KHÓA TÍNH NĂNG"), "gói tính năng: Kho NPL vẫn chỉ xem");
    Go("Khách hàng"); Expect(HasBtn("Lưu khách hàng"), "gói tính năng Core: tự khai báo khách hàng, mã hàng, lưới size");
    Go("Nguyên phụ liệu"); Expect(!HasBtn("Lưu NPL mới") && HasText("KHÓA TÍNH NĂNG"), "gói tính năng: chưa có Kho NPL → NPL chỉ xem");
    // Đủ 3 tính năng, vĩnh viễn
    InstallLicense(new[] { new FeatureGrant(Features.Core, null), new FeatureGrant(Features.Npl, null), new FeatureGrant(Features.Tp, null) }, "tn2.qlnpl");
    Click("Cài gói tính năng");
    Expect(Features.Has(Features.Npl) && !x.Fg.Standalone, "gói tính năng đủ: Kho NPL dùng được, kho TP nhập theo NPL đã cấp");
    // ---- Phiếu từ điện thoại (mục 83): ghép bằng nút thật, gửi qua cổng mạng thật, sửa số, xác nhận, không nhận, ngắt ----
    {
        MachineLock.Reset(); w.RefreshMachineLock();   // dữ liệu thử có gói cấp cho máy khác → đang CHỈ XEM
        PhoneLink.StartIfPaired(); Expect(!PhoneLink.Running, "điện thoại: chưa ghép máy nào thì phần mềm không mở cổng mạng");
        Expect(MainWindow.Modules[0].Items.Any(i => i.Title == "Phiếu từ điện thoại" && !i.Hidden), "điện thoại: bản Khách hàng có mục Phiếu từ điện thoại trong Tổng quan");
        Go("Phiếu từ điện thoại"); RShot(Num() + "_dien_thoai_chua_ghep");
        Click("Ghép điện thoại"); Expect((Dialog.LastMessage ?? "").Contains("tên") || w.StatusText.Contains("tên"), "điện thoại: chưa đặt tên thì nhắc (" + Dialog.LastMessage + ")");
        All<TextBox>().First(t => t.Classes.Contains("phone-name")).Text = "Điện thoại Kho 1"; Click("Ghép điện thoại"); Pump(); RShot(Num() + "_dien_thoai_ma_qr");
        Expect(PhoneLink.Running && All<Image>().Any(i => i.Classes.Contains("phone-qr")), "điện thoại: hiện mã QR, mở cổng nhận");
        var uid = PhoneLink.PairingUid!; var key = Convert.FromBase64String((string)Db.Scalar(x.C, "SELECT key FROM phone_device WHERE uid=$u", null, ("$u", uid))!);
        System.Text.Json.Nodes.JsonNode? Send(string? doc, string kind = "NPL", object? data = null, double hoursAgo = 0)
        {
            var rid = Guid.NewGuid().ToString("N"); var J = (object o) => System.Text.Json.JsonSerializer.SerializeToNode(o)!;
            var at = new DateTimeOffset(DateTime.Now.AddHours(-hoursAgo)).ToUnixTimeMilliseconds();
            var req = J(new { rid, inst = "kiem-thu-ui-1", now = DateTimeOffset.Now.ToUnixTimeMilliseconds(), hash = "", docs = doc is null ? Array.Empty<object>() : new object[] { new { uid = doc, rev = 1, kind, at, data } }, ask = doc is null ? Array.Empty<string>() : new[] { doc } });
            var body = PhoneCrypto.Seal(key, System.Text.Encoding.UTF8.GetBytes(req.ToJsonString()), PhoneCrypto.ReqAad(uid)); var port = PhoneLink.Port;
            var t = Task.Run(async () => { using var h = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(20) }; using var m = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{port}/gsk/1") { Content = new ByteArrayContent(body) }; m.Headers.Add("X-GSK-Device", uid); var r = await h.SendAsync(m); return r.IsSuccessStatusCode ? await r.Content.ReadAsByteArrayAsync() : null; });
            while (!t.IsCompleted) { Pump(); Thread.Sleep(5); }
            Pump(); return t.Result is { } b ? System.Text.Json.Nodes.JsonNode.Parse(PhoneCrypto.Open(key, b, PhoneCrypto.ResAad(uid, rid))!) : null;
        }
        var hello = Send(null); Expect(hello?["cat"]?["mat"]?.AsArray().Count > 0 && !w.IsLocked && w.StatusText.Contains("Đã ghép Điện thoại Kho 1"), "điện thoại: ghép xong khung mã QR tự đóng, có danh mục");
        var cust = x.Q.Customers().First(c => c.Code == "KH01").Id; decimal before = x.Stock.OnHand("CHI"), nut = x.Stock.OnHand("NUT");
        Go("Việc cần làm"); Send("ui-phieu-1", "NPL", new { cust, lines = new object[] { new { m = "CHI", q = "95.5", d = "100" }, new { m = "NUT", q = "300" } } }, 26);
        Expect(w.StatusText.Contains("1 phiếu từ điện thoại") && All<Button>().Any(b => b.Content as string == "Mở phiếu từ điện thoại"), "điện thoại: phiếu về thì báo ở thanh trạng thái, có nút mở");
        Go("Việc cần làm"); Expect(HasText("nhập trên điện thoại chờ xác nhận"), "điện thoại: hiện trong Việc cần làm");
        var order = x.Q.Orders().First(o => o.No == "DH-0412").Id; Send("ui-phieu-2", "COUNT", new { cust, lines = new object[] { new { m = "KHOA", q = "7", t = DateTimeOffset.Now.ToUnixTimeMilliseconds() } } });
        Go("Phiếu từ điện thoại"); RShot(Num() + "_dien_thoai_phieu_cho"); Expect(x.Phone.Waiting == 2 && x.Stock.OnHand("CHI") == before, "điện thoại: 2 phiếu chờ, tồn kho chưa đổi");
        void Row(string cls, string kind) { var docs = x.Phone.Docs(true); All<Button>().Where(b => b.Classes.Contains(cls)).ElementAt(docs.FindIndex(d => d.Kind == kind)).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Pump(); }
        Row("phone-view", "NPL"); RShot(Num() + "_dien_thoai_xem_phieu"); foreach (var o in LayoutAudit(w)) errors.Add("điện thoại: " + o);
        var qb = All<TextBox>().First(t => t.Classes.Contains("phone-qty")); qb.Text = "96"; Pump(); Send("ui-phieu-3", "NPL", new { cust, lines = new object[] { new { m = "NUT", q = "5" } } });
        Expect(All<TextBox>().First(t => t.Classes.Contains("phone-qty")).Text == "96", "điện thoại: đang sửa số mà có phiếu mới về, số đang gõ không mất");
        All<Button>().Last(b => b.Content as string == "Xác nhận").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Pump();
        var nk = x.Q.Docs("IN").First(); Expect(x.Stock.OnHand("CHI") == before + 96 && x.Stock.OnHand("NUT") == nut + 300 && nk.Date.Date == DateTime.Today.AddDays(-1) | nk.Date.Date == DateTime.Today.AddDays(-2), $"điện thoại: xác nhận theo số đã sửa, ngày chứng từ là ngày nhập ({nk.DocNo} {nk.Date:dd/MM})");
        Expect((string?)Send("ui-phieu-1", "NPL", new { cust, lines = new object[] { new { m = "CHI", q = "95.5" } } })?["st"]?["ui-phieu-1"]?["s"] == "DONE" && x.Stock.OnHand("CHI") == before + 96, "điện thoại: gửi lại phiếu đã xác nhận không vào kho lần hai");
        Row("phone-ok", "COUNT"); Expect(x.Stock.OnHand("KHOA") == 7, "điện thoại: xác nhận kiểm kê ngay ở dòng");
        Row("phone-view", "NPL"); Click("Không nhận…"); Expect(x.Phone.Waiting == 0 && x.Stock.OnHand("NUT") == nut + 300, "điện thoại: không nhận thì không vào kho"); RShot(Num() + "_dien_thoai_xong");
        Click("Ngắt"); Expect(Send(null) is null && !x.Phone.HasDevices, "điện thoại: ngắt rồi thì máy đó bị từ chối"); PhoneLink.Stop(); Expect(!PhoneLink.Running, "điện thoại: đóng cổng");
    }
    Go("Nguyên phụ liệu"); Expect(HasBtn("Lưu NPL mới") && !HasText("KHÓA TÍNH NĂNG"), "gói tính năng Kho NPL: tự khai báo NPL");
    Go("BOM & định mức"); Expect(!HasText("chỉ xem – nhận từ gói cấu hình"), "gói tính năng Kho NPL: tự khai báo BOM & định mức");
    RShot(Num() + "_tinh_nang_khai_bao_bom");
    // Ảnh cho website: giao diện thật của bản Khách hàng (không chỉnh sửa; chọn màn hình thể hiện kết quả, không chụp phần khai báo định mức)
    var webDir = Path.Combine(outDir, "web"); Directory.CreateDirectory(webDir);
    foreach (var (screen, file) in new[] { ("Việc cần làm", "viec-can-lam"), ("Đơn hàng", "don-hang"), ("Định mức một bộ", "bom-ma-tran"), ("Cấp phát cho tổ", "cap-phat"),
        ("Cân đối tổ", "can-doi"), ("Tồn hiện tại", "ton-kho"), ("Số bộ tối đa sản xuất được", "so-bo-toi-da"), ("Quyết toán & đóng đơn", "quyet-toan"),
        ("Tiến độ cấp phát theo size", "tien-do-cap"), ("Kiểm tra đáp ứng", "kiem-tra-dap-ung"), ("Gói cấu hình mã hàng", "goi-cau-hinh"),
        ("Phiếu nhập", "nhap-kho"), ("Tổng quan đơn hàng & NPL", "tong-quan"), ("Đáp ứng đơn hàng", "dap-ung"), ("Nhật ký thay đổi", "nhat-ky"),
        ("Khóa sổ & kiểm tra dữ liệu", "khoa-so"), (QuanLyNPL.App.Screens.ReturnScreen.TabTra, "tra-bu"), ("Nhập – xuất – tồn", "nxt"),
        ("Tiến độ đóng gói", "tp-tien-do"), ("Nhập thành phẩm", "tp-nhap"), ("Đóng thùng / kiện", "tp-dong-thung"), ("Xuất thành phẩm", "tp-xuat"),
        ("Tồn thành phẩm", "tp-ton"), ("Báo cáo thành phẩm", "tp-bao-cao") })
    {
        Go(screen); Pump();
        using (var fr = w.CaptureRenderedFrame()) fr?.Save(Path.Combine(webDir, file + ".png"));
        if (screen == "Đơn hàng")
        {   // minh hoạ nhập số bộ theo ma trận size (không lưu)
            var cells = All<TextBox>().Where(t => t.Watermark as string == "0").ToList();
            foreach (var (t, v) in cells.Zip(new[] { "40", "30", "30", "20" })) t.Text = v;
            Pump(); using (var fr = w.CaptureRenderedFrame()) fr?.Save(Path.Combine(webDir, file + "-ma-tran.png"));
        }
        // Bản chụp thêm với đơn đã cấp một phần (DH-0412) để thấy tiến độ, dư/thiếu thật
        if (screen != "Phiếu nhập" && All<ComboBox>().FirstOrDefault(cb => cb.Items.Cast<object>().Any(o => o.ToString()!.StartsWith("DH-0412"))) is { } ocb)
        {
            Pick(ocb, "DH-0412");
            using (var fr = w.CaptureRenderedFrame()) fr?.Save(Path.Combine(webDir, file + "-0412.png"));
            if (screen == "Kiểm tra đáp ứng")
            {   // bảng nhiều cột: chụp thêm khung rộng để thấy đủ cột Thiếu / Trạng thái
                var (w0, h0) = (w.Width, w.Height); w.Width = 2600; w.Height = 1200; Pump();
                using (var fr = w.CaptureRenderedFrame()) fr?.Save(Path.Combine(webDir, file + "-0412-rong.png"));
                w.Width = w0; w.Height = h0; Pump();
            }
        }
    }
    Console.WriteLine("ảnh website: " + webDir);
    Crawl("Khách hàng");
    Go("Kiểm tra đáp ứng"); Click("Một đơn"); Pick(All<ComboBox>().First(cb => cb.Items.Cast<object>().Any(o => o.ToString()!.StartsWith("DH-0412"))), "DH-0412");
    Expect(HasText("ĐVT khác nhau") && !All<TextBlock>().Any(t => (t.Text ?? "").StartsWith("Tổng ") && (t.Text ?? "").Contains("Nhu cầu:")),
        "kiểm tra đáp ứng: bảng có cột ĐVT, không cộng lẫn m / cái / cuộn");
    {   // mỗi dòng phải cân: Tồn = Đã nhập − Đã cấp − Bù hao hụt − Xuất khác; Cân đối = Đã cấp + Tồn − Giữ đơn khác − Nhu cầu
        var av = x.Reports.OrderAvailability(x.Q.Orders().First(o => o.No == "DH-0412").Id);
        Expect(av.Headers[3] == "Khâu" && av.Headers[4] == "Nhu cầu" && av.Headers[5] == "Đã nhập" && av.Headers[6].StartsWith("Cân đối") && av.Headers[7] == "Trạng thái"
            && av.Headers[8] == "Tồn khả dụng"
            && av.Rows.All(r => (decimal)r[5]! - (decimal)r[9]! - (decimal)r[10]! - (decimal)r[11]! == (decimal)r[12]!
            && (decimal)r[9]! + (decimal)r[12]! - (decimal)r[14]! - (decimal)r[4]! == (decimal)r[6]!), "kiểm tra đáp ứng: thứ tự cột Nhu cầu → Đã nhập → Cân đối → Trạng thái → Tồn khả dụng; mọi dòng tự cân");
        foreach (var r in av.Rows) Console.WriteLine("  ĐÁP ỨNG " + string.Join(" | ", r));
    }
    Go("Số bộ tối đa sản xuất được"); Pick(All<ComboBox>().First(cb => cb.Items.Cast<object>().Any(o => o.ToString()!.StartsWith("DH-0412"))), "DH-0412");
    Expect(!All<TextBlock>().Any(t => (t.Text ?? "").Contains("Đáp ứng %:") || (t.Text ?? "").Contains("Số bộ tối đa theo mã:")), "số bộ tối đa: không cộng cột % và số bộ tối đa");
    // bỏ gói tính năng: các kiểm tra bên dưới là bản Khách hàng chưa mua gói (chỉ nhận dữ liệu từ gói cấu hình)
    Db.Exec(x.C, "DELETE FROM app_setting WHERE key='feature_license'"); Features.Load(x.C, new[] { fpub }); x.RefreshFeatures();
    Go("Việc cần làm"); Expect(x.Flow.Setup().Any(st => st.Title.StartsWith("Gửi Mã máy cho nhà cung cấp, cài gói cấu hình")), "bản Khách hàng: hướng dẫn bắt đầu = cài gói cấu hình");
    var kid = x.Q.Customers().First().Id;
    try { x.Cat.AddMaterial("KH_CHAN", "Thử", "m", kid); Expect(false, "bản Khách hàng: tầng dữ liệu chặn thêm NPL"); }
    catch (BusinessException ex) { Expect(ex.Message.Contains("Bản Khách hàng"), "bản Khách hàng: tầng dữ liệu chặn thêm NPL (" + ex.Message[..40] + "…)"); }
    var pid = x.Q.Products().First(pp => x.Q.Boms(pp.Id).Any(b => x.Q.BomVersions(b.Id).Count > 0)).Id;
    var (priv, pub) = ConfigService.NewKeyPair();
    var cd = x.Config.Build(pid, 99, "Thử bản khách hàng", null);
    var cd2 = cd with { Materials = cd.Materials.Select((m, i) => i == 0 ? m with { Name = m.Name + " (gói mới)" } : m).ToList() };
    try { x.Config.Preview(ConfigService.Sign(cd2, priv), new[] { pub }); Expect(false, "bản Khách hàng: từ chối gói không gắn máy"); }
    catch (BusinessException ex) { Expect(ex.Message.Contains("không gắn với máy"), "bản Khách hàng: từ chối gói không gắn máy"); }
    var pvk = x.Config.Preview(ConfigService.Seal(ConfigService.Sign(cd2 with { Machine = MachineIdentity.Current.Fp }, priv),
        MachineIdentity.ParseCode(MachineIdentity.Current.Code).pub, MachineIdentity.Current.Fp), new[] { pub });
    x.Config.Apply(pvk);
    Expect(x.Q.Materials().Any(m => m.Name.EndsWith("(gói mới)")), "bản Khách hàng: cài gói cấu hình cấp cho máy này vẫn cập nhật được dữ liệu khai báo");
    // Dữ liệu chép sang máy khác → chỉ xem
    var realMachine = MachineIdentity.Current;
    MachineIdentity.Current = MachineIdentity.FromSeed("WIN|MAY-KHAC");
    MachineLock.Check(x.C); w.RefreshMachineLock();
    Go("Gói cấu hình mã hàng"); RShot(Num() + "_chi_xem_may_khac");
    Expect(MachineLock.ViewOnly && w.GetVisualDescendantsTexts().Any(t => t.StartsWith("CHỈ XEM")), "dữ liệu chép sang máy khác: hiện thanh CHỈ XEM");
    try { x.Stock.CreateDraft("IN", "CHAN-01", new[] { (x.Q.Materials().First().Code, 1m) }); Expect(false, "chỉ xem: chặn lập phiếu"); }
    catch (BusinessException ex) { Expect(ex.Message.Contains("CHỈ XEM"), "chỉ xem: chặn lập phiếu ở tầng dữ liệu"); }
    Go("Tồn hiện tại"); Expect(w.GetVisualDescendantsTexts().Any(t => t.StartsWith("CHỈ XEM")), "chỉ xem: vẫn mở được màn tồn kho");
    MachineIdentity.Current = realMachine; MachineLock.Reset(); w.RefreshMachineLock();
    Edition.IsAdmin = true; Edition.Apply();
    Go("Gói cấu hình mã hàng"); Expect(HasBtn("Xuất gói…"), "bản Quản trị: có xuất gói cấu hình");
}

Go("Sao lưu / Phục hồi");
Expect(!w.GetVisualDescendantsTexts().Any(t => t.Contains(dataDir) || t.Contains("data.db")), "ẩn đường dẫn: màn Sao lưu không hiện tệp / thư mục dữ liệu");
// ---- Chi tiết đơn hàng (màn riêng) và sửa hạn giao ----
{
    Go("Đơn hàng");
    var og = All<DataGrid>().First(); og.SelectedIndex = 0; Pump();
    var shown = x.Q.Orders(status: "OPEN").First();
    Expect(All<TextBlock>().Any(t => t.Text == QuanLyNPL.App.Screens.OrderDetailScreen.ScreenTitle) && All<TextBlock>().Any(t => t.Text == "Hạn giao"), "chi tiết đơn: chọn đơn trong danh sách → màn Chi tiết đơn hàng có Hạn giao");
    RShot(Num() + "_chi_tiet_don_hang");
    var o12 = x.Q.Orders().First(o => o.No == "DH-0412");
    Go("Điều chỉnh đơn"); Pick(All<ComboBox>().First(), "DH-0412");
    All<CalendarDatePicker>().ElementAt(1).SelectedDate = new DateTime(2027, 1, 1); Pump();
    Expect(All<Button>().Count(b => (b.Content as string ?? "").StartsWith("Lưu")) == 1, "điều chỉnh đơn: một nút Lưu điều chỉnh cho cả hạn giao và số lượng (mục 78 UX-28)");
    Type("Lý do điều chỉnh (bắt buộc)", "Khách đổi lịch"); Click("Lưu điều chỉnh");
    Expect(x.Q.Orders().First(o => o.No == "DH-0412").DueDate == new DateTime(2027, 1, 1), "điều chỉnh đơn: sửa hạn giao (có lý do, ghi nhật ký)");
    RShot(Num() + "_dieu_chinh_thong_tin_don");
    QuanLyNPL.App.Screens.OrderScreen.OpenDetail(o12.Id); Pump();
    Expect(All<Border>().Any(b => b.Child is TextBlock tb && (tb.Text ?? "").StartsWith("01/01/2027")), "chi tiết đơn: hiện hạn giao mới 01/01/2027");
}

// ---- Đồng bộ mẫu xuất file: bảng danh sách cũng theo mẫu đầy đủ (tên khung, bộ phận theo phân hệ, STT, chữ ký) ----
{
    string[] Cells(string path) { using var wb = new ClosedXML.Excel.XLWorkbook(path); return wb.Worksheets.First().CellsUsed().Select(c => c.GetString()).ToArray(); }
    Go("Đơn hàng");
    var lp = Path.Combine(outDir, "xuat_danh_sach_don.xlsx");
    Ui.NextPath = lp; Click("Xuất Excel");
    var cells = File.Exists(lp) ? Cells(lp) : Array.Empty<string>();
    Expect(cells.Contains("Bộ phận: Kế hoạch") && cells.Contains("STT") && cells.Contains("P. TGĐ") && !cells.Contains("DANH SÁCH") && cells.Any(c => c.StartsWith("Ngày lập: ")),
        "mẫu xuất file: danh sách đơn hàng theo mẫu đầy đủ, tên lấy theo khung (" + string.Join(" | ", cells.Take(6)) + ")");
    Go("Xuất thành phẩm"); Pick(ComboWith("DH-0412"), "DH-0412");
    var lp2 = Path.Combine(outDir, "xuat_danh_sach_phieu_tp.xlsx");
    Ui.NextPath = lp2; Click("Xuất Excel");
    var c2 = File.Exists(lp2) ? Cells(lp2) : Array.Empty<string>();
    Expect(c2.Contains("Bộ phận: Kho thành phẩm") && c2.Contains("PHIẾU XUẤT THÀNH PHẨM CỦA ĐƠN"), "mẫu xuất file: danh sách phiếu xuất TP – bộ phận Kho thành phẩm, tên theo khung");
}

// ---- Nhập đơn hàng loạt từ Excel ----
{
    Go("Đơn hàng");
    Pick(All<ComboBox>().First(cb => cb.Items.Cast<object>().Any(o => o.ToString()!.StartsWith("MH-2204"))), "MH-2204");
    var tpl = Path.Combine(outDir, "mau_don_hang.xlsx");
    Ui.NextPath = tpl; Click("Tải file mẫu (MH-2204)");
    Expect(File.Exists(tpl), "nhập đơn Excel: tải file mẫu theo lưới size của mã hàng");
    using (var wb = new ClosedXML.Excel.XLWorkbook(tpl))
    {
        // file mẫu dạng dọc (mục 75): mỗi size một dòng; size lấy từ danh sách thả xuống của ô Size; cột "AO_DO (chiếc)" = số chiếc riêng
        var ws = wb.Worksheet("MH-2204");
        var sz = wb.Range("SIZE_1").Cells().Select(c => c.GetString()).ToList();
        var aoCol = Enumerable.Range(1, 12).First(cc => ws.Cell(3, cc).GetString() == "AO_DO (chiếc)");
        Expect(ws.Cell(3, 4).GetString() == "Size" && ws.Cell(3, 5).GetString() == "Số bộ" && sz.Count > 2, "nhập đơn Excel: file mẫu dạng dọc (Size | Số bộ | chủng loại), ô Size có danh sách size của lưới");
        ws.Cell(4, 1).Value = "DH-XL1"; ws.Cell(4, 4).Value = sz[0]; ws.Cell(4, 5).Value = 12;
        ws.Cell(5, 1).Value = "DH-XL1"; ws.Cell(5, 4).Value = sz[1]; ws.Cell(5, 5).Value = 8;
        ws.Cell(6, 1).Value = "DH-XL2"; ws.Cell(6, 3).Value = "20/01/2027"; ws.Cell(6, 4).Value = sz[0]; ws.Cell(6, 5).Value = 5; ws.Cell(6, aoCol).Value = 7;
        wb.SaveAs(Path.Combine(outDir, "don_hang_loat.xlsx"));
    }
    Ui.NextPath = Path.Combine(outDir, "don_hang_loat.xlsx"); Click("Chọn file Excel…");
    Expect(All<TextBlock>().Any(t => (t.Text ?? "").StartsWith("Đọc được 2 đơn, tổng 25 bộ")), "nhập đơn Excel: xem trước 2 đơn, 25 bộ");
    { var h0 = w.Height; w.Height = 2000; Pump(); RShot(Num() + "_nhap_don_hang_loat_excel"); w.Height = h0; Pump(); }
    Click("Tạo 2 đơn");
    var xl2 = x.Q.Orders().FirstOrDefault(o => o.No == "DH-XL2");
    Expect(x.Q.Orders().Any(o => o.No == "DH-XL1" && o.TotalSets == 20) && xl2 is not null && xl2.DueDate == new DateTime(2027, 1, 20)
        && x.Orders.LoadLines(xl2.Id).Single().PiecesOf("AO_DO", 1) == 7, "nhập đơn Excel: tạo 2 đơn (số bộ, ngày giao, số chiếc riêng áo đỏ)");
}

// ---- Đơn đặt số lượng khác nhau theo chủng loại (bản full) ----
{
    Go("Đơn hàng");
    Pick(All<ComboBox>().First(cb => cb.Items.Cast<object>().Any(o => o.ToString()!.StartsWith("MH-2204"))), "MH-2204");
    var sb = All<TextBox>().Where(t => t.Watermark == "0").ToList();
    sb[0].Text = "20"; sb[1].Text = "10"; Pump();
    var vqToggle = All<CheckBox>().First(c => (c.Content as string) == VariantQty.Toggle); vqToggle.IsChecked = true; Pump();
    var aoBox = All<TextBox>().First(t => t.Classes.Contains("vq-AO_DO") && (string?)t.Tag == "110/56");
    Expect(aoBox.Watermark == "20", "đơn theo chủng loại: ô số chiếc hiện mặc định = số bộ × SL/bộ (" + aoBox.Watermark + ")");
    aoBox.Text = "26"; Pump();
    RShot(Num() + "_don_so_luong_theo_chung_loai");
    Click("Lưu đơn");
    var on = x.Q.Orders().First();
    var ol = x.Orders.LoadLines(on.Id);
    Expect(ol.First(l => l.DefaultSize == "110/56").PiecesOf("AO_DO", 1) == 26 && ol.First(l => l.DefaultSize == "110/56").Sets == 20, $"đơn theo chủng loại: lưu {on.No} size 110/56 = 20 bộ, áo đỏ 26 chiếc");
    Expect(x.Orders.CalculateDemand(on.Id).Breakdown.Any(b => b.Variant == "AO_DO" && b.VariantSize == "110/56" && b.Qty == 26), "đơn theo chủng loại: phân rã dùng số chiếc đặt riêng");
    RShot(Num() + "_don_theo_chung_loai_chi_tiet");
    Go("Điều chỉnh đơn"); Pick(All<ComboBox>().First(), on.No);
    Expect(All<CheckBox>().First(c => (c.Content as string) == VariantQty.Toggle).IsChecked == true &&
        All<TextBox>().First(t => t.Classes.Contains("vq-AO_DO") && (string?)t.Tag == "110/56").Text == "26", "điều chỉnh đơn: nạp số chiếc đặt riêng của đơn");
    RShot(Num() + "_dieu_chinh_don_theo_chung_loai");
}

Crawl("Quản trị");
ClickCrawl("Quản trị");

KeyboardAndBom("990");
// ---- Lưới an toàn: lỗi bất ngờ không làm tắt phần mềm, màn lỗi tự phục hồi được ----
{
    var before = logErrors.Count;
    var crashBtn = Ui.Btn("Nút lỗi thử", () => throw new NullReferenceException("lỗi thử nút"));
    Exception? escaped = null;
    try { crashBtn.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Pump(); } catch (Exception ex) { escaped = ex; }
    Expect(escaped is null && (Dialog.LastMessage ?? "").Contains("lỗi thử nút") && logErrors.Count == before + 1,
        "lưới an toàn: nút gặp lỗi bất ngờ → báo hộp thoại, ghi nhật ký, phần mềm không tắt");
    escaped = null;
    try { Dispatcher.UIThread.Post(() => throw new InvalidCastException("lỗi thử luồng giao diện")); Pump(); } catch (Exception ex) { escaped = ex; }
    Expect(escaped is null && logErrors.Count == before + 2 && logErrors[^1].Contains("lỗi thử luồng giao diện"),
        "lưới an toàn: lỗi chưa bắt trong luồng giao diện (chọn danh sách, gõ ô…) → ghi nhật ký, phần mềm không tắt");
    Go("Tồn hiện tại");
    w.Navigate(w.CurrentModule, w.CurrentItem, new BrokenScreen()); Pump();
    var reopen = All<Button>().FirstOrDefault(b => b.Classes.Contains("reopen"));
    Expect(reopen is not null && w.GetVisualDescendantsTexts().Any(t => t.StartsWith("Không hiển thị được màn hình")) && logErrors.Count == before + 3,
        "lưới an toàn: màn dựng lỗi → báo lỗi, ghi nhật ký, có nút Mở lại màn hình");
    reopen?.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Pump();
    Expect(w.CurrentScreen is not BrokenScreen && w.CurrentScreen?.Title == "Tồn hiện tại" && !w.GetVisualDescendantsTexts().Any(t => t.StartsWith("Không hiển thị được màn hình")),
        "lưới an toàn: bấm Mở lại màn hình → màn mới hiển thị bình thường");
    logErrors.RemoveRange(before, logErrors.Count - before);   // ba lỗi cố ý ở trên không tính
}

// ---- Bản Lite – Kho thành phẩm: dữ liệu riêng, tự khai báo, không kho NPL ----
{
    Edition.IsAdmin = false; Edition.IsLite = true; Edition.Apply();
    var liteDir = Path.Combine(Path.GetTempPath(), "qlnpl_lite_" + Guid.NewGuid().ToString("N"));
    var vault = DataVault.Prepare(liteDir, MachineIdentity.Current);   // bản Lite mã hóa dữ liệu theo máy như bản chạy thật
    x = new Ctx(liteDir, vault); App.X = x;
    x.Company.ExportRoot = Path.Combine(outDir, "tai_lieu_lite");   // xuất Excel / PDF: lưu vào thư mục kết quả, không vào thư mục đang chạy
    Expect(x.Fg.Standalone && !MasterData.Locked, "bản Lite: kho thành phẩm độc lập, tự khai báo danh mục");
    Expect(Ctx.EncryptData && !Db.IsPlain(x.DbPath) && !Db.CanOpen(x.DbPath, null), "bản Lite: tệp dữ liệu đã mã hóa, không mở được nếu không có khóa");
    x.Pin.SetPin("1234");
    var old = w;
    w = new MainWindow { Width = size[0], Height = size[1] }; App.Main = w; w.Show(); Pump();
    old.Close();
    Shot(w, "L00_lite_khoa_pin");
    if (!w.TryUnlock("1234")) throw new Exception("Lite: không mở khóa được");
    Pump(); Pump();
    Expect(x.Vault!.CodeConfirmed && (Dialog.LastMessage ?? "").Contains(x.Vault.RecoveryCode), "mã hóa: lần đầu mở hiện mã khôi phục, xác nhận đã ghi lại");
    Expect(DataVault.Prepare(liteDir, MachineIdentity.Current).RecoveryCode == x.Vault.RecoveryCode, "mã hóa: mở lại cùng máy dùng đúng mã");
    try { DataVault.Prepare(liteDir, MachineIdentity.FromSeed("WIN|MAY-KHAC")); Expect(false, "mã hóa: máy khác không mở được dữ liệu"); }
    catch (RecoveryCodeNeededException) { Expect(true, "mã hóa: chép thư mục sang máy khác cần mã khôi phục"); }
    Go("Bảo mật & khóa PIN"); Shot(w, "L08_lite_ma_khoi_phuc");
    Expect(!All<Button>().Any(b => (b.Content as string ?? "").StartsWith("Xem mã khôi phục")) && All<Button>().Any(b => b.Content as string == "Đổi mã khôi phục…"),
        "mã hóa: không có nút xem lại mã khôi phục (biết PIN cũng không lấy được mã), chỉ có đổi mã");
    var oldCode = x.Vault.RecoveryCode; var oldKey = x.Vault.Key;
    Recovery.AutoCode = DataVault.NewCode(); Click("Đổi mã khôi phục…");
    Expect(x.Vault.RecoveryCode == oldCode, "mã hóa: đổi mã khôi phục bị chặn khi nhập sai mã hiện tại");
    Recovery.AutoCode = oldCode; Click("Đổi mã khôi phục…");
    Expect(x.Vault.RecoveryCode != oldCode && x.Vault.CodeConfirmed && Db.KeyOf(x.C) == x.Vault.Key && x.Q.Audit(new AuditFilter()).Any(r => r.Action == "Đổi mã khôi phục"),
        "mã hóa: đổi mã khôi phục (cần mã hiện tại + PIN), dữ liệu mã hóa lại, mã mới hiện để ghi lại");
    x.C.Close(); SqliteConnection.ClearAllPools();
    Expect(!Db.CanOpen(x.DbPath, oldKey) && Db.CanOpen(x.DbPath, x.Vault.Key), "mã hóa: sau khi đổi mã, mã cũ không mở được dữ liệu");
    x.C.Open(); Db.Exec(x.C, $"PRAGMA key = \"x'{Convert.ToHexString(x.Vault.Key)}'\";");
    Go("Sao lưu / Phục hồi"); Shot(w, "L09_lite_sao_luu");
    Expect(!w.GetVisualDescendantsTexts().Any(t => t.Contains(liteDir) || t.Contains("data.db")), "ẩn đường dẫn: màn Sao lưu không hiện đường dẫn dữ liệu");
    foreach (var (win, file) in new (Window, string)[] { (Recovery.CodeWindow(x.Vault, true), "L10_ma_khoi_phuc_lan_dau"),
        (new VaultWindow(liteDir, "Dữ liệu này được tạo trên máy khác (hoặc Windows đã cài lại). Nhập mã khôi phục của dữ liệu để mở.", _ => { }), "L11_nhap_ma_khoi_phuc") })
    { win.Show(); Pump(); using (var fr = win.CaptureRenderedFrame()) fr?.Save(Path.Combine(outDir, file + ".png")); win.Close(); Pump(); }
    x.Backup.Backup(Path.Combine(x.BackupDir, "kiem_thu.db"));
    Expect(!Db.IsPlain(Path.Combine(x.BackupDir, "kiem_thu.db")) && Db.CanOpen(Path.Combine(x.BackupDir, "kiem_thu.db"), x.Vault.Key), "mã hóa: bản sao lưu cũng mã hóa");
    Expect(MainWindow.Modules.Select(m => m.Title).SequenceEqual(new[] { "Tổng quan", "Đơn hàng", "Kho thành phẩm", "Thiết lập", "Hệ thống" }), "bản Lite: menu 5 nhóm (Tổng quan, Đơn hàng, Kho thành phẩm, Thiết lập, Hệ thống)");
    var liteTitles = MainWindow.Modules.SelectMany(m => m.Items.Select(i => i.Title)).ToList();
    Expect(!liteTitles.Any(t => t is "Nguyên phụ liệu" or "BOM & định mức" or "Cấp phát cho tổ" or "Phiếu nhập" or "Gói cấu hình mã hàng"), "bản Lite: không có NPL, BOM, cấp phát, phiếu nhập NPL, gói cấu hình");
    bool HasBtnL(string t) => All<Button>().Any(b => b.Content as string == t);
    Go("Tiến độ đóng gói"); Shot(w, "L01_lite_tien_do_trong");
    Expect(HasBtnL("Lập đơn hàng"), "bản Lite: dữ liệu trống – hướng dẫn bắt đầu");
    // Danh mục: khai báo ngay trên giao diện
    Go("Khách hàng"); Type("Mã", "KHL"); Type("Tên khách hàng", "Khách thành phẩm"); Click("Lưu khách hàng");
    Expect(x.Q.Customers().Any(c => c.Code == "KHL"), "bản Lite: khai báo khách hàng trên giao diện");
    var lg = x.Cat.AddGrid("GL", "S M L", new[] { "S", "M", "L" }.Select(z => (z, (string?)null, (string?)null)));
    Go("Mã hàng");
    Expect(HasBtnL("Lưu mã hàng") && !HasBtnL("Cài gói cấu hình mã hàng (.qlnpl)…"), "bản Lite: mã hàng tự khai báo, không có cài gói");
    Pick(All<ComboBox>().First(), "KHL"); Type("Mã hàng", "MHL"); Type("Tên", "Bộ thể thao");
    Pick(All<ComboBox>().First(cb => cb.Items.Cast<object>().Any(o => o.ToString()!.StartsWith("GL"))), "GL"); Click("Lưu mã hàng");
    var lp = x.Q.Products().FirstOrDefault(pp => pp.Code == "MHL");
    Expect(lp is not null, "bản Lite: lưu mã hàng trên giao diện");
    Go("Chủng loại"); Type("Mã", "AO"); Type("Tên", "Áo"); Click("Lưu chủng loại");
    Type("Mã", "QUAN"); Type("Tên", "Quần"); Click("Lưu chủng loại");
    Expect(x.Q.Variants(lp!.Id).Count == 2, "bản Lite: khai báo 2 chủng loại");
    Go("Nơi xuất / Nơi nhận"); Type("Mã", "CHUYEN1"); Type("Tên", "Chuyền may 1"); Click("Lưu");
    Expect(x.Q.Places().Any(pl => pl.Code == "CHUYEN1"), "bản Lite: khai báo nơi giao");
    // Đơn: 10 bộ size M, áo đặt 12 chiếc
    Go("Đơn hàng");
    var lsb = All<TextBox>().Where(t => t.Watermark == "0").ToList();
    lsb[1].Text = "10"; Pump();
    All<CheckBox>().First(c => (c.Content as string) == VariantQty.Toggle).IsChecked = true; Pump();
    All<TextBox>().First(t => t.Classes.Contains("vq-AO") && (string?)t.Tag == "M").Text = "12"; Pump();
    Expect(!All<TextBlock>().Any(t => (t.Text ?? "").Contains("BOM")), "bản Lite: lập đơn không nhắc BOM");
    Shot(w, "L02_lite_lap_don");
    Click("Lưu đơn");
    var lo = x.Q.Orders().Single();
    Expect(x.Fg.OrderedPieces(lo.Id)[("AO", "M")] == 12 && x.Fg.OrderedPieces(lo.Id)[("QUAN", "M")] == 10, "bản Lite: lập đơn 10 bộ, áo 12 chiếc, quần 10 chiếc");
    Shot(w, "L03_lite_don_chi_tiet");
    // Nhập thành phẩm: giới hạn theo đơn, vượt cần lý do + PIN
    Go("Nhập thành phẩm");
    TextBox Cell2(string v) => All<TextBox>().First(t => (ToolTip.GetTip(t) as string ?? "").StartsWith(v + " size M"));
    Cell2("AO").Text = "12"; Cell2("QUAN").Text = "8"; Pump();
    Shot(w, "L04_lite_nhap_thanh_pham");
    Click("Nhập kho");
    Expect(x.Fg.Docs(lo.Id, "IN").Count == 1 && x.Fg.SizeStock(lo.Id).Single(z => z.Size == "M").Synced == 8, "bản Lite: nhập 12 áo, 8 quần → đồng bộ 8 bộ");
    Cell2("QUAN").Text = "3"; Pump();
    Expect(All<TextBlock>().Any(t => (t.Text ?? "").StartsWith("vượt đơn!")), "bản Lite: ô nhập vượt đơn báo đỏ");
    Click("Nhập kho");   // hộp lý do + PIN (kiểm thử tự đồng ý)
    var overDoc = x.Fg.Docs(lo.Id, "IN").FirstOrDefault(d => d.Reason is not null);
    Expect(overDoc?.Reason == "Nhập vượt đơn: Kiểm thử tự động" && (Dialog.LastMessage ?? "").Contains("QUAN size M: nhập 3, đơn 10, đã nhập 8, còn 2"), "bản Lite: nhập vượt đơn hỏi lý do + PIN, ghi lý do trên phiếu");
    Go("Đóng thùng / kiện"); Shot(w, "L05_lite_dong_thung");
    x.Fg.DeclareRows(lo.Id, new[] { new FgPackRow(FinishedGoodsService.Thung, "1-2", "M", 5) });
    x.Fg.ConfirmRows(lo.Id, new[] { new FgPackRow(FinishedGoodsService.Thung, "1-2", "M", 5) });
    Go("Xuất thành phẩm"); Shot(w, "L06_lite_xuat");
    Go("Tiến độ đóng gói"); Shot(w, "L07_lite_tien_do");
    Expect(!All<TextBlock>().Any(t => (t.Text ?? "").Contains("Đã cấp NPL")) && x.Fg.Progress().Single().Packed == 10, "bản Lite: tiến độ không có thanh Đã cấp NPL; đã đóng 10 bộ");
    for (var m = 0; m < MainWindow.Modules.Length; m++)
        for (var i = 0; i < MainWindow.Modules[m].Items.Length; i++)
        {
            w.Navigate(m, i); Pump();
            var name = $"L{m + 1}{i:00}_{Slug(MainWindow.Modules[m].Items[i].Title)}";
            Shot(w, name);
            var texts = w.GetVisualDescendantsTexts();
            if (texts.Any(t => t.StartsWith("Không hiển thị được màn hình"))) errors.Add("Lite " + name + ": " + texts.First(t => t.StartsWith("Không hiển thị")));
            foreach (var o2 in LayoutAudit(w)) layout.Add($"Lite {name}: {o2}");
            if (TopbarAudit(w, MainWindow.Modules[m].Items[i].Title) is string tb2) errors.Add($"Lite {name}: {tb2}");
            // bản Lite không có kho NPL: chữ trên màn không được nhắc NPL (người dùng Lite không biết NPL ở đâu)
            foreach (var t in texts.Where(t => System.Text.RegularExpressions.Regex.IsMatch(t, @"\bNPL\b")).Distinct().Take(3)) errors.Add($"Lite {name}: nhắc NPL – \"{t}\"");
            foreach (var o2 in HeaderAudit(w)) errors.Add($"Lite {name}: {o2}");
        }
    Crawl("Lite");
    ClickCrawl("Lite");
    var liteLog = Path.Combine(liteDir, "logs");
    if (Directory.Exists(liteLog)) foreach (var f in Directory.GetFiles(liteLog)) errors.Add(File.ReadAllText(f));
    Edition.IsLite = false; Edition.IsAdmin = true; Edition.Apply();
}

Console.WriteLine(logErrors.Count == 0 ? "NHẬT KÝ LỖI: trống" : $"NHẬT KÝ LỖI: {logErrors.Count} lỗi bất ngờ");
errors.AddRange(logErrors.Distinct().Select(e => "NHẬT KÝ LỖI: " + e));
File.WriteAllLines(Path.Combine(outDir, "can_hang.txt"), align);
Console.WriteLine(align.Count == 0 ? "CĂN HÀNG: thẳng hàng" : $"CĂN HÀNG: {align.Count} chỗ lệch (xem can_hang.txt)");
Console.WriteLine(layout.Count == 0 ? "BỐ CỤC: không có điều khiển tràn khung" : $"BỐ CỤC: {layout.Count} điều khiển tràn khung (xem bo_cuc.txt)");
if (Environment.GetEnvironmentVariable("QLNPL_SMOKE_STRICT_LAYOUT") == "1") errors.AddRange(layout.Select(l => "TRÀN: " + l));
Console.WriteLine(errors.Count == 0 ? "KHÔNG CÓ LỖI" : "LỖI:\n" + string.Join("\n", errors));
return errors.Count == 0 ? 0 : 1;

// Điều khiển nằm ngoài vùng nhìn của màn hình (bị cắt bên phải) – không tính phần trong bảng/khung có cuộn ngang riêng.
/// <summary>
/// Căn hàng (Visual Order – Data Precision): trong mỗi hàng ô nhập (Ui.Row), các ô nhập / ô chọn / ô ngày / nút cùng dòng
/// phải cao bằng nhau và thẳng đáy (sai lệch ≤ 1,5 px).
/// </summary>
static List<string> AlignAudit(Window w)
{
    var res = new List<string>();
    var screen = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(w).OfType<Screen>().FirstOrDefault();
    if (screen is null) return res;
    foreach (var row in Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(screen).OfType<WrapPanel>().Where(p => p.Classes.Contains("ui-row") && p.IsEffectivelyVisible))
    {
        var items = new List<Control>();
        foreach (var ch in row.Children.Where(c => c.IsVisible))
        {
            var c = ch is StackPanel sp && sp.Children.Count == 2 ? sp.Children[1] : ch;   // ô có nhãn phía trên: lấy điều khiển
            if (c is TextBox { AcceptsReturn: false } or ComboBox or CalendarDatePicker or Button) items.Add(c);
        }
        if (items.Count < 2) continue;
        var pos = items.Select(c => (c, p: c.TranslatePoint(new Point(0, 0), row))).Where(x => x.p is not null).Select(x => (x.c, top: x.p!.Value.Y, h: x.c.Bounds.Height)).ToList();
        foreach (var line in pos.GroupBy(x => Math.Round((x.top + x.h) / 24)))   // cùng dòng (theo đáy)
        {
            var l = line.ToList(); if (l.Count < 2) continue;
            var hs = l.Select(x => x.h).ToList(); var bs = l.Select(x => x.top + x.h).ToList();
            if (hs.Max() - hs.Min() > 1.5) res.Add("lệch chiều cao: " + string.Join(", ", l.Select(x => $"{x.c.GetType().Name} \"{Describe(x.c)}\" {Math.Round(x.h, 1)}")));
            else if (bs.Max() - bs.Min() > 1.5) res.Add("lệch đáy: " + string.Join(", ", l.Select(x => $"{x.c.GetType().Name} \"{Describe(x.c)}\" {Math.Round(x.top + x.h, 1)}")));
        }
    }
    return res.Distinct().Take(10).ToList();
}

// Thanh trên: đường dẫn (phân hệ / màn hình) không được nằm dưới ô tra cứu (cửa sổ hẹp phải rút gọn chữ, không chồng chữ).
static string? TopbarAudit(Window w, string title)
{
    var all = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(w).ToList();
    var search = all.OfType<TextBox>().FirstOrDefault(t => (t.Watermark ?? "").StartsWith("Tra cứu đơn") && t.IsEffectivelyVisible);
    var crumb = all.OfType<TextBlock>().Where(t => t.Text == title && t.IsEffectivelyVisible && t.TranslatePoint(new Point(0, 0), w) is { } p && p.Y < 45)
        .Select(t => (t, p: t.TranslatePoint(new Point(0, 0), w)!.Value)).OrderByDescending(x => x.p.X).FirstOrDefault();
    if (crumb.t is null) return "thanh trên: không thấy đường dẫn màn hình \"" + title + "\"";
    if (search is null) return null;
    var sx = search.TranslatePoint(new Point(0, 0), w)!.Value.X;
    var right = crumb.p.X + crumb.t.Bounds.Width;
    return right > sx + 0.5 ? $"thanh trên: đường dẫn \"{title}\" chồng lên ô tra cứu {Math.Round(right - sx)}px" : null;
}

// Tiêu đề cột chữ của bảng phải căn trái sát mép ô (cột rộng thì tiêu đề căn giữa trôi ra khỏi vùng nhìn – "Nội dung", "Ghi chú" mất tiêu đề).
static List<string> HeaderAudit(Window w)
{
    var res = new List<string>();
    foreach (var h in Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(w).OfType<Avalonia.Controls.DataGridColumnHeader>())
        foreach (var t in Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(h).OfType<TextBlock>())
            if (t.Parent is DockPanel && t.TextAlignment != Avalonia.Media.TextAlignment.Right && t.IsEffectivelyVisible && t.Bounds.X > 2)
                res.Add($"tiêu đề cột \"{t.Text}\" không căn trái (lệch {Math.Round(t.Bounds.X)}px)");
    return res.Distinct().Take(10).ToList();
}

static List<string> LayoutAudit(Window w)
{
    var res = new List<string>();
    var screen = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(w).OfType<Screen>().FirstOrDefault();
    if (screen?.Scroller is not { } sv) return res;
    var width = sv.Viewport.Width;
    foreach (var c in Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(sv).OfType<Control>())
    {
        if (c is not (TextBox or ComboBox or Button or CheckBox or RadioButton or TextBlock or DataGrid)) continue;
        if (!c.IsEffectivelyVisible || c.Bounds.Width <= 0) continue;
        var anc = Avalonia.VisualTree.VisualExtensions.GetVisualAncestors(c).TakeWhile(a => a != sv).ToList();
        if (anc.Any(a => a is DataGrid || a is ScrollViewer || a is ComboBox || a is TextBox || a is Button)) continue;   // có cuộn riêng / phần tử con
        var p = c.TranslatePoint(new Point(0, 0), sv);
        if (p is null) continue;
        if (p.Value.X + c.Bounds.Width > width + 2)
            res.Add($"{c.GetType().Name} \"{Describe(c)}\" tràn {Math.Round(p.Value.X + c.Bounds.Width - width)}px");
    }
    return res.Distinct().Take(15).ToList();
}
static string Describe(Control c) => c switch
{
    TextBlock t => (t.Text ?? "").Length > 40 ? t.Text![..40] + "…" : t.Text ?? "",
    TextBox t => t.Watermark ?? t.Text ?? "",
    Button b => b.Content?.ToString() ?? "",
    ComboBox cb => cb.SelectedItem?.ToString() ?? "(combo)",
    ContentControl cc => cc.Content?.ToString() ?? "",
    _ => ""
};

// Đi dạo mọi màn (kể cả mục ẩn, mọi thẻ con): bấm nút chuyển kiểu xem, mở / đóng khung thu gọn, chọn từng mục danh sách chọn,
// chọn nút chọn một, dựng lại màn – sau mỗi bước: không có màn lỗi, không có lỗi mới trong nhật ký, phần mềm không văng ngoại lệ.
void Crawl(string edition)
{
    var bad = new List<string>(); var steps = 0;
    var logAt = logErrors.Count;
    void Check(string where)
    {
        steps++;
        var t = w.GetVisualDescendantsTexts().FirstOrDefault(t => t.StartsWith("Không hiển thị được màn hình"));
        if (t is not null) bad.Add($"{where}: {t}");
        if (logErrors.Count > logAt) { bad.Add($"{where}: {logErrors[^1]}"); logAt = logErrors.Count; }
    }
    void Act(string where, Action a) { try { a(); Pump(); } catch (Exception ex) { bad.Add($"{where}: văng {ex.GetType().Name} {ex.Message}"); } Check(where); }
    void Screen(string name)
    {
        var scr = w.CurrentScreen;
        bool Same() => ReferenceEquals(w.CurrentScreen, scr);
        // nút chuyển kiểu xem (không tính thẻ con)
        for (var k = 0; k < 8 && Same(); k++)
        {
            var b = All<Button>().Where(b => b.Classes.Contains("view-toggle") && !b.Classes.Contains("tab") && b.IsEffectivelyEnabled).ElementAtOrDefault(k);
            if (b is null) break;
            Act($"{name} › kiểu xem \"{b.Content}\"", () => b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)));
        }
        // khung thu gọn: mở rồi đóng
        for (var k = 0; k < 10 && Same(); k++)
        {
            var e = All<Expander>().Where(e => e.IsEffectivelyEnabled).ElementAtOrDefault(k);
            if (e is null) break;
            var head = e.Header as string ?? (e.Header as TextBlock)?.Text ?? k.ToString();
            Act($"{name} › mở \"{head}\"", () => e.IsExpanded = !e.IsExpanded);
            Act($"{name} › đóng \"{head}\"", () => e.IsExpanded = !e.IsExpanded);
        }
        // danh sách chọn: mục cuối, mục đầu, mục giữa
        for (var k = 0; k < 14 && Same(); k++)
        {
            var cb = All<ComboBox>().Where(c => c.IsEffectivelyEnabled && c.IsEffectivelyVisible).ElementAtOrDefault(k);
            if (cb is null) break;
            var n = cb.ItemCount;
            foreach (var j in new[] { n - 1, 0, n / 2 }.Where(j => j >= 0 && j < n).Distinct())
            {
                if (!Same()) break;
                var c2 = All<ComboBox>().Where(c => c.IsEffectivelyEnabled && c.IsEffectivelyVisible).ElementAtOrDefault(k);
                if (c2 is null || j >= c2.ItemCount) break;
                Act($"{name} › danh sách {k + 1} chọn \"{c2.Items[j]}\"", () => c2.SelectedIndex = j);
            }
        }
        // nút chọn một
        for (var k = 0; k < 10 && Same(); k++)
        {
            var r = All<RadioButton>().Where(r => r.IsEffectivelyEnabled && r.IsEffectivelyVisible).ElementAtOrDefault(k);
            if (r is null) break;
            Act($"{name} › chọn \"{r.Content}\"", () => r.IsChecked = true);
        }
        if (Same()) Act($"{name} › dựng lại", () => w.CurrentScreen!.Reload());
    }
    for (var m = 0; m < MainWindow.Modules.Length; m++)
        for (var i = 0; i < MainWindow.Modules[m].Items.Length; i++)
        {
            var title = MainWindow.Modules[m].Items[i].Title;
            Act(title, () => w.Navigate(m, i));
            if (w.CurrentScreen is QuanLyNPL.App.Screens.TabsScreen ts)
                foreach (var tab in ts.Tabs.ToList())
                {
                    var tb = All<Button>().FirstOrDefault(b => b.Classes.Contains("tab") && b.Content as string == tab);
                    if (tb is null) { bad.Add($"{title} › {tab}: mất thanh thẻ"); Act(title, () => w.Navigate(m, i)); continue; }
                    Act($"{title} › {tab}", () => tb.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)));
                    Screen($"{title} › {tab}");
                }
            else Screen(title);
        }
    Expect(bad.Count == 0, $"đi dạo bản {edition}: {steps} thao tác trên mọi màn / thẻ" + (bad.Count > 0 ? $" – {bad.Count} lỗi:\n  " + string.Join("\n  ", bad.Distinct().Take(40)) : ""));
}

// Bấm mọi nút của mọi màn (dữ liệu thử, chạy sau cùng vì có thể đổi dữ liệu): bấm không được văng lỗi / không ghi nhật ký lỗi,
// thông báo cho người dùng phải là tiếng Việt dễ hiểu (không lộ thông báo kỹ thuật). Nút không phản hồi gì ghi ra bam_nut.txt để xem tay.
void ClickCrawl(string edition)
{
    var bad = new List<string>(); var silent = new List<string>(); var clicks = 0; var logAt = logErrors.Count; var locks = 0;
    string[] skip = { "Khóa", "Phục hồi", "Dọn", "PIN", "Xóa", "Ngừng", "Đóng đơn", "Mở tệp", "Mở thư mục", "Thoát", "Mở lại màn hình", "Cài", "Chọn", "Nhập từ Excel", "Nhập Excel", "Đổi thư mục", "Sao lưu ra" };
    var tech = new System.Text.RegularExpressions.Regex(@"Lỗi không mong muốn|Exception|Object reference|Sequence contains|SQLite|constraint|Value cannot|Input string|Index was|null\b|NaN|∞", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    static string Lbl(Button b) => (b.Content as string ?? (b.Content as TextBlock)?.Text ?? "").Trim();
    List<Button> Btns() => w.CurrentScreen is null ? new() : Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(w.CurrentScreen).OfType<Button>()
        .Where(b => b is not Avalonia.Controls.Primitives.ToggleButton && b.IsEffectivelyVisible && b.IsEffectivelyEnabled && !b.Classes.Contains("tab") && !b.Classes.Contains("view-toggle") && !b.Classes.Contains("reopen"))
        .Where(b => Lbl(b) is { Length: > 0 } t && !skip.Any(s => t.Contains(s))).ToList();
    for (var m = 0; m < MainWindow.Modules.Length; m++)
        for (var i = 0; i < MainWindow.Modules[m].Items.Length; i++)
        {
            var title = MainWindow.Modules[m].Items[i].Title;
            void Open() { if (w.ModalOpen) w.CloseModal(); if (w.IsLocked) { locks++; w.TryUnlock("1234"); } w.Navigate(m, i); Pump(); }
            try { Open(); } catch (Exception ex) { bad.Add($"{title}: mở màn văng {ex.GetType().Name} {ex.Message}"); continue; }
            // phím tắt trên mọi màn: F5 tải lại, Ctrl+E xuất Excel, Ctrl+P in – không văng lỗi, không ghi nhật ký lỗi
            foreach (var (key, mods, kn) in new[] { (Avalonia.Input.Key.F5, Avalonia.Input.KeyModifiers.None, "F5"), (Avalonia.Input.Key.E, Avalonia.Input.KeyModifiers.Control, "Ctrl+E"), (Avalonia.Input.Key.P, Avalonia.Input.KeyModifiers.Control, "Ctrl+P") })
            {
                try { w.Shortcut(key, mods); Pump(); } catch (Exception ex) { bad.Add($"{edition} › {title} › phím {kn}: văng {ex.GetType().Name} {ex.Message}"); }
                if (logErrors.Count > logAt) { bad.Add($"{edition} › {title} › phím {kn}: nhật ký lỗi {logErrors[^1]}"); logAt = logErrors.Count; }
                if (w.GetVisualDescendantsTexts().FirstOrDefault(t => t.StartsWith("Không hiển thị được màn hình")) is string e2) bad.Add($"{edition} › {title} › phím {kn}: {e2}");
                Open();
            }
            var plan = Btns().Select(Lbl).GroupBy(t => t).SelectMany(g => g.Take(2).Select((t, n) => (t, n))).Take(40).ToList();
            var scr = w.CurrentScreen;
            foreach (var (label, nth) in plan)
            {
                if (!ReferenceEquals(w.CurrentScreen, scr) || w.ModalOpen) { Open(); scr = w.CurrentScreen; }
                var b = Btns().Where(x => Lbl(x) == label).ElementAtOrDefault(nth);
                if (b is null) continue;
                var where = $"{edition} › {title} › nút \"{label}\"" + (nth > 0 ? $" (thứ {nth + 1})" : "");
                const string mark = "· kiểm thử bấm nút ·";
                w.Status(mark, "muted"); _ = Dialog.Info("kiểm thử", new string(mark.ToCharArray())); Pump();   // mốc: thông báo / hộp thoại mới thì khác mốc
                var st0 = w.StatusText; var file0 = w.LastFile; var tx0 = string.Join("|", w.GetVisualDescendantsTexts());
                var msg0 = Dialog.LastMessage; clicks++;
                try { b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Pump(); Pump(); }
                catch (Exception ex) { bad.Add($"{where}: văng {ex.GetType().Name} {ex.Message}"); }
                var texts = w.GetVisualDescendantsTexts();
                if (texts.FirstOrDefault(t => t.StartsWith("Không hiển thị được màn hình")) is string err) bad.Add($"{where}: {err}");
                if (logErrors.Count > logAt) { bad.Add($"{where}: nhật ký lỗi {logErrors[^1]}"); logAt = logErrors.Count; }
                var newMsg = !ReferenceEquals(Dialog.LastMessage, msg0);
                var msg = (newMsg ? Dialog.LastMessage : "") + " " + (w.StatusText == st0 ? "" : w.StatusText);
                if (tech.IsMatch(msg)) bad.Add($"{where}: thông báo khó hiểu \"{msg.Trim()}\"");
                var changed = newMsg || w.StatusText != st0 || w.LastFile != file0 || w.ModalOpen || !ReferenceEquals(w.CurrentScreen, scr) || string.Join("|", texts) != tx0;
                if (!changed) silent.Add(where);
            }
        }
    if (w.ModalOpen) w.CloseModal();
    File.AppendAllLines(Path.Combine(outDir, "bam_nut.txt"), silent.Select(s => "không phản hồi: " + s));
    Console.WriteLine($"BẤM NÚT bản {edition}: {clicks} lần bấm, {silent.Count} nút không thấy phản hồi (xem bam_nut.txt), tự khóa giữa chừng {locks} lần");
    // độ phủ: máy tự khóa (khung làm việc bị tắt) hoặc màn không dựng được thì bước này bấm được rất ít mà vẫn "đạt" → coi là lỗi
    Expect(clicks >= 80, $"bấm mọi nút bản {edition}: đủ độ phủ ({clicks} lần bấm, cần ≥ 80)");
    // nút "…" mở hộp chọn tệp (kiểm thử: hủy chọn), lọc / về hôm nay khi không đổi điều kiện: không phản hồi là đúng; nút khác bấm phải thấy kết quả hoặc lời báo
    var mute = silent.Where(s => !s.EndsWith("…\"") && !s.EndsWith("\"Lọc\"") && !s.EndsWith("\"Hôm nay\"")).ToList();
    Expect(mute.Count == 0, $"bấm mọi nút bản {edition}: nút nào cũng có phản hồi (kết quả hoặc lời báo)" + (mute.Count > 0 ? ":\n  " + string.Join("\n  ", mute) : ""));
    Expect(bad.Count == 0, $"bấm mọi nút bản {edition}: {clicks} lần bấm" + (bad.Count > 0 ? $" – {bad.Count} lỗi:\n  " + string.Join("\n  ", bad.Distinct().Take(40)) : ""));
}

// Khóa PIN thật (audit 12/2026): hộp thoại đang mở khi khóa bị đóng (= hủy, không bấm được "Xóa" trên màn khóa);
// phím Tab từ ô PIN không chuyển tới nút / ô nhập phía sau màn khóa; mở khóa xong làm việc lại bình thường.
static List<string> LockAudit(MainWindow w)
{
    var bad = new List<string>();
    var auto = Dialog.AutoAnswer;
    Dialog.AutoAnswer = null;
    var pending = Dialog.Confirm("Xóa", "Xóa hẳn phiếu thử?", "Xóa", danger: true);
    Pump();
    if (w.OwnedWindows.Count != 1) bad.Add($"khóa PIN: cần 1 hộp thoại đang mở trước khi khóa, thực tế {w.OwnedWindows.Count}");
    w.Shortcut(Avalonia.Input.Key.L, Avalonia.Input.KeyModifiers.Control); Pump();
    if (!w.IsLocked) bad.Add("khóa PIN: Ctrl+L không khóa");
    if (w.OwnedWindows.Count > 0 || !pending.IsCompleted || pending.Result) bad.Add("khóa PIN: hộp thoại xác nhận vẫn mở / bấm được trên màn khóa");
    var all = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(w).ToList();
    var pin = all.OfType<TextBox>().FirstOrDefault(t => t.Watermark == "Mã PIN");
    var layer = pin is null ? null : Avalonia.VisualTree.VisualExtensions.GetVisualAncestors(pin).OfType<Panel>().FirstOrDefault(p => p.Background is Avalonia.Media.LinearGradientBrush);
    if (pin is null || layer is null) bad.Add("khóa PIN: không thấy ô nhập PIN trên màn khóa");
    else
    {
        bool Behind(Visual v) => !Avalonia.VisualTree.VisualExtensions.IsVisualAncestorOf(layer, v);
        var reach = all.OfType<Avalonia.Input.InputElement>().Where(e => e.Focusable && e.IsEffectivelyEnabled && e.IsEffectivelyVisible && Behind(e)).ToList();
        if (reach.Count > 0) bad.Add($"khóa PIN: {reach.Count} điều khiển phía sau màn khóa vẫn dùng được (vd. {reach[0].GetType().Name} {(reach[0] as Button)?.Content})");
        Avalonia.Input.IInputElement? cur = pin;
        for (var k = 0; k < 80 && cur is not null; k++)
        {
            cur = Avalonia.Input.KeyboardNavigationHandler.GetNext(cur, Avalonia.Input.NavigationDirection.Next);
            if (cur is Visual v && Behind(v)) { bad.Add($"khóa PIN: phím Tab chuyển ra phía sau màn khóa ({v.GetType().Name} {(v as Button)?.Content})"); break; }
        }
    }
    if (!w.TryUnlock("1234")) bad.Add("khóa PIN: không mở khóa lại được");
    Pump();
    if (w.IsLocked || !Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(w).OfType<Button>().Any(b => b.IsEffectivelyEnabled && b.IsEffectivelyVisible))
        bad.Add("khóa PIN: mở khóa xong nút chưa dùng lại được");
    Dialog.AutoAnswer = auto;
    return bad;
}

static void Pump() { for (var k = 0; k < 5; k++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); } }
static string Slug(string s) => new string(s.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray());
void Shot(Window win, string name)
{
    using var frame = win.CaptureRenderedFrame();
    frame?.Save(Path.Combine(outDir, name + ".png"));
}

static void Seed(Ctx x)
{
    var k1 = x.Cat.AddCustomer("KH01", "Công ty Hoàng Long");
    var k2 = x.Cat.AddCustomer("KH02", "May xuất khẩu Đại Phát");
    foreach (var (c, n, u) in new[] { ("VAI_DO", "Vải đỏ", "m"), ("VAI_XANH", "Vải xanh", "m"), ("VAI_DEN", "Vải đen", "m"), ("CHI", "Chỉ may", "cuộn"), ("NUT", "Nút", "cái"), ("KHOA", "Khóa kéo", "cái"), ("NHAN", "Nhãn chính", "cái"), ("TUI", "Túi đựng bộ", "cái") })
        x.Cat.AddMaterial(c, n, u, k1);
    x.Cat.AddMaterial("KH2_VAI_DO", "Vải đỏ (mã KH02)", "m", k2);
    var g = x.Cat.AddGrid("G_VOC", "Vóc/Chiều cao", new[] { ("110/56", "110", "56"), ("110/60", "110", "60"), ("120/60", "120", "60"), ("130/64", "130", "64") }.Select(t => (t.Item1, (string?)t.Item2, (string?)t.Item3)));
    var gs = x.Cat.AddGrid("G_SML", "S M L XL", new[] { "S", "M", "L", "XL" }.Select(s => (s, (string?)null, (string?)null)));
    var p = x.Cat.AddProduct(k1, "MH-2204", "Bộ đồng phục", g);
    x.Cat.AddProduct(k2, "MH-1180", "Áo khoác", gs);
    var ao = x.Cat.AddVariant(p, "AO_DO", "Áo đỏ", "Áo", 1);
    var ax = x.Cat.AddVariant(p, "AO_XANH", "Áo xanh", "Áo", 1);
    var qd = x.Cat.AddVariant(p, "QUAN_DEN", "Quần đen", "Quần", 1);
    var d = new DateTime(2026, 1, 5);
    x.Bom.AddVersion(x.Bom.CreateBom(ao, BomType.ToCat), d, new[] { new BomLineInput("VAI_DO", "*", 1.2m, 3), new BomLineInput("VAI_DO", "120/60", 1.3m, 3), new BomLineInput("VAI_DO", "130/64", 1.4m, 3) });
    x.Bom.AddVersion(x.Bom.CreateBom(ax, BomType.ToCat), d, new[] { new BomLineInput("VAI_XANH", "*", 1.2m, 3), new BomLineInput("VAI_XANH", "120/60", 1.3m, 3), new BomLineInput("VAI_XANH", "130/64", 1.4m, 3) });
    x.Bom.AddVersion(x.Bom.CreateBom(qd, BomType.ToCat), d, new[] { new BomLineInput("VAI_DEN", "*", 1m, 3), new BomLineInput("VAI_DEN", "110/56", 0.95m, 3), new BomLineInput("VAI_DEN", "130/64", 1.15m, 3) });
    x.Bom.AddVersion(x.Bom.CreateBom(ao, BomType.SanXuat), d, new[] { new BomLineInput("CHI", "*", 0.02m), new BomLineInput("NUT", "*", 5m) });
    x.Bom.AddVersion(x.Bom.CreateBom(ax, BomType.SanXuat), d, new[] { new BomLineInput("CHI", "*", 0.02m), new BomLineInput("NUT", "*", 5m) });
    x.Bom.AddVersion(x.Bom.CreateBom(qd, BomType.SanXuat), d, new[] { new BomLineInput("CHI", "*", 0.02m), new BomLineInput("KHOA", "*", 1m) });
    x.Bom.AddVersion(x.Bom.CreateSetBom(p, BomType.DongGoi), d, new[] { new BomLineInput("NHAN", "*", 3m), new BomLineInput("TUI", "*", 1m) });
    var kho = x.Places.Add("KHO", "Kho NPL – Xưởng 1", PlaceKind.CaHai, "Lô B2, KCN Phố Nối A");
    var ncc = x.Places.Add("NCC-PA", "Công ty Dệt Phúc An", PlaceKind.Xuat);
    var toCat = x.Places.Add("TO-CAT", "Tổ cắt 1", PlaceKind.CaHai);
    var toCat2 = x.Places.Add("TO-CAT-2", "Tổ cắt 2", PlaceKind.CaHai);
    var chuyen = x.Places.Add("CHUYEN-1", "Chuyền may 1", PlaceKind.CaHai);
    x.Places.Add("CHUYEN-2", "Chuyền may 2", PlaceKind.CaHai);
    var ht = x.Places.Add("HT", "Tổ hoàn thiện", PlaceKind.CaHai);
    x.Places.DefaultInTo = kho; x.Places.DefaultOutFrom = kho;
    x.Company.Name = "CÔNG TY TNHH MAY MẶC HOÀNG LONG"; x.Company.Address = "Lô B2, KCN Phố Nối A, Hưng Yên";
    var o = x.Orders.CreateOrder(p, "DH-0412", new DateTime(2026, 4, 2), new[] { new OrderLine("110/56", 40), new OrderLine("110/60", 30), new OrderLine("120/60", 30), new OrderLine("130/64", 20) });
    var nk1 = x.Stock.CreateDraft("IN", "NK-0001", new[] { ("VAI_DO", 180m), ("VAI_XANH", 150m), ("VAI_DEN", 160m), ("CHI", 4m), ("NUT", 800m), ("KHOA", 500m), ("NHAN", 300m), ("TUI", 150m) }, note: "Nhập theo hóa đơn 0012345");
    x.Places.SetDocPlaces(nk1, ncc, kho);
    x.Stock.Confirm(nk1);
    x.Stock.CreateDraft("IN", "NK-0002", new[] { ("CHI", 12m), ("NUT", 600m) });
    // Cấp theo số lượng: chuyền may 1 may áo đỏ + áo xanh (BOM sản xuất); tổ cắt 1 cắt size 110/56, 110/60 cả 3 chủng loại (BOM tổ cắt)
    var sizes = x.Orders.LoadLines(o);
    var px = x.Issue.CreateIssueDraft(o, chuyen, new[] { IssueScopes.SanXuat }, new[] { "AO_DO", "AO_XANH" }, sizes, "PX-0001");   // gộp 2 chủng loại áo (thao tác ở giao diện)
    x.Places.SetDocPlaces(px, kho, chuyen);
    var pxc = x.Issue.CreateIssueDraft(o, toCat, new[] { IssueScopes.ToCat }, new[] { "AO_DO", "AO_XANH", "QUAN_DEN" },
        sizes.Where(l => l.DefaultSize.StartsWith("110")).ToList(), "PX-0002");   // tổ cắt 1 cắt cả bộ size 110/*; cấp tròn cây vải → dư
    x.Places.SetDocPlaces(pxc, kho, toCat);
    foreach (var l in x.Q.DocLines(pxc)) x.Issue.SetActual(pxc, l.Material, Math.Ceiling(l.Suggested ?? 0) + (l.Material == "VAI_DO" ? 2 : 0));
    x.Stock.Confirm(pxc);
    var bu = x.Issue.CreateSupplement(pxc, "XB-0001", new[] { ("VAI_XANH", 3m) }, SupplementKind.BuHaoHut, "Hỏng hóc: cắt hỏng 1 lá");   // cắt hỏng
    x.Stock.Confirm(bu);
    x.Transfer.Confirm(x.Transfer.Create("CH-0001", k1, k2, new[] { new TransferLine("VAI_DO", "KH2_VAI_DO", 20m) }, "Mượn vải"));
    x.Count.Create("KK-0001", new[] { ("KHOA", 498m), ("NHAN", 300m) }, "Kiểm kê tháng");
}

/// <summary>Màn cố ý dựng lỗi (kiểm thử lưới an toàn).</summary>
sealed class BrokenScreen : QuanLyNPL.App.Screen
{
    public override string Title => "Màn lỗi thử";
    protected override Control Build() => throw new InvalidOperationException("lỗi thử dựng màn");
}

static class Ext
{
    public static List<string> GetVisualDescendantsTexts(this Visual v) =>
        Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(v).OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
}
