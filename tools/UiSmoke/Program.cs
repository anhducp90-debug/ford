// Chạy thử giao diện không cần màn hình: tạo dữ liệu mẫu, mở mọi màn hình, chụp ảnh, ghi lỗi.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using QuanLyNPL.App;
using QuanLyNPL.Core;
using QuanLyNPL.Data;

Console.Error.WriteLine("start");
var outDir = args.Length > 0 ? args[0] : "shots";
Directory.CreateDirectory(outDir);
var dataDir = Path.Combine(Path.GetTempPath(), "qlnpl_smoke_" + Guid.NewGuid().ToString("N"));
Environment.SetEnvironmentVariable("QLNPL_DATA_DIR", dataDir);

AppBuilder.Configure<App>().UseSkia().WithInterFont()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .SetupWithoutStarting();

Console.WriteLine("setup ok");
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

var errors = new List<string>();
var layout = new List<string>();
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
        Console.WriteLine("ok " + name);
    }
// ---------- Thao tác thật trên giao diện ----------
Dialog.AutoAnswer = true;
void Go(string title) { for (var m = 0; m < MainWindow.Modules.Length; m++) for (var i = 0; i < MainWindow.Modules[m].Items.Length; i++) if (MainWindow.Modules[m].Items[i].Title == title) { w.Navigate(m, i); Pump(); return; } throw new Exception("Không có màn " + title); }
IEnumerable<T> All<T>() => Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(w).OfType<T>();
void Click(string text) { var b = All<Button>().FirstOrDefault(b => (b.Content as string) == text) ?? throw new Exception("Không thấy nút: " + text); b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Pump(); }
TextBox Box(string watermark, int nth = 0) => All<TextBox>().Where(t => t.Watermark == watermark).ElementAt(nth);
void Type(string watermark, string text, int nth = 0) { Box(watermark, nth).Text = text; Pump(); }
void Pick(ComboBox cb, string startsWith) { cb.SelectedItem = cb.Items.Cast<object>().First(o => o.ToString()!.StartsWith(startsWith)); Pump(); }
void Expect(bool cond, string what) { if (!cond) errors.Add("SAI: " + what + " | trạng thái: " + w.StatusText + " | hộp thoại: " + Dialog.LastMessage); else Console.WriteLine("đúng: " + what); }

Go("Khách hàng"); Type("Mã", "KH03"); Type("Tên khách hàng", "Thời trang An Phú"); Click("Lưu khách hàng");
Expect(x.Q.Customers().Any(c => c.Code == "KH03"), "thêm khách hàng");

Go("Nguyên phụ liệu"); Pick(All<ComboBox>().First(), "KH03"); Type("Mã NPL", "AP_VAI"); Type("Tên", "Vải An Phú"); Type("ĐVT", "m"); Click("Lưu NPL mới");
Expect(x.Q.Materials().Any(m => m.Code == "AP_VAI" && m.CustomerCode == "KH03"), "thêm NPL gắn khách hàng");
Type("Mã NPL", "AP_CHI"); Type("Tên", "Chỉ"); Type("ĐVT", "cuộn");
Pick(All<ComboBox>().First(), "KH03"); Click("Lưu NPL mới");

Go("Đơn hàng");
var sizeBoxes = All<TextBox>().Where(t => t.Watermark == "0").ToList();
sizeBoxes[0].Text = "10"; sizeBoxes[2].Text = "5"; Pump();
Click("Lưu đơn");
Expect(x.Q.Orders().Count == 2 && x.Q.Orders().First().TotalSets == 15, "lập đơn từ giao diện (15 bộ)");
Shot(w, "900_don_moi");
// Lưới size dạng ma trận Vóc × Chiều cao
Go("Lưới size"); Type("Mã lưới", "G_MT"); Type("Tên lưới", "Trẻ em ma trận");
Type("vd. 100-150/10 hoặc 100; 110; 120", "110-130/10"); Type("vd. 52-68/4 hoặc 52; 56; 60", "56-64/4"); Click("Tạo ma trận");
var off = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(w).OfType<CheckBox>().First(c => (c.Content as TextBlock)?.Text == "130/56"); off.IsChecked = false; Pump();
Shot(w, "900b_luoi_size_ma_tran");
Click("Lưu lưới mới");
var mt = x.Q.Grids().FirstOrDefault(g => g.Code == "G_MT");
Expect(mt is not null && x.Cat.GridItems(mt.Id).Count == 8 && x.Cat.GridItems(mt.Id).All(i => i.IsMatrix), "tạo lưới ma trận 3 vóc × 3 chiều cao bỏ 130/56 → 8 size");
Go("Đơn hàng"); Shot(w, "900c_don_hang_ma_tran");

