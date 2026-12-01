using Microsoft.Data.Sqlite;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace QuanLyNPL.Data;

/// <summary>In chứng từ kho (phiếu nhập, phiếu xuất/cấp phát, trả, xuất bù, chuyển) ra PDF khổ A4 có chỗ ký.</summary>
public static class VoucherPdf
{
    public static string Title(DocRow d) => d.Kind == TransferService.Kind ? (d.Type == "OUT" ? "PHIẾU XUẤT KHO (CHUYỂN NPL)" : "PHIẾU NHẬP KHO (NHẬN CHUYỂN NPL)") : d.Type switch
    {
        "IN" => d.SubKind == StockService.OpeningKind ? "PHIẾU NHẬP TỒN ĐẦU KỲ" : "PHIẾU NHẬP KHO", "RETURN" => "PHIẾU NHẬP KHO (TRẢ NPL)",
        "OUT" when StockService.OtherOutKinds.Any(k => k.Code == d.SubKind) => "PHIẾU XUẤT KHO (" + StockService.OtherOutLabel(d.SubKind).ToUpperInvariant() + ")",
        "OUT" => d.RefDocId is not null ? (d.SubKind == "BU_HAO_HUT" ? "PHIẾU XUẤT KHO (BÙ HAO HỤT)" : "PHIẾU XUẤT KHO (BÙ THIẾU)") : d.Scope is not null ? "PHIẾU XUẤT KHO (CẤP PHÁT NPL)" : "PHIẾU XUẤT KHO",
        "ADJUST_UP" => "PHIẾU ĐIỀU CHỈNH TĂNG", "ADJUST_DOWN" => "PHIẾU ĐIỀU CHỈNH GIẢM", _ => "CHỨNG TỪ KHO"
    };

    static string N(decimal d) => d.ToString("#,##0.####", new System.Globalization.NumberFormatInfo { NumberDecimalSeparator = ",", NumberGroupSeparator = "." });

