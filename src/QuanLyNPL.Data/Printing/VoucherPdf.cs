using Microsoft.Data.Sqlite;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace QuanLyNPL.Data;

/// <summary>
/// In chứng từ kho NPL ra PDF khổ A4 có chỗ ký (mục 81). Mọi phiếu cùng một khung: số phiếu · tên + mục đích · ai giao, ai nhận · bảng số · chữ ký.
/// Phiếu cấp chỉ một trang; NPL phải cắt dài có thêm trang Phiếu cắt.
/// </summary>
public static class VoucherPdf
{
    /// <summary>Tên phiếu gọn (danh sách, tên tệp). Trên phiếu in dùng <see cref="Heading"/>.</summary>
    public static string Title(DocRow d) => d.Kind == TransferService.Kind ? (d.Type == "OUT" ? "PHIẾU XUẤT KHO (CHUYỂN NPL)" : "PHIẾU NHẬP KHO (NHẬN CHUYỂN NPL)") : d.Type switch
    {
        "IN" => d.SubKind == StockService.OpeningKind ? "PHIẾU NHẬP TỒN ĐẦU KỲ" : "PHIẾU NHẬP KHO", "RETURN" => IsRecall(d) ? "PHIẾU NHẬP KHO (THU HỒI VIỆC)" : "PHIẾU NHẬP KHO (TRẢ NPL)",
        "OUT" when StockService.OtherOutKinds.Any(k => k.Code == d.SubKind) => "PHIẾU XUẤT KHO (" + StockService.OtherOutLabel(d.SubKind).ToUpperInvariant() + ")",
        "OUT" => d.RefDocId is not null ? (d.SubKind == ExtraKind ? "PHIẾU XUẤT KHO (CẤP THÊM NGOÀI ĐỊNH MỨC)" : "PHIẾU XUẤT KHO (BÙ THIẾU)") : d.Scope is not null ? "PHIẾU XUẤT KHO (CẤP PHÁT NPL)" : "PHIẾU XUẤT KHO",
        "ADJUST_UP" => "PHIẾU ĐIỀU CHỈNH TĂNG", "ADJUST_DOWN" => "PHIẾU ĐIỀU CHỈNH GIẢM", _ => "CHỨNG TỪ KHO"
    };

    const string ExtraKind = "BU_HAO_HUT";

    /// <summary>Tên phiếu in ở giữa trang và dòng mục đích bên dưới.</summary>
    public static (string Title, string Purpose) Heading(DocRow d)
    {
        const string nhap = "PHIẾU NHẬP KHO NGUYÊN PHỤ LIỆU", xuat = "PHIẾU XUẤT KHO NGUYÊN PHỤ LIỆU";
        if (d.Kind == TransferService.Kind) return d.Type == "OUT" ? (xuat, "Chuyển NPL sang khách hàng khác") : (nhap, "Nhận NPL chuyển từ khách hàng khác");
        return d.Type switch
        {
            "IN" => (nhap, d.SubKind == StockService.OpeningKind ? "Tồn đầu kỳ" : d.Note ?? ""),
            "RETURN" => (nhap, IsRecall(d) ? "Thu hồi việc về kho" : "Trả NPL về kho"),
            "OUT" when StockService.OtherOutKinds.Any(k => k.Code == d.SubKind) => (xuat, StockService.OtherOutLabel(d.SubKind)),
            "OUT" when d.RefDocId is not null => (xuat, d.SubKind == ExtraKind ? ExtraIssue.Label : "Cấp bổ sung phần còn thiếu"),
            "OUT" when d.Scope is not null => (xuat, "Cấp cho sản xuất" + (Stages(d.Scope) is { Length: > 0 } st ? " · " + st : "")),
            "OUT" => (xuat, ""),
            "ADJUST_UP" => ("PHIẾU ĐIỀU CHỈNH TỒN KHO", "Điều chỉnh tăng"), "ADJUST_DOWN" => ("PHIẾU ĐIỀU CHỈNH TỒN KHO", "Điều chỉnh giảm"), _ => ("CHỨNG TỪ KHO", "")
        };
    }

