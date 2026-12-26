using Microsoft.Data.Sqlite;
using QuanLyNPL.Core;

namespace QuanLyNPL.Data;

/// <summary>Số lượng một phiếu cấp phục vụ: đối tượng sản xuất (mã chủng loại, hoặc "(Bộ)" cho BOM theo bộ) × size.</summary>
public sealed record IssueQty(string Object, string Size, decimal Qty);
/// <summary>Một dòng số lượng của phiếu cấp: loại BOM × đối tượng × size.</summary>
public sealed record IssueQtyRow(string Type, string Object, string Size, decimal Qty);

/// <summary>Một dòng "NPL sẽ cấp" xem trước trên màn cấp phát (UX-14): nhu cầu, dư (+) / thiếu (−) phiếu cũ, đề xuất, tồn khả dụng.</summary>
public sealed record IssuePreviewLine(string Material, string Name, string Unit, decimal Demand, decimal Previous, decimal Suggested, decimal Available)
{
    public bool Short => Suggested > Available;
}

/// <summary>
/// Một dòng chi tiết cắt / cấp theo vị trí của phiếu cấp: NPL, vị trí, chủng loại, quy cách mỗi sản phẩm (SL × kích thước),
/// số sản phẩm, số đoạn / chiếc phải cắt / cấp, tổng theo ĐVT tồn (theo định mức, chưa gồm hao hụt) và phân theo size.
/// </summary>
public sealed record CutRow(string Material, string MaterialName, string Unit, string Part, string Variant,
    decimal? PerQty, decimal? Dim, string? DimUnit, decimal PerUsage, decimal Products, decimal Pieces, decimal Usage, string Sizes)
{
    /// <summary>Số sản phẩm của phiếu theo từng size dùng dòng này (cùng nội dung với <see cref="Sizes"/>, dạng số để tính).</summary>
    public IReadOnlyDictionary<string, decimal> BySize { get; init; } = new Dictionary<string, decimal>();
    public string Spec => Dim is not null ? BomQty.Text(PerQty, Dim, DimUnit) : PerQty is not null ? $"{AuditLog.N(PerQty.Value)} {Unit}" : $"{AuditLog.N(PerUsage)} {Unit}";
}
/// <summary>Một ô lưới cấp phát: số sản phẩm (chiếc) của chủng loại ở size.</summary>
public sealed record IssueCell(string Variant, string Size, decimal Qty);
/// <summary>
/// Ô lưới cấp phát: số chiếc đơn, còn cấp được (theo các loại BOM đã tích – lấy số còn ít nhất), lý do không cấp được (chủng loại thiếu BOM bắt buộc).
/// Dòng bộ (BOM khai theo bộ): Variant = "(Bộ)", đơn vị bộ.
/// </summary>
public sealed record CellCap(string Variant, string Size, decimal Ordered, decimal Remaining, string? Missing = null);

/// <summary>Chủng loại của đơn (số lượng trên một bộ).</summary>
public sealed record OrderVariant(string Code, string Name, decimal QtyPerSet);

/// <summary>Tiến độ cấp theo size của một đối tượng: số lượng đơn hàng, đã cấp (đã xác nhận), đang ở phiếu nháp, còn lại.</summary>
public sealed record SizeProgress(string Size, decimal Ordered, decimal Issued, decimal Draft)
{
    public decimal Remaining => Ordered - Issued - Draft;
}

public sealed record IssuableObject(string Code, string Label, IReadOnlyList<SizeProgress> Sizes);

public sealed record SettlementLine(string Place, long? PlaceId, string Scope, string Material, string MaterialName, string Unit,
    decimal Demand, decimal Issued, decimal Loss, decimal Returned, decimal Balance, decimal OverOrder = 0, decimal WrittenOff = 0)
{
    /// <summary>Số dư cần xử lý (trả / bù): ĐVT đếm được thì bỏ dư lẻ &lt; 1 và làm tròn thiếu lên.</summary>
    public decimal Due => NplUnits.Due(Balance, Unit);
    /// <summary>OverOrder: nhu cầu của phần đã cấp vượt số lượng đơn (giảm đơn sau khi cấp) – đã trừ khỏi Demand.</summary>
    public string Conclusion => Due > 0 ? (OverOrder > 0 ? "Dư (vượt đơn)" : "Dư") : Due < 0 ? "Thiếu" : Balance != 0 ? "Đủ (dư lẻ)" : "Đủ";   // dư lẻ < 1 do cấp nguyên đơn vị đếm được
}

public sealed record SurplusLine(string Material, decimal Qty);

/// <summary>Một dòng hao hụt đã duyệt (phần dư nơi nhận không trả lại được).</summary>
public sealed record WriteOffRow(long Id, string DocNo, long PlaceId, string Place, string Material, string Unit, decimal Qty, string Reason, DateTime At);

/// <summary>Đóng đơn khi còn thiếu (chưa cấp hết số lượng đơn hoặc nơi nhận còn thiếu NPL) cần người dùng xác nhận.</summary>
public sealed class ShortageOnCloseException(string message) : BusinessException(message);
