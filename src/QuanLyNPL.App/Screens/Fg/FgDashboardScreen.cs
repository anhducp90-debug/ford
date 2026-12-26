using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

/// <summary>Tiến độ đóng gói: mỗi đơn một khung – đã cấp NPL, đã nhập (đồng bộ), đã đóng thùng, đã xuất so với số bộ đơn; vấn đề cần xử lý.</summary>
public sealed class FgDashboardScreen : Screen
{
    public override string Title => "Tiến độ đóng gói";
    public override string Subtitle => Edition.IsLite ? "Mỗi đơn đang mở: số bộ đã nhập thành phẩm (đồng bộ), đã đóng thùng / kiện, đã xuất so với số bộ đơn. Đơn có vấn đề hiện trước."
        : "Mỗi đơn: số bộ đã cấp NPL, đã nhập thành phẩm (đồng bộ), đã đóng thùng / kiện, đã xuất so với số bộ đơn. Đơn có vấn đề hiện trước.";
    long? _cust;

    protected override Control Build()
    {
        var rows = Fg.S.Progress(_cust);
        var filters = Ui.Row(Ui.Label("Khách hàng"), Ui.Combo(Opts.Customers(false, "Tất cả"), _cust, 220, v => { _cust = v; Reload(); }));
        if (rows.Count == 0)
            return Edition.IsLite
                ? Ui.Col(filters, Ui.Empty("Chưa có đơn đang mở. Bắt đầu: Thiết lập › Khách hàng, Lưới size, Mã hàng, Chủng loại, Nơi xuất / Nơi nhận → Đơn hàng → Nhập thành phẩm.", "box",
                    Ui.Btn("Khai báo mã hàng", () => App.Main.Go("Mã hàng")), Ui.Btn("Lập đơn hàng", () => App.Main.Go("Đơn hàng"), primary: true)))
                : Ui.Col(filters, Ui.Empty("Chưa có đơn đang mở nào nhập thành phẩm. Khi kho NPL cấp NPL khâu Sản xuất (hoặc Cắt) cho nơi nhận, đơn sẽ hiện ở đây.", "box",
                Ui.Btn("Nhập thành phẩm", () => App.Main.Open("Nhập thành phẩm", new FgReceiptScreen()), primary: true)));
        var total = rows.Sum(r => r.Ordered);
        var summary = Fg.Stats(
            Fg.Stat("Đơn đang đóng gói", Ui.N(rows.Count)),
            Fg.Stat("Đơn cần xử lý", Ui.N(rows.Count(r => r.Severity == "bad")), rows.Any(r => r.Severity == "bad") ? Ui.Bad : null),
            Fg.Stat("Đã nhập (đồng bộ)", $"{Ui.N(rows.Sum(r => r.Received))} / {Ui.N(total)} bộ"),
            Fg.Stat("Đã đóng", $"{Ui.N(rows.Sum(r => r.Packed))} bộ · {Ui.N(rows.Sum(r => r.PacksPacked))} thùng/kiện"),
            Fg.Stat("Đã xuất", $"{Ui.N(rows.Sum(r => r.Shipped))} bộ"));
        return Ui.Col(filters, summary, Ui.Col(rows.Select(Card).ToArray()));
    }

    Control Card(FgProgress r)
    {
        var chip = r.Severity switch { "bad" => Ui.Chip("Cần xử lý", "bad"), "warn" => Ui.Chip("Lưu ý", "warn"), _ => Ui.Chip(r.Shipped >= r.Ordered ? "Đã xuất đủ" : "Đúng tiến độ", "ok") };
        var head = Ui.Row(Ui.Text($"{r.OrderNo} · {r.Product} · {r.Customer}", Ui.Navy, true), Ui.Text($"{Ui.N(r.Ordered)} bộ" + (r.Due is DateTime d ? $" · giao {Ui.D(d)}" : ""), Ui.Muted), chip);
        var bars = Ui.Col(
            Edition.IsLite ? null : Fg.Bar("Đã cấp NPL", r.Issued, r.Ordered, Brush.Parse("#8AA4C8")),
            Fg.Bar("Đã nhập (đồng bộ)", r.Received, r.Ordered, Ui.Accent),
            Fg.Bar("Đã đóng thùng", r.Packed, r.Ordered, Ui.TealDark, $"{Ui.N(r.PacksPacked)}/{Ui.N(r.PacksDeclared)} thùng đã đóng"),
            Fg.Bar("Đã xuất", r.Shipped, r.Ordered, Ui.Ok, r.PacksShipped > 0 ? $"{Ui.N(r.PacksShipped)} thùng/kiện" : null));
        var problems = r.Problems.Count == 0 ? null : Ui.Col(r.Problems.Select(p => (Control)new TextBlock
        {
            Text = "• " + p, TextWrapping = TextWrapping.Wrap, FontSize = 12.5,
            Foreground = p.StartsWith("Quá hạn") || (p.StartsWith("Sắp đến hạn") && r.Severity == "bad") ? Ui.Bad : Ui.Warn
        }).ToArray());
        var id = r.OrderId;
        var actions = Ui.Row(
            Ui.Btn("Chi tiết theo size", () => Detail(r)),
            Ui.Btn("Nhập thành phẩm", () => App.Main.Open("Nhập thành phẩm", new FgReceiptScreen(id))),
            Ui.Btn("Đóng thùng / kiện", () => App.Main.Open("Đóng thùng / kiện", new FgPackScreen(id))),
            Ui.Btn("Xuất thành phẩm", () => App.Main.Open("Xuất thành phẩm", new FgShipScreen(id))));
        return Ui.Card(null, head, bars, problems, actions);
    }

    static void Detail(FgProgress r)
    {
        var sizes = Fg.S.SizeStock(r.OrderId);
        var t = new ReportTable($"Tiến độ đóng gói {r.OrderNo}", Array.Empty<string>(),
            new[] { "Size", "Số bộ đơn", "Đã nhập (đồng bộ)", "Tồn đồng bộ", "Đã đóng", "Trong thùng / kiện", "Đã xuất", "Còn phải xuất" }.Concat(Edition.IsLite ? Array.Empty<string>() : new[] { "NPL đóng gói đã cấp (bộ)" }).Append("Ghi chú").ToArray(),
            sizes.Select(s => new object?[] { s.Size, s.OrderedSets, s.ReceivedSynced, s.Synced, s.PackedTotal, s.Packed, s.Shipped, Math.Max(0, s.OrderedSets - s.Shipped) }
                .Concat(Edition.IsLite ? Array.Empty<object?>() : new object?[] { s.PackagingSets }).Append(s.Limiting.Length > 0 ? "lệch – chờ " + s.Limiting : "").ToArray()).ToList());
        App.Main.ShowModal($"Đơn {r.OrderNo} · {r.Product}", "Số bộ theo size. Tồn đồng bộ = bộ ghép được từ hàng chưa đóng thùng.", Ui.Table(t));
    }
}