    public static void Generate(SqliteConnection c, long docId, Stream output)
    {
        var q = new Queries(c);
        var d = q.Docs().FirstOrDefault(x => x.Id == docId) ?? throw new BusinessException("Phiếu không tồn tại.");
        var lines = q.DocLines(docId);
        var company = new CompanyInfo(c);
        var cust = Db.Query(c, "SELECT k.code||' – '||k.name FROM stock_doc s JOIN customer k ON k.id=s.customer_id WHERE s.id=$i", r => r.GetString(0), null, ("$i", docId)).FirstOrDefault() ?? "";
        var product = d.OrderId is long oid ? Db.Query(c, "SELECT p.code||' – '||p.name FROM \"order\" o JOIN product p ON p.id=o.product_id WHERE o.id=$o", r => r.GetString(0), null, ("$o", oid)).FirstOrDefault() : null;
        var refNo = d.RefDocId is long rid ? q.Docs().FirstOrDefault(x => x.Id == rid)?.DocNo : null;
        var isIssue = d.Type == "OUT" && d.Scope is not null && d.RefDocId is null;
        var qtyText = isIssue ? IssueService.Describe(c, docId) : "";
        List<CutRow> cuts = new();
        if (isIssue)
        {
            var iss = new IssueService(c, new OrderService(c), new StockService(c));
            // Xếp dòng theo thứ tự NPL trong BOM (dễ soạn hàng hơn theo mã A→Z)
            var order = iss.MaterialOrder(docId);
            lines = lines.OrderBy(l => order.IndexOf(l.Material) is var i && i >= 0 ? i : int.MaxValue).ThenBy(l => l.Material, StringComparer.Ordinal).ToList();
            cuts = iss.CutList(docId);
        }
        var date = d.Date;
        var substs = q.Substitutes(docId);
        var isIn = d.Type is "IN" or "RETURN" or "ADJUST_UP";
        string Scope(string? s) => "BOM " + IssueScopes.Label(s);

        QuestPDF.Settings.License = LicenseType.Community;
        QuestPDF.Settings.CheckIfAllTextGlyphsAreAvailable = false;
        Document.Create(doc => { doc.Page(p =>
        {
            p.Size(PageSizes.A4); p.Margin(28); p.DefaultTextStyle(x => x.FontFamily("Arial").FontSize(10));
            p.Header().Row(r =>
            {
                r.RelativeItem().Column(col =>
                {
                    col.Item().Text(company.Name.Length > 0 ? company.Name : "(Tên đơn vị – khai báo ở Quản trị)").Bold();
                    if (company.Address.Length > 0) col.Item().Text(company.Address);
                });
                r.ConstantItem(170).AlignRight().Column(col =>
                {
                    col.Item().AlignRight().Text($"Số: {d.DocNo}").Bold();
                    col.Item().AlignRight().Text($"Ngày {date:dd} tháng {date:MM} năm {date:yyyy}");
                    if (d.Status == "DRAFT") col.Item().AlignRight().Text("BẢN NHÁP – CHƯA XÁC NHẬN").FontColor(Colors.Red.Medium).Bold();
                });
            });
            p.Content().PaddingTop(14).Column(col =>
            {
                col.Item().AlignCenter().Text(Title(d)).FontSize(16).Bold();
                col.Item().PaddingTop(10).Table(t =>
                {
                    t.ColumnsDefinition(cd => { cd.ConstantColumn(110); cd.RelativeColumn(); cd.ConstantColumn(90); cd.RelativeColumn(); });
                    void Pair(string k, string? v) { t.Cell().PaddingVertical(2).Text(k).FontColor(Colors.Grey.Darken2); t.Cell().PaddingVertical(2).Text(v ?? "").SemiBold(); }
                    Pair("Khách hàng:", cust); Pair("Đơn hàng:", d.OrderNo.Length > 0 ? d.OrderNo + (product is null ? "" : $" ({product})") : "");
                    Pair("Nơi xuất:", d.FromPlace); Pair("Nơi nhận:", d.ToPlace);
                    if (isIssue || (d.Scope is not null && d.Scope != IssueScopes.Place)) { Pair("Loại BOM:", Scope(d.Scope)); Pair("", ""); }
                    if (refNo is not null) { Pair("Phiếu gốc:", refNo); Pair("", ""); }
                    if (d.InvoiceNo is not null) { Pair("Số hóa đơn:", d.InvoiceNo); Pair("", ""); }
                    Pair("Ghi chú:", d.Note); Pair("", "");
                });
                if (qtyText.Length > 0)
                {
                    col.Item().PaddingTop(8).Text("Số lượng sản phẩm cấp NPL:").SemiBold();
                    col.Item().Text(qtyText);
                }
                col.Item().PaddingTop(10).Table(t =>
                {
                    t.ColumnsDefinition(cd =>
                    {
                        cd.ConstantColumn(32); cd.ConstantColumn(95); cd.RelativeColumn(); cd.ConstantColumn(45);
                        if (isIssue) cd.ConstantColumn(75);
                        cd.ConstantColumn(85);
                    });
                    void H(string x) => t.Cell().Background(Colors.Grey.Lighten3).Border(0.5f).Padding(4).AlignCenter().Text(x).Bold();
                    H("STT"); H("Mã NPL"); H("Tên nguyên phụ liệu"); H("ĐVT"); if (isIssue) H("Đề xuất"); H(isIssue ? "Thực cấp" : "Số lượng");
                    var i = 0;
                    foreach (var l in lines)
                    {
                        i++;
                        t.Cell().Border(0.5f).Padding(4).AlignCenter().Text(i.ToString());
                        t.Cell().Border(0.5f).Padding(4).Text(l.Material);
                        t.Cell().Border(0.5f).Padding(4).Text(l.EntryUnit is null ? l.MaterialName : $"{l.MaterialName}\n(nhập {l.EntryText})");
                        t.Cell().Border(0.5f).Padding(4).AlignCenter().Text(l.Unit);
                        if (isIssue) t.Cell().Border(0.5f).Padding(4).AlignRight().Text(l.Suggested is decimal s ? N(s) : "");
                        t.Cell().Border(0.5f).Padding(4).AlignRight().Text(l.Entered ? N(l.Qty) : "");
                    }
                });
                col.Item().PaddingTop(4).Text($"Tổng số dòng: {lines.Count}").Italic().FontSize(9);
                if (substs.Count > 0)
                {
                    col.Item().PaddingTop(8).Text("Cấp NPL thay thế:").SemiBold();
                    foreach (var s in substs) col.Item().Text("• " + s.Text);
                }
                col.Item().PaddingTop(26).Row(r =>
                {
                    foreach (var who in new[] { "Người lập phiếu", isIn ? "Người giao hàng" : "Thủ kho", isIn ? "Thủ kho" : "Người nhận hàng", "Phụ trách bộ phận" })
                        r.RelativeItem().Column(cc =>
                        {
                            cc.Item().AlignCenter().Text(who).Bold();
                            cc.Item().AlignCenter().Text("(Ký, ghi rõ họ tên)").Italic().FontSize(8.5f);
                        });
                });
            });
            p.Footer().AlignRight().Text(x => { x.Span("Trang ").FontSize(8); x.CurrentPageNumber().FontSize(8); x.Span(" / ").FontSize(8); x.TotalPages().FontSize(8); });
        });
        if (cuts.Count > 0) doc.Page(p => CutPage(p, d, company, qtyText, cuts, lines));
        }).GeneratePdf(output);
    }

