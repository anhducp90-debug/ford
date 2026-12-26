using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

/// <summary>
/// Khối xử lý dư / thiếu của MỘT đơn, dùng chung cho Cân đối tổ và Quyết toán: mỗi nơi nhận một bảng (mã, tên, ĐVT, dư, thiếu)
/// và cùng một bộ nút – trả hết phần dư, chuyển sang đơn khác, duyệt hao hụt, bù đủ phần thiếu, sửa số lượng.
/// </summary>
internal static class PlaceBalance
{
    /// <summary>Khung dư / thiếu của đơn; null khi mọi nơi nhận đã cân đối.</summary>
    public static Control? Card(string title, long orderId, Action reload)
    {
        var s = App.X.Issue.Settlement(orderId).Where(x => x.PlaceId is not null && x.Due != 0).ToList();
        if (s.Count == 0) return null;
        var card = Ui.Card(title);
        var col = (StackPanel)card.Child!;
        foreach (var g in s.GroupBy(x => (Id: x.PlaceId!.Value, x.Place)))
        {
            if (col.Children.Count > 1) col.Children.Add(new Border { Height = 1, Background = Ui.Line, Margin = new Thickness(0, 6) });
            var block = Ui.Col(Ui.Text(g.Key.Place, Ui.Navy, true), Lines(g.ToList()), Buttons(orderId, g.Key.Id, g.Key.Place, g.ToList(), reload));
            block.Classes.Add("place-balance");
            col.Children.Add(block);
        }
        return card;
    }

    static Control Lines(IReadOnlyList<SettlementLine> lines)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("150,260,70,110,110"), HorizontalAlignment = HorizontalAlignment.Left };
        void Cell(string text, int row, int col, IBrush? color, bool bold)
        {
            var t = Ui.Text(text, color, bold); t.Margin = new Thickness(0, 2, 14, 2); t.TextWrapping = TextWrapping.NoWrap; t.TextTrimming = TextTrimming.CharacterEllipsis;
            if (col >= 3) { t.HorizontalAlignment = HorizontalAlignment.Right; t.TextAlignment = TextAlignment.Right; }
            if (col == 1) ToolTip.SetTip(t, text);
            Grid.SetRow(t, row); Grid.SetColumn(t, col); g.Children.Add(t);
        }
        void Row(int row, string[] cells, Func<int, IBrush?> color, Func<int, bool> bold)
        {
            g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (var i = 0; i < cells.Length; i++) Cell(cells[i], row, i, color(i), bold(i));
        }
        Row(0, new[] { "Mã NPL", "Tên", "ĐVT", "Dư", "Thiếu" }, _ => Ui.Muted, _ => true);
        var r = 1;
        foreach (var l in lines)
            Row(r++, new[] { l.Material, l.MaterialName, l.Unit, l.Due > 0 ? Ui.N(l.Due) : "", l.Due < 0 ? Ui.N(-l.Due) : "" },
                i => i == 3 ? Ui.Warn : i == 4 ? Ui.Bad : i == 2 ? Ui.Muted : null, i => i >= 3);
        return new ScrollViewer { Content = g, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    }

    static Control Buttons(long orderId, long placeId, string place, IReadOnlyList<SettlementLine> lines, Action reload)
    {
        var over = lines.Where(x => x.Due > 0).ToList(); var under = lines.Where(x => x.Due < 0).ToList();
        var units = App.X.Q.Materials().ToDictionary(m => m.Code, m => m.Unit);
        string List(IEnumerable<(string Material, decimal Qty)> xs) => string.Join("\n", xs.Select(x => $"  {x.Material}: {Ui.N(x.Qty)} {units.GetValueOrDefault(x.Material)}"));
        return Ui.Row(
            over.Count == 0 ? null : Ui.BtnAsync("Trả hết phần dư", async () =>
            {   // liệt kê đúng mã thực trả: nơi đang giữ NPL thay thế thì trả mã thay thế
                if (!await Dialog.Confirm("Trả phần dư", $"{place} trả về kho:\n{List(App.X.Issue.SurplusToReturn(orderId, placeId))}\nLập và xác nhận phiếu trả luôn?", "Trả về kho")) return;
                var no = App.X.Q.NextNo("TR"); App.X.Issue.ReturnSurplus(orderId, placeId, no);
                App.Main.Status($"Đã trả phần dư của {place} (phiếu {no}).", "ok"); reload();
            }, primary: true),
            under.Count == 0 ? null : Ui.BtnAsync("Bù đủ phần thiếu", async () =>
            {
                if (!await Dialog.Confirm("Bù phần thiếu", $"Xuất bù cho {place}:\n{List(under.Select(x => (x.Material, -x.Due)))}\nLập và xác nhận phiếu xuất bù luôn?", "Xuất bù")) return;
                var no = App.X.Q.NextNo("XB"); App.X.Issue.SupplementShortage(orderId, placeId, no);
                App.Main.Status($"Đã xuất bù cho {place} (phiếu {no}).", "ok"); reload();
            }, primary: over.Count == 0),
            Ui.Btn("Sửa số lượng…", () => ReturnScreen.Open(orderId, placeId, over.Count > 0 ? ReturnScreen.Tab.Tra : ReturnScreen.Tab.BoSung)),
            over.Count == 0 ? null : Ui.Btn("Chuyển phần dư sang đơn khác…", () => App.Main.Open(SurplusScreen.ScreenTitle, new SurplusScreen(orderId))),
            over.Count == 0 ? null : Ui.BtnAsync("Duyệt hao hụt…", async () =>
            {
                if (await Dialog.ReasonAndPin("Duyệt hao hụt – " + place, $"Phần {place} không trả lại được (đã nhập phiếu trả phần còn dùng được):\n{List(over.Select(x => (x.Material, x.Due)))}\n\n" +
                    $"Ghi hao hụt của {place}, không đổi tồn kho. Quản lý nhập lý do và PIN.") is not string why) return;
                App.X.Issue.WriteOff(orderId, placeId, over.Select(x => (x.Material, x.Due)).ToList(), App.X.Q.NextNo("HH"), why);
                App.Main.Status($"Đã duyệt hao hụt của {place}.", "ok"); reload();
            }));
    }
}
