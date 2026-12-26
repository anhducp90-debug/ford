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
        ["cancelled"] = ("PHIẾU ĐÃ HỦY", "НАКЛАДНАЯ АННУЛИРОВАНА"),
        ["order"] = ("Đơn hàng", "Заказ"),
        ["product"] = ("Mã hàng", "Артикул"),
        ["to"] = ("Giao cho", "Получатель"),
        ["from"] = ("Người giao", "Сдал (участок)"),
        ["note"] = ("Ghi chú", "Примечание"),
        ["addr"] = ("Địa chỉ", "Адрес"),
        ["phone"] = ("Điện thoại", "Телефон"),
        ["reason"] = ("Lý do xuất lẻ", "Причина отгрузки поштучно"),
        ["inreason"] = ("Lý do", "Причина"),
        ["stt"] = ("STT", "№ п/п"),
        ["kind"] = ("Loại", "Тара"),
        ["nums"] = ("Thùng / kiện số", "Номера мест"),
        ["spec"] = ("Size × số bộ mỗi thùng / kiện", "Размер × комплектов в месте"),
        ["count"] = ("Số thùng / kiện", "Кол-во мест"),
        ["sets"] = ("Tổng số bộ", "Всего комплектов"),
        ["loose"] = ("Bộ lẻ (chưa đóng thùng)", "Комплекты без упаковки"),
        ["total"] = ("Tổng cộng", "Итого"),
        ["variant"] = ("Chủng loại", "Изделие"),
        ["THUNG"] = ("Thùng", "Коробка"),
        ["KIEN"] = ("Kiện", "Тюк"),
        ["summary"] = ("Tổng: {0} thùng/kiện, {1} bộ", "Итого: мест – {0}, комплектов – {1}"),
        ["delivery"] = ("Đợt giao", "Партия поставки"),
        ["packing"] = ("PACKING LIST – DANH SÁCH ĐÓNG GÓI", "УПАКОВОЧНЫЙ ЛИСТ"),
        ["customer"] = ("Khách hàng", "Заказчик"),
        ["due"] = ("Hạn giao:", "Срок поставки:"),
        ["shipdoc"] = ("Theo phiếu xuất:", "По накладной:"),
        ["ordered"] = ("Số bộ đơn:", "Комплектов по заказу:"),
        ["perpack"] = ("Bộ / thùng", "Компл. в месте"),
        ["packs"] = ("Số thùng / kiện", "Кол-во мест"),
        ["status"] = ("Phiếu xuất", "Накладная"),
        ["instock"] = ("Trong kho", "На складе"),
        ["outsub"] = ("Giao hàng cho khách", "Отгрузка заказчику"),
        ["insub"] = ("Sản phẩm may xong giao về kho", "Приёмка готовых изделий на склад"),
        ["store"] = ("Nhập vào kho", "Склад"),
        ["fgstore"] = ("Kho thành phẩm", "Склад готовой продукции"),
        ["in1"] = ("1. Số lượng nhập lần này (chiếc)", "1. Принято по этой накладной (шт.)"),
        ["in2"] = ("2. Tiến độ của đơn (chiếc)", "2. Выполнение заказа (шт.)"),
        ["out1"] = ("1. Hàng giao lần này", "1. Отгружено по этой накладной"),
        ["out2"] = ("2. Đối chiếu với đơn (bộ)", "2. Сверка с заказом (комплекты)"),
        ["ordered1"] = ("Đơn đặt", "По заказу"),
        ["before"] = ("Đã nhập trước", "Принято ранее"),
        ["now"] = ("Nhập lần này", "Принято сейчас"),
        ["left"] = ("Còn phải nhập", "Осталось принять"),
        ["over"] = ("0 (vượt {0})", "0 (сверх {0})"),
        ["shipbefore"] = ("Đã giao trước", "Отгружено ранее"),
        ["shipnow"] = ("Giao lần này", "Отгружено сейчас"),
        ["shipleft"] = ("Còn phải giao", "Осталось отгрузить"),
        ["shipsum"] = ("Cộng số bộ giao", "Итого комплектов"),
        ["sum"] = ("Cộng", "Итого"),
        ["nopacks"] = ("Chưa có thùng / kiện đã đóng.", "Нет упакованных мест."),
    };

    static string N(decimal d) => AuditLog.N(d);

    /// <summary>
    /// Packing list của đơn (mọi thùng / kiện đã đóng, kể cả đã xuất) hoặc của một phiếu xuất (<paramref name="docId"/>):
    /// mỗi dòng một nhóm thùng cùng loại + cùng quy cách, cột số bộ theo từng size; tổng theo size, tổng thùng / bộ; tiếng Việt hoặc tiếng Nga.
    /// </summary>
    public static void GeneratePacking(SqliteConnection c, FinishedGoodsService fg, long orderId, string lang, Stream output, long? docId = null)
    {
        string L(string k) => lang == Ru ? T[k].ru : T[k].vi;
        var company = new CompanyInfo(c);
        var printNo = PrintLog.Next(c, docId is null ? "PACKO" : "PACK", docId ?? orderId, "Packing list");
        var o = new Queries(c).Orders().FirstOrDefault(x => x.Id == orderId) ?? throw new BusinessException("Đơn hàng không tồn tại.");
        var product = Db.Query(c, "SELECT p.code||' – '||p.name FROM product p WHERE p.id=$p", r => r.GetString(0), null, ("$p", o.ProductId)).FirstOrDefault() ?? o.ProductCode;
        var custName = Db.Scalar(c, "SELECT code||' – '||name FROM customer WHERE id=$k", null, ("$k", o.CustomerId)) as string ?? o.CustomerCode;
        var contact = Contacts.OfCustomer(c, o.CustomerId);
        var doc = docId is long di ? fg.Docs(orderId, "OUT").FirstOrDefault(d => d.Id == di) ?? throw new BusinessException("Phiếu xuất không thuộc đơn.") : null;
        var packs = fg.Packs(orderId).Where(p => doc is null ? p.PackedAt is not null : p.OutDocNo == doc.DocNo).ToList();
        var sizeOrder = fg.Sizes(orderId).Select((s, i) => (s.Size, i)).ToDictionary(x => x.Size, x => x.i);
        var sizes = packs.SelectMany(p => p.Lines.Select(l => l.Size)).Distinct().OrderBy(z => sizeOrder.GetValueOrDefault(z, 999)).ToList();
        var groups = packs.GroupBy(p => (p.Kind, p.SizesText, Out: doc is null ? p.OutDocNo : null)).OrderByDescending(g => g.Key.Kind).ThenBy(g => g.Min(p => p.No)).ToList();
        var showOut = doc is null;

        QuestPDF.Settings.License = LicenseType.Community;
        QuestPDF.Settings.CheckIfAllTextGlyphsAreAvailable = false;
        Document.Create(d => d.Page(p =>
        {
            p.Size(sizes.Count > 7 ? PageSizes.A4.Landscape() : PageSizes.A4); p.Margin(28); p.DefaultTextStyle(x => x.FontFamily("Arial").FontSize(10));
            p.Header().Row(r =>
            {
                r.RelativeItem().Column(col =>
                {
                    PdfForm.Company(col, company, lang == Ru);
                });
                r.ConstantItem(170).AlignRight().Column(col =>
                {
                    col.Item().AlignRight().Text($"{L("order")} {o.No}").Bold();
                    col.Item().AlignRight().Text(PdfForm.Date(doc?.CreatedAt ?? DateTime.Now, lang == Ru));
                    PdfForm.PrintMark(col, printNo, lang == Ru);
                });
            });
            p.Content().PaddingTop(14).Column(col =>
            {
                col.Item().AlignCenter().Text(L("packing")).FontSize(15).Bold();
                col.Item().PaddingTop(10).Table(t =>
                {
                    t.ColumnsDefinition(cd => { cd.ConstantColumn(150); cd.RelativeColumn(); });
                    void Pair(string k, string? v) { if (string.IsNullOrWhiteSpace(v)) return; t.Cell().PaddingVertical(2).Text(k.TrimEnd(':') + ":").FontColor(Colors.Grey.Darken2); t.Cell().PaddingVertical(2).Text(v).SemiBold(); }
                    Pair(L("customer"), custName);
                    Pair(L("addr"), contact.address ?? "…………………………………………");
                    Pair(L("phone"), contact.phone ?? "……………………");
                    Pair(L("product"), product);
                    Pair(L("ordered"), N(o.TotalSets));
                    Pair(L("due"), o.DueDate?.ToString(lang == Ru ? "dd.MM.yyyy" : "dd/MM/yyyy"));
                    if (doc is not null) Pair(L("shipdoc"), $"{doc.DocNo} – {doc.CreatedAt.ToString(lang == Ru ? "dd.MM.yyyy" : "dd/MM/yyyy")}");
                });
                if (packs.Count == 0) { col.Item().PaddingTop(12).Text(L("nopacks")).Italic(); return; }
                IContainer Cell(TableDescriptor t) => t.Cell().Border(0.5f).BorderColor(Colors.Grey.Darken1).PaddingVertical(3).PaddingHorizontal(4).AlignMiddle();
                void Head(TableCellDescriptor h, string x) => h.Cell().Background(Colors.Grey.Lighten3).Border(0.5f).BorderColor(Colors.Grey.Darken1).Padding(3).AlignCenter().AlignMiddle().Text(x).Bold().FontSize(9);
                col.Item().PaddingTop(10).Table(t =>
                {
                    t.ColumnsDefinition(cd =>
                    {
                        cd.ConstantColumn(30); cd.ConstantColumn(52); cd.RelativeColumn(1.4f);
                        foreach (var _ in sizes) cd.RelativeColumn(0.7f);
                        cd.ConstantColumn(56); cd.ConstantColumn(56); cd.ConstantColumn(62);
                        if (showOut) cd.ConstantColumn(74);
                    });
                    t.Header(h =>
                    {
                        Head(h, L("stt")); Head(h, L("kind")); Head(h, L("nums"));
                        foreach (var z in sizes) Head(h, z);
                        Head(h, L("perpack")); Head(h, L("packs")); Head(h, L("sets"));
                        if (showOut) Head(h, L("status"));
                    });
                    var i = 0;
                    foreach (var g in groups)
                    {
                        i++;
                        var spec = g.First().Lines.ToDictionary(l => l.Size, l => l.Sets);
                        Cell(t).AlignCenter().Text(i.ToString());
                        Cell(t).Text(L(g.Key.Kind));
                        Cell(t).Text(FinishedGoodsService.Ranges(g.Select(x => x.No)));
                        foreach (var z in sizes) Cell(t).AlignRight().Text(spec.TryGetValue(z, out var q) ? N(q) : "");
                        Cell(t).AlignRight().Text(N(g.First().Sets));
                        Cell(t).AlignRight().Text(N(g.Count()));
                        Cell(t).AlignRight().Text(N(g.Sum(x => x.Sets))).Bold();
                        if (showOut) Cell(t).Text(g.Key.Out ?? L("instock")).FontSize(9);
                    }
                    t.Cell().ColumnSpan(3).Border(0.5f).BorderColor(Colors.Grey.Darken1).Padding(3).AlignRight().Text(L("total")).Bold();
                    foreach (var z in sizes) Cell(t).AlignRight().Text(N(packs.SelectMany(x => x.Lines).Where(l => l.Size == z).Sum(l => l.Sets))).Bold();
                    Cell(t).Text("");
                    Cell(t).AlignRight().Text(N(packs.Count)).Bold();
                    Cell(t).AlignRight().Text(N(packs.Sum(x => x.Sets))).Bold();
                    if (showOut) Cell(t).Text("");
                });
                col.Item().PaddingTop(4).Text(string.Format(L("summary"), N(packs.Count), N(packs.Sum(x => x.Sets)))).Italic().FontSize(9);
                PdfForm.Signs(col.Item().PaddingTop(28), Signatures.Handover, company.Operator, lang == Ru);
            });
            PdfForm.Footer(p, $"Packing list {o.No}", lang == Ru);
        })).GeneratePdf(output);
    }

    /// <summary>Dòng lý do trên phiếu: xuất lẻ bộ chưa đóng thùng (phiếu xuất); nhập vượt số NPL đã cấp / từ nguồn khác (phiếu nhập).</summary>
    internal static (string Label, string Text)? ReasonLine(FgDocRow d, bool loose, string lang)
    {
        if (string.IsNullOrWhiteSpace(d.Reason) || (d.Type == "OUT" && !loose)) return null;
        var k = d.Type == "OUT" ? "reason" : "inreason";
        return (lang == Ru ? T[k].ru : T[k].vi, d.Reason);
    }

    /// <summary>Tiến độ nhập của một chủng loại tính đến phiếu này: đơn đặt, đã nhập ở các phiếu trước, nhập lần này, còn phải nhập (âm = vượt đơn).</summary>
    public sealed record InProgress(string Variant, decimal Ordered, decimal Before, decimal Now) { public decimal Left => Ordered - Before - Now; }

    /// <summary>Đối chiếu với đơn tính đến phiếu này, từng size (bộ).</summary>
    public sealed record OutProgress(string Size, decimal Ordered, decimal Before, decimal Now) { public decimal Left => Ordered - Before - Now; }

    /// <summary>"Trước" = phiếu nhập chưa hủy lập trước phiếu này, nên in lại phiếu cũ vẫn ra đúng số lúc lập.</summary>
    public static List<InProgress> ReceiptProgress(FinishedGoodsService fg, FgDocRow d)
    {
        var ordered = fg.OrderedPieces(d.OrderId).GroupBy(x => x.Key.v).ToDictionary(g => g.Key, g => g.Sum(x => x.Value));
        Dictionary<string, decimal> Sum(IEnumerable<long> ids) => ids.SelectMany(fg.DocLines).GroupBy(l => l.Variant).ToDictionary(g => g.Key, g => g.Sum(l => l.Qty));
        var before = Sum(fg.Docs(d.OrderId, "IN").Where(x => !x.Cancelled && x.Id < d.Id).Select(x => x.Id)); var now = Sum(new[] { d.Id });
        return fg.Variants(d.OrderId).Select(v => v.Code).Where(v => ordered.GetValueOrDefault(v) > 0 || now.ContainsKey(v))
            .Select(v => new InProgress(v, ordered.GetValueOrDefault(v), before.GetValueOrDefault(v), now.GetValueOrDefault(v))).ToList();
    }

    public static List<OutProgress> ShipProgress(SqliteConnection c, FinishedGoodsService fg, FgDocRow d)
    {
        var ships = new FgReportService(c, fg).Shipments(d.OrderId);
        Dictionary<string, decimal> Sum(IEnumerable<FgShipment> xs) => xs.SelectMany(x => x.Sets).GroupBy(l => l.Size).ToDictionary(g => g.Key, g => g.Sum(l => l.Sets));
        var before = Sum(ships.Where(x => x.DocId < d.Id)); var now = Sum(ships.Where(x => x.DocId == d.Id));
        var ordered = fg.Sizes(d.OrderId);
        return ordered.Concat(now.Keys.Where(z => ordered.All(o => o.Size != z)).Select(z => new FgSizeSets(z, 0)))
            .Select(o => new OutProgress(o.Size, o.Sets, before.GetValueOrDefault(o.Size), now.GetValueOrDefault(o.Size))).ToList();
    }

    /// <summary>Phiếu xuất có tối đa bấy nhiêu size thì mỗi size một cột; nhiều hơn thì ghi quy cách bằng chữ.</summary>
    const int ShipSizeColumnsMax = 8;

    public static void Generate(SqliteConnection c, FinishedGoodsService fg, long docId, string lang, Stream output)
    {
        string L(string k) => lang == Ru ? T[k].ru : T[k].vi;
        var d = fg.Docs().FirstOrDefault(x => x.Id == docId) ?? throw new BusinessException("Phiếu không tồn tại.");
        var ru = lang == Ru; var isOut = d.Type == "OUT";
        var company = new CompanyInfo(c);
        var printNo = PrintLog.Next(c, "TP", docId);
        var o = new Queries(c).Orders().First(x => x.Id == d.OrderId);
        var product = Db.Scalar(c, "SELECT code||' – '||name FROM product WHERE id=$p", null, ("$p", o.ProductId)) as string ?? o.ProductCode;
        var customer = fg.CustomerName(d.OrderId);
        var lines = fg.DocLines(docId);
        var (address, phone) = isOut ? Contacts.OfCustomer(c, Db.Scalar(c, "SELECT customer_id FROM fg_doc WHERE id=$d", null, ("$d", docId)) as long? ?? fg.CustomerOf(d.OrderId))
                                     : Contacts.OfPlace(c, Db.Scalar(c, "SELECT place_id FROM fg_doc WHERE id=$d", null, ("$d", docId)) as long?);
        var sizeOrder = fg.Sizes(d.OrderId).Select((s, i) => (s.Size, i)).ToDictionary(x => x.Size, x => x.i);
        List<string> Ordered(IEnumerable<string> zs) => zs.Distinct().OrderBy(z => sizeOrder.GetValueOrDefault(z, 999)).ToList();

        string? delivery = null;
        if (isOut)
        {
            var dl = new DeliveryService(c, new OrderService(c), new FgReportService(c, fg));
            if (dl.HasSchedule(d.OrderId))
                delivery = string.Join("; ", dl.DocPlans(d.OrderId, docId).Select(pl => ru
                    ? $"Партия {pl.No}" + (pl.Due is DateTime pd ? $" – {pd:dd.MM.yyyy}" : "") + (pl.Remainder ? " (остаток)" : "")
                    : pl.Label));
        }
        var why = ReasonLine(d, isOut && lines.Count > 0, lang);
        PdfForm.InfoItem I(string k, string? v, string? sub = null) => new(L(k), v, sub);
        var info = isOut
            ? new List<PdfForm.InfoItem> { I("to", d.Place), I("order", $"{o.No} · {product}"), I("addr", address), I("delivery", delivery), I("phone", phone), I("note", d.Note) }
            : new List<PdfForm.InfoItem> { I("from", d.Place, Contacts.Text(address, phone)), I("order", $"{o.No} · {product}"), I("store", L("fgstore")), I("customer", customer), I("note", d.Note) };
        if (why is { } w) info.Add(new(w.Label, w.Text));

        QuestPDF.Settings.License = LicenseType.Community;
        QuestPDF.Settings.CheckIfAllTextGlyphsAreAvailable = false;
        Document.Create(doc => doc.Page(p =>
        {
            p.Size(PageSizes.A4); p.Margin(28); p.DefaultTextStyle(x => x.FontFamily("Arial").FontSize(9.5f));
            PdfForm.Footer(p, d.DocNo, ru);
            PdfForm.VoucherHeader(p, company, d.DocNo, d.CreatedAt, printNo, d.Cancelled ? L("cancelled") : null, ru);
            p.Content().PaddingTop(8).Column(col =>
            {
                PdfForm.VoucherTitle(col, L(isOut ? "out" : "in"), L(isOut ? "outsub" : "insub"));
                PdfForm.InfoBlock(col, info, label: ru ? 100 : 84);
                if (isOut) ShipBody(col); else ReceiptBody(col);
                PdfForm.Signs(col.Item().PaddingTop(18), isOut ? Signatures.FgShip : Signatures.Receipt, company.Operator, ru);
            });
        })).GeneratePdf(output);

        void ReceiptBody(ColumnDescriptor col)
        {
            var all = fg.Variants(d.OrderId); var qty = lines.GroupBy(l => (l.Variant, l.Size)).ToDictionary(g => g.Key, g => g.Sum(l => l.Qty));
            string Name(string code) => all.FirstOrDefault(v => v.Code == code)?.Name is { Length: > 0 } n && all.Count(v => v.Name == n) == 1 ? n : code;
            var codes = all.Select(v => v.Code).Where(v => lines.Any(l => l.Variant == v)).Concat(lines.Select(l => l.Variant)).Distinct().ToList();
            PdfForm.SizeGrid(col, L("in1"), L("variant"), codes.Select(v => (Name(v), (Func<string, decimal?>)(z => qty.TryGetValue((v, z), out var q) ? q : null))).ToList(), Ordered(lines.Select(l => l.Size)), L("sum"));
            if (d.Cancelled) return;   // phiếu đã hủy không tính vào tiến độ
            PdfForm.Section(col, L("in2"));
            col.Item().Table(t =>
            {
                t.ColumnsDefinition(cd => { cd.RelativeColumn(2.2f); for (var k = 0; k < 4; k++) cd.RelativeColumn(); });
                t.Header(h => { foreach (var k in new[] { "variant", "ordered1", "before", "now", "left" }) PdfForm.Head(h, L(k)); });
                foreach (var x in ReceiptProgress(fg, d))
                {
                    PdfForm.Box(t.Cell()).Text(Name(x.Variant));
                    foreach (var v in new[] { x.Ordered, x.Before }) PdfForm.Box(t.Cell()).AlignRight().Text(N(v));
                    PdfForm.Box(t.Cell()).AlignRight().Text(N(x.Now)).Bold();
                    PdfForm.Box(t.Cell()).AlignRight().Text(x.Left < 0 ? string.Format(L("over"), N(-x.Left)) : N(x.Left));
                }
            });
        }

        void ShipBody(ColumnDescriptor col)
        {
            // Nhóm thùng cùng loại + cùng quy cách size → một dòng, số thùng viết gọn dạng dãy; bộ lẻ chưa đóng thùng là dòng cuối
            var shipped = fg.Packs(d.OrderId).Where(x => x.OutDocNo == d.DocNo).ToList();
            var groups = shipped.GroupBy(x => (x.Kind, x.SizesText)).OrderByDescending(g => g.Key.Kind).ThenBy(g => g.Min(x => x.No)).ToList();
            var loose = lines.GroupBy(l => l.Size).ToDictionary(g => g.Key, g => g.Sum(l => l.Qty));
            var bySize = shipped.SelectMany(x => x.Lines).Concat(loose.Select(l => new FgSizeSets(l.Key, l.Value))).GroupBy(l => l.Size).ToDictionary(g => g.Key, g => g.Sum(l => l.Sets));
            var sizes = Ordered(bySize.Keys); var columns = sizes.Count <= ShipSizeColumnsMax;
            PdfForm.Section(col, L("out1"));
            col.Item().Table(t =>
            {
                t.ColumnsDefinition(cd =>
                {
                    cd.RelativeColumn(2.4f); if (columns) foreach (var _ in sizes) cd.RelativeColumn(); else cd.RelativeColumn(4);
                    cd.RelativeColumn(1.1f); cd.RelativeColumn(1.1f);
                });
                t.Header(h =>
                {
                    PdfForm.Head(h, L("nums"));
                    if (columns) foreach (var z in sizes) PdfForm.Head(h, z, L("perpack")); else PdfForm.Head(h, L("spec"));
                    PdfForm.Head(h, L("count")); PdfForm.Head(h, L("sets"));
                });
                IContainer C(bool sum = false) => PdfForm.Box(sum ? t.Cell().Background(Colors.Grey.Lighten4) : t.Cell());
                void Row(string label, IReadOnlyDictionary<string, decimal> q, string count, decimal total)
                {
                    C().Text(label);
                    if (columns) foreach (var z in sizes) C().AlignRight().Text(q.TryGetValue(z, out var v) ? N(v) : "");
                    else C().Text(string.Join(" + ", sizes.Where(q.ContainsKey).Select(z => $"{z} × {N(q[z])}")));
                    C().AlignRight().Text(count); C().AlignRight().Text(N(total)).Bold();
                }
                foreach (var g in groups)
                    Row($"{L(g.Key.Kind)} {FinishedGoodsService.Ranges(g.Select(x => x.No))}", g.First().Lines.GroupBy(l => l.Size).ToDictionary(x => x.Key, x => x.Sum(l => l.Sets)), N(g.Count()), g.Sum(x => x.Sets));
                if (loose.Count > 0) Row(L("loose"), loose, "–", loose.Values.Sum());
                C(true).Text(L("shipsum")).Bold();
                if (columns) foreach (var z in sizes) C(true).AlignRight().Text(N(bySize[z])).Bold(); else C(true).Text("");
                C(true).AlignRight().Text(N(shipped.Count)).Bold(); C(true).AlignRight().Text(N(bySize.Values.Sum())).Bold();
            });
            if (d.Cancelled) return;
            var pr = ShipProgress(c, fg, d).ToDictionary(x => x.Size);
            (string, Func<string, decimal?>) R(string k, Func<OutProgress, decimal> f) => (L(k), z => f(pr[z]));
            PdfForm.SizeGrid(col, L("out2"), "", new[] { R("ordered1", x => x.Ordered), R("shipbefore", x => x.Before), R("shipnow", x => x.Now), R("shipleft", x => x.Left) }, pr.Keys.ToList(), L("sum"), totalRow: false);
        }
    }
}
