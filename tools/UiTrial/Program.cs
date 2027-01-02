// Dùng thử như thủ kho: dữ liệu TRỐNG, thao tác qua giao diện theo một đơn hàng khép kín; đếm thao tác, chụp màn hình, ghi nhật ký.
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using QuanLyNPL.App;
using QuanLyNPL.App.Screens;
using QuanLyNPL.Data;

var outDir = args.Length > 0 ? args[0] : "trial";
Directory.CreateDirectory(outDir);
var dataDir = Path.Combine(Path.GetTempPath(), "qlnpl_trial_" + Guid.NewGuid().ToString("N"));
Environment.SetEnvironmentVariable("QLNPL_DATA_DIR", dataDir);
Edition.IsAdmin = true; Edition.Apply();   // kịch bản khai báo dữ liệu: chạy như bản Quản trị
AppBuilder.Configure<App>().UseSkia().WithInterFont().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
var x = new Ctx(dataDir); App.X = x;
var w = new MainWindow { Width = 1366, Height = 860 }; App.Main = w;
w.Show(); Pump();
Environment.SetEnvironmentVariable("QLNPL_UITEST", "1");   // bật hook kiểm thử (bản chạy thật không có)
Dialog.AutoAnswer = true;

var log = new List<string>();
int actions = 0, shot = 0; string step = ""; var sw = new Stopwatch();
var tally = new List<(string step, int n)>();
void Step(string name) { End(); step = name; actions = 0; sw.Restart(); log.Add($"\n## {name}"); Console.WriteLine("== " + name); }
void End() { if (step.Length > 0) { log.Add($"- Số thao tác: {actions} · thời gian xử lý giao diện {sw.ElapsedMilliseconds} ms"); tally.Add((step, actions)); step = ""; } }
// Bấm nút thứ n trong số các nút cùng tên nằm trong khối có dòng chữ `owner` (vd. nút của đúng một nơi nhận)
int NthFor(string owner, string button)
{
    var btns = All<Button>().Where(b => (b.Content as string) == button).ToList();
    var idx = btns.FindIndex(b => b.Parent is Control row && row.Parent is Panel col &&
        col.Children.IndexOf(row) is var k && col.Children.Take(k).Any(c => (c as TextBlock)?.Text == owner || c.GetTexts().Any(t => t == owner)));
    return idx < 0 ? throw new Exception($"Không thấy nút {button} của {owner}") : idx;
}
void FillVariant(string code)
{   // lưới cấp phát: xóa số lượng rồi điền phần còn lại của một chủng loại (thay cho bỏ tích "Cả bộ" + tích chủng loại)
    Click("Xóa số lượng");
    var cb = All<ComboBox>().First(c => c.Items.Cast<object>().Any(o => o.ToString()!.StartsWith("Điền chủng loại")));
    Pick(cb, "Điền chủng loại " + code);
}
void Note(string s) { log.Add("- " + s); Console.WriteLine("   " + s); }
int fails = 0;
void Ok(bool c, string what) { if (!c) fails++; Note((c ? "ĐẠT: " : "KHÔNG ĐẠT: ") + what + (c ? "" : $" | trạng thái: {w.StatusText} | hộp thoại: {Dialog.LastMessage}")); }
void ShotAt(Control c, string name) { c.BringIntoView(); Pump(); Shot(name); }
void Shot(string name) { using var f = w.CaptureRenderedFrame(); var p = $"{++shot:00}_{name}.png"; f?.Save(Path.Combine(outDir, p)); log.Add($"- Ảnh: {p}"); }
IEnumerable<T> All<T>() => Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(w).OfType<T>();
void Go(string title) { actions++; if (MainWindow.FindItem(title) is null) throw new Exception("Không thấy mục menu: " + title); w.Go(title); Pump(); }   // đúng đường người dùng đi: mục là thẻ con thì mở màn gom đúng thẻ
void Click(string text, int nth = 0) { actions++; var b = All<Button>().Where(b => (b.Content as string) == text).ElementAtOrDefault(nth) ?? throw new Exception("Không thấy nút: " + text); b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Pump(); }
TextBox Box(string wm, int nth = 0) => All<TextBox>().Where(t => t.Watermark == wm).ElementAt(nth);
void Type(string wm, string text, int nth = 0) { actions++; Box(wm, nth).Text = text; Pump(); }
void TypeBox(TextBox b, string text) { actions++; b.Text = text; Pump(); }
ComboBox Place(string item) { NewIssue(); return PlaceBox(item); }
// đang đứng ở phiếu nháp: bấm "Phiếu mới" ở góc phải để lập phiếu cho nơi khác (mục 86)
void NewIssue() { if (All<Button>().Any(b => b.Classes.Contains("doc-tab") && b.Classes.Contains("active") && (b.Content as string) != "Phiếu mới")) Click("Phiếu mới"); }
ComboBox PlaceBox(string item) => All<ComboBox>().First(cb => cb.Items.Cast<object>().Any(o => o.ToString()!.StartsWith(item)) && !cb.Items.Cast<object>().Any(o => o.ToString() == "(chưa chọn)"));
ComboBox ComboWith(string item, int nth = 0) => All<ComboBox>().Where(cb => cb.Items.Cast<object>().Any(o => o.ToString()!.StartsWith(item))).ElementAt(nth);
void Pick(ComboBox cb, string startsWith) { actions++; cb.SelectedItem = cb.Items.Cast<object>().First(o => o.ToString()!.StartsWith(startsWith)); Pump(); }
void Check(string content, bool on) { actions++; var cb = All<CheckBox>().First(c => (c.Content as TextBlock)?.Text == content || (c.Content as string) == content); cb.IsChecked = on; Pump(); }
void Radio(string content) { actions++; All<RadioButton>().First(r => (r.Content as string) == content).IsChecked = true; Pump(); }
bool GridHas(string s) => All<DataGrid>().Any(g => g.ItemsSource is System.Collections.IEnumerable e && e.OfType<GridRow>().Any(r => r.C.Any(c => (c ?? "").Contains(s))));
bool Shows(string s) => w.GetTexts().Any(t => t.Contains(s));
TextBox? QtyBox(string mat) => All<TextBox>().FirstOrDefault(t => t.Classes.Contains("rc-qty") && t.Tag as string == mat);
int Row(string mat) => All<TextBox>().Where(t => t.Classes.Contains("rc-qty")).ToList().FindIndex(t => t.Tag as string == mat);
void Qty(params (string mat, string qty)[] rows) { foreach (var (m, q) in rows) TypeBox(QtyBox(m)!, q); }

// ---------------- 0. Mở ứng dụng lần đầu ----------------
Step("0. Mở ứng dụng lần đầu – tạo PIN");
Shot("lan_dau_tao_pin");
Ok(w.IsLocked && Shows("Lần đầu sử dụng"), "lần đầu bắt tạo PIN");
x.Pin.SetPin("2468"); w.TryUnlock("2468"); Pump(); actions += 3;
var extDir = Path.Combine(outDir, "saoluu_ngoai"); Directory.CreateDirectory(extDir); x.Company.ExternalBackupDir = extDir;   // nơi sao lưu ngoài (USB giả lập)
Shot("man_hinh_dau_tien");
Note($"Màn hình mở ra đầu tiên: {All<TextBlock>().First(t => t.FontSize >= 20).Text}");
Ok(Shows("Thiết lập ban đầu"), "trang chủ hiện các bước thiết lập ban đầu");
{   // máy trống: dải quy trình bản lớn hiện mô tả của cả 5 bước – phải nằm gọn trong khung ở 1366 px (không cắt "Xuất hàng")
    var rib = All<Grid>().First(g => g.Classes.Contains("flow-ribbon"));
    var steps = All<Button>().Where(b => b.Classes.Contains("flow-step")).ToList();
    var over = steps.Select(b => b.TranslatePoint(new Point(b.Bounds.Width, 0), rib)!.Value.X - rib.Bounds.Width).Max();
    var cut = All<TextBlock>().Any(t => Avalonia.VisualTree.VisualExtensions.GetVisualAncestors(t).Contains(rib) && t.TextLayout?.TextLines.Any(l => l.HasCollapsed) == true);
    Ok(steps.Count == 5 && over <= 2 && !cut, $"dải quy trình 5 bước nằm gọn trong khung, không chữ bị cắt (tràn {Math.Round(over)} px, cắt chữ: {cut})");
}

// ---------------- 1. Quản trị ----------------
Step("1. Quản trị – nơi xuất / nơi nhận, thông tin đơn vị");
Go("Nơi xuất / Nơi nhận");
// mục 76 (UX-03/04): máy trống tự có KHO – Kho NPL làm kho mặc định; nơi nhận khai theo KHÂU (không còn ô "Loại: nơi xuất / nơi nhận")
Ok(x.Q.Places().Count == 1 && x.Places.DefaultInTo == x.Q.Places()[0].Id && x.Places.DefaultOutFrom == x.Q.Places()[0].Id && x.Q.Places()[0].Code == "KHO",
    "máy trống: tự có KHO – Kho NPL làm nơi nhận phiếu nhập / nơi xuất phiếu xuất (không phải tự đặt 2 ô mặc định)");