Go("BOM & định mức"); Click("Lưu phiên bản mới");
Expect(x.Q.BomVersions(x.Bom.Find(x.Q.Variants(x.Q.Products().First(p => p.Code == "MH-2204").Id)[0].Id, BomType.ToCat)!.Value).Count == 2, "lưu phiên bản BOM mới từ dòng chép sẵn");
// Khai vải "Theo vóc": 3 ô thay vì 4 dòng size
var modeCb = All<ComboBox>().First(cb => cb.Items.Cast<object>().Any(o => o.ToString() == "Theo vóc"));
Pick(modeCb, "Theo vóc");
var vocBoxes = All<TextBox>().Where(t => t.Watermark == "định mức").ToList();
foreach (var (tb, val) in vocBoxes.Zip(new[] { "1,2", "1,3", "1,4" })) tb.Text = val; Pump();
Shot(w, "900a_bom_theo_voc");
Click("Lưu phiên bản mới");
var aoBom = x.Bom.Find(x.Q.Variants(x.Q.Products().First(p => p.Code == "MH-2204").Id)[0].Id, BomType.ToCat)!.Value;
var lastV = x.Q.BomVersions(aoBom).First().Id;
Expect(x.Q.BomLines(lastV).Count == 3 && x.Q.BomLines(lastV).All(l => l.Size.StartsWith("V:")) && x.Bom.Resolve(lastV).Single(r => r.Size == "130/64").Usage == 1.4m,
    "khai BOM theo vóc: 3 dòng V:110/V:120/V:130, size 130/64 tra ra 1,4");
Shot(w, "900a2_bom_ma_tran_da_tra");
// Cùng một NPL, 3 hạng mục: Thân theo vóc + Tay theo chiều cao + Túi dùng chung → cộng dồn
var mat0 = All<ComboBox>().First(cb => cb.Classes.Contains("bom-mat")).SelectedItem!.ToString()!.Split(' ')[0];
Click("+ Thêm NPL"); Click("+ Thêm NPL");
var bm = All<ComboBox>().Where(cb => cb.Classes.Contains("bom-mat")).ToList();
Pick(bm[1], mat0); Pick(bm[2], mat0);
Click("Lưu phiên bản mới");
Expect(w.StatusText.Contains("cùng hạng mục") || (Dialog.LastMessage ?? "").Contains("cùng hạng mục"), "cùng NPL nhiều dòng chưa ghi hạng mục → báo hướng dẫn ghi hạng mục (không lưu sai)");
var parts = All<TextBox>().Where(t => t.Watermark == "vd. Thân, Tay").ToList();
parts[0].Text = "Thân"; parts[1].Text = "Tay"; parts[2].Text = "Túi"; Pump();
var mcs = All<ComboBox>().Where(cb => cb.Items.Cast<object>().Any(o => o.ToString() == "Theo vóc")).ToList();
Pick(mcs[1], "Theo chiều cao");
var caoBoxes = All<TextBox>().Where(t => t.Watermark == "định mức").Skip(3).ToList();
foreach (var tb in caoBoxes) tb.Text = "0,5"; Pump();
All<TextBox>().Where(t => t.Watermark == "định mức chung").Last().Text = "0,05"; Pump();
Shot(w, "900a3_bom_mot_npl_nhieu_hang_muc");
Click("Lưu phiên bản mới");
var pv = x.Q.BomVersions(aoBom).First().Id;
Expect(x.Q.BomLines(pv).Select(l => l.Part).Distinct().Count() == 3 && x.Bom.Resolve(pv).Where(r => r.Size == "130/64").Sum(r => r.Usage ?? 0) == 1.4m + 0.5m + 0.05m,
    "một NPL 3 hạng mục (vóc + chiều cao + chung): size 130/64 = 1,4 + 0,5 + 0,05");
