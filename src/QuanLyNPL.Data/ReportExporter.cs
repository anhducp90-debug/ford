using ClosedXML.Excel;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace QuanLyNPL.Data;

public static class ReportExporter
{
    public static void ToExcel(ReportTable t, Stream output, ReportOrg? org = null)
    {
        if (t.Dept is not null) { FormExcel(t, output, org); return; }
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet(Sheet(t.Title));
        ws.Cell(1, 1).SetValue(t.Title).Style.Font.SetBold().Font.SetFontSize(14);
        var r = 2;
        foreach (var f in t.Filters) ws.Cell(r++, 1).SetValue(f);
        r++;
        for (var i = 0; i < t.Headers.Count; i++)
            ws.Cell(r, i + 1).SetValue(t.Headers[i]).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.LightGray);
        foreach (var row in t.Rows)
        {
            r++;
            for (var i = 0; i < row.Length; i++)
            {
                var cell = ws.Cell(r, i + 1);
                switch (row[i])
                {
                    case decimal d: cell.SetValue(d); cell.Style.NumberFormat.Format = "#,##0.00"; break;
                    case null: break;
                    default: cell.SetValue(row[i]!.ToString()); break;
                }
            }
        }
        ws.Columns().AdjustToContents();
        wb.SaveAs(output);
    }

    public static void ToPdf(ReportTable t, Stream output, ReportOrg? org = null)
    {
        if (t.Dept is not null) { FormPdf(t, output, org); return; }
        QuestPDF.Settings.License = LicenseType.Community;
        QuestPDF.Settings.CheckIfAllTextGlyphsAreAvailable = false;   // máy không có font vẫn xuất được (thiếu dấu thay vì lỗi)
        Document.Create(doc => doc.Page(p =>
        {
            p.Size(PageSizes.A4.Landscape()); p.Margin(25); p.DefaultTextStyle(x => x.FontFamily("Arial").FontSize(9));   // Arial hỗ trợ tiếng Việt trên Windows
            p.Header().Column(col =>
            {
                col.Item().Text(t.Title).Bold().FontSize(15);
                foreach (var f in t.Filters) col.Item().Text(f);
            });
            p.Content().PaddingTop(8).Table(tb =>
            {
                // cột số canh phải (cả tiêu đề) để dễ so hàng đơn vị
                var num = t.Headers.Select((_, i) => t.Rows.Any(r => i < r.Length && r[i] is decimal or int or long or double)).ToArray();
                tb.ColumnsDefinition(cd => { foreach (var _ in t.Headers) cd.RelativeColumn(); });
                tb.Header(h => { for (var i = 0; i < t.Headers.Count; i++) { var hc = h.Cell().Background(Colors.Grey.Lighten2).Padding(3); (num[i] ? hc.AlignRight() : hc).Text(t.Headers[i]).Bold(); } });
                foreach (var row in t.Rows)
                    for (var i = 0; i < row.Length; i++)
                    {
                        var v = row[i];
                        var cell = tb.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(3);
                        (i < num.Length && num[i] ? cell.AlignRight() : cell).Text(v switch { decimal d => AuditLog.N(d), double db => AuditLog.N((decimal)db), _ => v?.ToString() ?? "" });
                    }
            });
            p.Footer().Row(fr => { fr.RelativeItem().Text(MachineIdentity.Stamp).FontSize(7).FontColor(Colors.Grey.Medium); fr.RelativeItem().AlignRight().Text(x => { x.Span("Trang "); x.CurrentPageNumber(); x.Span(" / "); x.TotalPages(); }); });
        })).GeneratePdf(output);
    }

    // ---------- Mẫu báo cáo đầy đủ (báo cáo có bộ phận, vd. Kho thành phẩm) ----------
    public static IReadOnlyList<string> DefaultSigners => Signatures.Report;

    /// <summary>Cột cộng được: toàn số, không phải tỷ lệ % / số thứ tự.</summary>
    /// <summary>
    /// Cột cộng được (giống dòng tổng trên màn hình): toàn số; không cộng tỷ lệ %, cột tồn lũy kế "Tồn", cột "tối đa", số thứ tự thùng.
    /// Bảng có cột ĐVT với nhiều đơn vị khác nhau thì không cộng (không cộng lẫn m / cái / cuộn).
    /// </summary>
    internal static bool[] Summable(ReportTable t)
    {
        if (MixedUnits(t)) return t.Headers.Select(_ => false).ToArray();
        var data = DataRows(t).ToList();
        return t.Headers.Select((h, i) => !h.Contains('%') && h != "Tồn" && !h.Contains("tối đa", StringComparison.OrdinalIgnoreCase) && !h.StartsWith("Số thứ tự") && h != "Số"
            && data.Any(r => i < r.Length && r[i] is decimal) && data.All(r => i >= r.Length || r[i] is decimal or null)).ToArray();
    }
    /// <summary>Dòng dữ liệu (bỏ dòng tổng hợp sẵn của báo cáo: "Cộng…", "Tồn đầu kỳ").</summary>
    static IEnumerable<object?[]> DataRows(ReportTable t) => t.Rows.Where(r => !IsSummaryRow(r));
    static bool IsSummaryRow(object?[] r) => r.Any(x => x is string s && (s.StartsWith("Cộng", StringComparison.Ordinal) || s == "Tồn đầu kỳ"));
    internal static bool MixedUnits(ReportTable t)
    {
        var u = t.Headers.ToList().IndexOf("ĐVT");
        return u >= 0 && DataRows(t).Select(r => u < r.Length ? r[u] as string : null).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().Count() > 1;
    }
    static string MixedNote => "Không có dòng Cộng: báo cáo gồm nhiều đơn vị tính (m, cái, cuộn…) – lọc theo ĐVT hoặc một mã NPL để có tổng.";

    static string Text(object? v) => v switch { decimal d => AuditLog.N(d), double db => AuditLog.N((decimal)db), DateTime dt => dt.ToString("dd/MM/yyyy"), _ => v?.ToString() ?? "" };
    static decimal Sum(ReportTable t, int i) => DataRows(t).Sum(r => i < r.Length && r[i] is decimal d ? d : 0);
    static string Created(DateTime now) => $"Ngày lập: {now:dd/MM/yyyy HH:mm}";
    static string SignDate(DateTime now) => $"......., ngày {now:dd} tháng {now:MM} năm {now:yyyy}";

    static void FormPdf(ReportTable t, Stream output, ReportOrg? org)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        QuestPDF.Settings.CheckIfAllTextGlyphsAreAvailable = false;
        var now = DateTime.Now;
        var sum = Summable(t);
        var num = t.Headers.Select((_, i) => t.Rows.Any(r => i < r.Length && r[i] is decimal or int or long or double)).ToArray();
        var signers = t.Signers ?? DefaultSigners;
        Document.Create(doc => doc.Page(p =>
        {
            p.Size(PageSizes.A4.Landscape()); p.Margin(25); p.DefaultTextStyle(x => x.FontFamily("Arial").FontSize(9));
            p.Content().Column(body =>
            {
                body.Item().Row(r =>
                {
                    r.RelativeItem().Column(c =>
                    {
                        c.Item().Text(string.IsNullOrWhiteSpace(org?.Name) ? "(Chưa khai báo tên đơn vị – Quản trị › Thông tin đơn vị)" : org!.Name.ToUpperInvariant()).Bold().FontSize(10.5f);
                        if (!string.IsNullOrWhiteSpace(org?.Address)) c.Item().Text("Địa chỉ: " + org!.Address);
                        if (!string.IsNullOrWhiteSpace(org?.Phone)) c.Item().Text("Điện thoại: " + org!.Phone);
                        c.Item().Text("Bộ phận: " + t.Dept).Italic();
                    });
                    r.ConstantItem(220).AlignRight().Column(c =>
                    {
                        c.Item().AlignRight().Text(Created(now));
                        c.Item().AlignRight().Text($"Số dòng: {t.Rows.Count}");
                    });
                });
                body.Item().PaddingTop(10).AlignCenter().Text(t.Title.ToUpperInvariant()).Bold().FontSize(15);
                foreach (var f in t.Filters) body.Item().AlignCenter().Text(f).Italic();
                if (t.Info is { Count: > 0 } info)
                    body.Item().PaddingTop(8).Border(0.5f).BorderColor(Colors.Grey.Medium).Padding(6).Table(it =>
                    {   // thông tin đơn / khách: 3 cặp nhãn – giá trị mỗi dòng
                        it.ColumnsDefinition(cd => { for (var k = 0; k < 3; k++) { cd.ConstantColumn(70); cd.RelativeColumn(); } });
                        foreach (var (label, value) in info) { it.Cell().PaddingVertical(2).Text(label + ":").FontColor(Colors.Grey.Darken2); it.Cell().PaddingVertical(2).PaddingRight(8).Text(value).Bold(); }
                        for (var k = info.Count % 3; k is > 0 and < 3; k++) { it.Cell().Text(""); it.Cell().Text(""); }
                    });
                body.Item().PaddingTop(8).Table(tb =>
                {
                    // độ rộng cột theo nội dung (tiêu đề tách từ, ô dài nhất), giới hạn để bảng không bị một cột chiếm hết
                    var widths = t.Headers.Select((h, i) => Math.Clamp(Math.Max(h.Split(' ', '/').Max(w => w.Length) + 1,
                        t.Rows.Select(r => i < r.Length ? Text(r[i]).Length : 0).DefaultIfEmpty(0).Max()), 5, 34)).ToArray();
                    tb.ColumnsDefinition(cd => { cd.ConstantColumn(28); foreach (var w in widths) cd.RelativeColumn(w); });
                    IContainer Cell(IContainer c) => c.Border(0.5f).BorderColor(Colors.Grey.Medium).Padding(3);
                    tb.Header(h =>
                    {
                        Cell(h.Cell().Background(Colors.Grey.Lighten2)).AlignCenter().Text("STT").Bold();
                        for (var i = 0; i < t.Headers.Count; i++) { var hc = Cell(h.Cell().Background(Colors.Grey.Lighten2)); (num[i] ? hc.AlignRight() : hc).Text(t.Headers[i]).Bold(); }
                    });
                    var n = 0;
                    foreach (var row in t.Rows)
                    {
                        Cell(tb.Cell()).AlignCenter().Text((++n).ToString());
                        for (var i = 0; i < t.Headers.Count; i++)
                        {
                            var v = i < row.Length ? row[i] : null;
                            var cell = Cell(tb.Cell());
                            (num[i] ? cell.AlignRight() : cell).Text(Text(v));
                        }
                    }
                    if (sum.Any(x => x) && t.Rows.Count > 0)
                    {
                        Cell(tb.Cell().Background(Colors.Grey.Lighten3)).Text("");
                        for (var i = 0; i < t.Headers.Count; i++)
                        {
                            var cell = Cell(tb.Cell().Background(Colors.Grey.Lighten3));
                            if (i == 0) cell.Text("Cộng").Bold();
                            else if (sum[i]) cell.AlignRight().Text(AuditLog.N(Sum(t, i))).Bold();
                            else cell.Text("");
                        }
                    }
                });
                if (t.Rows.Count == 0) body.Item().PaddingTop(6).AlignCenter().Text("Không có dữ liệu trong phạm vi đã chọn.").Italic();
                else if (MixedUnits(t)) body.Item().PaddingTop(4).Text(MixedNote).Italic().FontSize(8.5f);
                body.Item().PaddingTop(16).ShowEntire().Column(sg =>
                {
                    sg.Item().AlignRight().PaddingRight(20).Text(SignDate(now)).Italic();
                    sg.Item().PaddingTop(4).Row(r =>
                    {
                        foreach (var who in signers)
                            r.RelativeItem().Column(cc =>
                            {
                                cc.Item().AlignCenter().Text(who).Bold();
                                cc.Item().AlignCenter().Text("(Ký, ghi rõ họ tên)").Italic().FontSize(8.5f);
                                cc.Item().Height(55);
                            });
                    });
                });
            });
            p.Footer().Row(fr => { fr.RelativeItem().Text(MachineIdentity.Stamp).FontSize(7).FontColor(Colors.Grey.Medium); fr.RelativeItem().AlignRight().Text(x => { x.Span($"{t.Title} · trang "); x.CurrentPageNumber(); x.Span(" / "); x.TotalPages(); }); });
        })).GeneratePdf(output);
    }

    static void FormExcel(ReportTable t, Stream output, ReportOrg? org)
    {
        var now = DateTime.Now;
        var sum = Summable(t);
        var signers = t.Signers ?? DefaultSigners;
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet(Sheet(t.Title));
        var cols = t.Headers.Count + 1;                    // + STT
        var last = Math.Max(cols, signers.Count * 2);
        var r = 1;
        ws.Cell(r, 1).SetValue(string.IsNullOrWhiteSpace(org?.Name) ? "(Chưa khai báo tên đơn vị)" : org!.Name.ToUpperInvariant()).Style.Font.SetBold();
        ws.Cell(r, cols).SetValue(Created(now)).Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right); r++;
        if (!string.IsNullOrWhiteSpace(org?.Address)) ws.Cell(r++, 1).SetValue("Địa chỉ: " + org!.Address);
        if (!string.IsNullOrWhiteSpace(org?.Phone)) ws.Cell(r++, 1).SetValue("Điện thoại: " + org!.Phone);
        ws.Cell(r++, 1).SetValue("Bộ phận: " + t.Dept).Style.Font.SetItalic();
        r++;
        var title = ws.Range(r, 1, r, cols).Merge(); title.Value = t.Title.ToUpperInvariant();
        title.Style.Font.SetBold().Font.SetFontSize(15).Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center); r++;
        foreach (var f in t.Filters)
        {
            var fr = ws.Range(r, 1, r, cols).Merge(); fr.Value = f;
            fr.Style.Font.SetItalic().Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center); r++;
        }
        if (t.Info is { Count: > 0 } info)
        {   // thông tin đơn / khách: 3 cặp mỗi dòng, mỗi cặp một khối cột
            r++;
            var block = Math.Max(1, cols / 3); var top = r;
            for (var k = 0; k < info.Count; k++)
            {
                var row = top + k / 3; var c1 = 1 + (k % 3) * block; var c2 = k % 3 == 2 ? Math.Max(c1, cols) : c1 + block - 1;
                var cell = ws.Range(row, c1, row, c2).Merge();
                cell.FirstCell().GetRichText().AddText(info[k].Label + ": ").SetFontColor(XLColor.DimGray);
                cell.FirstCell().GetRichText().AddText(info[k].Value).SetBold();
                r = row;
            }
            ws.Range(top, 1, r, cols).Style.Border.SetOutsideBorder(XLBorderStyleValues.Thin);
            r++;
        }
        r++;
        var head = r;
        ws.Cell(r, 1).SetValue("STT");
        for (var i = 0; i < t.Headers.Count; i++) ws.Cell(r, i + 2).SetValue(t.Headers[i]);
        var hr = ws.Range(r, 1, r, cols);
        hr.Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.LightGray).Alignment.SetWrapText().Alignment.SetVertical(XLAlignmentVerticalValues.Center);
        var first = r + 1; var n = 0;
        foreach (var row in t.Rows)
        {
            r++;
            ws.Cell(r, 1).SetValue(++n).Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
            for (var i = 0; i < t.Headers.Count && i < row.Length; i++)
            {
                var cell = ws.Cell(r, i + 2);
                switch (row[i])
                {
                    case decimal d: cell.SetValue(d); cell.Style.NumberFormat.Format = d == Math.Floor(d) ? "#,##0" : "#,##0.####"; break;
                    case DateTime dt: cell.SetValue(dt); cell.Style.DateFormat.Format = "dd/MM/yyyy"; break;
                    case null: break;
                    default: cell.SetValue(row[i]!.ToString()); break;
                }
            }
        }
        var lastData = r;
        if (sum.Any(x => x) && t.Rows.Count > 0)
        {
            r++;
            ws.Cell(r, 2).SetValue("Cộng");
            for (var i = 0; i < t.Headers.Count; i++)
                if (sum[i])
                {
                    var c = ws.Cell(r, i + 2);
                    if (t.Rows.Any(IsSummaryRow)) c.SetValue(Sum(t, i));   // có dòng tổng hợp sẵn: ghi giá trị đã loại các dòng đó
                    else c.FormulaA1 = $"SUM({c.Address.ColumnLetter}{first}:{c.Address.ColumnLetter}{lastData})";
                    c.Style.NumberFormat.Format = "#,##0.####";
                }
            ws.Range(r, 1, r, cols).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#EFEFEF"));
        }
        var tbl = ws.Range(head, 1, r, cols);
        tbl.Style.Border.SetOutsideBorder(XLBorderStyleValues.Thin).Border.SetInsideBorder(XLBorderStyleValues.Thin);
        if (t.Rows.Count == 0) { r++; ws.Cell(r, 1).SetValue("Không có dữ liệu trong phạm vi đã chọn.").Style.Font.SetItalic(); }
        else if (MixedUnits(t)) { r++; ws.Cell(r, 1).SetValue(MixedNote).Style.Font.SetItalic(); }
        ws.Columns(2, cols).AdjustToContents(head + 1, Math.Max(head + 1, lastData + 1)); ws.Column(1).Width = 6;   // chỉ theo bảng (không theo dòng tên đơn vị)
        foreach (var c in ws.Columns(2, cols)) { var hw = c.Cell(head).GetString().Split(' ').Max(w => w.Length) + 2; if (c.Width < hw) c.Width = hw; if (c.Width > 45) c.Width = 45; }
        ws.Row(head).Height = 15 * Math.Max(1, ws.Columns(1, cols).Max(c => (int)Math.Ceiling(c.Cell(head).GetString().Length / Math.Max(1, c.Width - 1))));   // đủ dòng cho tiêu đề cột xuống dòng
        // chữ ký: mỗi chức danh chiếm một khối cột đều nhau bên dưới bảng
        r += 2;
        var dr = ws.Range(r, 1, r, cols).Merge(); dr.Value = SignDate(now); dr.Style.Font.SetItalic().Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right); r++;
        var span = Math.Max(1, cols / signers.Count);
        for (var k = 0; k < signers.Count; k++)
        {
            var c1 = 1 + k * span; var c2 = k == signers.Count - 1 ? Math.Max(c1, cols) : c1 + span - 1;
            var a = ws.Range(r, c1, r, c2).Merge(); a.Value = signers[k]; a.Style.Font.SetBold().Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
            var b = ws.Range(r + 1, c1, r + 1, c2).Merge(); b.Value = "(Ký, ghi rõ họ tên)"; b.Style.Font.SetItalic().Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        }
        ws.SheetView.FreezeRows(head);
        ws.PageSetup.PageOrientation = XLPageOrientation.Landscape; ws.PageSetup.PaperSize = XLPaperSize.A4Paper;
        ws.PageSetup.FitToPages(1, 0); ws.PageSetup.SetRowsToRepeatAtTop(head, head);
        ws.PageSetup.Footer.Right.AddText("Trang &P / &N");
        wb.SaveAs(output);
    }

    static string Sheet(string title) { var s = new string(title.Where(ch => !"[]:*?/\\".Contains(ch)).ToArray()); return s.Length > 31 ? s[..31] : s; }
}
