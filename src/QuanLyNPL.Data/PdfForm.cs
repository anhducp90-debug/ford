using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace QuanLyNPL.Data;

/// <summary>
/// Phần dùng chung của mọi phiếu / báo cáo PDF (đồng bộ mẫu): khối đơn vị (tên, "Địa chỉ:", "Điện thoại:"), cách ghi ngày,
/// chân trang (dấu máy bên trái, "Trang x / y" bên phải). Tiếng Nga dùng nhãn tương ứng.
/// </summary>
public static class PdfForm
{
    public const string NoName = "(Chưa khai báo tên đơn vị – Thiết lập › Nơi xuất / Nơi nhận › Thông tin đơn vị)";

    /// <summary>Khối đơn vị ở góc trái đầu trang.</summary>
    public static void Company(ColumnDescriptor col, string? name, string? address, string? phone, bool ru = false, float size = 10.5f)
    {
        col.Item().Text(string.IsNullOrWhiteSpace(name) ? (ru ? "—" : NoName) : name.Trim().ToUpperInvariant()).Bold().FontSize(size);
        if (!string.IsNullOrWhiteSpace(address)) col.Item().Text((ru ? "Адрес: " : "Địa chỉ: ") + address.Trim());
        if (!string.IsNullOrWhiteSpace(phone)) col.Item().Text((ru ? "Телефон: " : "Điện thoại: ") + phone.Trim());
    }

    public static void Company(ColumnDescriptor col, CompanyInfo co, bool ru = false, float size = 10.5f) => Company(col, co.Name, co.Address, co.Phone, ru, size);

    /// <summary>Ngày chứng từ: "Ngày 21 tháng 12 năm 2026" (tiếng Nga: "Дата: 21.12.2026").</summary>
    public static string Date(DateTime d, bool ru = false) => ru ? $"Дата: {d:dd.MM.yyyy}" : $"Ngày {d:dd} tháng {d:MM} năm {d:yyyy}";

    /// <summary>Chân trang: dấu máy (truy vết) bên trái, "[tiền tố · ]Trang x / y" bên phải.</summary>
    public static void Footer(PageDescriptor p, string? prefix = null, bool ru = false) =>
        p.Footer().Row(fr =>
        {
            fr.RelativeItem().Text(MachineIdentity.Stamp).FontSize(7).FontColor(Colors.Grey.Medium);
            fr.RelativeItem().AlignRight().Text(x =>
            {
                x.Span((prefix is null ? "" : prefix + " · ") + (ru ? "Стр. " : "Trang ")).FontSize(8);
                x.CurrentPageNumber().FontSize(8); x.Span(" / ").FontSize(8); x.TotalPages().FontSize(8);
            });
        });

    /// <summary>
    /// Khối chữ ký: mỗi chức danh một cột – tên chức danh, "(Ký, ghi rõ họ tên)", chỗ ký; cột "Người lập" in sẵn tên người vận hành (nếu đã khai báo).
    /// </summary>
    public static void Signs(IContainer box, IEnumerable<string> roles, string? operatorName, bool ru = false, float space = 48)
    {
        var list = roles.ToList(); var opRole = Signatures.OperatorUnder(list);
        box.ShowEntire().Row(r =>   // khung chữ ký không bị tách sang trang riêng
        {
            foreach (var who in list)
                r.RelativeItem().Column(cc =>
                {
                    cc.Item().AlignCenter().Text(ru ? Signatures.Ru(who) : who).Bold();
                    cc.Item().AlignCenter().Text(ru ? "(подпись, Ф.И.О.)" : "(Ký, ghi rõ họ tên)").Italic().FontSize(8.5f);
                    cc.Item().Height(space);
                    if (who == opRole && !string.IsNullOrWhiteSpace(operatorName)) cc.Item().AlignCenter().Text(operatorName.Trim()).Bold();
                });
        });
    }