Shot(w, "900a4_bom_hang_muc_da_tra");
// Nhập thẳng bảng định mức kỹ thuật (Tên NPL | Vị trí | ĐVT | Рост | cột vóc): khóa 2 chiều theo chiều dài, 2x29, mác size шт → m
{
    var prod04 = x.Q.Products().First(p => p.Code == "MH-2204");
    var kh01 = prod04.CustomerId;
    x.Cat.AddMaterial("KC5", "Khóa cuộn #5", "m", kh01); x.Cat.AddMaterial("MACSIZE", "Mác size", "m", kh01);
    var techPath = Path.Combine(dataDir, "bang_ky_thuat.xlsx");
    using (var wb = new ClosedXML.Excel.XLWorkbook())
    {
        var ws = wb.AddWorksheet("Áo"); ws.Cell(1, 1).Value = "BẢNG NGUYÊN PHỤ LIỆU – ÁO";
        string[] hd = { "STT", "TÊN NPL", "VỊ TRÍ SD", "Ед.изм.", "Рост", "110", "120*", "130" };
        for (var i = 0; i < hd.Length; i++) ws.Cell(2, i + 1).Value = hd[i];
        ws.Cell(3, 1).Value = "МОЛНИИ"; ws.Range(3, 1, 3, 8).Merge();
        object[][] rows =
        {
            new object[] { "KHÓA 2 CHIỀU #5", "NẸP", "см", "56", 61, 61, "" },
            new object[] { "", "", "", "60", 64, 64, "" },
            new object[] { "", "", "", "64", "", "", 67 },
            new object[] { "KHÓA CUỘN #5", "TÚI SƯỜN", "см", "56-60", "2x28", "2x28", "" },
            new object[] { "", "", "", "64", "", "", "2x29" },
            new object[] { "MÁC SIZE", "SƯỜN SAU LÓT", "шт", "", 1, 1, 1 },
        };
        for (var r = 0; r < rows.Length; r++)
            for (var c = 0; c < rows[r].Length; c++) ws.Cell(4 + r, 2 + c).Value = rows[r][c] is int iv ? iv : (string)rows[r][c];
        wb.SaveAs(techPath);
    }
    var bomScreen = All<QuanLyNPL.App.Screens.BomScreen>().First();
    bomScreen.LoadTech(techPath, prod04, x.Cat.ProductSizeItems(prod04.Id)); Pump();
    Shot(w, "900b1_bang_ky_thuat_ghep_ma");
    Check("theo chiều dài", true);
    Expect(All<TextBox>().Any(t => t.Classes.Contains("tech-pattern") && t.Text == "K2C5-{L}"), "gợi ý mẫu mã theo chiều dài K2C5-{L}");
    var facs = All<TextBox>().Where(t => t.Classes.Contains("tech-factor")).ToList();
    facs[2].Text = "0,04"; facs[2].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Input.InputElement.LostFocusEvent)); Pump();
    var mk = All<Button>().First(b => (b.Content as string)?.StartsWith("Tạo 3 mã theo chiều dài") == true);
    mk.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Pump();
    Expect(x.Q.Materials(kh01).Count(m => m.Code.StartsWith("K2C5-")) == 3, "tạo 3 mã khóa theo chiều dài K2C5-61/64/67");
    Shot(w, "900b2_bang_ky_thuat_san_sang");
    Click("Lưu phiên bản BOM mới");
    var tv = x.Q.BomVersions(aoBom).First().Id;
    var tl = x.Q.BomLines(tv);
    Expect(tl.Any(l => l.Material == "K2C5-61" && l.Size == "C:56") && tl.Any(l => l.Material == "KC5" && l.Usage == 0.56m) && tl.Any(l => l.Material == "MACSIZE" && l.Size == "*" && l.Usage == 0.04m),
        "lưu BOM từ bảng kỹ thuật: khóa 61 cm chỉ chiều cao 56, khóa cuộn 2x28 cm = 0,56 m, mác size 0,04 m");
    var o307 = x.Orders.CreateOrder(prod04.Id, "DH-TK1", DateTime.Today, new[] { new OrderLine("110/60", 5), new OrderLine("130/64", 2) });
    var d307 = x.Orders.CalculateDemand(o307);
    Expect(d307.TotalByMaterial.GetValueOrDefault("K2C5-64") == 5 && d307.TotalByMaterial.GetValueOrDefault("K2C5-67") == 2 && !d307.TotalByMaterial.ContainsKey("K2C5-61") &&
           !d307.IncompleteMaterials.Any(), "đơn size 110/60 + 130/64: khóa 64 cm × 5, 67 cm × 2, không báo thiếu dữ liệu");
    Shot(w, "900b3_bom_tu_bang_ky_thuat");
    // Bảng khác bố cục: dọc, tiêu đề lạ → phần mềm không đoán được → chọn vai trò cột bằng tay, lần sau tự nhận
    var longPath = Path.Combine(dataDir, "bang_doc.xlsx");
    using (var wb = new ClosedXML.Excel.XLWorkbook())
    {
        var ws = wb.AddWorksheet("Sheet1");
        ws.Cell(1, 1).Value = "Hàng hóa"; ws.Cell(1, 2).Value = "Cỡ"; ws.Cell(1, 3).Value = "Lượng dùng";
        ws.Cell(2, 1).Value = "KC5"; ws.Cell(2, 2).Value = "V:110"; ws.Cell(2, 3).Value = 0.5;
        ws.Cell(3, 1).Value = "KC5"; ws.Cell(3, 2).Value = "120/60;130/64"; ws.Cell(3, 3).Value = 0.6;
        wb.SaveAs(longPath);
    }
    bomScreen = All<QuanLyNPL.App.Screens.BomScreen>().First();
    bomScreen.LoadTech(longPath, prod04, x.Cat.ProductSizeItems(prod04.Id)); Pump();
    Shot(w, "900c1_bang_doc_chua_nhan_cot");
    var roleCbs = All<ComboBox>().Where(cb => cb.Classes.Contains("tech-role")).ToList();
    Pick(roleCbs[0], "Mã NPL");
    roleCbs = All<ComboBox>().Where(cb => cb.Classes.Contains("tech-role")).ToList();
    Pick(roleCbs[2], "Định mức");
    Shot(w, "900c2_bang_doc_da_chon_cot");
    Click("Lưu phiên bản BOM mới");
    var lv = x.Q.BomLines(x.Q.BomVersions(aoBom).First().Id);
    Expect(lv.Count == 3 && lv.Any(l => l.Size == "V:110" && l.Usage == 0.5m), "bảng dọc tiêu đề lạ: chọn vai trò cột bằng tay → lưu đúng (V:110 = 0,5; 120/60, 130/64 = 0,6)");
    bomScreen.LoadTech(longPath, prod04, x.Cat.ProductSizeItems(prod04.Id)); Pump();
    Expect(All<Button>().Any(b => (b.Content as string) == "Lưu phiên bản BOM mới") && !w.GetVisualDescendantsTexts().Any(t => t.Contains("Không tìm thấy dòng tiêu đề")), "mở lại cùng kiểu bảng: tự nhận vai trò cột đã chọn lần trước");
    Click("Hủy");
}