foreach (var (c, n, k) in new[] { ("NCC-TT", "Dệt Thành Tâm (NCC)", "Nhà cung cấp / bên giao"), ("CAT", "Nhà cắt", "Tổ cắt"),
                                   ("MAY1", "Tổ may 1", "May (chuyền / tổ may)"), ("MAY2", "Tổ may 2", "May (chuyền / tổ may)"), ("HT", "Tổ hoàn thiện", "Hoàn thiện – đóng gói") })
{ Type("Mã", c); Type("Tên", n); Pick(ComboWith("May (chuyền"), k); Click("Lưu"); }
Ok(x.Q.Places().Count == 6 && x.Places.Stage(x.Q.Places().First(p => p.Code == "MAY1").Id) == PlaceStage.May
   && x.Q.Places().First(p => p.Code == "NCC-TT").Kind == "XUAT", "khai báo 5 nơi theo khâu (nhà cung cấp chỉ là nơi xuất)");
Type("Tên đơn vị", "CÔNG TY MAY THỬ NGHIỆM"); Type("Địa chỉ", "KCN Thử nghiệm"); Click("Lưu", 1);
Ok(x.Places.DefaultInTo is not null && x.Company.Name.Length > 0, "kho mặc định + thông tin đơn vị");
Shot("quan_tri_noi_xuat_nhan");

// ---------------- 2. Khai báo danh mục ----------------
Step("2. Khai báo – khách hàng, NPL, lưới size, mã hàng, chủng loại");
Go("Khách hàng"); Type("Mã", "AP"); Type("Tên khách hàng", "Thời trang An Phước"); Click("Lưu khách hàng");
Go("Nguyên phụ liệu");
foreach (var (c, n, u) in new[] { ("AP-VC", "Vải chính kaki", "m"), ("AP-VL", "Vải lót", "m"), ("AP-CHI", "Chỉ may 40/2", "cuộn"), ("AP-NUT", "Nút 4 lỗ", "cái"), ("AP-NHAN", "Nhãn chính", "cái"), ("AP-TUI", "Túi PE", "cái") })
{ Pick(All<ComboBox>().First(), "AP"); Type("Mã NPL", c); Type("Tên", n); Type("ĐVT", u); Click("Lưu NPL mới"); }
// Vải chính nhập theo kg: tính hệ số m/kg từ định lượng 208 g/m², khổ 150 cm
actions++; All<DataGrid>().First().SelectedIndex = x.Q.Materials().FindIndex(m => m.Code == "AP-VC"); Pump();
Type("g/m²", "208"); Type("cm", "150"); Click("Tính hệ số m/kg");
Note("Hệ số tính được: " + Box("hệ số").Text + " m/kg");
Click("Lưu quy đổi");
Ok(x.Q.Materials().Single(m => m.Code == "AP-VC").AltUnit == "kg", "khai báo quy đổi kg → m cho vải chính");
Shot("quy_doi_kg_m");
Ok(x.Q.Materials().Count == 6, "khai báo 6 NPL");
Note($"Sau khi lưu, ô khách hàng {(Ui.Sel<long?>(All<ComboBox>().First()) is null ? "BỊ XÓA, phải chọn lại mỗi lần" : "được giữ")}.");
Shot("khai_bao_npl");
Go("Lưới size"); Radio("Size chữ (S, M, L…)"); Type("Mã lưới", "SML"); Type("Tên lưới", "S M L XL"); Type("Ví dụ: 110/56; 110/60; 120/60 hoặc S; M; L; XL", "S; M; L; XL"); Click("Lưu lưới mới");
Go("Mã hàng"); Pick(All<ComboBox>().First(), "AP"); Type("Mã hàng", "AP-BL01"); Type("Tên", "Bộ bảo hộ lao động"); Pick(ComboWith("SML"), "SML"); Click("Lưu mã hàng");
Go("Chủng loại");
Type("Mã", "AO"); Type("Tên", "Áo bảo hộ"); Click("Lưu chủng loại");
Type("Mã", "QUAN"); Type("Tên", "Quần bảo hộ"); Pick(ComboWith("Áo"), "Quần"); Click("Lưu chủng loại");
Ok(x.Q.Variants(x.Q.Products().Single().Id).Count == 2, "mã hàng 2 chủng loại");
Shot("khai_bao_chung_loai");

// ---------------- 3. BOM ----------------
Step("3. Khai báo BOM – Tổ cắt (theo chủng loại), Sản xuất (theo chủng loại), Đóng gói (theo bộ)");
Go("BOM & định mức");
void Bom(string type, string? variant, params (string mat, string qty)[] lines)
{
    Radio(type);
    if (variant is null) Radio("Theo bộ"); else { Radio("Theo chủng loại"); Pick(ComboWith("AO –"), variant); }
    if (All<Button>().Any(b => (b.Content as string) == "Tạo BOM")) Click("Tạo BOM");
    for (var i = 0; i < lines.Length; i++)
    {   // mỗi dòng: Mã NPL | Size code (mặc định * = mọi size) | Số lượng
        var mc = All<ComboBox>().Where(cb => cb.Classes.Contains("bom-mat")).ToList();
        if (i >= mc.Count) { Click("+ Thêm dòng"); mc = All<ComboBox>().Where(cb => cb.Classes.Contains("bom-mat")).ToList(); }
        Pick(mc[i], lines[i].mat);
        TypeBox(All<TextBox>().Where(t => t.Classes.Contains("bom-qty")).ElementAt(i), lines[i].qty);
    }
    Click("Lưu phiên bản mới");
}
Bom("Tổ cắt", "AO", ("AP-VC", "1,35"), ("AP-VL", "0,4"));
Bom("Tổ cắt", "QUAN", ("AP-VC", "1,1"));
Bom("Sản xuất", "AO", ("AP-CHI", "0,03"), ("AP-NUT", "6"));
Shot("bom_san_xuat_ao");
Bom("Sản xuất", "QUAN", ("AP-CHI", "0,02"), ("AP-NUT", "1"));
Bom("Đóng gói", null, ("AP-NHAN", "2"), ("AP-TUI", "1"));
Ok(x.Q.Boms(x.Q.Products().Single().Id).Count == 5, "5 BOM, mỗi BOM 1 phiên bản");
Go("Định mức một bộ"); Shot("dinh_muc_mot_bo");

// ---------------- 4. Đơn hàng ----------------
Step("4. Lập đơn hàng 220 bộ");
Go("Đơn hàng");
var sb = All<TextBox>().Where(t => t.Watermark == "0").ToList();
TypeBox(sb[0], "50"); TypeBox(sb[1], "80"); TypeBox(sb[2], "60"); TypeBox(sb[3], "30");
Click("Lưu đơn");
var order = x.Q.Orders().SingleOrDefault();
Ok(order is not null && order.TotalSets == 220, "đơn 220 bộ");
Shot("don_hang");
var oid = order!.Id;

// ---------------- 5. Kiểm tra đáp ứng trước nhập ----------------
Step("5. Kiểm tra đáp ứng (chưa có tồn)");
Go("Kiểm tra đáp ứng");
Ok(Shows("THIẾU NPL"), "báo thiếu khi kho trống");
Shot("kiem_tra_dap_ung_truoc_nhap");
var need = x.Stock.CheckOrder(oid, x.Orders).Lines.ToDictionary(l => l.MaterialCode, l => l.Demand);
Note("Nhu cầu: " + string.Join(", ", need.Select(kv => $"{kv.Key} {Ui.N(kv.Value)}")));

// ---------------- 6. Nhập kho ----------------
Step("6. Nhập kho theo hóa đơn NCC (nút thiếu 300 cái)");
Go("Phiếu nhập");

Ok(Row("AP-TUI") >= 0 && Row("AP-VC") >= 0, "chọn khách hàng → điền sẵn toàn bộ NPL của khách hàng");
Qty(("AP-VC", "175"), ("AP-VL", "90"), ("AP-CHI", "14"), ("AP-NUT", "1300"), ("AP-NHAN", "450"), ("AP-TUI", "220"));
// dòng vải chính: nhập 175 kg, lô thực tế 3,2 m/kg
Pick(All<ComboBox>().First(cb => cb.Classes.Contains("rc-unit") && cb.Tag as string == "AP-VC"), "kg");
TypeBox(All<TextBox>().First(t => t.Classes.Contains("rc-factor") && t.Tag as string == "AP-VC"), "3,2");
Shot("phieu_nhap");
Click("Xác nhận nhập");
Ok(x.Stock.OnHand("AP-VC") == 560 && x.Stock.OnHand("AP-NUT") == 1300, "nhập + xác nhận: 175 kg × 3,2 = 560 m vải chính, tồn tăng");
Ok(x.Q.Docs("IN").First().Note == "Khách hàng giao NPL" && x.Q.Docs("IN").First().ToPlaceId == x.Places.DefaultInTo, "phiếu nhập ghi lý do nhập, bên nhận = kho mặc định");
Go("Kiểm tra đáp ứng"); Shot("kiem_tra_dap_ung_sau_nhap");
Note(Shows("THIẾU NPL") ? "Sau nhập: còn THIẾU (nút) – đúng dữ liệu" : "Sau nhập: ĐỦ");

