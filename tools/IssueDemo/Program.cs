// Thử cấp phát: Tổ sản xuất 1, chủng loại Áo, 3 size, 13 mã NPL (BOM Sản xuất theo bảng áo 307) – chụp màn hình và in phiếu PDF.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using QuanLyNPL.App;
using QuanLyNPL.App.Screens;
using QuanLyNPL.Core;
using QuanLyNPL.Data;

var outDir = args.Length > 0 ? args[0] : "issue_demo";
Directory.CreateDirectory(outDir);
var dataDir = Path.Combine(Path.GetTempPath(), "qlnpl_issue_" + Guid.NewGuid().ToString("N"));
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
void Click(string text) { var b = All<Button>().First(b => (b.Content as string) == text); b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Pump(); }
void Check(string content, bool on) { All<CheckBox>().First(c => (c.Content as TextBlock)?.Text == content).IsChecked = on; Pump(); }
ComboBox Combo(string item) => All<ComboBox>().First(cb => cb.Items.Cast<object>().Any(o => o.ToString()!.StartsWith(item)) && !cb.Items.Cast<object>().Any(o => o.ToString() == "(chưa chọn)"));
void Pick(ComboBox cb, string s) { cb.SelectedItem = cb.Items.Cast<object>().First(o => o.ToString()!.StartsWith(s)); Pump(); }

// ---------- Dữ liệu khai báo ----------
x.Company.Name = "CÔNG TY MAY THỬ NGHIỆM"; x.Company.Address = "KCN Thử nghiệm";
var kho = x.Places.Add("KHO", "Kho NPL", PlaceKind.Xuat); x.Places.DefaultOutFrom = kho; x.Places.DefaultInTo = kho;
x.Places.Add("SX1", "Tổ sản xuất 1", PlaceKind.Nhan);
var kh = x.Cat.AddCustomer("KH307", "Khách hàng áo 307");
(string c, string n, string u)[] mats =
{
    ("K2C5-70", "Khóa 2 chiều #5 – 70cm", "cái"), ("K2C5-73", "Khóa 2 chiều #5 – 73cm", "cái"), ("KC5", "Khóa cuộn #5", "m"), ("KC3", "Khóa cuộn #3", "m"),
    ("CK3", "Cũ khóa #3", "cái"), ("CKCC", "Cũ khóa có chốt", "cái"), ("CKKC", "Cũ khóa không chốt", "cái"), ("CHUN25", "Chun tròn 2.5mm", "m"),
    ("DD10", "Dây dệt 10mm", "m"), ("KEVIEN", "Ke viền", "m"), ("MATMEO", "Mắt mèo 2 lỗ", "cái"), ("NL38", "Nhám lông 38mm", "m"), ("MACSIZE", "Mác size", "m"),
};
foreach (var m in mats) x.Cat.AddMaterial(m.c, m.n, m.u, kh);
var g = x.Cat.AddGrid("G307", "Vóc 48-52 × cao 176-182", new[] { ("48/176", (string?)"48", (string?)"176"), ("48/182", "48", "182"), ("50/176", "50", "176"), ("50/182", "50", "182"), ("52/176", "52", "176"), ("52/182", "52", "182") });
var prod = x.Cat.AddProduct(kh, "AO307", "Áo 307", g);
var ao = x.Cat.AddVariant(prod, "AO", "Áo", "Áo", 1);
BomLineInput L(string m, string s, string part, decimal qty, decimal? dim = null, string? unit = null) => new(m, s, 0, 0, part, qty, dim, unit);
BomLineInput U(string m, string s, string part, decimal usage) => new(m, s, usage, 0, part);
var bom = x.Bom.CreateBom(ao, BomType.SanXuat);
x.Bom.AddVersion(bom, new DateTime(2026, 1, 1), new[]
{
    L("K2C5-70", "C:176", "Nẹp", 1, 70, "cm"), L("K2C5-73", "C:182", "Nẹp", 1, 73, "cm"),
    L("KC5", "*", "Túi sườn", 2, 30, "cm"), L("KC5", "*", "Túi tay", 2, 21, "cm"), L("KC5", "C:176", "Nách thông gió", 2, 43, "cm"), L("KC5", "C:182", "Nách thông gió", 2, 45, "cm"),
    L("KC3", "V:48", "Túi lót", 1, 14, "cm"), L("KC3", "V:50", "Túi lót", 1, 15, "cm"), L("KC3", "V:52", "Túi lót", 1, 15, "cm"),
    L("CK3", "*", "Túi lót", 1), L("CKCC", "*", "Túi tay/2, túi sườn/2", 4), L("CKKC", "*", "Nách thông gió", 4),
    L("CHUN25", "V:48", "Cửa mũ", 2, 36, "cm"), L("CHUN25", "V:50", "Cửa mũ", 2, 36.5m, "cm"), L("CHUN25", "V:52", "Cửa mũ", 2, 37, "cm"),
    L("CHUN25", "V:48", "Đỉnh mũ", 1, 59, "cm"), L("CHUN25", "V:50", "Đỉnh mũ", 1, 60, "cm"), L("CHUN25", "V:52", "Đỉnh mũ", 1, 61, "cm"),
    L("CHUN25", "V:48", "Gấu áo", 1, 147, "cm"), L("CHUN25", "V:50", "Gấu áo", 1, 151, "cm"), L("CHUN25", "V:52", "Gấu áo", 1, 155, "cm"),
    L("DD10", "C:176", "Trong túi tay", 2, 27, "cm"), L("DD10", "C:182", "Trong túi tay", 2, 28, "cm"), L("DD10", "*", "Dây treo áo", 1, 9, "cm"),
    L("DD10", "*", "Dây chặn chun mũ", 3, 7, "cm"), L("DD10", "*", "Tay kéo khóa", 6, 11, "cm"),
    U("KEVIEN", "48/176", "Ke các đường may mặt lót", 12.97m), U("KEVIEN", "50/182", "Ke các đường may mặt lót", 13.31m), U("KEVIEN", "52/182", "Ke các đường may mặt lót", 13.34m),
    U("KEVIEN", "48/182", "Ke các đường may mặt lót", 13.25m), U("KEVIEN", "50/176", "Ke các đường may mặt lót", 13.03m), U("KEVIEN", "52/176", "Ke các đường may mặt lót", 13.06m),
    L("MATMEO", "*", "Gấu áo", 2), L("MATMEO", "*", "Mũ", 3),
    L("NL38", "*", "Vai con", 2, 3, "cm"), L("NL38", "*", "Đỉnh tay", 4, 9, "cm"),
    L("MACSIZE", "*", "Sườn sau lót", 1, 4, "cm"),
});
var order = x.Orders.CreateOrder(prod, "DH-307-01", DateTime.Today, new[] { new OrderLine("48/176", 50), new OrderLine("50/182", 80), new OrderLine("52/182", 70) });
var need = x.Orders.CalculateDemand(order).TotalByMaterial;
var inDoc = x.Stock.CreateDraft("IN", "NK-0001", need.Select(kv => (kv.Key, Math.Ceiling(kv.Value * 1.1m))).ToList(), customerId: kh);
x.Stock.Confirm(inDoc);