    static string Stages(string scope)
    {
        var s = IssueScopes.Split(scope).Select(x => x switch { IssueScopes.ToCat => "cắt", IssueScopes.SanXuat => "may", IssueScopes.DongGoi => "đóng gói", _ => "" }).Where(x => x.Length > 0).ToList();
        return s.Count == 0 ? "" : "Khâu " + string.Join(", ", s);
    }

    /// <summary>Phiếu cấp phát (không phải bù / cấp thêm).</summary>
    static bool IsIssue(DocRow d) => d.Type == "OUT" && d.Scope is not null && d.RefDocId is null;

    /// <summary>Phiếu thu hồi việc về kho (RETURN ghi chú "Thu hồi việc: lý do", xem IssueService.CreateRecall).</summary>
    static bool IsRecall(DocRow d) => d.Type == "RETURN" && d.Note?.StartsWith("Thu hồi việc") == true;

    /// <summary>Khung số lượng in trên phiếu (chủng loại × size, chiếc): phiếu cấp phát = số cấp; phiếu thu hồi việc = số sản phẩm thu hồi (số dương).</summary>
    public static List<IssueCell> QtyCells(SqliteConnection c, DocRow d) =>
        IsIssue(d) ? IssueService.DocCells(c, d.Id)
        : IsRecall(d) ? IssueService.DocCells(c, d.Id).Select(x => x with { Qty = -x.Qty }).ToList() : new List<IssueCell>();

    static string N(decimal d) => AuditLog.N(d);

    /// <summary>
    /// Khối thông tin: ai giao / nhận, đơn hàng, kho, khách hàng, chứng từ, ghi chú. Mục trống không in.
    /// Địa chỉ, điện thoại chỉ in khi đã khai báo.
    /// </summary>
    public static List<PdfForm.InfoItem> Info(SqliteConnection c, DocRow d)
    {
        var custId = Db.Scalar(c, "SELECT customer_id FROM stock_doc WHERE id=$i", null, ("$i", d.Id)) as long?;
        var cust = custId is null ? null : Db.Scalar(c, "SELECT code||' – '||name FROM customer WHERE id=$k", null, ("$k", custId)) as string;
        var product = d.OrderId is long oid ? Db.Scalar(c, "SELECT p.code||' – '||p.name FROM \"order\" o JOIN product p ON p.id=o.product_id WHERE o.id=$o", null, ("$o", oid)) as string : null;
        var refNo = d.RefDocId is long rid ? Db.Scalar(c, "SELECT doc_no FROM stock_doc WHERE id=$i", null, ("$i", rid)) as string : null;
        string? Ct((string? address, string? phone) x) => Contacts.Text(x.address, x.phone);
        var custSub = Ct(Contacts.OfCustomer(c, custId)); var fromSub = Ct(Contacts.OfPlace(c, d.FromPlaceId));
        // Trả khách hàng chưa chọn nơi nhận: người nhận là khách hàng của phiếu (tên lấy ở Queries.Docs)
        var toSub = d.ToPlaceId is null && d.Type == "OUT" && d.SubKind == "TRA_KH" ? custSub : Ct(Contacts.OfPlace(c, d.ToPlaceId));
        var order = d.OrderNo.Length > 0 ? d.OrderNo + (product is null ? "" : $" · {product}") : null;
        PdfForm.InfoItem I(string k, string? v, string? sub = null) => new(k, v, sub);
        if (d.Type == "IN")
            return new()
            {   // ghi chú của phiếu nhập là lý do nhập – đã in ở dòng mục đích dưới tên phiếu
                I("Khách hàng", cust, custSub), I("Nhập cho đơn", order), I("Người giao", d.FromPlace, fromSub),
                I("Chứng từ của khách", d.InvoiceNo), I("Nhập vào kho", d.ToPlace, toSub), I("Ghi chú", d.SubKind == StockService.OpeningKind || d.Kind == TransferService.Kind ? d.Note : null)
            };
        if (d.Type == "RETURN" || d.Type.StartsWith("ADJUST"))
            return new()
            {
                I(d.Type == "RETURN" ? "Người giao" : "Từ", d.FromPlace, fromSub), I("Đơn hàng", order), I(d.Type == "RETURN" ? "Nhập vào kho" : "Đến", d.ToPlace, toSub),
                I("Khách hàng", cust), I("Phiếu gốc", refNo), I("Ghi chú", d.Note)
            };
        var note = d.SubKind == ExtraKind ? I("Lý do cấp thêm", d.Note?.Replace(ExtraIssue.Label + " – ", "")) : I("Ghi chú", d.Note);
        return new()
        {
            I("Người nhận", d.ToPlace.Length > 0 ? d.ToPlace : d.IssuePlace, toSub), I("Đơn hàng", order), I("Xuất từ kho", d.FromPlace, fromSub),
            I("Khách hàng", cust), I("Phiếu gốc", refNo), note
        };
    }