// ---------------- 7. Cấp nhà cắt ----------------
Step("7. Cấp NPL cho nhà cắt – cả bộ, toàn đơn (cấp tròn cây vải → phiếu nháp)");
Go("Cấp phát cho tổ");
Pick(Place("CAT"), "CAT");
Ok(All<TextBox>().Where(t => t.Classes.Contains("cell-input")).Any(t => t.Text == "50"), "chọn nơi nhận → lưới chủng loại × size tự điền = phần còn lại của đơn");
Shot("lap_phieu_cap_nha_cat");
Click("Lập phiếu nháp");
var catDoc = x.Q.Docs("OUT", oid).First(d => d.IssuePlace == "Nhà cắt");
var catLines = x.Q.DocLines(catDoc.Id);
Note("Đề xuất: " + string.Join(", ", catLines.Select(l => $"{l.Material} {Ui.N(l.Suggested ?? 0)}")));
var act = All<TextBox>().Where(t => t.Classes.Contains("issue-actual")).ToList();
Ok(catLines.All(l => !l.Entered) && act.All(t => string.IsNullOrEmpty(t.Text)), "phiếu nháp: thực cấp để trống – kho tự nhập số cấp thật (mục 74)");
TypeBox(act[0], "550"); TypeBox(act[1], "90");   // cấp tròn cây vải
Shot("nhap_thuc_cap_nha_cat");
Click("Xác nhận xuất");
Ok(x.Q.Docs("OUT", oid).First(d => d.Id == catDoc.Id).Status == "CONFIRMED", "xác nhận phiếu cấp nhà cắt");
Note($"Số dư nhà cắt: VC {Ui.N(x.Stock.CarryClosing(oid, x.Cat.MaterialId("AP-VC"), IssueScopes.Place, catDoc.IssuePlaceId))}, VL {Ui.N(x.Stock.CarryClosing(oid, x.Cat.MaterialId("AP-VL"), IssueScopes.Place, catDoc.IssuePlaceId))}");
var pdf = Path.Combine(outDir, "phieu_cap_nha_cat.pdf"); using (var fs = File.Create(pdf)) VoucherPdf.Generate(x.C, catDoc.Id, fs); log.Add("- In phiếu: phieu_cap_nha_cat.pdf");

// ---------------- 8. Cấp các tổ may ----------------
Step("8. Cấp tổ may 1 (áo) và tổ may 2 (quần) – BOM Sản xuất, lẻ chủng loại");
Pick(Place("MAY1"), "MAY1");
Check("Tổ cắt", false); Check("Sản xuất", true);
FillVariant("AO");
Click("Cấp ngay");   // nút không đủ tồn → hệ thống giữ phiếu nháp và báo lý do
var may1 = x.Q.Docs("OUT", oid).First(d => d.IssuePlace == "Tổ may 1");
Ok(may1.Status == "DRAFT" && (Dialog.LastMessage ?? w.StatusText).Contains("chưa xác nhận được"), "Cấp ngay khi thiếu tồn: không mất dữ liệu, giữ phiếu nháp + báo lý do");
var may1Lines = x.Q.DocLines(may1.Id);
Note("Đề xuất tổ may 1: " + string.Join(", ", may1Lines.Select(l => $"{l.Material} {Ui.N(l.Suggested ?? 0)}")));
act = All<TextBox>().Where(t => t.Classes.Contains("issue-actual")).ToList();
TypeBox(act[1], "1000");   // nút chỉ cấp được 1000
Shot("tom_may1_thuc_cap");
Click("Xác nhận xuất");
Ok(x.Q.Docs("OUT", oid).First(d => d.Id == may1.Id).Status == "CONFIRMED", "tổ may 1 xác nhận (nút cấp thiếu)");
Pick(Place("MAY2"), "MAY2");
FillVariant("QUAN");
Click("Cấp ngay");
var may2 = x.Q.Docs("OUT", oid).First(d => d.IssuePlace == "Tổ may 2");
Ok(may2.Status == "CONFIRMED", "tổ may 2: Cấp ngay – lập + xác nhận một bước");
Note($"Tồn nút sau cấp: {Ui.N(x.Stock.OnHand("AP-NUT"))}");
// Lần cấp sau cho tổ may 2: chỉ chọn nơi nhận là tự tích lại BOM Sản xuất + quần
Go("Kiểm tra đáp ứng"); actions--; Go("Cấp phát cho tổ"); actions--;
Pick(Place("MAY2"), "MAY2"); actions--;
Ok(All<CheckBox>().First(c => (c.Content as TextBlock)?.Text == "Sản xuất").IsChecked == true
   && All<TextBox>().Where(t => t.Classes.Contains("cell-input") && !string.IsNullOrWhiteSpace(t.Text)).All(t => (t.Tag as string ?? "").StartsWith("QUAN|"))
   && All<CheckBox>().First(c => (c.Content as TextBlock)?.Text == "Tổ cắt").IsChecked != true, "hồ sơ nơi nhận: chọn tổ may 2 → tự tích BOM Sản xuất, lưới chỉ điền quần như lần trước");

// ---------------- 9. Nhập bổ sung + bù thiếu ----------------
Step("9. Nhập bổ sung nút, xuất bù thiếu cho tổ may 1 (một nút)");
Go("Phiếu nhập"); Qty(("AP-NUT", "400")); Click("Xác nhận nhập");
Ok(x.Q.DocLines(x.Q.Docs("IN").First().Id).Count == 1, "phiếu nhập bổ sung chỉ ghi dòng có số lượng (các dòng trống = 0 bị bỏ)");
Go("Việc cần làm");
var shortNut = -x.Stock.CarryClosing(oid, x.Cat.MaterialId("AP-NUT"), IssueScopes.Place, may1.IssuePlaceId);
Ok(Shows("Tổ may 1 đang THIẾU NPL"), $"trang Việc cần làm báo tổ may 1 thiếu {Ui.N(shortNut)} nút");
Shot("viec_can_lam");
Click("Bù phần thiếu");
Ok(Shows("Cân đối tổ"), "Việc cần làm → mở Cân đối tổ");
Shot("can_doi_to");
Click("Bù đủ phần thiếu", NthFor("Tổ may 1", "Bù đủ phần thiếu"));
Ok(x.Stock.CarryClosing(oid, x.Cat.MaterialId("AP-NUT"), IssueScopes.Place, may1.IssuePlaceId) == 0, "bù thiếu một nút bấm, tổ may 1 cân đối nút");

// ---------------- 10. Cấp thêm ngoài định mức + trả dư ----------------
Step("10. Nhà cắt cắt hỏng (cấp thêm ngoài định mức 8 m, lý do + PIN) và trả vải dư");
Go(ReturnScreen.TabBoSung);   // mục 76: màn tách 3 thẻ, mỗi lần một biểu mẫu
Pick(ComboWith("Nhà cắt"), "Nhà cắt"); Radio("Cấp thêm ngoài định mức (hỏng, mất…)");
var mcb = All<ComboBox>().Where(cb => cb.Classes.Contains("line-mat")).ToList();
Pick(mcb[0], "AP-VC"); TypeBox(All<TextBox>().Where(t => t.Width == 110 && t.Watermark == "0").ElementAt(0), "8");
Click("Tạo phiếu cấp bổ sung nháp");
var extraDoc = x.Q.Docs("OUT", oid).Where(d => d.SubKind == "BU_HAO_HUT").OrderBy(d => d.Id).LastOrDefault();
Ok(extraDoc is not null && extraDoc.RefDocId == catDoc.Id && extraDoc.IssuePlaceId == catDoc.IssuePlaceId, "cấp thêm chỉ chọn tổ: hệ thống tự gắn phiếu cấp của nhà cắt");
Ok(Dialog.LastMessage?.Contains("KHÔNG làm tổ dư / thiếu") == true, "cấp thêm hỏi lý do + PIN quản lý");
Click("Xác nhận");
var vcBal = x.Stock.CarryClosing(oid, x.Cat.MaterialId("AP-VC"), IssueScopes.Place, catDoc.IssuePlaceId);
Note($"Số dư vải chính nhà cắt: {Ui.N(vcBal)}");
Go("Cân đối tổ");
Click("Trả hết phần dư", NthFor("Nhà cắt", "Trả hết phần dư"));
Ok(x.Stock.CarryClosing(oid, x.Cat.MaterialId("AP-VC"), IssueScopes.Place, catDoc.IssuePlaceId) == 0 && x.Stock.CarryClosing(oid, x.Cat.MaterialId("AP-VL"), IssueScopes.Place, catDoc.IssuePlaceId) == 0,
   "trả hết phần dư một nút bấm: nhà cắt cân đối cả vải chính và vải lót");
Shot("tra_npl");

// ---------------- 11. Đóng gói ----------------
Step("11. Cấp đóng gói cho tổ hoàn thiện");
Go("Cấp phát cho tổ");
Pick(Place("HT"), "HT"); Check("Tổ cắt", false); Check("Đóng gói", true);
Click("Cấp ngay");
var ht = x.Q.Docs("OUT", oid).First(d => d.IssuePlace == "Tổ hoàn thiện");
Ok(ht.Status == "CONFIRMED", "cấp đóng gói – Cấp ngay");

