namespace QuanLyNPL.Core;

/// <summary>Chủng loại thuộc mã hàng; QtyPerSet = số sản phẩm trong 1 bộ.</summary>
public sealed record VariantConfig(string Code, decimal QtyPerSet);

/// <summary>
/// Dòng đơn hàng: số bộ theo size mặc định. <paramref name="Pieces"/> (tùy chọn): số chiếc riêng của từng chủng loại ở size này
/// khi đơn đặt số lượng khác nhau theo chủng loại; chủng loại không có trong danh sách = số bộ × SL/bộ.
/// Số bộ vẫn dùng cho BOM theo bộ, đóng thùng / kiện và tiến độ theo bộ.
/// </summary>
public sealed record OrderLine(string DefaultSize, decimal Sets, IReadOnlyDictionary<string, decimal>? Pieces = null)
{
    /// <summary>Số chiếc của chủng loại ở size này.</summary>
    public decimal PiecesOf(string variant, decimal qtyPerSet) =>
        Pieces is not null && Pieces.TryGetValue(variant, out var p) ? p : Sets * qtyPerSet;

    /// <summary>Có chủng loại nào đặt khác số bộ × SL/bộ không.</summary>
    public bool HasCustomPieces(IEnumerable<VariantConfig> variants) => Pieces is not null && variants.Any(v => PiecesOf(v.Code, v.QtyPerSet) != Sets * v.QtyPerSet);
}

/// <summary>Quy đổi: (chủng loại, size mặc định) -> size đích của chủng loại. Nhiều size mặc định có thể về cùng 1 size đích.</summary>
public sealed class SizeMap
{
    private readonly Dictionary<(string, string), string> _map = new();
    public SizeMap Add(string variant, string defaultSize, string variantSize)
    { _map[(variant, defaultSize)] = variantSize; return this; }
    public string? Resolve(string variant, string defaultSize) =>
        _map.TryGetValue((variant, defaultSize), out var s) ? s : null;
}

/// <summary>
/// BOM (đã chọn phiên bản).
/// PerSet = true: BOM theo bộ — số lượng = số bộ, size = size mặc định của mã hàng (Tổ cắt/Sản xuất/Đóng gói theo bộ).
/// ScopeVariant = mã chủng loại: BOM theo chủng loại — số lượng = số sản phẩm của chủng loại, size = size đã quy đổi.
/// Cả hai null/false: BOM cũ áp dụng cho mọi chủng loại.
/// </summary>
public sealed record Bom(string Id, string? ScopeVariant, bool PerSet = false, string? Name = null)
{
    public string Label => Name ?? Id;
}

/// <summary>
/// Dòng định mức. Size "*" là định mức nền; VariantCode null = mọi chủng loại trong phạm vi BOM.
/// Part = hạng mục (vd. Thân, Tay, Túi): cùng một NPL có thể có nhiều hạng mục, mỗi hạng mục khai theo cách riêng
/// (nền / vóc / chiều cao / size); nhu cầu của NPL = tổng các hạng mục. "" = hạng mục mặc định.
/// </summary>
public sealed record BomLine(string BomId, string MaterialCode, string SizeCode,
    decimal Usage, decimal WastePercent = 0m, string? VariantCode = null, string Part = "");

public sealed record BreakdownRow(string Variant, string VariantSize, decimal Qty);

public sealed record DemandSource(string BomId, string Variant, string VariantSize,
    string MaterialCode, decimal Qty);

public enum IssueKind { MissingSizeMap, MissingBom, InvalidData }
/// <summary>Cảnh báo dữ liệu. Material khác null: chỉ dòng NPL đó chưa đủ dữ liệu (thiếu định mức ở size cần tính); null: cả đơn.</summary>
public sealed record Issue(IssueKind Kind, string Message, string? Material = null);

/// <summary>NPL theo size chưa có định mức cho một size của đơn (BOM, NPL, size).</summary>
public sealed record SizeGap(string Bom, string Material, string Size);

public sealed record DemandResult(
    IReadOnlyList<BreakdownRow> Breakdown,
    IReadOnlyList<DemandSource> Sources,
    IReadOnlyDictionary<string, decimal> TotalByMaterial,   // đã làm tròn 2 số lẻ
    IReadOnlyList<Issue> Issues)
{
    public bool IsComplete => Issues.Count == 0;
    /// <summary>
    /// UX-02 (mục 77): NPL khai theo size cụ thể (không có dòng * cho mọi size) mà KHÔNG có dòng cho một size của đơn → tính 0 ở size đó.
    /// Không chặn (mục 17: ô trống = không dùng), chỉ để cảnh báo – ghi 0 trong BOM nếu size đó thật sự không dùng NPL này.
    /// </summary>
    public IReadOnlyList<SizeGap> Gaps { get; init; } = Array.Empty<SizeGap>();
    /// <summary>Không có cảnh báo cấp đơn (thiếu BOM cả chủng loại, dữ liệu sai…); các NPL thiếu định mức theo size được báo riêng.</summary>
    public bool OrderComplete => Issues.All(i => i.Material is not null);
    /// <summary>Các NPL chưa đủ định mức cho size cần tính.</summary>
    public IReadOnlySet<string> IncompleteMaterials => Issues.Where(i => i.Material is not null).Select(i => i.Material!).ToHashSet();
}