    /// <summary>
    /// Định mức một sản phẩm và dòng chú thích dưới tên NPL trên phiếu cấp: vị trí dùng, chỉ dùng cho chủng loại / size nào, định mức riêng từng size.
    /// Nhờ đó tổ may không cần trang định mức riêng.
    /// </summary>
    public static (string PerProduct, string Detail) LineNote(IReadOnlyList<CutRow> rows, IReadOnlyList<IssueCell> cells, IReadOnlyList<string> sizeOrder, Func<string, string> variantName)
    {
        if (rows.Count == 0) return ("", "");
        const string set = "Bộ";   // tên dòng bộ ở CutList
        var usage = rows.SelectMany(r => r.BySize.Keys.Select(z => (r.Variant, Size: z, r.Part, r.PerUsage))).ToList();
        int Seq(string z) => sizeOrder.ToList().IndexOf(z) is var i && i >= 0 ? i : 999;
        string Sizes(IEnumerable<string> zs) => string.Join(", ", zs.Distinct().OrderBy(Seq));
        var sum = usage.GroupBy(x => (x.Variant, x.Size)).ToDictionary(g => g.Key, g => g.Sum(x => x.PerUsage));
        var variants = usage.Select(x => x.Variant).Distinct().ToList();
        string Name(string v) => v == set ? "bộ" : variantName(v);

        // "S, M: 2; L: 3" – khác nhau giữa các chủng loại thì ghi kèm tên chủng loại
        string Split(IEnumerable<((string Variant, string Size) Key, decimal Value)> xs)
        {
            var by = xs.GroupBy(x => x.Key.Variant).Select(g => (v: g.Key, txt: g.Select(x => x.Value).Distinct().Count() == 1 ? N(g.First().Value)
                : string.Join("; ", g.GroupBy(x => x.Value).OrderBy(h => h.Min(x => Seq(x.Key.Size))).Select(h => $"{Sizes(h.Select(x => x.Key.Size))}: {N(h.Key)}")))).ToList();
            return by.Select(x => x.txt).Distinct().Count() == 1 ? by[0].txt : by.All(x => !x.txt.Contains(':')) ? string.Join("; ", by.Select(x => $"{Name(x.v)}: {x.txt}")) : string.Join("; ", by.Select(x => $"{Name(x.v)} [{x.txt}]"));
        }

        var even = sum.Values.Distinct().Count() == 1;
        var detail = new List<string>();
        var parts = usage.Where(x => x.Part.Length > 0).Select(x => x.Part).Distinct().ToList();
        var cut = rows.Any(r => r.Dim is not null);
        if (parts.Count > 0)
            detail.Add(cut || usage.Select(x => x.Part).Distinct().Count() == 1 ? string.Join(", ", parts)
                : string.Join(", ", usage.GroupBy(x => x.Part).Select(g => $"{(g.Key.Length > 0 ? g.Key : "chung")} ({Split(g.GroupBy(x => (x.Variant, x.Size)).Select(h => (h.Key, h.Sum(x => x.PerUsage))))})")));
        if (!even && !cut) detail.Add("định mức – " + Split(sum.Select(x => (x.Key, x.Value))));

        // chỉ dùng cho một phần sản phẩm của phiếu
        var pieces = cells.Where(x => x.Variant != IssueScopes.SetObject && x.Qty > 0).ToList();
        if (pieces.Count > 0 && !variants.Contains(set))
        {
            if (pieces.Select(x => x.Variant).Distinct().Except(variants).Any()) detail.Add("chỉ dùng cho " + string.Join(", ", variants.Select(Name)));
            var missing = pieces.Where(x => variants.Contains(x.Variant)).Select(x => x.Size).Distinct().Except(usage.Select(x => x.Size)).Any();
            if (missing) detail.Add("chỉ dùng cho size " + Sizes(usage.Select(x => x.Size)));
        }
        if (cut) detail.Add("xem Phiếu cắt");
        var text = string.Join(" · ", detail);
        return (even ? N(sum.Values.First()) + (variants.Contains(set) ? " / bộ" : "") : variants.Count > 1 && variants.All(v => sum.Where(x => x.Key.Variant == v).Select(x => x.Value).Distinct().Count() == 1) ? "theo loại" : "theo size",
            text.Length == 0 ? "" : char.ToUpper(text[0]) + text[1..]);
    }

