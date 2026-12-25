using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using QuanLyNPL.Core;
using QuanLyNPL.Data;

namespace QuanLyNPL.App;

/// <summary>
/// Đơn đặt số lượng khác nhau theo chủng loại: bảng số chiếc chủng loại × size, bên dưới bảng số bộ.
/// Ô trống = số bộ × SL/bộ (hiện mờ); chỉ ô đã gõ mới là số đặt riêng. Số bộ vẫn dùng cho BOM theo bộ và thùng / kiện.
/// </summary>
public static class VariantQty
{
    public const string Toggle = "Số lượng khác nhau theo chủng loại";

    static decimal Parse(string? t, string field) => string.IsNullOrWhiteSpace(t) ? 0 : Ui.Dec(t, field);
    static decimal Safe(string? t) { try { return Parse(t, "số lượng"); } catch (BusinessException) { return 0; } }

    /// <summary>Dòng đơn từ số bộ + số chiếc đã gõ (khi bật đặt theo chủng loại).</summary>
    public static List<OrderLine> Lines(IEnumerable<string> sizes, Dictionary<string, string> sets, Dictionary<(string v, string s), string> pieces, bool on)
    {
        var res = new List<OrderLine>();
        foreach (var s in sizes)
        {
            var set = Parse(sets.GetValueOrDefault(s), "số bộ size " + s);
            var p = on ? pieces.Where(kv => kv.Key.s == s && !string.IsNullOrWhiteSpace(kv.Value))
                .ToDictionary(kv => kv.Key.v, kv => Parse(kv.Value, $"số chiếc {kv.Key.v} size {s}")) : new Dictionary<string, decimal>();
            if (set == 0 && p.Values.All(x => x == 0)) continue;
            res.Add(new OrderLine(s, set, p.Count == 0 ? null : p));
        }
        return res;
    }

    /// <summary>Nạp số chiếc đặt riêng của đơn có sẵn (chỉ ô khác số bộ × SL/bộ).</summary>
    public static bool Load(IEnumerable<OrderLine> lines, IReadOnlyList<VariantRow> vars, Dictionary<(string v, string s), string> pieces)
    {
        pieces.Clear();
        foreach (var l in lines.Where(l => l.Pieces is not null))
            foreach (var v in vars)
                if (l.PiecesOf(v.Code, v.QtyPerSet) != l.Sets * v.QtyPerSet) pieces[(v.Code, l.DefaultSize)] = Ui.N(l.PiecesOf(v.Code, v.QtyPerSet));
        return pieces.Count > 0;
    }

