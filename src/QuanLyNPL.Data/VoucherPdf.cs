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
        "IN" => d.SubKind == StockService.OpeningKind ? "PHIẾU NHẬP TỒN ĐẦU KỲ" : "PHIẾU NHẬP KHO", "RETURN" => IsRecall(d) ? "PHIẾU NHẬP KHO (THU HỒI VIỆC)" : "PHIẾU NHẬP KHO (TRẢ NPL)",
        "OUT" when StockService.OtherOutKinds.Any(k => k.Code == d.SubKind) => "PHIẾU XUẤT KHO (" + StockService.OtherOutLabel(d.SubKind).ToUpperInvariant() + ")",
        "OUT" => d.RefDocId is not null ? (d.SubKind == "BU_HAO_HUT" ? "PHIẾU XUẤT KHO (CẤP THÊM NGOÀI ĐỊNH MỨC)" : "PHIẾU XUẤT KHO (BÙ THIẾU)") : d.Scope is not null ? "PHIẾU XUẤT KHO (CẤP PHÁT NPL)" : "PHIẾU XUẤT KHO",
        "ADJUST_UP" => "PHIẾU ĐIỀU CHỈNH TĂNG", "ADJUST_DOWN" => "PHIẾU ĐIỀU CHỈNH GIẢM", _ => "CHỨNG TỪ KHO"
    };

    /// <summary>Phiếu cấp phát (không phải bù / cấp thêm).</summary>
    static bool IsIssue(DocRow d) => d.Type == "OUT" && d.Scope is not null && d.RefDocId is null;

    /// <summary>Phiếu thu hồi việc về kho (RETURN ghi chú "Thu hồi việc: lý do", xem IssueService.CreateRecall).</summary>
    static bool IsRecall(DocRow d) => d.Type == "RETURN" && d.Note?.StartsWith("Thu hồi việc") == true;

    /// <summary>Khung số lượng in trên phiếu (chủng loại × size, chiếc): phiếu cấp phát = số cấp; phiếu thu hồi việc = số sản phẩm thu hồi (số dương).</summary>
    public static List<IssueCell> QtyCells(SqliteConnection c, DocRow d) =>
        d.Type == "OUT" && d.Scope is not null && d.RefDocId is null ? IssueService.DocCells(c, d.Id)
        : IsRecall(d) ? IssueService.DocCells(c, d.Id).Select(x => x with { Qty = -x.Qty }).ToList() : new List<IssueCell>();

    static string N(decimal d) => d.ToString("#,##0.####", new System.Globalization.NumberFormatInfo { NumberDecimalSeparator = ",", NumberGroupSeparator = "." });

    public static void Generate(SqliteConnection c, long docId, Stream output)
    {
        var q = new Queries(c);
        var d = q.Docs().FirstOrDefault(x => x.Id == docId) ?? throw new BusinessException("Phiếu không tồn tại.");
        var lines = q.DocLines(docId);
        var company = new CompanyInfo(c);
        var printNo = PrintLog.Next(c, "NPL", docId, d.DocNo);
        var cust = Db.Query(c, "SELECT k.code||' – '||k.name FROM stock_doc s JOIN customer k ON k.id=s.customer_id WHERE s.id=$i", r => r.GetString(0), null, ("$i", docId)).FirstOrDefault() ?? "";
        var custId = Db.Scalar(c, "SELECT customer_id FROM stock_doc WHERE id=$i", null, ("$i", docId)) as long?;
        var custContact = Contacts.OfCustomer(c, custId);
        var fromContact = Contacts.OfPlace(c, d.FromPlaceId);
        // Trả khách hàng chưa chọn nơi nhận: nơi nhận là khách hàng của phiếu (tên lấy ở Queries.Docs) – in địa chỉ / ĐT của khách
        var toContact = d.ToPlaceId is null && d.Type == "OUT" && d.SubKind == "TRA_KH" ? Contacts.OfCustomer(c, Db.Scalar(c, "SELECT customer_id FROM stock_doc WHERE id=$i", null, ("$i", docId)) as long?) : Contacts.OfPlace(c, d.ToPlaceId);
        var product = d.OrderId is long oid ? Db.Query(c, "SELECT p.code||' – '||p.name FROM \"order\" o JOIN product p ON p.id=o.product_id WHERE o.id=$o", r => r.GetString(0), null, ("$o", oid)).FirstOrDefault() : null;
        var refNo = d.RefDocId is long rid ? q.Docs().FirstOrDefault(x => x.Id == rid)?.DocNo : null;
        var isIssue = IsIssue(d);
        var qtyText = isIssue ? IssueService.Describe(c, docId) : "";
        var (issueScope, issueSets) = isIssue ? IssueService.ScopeAndSets(c, docId) : ("", new List<(string, decimal)>());
        // số lượng phiếu theo ô chủng loại × size (chiếc) + dòng bộ; size theo thứ tự đơn, chủng loại theo khai báo mã hàng
        var issueCells = QtyCells(c, d);
        var recall = IsRecall(d);
        var orderSizes = issueCells.Count > 0 ? Db.Query(c, "SELECT l.default_size_code FROM order_line l JOIN stock_doc d ON d.order_id=l.order_id WHERE d.id=$d ORDER BY l.id",
            r => r.GetString(0), null, ("$d", docId)).Where(z => issueCells.Any(x => x.Size == z)).ToList() : new List<string>();
        var cellRows = issueCells.Count > 0 ? Db.Query(c, "SELECT v.code,v.name FROM variant v JOIN \"order\" o ON o.product_id=v.product_id JOIN stock_doc d ON d.order_id=o.id WHERE d.id=$d ORDER BY v.id",
            r => (r.GetString(0), r.GetString(1)), null, ("$d", docId)).Where(v => issueCells.Any(x => x.Variant == v.Item1)).ToList() : new List<(string, string)>();
        var cellBy = issueCells.GroupBy(x => (x.Variant, x.Size)).ToDictionary(g => g.Key, g => g.First().Qty);
        var setBy = issueCells.Where(x => x.Variant == IssueScopes.SetObject).ToDictionary(x => x.Size, x => x.Qty);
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
        var wide = cuts.Count > 0;
        Document.Create(doc => { doc.Page(p =>
        {
            // Phiếu cấp có trang chi tiết (khổ ngang): cả phiếu khổ ngang để in MỘT LƯỢT, không phải in tách trang dọc / trang ngang (mục 79).
            // Khổ ngang thấp hơn nên bố cục gọn (lề, cỡ chữ, chỗ ký); ba dòng NPL cuối đi liền chữ ký nên chữ ký không bao giờ đứng một mình một trang (BUG-04).
            p.Size(wide ? PageSizes.A4.Landscape() : PageSizes.A4); p.MarginHorizontal(28); p.MarginVertical(wide ? 16 : 28); p.DefaultTextStyle(x => x.FontFamily("Arial").FontSize(wide ? 9 : 10));
            p.Header().Row(r =>
            {
                r.RelativeItem().Column(col =>
                {
                    PdfForm.Company(col, company);
                });
                r.ConstantItem(170).AlignRight().Column(col =>
                {
                    col.Item().AlignRight().Text($"Số: {d.DocNo}").Bold();
                    col.Item().AlignRight().Text(PdfForm.Date(date));
                    PdfForm.PrintMark(col, printNo);
                    if (d.Status == "DRAFT") col.Item().AlignRight().Text("BẢN NHÁP – CHƯA XÁC NHẬN").FontColor(Colors.Red.Medium).Bold();
                });
            });
            p.Content().PaddingTop(wide ? 2 : 14).Column(col =>
            {
                col.Item().AlignCenter().Text(Title(d)).FontSize(wide ? 14 : 16).Bold();
                col.Item().PaddingTop(wide ? 4 : 10).Table(t =>
                {
                    t.ColumnsDefinition(cd => { cd.ConstantColumn(90); cd.RelativeColumn(); cd.ConstantColumn(80); cd.RelativeColumn(); });
                    void Pair(string k, string? v) { t.Cell().PaddingVertical(wide ? 1 : 2).Text(k).FontColor(Colors.Grey.Darken2); t.Cell().PaddingVertical(wide ? 1 : 2).PaddingRight(12).Text(v ?? "").SemiBold(); }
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
                    if (isIssue || (d.Scope is not null && d.Scope != IssueScopes.Place)) { Pair("Loại BOM:", Scope(d.Scope)); if (!wide) Pair("", ""); }   // khổ ngang: Loại BOM và Ghi chú chung một hàng
                    if (refNo is not null) { Pair("Phiếu gốc:", refNo); Pair("", ""); }
                    if (d.InvoiceNo is not null) { Pair("Số hóa đơn KH:", d.InvoiceNo); Pair("", ""); }
                    if (d.SubKind == "BU_HAO_HUT") Pair("Lý do cấp thêm:", d.Note?.Replace(ExtraIssue.Label + " – ", "")); else Pair(d.Type == "IN" ? "Lý do nhập:" : "Ghi chú:", d.Note); if (!wide) Pair("", "");
                });
                if (qtyText.Length > 0)
                {   // khung riêng: phạm vi cấp + bảng số bộ theo size (không dồn một dòng)
                    col.Item().PaddingTop(8).Text(t => { t.Span("Phạm vi cấp: ").SemiBold(); t.Span(issueScope); });
                    if (orderSizes.Count > 0)
                        PdfForm.MatrixTable(col, "Số lượng cấp – chủng loại × size", cellRows, orderSizes, (v, z) => cellBy.TryGetValue((v, z), out var q) ? q : null,
                            setBy.Count == 0 ? null : ("Bộ (BOM theo bộ)", z => setBy.TryGetValue(z, out var q) ? q : null));
                    else PdfForm.SizeTable(col, "Số bộ cấp theo size", issueSets, "Tổng");
                }
                else if (recall && orderSizes.Count > 0)   // phiếu thu hồi việc: số sản phẩm chưa làm trả về (giao nhận giữa nơi trả và kho)
                    PdfForm.MatrixTable(col, "Số sản phẩm thu hồi – chủng loại × size", cellRows, orderSizes, (v, z) => cellBy.TryGetValue((v, z), out var q) ? q : null,
                        setBy.Count == 0 ? null : ("Bộ (BOM theo bộ)", z => setBy.TryGetValue(z, out var q) ? q : null));
                var carry = isIssue ? new IssueService(c, new OrderService(c), new StockService(c)).CarryInfo(docId) : new();
                void Lines(IContainer box, int from, int count, bool head) => box.Table(t =>
                {
                    t.ColumnsDefinition(cd =>
                    {
                        cd.ConstantColumn(26); cd.RelativeColumn(); cd.ConstantColumn(36);
                        if (isIssue) { cd.ConstantColumn(64); cd.ConstantColumn(64); cd.ConstantColumn(62); }
                        cd.ConstantColumn(66);
                        if (cuts.Count > 0) cd.RelativeColumn(0.55f);   // khổ ngang: cột ghi chú để tổ ghi tay
                    });
                    if (head) t.Header(h => {
                    void H(string x) => h.Cell().Background(Colors.Grey.Lighten3).Border(0.5f).BorderColor(Colors.Grey.Darken1).Padding(3).AlignCenter().AlignMiddle().Text(x).Bold().FontSize(9);
                    H("STT"); H("Nguyên phụ liệu"); H("ĐVT");
                    if (isIssue) { H("Nhu cầu phiếu"); H("Nơi nhận đang dư (+) / thiếu (−)"); H("Đề xuất"); }
                    H(isIssue ? "Thực cấp" : "Số lượng");
                    if (cuts.Count > 0) H("Ghi chú");
                    });
                    var i = from;
                    foreach (var l in lines.Skip(from).Take(count))
                    {
                        i++;
                        IContainer C() => t.Cell().Border(0.5f).BorderColor(Colors.Grey.Darken1).PaddingVertical(wide && lines.Count > 10 ? 1 : 2.5f).PaddingHorizontal(4).AlignMiddle();
                        C().AlignCenter().Text(i.ToString());
                        if (wide) C().Text(t2 => { t2.Span(l.MaterialName).SemiBold(); t2.Span($"  {l.Material}").FontSize(7.5f).FontColor(Colors.Grey.Darken2); });   // một dòng để đủ chỗ trên khổ ngang
                        else C().Column(cc =>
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
                var tail = Math.Min(3, lines.Count);   // các dòng cuối + ghi chú + chữ ký: một khối không tách trang
                if (lines.Count > tail) Lines(col.Item().PaddingTop(wide ? 6 : 10), 0, lines.Count - tail, true);
                col.Item().PaddingTop(lines.Count > tail ? 0 : wide ? 6 : 10).ShowEntire().Column(end =>
                {
                    if (lines.Count > tail) Lines(end.Item().ShowIf(x => x.PageNumber > 1), 0, 0, true);   // khối cuối sang trang sau: nhắc lại tiêu đề cột
                    Lines(end.Item(), lines.Count - tail, tail, lines.Count == tail);
                    if (isIssue)
                        end.Item().PaddingTop(3).Text("Đề xuất = Nhu cầu phiếu − Dư phiếu cũ của nơi nhận (thiếu phiếu cũ thì cộng thêm); NPL đếm theo cái / bộ / cuộn làm tròn lên.").Italic().FontSize(8).FontColor(Colors.Grey.Darken2);
                    end.Item().PaddingTop(4).Text($"Tổng số dòng: {lines.Count}").Italic().FontSize(9);
                    if (substs.Count > 0)
                    {
                        end.Item().PaddingTop(8).Text("Cấp NPL thay thế:").SemiBold();
                        foreach (var s in substs) end.Item().Text("• " + s.Text);
                    }
                    PdfForm.Signs(end.Item().PaddingTop(wide ? 8 : 26), isIn || d.Type == "ADJUST_DOWN" ? Signatures.Receipt : Signatures.Issue, company.Operator, space: wide ? 34 : 48);
                });
            });
            PdfForm.Footer(p);
        });
        var products = issueCells.Where(x => x.Variant != IssueScopes.SetObject).Sum(x => x.Qty);
        var cutHead = products > 0 ? $"{issueScope} · {AuditLog.N(products)} sản phẩm" : issueSets.Count > 0 ? $"{issueScope} · {AuditLog.N(issueSets.Sum(x => x.Item2))} bộ" : qtyText;   // đầu trang 2: gọn
        foreach (var page in Split(cuts))   // NPL có cắt dài: trang Phiếu Cắt NPL; NPL không cắt: trang riêng Phiếu cấp NPL theo định mức (mục 74)
            doc.Page(p => CutPage(p, d, company, cutHead, page, lines, orderSizes.Count > 0 ? orderSizes : issueSets.Select(x => x.Item1).ToList()));
        }).GeneratePdf(output);
    }

    public const string CutTitle = "PHIẾU CẮT NPL", PlaceTitle = "PHIẾU CẤP NPL THEO ĐỊNH MỨC";
    /// <summary>Một trang chi tiết kèm phiếu cấp: Phiếu Cắt NPL (dòng BOM có cắt dài) hoặc Phiếu cấp NPL theo định mức (NPL không cắt).</summary>
    public sealed record DetailPage(string Title, List<CutRow> Rows) { public bool Cutting => Title == CutTitle; }

    /// <summary>Các trang chi tiết in kèm phiếu cấp (trang không có dòng nào thì không in).</summary>
    public static List<DetailPage> DetailPages(SqliteConnection c, long docId)
    {
        var d = new Queries(c).Docs().FirstOrDefault(x => x.Id == docId);
        return d is null || !IsIssue(d) ? new() : Split(new IssueService(c, new OrderService(c), new StockService(c)).CutList(docId));
    }

    static List<DetailPage> Split(List<CutRow> cuts) =>
        new[] { new DetailPage(CutTitle, cuts.Where(r => r.Dim is not null).ToList()), new DetailPage(PlaceTitle, cuts.Where(r => r.Dim is null).ToList()) }
            .Where(p => p.Rows.Count > 0).ToList();

    /// <summary>
    /// Trang chi tiết (khổ ngang) giao cho tổ: mỗi NPL một khối; mỗi dòng = vị trí · (cắt dài – chỉ Phiếu cắt) · SL / SP · SL cần cắt / cấp · size dùng.
    /// Size trùng toàn bộ size của phiếu thì ghi "Mọi size của phiếu" cho gọn.
    /// </summary>
    /// <summary>Phiếu có tối đa bấy nhiêu size thì trang chi tiết cắt dùng mỗi size một cột (số SP); nhiều hơn thì một cột chữ "Dùng cho size".</summary>
    public const int CutSizeColumnsMax = 8;

    static void CutPage(PageDescriptor p, DocRow d, CompanyInfo company, string qtyText, DetailPage page, List<DocLineRow> lines, List<string> sizeOrder)
    {
        var cuts = page.Rows; var cutting = page.Cutting;
        // các size có trong chi tiết cắt, theo thứ tự size của phiếu (lưới size); size lạ (nếu có) xếp sau
        static Dictionary<string, string> SizeQty(string s) => s.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Split(':')).Where(a => a.Length == 2).GroupBy(a => a[0].Trim()).ToDictionary(g => g.Key, g => g.First()[1].Trim());
        var used = cuts.SelectMany(c => SizeQty(c.Sizes).Keys).Distinct().ToList();
        var sizeCols = sizeOrder.Where(used.Contains).Concat(used.Where(z => !sizeOrder.Contains(z))).ToList();
        var byColumn = sizeCols.Count > 0 && sizeCols.Count <= CutSizeColumnsMax;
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
            col.Item().AlignCenter().Text(page.Title).FontSize(14).Bold();
            col.Item().AlignCenter().Text($"Đơn {d.OrderNo} · BOM {IssueScopes.Label(d.Scope)} · {qtyText}").FontSize(9);
            col.Item().PaddingTop(6).Table(t =>
            {
                t.ColumnsDefinition(cd =>
                {
                    cd.ConstantColumn(24); cd.RelativeColumn(2.3f); cd.RelativeColumn(2.2f); if (cutting) cd.ConstantColumn(62); cd.ConstantColumn(56); cd.ConstantColumn(96);
                    if (byColumn) foreach (var _ in sizeCols) cd.ConstantColumn(46); else cd.RelativeColumn(2.6f);
                });
                t.Header(h =>
                {
                    void H(string x, bool right = false, bool size = false)
                    {
                        var c = h.Cell().Background(Colors.Grey.Lighten2).Border(0.6f).BorderColor(Colors.Grey.Darken2).PaddingVertical(4).PaddingHorizontal(size ? 2 : 5);
                        (size ? c.AlignCenter() : right ? c.AlignRight() : c.AlignLeft()).Text(x).Bold().FontSize(size ? 8.5f : 9);
                    }
                    H("#"); H("Nguyên phụ liệu"); H(multiVariant ? "Chủng loại · vị trí" : "Vị trí"); if (cutting) H("Cắt dài", true); H("SL / SP", true); H(cutting ? "SL cần cắt" : "SL cần cấp", true);
                    if (byColumn) foreach (var z in sizeCols) H(z, size: true); else H("Dùng cho size (số SP)");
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
                        if (cutting) Cell().AlignRight().Text(r.Dim is decimal dm ? $"{N(dm)} {r.DimUnit}" : "—");
                        Cell().AlignRight().Text(PerSp(r));
                        Cell().AlignRight().Text(Need(r)).Bold().FontSize(10);
                        if (byColumn) { var q = SizeQty(r.Sizes); foreach (var z in sizeCols) Cell().AlignRight().Text(q.TryGetValue(z, out var v) ? v : "").FontSize(9); }   // ô trống = không dùng ở size đó
                        else Cell().Text(Sizes(r)).FontSize(8.5f);
                    }
                }
            });
            col.Item().PaddingTop(4).Text((cutting ? "SL cần cắt" : "SL cần cấp") + " = SL / SP × số sản phẩm của phiếu, theo định mức (chưa gồm hao hụt). Thực cấp (đã gồm hao hụt) ghi dưới tên NPL." +
                (cutting ? " NPL không cắt: xem Phiếu cấp NPL theo định mức." : "")).Italic().FontSize(8).FontColor(Colors.Grey.Darken2);
            PdfForm.Signs(col.Item().PaddingTop(16), Signatures.Handover, company.Operator, space: 36);
        });
        PdfForm.Footer(p, d.DocNo);
    }
}