    public static void Generate(SqliteConnection c, long docId, Stream output)
    {
        var q = new Queries(c);
        var d = q.Docs().FirstOrDefault(x => x.Id == docId) ?? throw new BusinessException("Phiếu không tồn tại.");
        var lines = q.DocLines(docId);
        var company = new CompanyInfo(c);
        var printNo = PrintLog.Next(c, "NPL", docId, d.DocNo);
        var isIssue = IsIssue(d);
        var (issueScope, issueSets) = isIssue ? IssueService.ScopeAndSets(c, docId) : ("", new List<(string, decimal)>());
        // số lượng phiếu theo ô chủng loại × size (chiếc) + dòng bộ; size theo thứ tự đơn, chủng loại theo khai báo mã hàng
        var cells = QtyCells(c, d);
        var sizes = cells.Count > 0 ? Db.Query(c, "SELECT l.default_size_code FROM order_line l JOIN stock_doc d ON d.order_id=l.order_id WHERE d.id=$d ORDER BY l.id",
            r => r.GetString(0), null, ("$d", docId)).Where(z => cells.Any(x => x.Size == z)).ToList() : new List<string>();
        var variants = cells.Count > 0 ? Db.Query(c, "SELECT v.code,v.name FROM variant v JOIN \"order\" o ON o.product_id=v.product_id JOIN stock_doc d ON d.order_id=o.id WHERE d.id=$d ORDER BY v.id",
            r => (Code: r.GetString(0), Name: r.GetString(1)), null, ("$d", docId)).Where(v => cells.Any(x => x.Variant == v.Code)).ToList() : new();
        string VariantName(string code) => variants.FirstOrDefault(v => v.Code == code).Name is { Length: > 0 } n && variants.Count(v => v.Name == n) == 1 ? n : code;
        var cellBy = cells.GroupBy(x => (x.Variant, x.Size)).ToDictionary(g => g.Key, g => g.First().Qty);
        decimal? Cell(string v, string z) => cellBy.TryGetValue((v, z), out var x) ? x : null;

        List<CutRow> cuts = new(); var carry = new Dictionary<string, (decimal demand, decimal previous)>();
        if (isIssue)
        {
            var iss = new IssueService(c, new OrderService(c), new StockService(c));
            var order = iss.MaterialOrder(docId);   // xếp dòng theo thứ tự NPL trong BOM (dễ soạn hàng hơn theo mã A→Z)
            lines = lines.OrderBy(l => order.IndexOf(l.Material) is var i && i >= 0 ? i : int.MaxValue).ThenBy(l => l.Material, StringComparer.Ordinal).ToList();
            cuts = iss.CutList(docId); carry = iss.CarryInfo(docId);
        }
        var mats = q.Materials().ToDictionary(m => m.Code);
        var notes = cuts.GroupBy(x => x.Material).ToDictionary(g => g.Key, g => LineNote(g.ToList(), cells, sizes, VariantName));
        var substs = q.Substitutes(docId);
        var hasDocQty = d.Type == "IN" && lines.Any(l => l.DocQty is not null);
        var isIn = d.Type is "IN" or "RETURN" or "ADJUST_UP";
        var status = d.Status == "DRAFT" ? "BẢN NHÁP – CHƯA XÁC NHẬN" : d.CancelledBy is not null ? "PHIẾU ĐÃ HỦY" : null;
        var cutPages = Split(cuts);

        string Detail(DocLineRow l)
        {
            var m = mats.GetValueOrDefault(l.Material);
            return string.Join(" · ", new[] { m?.Spec, m?.Color, l.EntryUnit is null ? null : "nhập " + l.EntryText, notes.GetValueOrDefault(l.Material).Detail }.Where(x => !string.IsNullOrWhiteSpace(x)));
        }

        // Cột số của từng loại phiếu: (tiêu đề, bề rộng, nội dung, đậm)
        var cols = new List<(string head, float width, Func<DocLineRow, string> text, bool bold)>();
        if (isIssue)
        {
            cols.Add(("Định mức / SP", 50, l => notes.GetValueOrDefault(l.Material).PerProduct ?? "", false));
            cols.Add(("Cần dùng", 52, l => N(Math.Round(carry.GetValueOrDefault(l.Material).demand, 2)), false));
            cols.Add(("Tổ đang giữ", 56, l => Holding(carry.GetValueOrDefault(l.Material).previous), false));
            cols.Add(("Phải cấp", 52, l => l.Suggested is decimal s ? N(s) : "", false));
            cols.Add(("Thực cấp", 56, l => l.Entered ? N(l.Qty) : "", true));
        }
        else if (hasDocQty)
        {
            cols.Add(("Theo chứng từ", 60, l => l.DocQty is decimal x ? N(x) : "", false));
            cols.Add(("Thực nhận", 60, l => N(l.Qty), true));
            cols.Add(("Lệch", 48, l => l.DocQty is decimal x ? Diff(l.Qty - x) : "", false));
        }
        else cols.Add((d.Type == "IN" ? "Thực nhận" : d.Type == "OUT" ? "Thực xuất" : "Số lượng", 70, l => l.Entered ? N(l.Qty) : "", true));
        var noteCol = !isIssue;   // phiếu cấp: chú thích nằm dưới tên NPL; phiếu khác có cột Ghi chú

        QuestPDF.Settings.License = LicenseType.Community;
        QuestPDF.Settings.CheckIfAllTextGlyphsAreAvailable = false;
        // Phiếu kèm trang cắt (khổ ngang): cả phiếu khổ ngang để in MỘT LƯỢT, không phải in tách trang dọc / trang ngang (mục 79)
        var wide = cutPages.Count > 0;
        Document.Create(doc =>
        {
            doc.Page(p =>
            {
                p.Size(wide ? PageSizes.A4.Landscape() : PageSizes.A4); p.MarginHorizontal(28); p.MarginVertical(wide ? 16 : 28); p.DefaultTextStyle(x => x.FontFamily("Arial").FontSize(wide ? 9 : 9.5f));
                PdfForm.VoucherHeader(p, company, d.DocNo, d.Date, printNo, status);
                p.Content().PaddingTop(wide ? 4 : 8).Column(col =>
                {
                    var (title, purpose) = Heading(d);
                    PdfForm.VoucherTitle(col, title, purpose, wide ? 14 : 15);
                    PdfForm.InfoBlock(col, Info(c, d), wide ? 1 : 2);
                    var numbered = cells.Count > 0;
                    if (sizes.Count > 0)
                    {
                        var rows = variants.Select(v => (VariantName(v.Code), (Func<string, decimal?>)(z => Cell(v.Code, z)))).ToList();
                        var title1 = isIssue ? "1. Cấp để làm" : "1. Sản phẩm thu hồi";
                        if (rows.Count > 0) PdfForm.SizeGrid(col, title1 + " (chiếc)", "Chủng loại", rows, sizes, pad: wide ? 2 : 3);
                        if (cells.Any(x => x.Variant == IssueScopes.SetObject))
                            PdfForm.SizeGrid(col, rows.Count > 0 ? "NPL khai theo bộ (bộ)" : title1 + " (bộ)", "", new[] { ("Số bộ", (Func<string, decimal?>)(z => Cell(IssueScopes.SetObject, z))) }, sizes, pad: wide ? 2 : 3);
                    }
                    else if (issueSets.Count > 0) PdfForm.SizeTable(col, "1. Cấp để làm: " + issueScope, issueSets, "Cộng");
                    if (numbered) PdfForm.Section(col, isIssue ? "2. Nguyên phụ liệu giao" : "2. Nguyên phụ liệu trả về", wide ? 6 : 9); else col.Item().PaddingTop(wide ? 6 : 10);

                    void Lines(IContainer box, int from, int count, bool head) => box.Table(t =>
                    {
                        t.ColumnsDefinition(cd =>
                        {
                            cd.ConstantColumn(26); cd.ConstantColumn(wide ? 100 : 76); cd.RelativeColumn(); cd.ConstantColumn(34);
                            foreach (var x in cols) cd.ConstantColumn(wide ? x.width + 10 : x.width);
                            if (noteCol) cd.RelativeColumn(0.7f);
                        });
                        if (head) t.Header(h =>
                        {
                            PdfForm.Head(h, "STT"); PdfForm.Head(h, "Mã NPL"); PdfForm.Head(h, "Tên, quy cách"); PdfForm.Head(h, "ĐVT");
                            foreach (var x in cols) PdfForm.Head(h, x.head);
                            if (noteCol) PdfForm.Head(h, "Ghi chú");
                        });
                        var i = from;
                        foreach (var l in lines.Skip(from).Take(count))
                        {
                            i++;
                            IContainer C() => PdfForm.Box(t.Cell().ShowEntire(), wide ? 1.5f : 2.5f);   // một dòng NPL không bị cắt đôi giữa hai trang
                            C().AlignCenter().Text(i.ToString()); C().Text(l.Material);
                            C().Column(cc =>
                            {
                                cc.Item().Text(l.MaterialName).SemiBold();
                                if (Detail(l) is { Length: > 0 } sub) cc.Item().Text(sub).FontSize(8).FontColor(Colors.Grey.Darken2);
                            });
                            C().AlignCenter().Text(l.Unit);
                            foreach (var x in cols) { var txt = C().AlignRight().Text(x.text(l)); if (x.bold) txt.Bold(); }
                            if (noteCol) C().Text(l.LineNote ?? "").FontSize(8.5f);
                        }
                    });
                    // Ba dòng NPL cuối đi liền chữ ký nên chữ ký không bao giờ đứng một mình một trang (BUG-04)
                    var tail = Math.Min(3, lines.Count);
                    var bodyEnd = 0;   // trang chứa dòng cuối của bảng chính
                    if (lines.Count > tail)
                    {
                        Lines(col.Item(), 0, lines.Count - tail, true);
                        col.Item().ShowIf(x => { bodyEnd = x.PageNumber; return false; });
                    }
                    col.Item().ShowEntire().Column(end =>
                    {
                        if (lines.Count > tail) Lines(end.Item().ShowIf(x => x.PageNumber != bodyEnd), 0, 0, true);   // khối cuối sang trang sau: nhắc lại tiêu đề cột
                        Lines(end.Item(), lines.Count - tail, tail, lines.Count == tail);
                        end.Item().PaddingTop(4).Text(t =>
                        {
                            t.DefaultTextStyle(x => x.FontSize(8.5f));
                            t.Span("Cộng: "); t.Span($"{lines.Count} mã NPL").Bold();
                            if (hasDocQty)
                            {
                                var less = lines.Count(l => l.DocQty > l.Qty); var more = lines.Count(l => l.DocQty < l.Qty);
                                t.Span(less + more == 0 ? " · nhận đủ theo chứng từ" : "" + (less > 0 ? $" · {less} mã nhận thiếu" : "") + (more > 0 ? $" · {more} mã nhận thừa" : "") + " so với chứng từ");
                            }
                            if (isIssue) t.Span(". Phải cấp = Cần dùng (đã gồm hao hụt) − NPL tổ đang giữ từ phiếu trước; NPL đếm theo cái / bộ / cuộn làm tròn lên.").FontColor(Colors.Grey.Darken2);
                        });
                        if (substs.Count > 0)
                        {
                            end.Item().PaddingTop(6).Text("Cấp NPL thay thế:").SemiBold();
                            foreach (var s in substs) end.Item().Text("• " + s.Text);
                        }
                        PdfForm.Signs(end.Item().PaddingTop(wide ? 8 : 18), isIn || d.Type == "ADJUST_DOWN" ? Signatures.Receipt : Signatures.Issue, company.Operator, space: wide ? 34 : 48);
                    });
                });
                PdfForm.Footer(p, d.DocNo);
            });
            foreach (var page in cutPages) doc.Page(p => CutPage(p, c, d, company, status, page.Rows, lines, cells, sizes, VariantName));
        }).GeneratePdf(output);
    }