Go("Phiếu nhập"); Click("Phiếu mới");
Pick(All<ComboBox>().First(), "KH01");
// Chọn khách hàng → điền sẵn mọi NPL; chỉ gõ số lượng dòng CHI, các dòng khác để trống
var matRows = All<ComboBox>().Where(cb => cb.Classes.Contains("line-mat")).ToList();
Expect(matRows.Count == x.Q.Materials(x.Q.Customers().First(c => c.Code == "KH01").Id).Count(m => m.Active), $"phiếu nhập điền sẵn {matRows.Count} NPL của KH01");
var chiRow = matRows.FindIndex(cb => (cb.SelectedItem?.ToString() ?? "").StartsWith("CHI"));
All<TextBox>().Where(t => t.Width == 110 && t.Watermark == "0").ElementAt(chiRow).Text = "8"; Pump();
Click("Xác nhận nhập");
Expect(x.Stock.OnHand("CHI") == 12m, "nhập + xác nhận phiếu nhập (CHI 4 → 12)");

Go("Cấp phát cho tổ"); Pick(All<ComboBox>().First(), "DH-0412");
var actual = All<TextBox>().Where(t => t.Watermark == "chưa nhập").ToList();
foreach (var a in actual) a.Text = "0"; Pump();
actual[0].Text = "4,8"; Pump();
Click("Xác nhận xuất");
Expect(x.Stock.OnHand("CHI") == 7.2m, "xác nhận phiếu xuất (CHI 12 − 4,8)");
// Lập phiếu bằng checkbox trên giao diện: tổ cắt 2 cắt cả bộ phần size còn lại; chuyền may 2 may lẻ quần
ComboBox ComboWith(string item) => All<ComboBox>().First(cb => cb.Items.Cast<object>().Any(o => o.ToString()!.StartsWith(item)) && !cb.Items.Cast<object>().Any(o => o.ToString() == "(chưa chọn)"));   // bỏ qua ô nơi xuất/nhận của phiếu nháp
void Check(string content, bool on) { var cb = All<CheckBox>().First(c => (c.Content as TextBlock)?.Text == content); cb.IsChecked = on; Pump(); }
var dh0 = x.Q.Orders().First(o => o.No == "DH-0412").Id;
Pick(ComboWith("TO-CAT-2"), "TO-CAT-2");
Shot(w, "901b_phieu_cap_to_cat_ca_bo");
Click("Lập phiếu nháp");
var pxCat2 = x.Q.Docs("OUT", dh0).FirstOrDefault(d => d.IssuePlace == "Tổ cắt 2" && d.Status == "DRAFT");
Expect(pxCat2 is not null && x.Issue.DocQuantities(pxCat2.Id).Sum(q => q.Qty) == 150m, "phiếu tổ cắt 2 cả bộ phần size còn lại (3 chủng loại × 50)");
Expect(x.Issue.Objects(dh0, IssueScopes.ToCat).All(ob => ob.Sizes.All(p => p.Remaining == 0)), "tổ cắt đã nhận đủ số lượng đơn");
Pick(ComboWith("CHUYEN-2"), "CHUYEN-2");
Check("BOM Tổ cắt", false); Check("BOM Sản xuất", true);
Check("Cả bộ (tất cả)", false); Check("AO_DO – Áo đỏ", true);
All<TextBox>().First(t => t.Watermark == "0").Text = "5"; Pump();
Click("Lập phiếu nháp");
Expect(w.StatusText.Contains("vượt số lượng còn lại"), "chặn cấp vượt số lượng đơn theo size (áo đỏ đã cấp đủ cho chuyền 1)");
Check("AO_DO – Áo đỏ", false); Check("QUAN_DEN – Quần đen", true);
Shot(w, "901c_phieu_cap_san_xuat_le_chung_loai");
Click("Lập phiếu nháp");
Expect(x.Q.Docs("OUT", dh0).Any(d => d.IssuePlace == "Chuyền may 2" && d.Status == "DRAFT"), "lập phiếu chuyền may 2 lẻ chủng loại quần (120 quần)");
// Trọn gói A–Z cho tổ hoàn thiện ở đơn mới lập trên giao diện
Pick(All<ComboBox>().First(), x.Q.Orders().First(o => o.No != "DH-0412").No);
Pick(ComboWith("HT"), "HT");
Check("BOM Tổ cắt", true); Check("BOM Sản xuất", true); Check("BOM Đóng gói", true);
Shot(w, "901d_phieu_cap_tron_goi_A_Z");
Expect(All<CheckBox>().Where(c => (c.Content as TextBlock)?.Text?.Contains(" – ") == true).All(c => !c.IsEnabled), "trọn gói có Đóng gói (theo bộ) → khóa ở cả bộ");
// Chủng loại chưa có BOM: hiện ⚠, cảnh báo và chặn lập phiếu (không bỏ qua âm thầm)
var mh5 = x.Cat.AddProduct(x.Q.Customers().First(c => c.Code == "KH01").Id, "MH-2205", "Bộ thể thao", x.Q.Products().First(pp => pp.Code == "MH-2204").GridId);
var aoTt = x.Cat.AddVariant(mh5, "AO_TT", "Áo thể thao", "Áo", 1); var quanTt = x.Cat.AddVariant(mh5, "QUAN_TT", "Quần thể thao", "Quần", 1);
x.Bom.AddVersion(x.Bom.CreateBom(aoTt, BomType.ToCat), new DateTime(2026, 1, 5), new[] { new BomLineInput("VAI_DO", "*", 1m) });
x.Bom.AddVersion(x.Bom.CreateBom(quanTt, BomType.ToCat), new DateTime(2026, 1, 5), new[] { new BomLineInput("VAI_DEN", "*", 1m) });
x.Bom.AddVersion(x.Bom.CreateBom(aoTt, BomType.SanXuat), new DateTime(2026, 1, 5), new[] { new BomLineInput("CHI", "*", 0.02m) });   // quần thể thao CHƯA khai báo BOM sản xuất
x.Orders.CreateOrder(mh5, "DH-0414", new DateTime(2026, 4, 5), new[] { new OrderLine("110/56", 10) });
Go("Kiểm tra đáp ứng"); Go("Cấp phát cho tổ");
Pick(All<ComboBox>().First(), "DH-0414");
Pick(ComboWith("CHUYEN-2"), "CHUYEN-2");
Check("BOM Tổ cắt", false); Check("BOM Sản xuất", true);
Shot(w, "901e_canh_bao_chung_loai_chua_co_BOM");
Expect(All<CheckBox>().Any(c => (c.Content as TextBlock)?.Text?.Contains("QUAN_TT – Quần thể thao ⚠ chưa có BOM Sản xuất") == true), "hiện chủng loại thiếu BOM kèm ⚠");
Expect(w.GetVisualDescendantsTexts().Any(t => t.Contains("QUAN_TT chưa có BOM Sản xuất")) && !All<Button>().Any(b => (b.Content as string) == "Lập phiếu nháp"), "cảnh báo và chặn lập phiếu khi tích chủng loại thiếu BOM");
Check("QUAN_TT – Quần thể thao ⚠ chưa có BOM Sản xuất", false);
Expect(All<Button>().Any(b => (b.Content as string) == "Lập phiếu nháp"), "bỏ tích chủng loại thiếu BOM → lập phiếu lẻ áo được");
Shot(w, "901_sau_xuat");