// ---------------- 11b. Ngoại lệ có kiểm soát ----------------
Step("11b. Ngoại lệ: hủy phiếu đã xác nhận (lý do + PIN quản lý)");
Go("Cấp phát cho tổ"); actions--;
var htDocs = x.Q.Docs("OUT", oid).Where(d => d.IssuePlace == "Tổ hoàn thiện").ToList();
Note("Kiểm tra thử nút Hủy phiếu (bộ dùng thử tự trả lời hộp thoại; thao tác không tính vào đơn).");
w.Open("Cấp phát cho tổ", new IssueScreen(oid, ht.Id)); Pump();
var nutBefore = x.Stock.OnHand("AP-TUI");
Click("Hủy phiếu đã xác nhận…");
var htAfter = x.Q.Docs("OUT", oid).First(d => d.Id == ht.Id);
Ok(htAfter.CancelledBy is not null && x.Stock.OnHand("AP-TUI") > nutBefore, "hủy phiếu đã xác nhận: lập phiếu đảo, hoàn tồn kho, phiếu gốc ghi Đã hủy");
Ok(x.Q.Audit().Any(a => (a.Action ?? "").Contains("Hủy phiếu")), "nhật ký ghi lần hủy kèm lý do");
Go("Cấp phát cho tổ");
Pick(Place("HT"), "HT");
Ok(All<CheckBox>().First(c => (c.Content as TextBlock)?.Text == "Đóng gói").IsChecked == true, "hồ sơ tổ hoàn thiện tự tích BOM Đóng gói");
Click("Cấp ngay");
Ok(x.Q.Docs("OUT", oid).Count(d => d.IssuePlace == "Tổ hoàn thiện" && d.Status == "CONFIRMED" && d.CancelledBy is null && d.ReversalOf is null) == 1, "cấp lại đóng gói sau khi hủy");
// ---------------- 11c. Kho thành phẩm ----------------
Step("11c. Kho thành phẩm – nhập từ tổ may, đóng thùng, xuất cho khách hàng");
Go("Nhập thành phẩm");
Pick(ComboWith("Tổ may 1"), "Tổ may 1"); Click("Điền đủ phần còn lại"); Click("Nhập kho");
Pick(ComboWith("Tổ may 2"), "Tổ may 2"); Click("Điền đủ phần còn lại"); Click("Nhập kho");
var fgSt = x.Fg.SizeStock(oid);
Ok(x.Fg.Docs(oid, "IN").Count == 2 && fgSt.Sum(z => z.Synced) > 0, "nhập thành phẩm từ tổ may 1 (áo) và tổ may 2 (quần) → tồn đồng bộ " + string.Join(", ", fgSt.Select(z => $"{z.Size}: {Ui.N(z.Synced)}")));
Shot("tp_nhap_thanh_pham");
var fz = fgSt.First(z => z.Synced >= 10);
TextBox FgBox(string cls, int i) => All<TextBox>().Where(t => t.Classes.Contains(cls)).ElementAt(i);
ComboBox FgSize(int i) => All<ComboBox>().Where(cb => cb.Classes.Contains("fg-size")).ElementAt(i);
Go("Đóng thùng / kiện");
// Bảng đóng thùng theo size: gõ bộ / thùng + số thùng, một nút Đóng thùng (khai báo + xác nhận đóng)
TypeBox(All<TextBox>().First(t => t.Classes.Contains("plan-pp") && (string?)t.Tag == fz.Size), "5");
TypeBox(All<TextBox>().First(t => t.Classes.Contains("plan-count") && (string?)t.Tag == fz.Size), "2");
Click("Đóng thùng");
Ok(x.Fg.Packs(oid).Count(p => p.PackedAt is not null) == 2 && x.Fg.Packs(oid).Select(p => p.No).OrderBy(n => n).SequenceEqual(new[] { 1, 2 }), $"đóng thùng theo size: thùng 1-2 ({fz.Size} × 5 bộ) – một bước khai báo + xác nhận đóng");
Shot("tp_dong_thung");
Go("Xuất thành phẩm");
Ok(Shows(x.Fg.CustomerName(oid)), "phiếu xuất: nơi nhận là khách hàng của đơn");
TypeBox(FgBox("fg-nums", 0), "1,2"); Pick(FgSize(0), fz.Size); Click("Xuất kho");
Ok(x.Fg.Docs(oid, "OUT").Count == 1 && x.Fg.Packs(oid).All(p => p.OutDocNo is not null), "xuất thành phẩm theo dòng size + số thùng 1,2 (10 bộ)");
Go("Tiến độ đóng gói"); Shot("tp_tien_do_dong_goi");
var fgPr = x.Fg.Progress().FirstOrDefault(r => r.OrderId == oid);
Ok(fgPr is not null && fgPr.Shipped == 10, $"tiến độ đóng gói: nhập {Ui.N(fgPr?.Received ?? 0)} / đóng {Ui.N(fgPr?.Packed ?? 0)} / xuất {Ui.N(fgPr?.Shipped ?? 0)} trên {Ui.N(fgPr?.Ordered ?? 0)} bộ");

// ---------------- 12. Kiểm kê ----------------
Step("12. Kiểm kê cuối tháng (chỉ hụt 1 cuộn)");
Go("Kiểm kê & điều chỉnh tồn");
Click("Nạp toàn bộ NPL của khách hàng (ô thực đếm để trống)");   // mục 77 UX-24: chỉ dòng đã đếm mới điều chỉnh
var chiIdx = All<ComboBox>().Where(cb => cb.Classes.Contains("line-mat")).ToList().FindIndex(cb => (cb.SelectedItem?.ToString() ?? "").StartsWith("AP-CHI"));
var cnt = All<TextBox>().Where(t => t.Width == 110 && t.Watermark == "0").ToList();
TypeBox(cnt[chiIdx], Ui.N(x.Stock.OnHand("AP-CHI") - 1));
Type("Lý do kiểm kê", "Kiểm kê cuối tháng");
// gõ nhầm ngày kiểm kê (sau hôm nay): báo lỗi, không để phiếu kiểm kê nháp mang ngày sai (lưu lại không ra phiếu thứ hai)
All<CalendarDatePicker>().First().SelectedDate = DateTime.Today.AddDays(1); Pump();
Click("Lưu phiếu kiểm kê (nháp)");
Ok(x.Q.Counts().Count == 0, "kiểm kê: ngày sai → báo lỗi, không tạo phiếu kiểm kê nháp dở");
All<CalendarDatePicker>().First().SelectedDate = DateTime.Today; Pump();
Click("Lưu phiếu kiểm kê (nháp)"); Click("Chốt kiểm kê");
Ok(x.Q.Counts().Single().Status == "CONFIRMED" && x.Q.CountLines(x.Q.Counts().Single().Id).Count == 1, "chốt kiểm kê, tạo điều chỉnh giảm chỉ (dòng để trống = chưa đếm, không vào phiếu)");
Shot("kiem_ke");

// ---------------- 13. Quyết toán, đóng đơn ----------------
Step("13. Quyết toán & đóng đơn");
Go("Quyết toán & đóng đơn");
Shot("quyet_toan");
var st = x.Issue.Settlement(oid);
Note("Quyết toán: " + string.Join("; ", st.Select(s => $"{s.Place}/{s.Material} {s.Conclusion} {Ui.N(s.Balance)}")));
Click("Đóng đơn");
var closed = x.Q.Orders(status: null).Single().Status == "CLOSED";
Ok(closed, "đóng đơn");
Ok(x.Q.Audit().Any(a => a.Action == "Đóng đơn – kho thành phẩm còn hàng"), "đóng đơn khi kho thành phẩm còn hàng chưa xuất: hỏi quản lý duyệt (lý do + PIN), ghi nhật ký");
if (!closed) Note("Lý do không đóng: " + (Dialog.LastMessage ?? w.StatusText));
if (!closed)
{
    Step("13b. Trả phần dư từ Cân đối tổ rồi đóng đơn");
    Go("Cân đối tổ");
    while (All<Button>().Any(b => (b.Content as string) == "Trả hết phần dư")) Click("Trả hết phần dư");
    Go("Quyết toán & đóng đơn"); Click("Đóng đơn");
    Ok(x.Q.Orders(status: null).Single().Status == "CLOSED", "đóng đơn sau khi trả dư");
}
Go("Đơn hàng"); actions++; All<CheckBox>().First(c => (c.Content as string) == "Chỉ đơn đang mở").IsChecked = false; Pump();
actions++; All<DataGrid>().First().SelectedIndex = 0; Pump();
Shot("don_hang_7_chang");
Ok(x.Flow.Stages(oid).All(st => st.State == "done"), "7 chặng của đơn đều hoàn tất");
Go("Việc cần làm"); Shot("viec_can_lam_cuoi");
File.WriteAllBytes(Path.Combine(extDir, "QuanLyNPL_2026-01-01_0800.db.tmp-shm"), new byte[8]);   // tệp phụ bản cũ để lại
Go("Sao lưu / Phục hồi"); Click("Sao lưu ra ngoài ngay");
Ok(Directory.GetFiles(extDir).All(f => f.EndsWith(".db")), "sao lưu ra ngoài: chỉ có tệp .db, không còn tệp phụ -wal / -shm");
Ok(Directory.GetFiles(extDir, "QuanLyNPL_*.db").Length == 1 && x.Company.ExternalBackupAt is not null, "sao lưu ra ngoài (USB) một nút bấm");
{
    var left = x.Flow.Todos();
    var rest = left.Where(t => t.Group != WorkflowService.IdleGroup).ToList();
    Ok(rest.Count == 0, "không còn việc tồn đọng" + (rest.Count > 0 ? ": " + string.Join(" | ", rest.Select(t => t.Title)) : ""));
    // đơn đã đóng, kho còn NPL thừa của khách → nhắc trả khách / giữ cho đơn sau (bước 16b trả hết)
    Ok(left.Any(t => t.Group == WorkflowService.IdleGroup && t.Target == "stock"), "nhắc NPL tồn vượt nhu cầu đơn đang mở (đơn đã đóng, kho còn NPL thừa của khách)");
}