    static string Holding(decimal previous) => previous == 0 ? "–" : (previous > 0 ? "dư " : "thiếu ") + N(Math.Abs(Math.Round(previous, 2)));
    static string Diff(decimal x) => x == 0 ? "–" : (x > 0 ? "+" : "−") + N(Math.Abs(x));

    public const string CutTitle = "PHIẾU CẮT NGUYÊN PHỤ LIỆU";
    /// <summary>Trang kèm phiếu cấp: Phiếu cắt (chỉ dòng BOM có cắt dài).</summary>
    public sealed record DetailPage(string Title, List<CutRow> Rows);

    /// <summary>Các trang in kèm phiếu cấp: chỉ Phiếu cắt, khi có NPL phải cắt dài. Vị trí và định mức của NPL khác in ngay trên phiếu.</summary>
    public static List<DetailPage> DetailPages(SqliteConnection c, long docId)
    {
        var d = new Queries(c).Docs().FirstOrDefault(x => x.Id == docId);
        return d is null || !IsIssue(d) ? new() : Split(new IssueService(c, new OrderService(c), new StockService(c)).CutList(docId));
    }

    static List<DetailPage> Split(List<CutRow> cuts) => cuts.Any(r => r.Dim is not null) ? new() { new(CutTitle, cuts.Where(r => r.Dim is not null).ToList()) } : new();

