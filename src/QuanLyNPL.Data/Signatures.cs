namespace QuanLyNPL.Data;

/// <summary>
/// Chân chữ ký dùng chung cho mọi phiếu và báo cáo. Chức danh: Người lập / Thủ kho / Kế hoạch / P. TGĐ / Bên nhận;
/// mỗi loại phiếu / báo cáo dùng bộ phù hợp (xem QUYET_DINH mục 57).
/// </summary>
public static class Signatures
{
    public const string NguoiLap = "Người lập", ThuKho = "Thủ kho", KeHoach = "Kế hoạch", PTgd = "P. TGĐ", BenNhan = "Bên nhận";

    /// <summary>Phiếu xuất có hàng giao đi (cấp phát, xuất bù, chuyển NPL, xuất thành phẩm): đủ 5 chữ ký.</summary>
    public static readonly string[] Issue = { NguoiLap, ThuKho, KeHoach, PTgd, BenNhan };
    /// <summary>Phiếu nhập kho (nhập NPL, nhận chuyển, trả về kho, nhập thành phẩm), phiếu điều chỉnh: kho là bên nhận nên không có "Bên nhận".</summary>
    public static readonly string[] Receipt = { NguoiLap, ThuKho, KeHoach, PTgd };
    /// <summary>Báo cáo (nhập – xuất – tồn, tổng hợp, giao hàng...).</summary>
    public static readonly string[] Report = { NguoiLap, ThuKho, KeHoach, PTgd };
    /// <summary>Phiếu cắt kèm cấp phát, packing list: chứng từ đi theo hàng.</summary>
    public static readonly string[] Handover = { NguoiLap, ThuKho, BenNhan };

    /// <summary>Tiếng Nga cho phiếu / packing list thành phẩm.</summary>
    public static string Ru(string who) => who switch
    {
        NguoiLap => "Составил", ThuKho => "Кладовщик", KeHoach => "Отдел планирования", PTgd => "Зам. ген. директора", BenNhan => "Получатель", _ => who
    };
}
