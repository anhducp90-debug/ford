namespace QuanLyNPL.Data;

/// <summary>
/// Chân chữ ký dùng chung cho mọi phiếu và báo cáo. Chức danh: Người lập / Thủ kho / Kế hoạch / P. TGĐ / Người giao / Người nhận;
/// mỗi loại phiếu / báo cáo dùng bộ phù hợp (xem QUYET_DINH mục 57).
/// </summary>
public static class Signatures
{
    public const string NguoiLap = "Người lập", ThuKho = "Thủ kho", KeHoach = "Kế hoạch", PTgd = "P. TGĐ", BenNhan = "Người nhận", BenGiao = "Người giao";

    // mục 77 (UX-20): chứng từ kho hằng ngày ký gọn – ở xưởng thủ kho là người lập phiếu, P. TGĐ không ký phiếu cấp hằng ngày (thay mục 57).
    /// <summary>Phiếu xuất NPL (cấp phát, cấp bổ sung, xuất khác, chuyển NPL): Thủ kho · Người nhận.</summary>
    public static readonly string[] Issue = { ThuKho, BenNhan };
    /// <summary>Phiếu nhập kho (nhập NPL, trả / thu hồi về kho, nhập thành phẩm), phiếu điều chỉnh: Người giao · Thủ kho.</summary>
    public static readonly string[] Receipt = { BenGiao, ThuKho };
    /// <summary>Phiếu xuất thành phẩm giao khách: Thủ kho · Kế hoạch · Người nhận.</summary>
    public static readonly string[] FgShip = { ThuKho, KeHoach, BenNhan };
    /// <summary>Báo cáo (nhập – xuất – tồn, tổng hợp, giao hàng...).</summary>
    public static readonly string[] Report = { NguoiLap, ThuKho, KeHoach, PTgd };
    /// <summary>Phiếu cắt kèm cấp phát, packing list: chứng từ đi theo hàng.</summary>
    public static readonly string[] Handover = { ThuKho, BenNhan };

    /// <summary>Chức danh in tên người vận hành bên dưới: Người lập nếu có, không thì Thủ kho.</summary>
    public static string OperatorUnder(IEnumerable<string> roles) => roles.Contains(NguoiLap) ? NguoiLap : ThuKho;

    /// <summary>Tiếng Nga cho phiếu / packing list thành phẩm.</summary>
    public static string Ru(string who) => who switch
    {
        NguoiLap => "Составил", ThuKho => "Кладовщик", KeHoach => "Отдел планирования", PTgd => "Зам. ген. директора", BenNhan => "Получатель", BenGiao => "Сдал", _ => who
    };
}
