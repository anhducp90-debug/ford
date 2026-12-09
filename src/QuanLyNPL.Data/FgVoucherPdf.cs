using Microsoft.Data.Sqlite;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace QuanLyNPL.Data;

/// <summary>Phiếu xuất / nhập thành phẩm ra PDF A4, tiếng Việt ("vi") hoặc tiếng Nga ("ru").</summary>
public static class FgVoucherPdf
{
    public const string Vi = "vi", Ru = "ru";

    static readonly Dictionary<string, (string vi, string ru)> T = new()
    {
        ["out"] = ("PHIẾU XUẤT KHO THÀNH PHẨM", "НАКЛАДНАЯ НА ОТГРУЗКУ ГОТОВОЙ ПРОДУКЦИИ"),
        ["in"] = ("PHIẾU NHẬP KHO THÀNH PHẨM", "НАКЛАДНАЯ НА ПРИЁМКУ ГОТОВОЙ ПРОДУКЦИИ"),
        ["no"] = ("Số", "№"),
        ["date"] = ("Ngày", "Дата"),
        ["cancelled"] = ("PHIẾU ĐÃ HỦY", "НАКЛАДНАЯ АННУЛИРОВАНА"),
        ["order"] = ("Đơn hàng:", "Заказ:"),
        ["product"] = ("Mã hàng:", "Артикул:"),
        ["to"] = ("Nơi nhận (khách hàng):", "Получатель (заказчик):"),
        ["from"] = ("Nơi giao:", "Сдал (участок):"),
        ["note"] = ("Ghi chú:", "Примечание:"),
        ["addr"] = ("Địa chỉ:", "Адрес:"),
        ["phone"] = ("Điện thoại:", "Телефон:"),
        ["reason"] = ("Lý do xuất lẻ:", "Причина отгрузки поштучно:"),
        ["stt"] = ("STT", "№ п/п"),
        ["kind"] = ("Loại", "Тара"),
        ["nums"] = ("Số thùng / kiện", "Номера мест"),
        ["spec"] = ("Size × số bộ mỗi thùng / kiện", "Размер × комплектов в месте"),
        ["count"] = ("Số thùng / kiện", "Кол-во мест"),
        ["sets"] = ("Tổng số bộ", "Всего комплектов"),
        ["loose"] = ("Bộ xuất lẻ (chưa đóng thùng)", "Комплекты без упаковки"),
        ["bysize"] = ("Tổng theo size", "Итого по размерам"),
        ["size"] = ("Size", "Размер"),
        ["total"] = ("Tổng cộng", "Итого"),
        ["variant"] = ("Chủng loại", "Изделие"),
        ["qty"] = ("Số lượng (chiếc)", "Количество (шт.)"),
        ["THUNG"] = ("Thùng", "Коробка"),
        ["KIEN"] = ("Kiện", "Тюк"),
        ["s1"] = ("Người lập phiếu", "Составил"),
        ["s2"] = ("Thủ kho", "Кладовщик"),
        ["s3"] = ("Người nhận hàng", "Получил"),
        ["s3in"] = ("Người giao hàng", "Сдал"),
        ["sign"] = ("(Ký, ghi rõ họ tên)", "(подпись, Ф.И.О.)"),
        ["summary"] = ("Tổng: {0} thùng/kiện, {1} bộ", "Итого: мест – {0}, комплектов – {1}"),
    };

    static string N(decimal d) => d.ToString("#,##0.####", new System.Globalization.NumberFormatInfo { NumberDecimalSeparator = ",", NumberGroupSeparator = "." });

