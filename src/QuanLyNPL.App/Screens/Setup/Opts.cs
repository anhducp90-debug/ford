using Avalonia.Controls;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

internal static class Opts
{
    public static List<Opt<long?>> Customers(bool activeOnly = true, string? all = null)
    {
        var l = App.X.Q.Customers(activeOnly).Select(c => new Opt<long?>($"{c.Code} – {c.Name}", c.Id)).ToList();
        if (all is not null) l.Insert(0, new Opt<long?>(all, null));
        return l;
    }

    public static List<Opt<long?>> Products(bool activeOnly = true, long? customerId = null) =>
        App.X.Q.Products(customerId, activeOnly).Select(p => new Opt<long?>($"{p.Code} – {p.Name} ({p.CustomerCode})", p.Id)).ToList();

    public static List<Opt<string>> Materials(long? customerId, bool activeOnly = true) =>
        App.X.Q.Materials(customerId, activeOnly).Where(m => customerId is null || m.CustomerId == customerId)
            .Select(m => new Opt<string>($"{m.Code} – {m.Name} ({m.Unit})", m.Code)).ToList();

    /// <summary>
    /// Đơn đang làm: chọn đơn ở màn nào thì các màn khác (nhập / đóng thùng / xuất thành phẩm, cấp phát, trả – bù, kiểm tra đáp ứng…) mở ra với đúng đơn đó,
    /// không phải chọn lại mỗi màn.
    /// </summary>
    public static long? WorkingOrder { get; set; }

    /// <summary>Đơn mặc định của ô chọn đơn: đơn đang làm nếu có trong danh sách, không thì đơn đầu tiên.</summary>
    public static long? DefaultOrder(List<Opt<long?>> orders) =>
        WorkingOrder is long w && orders.Any(o => o.Value == w) ? w : orders.FirstOrDefault(o => o.Value is not null)?.Value;

    public static List<Opt<long?>> Orders(bool openOnly = true) =>
        App.X.Q.Orders(status: openOnly ? "OPEN" : null).Select(o => new Opt<long?>($"{o.No} – {o.ProductCode} ({o.CustomerCode}){(o.Status == "OPEN" ? "" : " · đã đóng")}", o.Id)).ToList();
}
