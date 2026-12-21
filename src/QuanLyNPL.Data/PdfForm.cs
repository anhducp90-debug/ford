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
    public const string NoName = "(Chưa khai báo tên đơn vị – Quản trị › Thông tin đơn vị)";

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
}
