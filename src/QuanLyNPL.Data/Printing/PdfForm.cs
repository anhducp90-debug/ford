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

    /// <summary>
    /// Khung "số lượng theo size" của phiếu: tiêu đề khung, rồi bảng – hàng tiêu đề là size, hàng dưới là số lượng, cột cuối Tổng.
    /// Nhiều size thì xuống hàng (mỗi hàng tối đa <paramref name="perRow"/> size, cột rộng đều) – không ép chữ nhỏ, đọc và đối chiếu thẳng cột.
    /// </summary>
    public static void SizeTable(ColumnDescriptor col, string title, IReadOnlyList<(string Size, decimal Qty)> items, string totalLabel, string? note = null, int perRow = 12)
    {
        if (items.Count == 0) return;
        static string N(decimal d) => AuditLog.N(d);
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

    // ---------------- Khung chung của mọi phiếu nhập / xuất (mục 81): đơn vị + ô số phiếu · tên phiếu · thông tin · bảng số · chữ ký ----------------

    /// <summary>Đầu phiếu: khối đơn vị bên trái; ô "Số phiếu" (số, ngày, lần in, tình trạng) bên phải.</summary>
    public static void VoucherHeader(PageDescriptor p, CompanyInfo co, string docNo, DateTime date, int? printNo, string? status, bool ru = false) =>
        p.Header().Row(r =>
        {
            r.RelativeItem().Column(col => Company(col, co, ru));
            r.AutoItem().AlignTop().MinWidth(120).Border(0.8f).BorderColor(Colors.Grey.Darken3).PaddingVertical(4).PaddingHorizontal(12).Column(col =>
            {
                col.Item().AlignCenter().Text(ru ? "№" : "Số phiếu").FontSize(8.5f).FontColor(Colors.Grey.Darken2);
                col.Item().AlignCenter().Text(docNo).Bold().FontSize(12);
                col.Item().AlignCenter().Text((ru ? "Дата: " + date.ToString("dd.MM.yyyy") : "Ngày " + date.ToString("dd/MM/yyyy"))).FontSize(9);
                if (printNo is int n) col.Item().AlignCenter().Column(x => PrintMark(x, n, ru));
                if (status is not null) col.Item().AlignCenter().Text(status).FontColor(Colors.Red.Medium).Bold().FontSize(8.5f);
            });
        });

    /// <summary>Tên phiếu ở giữa, dòng dưới ghi mục đích (vd. "Cấp cho sản xuất · Khâu may").</summary>
    public static void VoucherTitle(ColumnDescriptor col, string title, string? purpose, float size = 15)
    {
        col.Item().AlignCenter().Text(title).FontSize(size).Bold();
        if (!string.IsNullOrWhiteSpace(purpose)) col.Item().AlignCenter().Text(purpose).FontColor(Colors.Grey.Darken3);
    }

    /// <summary>Một mục thông tin: nhãn, nội dung, dòng phụ (địa chỉ · điện thoại đã khai báo).</summary>
    public sealed record InfoItem(string Label, string? Value, string? Sub = null);

    /// <summary>Khối thông tin 2 cột; mục không có nội dung thì bỏ, không in nhãn trống hay dòng chấm.</summary>
    public static void InfoBlock(ColumnDescriptor col, IEnumerable<InfoItem> items, float gap = 2, float label = 96)
    {
        var list = items.Where(x => !string.IsNullOrWhiteSpace(x.Value)).ToList();
        if (list.Count == 0) return;
        col.Item().PaddingTop(6).BorderTop(0.8f).BorderBottom(0.8f).BorderColor(Colors.Grey.Darken2).PaddingVertical(3).Table(t =>
        {
            t.ColumnsDefinition(cd => { cd.ConstantColumn(label); cd.RelativeColumn(); cd.ConstantColumn(label); cd.RelativeColumn(); });
            foreach (var x in list)
            {
                t.Cell().PaddingVertical(gap).Text(x.Label).FontColor(Colors.Grey.Darken2);
                t.Cell().PaddingVertical(gap).PaddingRight(10).Column(c =>
                {
                    c.Item().Text(x.Value!.Trim()).SemiBold();
                    if (!string.IsNullOrWhiteSpace(x.Sub)) c.Item().Text(x.Sub).FontSize(8.5f).FontColor(Colors.Grey.Darken2);
                });
            }
        });
    }

    public static IContainer Box(IContainer c, float pad = 3) => c.Border(0.5f).BorderColor(Colors.Grey.Darken1).PaddingVertical(pad).PaddingHorizontal(4).AlignMiddle();

    /// <summary>Ô tiêu đề cột: nền xám, chữ đậm, dòng phụ nhỏ (vd. số sản phẩm của size).</summary>
    public static void Head(TableCellDescriptor h, string text, string? sub = null) =>
        h.Cell().Background(Colors.Grey.Lighten3).Border(0.5f).BorderColor(Colors.Grey.Darken1).PaddingVertical(3).PaddingHorizontal(2).AlignCenter().AlignMiddle().Text(t =>
        {
            t.AlignCenter(); t.Span(text).Bold().FontSize(9);
            if (sub is not null) t.Span("\n" + sub).FontSize(7.5f).FontColor(Colors.Grey.Darken2);
        });

    public static void Section(ColumnDescriptor col, string title, float top = 9) => col.Item().PaddingTop(top).PaddingBottom(3).Text(title).Bold();

    /// <summary>
    /// Bảng số lượng theo size: mỗi dòng một chủng loại (hoặc một chỉ tiêu), mỗi size một cột, cột cuối Cộng, dòng cuối Cộng (nếu có <paramref name="totalRow"/>).
    /// Nhiều size thì tách bảng mỗi <paramref name="perRow"/> size, cột Cộng ở bảng cuối.
    /// </summary>
    public static void SizeGrid(ColumnDescriptor col, string title, string head, IReadOnlyList<(string Label, Func<string, decimal?> Value)> rows, IReadOnlyList<string> sizes,
        string totalLabel = "Cộng", bool totalRow = true, float pad = 3, int perRow = 10)
    {
        if (sizes.Count == 0 || rows.Count == 0) return;
        static string N(decimal d) => AuditLog.N(d);
        Section(col, title);
        var chunks = sizes.Chunk(perRow).ToList();
        for (var ci = 0; ci < chunks.Count; ci++)
        {
            var chunk = chunks[ci]; var last = ci == chunks.Count - 1;
            col.Item().PaddingTop(ci == 0 ? 0 : 4).Table(t =>
            {
                t.ColumnsDefinition(cd => { cd.RelativeColumn(chunk.Length > 6 ? 2.2f : 2.8f); foreach (var _ in chunk) cd.RelativeColumn(); if (last) cd.RelativeColumn(1.1f); });
                t.Header(h => { Head(h, head); foreach (var z in chunk) Head(h, z); if (last) Head(h, totalLabel); });
                foreach (var r in rows)
                {
                    Box(t.Cell(), pad).Text(r.Label);
                    foreach (var z in chunk) Box(t.Cell(), pad).AlignRight().Text(r.Value(z) is decimal q ? N(q) : "");
                    if (last) Box(t.Cell(), pad).AlignRight().Text(N(sizes.Sum(z => r.Value(z) ?? 0))).Bold();
                }
                if (!totalRow || rows.Count < 2) return;
                Box(t.Cell().Background(Colors.Grey.Lighten4), pad).Text(totalLabel).Bold();
                foreach (var z in chunk) Box(t.Cell().Background(Colors.Grey.Lighten4), pad).AlignRight().Text(N(rows.Sum(r => r.Value(z) ?? 0))).Bold();
                if (last) Box(t.Cell().Background(Colors.Grey.Lighten4), pad).AlignRight().Text(N(rows.Sum(r => sizes.Sum(z => r.Value(z) ?? 0)))).Bold();
            });
        }
    }

    /// <summary>Dòng "In lần N" (lần 2 trở đi ghi "bản in lại").</summary>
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
