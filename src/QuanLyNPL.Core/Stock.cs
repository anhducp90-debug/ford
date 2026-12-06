namespace QuanLyNPL.Core;

/// <summary>
/// IssuedToOrder: lượng đã cấp ròng cho chính đơn (cấp + bù − trả) – phần nhu cầu này đã được đáp ứng.
/// Received: tổng thực nhập của mã NPL (mọi phiếu nhập đã xác nhận, gồm tồn đầu kỳ, trừ phiếu nhập đã hủy) – chỉ để hiển thị.
/// HeldForOrder: lượng trên các phiếu cấp NHÁP chưa xác nhận của chính đơn (thực cấp nếu đã nhập, chưa nhập thì đề xuất).
/// ReservedForOthers: lượng giữ cho đơn khác (giữ kho + phiếu cấp / xuất nháp của đơn khác).
/// LossIssued: lượng xuất bù hao hụt vượt định mức cho đơn (đã ra khỏi kho nhưng không tính vào nhu cầu).
/// OtherOut: xuất cho đơn khác, xuất khác, chuyển khách hàng, kiểm kê / điều chỉnh (dương = làm giảm tồn).
/// Mỗi dòng luôn cân: OnHand = Received − IssuedToOrder − LossIssued − OtherOut.
/// </summary>
public sealed record StockPosition(string MaterialCode, decimal OnHand, decimal ReservedForOthers, decimal IssuedToOrder = 0m, decimal Received = 0m, decimal HeldForOrder = 0m,
    decimal LossIssued = 0m, decimal OtherOut = 0m);

public enum FulfillStatus { Enough, Short, Incomplete }

/// <summary>Incomplete: NPL chưa đủ định mức cho size có trong đơn – nhu cầu chỉ là tạm tính các size đã có, không kết luận.</summary>
public sealed record AvailabilityLine(string MaterialCode, decimal Demand, decimal OnHand,
    decimal Reserved, decimal Available, decimal Shortage, decimal Issued = 0m, bool Incomplete = false, decimal Received = 0m, decimal Held = 0m,
    decimal LossIssued = 0m, decimal OtherOut = 0m)
{
    /// <summary>Cân đối = đã cấp + tồn thực tế − giữ cho đơn khác − nhu cầu: dương = thừa, âm = thiếu (Shortage = −Cân đối khi âm).</summary>
    public decimal Balance => Issued + OnHand - Reserved - Demand;
    /// <summary>Phiếu cấp nháp (của đơn + đơn khác) vượt tồn thực tế: tồn khả dụng âm.</summary>
    public bool OverCommitted => Available < 0;
}

public sealed record AvailabilityResult(FulfillStatus Status, IReadOnlyList<AvailabilityLine> Lines);

public static class Stock
{
    /// <summary>Tồn thực tế = nhập + điều chỉnh tăng + trả − xuất − điều chỉnh giảm (qty đã mang dấu).</summary>
    public static decimal OnHand(IEnumerable<decimal> signedConfirmedTxns) => signedConfirmedTxns.Sum();

    public static AvailabilityResult Check(DemandResult demand, IEnumerable<StockPosition> stock)
    {
        var pos = stock.ToDictionary(s => s.MaterialCode);
        var lines = new List<AvailabilityLine>();
        var incomplete = demand.IncompleteMaterials;
        var all = demand.TotalByMaterial.Keys.Union(incomplete).Distinct().OrderBy(k => k, StringComparer.Ordinal);
        foreach (var mat in all)
        {
            var need = demand.TotalByMaterial.GetValueOrDefault(mat);
            pos.TryGetValue(mat, out var p);
            var onHand = p?.OnHand ?? 0m;
            var reserved = p?.ReservedForOthers ?? 0m;
            var held = p?.HeldForOrder ?? 0m;
            // Tồn khả dụng = tồn thực tế − giữ cho phiếu nháp của đơn − giữ cho đơn khác
            var avail = onHand - held - reserved;
            var issued = p?.IssuedToOrder ?? 0m;
            // Thiếu = nhu cầu − đã cấp − đang giữ trên phiếu nháp của đơn − tồn khả dụng
            lines.Add(new(mat, need, onHand, reserved, avail, Math.Max(0m, need - issued - held - avail), issued, incomplete.Contains(mat), p?.Received ?? 0m, held,
                p?.LossIssued ?? 0m, p?.OtherOut ?? 0m));
        }
        // Dữ liệu chưa đủ thì không bao giờ kết luận ĐỦ: lỗi cấp đơn → cả đơn chưa đủ; NPL thiếu định mức → chỉ dòng đó,
        // các NPL khác vẫn kết luận THIẾU / ĐỦ; còn dòng chưa đủ dữ liệu thì không kết luận ĐỦ cho cả đơn.
        var status = !demand.OrderComplete ? FulfillStatus.Incomplete
            : lines.Any(l => !l.Incomplete && l.Shortage > 0) ? FulfillStatus.Short
            : lines.Any(l => l.Incomplete) ? FulfillStatus.Incomplete : FulfillStatus.Enough;
        return new(status, lines);
    }
}