    /// <summary>Dòng "In lần N" ở góc phải đầu phiếu (lần 2 trở đi ghi "bản in lại").</summary>
    /// <summary>
    /// Khung "số lượng theo size" của phiếu: tiêu đề khung, rồi bảng – hàng tiêu đề là size, hàng dưới là số lượng, cột cuối Tổng.
    /// Nhiều size thì xuống hàng (mỗi hàng tối đa <paramref name="perRow"/> size, cột rộng đều) – không ép chữ nhỏ, đọc và đối chiếu thẳng cột.
    /// </summary>
    public static void SizeTable(ColumnDescriptor col, string title, IReadOnlyList<(string Size, decimal Qty)> items, string totalLabel, string? note = null, int perRow = 12)
    {
        if (items.Count == 0) return;
        static string N(decimal d) => d.ToString("#,##0.####", new System.Globalization.CultureInfo("vi-VN"));
        var total = N(items.Sum(x => x.Qty));
        var oneRow = items.Count <= perRow;
        col.Item().PaddingTop(8).Border(0.6f).BorderColor(Colors.Grey.Darken1).Padding(6).Column(box =>
        {
            box.Item().Row(r =>
            {
                r.RelativeItem().Text(title).SemiBold();
                if (!oneRow) r.AutoItem().Text($"{totalLabel}: {total}").Bold();   // nhiều hàng: tổng ở góc phải khung
                if (note is not null) r.AutoItem().PaddingLeft(8).Text(note).FontSize(9).Italic();
            });
            // cột rộng cố định, bảng nằm gọn bên trái – size thẳng cột giữa các hàng; một hàng: ô Tổng đứng ngay sau size cuối
            foreach (var chunk in items.Chunk(perRow))
                box.Item().PaddingTop(4).AlignLeft().Table(t =>
                {
                    t.ColumnsDefinition(cd => { foreach (var _ in chunk) cd.ConstantColumn(54); if (oneRow) cd.ConstantColumn(60); });
                    IContainer C(bool head, bool tot = false) => t.Cell().Border(0.5f).BorderColor(Colors.Grey.Darken1)
                        .Background(head ? Colors.Grey.Lighten3 : tot ? Colors.Grey.Lighten4 : Colors.White).PaddingVertical(2).PaddingHorizontal(3);
                    foreach (var (z, _) in chunk) C(true).AlignCenter().Text(z).SemiBold().FontSize(9);
                    if (oneRow) C(true).AlignCenter().Text(totalLabel).SemiBold().FontSize(9);
                    foreach (var (_, q) in chunk) C(false).AlignRight().Text(N(q));
                    if (oneRow) C(false, true).AlignRight().Text(total).Bold();
                });
        });
    }

