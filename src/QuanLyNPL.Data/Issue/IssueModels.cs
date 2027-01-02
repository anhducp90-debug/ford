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

/// <summary>
/// Tiến độ cấp của MỘT khâu (Tổ cắt / Sản xuất / Đóng gói). Mỗi khâu báo riêng, không cộng gộp: Đóng gói đếm theo bộ, hai khâu kia theo chiếc (mục 88).
/// Chỉ tính phiếu đã xác nhận. Chi tiết đơn, Tổng quan, Việc cần làm cùng dùng để số liệu khớp nhau.
/// </summary>
public sealed record StageIssued(string Type, decimal Ordered, decimal Issued)
{
    public bool Done => Issued >= Ordered;
    /// <summary>"chưa cấp" / "40%" / "đủ 100%" – làm tròn xuống: còn thiếu không thành 100%, đã cấp không thành 0%.</summary>
    public string State => Done ? "đủ 100%" : Issued <= 0 ? "chưa cấp" : Num.PctDone(Issued, Ordered) is > 0 and var p ? AuditLog.N(p) + "%" : "dưới 0,1%";
    public string Text => $"{IssueScopes.Label(Type)}: {State}";

    /// <summary>Các khâu đơn có dùng, theo thứ tự Tổ cắt → Sản xuất → Đóng gói.</summary>
    public static List<StageIssued> Of(IEnumerable<(string Type, IssuableObject Obj, SizeProgress P)> progress) =>
        progress.GroupBy(p => p.Type).Select(g => new StageIssued(g.Key, g.Sum(p => p.P.Ordered), g.Sum(p => Math.Min(p.P.Issued, p.P.Ordered))))
            .Where(s => s.Ordered > 0).ToList();
    public static string Line(IEnumerable<StageIssued> stages) => string.Join(" · ", stages.Select(s => s.Text));
}