// ---------------- 14. Báo cáo ----------------
Step("14. Báo cáo cuối kỳ");
Go("Nhập – xuất – tồn"); Shot("bao_cao_nxt");
Go("Thẻ kho"); Pick(ComboWith("AP-VC"), "AP-VC"); Shot("the_kho_vai_chinh");
Go("Tiến độ cấp phát theo size"); Shot("tien_do_cap");
Go("Nhật ký thay đổi"); Shot("nhat_ky");
Note($"Nhật ký ghi {x.Q.Audit().Count} sự kiện");
// ---------------- 15. Đơn lặp lại: hệ thống đã nhớ hồ sơ từng tổ ----------------
Step("15. Đơn thứ hai cùng mã hàng (đơn thường ngày, đã có hồ sơ tổ)");
Go("Đơn hàng");
sb = All<TextBox>().Where(t => t.Watermark == "0").ToList();
TypeBox(sb[0], "20"); TypeBox(sb[1], "30"); TypeBox(sb[2], "30"); TypeBox(sb[3], "20");
Click("Lưu đơn");
var o2 = x.Q.Orders().Single(o => o.Status == "OPEN");
Go("Phiếu nhập");
Qty(("AP-VC", "300"), ("AP-VL", "50"), ("AP-CHI", "6"), ("AP-NUT", "800"), ("AP-NHAN", "200"), ("AP-TUI", "100"));
Click("Xác nhận nhập");
Go("Cấp phát cho tổ");
foreach (var pl in new[] { "CAT", "MAY1", "MAY2", "HT" }) { Pick(Place(pl), pl); Click("Cấp ngay"); }
Ok(x.Q.Docs("OUT", o2.Id).Count(d => d.Status == "CONFIRMED") == 4, "4 tổ: mỗi tổ 2 thao tác (chọn tổ → Cấp ngay), loại BOM / chủng loại tự theo hồ sơ");
Go("Quyết toán & đóng đơn"); Click("Đóng đơn");
Ok(x.Q.Orders(status: null).First(o => o.Id == o2.Id).Status == "CLOSED", "đóng đơn thứ hai");
Step("16. Tra cứu");
Go("Tra cứu nhanh"); TypeBox(All<TextBox>().First(t => t.Watermark?.StartsWith("Số đơn") == true), "PX-0001");
Ok(Shows("PX-0001"), "tra cứu nhanh số phiếu PX-0001"); Shot("tra_cuu_nhanh");
// ---------------- 16b. Xuất khác ----------------
Step("16b. Cuối mùa: trả NPL thừa cho khách hàng (Xuất khác)");
var apId = x.Q.Customers().First(k => k.Code == "AP").Id;
var leftBefore = x.Q.Materials(apId).Where(m => m.CustomerId == apId).Sum(m => x.Stock.OnHand(m.Code));
Go("Xuất khác");
Pick(ComboWith("AP –"), "AP –");
Ok(ComboWith("Trả khách hàng").SelectedItem?.ToString() == "Trả khách hàng", "mặc định loại xuất: Trả khách hàng");
Click("Nạp toàn bộ tồn khả dụng của khách hàng");
// gõ nhầm ngày chứng từ (sau hôm nay): báo lỗi, KHÔNG để lại phiếu nháp ghi dở (lưu lại lần sau không ra phiếu thứ hai)
var draftsBefore = x.Q.Docs("OUT").Count(d => d.Status == "DRAFT");
All<CalendarDatePicker>().First().SelectedDate = DateTime.Today.AddDays(1); Pump();
Click("Lưu nháp");
Ok(x.Q.Docs("OUT").Count(d => d.Status == "DRAFT") == draftsBefore, "xuất khác: ngày chứng từ sai → báo lỗi, không tạo phiếu nháp dở");
All<CalendarDatePicker>().First().SelectedDate = DateTime.Today; Pump();
Shot("xuat_khac_tra_khach");
Click("Xác nhận xuất");
Ok(x.Q.Docs("OUT").Count(d => d.Status == "DRAFT") == draftsBefore, "xuất khác: sửa ngày rồi xác nhận – không còn phiếu nháp thừa");
var xk = x.Q.Docs("OUT").FirstOrDefault(d => d.SubKind == "TRA_KH" && d.Status == "CONFIRMED");
Ok(leftBefore > 0 && xk is not null && x.Q.Materials(apId).Where(m => m.CustomerId == apId).All(m => x.Stock.OnHand(m.Code) == 0),
    $"trả khách toàn bộ tồn còn lại ({Ui.N(leftBefore)}) bằng một phiếu xuất khác");
var nxt = x.Reports.InOutStock(new ReportFilter(DateTime.Today, DateTime.Today, CustomerId: apId));
Ok(!x.Flow.Todos().Any(t => t.Group == WorkflowService.IdleGroup && t.Title.StartsWith(x.Q.Customers().First(k => k.Id == apId).Code + ":")), "trả hết NPL thừa cho khách → hết nhắc tồn vượt nhu cầu");
Ok(nxt.Headers[8] == "Xuất khác" && nxt.Rows.Sum(r => (decimal)r[8]!) == leftBefore, "báo cáo Nhập – xuất – tồn: cột Xuất khác tách khỏi xuất cấp phát");
// ---------------- 16c. Khóa sổ & kiểm tra dữ liệu ----------------
Step("16c. Kiểm tra toàn vẹn dữ liệu và khóa sổ kỳ trước");
Go("Khóa sổ & kiểm tra dữ liệu");
Click("Chạy kiểm tra ngay");
Ok(IntegrityService.LastResult is { } ir0 && ir0.All(i => i.Level != "Lỗi"), "kiểm tra toàn vẹn sau cả quy trình: không có lỗi số liệu" + (IntegrityService.LastResult is { Count: > 0 } ir1 ? " (" + string.Join("; ", ir1.Select(i => i.Message).Take(3)) + ")" : ""));
Type("Lý do (vd. chốt số liệu tháng 11/2026)", "Chốt số liệu kỳ trước");
Click("Khóa sổ…");
Ok(new PeriodLockService(x.C).LockedUntil() is DateTime lkd && lkd < DateTime.Today, "khóa sổ đến cuối kỳ trước (PIN quản lý)");
Shot("khoa_so_kiem_tra");
// ---------------- T. Tình huống xưởng may thực tế (đơn thứ ba) ----------------
// cấp lẻ size theo đợt cắt, cấp vượt có lý do, giao gia công rồi thu hồi việc về kho cho chuyền nội bộ, trả NPL thiếu,
// nộp thành phẩm lệch (thiếu / vượt), giao hàng theo thùng từng đợt, quyết toán.
TextBox CellBox(string v, string s) => All<TextBox>().First(t => t.Classes.Contains("cell-input") && t.Tag as string == $"{v}|{s}");
decimal CellRemain(long o, string type, string v, string s) => x.Issue.CellCapacity(o, new[] { type }).Cells.First(c => c.Variant == v && c.Size == s).Remaining;
Step("T1. Thiết lập tình huống: xưởng gia công, đơn 100 bộ chia 2 đợt giao, nhập NPL");
Go("Nơi xuất / Nơi nhận");
Type("Mã", "GC"); Type("Tên", "Xưởng gia công Minh Anh"); Pick(ComboWith("May (chuyền"), "Gia công (xưởng ngoài)"); Click("Lưu");
Ok(x.Q.Places().Any(p => p.Code == "GC"), "khai báo nơi nhận gia công bên ngoài");
Go("Đơn hàng");
sb = All<TextBox>().Where(t => t.Watermark == "0").ToList();
TypeBox(sb[0], "20"); TypeBox(sb[1], "30"); TypeBox(sb[2], "30"); TypeBox(sb[3], "20");
Click("Lưu đơn");
var o3 = x.Q.Orders().Single(o => o.Status == "OPEN");
Ok(o3.TotalSets == 100, "đơn thứ ba 100 bộ (S 20 · M 30 · L 30 · XL 20)");
OrderScreen.OpenDetail(o3.Id); Pump();
actions++; All<CalendarDatePicker>().First(d => d.Classes.Contains("dlv-date")).SelectedDate = DateTime.Today.AddDays(7); Pump();
TypeBox(All<TextBox>().First(t => t.Classes.Contains("dlv-q") && t.Tag as string == "S"), "20");
TypeBox(All<TextBox>().First(t => t.Classes.Contains("dlv-q") && t.Tag as string == "M"), "30");
Click("Thêm đợt giao");
Ok(x.Dlv.Status(o3.Id).Count == 2 && x.Dlv.Status(o3.Id)[0].Plan.Total == 50, "lịch giao 2 đợt: đợt 1 (S, M) 50 bộ, đợt cuối phần còn lại 50 bộ");
Go("Phiếu nhập");
Qty(("AP-VC", "300"), ("AP-VL", "60"), ("AP-CHI", "8"), ("AP-NUT", "800"), ("AP-NHAN", "250"), ("AP-TUI", "120"));
Click("Xác nhận nhập");
Ok(x.Stock.OnHand("AP-NUT") == 800, "nhập NPL cho đơn thứ ba");

