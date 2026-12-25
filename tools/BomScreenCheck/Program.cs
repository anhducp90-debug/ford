// Kiểm tra màn BOM & định mức: dữ liệu trống, và mã hàng lớn (nhập từ bộ file Excel) – đo thời gian dựng, chụp màn hình, ghi lỗi.
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using QuanLyNPL.App;
using QuanLyNPL.App.Screens;
using QuanLyNPL.Data;

var outDir = args[0]; var inDir = args.Length > 1 ? args[1] : null;
Directory.CreateDirectory(outDir);
var dataDir = Path.Combine(Path.GetTempPath(), "qlnpl_bom_" + Guid.NewGuid().ToString("N"));
Environment.SetEnvironmentVariable("QLNPL_DATA_DIR", dataDir);
Edition.IsAdmin = true; Edition.Apply();   // kịch bản khai báo dữ liệu: chạy như bản Quản trị
AppBuilder.Configure<App>().UseSkia().WithInterFont().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
var x = new Ctx(dataDir); App.X = x;
var w = new MainWindow { Width = 1366, Height = 900 }; App.Main = w;
w.Show(); Pump();
Environment.SetEnvironmentVariable("QLNPL_UITEST", "1");   // bật hook kiểm thử (bản chạy thật không có)
Dialog.AutoAnswer = true;
x.Pin.SetPin("2468"); w.TryUnlock("2468"); Pump();
var shot = 0;
void Shot(string name) { using var f = w.CaptureRenderedFrame(); f?.Save(Path.Combine(outDir, $"{++shot:00}_{name}.png")); }
IEnumerable<T> All<T>() => Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(w).OfType<T>();
void Go(string title) { for (var m = 0; m < MainWindow.Modules.Length; m++) for (var i = 0; i < MainWindow.Modules[m].Items.Length; i++) if (MainWindow.Modules[m].Items[i].Title == title) { w.Navigate(m, i); Pump(); return; } throw new Exception(title); }
long Timed(string what, Action a) { var sw = Stopwatch.StartNew(); a(); Pump(); sw.Stop(); Console.WriteLine($"{what}: {sw.ElapsedMilliseconds} ms · {All<Control>().Count()} điều khiển · thông báo: {w.StatusText}"); return sw.ElapsedMilliseconds; }
void Errors() { foreach (var t in All<TextBlock>().Select(t => t.Text ?? "").Where(t => t.Contains("Không hiển thị được"))) Console.WriteLine("LỖI MÀN HÌNH: " + t); }

