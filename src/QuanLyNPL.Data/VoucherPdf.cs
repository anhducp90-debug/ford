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
        "OUT" => d.RefDocId is not null ? (d.SubKind == "BU_HAO_HUT" ? "PHIẾU XUẤT KHO (CẤP THÊM NGOÀI ĐỊNH MỨC)" : "PHIẾU XUẤT KHO (BÙ THIẾU)") : d.Scope is not null ? "PHIẾU XUẤT KHO (CẤP PHÁT NPL)" : "PHIẾU XUẤT KHO",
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
        var custId = Db.Scalar(c, "SELECT customer_id FROM stock_doc WHERE id=$i", null, ("$i", docId)) as long?;
        var custContact = Contacts.OfCustomer(c, custId);
        var fromContact = Contacts.OfPlace(c, d.FromPlaceId);
        var toContact = Contacts.OfPlace(c, d.ToPlaceId);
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
            // Phiếu cấp có trang chi tiết cắt (khổ ngang): cả phiếu dùng khổ ngang để in một lượt đúng chiều
            if (cuts.Count > 0) { p.Size(PageSizes.A4.Landscape()); p.MarginHorizontal(30); p.MarginVertical(22); } else { p.Size(PageSizes.A4); p.Margin(28); } p.DefaultTextStyle(x => x.FontFamily("Arial").FontSize(10));
            p.Header().Row(r =>
            {
                r.RelativeItem().Column(col =>
                {
                    col.Item().Text(company.Name.Length > 0 ? company.Name : "(Tên đơn vị – khai báo ở Quản trị)").Bold();
                    if (company.Address.Length > 0) col.Item().Text(company.Address);
                    if (company.Phone.Length > 0) col.Item().Text("ĐT: " + company.Phone);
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
                    t.ColumnsDefinition(cd => { cd.ConstantColumn(90); cd.RelativeColumn(); cd.ConstantColumn(80); cd.RelativeColumn(); });
                    void Pair(string k, string? v) { t.Cell().PaddingVertical(2).Text(k).FontColor(Colors.Grey.Darken2); t.Cell().PaddingVertical(2).PaddingRight(12).Text(v ?? "").SemiBold(); }
                    // Bên liên quan: tên + địa chỉ, điện thoại liên hệ (chưa khai báo thì để dòng chấm ghi tay)
                    void Party(string k, string? v, (string? address, string? phone) ct)
                    {
                        t.Cell().PaddingVertical(2).Text(k).FontColor(Colors.Grey.Darken2);
                        t.Cell().PaddingVertical(2).PaddingRight(12).Column(cc =>
                        {
                            cc.Item().Text(v ?? "").SemiBold();
                            if (!string.IsNullOrWhiteSpace(v))
                                cc.Item().Text($"Đ/c: {ct.address ?? "…………………………"} · ĐT: {ct.phone ?? "……………"}").FontSize(8.5f).FontColor(Colors.Grey.Darken2);
                        });
                    }
                    var custOrFrom = d.FromPlaceId is null ? custContact : fromContact;
                    if (d.Type == "IN")
                    {   // phiếu nhập: bên giao (khách hàng / nơi giao) → bên nhận; không lặp dòng Khách hàng, không in dòng Đơn hàng trống
                        Party("Bên giao:", d.FromPlace.Length > 0 ? d.FromPlace + (string.IsNullOrEmpty(cust) ? "" : $" ({cust})") : cust, custOrFrom); Party("Bên nhận:", d.ToPlace, toContact);
                        if (d.OrderNo.Length > 0) { Pair("Đơn hàng:", d.OrderNo + (product is null ? "" : $" ({product})")); Pair("", ""); }
                    }
                    else
                    {
                        Party("Khách hàng:", cust, custContact); Pair("Đơn hàng:", d.OrderNo.Length > 0 ? d.OrderNo + (product is null ? "" : $" ({product})") : "");
                        Party("Nơi xuất:", d.FromPlace, fromContact); Party("Nơi nhận:", d.ToPlace, toContact);
                    }
                    if (isIssue || (d.Scope is not null && d.Scope != IssueScopes.Place)) { Pair("Loại BOM:", Scope(d.Scope)); Pair("", ""); }
                    if (refNo is not null) { Pair("Phiếu gốc:", refNo); Pair("", ""); }
                    if (d.InvoiceNo is not null) { Pair("Số hóa đơn:", d.InvoiceNo); Pair("", ""); }
                    if (d.SubKind == "BU_HAO_HUT") Pair("Lý do cấp thêm:", d.Note?.Replace(ExtraIssue.Label + " – ", "")); else Pair(d.Type == "IN" ? "Lý do nhập:" : "Ghi chú:", d.Note); Pair("", "");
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
                        cd.ConstantColumn(26); cd.RelativeColumn(); cd.ConstantColumn(36);
                        if (isIssue) { cd.ConstantColumn(64); cd.ConstantColumn(64); cd.ConstantColumn(62); }
                        cd.ConstantColumn(66);
                        if (cuts.Count > 0) cd.RelativeColumn(0.55f);   // khổ ngang: cột ghi chú để tổ ghi tay
                    });
                    t.Header(h => {
                    void H(string x) => h.Cell().Background(Colors.Grey.Lighten3).Border(0.5f).BorderColor(Colors.Grey.Darken1).Padding(3).AlignCenter().AlignMiddle().Text(x).Bold().FontSize(9);
                    H("STT"); H("Nguyên phụ liệu"); H("ĐVT");
                    if (isIssue) { H("Nhu cầu phiếu"); H("Dư (+) / thiếu (−) phiếu cũ"); H("Đề xuất"); }
                    H(isIssue ? "Thực cấp" : "Số lượng");
                    if (cuts.Count > 0) H("Ghi chú");
                    });
                    var carry = isIssue ? new IssueService(c, new OrderService(c), new StockService(c)).CarryInfo(docId) : new();
                    var i = 0;
                    foreach (var l in lines)
                    {
                        i++;
                        IContainer C() => t.Cell().Border(0.5f).BorderColor(Colors.Grey.Darken1).PaddingVertical(2.5f).PaddingHorizontal(4).AlignMiddle();
                        C().AlignCenter().Text(i.ToString());
                        C().Column(cc =>
                        {
                            cc.Item().Text(l.MaterialName).SemiBold();
                            cc.Item().Text(l.Material + (l.EntryUnit is null ? "" : $" · nhập {l.EntryText}")).FontSize(7.5f).FontColor(Colors.Grey.Darken2);
                        });
                        C().AlignCenter().Text(l.Unit);
                        if (isIssue)
                        {
                            var ci = carry.GetValueOrDefault(l.Material);
                            C().AlignRight().Text(N(Math.Round(ci.demand, 2)));
                            C().AlignRight().Text(ci.previous == 0 ? "–" : (ci.previous > 0 ? "+" : "−") + N(Math.Abs(Math.Round(ci.previous, 2))));
                            C().AlignRight().Text(l.Suggested is decimal s ? N(s) : "");
                        }
                        C().AlignRight().Text(l.Entered ? N(l.Qty) : "").Bold();
                        if (cuts.Count > 0) C().Text("");
                    }
                });
                if (isIssue)
                    col.Item().PaddingTop(3).Text("Đề xuất = Nhu cầu phiếu − Dư phiếu cũ của nơi nhận (thiếu phiếu cũ thì cộng thêm); NPL đếm theo cái / bộ / cuộn làm tròn lên.").Italic().FontSize(8).FontColor(Colors.Grey.Darken2);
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
            p.Footer().Row(fr => { fr.RelativeItem().Text(MachineIdentity.Stamp).FontSize(7).FontColor(Colors.Grey.Medium); fr.RelativeItem().AlignRight().Text(x => { x.Span("Trang ").FontSize(8); x.CurrentPageNumber().FontSize(8); x.Span(" / ").FontSize(8); x.TotalPages().FontSize(8); }); });
        });
        if (cuts.Count > 0) doc.Page(p => CutPage(p, d, company, qtyText, cuts, lines));
        }).GeneratePdf(output);
    }

    /// <summary>Trang chi tiết cắt / cấp theo vị trí: tổ biết NPL nào cắt bao nhiêu đoạn, dài bao nhiêu, cho vị trí nào, size nào.</summary>
    /// <summary>
    /// Trang "Phiếu cắt / cấp theo vị trí" (khổ ngang) giao cho tổ: mỗi NPL một khối; mỗi dòng = vị trí · cắt dài · SL / SP ·
    /// SL cần cắt / cấp · size dùng. Size trùng toàn bộ size của phiếu thì ghi "Mọi size của phiếu" cho gọn.
    /// </summary>
    static void CutPage(PageDescriptor p, DocRow d, CompanyInfo company, string qtyText, List<CutRow> cuts, List<DocLineRow> lines)
    {
        var multiVariant = cuts.Select(x => x.Variant).Distinct().Count() > 1;
        static HashSet<string> SizeSet(string s) => s.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split(':')[0].Trim()).ToHashSet();
        var allSizes = cuts.SelectMany(c => SizeSet(c.Sizes)).ToHashSet();
        // NPL theo size (mác size…) luôn ghi rõ từng size kèm số lượng – tổ phải cấp đúng mác cho từng size
        static bool SizeSpecific(CutRow r) => (r.Material + " " + r.MaterialName).Contains("SIZE", StringComparison.OrdinalIgnoreCase);
        string Sizes(CutRow r) => SizeSpecific(r) || !SizeSet(r.Sizes).SetEquals(allSizes) ? r.Sizes : allSizes.Count == 1 ? allSizes.First() : "Mọi size của phiếu";
        string Need(CutRow r) => r.Dim is not null ? $"{N(r.Pieces)} {(NplUnits.IsCount(r.Unit) ? r.Unit : "đoạn")}"
            : r.PerQty is not null && NplUnits.IsCount(r.Unit) ? $"{N(r.Pieces)} {r.Unit}" : $"{N(r.Usage)} {r.Unit}";
        string PerSp(CutRow r) => r.Dim is not null || (r.PerQty is not null && NplUnits.IsCount(r.Unit)) ? N(r.PerQty ?? 0) : $"{N(r.PerUsage)} {r.Unit}";

        p.Size(PageSizes.A4.Landscape()); p.MarginHorizontal(22); p.MarginVertical(18); p.DefaultTextStyle(x => x.FontFamily("Arial").FontSize(9));
        p.Header().PaddingBottom(4).Row(r =>
        {
            r.RelativeItem().Text(company.Name).Bold();
            r.RelativeItem().AlignRight().Text($"Kèm phiếu {d.DocNo} · Nơi nhận: {d.ToPlace}").Bold();
        });
        p.Content().Column(col =>
        {
            col.Item().AlignCenter().Text("PHIẾU CẮT / CẤP THEO VỊ TRÍ").FontSize(14).Bold();
            col.Item().AlignCenter().Text($"Đơn {d.OrderNo} · BOM {IssueScopes.Label(d.Scope)} · {qtyText}").FontSize(9);
            col.Item().PaddingTop(6).Table(t =>
            {
                t.ColumnsDefinition(cd =>
                {
                    cd.ConstantColumn(24); cd.RelativeColumn(2.3f); cd.RelativeColumn(2.2f); cd.ConstantColumn(62); cd.ConstantColumn(56); cd.ConstantColumn(96); cd.RelativeColumn(2.6f);
                });
                t.Header(h =>
                {
                    void H(string x, bool right = false)
                    {
                        var c = h.Cell().Background(Colors.Grey.Lighten2).Border(0.6f).BorderColor(Colors.Grey.Darken2).PaddingVertical(4).PaddingHorizontal(5);
                        (right ? c.AlignRight() : c.AlignLeft()).Text(x).Bold().FontSize(9);
                    }
                    H("#"); H("Nguyên phụ liệu"); H(multiVariant ? "Chủng loại · vị trí" : "Vị trí"); H("Cắt dài", true); H("SL / SP", true); H("SL cần cắt / cấp", true); H("Dùng cho size (số SP)");
                });
                var i = 0;
                foreach (var g in cuts.GroupBy(x => x.Material))
                {
                    i++;
                    var rows = g.ToList();
                    var shade = i % 2 == 0 ? Colors.Grey.Lighten4 : Colors.White;
                    var issued = lines.FirstOrDefault(l => l.Material == g.Key);
                    IContainer Cell(uint span = 1) => t.Cell().RowSpan(span).Background(shade).Border(0.6f).BorderColor(Colors.Grey.Darken2).PaddingVertical(2).PaddingHorizontal(5).AlignMiddle();
                    var first = rows[0];
                    Cell((uint)rows.Count).Text(i.ToString()).FontColor(Colors.Grey.Darken2);
                    Cell((uint)rows.Count).Column(cc =>
                    {
                        cc.Item().Text(first.MaterialName).SemiBold();
                        cc.Item().Text(g.Key + (issued is { Entered: true } ? $" · thực cấp {N(issued.Qty)} {issued.Unit}" : "")).FontSize(7.5f).FontColor(Colors.Grey.Darken2);
                    });
                    foreach (var r in rows)
                    {
                        Cell().Text((multiVariant ? r.Variant + " · " : "") + (r.Part.Length > 0 ? r.Part : "(chung)"));
                        Cell().AlignRight().Text(r.Dim is decimal dm ? $"{N(dm)} {r.DimUnit}" : "—");
                        Cell().AlignRight().Text(PerSp(r));
                        Cell().AlignRight().Text(Need(r)).Bold().FontSize(10);
                        Cell().Text(Sizes(r)).FontSize(8.5f);
                    }
                }
            });
            col.Item().PaddingTop(4).Text("SL cần cắt / cấp = SL / SP × số sản phẩm của phiếu, theo định mức (chưa gồm hao hụt). Thực cấp (đã gồm hao hụt) ghi dưới tên NPL.").Italic().FontSize(8).FontColor(Colors.Grey.Darken2);
            col.Item().PaddingTop(16).Row(r =>
            {
                foreach (var who in new[] { "Thủ kho", "Tổ trưởng nhận", "Người cắt / cấp" })
                    r.RelativeItem().Column(cc =>
                    {
                        cc.Item().AlignCenter().Text(who).Bold();
                        cc.Item().AlignCenter().Text("(Ký, ghi rõ họ tên)").Italic().FontSize(8);
                    });
            });
        });
        p.Footer().Row(fr => { fr.RelativeItem().Text(MachineIdentity.Stamp).FontSize(7).FontColor(Colors.Grey.Medium); fr.RelativeItem().AlignRight().Text(x => { x.Span($"{d.DocNo} · trang ").FontSize(8); x.CurrentPageNumber().FontSize(8); x.Span(" / ").FontSize(8); x.TotalPages().FontSize(8); }); });
    }
}