Step("T2. Cắt theo đợt: đợt 1 chỉ size S, M; đợt 2 size L, XL (cắt dư 2 áo L có lý do + PIN)");
Go("Cấp phát cho tổ");
Pick(Place("CAT"), "CAT");
Click("Xóa số lượng");
Pick(ComboWith("Điền size"), "Điền size S");
Pick(ComboWith("Điền size"), "Điền size M");
Ok(CellBox("AO", "S").Text == "20" && CellBox("QUAN", "M").Text == "30" && string.IsNullOrWhiteSpace(CellBox("AO", "L").Text), "điền nhanh theo size: chỉ ô S, M có số; ô L, XL trống");
Shot("t_cap_le_size");
Click("Cấp ngay");
var cut1 = x.Q.Docs("OUT", o3.Id).FirstOrDefault(d => d.IssuePlace == "Nhà cắt" && d.Status == "CONFIRMED");
Ok(cut1 is not null && CellRemain(o3.Id, IssueScopes.ToCat, "AO", "S") == 0 && CellRemain(o3.Id, IssueScopes.ToCat, "AO", "L") == 30, "đợt cắt 1 (S, M): ô S, M hết phần còn lại, ô L còn 30");
var vcCut1 = x.Q.DocLines(cut1!.Id).First(l => l.Material == "AP-VC").Qty;
Ok(vcCut1 == 1.35m * 50 + 1.1m * 50, $"NPL đợt 1 chỉ theo size S, M: vải chính {Ui.N(vcCut1)} m (= 1,35 × 50 + 1,1 × 50)");
Pick(Place("CAT"), "CAT");
Ok(string.IsNullOrWhiteSpace(CellBox("AO", "S").Text) && CellBox("AO", "L").Text == "30" && CellBox("QUAN", "XL").Text == "20", "chọn lại nhà cắt: lưới tự điền đúng phần còn lại (L, XL), không điền lại S, M đã cấp");
TypeBox(CellBox("AO", "L"), "32");
Ok(w.GetTexts().Any(t => t.Contains("vượt +2")), "gõ 32 áo L (còn 30): ô báo \"vượt +2\"");
Shot("t_cap_vuot_o");
Click("Cấp ngay");
var cut2 = x.Q.Docs("OUT", o3.Id).Where(d => d.IssuePlace == "Nhà cắt" && d.Status == "CONFIRMED").OrderBy(d => d.Id).Last();
Ok(cut2.Id != cut1.Id && x.Q.Audit().Any(a => a.Action == "Cấp vượt đơn" && a.Ref == cut2.DocNo && a.Reason == "Kiểm thử tự động"),
   "cấp vượt ô: hỏi lý do + PIN quản lý, ghi nhật ký lý do");
Ok(CellRemain(o3.Id, IssueScopes.ToCat, "AO", "L") == -2, "lũy kế cắt áo L = 32 / đơn 30 (vượt 2, có duyệt)");

Step("T3. Giao gia công quần, chuyền nội bộ làm áo");
Go("Cấp phát cho tổ");
Pick(Place("GC"), "GC"); Check("Tổ cắt", false); Check("Sản xuất", true);
FillVariant("QUAN");
Click("Cấp ngay");
var gcDoc = x.Q.Docs("OUT", o3.Id).FirstOrDefault(d => d.IssuePlace == "Xưởng gia công Minh Anh" && d.Status == "CONFIRMED");
Ok(gcDoc is not null && CellRemain(o3.Id, IssueScopes.SanXuat, "QUAN", "L") == 0, "cấp BOM Sản xuất 100 quần cho xưởng gia công");
Pick(Place("MAY1"), "MAY1");
Click("Cấp ngay");
Ok(x.Q.Docs("OUT", o3.Id).Count(d => d.IssuePlace == "Tổ may 1" && d.Status == "CONFIRMED") == 1, "tổ may 1: chọn tổ → Cấp ngay (hồ sơ: BOM Sản xuất, áo)");

Step("T4. Gia công chậm: thu hồi 30 quần size L về kho, trả thiếu 2 nút, cấp lại cho tổ may 2");
Go(ReturnScreen.TabThuHoi);
var gcId = gcDoc!.IssuePlaceId!.Value;
var recCb = All<ComboBox>().Last(cb => cb.Items.Cast<object>().Any(o => o.ToString() == "Xưởng gia công Minh Anh"));
Pick(recCb, "Xưởng gia công Minh Anh");
Ok(x.Issue.RecallCapacity(o3.Id, gcId).Cells.GetValueOrDefault(("QUAN", "L")) == 30, "ô quần L hiện còn thu hồi được 30");
TypeBox(All<TextBox>().Last(t => t.Classes.Contains("cell-input") && t.Tag as string == "QUAN|L"), "30");
TypeBox(Box("vd. Gia công chậm, chuyển chuyền nội bộ"), "Gia công chậm tiến độ, chuyển chuyền nội bộ");
ShotAt(All<TextBox>().Last(t => t.Classes.Contains("cell-input")), "t_thu_hoi_viec");
Click("Tạo phiếu thu hồi nháp");
Shot("t_thu_hoi_nhap");
var rec = x.Q.Docs(null, o3.Id).FirstOrDefault(d => d.Type == "RETURN" && d.Status == "DRAFT");
Ok(rec is not null && x.Q.DocLines(rec.Id).First(l => l.Material == "AP-NUT").Qty == 30, "phiếu thu hồi nháp: NPL điền sẵn theo định mức (30 quần × 1 nút = 30 nút)");
Ok(CellRemain(o3.Id, IssueScopes.SanXuat, "QUAN", "L") == 0, "phiếu thu hồi còn NHÁP: đơn chưa có lại phần thu hồi (chưa cấp lại được)");
TypeBox(All<TextBox>().Where(t => t.Classes.Contains("recall-actual")).ElementAt(x.Q.DocLines(rec!.Id).FindIndex(l => l.Material == "AP-NUT")), "28");
Click("Xác nhận");
var gcNut = x.Issue.Settlement(o3.Id).First(s => s.PlaceId == gcId && s.Material == "AP-NUT");
Ok(x.Q.Docs(null, o3.Id).First(d => d.Id == rec.Id).Status == "CONFIRMED" && gcNut.Due == 2, $"xác nhận thu hồi, trả thiếu 2 nút → xưởng gia công còn DƯ {Ui.N(gcNut.Due)} nút phải trả tiếp");
Ok(CellRemain(o3.Id, IssueScopes.SanXuat, "QUAN", "L") == 30, "sau thu hồi: đơn có lại 30 quần L để cấp");
using (var fs = File.Create(Path.Combine(outDir, "phieu_thu_hoi_viec.pdf"))) VoucherPdf.Generate(x.C, rec.Id, fs); log.Add("- In phiếu: phieu_thu_hoi_viec.pdf");
Shot("t_sau_thu_hoi");
Go("Cấp phát cho tổ");
Pick(Place("MAY2"), "MAY2");
Ok(CellBox("QUAN", "L").Text == "30" && string.IsNullOrWhiteSpace(CellBox("QUAN", "S").Text), "chọn tổ may 2: lưới tự điền đúng 30 quần L vừa thu hồi");
Click("Cấp ngay");
Ok(CellRemain(o3.Id, IssueScopes.SanXuat, "QUAN", "L") == 0 && x.Q.Docs("OUT", o3.Id).Any(d => d.IssuePlace == "Tổ may 2" && d.Status == "CONFIRMED"), "cấp lại 30 quần L cho tổ may 2 (qua kho, không chuyển thẳng)");
ReturnScreen.OpenDoc(rec.Id); Pump();
Click("Hủy phiếu đã xác nhận…"); actions--;
Ok(x.Q.Docs(null, o3.Id).First(d => d.Id == rec.Id).CancelledBy is null && ((Dialog.LastMessage ?? "") + w.StatusText).Contains("đã được cấp lại"),
   "thủ kho bấm hủy phiếu thu hồi sau khi đã cấp lại cho tổ may 2: bị chặn, báo rõ phải hủy phiếu cấp lại trước");
