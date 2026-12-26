using ClosedXML.Excel;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace QuanLyNPL.Data;

public static class ReportExporter
{
    /// <summary>Xuất Excel theo mẫu báo cáo đầy đủ (mọi bảng trong ứng dụng dùng chung một mẫu).</summary>
    public static void ToExcel(ReportTable t, Stream output, ReportOrg? org = null) => FormExcel(t, output, org);

    public static void Write(ReportTable t, Stream output, ReportOrg? org, bool pdf) { if (pdf) FormPdf(t, output, org); else FormExcel(t, output, org); }

    /// <summary>Xuất PDF theo mẫu báo cáo đầy đủ.</summary>
    public static void ToPdf(ReportTable t, Stream output, ReportOrg? org = null) => FormPdf(t, output, org);

    // ---------- Mẫu báo cáo đầy đủ: đơn vị, bộ phận, ngày lập, tên báo cáo, phạm vi, STT, dòng Cộng, chữ ký ----------
    public static IReadOnlyList<string> DefaultSigners => Signatures.Report;

    /// <summary>
    /// Cột cộng được (màn hình và tệp xuất dùng chung): toàn số; không cộng tỷ lệ %, cột tồn lũy kế "Tồn", cột "tối đa", số ngày, số thứ tự thùng.
    /// Các dòng lẫn nhiều giá trị ở cột khóa (ĐVT, hoặc <see cref="ReportTable.TotalKeys"/>) thì không cộng.
    /// </summary>
    internal static bool[] Summable(ReportTable t)
    {
        if (MixedUnits(t)) return t.Headers.Select(_ => false).ToArray();
        var data = DataRows(t).ToList();
        return t.Headers.Select((h, i) => !h.Contains('%') && h != "Tồn" && !h.Contains("tối đa", StringComparison.OrdinalIgnoreCase) && !h.Contains("ngày", StringComparison.OrdinalIgnoreCase)
            && !h.StartsWith("Số thứ tự") && h != "Số"
            && data.Any(r => i < r.Length && IsNum(r[i])) && data.All(r => i >= r.Length || r[i] is null || IsNum(r[i]))).ToArray();
    }
    static bool IsNum(object? v) => v is decimal or int or long or double;
    static decimal Dec(object? v) => v switch { decimal d => d, int n => n, long n => n, double d => (decimal)d, _ => 0m };
    /// <summary>Dòng dữ liệu (bỏ dòng tổng hợp sẵn của báo cáo: "Cộng…", "Tồn đầu kỳ").</summary>
    static IEnumerable<object?[]> DataRows(ReportTable t) => t.Rows.Where(r => !IsSummaryRow(r));
    static bool IsSummaryRow(object?[] r) => r.Any(x => x is string s && (s.StartsWith("Cộng", StringComparison.Ordinal) || s == "Tồn đầu kỳ"));
    static IEnumerable<string> Keys(ReportTable t) => t.TotalKeys ?? new[] { "ĐVT" };
    /// <summary>Cột khóa đầu tiên có nhiều giá trị khác nhau (null = cộng được).</summary>
    static (string Key, List<string> Values)? Mixed(ReportTable t)
    {
        foreach (var k in Keys(t))
        {
            var u = t.Headers.ToList().IndexOf(k);
            if (u < 0) continue;
            var vals = DataRows(t).Select(r => u < r.Length ? r[u] as string : null).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!).Distinct().ToList();
            if (vals.Count > 1) return (k, vals);
        }
        return null;
    }
    static string Few(List<string> v) => string.Join(", ", v.Take(4)) + (v.Count > 4 ? "…" : "");
    internal static bool MixedUnits(ReportTable t) => Mixed(t) is not null;
    static string MixedNote(ReportTable t) => Mixed(t) is not (string k, List<string> v) ? ""
        : k == "ĐVT" ? $"Không có dòng Cộng: báo cáo gồm nhiều đơn vị tính ({Few(v)}) – lọc theo ĐVT để có tổng."
        : $"Không có dòng Cộng: các dòng gồm nhiều {k} khác nhau ({Few(v)}) – lọc cột {k} để có tổng.";

    /// <summary>
    /// Dòng tổng dưới bảng trên màn hình – cùng quy tắc với dòng Cộng của tệp xuất. Trả về "" khi không có gì để cộng.
    /// </summary>
    public static string TotalText(ReportTable t)
    {
        var data = DataRows(t).ToList();
        var sum = Summable(t);
        var mixed = Mixed(t);
        if (data.Count < 2) return "";
        if (mixed is (string k, List<string> v))
            return k == "ĐVT" ? $"Tổng: các dòng đang hiện có {v.Count} ĐVT khác nhau ({Few(v)}) – lọc cột ĐVT để xem tổng."
                              : $"Tổng: các dòng đang hiện gồm {v.Count} {k} khác nhau ({Few(v)}) – lọc cột {k} để xem tổng.";
        if (!sum.Any(x => x)) return "";
        var u = t.Headers.ToList().IndexOf("ĐVT");
        var unit = u < 0 ? null : data.Select(r => u < r.Length ? r[u] as string : null).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));
        return $"Tổng {data.Count} dòng đang hiện{(unit is null ? "" : $" ({unit})")} – " +
            string.Join(" · ", t.Headers.Select((h, i) => (h, i)).Where(x => sum[x.i]).Select(x => $"{x.h}: {AuditLog.N(Sum(t, x.i))}"));
    }

    static string Text(object? v) => v switch { decimal d => AuditLog.N(d), double db => AuditLog.N((decimal)db), DateTime dt => dt.ToString("dd/MM/yyyy"), _ => v?.ToString() ?? "" };
    static decimal Sum(ReportTable t, int i) => DataRows(t).Sum(r => i < r.Length ? Dec(r[i]) : 0);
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
                        PdfForm.Company(c, org?.Name, org?.Address, org?.Phone);
                        if (t.Dept is not null) c.Item().Text("Bộ phận: " + t.Dept).Italic();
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
                else if (MixedUnits(t)) body.Item().PaddingTop(4).Text(MixedNote(t)).Italic().FontSize(8.5f);
                body.Item().PaddingTop(16).ShowEntire().Column(sg =>
                {
                    sg.Item().AlignRight().PaddingRight(20).Text(SignDate(now)).Italic();
                    PdfForm.Signs(sg.Item().PaddingTop(4), signers, org?.Operator, space: 55);
                });
            });
            PdfForm.Footer(p, t.Title);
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
        ws.Cell(r, 1).SetValue(string.IsNullOrWhiteSpace(org?.Name) ? PdfForm.NoName : org!.Name.ToUpperInvariant()).Style.Font.SetBold();
        ws.Cell(r, cols).SetValue(Created(now)).Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right); r++;
        if (!string.IsNullOrWhiteSpace(org?.Address)) ws.Cell(r++, 1).SetValue("Địa chỉ: " + org!.Address);
        if (!string.IsNullOrWhiteSpace(org?.Phone)) ws.Cell(r++, 1).SetValue("Điện thoại: " + org!.Phone);
        if (t.Dept is not null) ws.Cell(r++, 1).SetValue("Bộ phận: " + t.Dept).Style.Font.SetItalic();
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
                    case int or long: cell.SetValue(Dec(row[i])); cell.Style.NumberFormat.Format = "#,##0"; break;   // số đếm: vẫn là số, Excel cộng được
                    case double db: cell.SetValue(db); cell.Style.NumberFormat.Format = "#,##0.####"; break;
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
        else if (MixedUnits(t)) { r++; ws.Cell(r, 1).SetValue(MixedNote(t)).Style.Font.SetItalic(); }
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
            if (signers[k] == Signatures.NguoiLap && !string.IsNullOrWhiteSpace(org?.Operator))
            {   // tên người vận hành dưới chỗ ký của Người lập
                var op = ws.Range(r + 5, c1, r + 5, c2).Merge(); op.Value = org!.Operator!.Trim(); op.Style.Font.SetBold().Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
            }
        }
        ws.SheetView.FreezeRows(head);
        ws.PageSetup.PageOrientation = XLPageOrientation.Landscape; ws.PageSetup.PaperSize = XLPaperSize.A4Paper;
        ws.PageSetup.FitToPages(1, 0); ws.PageSetup.SetRowsToRepeatAtTop(head, head);
        ws.PageSetup.Footer.Right.AddText("Trang &P / &N");
        wb.SaveAs(output);
    }

    static string Sheet(string title)
    {
        var s = new string(title.Where(ch => !"[]:*?/\\".Contains(ch)).ToArray()).Trim();
        if (s.Length == 0) s = "Bang";   // bảng không có tiêu đề (vd. bảng xem trước trên màn) vẫn xuất được – Excel không nhận tên sheet trống
        return s.Length > 31 ? s[..31] : s;
    }
}
