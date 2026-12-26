using Microsoft.Data.Sqlite;

namespace QuanLyNPL.Data;

/// <summary>
/// Kho thành phẩm (đóng gói):
/// 1. Nhập từ nơi nhận NPL theo chủng loại × size; lũy kế không vượt số đã cấp NPL cho nơi đó (khâu Sản xuất, không có thì khâu Cắt).
/// 2. Tồn đồng bộ: theo đơn + size, min(số chiếc chủng loại ÷ SL trong 1 bộ).
/// 3. Thùng / kiện: khai báo trước dãy số và quy cách size; xác nhận đã đóng từng số (trừ tồn đồng bộ, kiểm tra NPL đóng gói đã cấp).
/// 4. Xuất theo thùng / kiện đã đóng; xuất lẻ bộ chưa đóng thùng là ngoại lệ (lý do + PIN).
/// Đơn vị số lượng: chiếc (chủng loại) và bộ (đồng bộ / thùng); size là size của mã hàng.
/// </summary>
public sealed partial class FinishedGoodsService(SqliteConnection c, OrderService orders, IssueService issue)
{
    /// <summary>
    /// Bản Lite – kho thành phẩm độc lập (không có kho NPL): giới hạn nhập = số lượng đơn theo chủng loại × size cho cả đơn (mọi nơi giao),
    /// nhập vượt cần lý do + PIN; size hoạt động = size có số lượng đơn; không kiểm NPL đóng gói.
    /// </summary>
    public bool Standalone { get; set; }

    public const string Thung = "THUNG", Kien = "KIEN";
    public static string KindLabel(string k) => k == Kien ? "Kiện" : "Thùng";

    // ---------------- Danh mục của đơn ----------------

    public List<FgVariant> Variants(long orderId)
    {
        var names = Db.Query(c, "SELECT v.code,v.name FROM variant v JOIN \"order\" o ON o.product_id=v.product_id WHERE o.id=$o", r => (r.GetString(0), r.GetString(1)), null, ("$o", orderId))
            .ToDictionary(x => x.Item1, x => x.Item2);
        return orders.LoadSnapshot(orderId).Variants.Select(v => new FgVariant(v.Code, names.GetValueOrDefault(v.Code, v.Code), v.QtyPerSet)).ToList();
    }

    /// <summary>Size của đơn theo thứ tự lưới size, kèm số bộ đơn.</summary>
    public List<FgSizeSets> Sizes(long orderId) => orders.LoadLines(orderId).Select(l => new FgSizeSets(l.DefaultSize, l.Sets)).ToList();

    /// <summary>Số chiếc đơn đặt của từng chủng loại × size (số bộ × SL/bộ, hoặc số chiếc đặt riêng).</summary>
    public Dictionary<(string v, string s), decimal> OrderedPieces(long orderId)
    {
        var vars = Variants(orderId);
        return orders.LoadLines(orderId).SelectMany(l => vars.Select(v => (k: (v.Code, l.DefaultSize), q: l.PiecesOf(v.Code, v.QtyPerSet))))
            .GroupBy(x => x.k).ToDictionary(g => g.Key, g => g.Sum(x => x.q));
    }

    /// <summary>Size riêng của chủng loại (bảng quy đổi) khi khác size mã hàng, vd. "32"; trùng thì "".</summary>
    public Dictionary<(string variant, string size), string> VariantSizes(long orderId) =>
        orders.LoadSnapshot(orderId).Maps.Where(m => m.VariantSize != m.DefaultSize).ToDictionary(m => (m.Variant, m.DefaultSize), m => m.VariantSize);
}