OrderScreen.OpenDetail(o3.Id); Pump(); actions++; Shot("t_chi_tiet_don_sau_thu_hoi");
Click("Đã cấp Sản xuất"); actions--;
ShotAt(All<Button>().Last(b => (b.Content as string) == "Đã xuất"), "t_chi_tiet_don_tien_do_o");
Go("Cân đối tổ");
Ok(Shows("Xưởng gia công Minh Anh"), "cân đối tổ hiện xưởng gia công còn dư nút");
Shot("t_can_doi_gc_du");
Click("Trả hết phần dư", NthFor("Xưởng gia công Minh Anh", "Trả hết phần dư"));
Ok(x.Issue.Settlement(o3.Id).Where(s => s.PlaceId == gcId).All(s => s.Due == 0), "xưởng gia công trả nốt phần dư: cân đối");

Step("T5. Nộp thành phẩm lệch: tổ may 1 nộp thiếu 2 áo M, xưởng gia công nộp vượt 1 quần S (lý do + PIN)");
Go("Nhập thành phẩm");
var fgPlace = ComboWith("Tổ may 1");
Pick(fgPlace, "Tổ may 1");
Click("Điền đủ phần còn lại");
var fgCells = All<TextBox>().Where(t => t.Watermark == "0" && t.Width == 84).ToList();
Ok(fgCells.Count == 4, "tổ may 1: chỉ ô áo S/M/L/XL nhập được (theo NPL đã cấp)");
TypeBox(fgCells[1], "28");
Click("Nhập kho");
var may1Id = x.Q.Places().First(p => p.Code == "MAY1").Id;
Ok(x.Fg.ReceiptCells(o3.Id, may1Id).First(c => c.Variant == "AO" && c.Size == "M").Remaining == 2, "nộp thiếu 2 áo M: còn phải nộp 2 (hiện ở ô)");
Pick(ComboWith("Xưởng gia công Minh Anh"), "Xưởng gia công Minh Anh");
Ok(x.Fg.ReceiptCells(o3.Id, gcId).Where(c => c.Variant == "QUAN").Sum(c => c.Issued) == 70, "xưởng gia công: số phải nộp giảm còn 70 quần sau thu hồi");
Click("Điền đủ phần còn lại");
fgCells = All<TextBox>().Where(t => t.Watermark == "0" && t.Width == 84).ToList();
TypeBox(fgCells[0], "21");
Click("Nhập kho");
Ok(x.Fg.Docs(o3.Id, "IN").Any(d => d.Place == "Xưởng gia công Minh Anh") && (Dialog.LastMessage ?? "").Contains("Vẫn nhập"), "nộp vượt 1 quần S: hỏi lý do + PIN, nhập được");
Ok(GridHas("Nhập vượt số NPL đã cấp: Kiểm thử tự động"), "danh sách phiếu nhập thành phẩm hiện lý do nhập vượt của phiếu");
Ok(Ui.Sel<long?>(ComboWith("Tổ may 2")) is long nowAt && nowAt != gcId && x.Fg.ReceiptCells(o3.Id, nowAt).Any(c => c.Remaining > 0), "nơi giao vừa nộp đủ: ô nơi xuất tự chuyển sang nơi còn phải nộp");
Pick(ComboWith("Tổ may 2"), "Tổ may 2"); Click("Điền đủ phần còn lại"); Click("Nhập kho");
var st3 = x.Fg.SizeStock(o3.Id);
Ok(st3.First(z => z.Size == "S").Synced == 20 && st3.First(z => z.Size == "M").Synced == 28 && st3.First(z => z.Size == "L").Synced == 30,
   "tồn đồng bộ: S 20 (quần dư 1 không thành bộ), M 28 (thiếu 2 áo), L 30 – " + string.Join(", ", st3.Select(z => $"{z.Size}: {Ui.N(z.Synced)}")));
Shot("t_nhap_tp_lech");

Step("T6. Đóng thùng 10 bộ/thùng, xuất đợt 1 rồi đợt 2");
Go("Đóng thùng / kiện");
foreach (var (sz, n) in new[] { ("S", "2"), ("M", "2") })
{
    TypeBox(All<TextBox>().First(t => t.Classes.Contains("plan-pp") && (string?)t.Tag == sz), "10");
    TypeBox(All<TextBox>().First(t => t.Classes.Contains("plan-count") && (string?)t.Tag == sz), n);
}
Click("Đóng thùng");
var packs3 = x.Fg.Packs(o3.Id);
Ok(packs3.Count(p => p.PackedAt is not null) == 4, "đóng 4 thùng (S 2 × 10, M 2 × 10) – " + string.Join("; ", packs3.Select(p => $"{p.No}:{p.SizesText}")));
Shot("t_dong_thung");
Go("Xuất thành phẩm");
Ok(Shows("Đợt 1"), "phiếu xuất tự chọn đợt giao sớm nhất còn thiếu (Đợt 1)");
TypeBox(All<TextBox>().First(t => t.Classes.Contains("fg-nums")), "1-4");
Click("Xuất kho");
var dl1 = x.Dlv.Status(o3.Id);
Ok(dl1[0].ShippedTotal == 40 && dl1[0].Left == 10, $"xuất thùng 1-4 (40 bộ) trừ vào đợt 1: còn {Ui.N(dl1[0].Left)} bộ");
Shot("t_xuat_dot_1");
Go("Đóng thùng / kiện");
foreach (var (sz, n) in new[] { ("L", "3"), ("XL", "2") })
{
    TypeBox(All<TextBox>().First(t => t.Classes.Contains("plan-pp") && (string?)t.Tag == sz), "10");
    TypeBox(All<TextBox>().First(t => t.Classes.Contains("plan-count") && (string?)t.Tag == sz), n);
}
Click("Đóng thùng");
Go("Xuất thành phẩm");
TypeBox(All<TextBox>().First(t => t.Classes.Contains("fg-nums")), "5-9");
Click("Xuất kho");
var dl2 = x.Dlv.Status(o3.Id);
Ok(x.Fg.Docs(o3.Id, "OUT").Count == 2 && dl2.Sum(s => s.ShippedTotal) == 90, $"xuất đợt 2 thùng 5-9 (50 bộ): cả đơn đã giao {Ui.N(dl2.Sum(s => s.ShippedTotal))} / 100 bộ – " + string.Join("; ", dl2.Select(s => $"{s.Plan.Label}: {Ui.N(s.ShippedTotal)}/{Ui.N(s.Plan.Total)}")));
Go("Tiến độ đóng gói"); Shot("t_tien_do_dong_goi");