    /// <summary>
    /// Khung số lượng chủng loại × size (chiếc): mỗi dòng một chủng loại + cột Tổng, dòng "Tổng sản phẩm" theo size; dòng bộ (BOM theo bộ) nếu có.
    /// Nhiều size: tách bảng mỗi <paramref name="perRow"/> size (tổng ở bảng cuối).
    /// </summary>
    public static void MatrixTable(ColumnDescriptor col, string title, IReadOnlyList<(string Code, string Label)> rows, IReadOnlyList<string> sizes,
        Func<string, string, decimal?> value, (string Label, Func<string, decimal?> Value)? setRow = null, int perRow = 10)
    {
        if (sizes.Count == 0 || (rows.Count == 0 && setRow is null)) return;
        static string N(decimal d) => d.ToString("#,##0.####", new System.Globalization.CultureInfo("vi-VN"));
        decimal Sum(IEnumerable<decimal?> xs) => xs.Where(x => x is not null).Sum(x => x!.Value);
        var grand = Sum(rows.SelectMany(r => sizes.Select(z => value(r.Code, z))));
        col.Item().PaddingTop(8).Border(0.6f).BorderColor(Colors.Grey.Darken1).Padding(6).Column(box =>
        {
            box.Item().Row(r => { r.RelativeItem().Text(title).SemiBold(); r.AutoItem().Text($"Tổng: {N(grand)} sản phẩm").Bold(); });
            var chunks = sizes.Chunk(perRow).ToList();
            for (var ci = 0; ci < chunks.Count; ci++)
            {
                var chunk = chunks[ci]; var last = ci == chunks.Count - 1;
                box.Item().PaddingTop(4).AlignLeft().Table(t =>
                {
                    t.ColumnsDefinition(cd => { cd.ConstantColumn(130); foreach (var _ in chunk) cd.ConstantColumn(40); if (last) cd.ConstantColumn(52); });
                    IContainer C(bool head = false, bool tot = false) => t.Cell().Border(0.5f).BorderColor(Colors.Grey.Darken1)
                        .Background(head ? Colors.Grey.Lighten3 : tot ? Colors.Grey.Lighten4 : Colors.White).PaddingVertical(2).PaddingHorizontal(3);
                    C(true).Text("Chủng loại (chiếc)").SemiBold().FontSize(8.5f);
                    foreach (var z in chunk) C(true).AlignCenter().Text(z).SemiBold().FontSize(8.5f);
                    if (last) C(true).AlignCenter().Text("Tổng").SemiBold().FontSize(8.5f);
                    foreach (var r in rows)
                    {
                        C().Text($"{r.Code} – {r.Label}").FontSize(8.5f);
                        foreach (var z in chunk) C().AlignRight().Text(value(r.Code, z) is decimal q ? N(q) : "").FontSize(9);
                        if (last) C(tot: true).AlignRight().Text(N(Sum(sizes.Select(z => value(r.Code, z))))).Bold().FontSize(9);
                    }
                    if (rows.Count > 0)
                    {
                        C(tot: true).Text("Tổng sản phẩm").SemiBold().FontSize(8.5f);
                        foreach (var z in chunk) C(tot: true).AlignRight().Text(N(Sum(rows.Select(r => value(r.Code, z))))).Bold().FontSize(9);
                        if (last) C(tot: true).AlignRight().Text(N(grand)).Bold().FontSize(9);
                    }
                    if (setRow is { } sr)
                    {
                        C().Text(sr.Label).FontSize(8.5f).Italic();
                        foreach (var z in chunk) C().AlignRight().Text(sr.Value(z) is decimal q ? N(q) : "").FontSize(9);
                        if (last) C(tot: true).AlignRight().Text(N(Sum(sizes.Select(sr.Value))) + " bộ").FontSize(9);
                    }
                });
            }
        });
    }

    public static void PrintMark(ColumnDescriptor col, int n, bool ru = false)
    {
        var t = ru ? $"Печать № {n}" + (n > 1 ? " (повторная)" : "") : $"In lần {n}" + (n > 1 ? " – bản in lại" : "");
        var x = col.Item().AlignRight().Text(t).FontSize(8.5f);
        if (n > 1) x.FontColor(Colors.Red.Medium).Bold(); else x.FontColor(Colors.Grey.Darken1);
    }
}

/// <summary>Đếm số lần in từng phiếu (NPL, TP, packing list) – chống in trùng: lần 2 trở đi in "bản in lại".</summary>
public static class PrintLog
{
    /// <summary>Tăng và trả về số lần in. Ghi nhật ký từ lần in lại. In được cả khi dữ liệu chỉ xem.</summary>
    public static int Next(Microsoft.Data.Sqlite.SqliteConnection c, string kind, long docId, string? label = null)
    {
        using var _ = MachineLock.Unlock();
        Db.Exec(c, "INSERT INTO doc_print(kind,doc_id,count,last_at) VALUES($k,$d,1,$t) ON CONFLICT(kind,doc_id) DO UPDATE SET count=count+1, last_at=$t", null,
            ("$k", kind), ("$d", docId), ("$t", Db.Date(DateTime.Now)));
        var n = Convert.ToInt32(Db.Scalar(c, "SELECT count FROM doc_print WHERE kind=$k AND doc_id=$d", null, ("$k", kind), ("$d", docId)));
        if (n > 1) AuditLog.Write(c, "print", "In lại phiếu", label ?? $"{kind} {docId}", null, $"lần {n}");
        return n;
    }

    public static int Count(Microsoft.Data.Sqlite.SqliteConnection c, string kind, long docId) =>
        Convert.ToInt32(Db.Scalar(c, "SELECT count FROM doc_print WHERE kind=$k AND doc_id=$d", null, ("$k", kind), ("$d", docId)) ?? 0L);
}
