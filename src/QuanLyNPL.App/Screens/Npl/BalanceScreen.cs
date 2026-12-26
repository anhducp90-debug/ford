using Avalonia.Controls;

namespace QuanLyNPL.App.Screens;

/// <summary>Cân đối tổ: mọi đơn đang mở, mỗi nơi nhận đang dư / thiếu gì và xử lý ngay tại chỗ (<see cref="PlaceBalance"/>).</summary>
public sealed class BalanceScreen : Screen
{
    public override string Title => "Cân đối tổ";
    public override string Subtitle => "Mọi nơi nhận đang dư hoặc thiếu NPL so với định mức × số sản phẩm đã cấp, trên tất cả đơn đang mở.";

    protected override Control Build()
    {
        var cards = X.Q.Orders().Where(o => o.Status == "OPEN")
            .Select(o => PlaceBalance.Card($"Đơn {o.No} · {o.ProductCode} · {o.CustomerCode}", o.Id, Reload)).Where(c => c is not null).ToArray();
        return cards.Length > 0 ? Ui.Col(cards)
            : Ui.Banner("Mọi nơi nhận của các đơn đang mở đều cân đối – không dư, không thiếu.", "ok");
    }
}