// ---------- Cấp phát trên giao diện ----------
Go("Cấp phát cho tổ");
Pick(Combo("SX1"), "SX1");
Check("BOM Tổ cắt", false); Check("BOM Sản xuất", true);
Shot("lap_phieu_cap_to_san_xuat_1");
Click("Lập phiếu nháp");
var doc = x.Q.Docs("OUT", order).Single();
Shot("phieu_nhap_thuc_cap");
Click("Xác nhận xuất");
var exp = All<Expander>().FirstOrDefault(e => (e.Header as string)?.StartsWith("Chi tiết cắt") == true);
if (exp is not null) { exp.IsExpanded = true; Pump(); exp.BringIntoView(); Pump(); }
Shot("phieu_da_xac_nhan_chi_tiet_cat");
using (var fs = File.Create(Path.Combine(outDir, "phieu_cap_to_san_xuat_1.pdf"))) VoucherPdf.Generate(x.C, doc.Id, fs);

// ---------- Báo cáo dạng văn bản ----------
var lines = x.Q.DocLines(doc.Id);
var rep = new List<string> { $"Phiếu {doc.DocNo} – {x.Q.Docs("OUT", order).Single().IssuePlace} – {lines.Count} mã NPL", "Mã NPL | ĐVT | Đề xuất | Thực cấp" };
rep.AddRange(lines.Select(l => $"{l.Material} | {l.Unit} | {l.Suggested} | {l.Qty}"));
rep.Add("Nhu cầu theo đơn: " + string.Join(", ", need.Select(kv => $"{kv.Key} {kv.Value}")));
rep.Add("\nChi tiết cắt:");
rep.AddRange(x.Issue.CutList(doc.Id).Select(r => $"{r.Material} | {r.Part} | {r.Spec} | SP {r.Products} | đoạn {r.Pieces} | {r.Usage} {r.Unit} | {r.Sizes}"));
rep.Add("Thứ tự BOM: " + string.Join(", ", x.Issue.MaterialOrder(doc.Id)));
File.WriteAllLines(Path.Combine(outDir, "ket_qua.txt"), rep);
Console.WriteLine(string.Join("\n", rep));
return 0;

static void Pump() { for (var k = 0; k < 5; k++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); } }
