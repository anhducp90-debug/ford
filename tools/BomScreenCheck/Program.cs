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
AppBuilder.Configure<App>().UseSkia().WithInterFont().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
var x = new Ctx(dataDir); App.X = x;
var w = new MainWindow { Width = 1366, Height = 900 }; App.Main = w;
w.Show(); Pump();
Dialog.AutoAnswer = true;
x.Pin.SetPin("2468"); w.TryUnlock("2468"); Pump();
var shot = 0;
void Shot(string name) { var f = w.CaptureRenderedFrame(); f?.Save(Path.Combine(outDir, $"{++shot:00}_{name}.png")); }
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
    Timed("Đơn hàng", () => w.Open("Đơn hàng", new OrderScreen(oid))); Errors(); Shot("don_hang");
    Timed("Kiểm tra đáp ứng", () => w.Open("Kiểm tra đáp ứng", new CheckScreen(oid))); Errors();
    Timed("Cấp phát cho tổ", () => w.Open("Cấp phát cho tổ", new IssueScreen(oid))); Errors(); Shot("cap_phat");
    Timed("Định mức một bộ", () => Go("Định mức một bộ")); Errors(); Shot("dinh_muc_mot_bo");
    Timed("Tiến độ cấp phát", () => Go("Tiến độ cấp phát theo size")); Errors();
    Timed("Nhu cầu theo đơn", () => Go("Nhu cầu theo đơn")); Errors();
}
var logs = Path.Combine(dataDir, "logs");
if (Directory.Exists(logs)) foreach (var f in Directory.GetFiles(logs)) Console.WriteLine("LOG:\n" + File.ReadAllText(f));
return 0;

static void Pump() { for (var k = 0; k < 5; k++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); } }
