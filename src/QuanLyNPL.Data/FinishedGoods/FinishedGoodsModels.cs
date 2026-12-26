using Microsoft.Data.Sqlite;

namespace QuanLyNPL.Data;

/// <summary>Chủng loại của mã hàng trong đơn (SL trong 1 bộ).</summary>
public sealed record FgVariant(string Code, string Name, decimal QtyPerSet);

/// <summary>Một ô chủng loại × size của một nơi nhận: đã cấp NPL (phải nhập về), đã nhập thành phẩm, còn phải nhập.</summary>
public sealed record FgReceiptCell(string Variant, string Size, decimal Issued, decimal Received)
{
    public decimal Remaining => Issued - Received;
}

/// <summary>Nơi nhận NPL của đơn là nguồn nhập thành phẩm: đã cấp / đã nhập (tổng số chiếc các chủng loại).</summary>
public sealed record FgSource(long PlaceId, string Place, decimal Issued, decimal Received)
{
    public decimal Remaining => Issued - Received;
}

public sealed record FgLineInput(string Variant, string Size, decimal Qty);

/// <summary>Một dòng khai báo / xác nhận đóng: loại, dãy số (1-20 hoặc 1,4,9), size, số bộ mỗi thùng (null = không kiểm số bộ khi xác nhận).</summary>
public sealed record FgPackRow(string Kind, string Numbers, string Size, decimal? Sets);

/// <summary>Một dòng xuất: loại, size, dãy số thùng / kiện.</summary>
public sealed record FgShipRow(string Kind, string Size, string Numbers);

/// <summary>Tình hình dãy số của một loại: đã khai báo, đã đóng, chưa đóng, đã xuất.</summary>
public sealed record FgPackCount(string Kind, IReadOnlyList<int> Declared, IReadOnlyList<int> Packed, IReadOnlyList<int> Pending, IReadOnlyList<int> Shipped)
{
    public string Text => $"{FinishedGoodsService.KindLabel(Kind)}: khai báo {Declared.Count} ({FinishedGoodsService.Ranges(Declared)}) · đã đóng {Packed.Count}"
        + (Packed.Count > 0 ? $" ({FinishedGoodsService.Ranges(Packed)})" : "") + $" · còn phải đóng {Pending.Count}" + (Pending.Count > 0 ? $" ({FinishedGoodsService.Ranges(Pending)})" : "")
        + (Shipped.Count > 0 ? $" · đã xuất {Shipped.Count}" : "");
}
public sealed record FgSizeSets(string Size, decimal Sets);

public sealed record FgDocRow(long Id, string Type, string DocNo, long OrderId, string OrderNo, string Product, string Place, DateTime CreatedAt,
    string? Note, string? Reason, DateTime? CancelledAt, string? CancelReason, decimal Qty, int Packs)
{
    public bool Cancelled => CancelledAt is not null;
}

/// <summary>Một thùng / kiện: số thứ tự trong dãy của đơn, quy cách size × số bộ, đã đóng chưa, đã xuất bằng phiếu nào.</summary>
public sealed record FgPack(long Id, long OrderId, string Kind, int No, IReadOnlyList<FgSizeSets> Lines, DateTime? PackedAt, string? PackReason, string? OutDocNo)
{
    public decimal Sets => Lines.Sum(l => l.Sets);
    public string KindLabel => FinishedGoodsService.KindLabel(Kind);
    public string Status => OutDocNo is not null ? "Đã xuất" : PackedAt is not null ? "Đã đóng" : "Chưa đóng";
    public string SizesText => string.Join(" + ", Lines.Select(l => $"{l.Size} × {AuditLog.N(l.Sets)}"));
}

/// <summary>Tồn theo size của một đơn: số chiếc từng chủng loại còn trong kho (chưa đóng thùng), số bộ đồng bộ, số bộ đã đóng còn trong kho.</summary>
public sealed record FgSizeStock(string Size, decimal OrderedSets, IReadOnlyDictionary<string, decimal> Pieces, decimal Synced, decimal Packed, decimal Shipped,
    decimal ReceivedSynced, decimal? PackagingSets, decimal PackedTotal)
{
    /// <summary>Chủng loại đang làm size này không đồng bộ được (ít nhất).</summary>
    public string Limiting { get; init; } = "";
}

/// <summary>Tiến độ đóng gói của một đơn (đơn vị: bộ).</summary>
public sealed record FgProgress(long OrderId, string OrderNo, string Customer, string Product, DateTime? Due, decimal Ordered,
    decimal Issued, decimal Received, decimal Packed, decimal Shipped, decimal PacksDeclared, decimal PacksPacked, decimal PacksShipped,
    IReadOnlyList<string> Problems, string Severity);

/// <summary>Bản Lite: nhập thành phẩm vượt số lượng đơn – cần lý do + PIN quản lý.</summary>
public sealed class FgOverOrderException(string message) : BusinessException(message);

/// <summary>Đóng thùng khi NPL đóng gói đã cấp không đủ: cần lý do + PIN.</summary>
public sealed class PackagingShortException(string message) : BusinessException(message);

/// <summary>Đóng đơn khi kho thành phẩm còn hàng chưa xuất: cần quản lý duyệt (lý do + PIN).</summary>
public sealed class FgStockOnCloseException(string message) : BusinessException(message);