Step("T7. Quyết toán đơn thứ ba");
Go("Quyết toán & đóng đơn"); Shot("t_quyet_toan");
{   // quyết toán theo tổ: cột Kết luận, Định mức × SL đã làm, Hao hụt thực tế phải thấy ngay ở 1366 px (không phải cuộn ngang)
    var dg = All<DataGrid>().First(g => g.Columns.Count >= 10);
    var hdrs = All<DataGridColumnHeader>().Where(h => Avalonia.VisualTree.VisualExtensions.GetVisualAncestors(h).Contains(dg)).ToList();
    var hidden = new[] { "Kết luận", "Định mức × SL đã làm", "Hao hụt thực tế", "Số dư" }.Where(n =>
        hdrs.FirstOrDefault(h => h.GetTexts().Contains(n)) is not { } h || h.TranslatePoint(new Point(h.Bounds.Width, 0), dg)!.Value.X > dg.Bounds.Width + 1).ToList();
    Ok(hidden.Count == 0, "quyết toán: cột kết quả hiện đủ trong màn 1366 px, không cuộn ngang" + (hidden.Count > 0 ? " – khuất: " + string.Join(", ", hidden) : ""));
    // banner còn dòng "Chưa cấp" thì không được là thông báo xanh "đã xong"
    var ban = All<TextBlock>().FirstOrDefault(t => (t.Text ?? "").StartsWith("Chưa cấp") && t.Parent is DockPanel)?.Parent as DockPanel;
    var mark = (ban?.Children.OfType<Border>().FirstOrDefault()?.Child as TextBlock)?.Text;
    Ok(mark is not null && mark != "✓", $"quyết toán: còn phần chưa cấp → thông báo cảnh báo, không phải dấu ✓ xanh (dấu: {mark})");
}
var set3 = x.Issue.Settlement(o3.Id);
Note("Quyết toán: " + string.Join("; ", set3.Where(s => s.Due != 0).Select(s => $"{s.Place}/{s.Material} {s.Conclusion} {Ui.N(s.Due)}")));
Ok(set3.Where(s => s.PlaceId == gcId).All(s => s.Due == 0), "quyết toán: xưởng gia công cân đối sau thu hồi + trả dư");
Go("Việc cần làm"); Shot("t_viec_can_lam");
Go("Quyết toán & đóng đơn"); Click("Đóng đơn");
Ok(x.Q.Orders(status: null).First(o => o.Id == o3.Id).Status == "CLOSED", "đóng đơn thứ ba (còn 8 bộ M + quần lẻ trong kho TP, chưa cấp NPL đóng gói: hỏi xác nhận / lý do + PIN)" + (x.Q.Orders(status: null).First(o => o.Id == o3.Id).Status == "CLOSED" ? "" : " – " + (Dialog.LastMessage ?? w.StatusText)));
// ---------------- 16d. Quyết toán nhà cắt, báo cáo theo tổ, bảng NPL cho khách (mục 79) ----------------
Step("16d. Nhà cắt nhận nguyên cây → trả về kho → duyệt hao hụt → đóng đơn; báo cáo theo tổ; bảng NPL cho khách hàng");
{
    var o79 = x.Orders.CreateOrder(x.Q.Products().First(p => p.Code == "AP-BL01").Id, "DH-79", DateTime.Today, new[] { new QuanLyNPL.Core.OrderLine("M", 20) });
    var o79b = x.Orders.CreateOrder(x.Q.Products().First(p => p.Code == "AP-BL01").Id, "DH-79B", DateTime.Today, new[] { new QuanLyNPL.Core.OrderLine("M", 5) });
    Go("Phiếu nhập"); Pick(All<ComboBox>().First(cb => cb.Classes.Contains("rc-order")), "DH-79 ");
    Qty(("AP-VC", "100"), ("AP-VL", "20")); Shot("79_phieu_nhap_ghi_so_don"); Click("Xác nhận nhập");
    Ok(x.Q.Docs("IN").First() is { OrderNo: "DH-79", Status: "CONFIRMED" }, "phiếu nhập ghi số đơn (không bắt buộc)");
    Go("Phiếu nhập"); Ok(All<ComboBox>().First(cb => cb.Classes.Contains("rc-order")).SelectedItem?.ToString()?.StartsWith("(nhập chung") == true, "phiếu nhập mới: mặc định nhập chung");
    w.Open("Cấp phát cho tổ", new IssueScreen(o79)); Pump();
    Pick(Place("CAT"), "CAT"); Check("Tổ cắt", true);
    Ok(All<Button>().First(b => (b.Content as string) == "Lập phiếu nháp").Classes.Contains("primary") && !All<Button>().First(b => (b.Content as string) == "Cấp ngay").Classes.Contains("primary"), "cấp phát: nút chính là Lập phiếu nháp");
    Shot("79_cap_phat_nut_chinh");
    Click("Lập phiếu nháp");
    var a79 = All<TextBox>().Where(t => t.Classes.Contains("issue-actual")).ToList(); TypeBox(a79[0], "55"); TypeBox(a79[1], "8");   // cần 49 m, cấp nguyên cây 55
    Click("Xác nhận xuất");
    Ok(Dialog.LastMessage?.Contains("Phần vượt ghi là DƯ") == true && x.Issue.Settlement(o79).Any(s => s.Material == "AP-VC" && s.Due == 6m && s.Loss == 0), "cấp nguyên cây: phần vượt ghi dư của nhà cắt, không hỏi dư / hao hụt");
    var cat79 = x.Issue.Settlement(o79).First().PlaceId!.Value;
    x.Stock.Confirm(x.Issue.CreateReturn(o79, cat79, x.Q.NextNo("PT"), new[] { ("AP-VC", 4.5m) }));   // nhà cắt trả vải còn dùng được
    w.Open("Quyết toán & đóng đơn", new SettleScreen(o79)); Pump(); Shot("79_quyet_toan_nha_cat");
    Ok(GridHas("1,5"), "quyết toán nhà cắt như sản xuất: hao hụt thực tế 1,5 m");
    Click("Duyệt hao hụt…");
    Ok(x.Issue.Settlement(o79).All(s => s.Due == 0) && Shows("Hao hụt đã duyệt"), "duyệt phần không trả lại được (lý do + PIN): nhà cắt cân đối");
    { var h0 = w.Height; w.Height = 1300; Pump(); Shot("79_da_duyet_hao_hut"); w.Height = h0; Pump(); }
    x.Issue.IssueNowCells(o79b, cat79, new[] { IssueScopes.ToCat }, new[] { new IssueCell("AO", "M", 5) }, null, x.Q.NextNo("PX"), null, null);
    Go("Báo cáo theo tổ"); Pick(ComboWith("CAT"), "CAT");
    Ok(GridHas("DH-79") && GridHas("DH-79B") && GridHas("Kiểm thử tự động"), "báo cáo theo tổ: nhiều đơn, có lý do hao hụt"); Shot("79_bao_cao_theo_to");
    Check("Gộp các đơn", true); Shot("79_bao_cao_theo_to_gop");
    Go("Bảng NPL cho khách hàng");
    Ok(Shows("Tích chọn ít nhất một đơn"), "bảng cho khách: chưa chọn đơn thì nhắc chọn");
    void PickOrder(long id) { actions++; All<CheckBox>().First(cb => cb.Classes.Contains("pick-order") && cb.Tag is long t && t == id).IsChecked = true; Pump(); }
    PickOrder(o79); Shot("79_bang_khach_mot_don");
    PickOrder(o79b); Shot("79_bang_khach_nhieu_don");
    var ct = x.Reports.CustomerTable(x.Q.Orders(status: null).First(o => o.Id == o79).CustomerId, new[] { o79, o79b });
    Ok(ct.Rows.All(r => (decimal)ct.Val(r, "Đã nhận")! == (decimal)ct.Val(r, "Đã dùng")! + (decimal)ct.Val(r, "Còn lại")!), "bảng cho khách: Đã nhận = Đã dùng + Còn lại ở mọi mã");
    using (var fs = File.Create(Path.Combine(outDir, "79_bang_khach.pdf"))) ReportExporter.ToPdf(Ui.Form(ct, null, ct.CustomerId), fs);
    x.Issue.CloseOrder(o79, allowShortage: true);
    Ok(x.Q.Orders(status: null).First(o => o.Id == o79).Status == "CLOSED", "đóng được đơn sau khi nhà cắt trả vải + duyệt hao hụt");
    Go("Khóa sổ & kiểm tra dữ liệu"); Click("Chạy kiểm tra ngay");
    Ok(IntegrityService.LastResult is { } ir79 && ir79.All(i => i.Level != "Lỗi"), "kiểm tra toàn vẹn sau duyệt hao hụt: không lỗi");
}
// ---------------- 17. Dọn dữ liệu chạy thử ----------------
Step("17. Xóa đơn hàng và dọn toàn bộ dữ liệu chạy thử");
var o2del = x.Q.Orders(status: null).First(o => o.Id != oid);
OrderScreen.OpenDetail(o2del.Id); Pump();
Click("Xóa đơn hàng…");
Ok(x.Q.Orders(status: null).All(o => o.Id != o2del.Id), "xóa đơn hàng đã có phiếu cấp (lý do + PIN, tự sao lưu)");
Ok(Directory.GetFiles(x.BackupDir, "TruocXoa_*.db").Length > 0, "có bản sao lưu trước khi xóa");
Go("Dọn dữ liệu");
var blocks = x.Delete.CustomerPurgeInfo(x.Q.Customers().Single().Id).Blocks;
Ok(blocks.Count == 0, "dọn khách hàng: không bị chặn" + (blocks.Count > 0 ? " – " + string.Join("; ", blocks) : ""));
Shot("don_du_lieu");
Click("Xóa toàn bộ dữ liệu của khách hàng…");
Ok(x.Q.Customers().Count == 0 && x.Q.Products().Count == 0 && x.Q.Materials().Count == 0 && x.Q.Orders(status: null).Count == 0 && x.Q.Docs().Count == 0 && x.Q.Counts().Count == 0,
   "dọn sạch: khách hàng, mã hàng, NPL, đơn, phiếu, kiểm kê");
Go("Lưới size");
x.Delete.DeleteGrid(x.Q.Grids().Single().Id);
Ok(x.Q.Grids().Count == 0, "sau đó xóa được lưới size");
End();
var orderSteps = tally.Where(t => t.step.Length > 1 && char.IsDigit(t.step[0]) && int.TryParse(t.step.Split('.')[0], out var n) && n >= 4 && n <= 13).ToList();
log.Add("\n## Tổng hợp số thao tác");
foreach (var t in tally) log.Add($"- {t.step}: {t.n}");
log.Add($"- **Đơn đầu tiên, nhiều ngoại lệ (bước 4–13): {orderSteps.Sum(t => t.n)} thao tác**");
log.Add($"- **Đơn thường ngày (bước 15: lập đơn, nhập NPL, cấp 4 tổ, đóng đơn): {tally.First(t => t.step.StartsWith("15.")).n} thao tác**");
Console.WriteLine($"TONG DON: {orderSteps.Sum(t => t.n)} / DON THUONG: {tally.First(t => t.step.StartsWith("15.")).n}");

var logs = Path.Combine(dataDir, "logs");
var appErrors = Directory.Exists(logs) ? Directory.GetFiles(logs).Select(File.ReadAllText).Where(t => t.Trim().Length > 0).ToList() : new List<string>();
foreach (var t in appErrors) { log.Add("\nLỖI ỨNG DỤNG:\n" + t); Console.WriteLine("LỖI ỨNG DỤNG (nhật ký): " + t.Split('\n')[0]); }
File.WriteAllText(Path.Combine(outDir, "nhat_ky_dung_thu.md"), "# Nhật ký dùng thử\n" + string.Join("\n", log));
Console.WriteLine($"XONG – {fails} bước KHÔNG ĐẠT, {appErrors.Count} tệp nhật ký lỗi");
return fails == 0 && appErrors.Count == 0 ? 0 : 1;

static void Pump() { for (var k = 0; k < 5; k++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); } }

static class Ext
{
    public static List<string> GetTexts(this Visual v) =>
        Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(v).OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
}