w.Open("Tra cứu nhanh", new QuanLyNPL.App.Screens.SearchScreen("DH-0412")); Pump();
Expect(All<Button>().Any(b => b.GetVisualDescendantsTexts().Contains("DH-0412")), "tra cứu nhanh tìm thấy đơn DH-0412");
Shot(w, "901f_tra_cuu_nhanh");
QuanLyNPL.App.Screens.SearchScreen.Go(x.Q.Search("DH-0412").First(h => h.Kind == "Đơn hàng")); Pump();
Expect(w.GetVisualDescendantsTexts().Any(t => t.Contains("DH-0412")), "bấm kết quả → mở màn đơn hàng");
Go("Cân đối tổ"); Shot(w, "901g_can_doi_to");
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
void RShot(string name) { var f = w.CaptureRenderedFrame(); f?.Save(Path.Combine(repDir, name + ".png")); Console.WriteLine("mẫu " + name); }
void Toggle(string content) { var cb = All<CheckBox>().First(c => (c.Content as string) == content); cb.IsChecked = true; Pump(); }
var n = 1;
string Num() => (n++).ToString("00");
Go("Tồn hiện tại"); RShot(Num() + "_ton_hien_tai");
Go("Nhập – xuất – tồn"); RShot(Num() + "_nhap_xuat_ton");
Go("Định mức một bộ"); RShot(Num() + "_dinh_muc_mot_bo"); Toggle("Chi tiết nguồn"); RShot(Num() + "_dinh_muc_mot_bo_chi_tiet");
Go("Nhu cầu theo đơn"); Pick(All<ComboBox>().First(), "DH-0412"); RShot(Num() + "_nhu_cau_theo_don"); Toggle("Chi tiết nguồn"); RShot(Num() + "_nhu_cau_chi_tiet_nguon");
Go("Cảnh báo thiếu"); Pick(All<ComboBox>().First(), "DH-0412"); RShot(Num() + "_canh_bao_thieu");
Go("Số bộ tối đa sản xuất được"); Pick(All<ComboBox>().First(), "DH-0412"); RShot(Num() + "_so_bo_toi_da_theo_co_cau_don"); Toggle("Riêng từng size"); RShot(Num() + "_so_bo_toi_da_tung_size");
Go("Đáp ứng đơn hàng"); RShot(Num() + "_dap_ung_don_hang");
Go("Lịch sử giao dịch"); RShot(Num() + "_lich_su_giao_dich");
Go("Lịch sử cấu hình"); Pick(All<ComboBox>().First(), "DH-0413"); RShot(Num() + "_lich_su_cau_hinh");
Go("Kiểm tra đáp ứng"); Pick(All<ComboBox>().First(), "DH-0412"); RShot(Num() + "_man_kiem_tra_dap_ung");
Go("Nơi xuất / Nơi nhận"); RShot(Num() + "_quan_tri_noi_xuat_noi_nhan");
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
Go("Cân đối cấp phát"); RShot(Num() + "_can_doi_theo_noi_nhan");
Go("Quyết toán & đóng đơn"); Pick(All<ComboBox>().First(), "DH-0412"); RShot(Num() + "_quyet_toan_don");
Go("Hao hụt vượt định mức"); RShot(Num() + "_hao_hut_vuot_dinh_muc");
Go("Cấp phát cho tổ"); Pick(All<ComboBox>().First(), "DH-0412"); RShot(Num() + "_phieu_xuat_theo_noi_nhan");
Expect(x.Issue.Settlement(dh).Any(s => s.Loss == 3m && s.Material == "VAI_XANH"), "quyết toán ghi bù hao hụt VAI_XANH 3");
var mx = x.Reports.MaxSets(x.Q.Orders().First(o => o.No == "DH-0412").Id).Summary;
Expect(mx.Complete && mx.MaxSets > 0, $"số bộ tối đa DH-0412 = {mx.MaxSets}/{mx.OrderedSets}, giới hạn {string.Join(",", mx.Limiting)}");
Expect(x.Q.Docs().First(d => d.DocNo == "PX-0001").ToPlace == "Chuyền may 1", "phiếu xuất có nơi nhận");