    public static void Generate(SqliteConnection c, FinishedGoodsService fg, long docId, string lang, Stream output)
    {
        string L(string k) => lang == Ru ? T[k].ru : T[k].vi;
        var d = fg.Docs().FirstOrDefault(x => x.Id == docId) ?? throw new BusinessException("Phiếu không tồn tại.");
        var company = new CompanyInfo(c);
        var o = new Queries(c).Orders().First(x => x.Id == d.OrderId);
        var product = Db.Query(c, "SELECT p.code||' – '||p.name FROM product p WHERE p.id=$p", r => r.GetString(0), null, ("$p", o.ProductId)).FirstOrDefault() ?? o.ProductCode;
        var lines = fg.DocLines(docId);
        var partyContact = d.Type == "OUT" ? Contacts.OfCustomer(c, Db.Scalar(c, "SELECT customer_id FROM fg_doc WHERE id=$d", null, ("$d", docId)) as long? ?? fg.CustomerOf(d.OrderId))
                                           : Contacts.OfPlace(c, Db.Scalar(c, "SELECT place_id FROM fg_doc WHERE id=$d", null, ("$d", docId)) as long?);
        var sizeOrder = fg.Sizes(d.OrderId).Select((s, i) => (s.Size, i)).ToDictionary(x => x.Size, x => x.i);
        var packs = d.Type == "OUT" ? Db.Query(c, "SELECT id FROM fg_pack WHERE out_doc_id=$d", r => r.GetInt64(0), null, ("$d", docId)).ToHashSet() : new HashSet<long>();
        var shipped = fg.Packs(d.OrderId).Where(p => packs.Contains(p.Id)).ToList();
        // Nhóm thùng cùng loại + cùng quy cách size → một dòng, số thùng viết gọn dạng dãy
        var groups = shipped.GroupBy(p => (p.Kind, p.SizesText)).OrderByDescending(g => g.Key.Kind).ThenBy(g => g.Min(p => p.No)).ToList();
        var looseL = lines.Where(l => l.Variant == IssueScopes.SetObject).ToList();
        var bySize = shipped.SelectMany(p => p.Lines).Concat(looseL.Select(l => new FgSizeSets(l.Size, l.Qty)))
            .GroupBy(l => l.Size).OrderBy(g => sizeOrder.GetValueOrDefault(g.Key, 999)).Select(g => (g.Key, g.Sum(l => l.Sets))).ToList();

        QuestPDF.Settings.License = LicenseType.Community;
        QuestPDF.Settings.CheckIfAllTextGlyphsAreAvailable = false;
        Document.Create(doc => doc.Page(p =>
        {
            p.Size(PageSizes.A4); p.Margin(28); p.DefaultTextStyle(x => x.FontFamily("Arial").FontSize(10));
            p.Header().Row(r =>
            {
                r.RelativeItem().Column(col =>
                {
                    col.Item().Text(company.Name.Length > 0 ? company.Name : "—").Bold();
                    if (company.Address.Length > 0) col.Item().Text(company.Address);
                    if (company.Phone.Length > 0) col.Item().Text($"{L("phone")} {company.Phone}");
                });
                r.ConstantItem(170).AlignRight().Column(col =>
                {
                    col.Item().AlignRight().Text($"{L("no")}: {d.DocNo}").Bold();
                    col.Item().AlignRight().Text($"{L("date")}: {d.CreatedAt:dd.MM.yyyy}");
                    if (d.Cancelled) col.Item().AlignRight().Text(L("cancelled")).FontColor(Colors.Red.Medium).Bold();
                });
            });
            p.Content().PaddingTop(14).Column(col =>
            {
                col.Item().AlignCenter().Text(L(d.Type == "OUT" ? "out" : "in")).FontSize(15).Bold();
                col.Item().PaddingTop(10).Table(t =>
                {
                    t.ColumnsDefinition(cd => { cd.ConstantColumn(140); cd.RelativeColumn(); });
                    void Pair(string k, string? v) { if (string.IsNullOrWhiteSpace(v)) return; t.Cell().PaddingVertical(2).Text(k).FontColor(Colors.Grey.Darken2); t.Cell().PaddingVertical(2).Text(v).SemiBold(); }
                    Pair(L("order"), o.No);
                    Pair(L("product"), product);
                    Pair(L(d.Type == "OUT" ? "to" : "from"), d.Place);
                    Pair(L("addr"), partyContact.address ?? "…………………………………………");
                    Pair(L("phone"), partyContact.phone ?? "……………………");
                    Pair(L("note"), d.Note);
                    if (looseL.Count > 0) Pair(L("reason"), d.Reason);
                });
                IContainer Cell(TableDescriptor t) => t.Cell().Border(0.5f).BorderColor(Colors.Grey.Darken1).PaddingVertical(3).PaddingHorizontal(4).AlignMiddle();
                void Head(TableCellDescriptor h, string x) => h.Cell().Background(Colors.Grey.Lighten3).Border(0.5f).BorderColor(Colors.Grey.Darken1).Padding(3).AlignCenter().AlignMiddle().Text(x).Bold().FontSize(9);
                if (d.Type == "OUT")
                {
                    if (groups.Count > 0)
                        col.Item().PaddingTop(10).Table(t =>
                        {
                            t.ColumnsDefinition(cd => { cd.ConstantColumn(38); cd.ConstantColumn(60); cd.RelativeColumn(1.2f); cd.RelativeColumn(1.4f); cd.ConstantColumn(64); cd.ConstantColumn(70); });
                            t.Header(h => { Head(h, L("stt")); Head(h, L("kind")); Head(h, L("nums")); Head(h, L("spec")); Head(h, L("count")); Head(h, L("sets")); });
                            var i = 0;
                            foreach (var g in groups)
                            {
                                i++;
                                Cell(t).AlignCenter().Text(i.ToString());
                                Cell(t).Text(L(g.Key.Kind));
                                Cell(t).Text(FinishedGoodsService.Ranges(g.Select(p => p.No)));
                                Cell(t).Text(g.Key.SizesText);
                                Cell(t).AlignRight().Text(N(g.Count()));
                                Cell(t).AlignRight().Text(N(g.Sum(p => p.Sets))).Bold();
                            }
                        });
                    if (looseL.Count > 0)
                    {
                        col.Item().PaddingTop(8).Text(L("loose")).SemiBold();
                        col.Item().Text(string.Join(" · ", looseL.Select(l => $"{l.Size}: {N(l.Qty)}")));
                    }
                    col.Item().PaddingTop(10).Text(L("bysize")).SemiBold();
                    col.Item().Table(t =>
                    {
                        t.ColumnsDefinition(cd => { foreach (var _ in bySize) cd.RelativeColumn(); cd.RelativeColumn(); });
                        t.Header(h => { foreach (var (z, _) in bySize) Head(h, z); Head(h, L("total")); });
                        foreach (var (_, q) in bySize) Cell(t).AlignRight().Text(N(q));
                        Cell(t).AlignRight().Text(N(bySize.Sum(x => x.Item2))).Bold();
                    });
                    col.Item().PaddingTop(4).Text(string.Format(L("summary"), N(shipped.Count), N(bySize.Sum(x => x.Item2)))).Italic().FontSize(9);
                }
                else
                {
                    var names = fg.Variants(d.OrderId).ToDictionary(v => v.Code, v => v.Name);
                    col.Item().PaddingTop(10).Table(t =>
                    {
                        t.ColumnsDefinition(cd => { cd.ConstantColumn(30); cd.RelativeColumn(); cd.ConstantColumn(80); cd.ConstantColumn(90); });
                        t.Header(h => { Head(h, L("stt")); Head(h, L("variant")); Head(h, L("size")); Head(h, L("qty")); });
                        var i = 0;
                        foreach (var l in lines.OrderBy(l => l.Variant).ThenBy(l => sizeOrder.GetValueOrDefault(l.Size, 999)))
                        {
                            i++;
                            Cell(t).AlignCenter().Text(i.ToString());
                            Cell(t).Text($"{l.Variant} – {names.GetValueOrDefault(l.Variant, l.Variant)}");
                            Cell(t).AlignCenter().Text(l.Size);
                            Cell(t).AlignRight().Text(N(l.Qty)).Bold();
                        }
                        t.Cell().ColumnSpan(3).Border(0.5f).BorderColor(Colors.Grey.Darken1).Padding(3).AlignRight().Text(L("total")).Bold();
                        Cell(t).AlignRight().Text(N(lines.Sum(l => l.Qty))).Bold();
                    });
                }
                col.Item().PaddingTop(28).Row(r =>
                {
                    foreach (var who in new[] { L("s1"), d.Type == "OUT" ? L("s2") : L("s3in"), d.Type == "OUT" ? L("s3") : L("s2") })
                        r.RelativeItem().Column(cc =>
                        {
                            cc.Item().AlignCenter().Text(who).Bold();
                            cc.Item().AlignCenter().Text(L("sign")).Italic().FontSize(8.5f);
                        });
                });
            });
        })).GeneratePdf(output);
    }
}
