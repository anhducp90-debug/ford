using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

/// <summary>Đáp ứng nhiều đơn của một khách (mục 82): tích đơn cần sản xuất, bảng tính chung theo mã NPL và từng đơn.</summary>
public sealed partial class CheckScreen
{
    Control[] Modes()
    {
        Button B(string t, bool many)
        {
            var b = Ui.Btn(t, () => { if (_many == many) return; _many = many; _mat = null; Reload(); }, primary: _many == many); b.Classes.Add("view-toggle"); return b;
        }
        return new Control[] { B("Một đơn", false), B("Nhiều đơn của khách", true) };
    }

    Control BuildMany()
    {
        var open = X.Q.Orders(status: "OPEN");
        var customers = Opts.Customers().Where(k => open.Any(o => o.CustomerId == k.Value)).ToList();
        if (customers.Count == 0) return Ui.Col(Ui.Row(Modes()), Ui.Banner("Không có đơn đang mở.", "warn"));
        if (_cust is null || customers.All(k => k.Value != _cust))
            _cust = open.FirstOrDefault(o => o.Id == (_order ?? Opts.WorkingOrder))?.CustomerId is long wk && customers.Any(k => k.Value == wk) ? wk : customers[0].Value;
        var cust = _cust!.Value;
        var p = X.Reports.PlanCheck(cust);
        var on = p.Counted.ToList(); var off = p.Orders.Where(o => !o.On).ToList();
        var only = new CheckBox { Content = "Chỉ mã thiếu", IsChecked = _onlyShort };
        only.IsCheckedChanged += (_, _) => { _onlyShort = only.IsChecked == true; Reload(); };
        ReportTable Table() => Ui.Form(X.Reports.PlanTable(cust, _onlyShort), customerId: cust);

        var cards = new WrapPanel();
        foreach (var o in p.Orders) cards.Children.Add(OrderCard(o));
        var all = off.Count == 0 ? null : Ui.Btn("Chọn tất cả", () => Ui.Try(() => { foreach (var o in off) X.Orders.SetPlanned(o.Id, true); Reload(); }));

        var inc = on.Where(o => o.Incomplete).Select(o => o.No).ToList();
        var skip = off.Count == 0 ? "" : $" Không tính: {string.Join(", ", off.Select(o => o.No))}.";
        var held = off.Where(o => o.HeldText.Length > 0).ToList();
        var shown = p.Rows.Where(r => !_onlyShort || r.Balance < 0).ToList();
        return Ui.Col(
            Ui.Row(Modes().Concat(new Control?[] { Ui.Label("Khách hàng"), Ui.Combo(customers, _cust, 320, v => { _cust = v; Reload(); }), only,
                Ui.BtnAsync("Xuất Excel", () => Ui.Export(Table(), false)), Ui.BtnAsync("Xuất PDF", () => Ui.Export(Table(), true)) }).ToArray()),
            Ui.Card("Chọn đơn cần sản xuất để tính",
                Ui.Row(Ui.Hint($"Đang tính {on.Count} / {p.Orders.Count} đơn mở. Đơn bỏ tích vẫn là đơn mở; lập phiếu cấp cho đơn đó thì phần mềm tự tính lại."), all), cards),
            on.Count == 0 ? Ui.Banner("Chưa tích đơn nào. Tích đơn cần sản xuất để tính.", "warn")
                : p.ShortMaterials > 0 ? Ui.Banner($"THIẾU {p.ShortMaterials} mã NPL cho {on.Count} đơn đã chọn." + skip, "warn")
                : inc.Count == 0 ? Ui.Banner($"ĐỦ NPL cho {on.Count} đơn đã chọn." + skip, "ok") : null,
            inc.Count == 0 ? null : Ui.Banner($"CHƯA ĐỦ DỮ LIỆU BOM: {string.Join(", ", inc)} – các mã NPL của đơn này chưa kết luận đủ hay thiếu.", "warn"),
            held.Count == 0 ? null : Ui.Banner("Đơn không tính vẫn đang giữ NPL, đã trừ khỏi tồn dùng được: " + string.Join("; ", held.Select(o => $"{o.No} ({o.HeldText})")) +
                ". Không cần giữ nữa thì nhả giữ kho hoặc xóa phiếu cấp nháp của đơn đó.", "info"),
            on.Count == 0 ? null : Ui.Card(null, shown.Count == 0 ? Ui.Hint(p.Rows.Count == 0 ? "Các đơn đã chọn không còn NPL nào phải cấp." : "Không có mã NPL thiếu.") : Matrix(shown, on),
                Ui.Hint("Đơn hạn giao sớm được tính trước; NPL đơn đã giữ kho hoặc có phiếu cấp nháp thuộc về đơn đó. Số ở cột đơn là phần còn phải cấp.")));
    }