// Khóa tự động
x.Pin.IdleMinutes = 1; w.ResetIdle();
Expect(!w.IsLocked, "đang mở khóa");

var logDir = Path.Combine(dataDir, "logs");
if (Directory.Exists(logDir)) foreach (var f in Directory.GetFiles(logDir)) errors.Add(File.ReadAllText(f));
File.WriteAllLines(Path.Combine(outDir, "bo_cuc.txt"), layout);
Console.WriteLine(layout.Count == 0 ? "BỐ CỤC: không có điều khiển tràn khung" : $"BỐ CỤC: {layout.Count} điều khiển tràn khung (xem bo_cuc.txt)");
if (Environment.GetEnvironmentVariable("QLNPL_SMOKE_STRICT_LAYOUT") == "1") errors.AddRange(layout.Select(l => "TRÀN: " + l));
Console.WriteLine(errors.Count == 0 ? "KHÔNG CÓ LỖI" : "LỖI:\n" + string.Join("\n", errors));
return errors.Count == 0 ? 0 : 1;

// Điều khiển nằm ngoài vùng nhìn của màn hình (bị cắt bên phải) – không tính phần trong bảng/khung có cuộn ngang riêng.
static List<string> LayoutAudit(Window w)
{
    var res = new List<string>();
    var screen = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(w).OfType<Screen>().FirstOrDefault();
    if (screen?.Content is not ScrollViewer sv) return res;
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

static void Pump() { for (var k = 0; k < 5; k++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); } }
static string Slug(string s) => new string(s.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray());
void Shot(Window win, string name)
{
    var frame = win.CaptureRenderedFrame();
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
    var bu = x.Issue.CreateSupplement(pxc, "XB-0001", new[] { ("VAI_XANH", 3m) }, SupplementKind.BuHaoHut);   // cắt hỏng
    x.Stock.Confirm(bu);
    x.Transfer.Confirm(x.Transfer.Create("CH-0001", k1, k2, new[] { new TransferLine("VAI_DO", "KH2_VAI_DO", 20m) }, "Mượn vải"));
    x.Count.Create("KK-0001", new[] { ("KHOA", 498m), ("NHAN", 300m) }, "Kiểm kê tháng");
}

static class Ext
{
    public static List<string> GetVisualDescendantsTexts(this Visual v) =>
        Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(v).OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
}