    /// <summary>Hộp bật / tắt + bảng (vẽ lại khi số bộ đổi: gọi refresh).</summary>
    public static (Control view, Action refresh) Panel(IReadOnlyList<VariantRow> vars, IReadOnlyList<string> sizes, Dictionary<string, string> sets,
        Dictionary<(string v, string s), string> pieces, Func<bool> isOn, Action<bool> setOn)
    {
        var host = new Border();
        var cb = new CheckBox { Content = Toggle, IsChecked = isOn() };
        ToolTip.SetTip(cb, "Vd. size 110/56 đặt 100 bộ nhưng 120 áo, 100 quần. Ô để trống = số bộ × SL/bộ.");
        void Render()
        {
            if (!isOn() || vars.Count == 0) { host.Child = null; return; }
            var used = sizes.Where(s => Safe(sets.GetValueOrDefault(s)) != 0 || pieces.Any(kv => kv.Key.s == s && !string.IsNullOrWhiteSpace(kv.Value))).ToList();
            if (used.Count == 0) { host.Child = Ui.Hint("Nhập số bộ theo size trước, rồi sửa số chiếc của chủng loại đặt khác."); return; }
            var g = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
            for (var i = 0; i < used.Count + 2; i++) g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            void Put(Control c, int r, int col)
            {
                c.Margin = new Thickness(0, 2, 8, 2);
                while (g.RowDefinitions.Count <= r) g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                Grid.SetRow(c, r); Grid.SetColumn(c, col); g.Children.Add(c);
            }
            TextBlock Head(string t) => new() { Text = t, Foreground = Ui.Muted, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            Put(Head("Chủng loại (SL/bộ)"), 0, 0);
            for (var j = 0; j < used.Count; j++) Put(Head(used[j]), 0, j + 1);
            Put(Head("Tổng chiếc"), 0, used.Count + 1);
            // dòng tổng sản phẩm theo size (cộng mọi chủng loại) + tổng cả đơn – cập nhật khi gõ
            var colTot = used.ToDictionary(s => s, _ => new TextBlock { FontWeight = FontWeight.Bold, Foreground = Ui.Navy, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center });
            var grandTot = new TextBlock { FontWeight = FontWeight.Bold, Foreground = Ui.Navy, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            grandTot.Classes.Add("vq-grand");
            decimal EffOf(VariantRow v, string s) => pieces.TryGetValue((v.Code, s), out var t) && !string.IsNullOrWhiteSpace(t) ? Safe(t) : Safe(sets.GetValueOrDefault(s)) * v.QtyPerSet;
            void ColSums() { foreach (var s in used) colTot[s].Text = Ui.N(vars.Sum(v => EffOf(v, s))); grandTot.Text = Ui.N(used.Sum(s => vars.Sum(v => EffOf(v, s)))); }
            for (var i = 0; i < vars.Count; i++)
            {
                var v = vars[i];
                Put(new TextBlock { Text = $"{v.Code} – {v.Name} ({Ui.N(v.QtyPerSet)})", Foreground = Ui.Ink, VerticalAlignment = VerticalAlignment.Center }, i + 1, 0);
                var total = new TextBlock { FontWeight = FontWeight.Bold, Foreground = Ui.Ink, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
                decimal Eff(string s) => pieces.TryGetValue((v.Code, s), out var t) && !string.IsNullOrWhiteSpace(t) ? Safe(t) : Safe(sets.GetValueOrDefault(s)) * v.QtyPerSet;
                void Sum() => total.Text = Ui.N(used.Sum(Eff));
                for (var j = 0; j < used.Count; j++)
                {
                    var s = used[j];
                    var tb = Ui.Input(80, Ui.N(Safe(sets.GetValueOrDefault(s)) * v.QtyPerSet), pieces.GetValueOrDefault((v.Code, s), ""));
                    tb.HorizontalContentAlignment = HorizontalAlignment.Right;
                    tb.Classes.Add("vq-" + v.Code);
                    tb.Tag = s;
                    ToolTip.SetTip(tb, $"{v.Code} size {s}: để trống = {Ui.N(Safe(sets.GetValueOrDefault(s)) * v.QtyPerSet)} (số bộ × {Ui.N(v.QtyPerSet)})");
                    tb.TextChanged += (_, _) => { pieces[(v.Code, s)] = tb.Text ?? ""; Sum(); ColSums(); };
                    Put(tb, i + 1, j + 1);
                }
                Sum();
                Put(total, i + 1, used.Count + 1);
            }
            Put(new TextBlock { Text = "Tổng sản phẩm", Foreground = Ui.Navy, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center }, vars.Count + 1, 0);
            for (var j = 0; j < used.Count; j++) Put(colTot[used[j]], vars.Count + 1, j + 1);
            Put(grandTot, vars.Count + 1, used.Count + 1);
            ColSums();
            host.Child = new StackPanel { Spacing = 4, Children = { Ui.Hint(Edition.IsLite ? "Số chiếc từng chủng loại. Ô trống = số bộ × SL/bộ. Số bộ vẫn dùng cho đóng thùng / kiện."
                : "Số chiếc từng chủng loại. Ô trống = số bộ × SL/bộ. Số bộ vẫn dùng cho NPL theo bộ (túi, thẻ bài bộ…) và đóng thùng / kiện."), g } };
        }
        cb.IsCheckedChanged += (_, _) => { setOn(cb.IsChecked == true); Render(); };
        Render();
        return (new StackPanel { Spacing = 6, Children = { cb, host } }, Render);
    }
}