    Control OrderCard(PlanOrder o)
    {
        var text = new StackPanel { Spacing = 1, Children = {
            new TextBlock { Text = $"{o.No} · {o.Product}", FontWeight = FontWeight.SemiBold, Foreground = o.On ? Ui.Ink : Ui.Muted, TextTrimming = TextTrimming.CharacterEllipsis },
            new TextBlock { Text = (o.Due is DateTime d ? $"Hạn {Ui.D(d)}" : "Chưa có hạn giao") + " · " + o.Stage, FontSize = 12, Foreground = Ui.Muted, TextTrimming = TextTrimming.CharacterEllipsis } } };
        var chip = !o.On ? Ui.Chip("Không tính", "muted") : o.Incomplete ? Ui.Chip("Chưa đủ BOM", "warn") : o.ShortCount > 0 ? Ui.Chip($"Thiếu {o.ShortCount} mã", "bad") : Ui.Chip("Đủ NPL", "ok");
        chip.Margin = new Thickness(8, 0, 0, 0);
        var body = new DockPanel { Width = 330 };
        DockPanel.SetDock(chip, Dock.Right); body.Children.Add(chip); body.Children.Add(text);
        var cb = new CheckBox { Content = body, IsChecked = o.On, Tag = o.No, VerticalContentAlignment = VerticalAlignment.Center };
        cb.Classes.Add("plan-order"); ToolTip.SetTip(cb, $"{o.No} · {o.Product}");
        cb.IsCheckedChanged += (_, _) => Ui.Try(() => { X.Orders.SetPlanned(o.Id, cb.IsChecked == true); Reload(); });
        return new Border { Child = cb, BorderBrush = o.On ? Ui.Accent : Ui.Line, Background = o.On ? Ui.AccentSoft : Ui.Surface, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 6), Margin = new Thickness(0, 0, 10, 10) };
    }

    static Control Matrix(List<PlanRow> rows, List<PlanOrder> on)
    {
        var g = new Grid { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 14) };   // chừa chỗ cho thanh cuộn ngang
        foreach (var wd in new double[] { 125, 150, 56, 108, 104, 98 }.Concat(on.Select(_ => 112d))) g.ColumnDefinitions.Add(new ColumnDefinition(wd, GridUnitType.Pixel));
        void Put(int r, int col, bool right, params (string t, IBrush fg, bool bold, double size)[] parts)
        {
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            foreach (var (t, fg, bold, size) in parts)
            {
                var tb = new TextBlock { Text = t, Foreground = fg, FontSize = size, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, TextTrimming = TextTrimming.CharacterEllipsis,
                    HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left };
                ToolTip.SetTip(tb, t); sp.Children.Add(tb);
            }
            var b = new Border { Child = sp, Padding = new Thickness(8, 6), BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 0, 0, 1), Background = r == 0 ? Ui.Surface2 : null };
            Grid.SetRow(b, r); Grid.SetColumn(b, col); g.Children.Add(b);
        }
        g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        var heads = new[] { "Mã NPL", "Tên", "ĐVT", "Tồn dùng được", "Tổng còn cần", "Thừa / thiếu" };
        for (var i = 0; i < heads.Length; i++) Put(0, i, i > 2, (heads[i], Ui.Muted, true, 12));
        for (var i = 0; i < on.Count; i++) Put(0, 6 + i, true, (on[i].No, Ui.Navy, true, 12.5), (on[i].Due is DateTime d ? $"hạn {d:dd/MM}" : "chưa có hạn", Ui.Muted, false, 12));
        for (var k = 0; k < rows.Count; k++)
        {
            var r = rows[k]; var n = k + 1; g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Put(n, 0, false, (r.Code, Ui.Ink, true, 13.5)); Put(n, 1, false, (r.Name, Ui.Ink, false, 13.5)); Put(n, 2, false, (r.Unit, Ui.Ink, false, 13.5));
            Put(n, 3, true, (Ui.N(r.Free), r.Free < 0 ? Ui.Bad : Ui.Ink, false, 13.5)); Put(n, 4, true, (Ui.N(r.Need), Ui.Ink, false, 13.5));
            if (r.Balance is decimal b) Put(n, 5, true, ((b > 0 ? "+" : "") + Ui.N(b), b < 0 ? Ui.Bad : Ui.Ok, true, 13.5));
            else Put(n, 5, true, ("chưa đủ dữ liệu", Ui.Warn, false, 12));
            for (var i = 0; i < on.Count; i++)
                if (!r.Cells.TryGetValue(on[i].Id, out var x)) Put(n, 6 + i, true, ("–", Ui.Muted, false, 13.5));
                else if (r.Balance is null) Put(n, 6 + i, true, (Ui.N(x.Need), Ui.Ink, false, 13.5));
                else Put(n, 6 + i, true, (Ui.N(x.Need), Ui.Ink, false, 13.5), (x.Short > 0 ? "thiếu " + Ui.N(x.Short) : "đủ", x.Short > 0 ? Ui.Bad : Ui.Ok, x.Short > 0, 12));
        }
        g.Classes.Add("plan-matrix");
        return new ScrollViewer { Content = g, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }
}