Timed("BOM – dữ liệu trống", () => Go("BOM & định mức")); Errors(); Shot("bom_trong");
var k = x.Cat.AddCustomer("KH307", "Khách 307");
Timed("BOM – có khách hàng, chưa có mã hàng", () => Go("BOM & định mức")); Errors(); Shot("bom_chua_ma_hang");
if (inDir is not null)
{
    var grid = File.ReadAllText(Path.Combine(inDir, "grid.txt"));
    var items = SizeRules.ParseList(grid);
    var g = x.Cat.AddGrid("G307", "Lưới 307", items.Select(i => (i.Code, i.Voc, i.Cao)));
    using (var fs = File.OpenRead(Path.Combine(inDir, "1_Danh_muc_NPL_307.xlsx"))) x.Cat.ImportMaterials(k, MaterialExcel.Read(fs));
    foreach (var f in new[] { "2_BOM_Ao_307.xlsx", "3_BOM_Quan_307.xlsx" }) { using var fs = File.OpenRead(Path.Combine(inDir, f)); ProductExcel.Import(x.C, k, "307", "Áo quần 307", g, fs, new DateTime(2026, 1, 1)); }
    Timed("BOM – mã hàng 307 (106 size), mở màn", () => Go("BOM & định mức")); Errors(); Shot("bom_307");
    Timed("BOM – chọn Sản xuất", () => { All<RadioButton>().First(r => (r.Content as string) == "Sản xuất").IsChecked = true; }); Errors(); Shot("bom_307_san_xuat");
    Console.WriteLine("Nút đang chọn: " + string.Join(", ", All<RadioButton>().Where(r => r.IsChecked == true).Select(r => r.Content)));
    Timed("BOM – chọn chủng loại Quần", () => { var cb = All<ComboBox>().First(c => c.Items.Cast<object>().Any(o => o.ToString()!.StartsWith("QUAN"))); cb.SelectedItem = cb.Items.Cast<object>().First(o => o.ToString()!.StartsWith("QUAN")); }); Errors();
    Timed("BOM – chọn lại Áo", () => { var cb = All<ComboBox>().First(c => c.Items.Cast<object>().Any(o => o.ToString()!.StartsWith("AO"))); cb.SelectedItem = cb.Items.Cast<object>().First(o => o.ToString()!.StartsWith("AO")); }); Errors();
    var bom = x.Q.Boms(x.Q.Products().Single().Id).First(b => b.VariantCode == "AO");
    var v1 = x.Q.BomVersions(bom.Id).First().Id;
    void RB(string t) => All<RadioButton>().First(r => (r.Content as string) == t).IsChecked = true;
    Timed("Chuyển → Tổ cắt", () => RB("Tổ cắt")); Errors();
    Timed("Chuyển → Đóng gói", () => RB("Đóng gói")); Errors();
    Timed("Chuyển → Sản xuất", () => RB("Sản xuất")); Errors();
    Timed("Phạm vi → Theo bộ", () => RB("Theo bộ")); Errors();
    Timed("Phạm vi → Theo chủng loại", () => RB("Theo chủng loại")); Errors();
    Timed("Trang sau", () => All<Button>().First(b => (b.Content as string) == "▶").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent))); Errors();
    Shot("bom_307_trang2");
    Timed("Mở 'Xem định mức đã tra'", () => All<Expander>().First(e => (e.Header as string)?.StartsWith("Xem định mức") == true).IsExpanded = true); Errors(); Shot("bom_307_tra_size");
    Timed("BOM – lưu phiên bản mới (không sửa gì)", () => { All<Button>().First(b => (b.Content as string) == "Lưu phiên bản mới").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); }); Errors();
    var v2 = x.Q.BomVersions(bom.Id).First().Id;
    var r1 = x.Bom.Resolve(v1).Select(r => $"{r.Material}|{r.Part}|{r.Size}|{r.Usage}|{r.Waste}").OrderBy(t => t).ToList();
    var r2 = x.Bom.Resolve(v2).Select(r => $"{r.Material}|{r.Part}|{r.Size}|{r.Usage}|{r.Waste}").OrderBy(t => t).ToList();
    var l1 = x.Q.BomLines(v1).Select(l => $"{l.Material}|{l.Part}|{l.Qty}|{l.Dim}|{l.DimUnit}").Distinct().OrderBy(t => t).ToList();
    var l2 = x.Q.BomLines(v2).Select(l => $"{l.Material}|{l.Part}|{l.Qty}|{l.Dim}|{l.DimUnit}").Distinct().OrderBy(t => t).ToList();
    Console.WriteLine($"Lưu lại phiên bản: v2 khác v1? {v2 != v1}; định mức đã tra giống hệt: {r1.SequenceEqual(r2)} ({r1.Count} ô); SL×kích thước giữ nguyên: {l1.SequenceEqual(l2)}");
    foreach (var d in l1.Except(l2).Take(8)) Console.WriteLine("  SL×KT v1 có, v2 không: " + d);
    foreach (var d in l2.Except(l1).Take(8)) Console.WriteLine("  SL×KT v2 có, v1 không: " + d);
    if (!r1.SequenceEqual(r2)) foreach (var d in r1.Except(r2).Take(10)) Console.WriteLine("  v1 có, v2 không: " + d);
    // Các màn khác với lưới 106 size
    var sizes = items.Select(i => new QuanLyNPL.Core.OrderLine(i.Code, 10)).ToList();
    var oid = x.Orders.CreateOrder(x.Q.Products().Single().Id, "DH-307", DateTime.Today, sizes);
    Timed("Đơn hàng", () => w.Open(OrderDetailScreen.ScreenTitle, new OrderDetailScreen(oid))); Errors(); Shot("don_hang");
    Timed("Kiểm tra đáp ứng", () => w.Open("Kiểm tra đáp ứng", new CheckScreen(oid))); Errors();
    x.Places.Add("TO1", "Tổ sản xuất 1", PlaceKind.CaHai);
    Timed("Cấp phát cho tổ", () => w.Open("Cấp phát cho tổ", new IssueScreen(oid))); Errors();
    // Thiếu BOM theo size: tích cả 3 loại BOM (Tổ cắt / Đóng gói không có → bỏ qua), size thiếu BOM không tự điền, gõ số → cảnh báo ngay
    var pc = All<ComboBox>().FirstOrDefault(c => c.Items.Cast<object>().Any(o => o.ToString()!.Contains("TO1")));
    if (pc is not null) { pc.SelectedItem = pc.Items.Cast<object>().First(o => o.ToString()!.Contains("TO1")); Pump(); }
    foreach (var t in new[] { "BOM Tổ cắt", "BOM Sản xuất", "BOM Đóng gói" })
    { var cb = All<CheckBox>().First(c => (c.Content as TextBlock)?.Text == t); if (cb.IsChecked != true) Timed("Tích " + t, () => cb.IsChecked = true); }
    string Banners() => string.Join(" ‖ ", All<TextBlock>().Select(t => t.Text ?? "").Where(t => t.Contains("thiếu dữ liệu BOM") || t.Contains("Không lập được") || t.Contains("chưa có BOM Tổ") || t.Contains("chưa có BOM Đóng")).Distinct());
    var missSizes = x.Issue.MissingBySize(oid, IssueScopes.Types, x.Issue.Variants(oid).Select(v => v.Code).ToList());
    Console.WriteLine($"Size thiếu BOM khi cấp cả bộ: {missSizes.Count} – {string.Join(", ", missSizes.Keys.Take(12))}");
    TextBox Cell(string size) => All<TextBox>().First(t => ToolTip.GetTip(t) as string == "Size " + size);
    var filled = All<TextBox>().Count(t => (ToolTip.GetTip(t) as string)?.StartsWith("Size ") == true && !string.IsNullOrWhiteSpace(t.Text));
    Console.WriteLine($"Ô tự điền: {filled}; ô size thiếu BOM có số: {missSizes.Keys.Count(sz => !string.IsNullOrWhiteSpace(Cell(sz).Text))}");
    Console.WriteLine("Cảnh báo khi chưa gõ size thiếu: [" + Banners() + "]");
    Shot("cap_phat_ca_3_loai");
    var ms = missSizes.Keys.First();
    Timed($"Gõ 5 bộ vào size thiếu BOM {ms}", () => Cell(ms).Text = "5"); 
    Console.WriteLine("Cảnh báo sau khi gõ: [" + Banners() + "]"); Shot("cap_phat_go_size_thieu");
    Cell(ms).Text = ""; Pump();
    Console.WriteLine("Cảnh báo sau khi xóa số: [" + Banners() + "]");
    // Lập đơn: gõ size thiếu BOM → cảnh báo ngay
    Timed("Đơn hàng (lập đơn mới)", () => w.Open("Đơn hàng", new OrderScreen())); Errors();
    Console.WriteLine("Lập đơn – cảnh báo khi chưa gõ: [" + Banners() + "]");
    var snap = x.Orders.BuildSnapshot(x.Q.Products().Single().Id, DateTime.Today);
    var om = OrderService.MissingBySize(snap, items.Select(i => i.Code));
    Console.WriteLine($"Lập đơn – size thiếu BOM: {om.Count} – {string.Join(", ", om.Keys.Take(12))}");
    Cell("54/188").Text = "100"; Pump();
    Console.WriteLine("Lập đơn – gõ size đủ BOM 54/188: [" + Banners() + "]");
    Cell(om.Keys.First()).Text = "20"; Pump();
    Console.WriteLine($"Lập đơn – gõ size thiếu {om.Keys.First()}: [" + Banners() + "]"); Shot("lap_don_size_thieu");
    Timed("Định mức một bộ", () => Go("Định mức một bộ")); Errors(); Shot("dinh_muc_mot_bo");
    Timed("Tiến độ cấp phát", () => Go("Tiến độ cấp phát theo size")); Errors();
    Timed("Nhu cầu theo đơn", () => Go("Nhu cầu theo đơn")); Errors();
}
var logs = Path.Combine(dataDir, "logs");
if (Directory.Exists(logs)) foreach (var f in Directory.GetFiles(logs)) Console.WriteLine("LOG:\n" + File.ReadAllText(f));
return 0;

static void Pump() { for (var k = 0; k < 5; k++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); } }