    /// <summary>Trang chi tiết cắt / cấp theo vị trí: tổ biết NPL nào cắt bao nhiêu đoạn, dài bao nhiêu, cho vị trí nào, size nào.</summary>
    static void CutPage(PageDescriptor p, DocRow d, CompanyInfo company, string qtyText, List<CutRow> cuts, List<DocLineRow> lines)
    {
        var multiVariant = cuts.Select(x => x.Variant).Distinct().Count() > 1;
        p.Size(PageSizes.A4); p.Margin(28); p.DefaultTextStyle(x => x.FontFamily("Arial").FontSize(9));
        p.Header().Row(r =>
        {
            r.RelativeItem().Text(company.Name).Bold();
            r.ConstantItem(220).AlignRight().Text($"Kèm phiếu {d.DocNo} · {d.ToPlace}").Bold();
        });
        p.Content().PaddingTop(10).Column(col =>
        {
            col.Item().AlignCenter().Text("CHI TIẾT CẮT / CẤP THEO VỊ TRÍ").FontSize(14).Bold();
            col.Item().AlignCenter().Text($"Đơn {d.OrderNo} · BOM {IssueScopes.Label(d.Scope)} · {qtyText}").FontSize(9);
            col.Item().PaddingTop(4).Text("Tính theo định mức × số sản phẩm của phiếu (chưa gồm hao hụt). \"Số đoạn / chiếc\" = số lượng mỗi sản phẩm × số sản phẩm. Số lượng thực cấp xem trang phiếu cấp.").Italic().FontSize(8.5f);
            col.Item().PaddingTop(8).Table(t =>
            {
                t.ColumnsDefinition(cd =>
                {
                    cd.ConstantColumn(22); cd.RelativeColumn(2.1f); cd.RelativeColumn(1.8f); cd.ConstantColumn(64); cd.ConstantColumn(34); cd.ConstantColumn(84); cd.ConstantColumn(60); cd.RelativeColumn(1.9f);
                });
                t.Header(h =>
                {
                    void H(string x) => h.Cell().Background(Colors.Grey.Lighten3).Border(0.5f).Padding(3).AlignCenter().Text(x).Bold();
                    H("STT"); H("Nguyên phụ liệu"); H(multiVariant ? "Chủng loại · Vị trí" : "Vị trí sử dụng"); H("Quy cách / SP"); H("Số SP"); H("Số đoạn / chiếc"); H("Tổng (ĐVT tồn)"); H("Theo size (số SP)");
                });
                var i = 0;
                foreach (var g in cuts.GroupBy(x => x.Material))
                {
                    var first = true; i++;
                    foreach (var r in g)
                    {
                        t.Cell().Border(0.5f).Padding(3).AlignCenter().Text(first ? i.ToString() : "");
                        t.Cell().Border(0.5f).Padding(3).Text(first ? $"{r.Material}\n{r.MaterialName}" : "").SemiBold();
                        t.Cell().Border(0.5f).Padding(3).Text((multiVariant ? r.Variant + " · " : "") + (r.Part.Length > 0 ? r.Part : "(chung)"));
                        t.Cell().Border(0.5f).Padding(3).AlignCenter().Text(r.Spec);
                        t.Cell().Border(0.5f).Padding(3).AlignRight().Text(N(r.Products));
                        t.Cell().Border(0.5f).Padding(3).AlignRight().Text(r.PerQty is null ? "" : N(r.Pieces) + (r.Dim is decimal dm ? $" × {N(dm)} {r.DimUnit}" : "")).Bold();
                        t.Cell().Border(0.5f).Padding(3).AlignRight().Text($"{N(r.Usage)} {r.Unit}");
                        t.Cell().Border(0.5f).Padding(3).Text(r.Sizes).FontSize(8);
                        first = false;
                    }
                    if (g.Count() > 1)
                    {
                        var issued = lines.FirstOrDefault(l => l.Material == g.Key);
                        t.Cell().ColumnSpan(6).Border(0.5f).Background(Colors.Grey.Lighten4).Padding(3).AlignRight().Text($"Cộng {g.Key}").Italic();
                        t.Cell().Border(0.5f).Background(Colors.Grey.Lighten4).Padding(3).AlignRight().Text($"{N(g.Sum(x => x.Usage))} {g.First().Unit}").Bold();
                        t.Cell().Border(0.5f).Background(Colors.Grey.Lighten4).Padding(3).Text(issued is { Entered: true } ? $"thực cấp {N(issued.Qty)} {issued.Unit}" : "").FontSize(8);
                    }
                }
            });
            col.Item().PaddingTop(24).Row(r =>
            {
                foreach (var who in new[] { "Thủ kho", "Tổ trưởng nhận" })
                    r.RelativeItem().Column(cc =>
                    {
                        cc.Item().AlignCenter().Text(who).Bold();
                        cc.Item().AlignCenter().Text("(Ký, ghi rõ họ tên)").Italic().FontSize(8.5f);
                    });
            });
        });
        p.Footer().AlignRight().Text(x => { x.Span("Trang ").FontSize(8); x.CurrentPageNumber().FontSize(8); x.Span(" / ").FontSize(8); x.TotalPages().FontSize(8); });
    }
}
