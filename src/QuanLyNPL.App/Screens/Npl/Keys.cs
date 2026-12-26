using Avalonia.Controls;
using Avalonia.Layout;
using QuanLyNPL.Core;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

internal static class Keys
{
    /// <summary>Các nơi nhận đã có sổ cân đối (đã nhận NPL) của đơn.</summary>
    public static List<Opt<long?>> ForOrder(long orderId) =>
        App.X.Issue.LedgerKeys(orderId).Where(k => k.place is not null).GroupBy(k => k.place).Select(g => new Opt<long?>(g.First().placeName, g.Key)).ToList();
    public static List<Opt<long?>> Receivers() => App.X.Q.Places(forFrom: false, activeOnly: true).Select(p => new Opt<long?>($"{p.Code} – {p.Name}", p.Id)).ToList();
}