    /// <summary>Phiếu cắt có tối đa bấy nhiêu size thì mỗi size một cột (số đoạn); nhiều hơn thì gộp một cột chữ.</summary>
    public const int CutSizeColumnsMax = 8;

    /// <summary>Phiếu cắt (khổ ngang): mỗi vị trí một dòng – cắt dài bao nhiêu, mỗi size bao nhiêu đoạn, tổng đoạn, tổng mét, thực cấp, ô đánh dấu đã cắt.</summary>
    static void CutPage(PageDescriptor p, SqliteConnection c, DocRow d, CompanyInfo company, string? status, List<CutRow> cuts, List<DocLineRow> lines, List<IssueCell> cells, List<string> sizeOrder, Func<string, string> variantName)
    {
        var used = cuts.SelectMany(x => x.BySize.Keys).Distinct().ToList();
        var sizeCols = sizeOrder.Where(used.Contains).Concat(used.Where(z => !sizeOrder.Contains(z))).ToList();
        var byColumn = sizeCols.Count <= CutSizeColumnsMax;
        var pieces = cells.Where(x => x.Variant != IssueScopes.SetObject).ToList();
        var names = pieces.Select(x => x.Variant).Distinct().ToList();
        var multi = cuts.Select(x => x.Variant).Distinct().Count() > 1 || names.Count > 1;
        string For(CutRow r) => (multi ? (r.Variant == "Bộ" ? "Bộ" : variantName(r.Variant)) + " · " : "") + (r.Part.Length > 0 ? r.Part : "(chung)");
        var metres = cuts.All(r => r.Unit == "m");
        var mats = new Queries(c).Materials().ToDictionary(m => m.Code);

        p.Size(PageSizes.A4.Landscape()); p.MarginHorizontal(28); p.MarginVertical(16); p.DefaultTextStyle(x => x.FontFamily("Arial").FontSize(9));
        PdfForm.VoucherHeader(p, company, d.DocNo, d.Date, null, status);
        p.Content().Column(col =>
        {
            PdfForm.VoucherTitle(col, CutTitle, "Kèm phiếu xuất kho " + d.DocNo, 14);
            var target = pieces.Count > 0 ? $"{string.Join(", ", names.Select(variantName))} · {N(pieces.Sum(x => x.Qty))} sản phẩm" : $"{N(cells.Sum(x => x.Qty))} bộ";
            var info = Info(c, d);
            PdfForm.InfoBlock(col, new[] { info.First(x => x.Label == "Người nhận") with { Sub = null }, info.First(x => x.Label == "Đơn hàng"), new PdfForm.InfoItem("Cắt cho", target), info.First(x => x.Label == "Khách hàng") }, 1);
            col.Item().PaddingTop(8).Table(t =>
            {
                t.ColumnsDefinition(cd =>
                {
                    cd.ConstantColumn(26); cd.RelativeColumn(2); cd.RelativeColumn(1.7f); cd.ConstantColumn(54); cd.ConstantColumn(46);
                    if (byColumn) foreach (var _ in sizeCols) cd.ConstantColumn(44); else cd.RelativeColumn(2.6f);
                    cd.ConstantColumn(46); cd.ConstantColumn(54); cd.ConstantColumn(56); cd.ConstantColumn(38);
                });
                t.Header(h =>
                {
                    PdfForm.Head(h, "STT"); PdfForm.Head(h, "Nguyên phụ liệu"); PdfForm.Head(h, "Vị trí"); PdfForm.Head(h, "Cắt dài"); PdfForm.Head(h, "Số đoạn / SP");
                    // một chủng loại: ghi luôn số sản phẩm của size dưới tên size
                    if (byColumn) foreach (var z in sizeCols) PdfForm.Head(h, z, names.Count == 1 ? $"{N(pieces.Where(x => x.Size == z).Sum(x => x.Qty))} SP" : null); else PdfForm.Head(h, "Số đoạn theo size");
                    PdfForm.Head(h, "Tổng đoạn"); PdfForm.Head(h, metres ? "Tổng mét" : "Cần dùng"); PdfForm.Head(h, "Thực cấp"); PdfForm.Head(h, "Đã cắt");
                });
                var i = 0;
                foreach (var g in cuts.GroupBy(x => x.Material))
                {
                    i++;
                    var rows = g.ToList(); var span = (uint)rows.Count;
                    var issued = lines.FirstOrDefault(l => l.Material == g.Key); var spec = mats.GetValueOrDefault(g.Key)?.Spec;
                    IContainer C(uint s = 1) => PdfForm.Box(t.Cell().RowSpan(s), 2);
                    C(span).AlignCenter().Text(i.ToString());
                    C(span).Column(cc =>
                    {
                        cc.Item().Text(rows[0].MaterialName).SemiBold();
                        cc.Item().Text(g.Key + (string.IsNullOrWhiteSpace(spec) ? "" : " · " + spec)).FontSize(8).FontColor(Colors.Grey.Darken2);
                    });
                    for (var k = 0; k < rows.Count; k++)
                    {
                        var r = rows[k];
                        string Pieces(string z) => r.PerQty is decimal pq && r.BySize.TryGetValue(z, out var sp) ? N(pq * sp) : "";   // ô trống = không dùng ở size đó
                        C().Text(For(r));
                        C().AlignRight().Text($"{N(r.Dim!.Value)} {r.DimUnit}").Bold();
                        C().AlignRight().Text(r.PerQty is decimal q ? N(q) : "");
                        if (byColumn) foreach (var z in sizeCols) C().AlignRight().Text(Pieces(z));
                        else C().Text(string.Join(", ", sizeCols.Where(r.BySize.ContainsKey).Select(z => $"{z}: {Pieces(z)}"))).FontSize(8);
                        C().AlignRight().Text(N(r.Pieces)).Bold();
                        C().AlignRight().Text(N(Math.Round(r.Usage, 2)) + (metres ? "" : " " + r.Unit));
                        if (k == 0) C(span).AlignRight().Text(issued is { Entered: true } ? $"{N(issued.Qty)} {issued.Unit}" : "").Bold();
                        C().Text("");
                    }
                }
            });
            col.Item().PaddingTop(4).Text("Số trong cột size là số đoạn phải cắt, theo định mức, chưa gồm hao hụt. Thực cấp đã gồm hao hụt. Ô \"Đã cắt\" để người cắt đánh dấu khi xong.").FontSize(8.5f).FontColor(Colors.Grey.Darken2);
            PdfForm.Signs(col.Item().PaddingTop(12), Signatures.Handover, company.Operator, space: 34);
        });
        PdfForm.Footer(p, d.DocNo);
    }
}
