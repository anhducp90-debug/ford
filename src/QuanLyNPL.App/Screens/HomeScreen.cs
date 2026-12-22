using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

/// <summary>Trang chủ: các bước thiết lập (khi mới dùng) và việc cần làm hằng ngày; bấm vào việc để mở đúng phiếu / màn hình với dữ liệu điền sẵn.</summary>
public sealed class HomeScreen : Screen
{
    public override string Title => "Việc cần làm";
    public override string Subtitle => "Mở máy là biết việc cần làm ngay, việc đang dở dang và việc cần lưu ý – cả kho NPL và kho thành phẩm. Bấm nút bên phải mỗi việc để mở đúng phiếu / màn hình, dữ liệu điền sẵn.";

    public const string Urgent = "Cần làm ngay", Pending = "Đang dở dang", Notice = "Cần lưu ý";
    /// <summary>Mỗi nhóm hiện trước bấy nhiêu việc (quan trọng nhất); bấm "Xem tất cả" để hiện hết – xưởng nhiều đơn không bị ngợp, màn mở nhanh.</summary>
    public const int Top = 8;
    readonly HashSet<string> _all = new();

    /// <summary>
    /// Việc khi mở máy, chia 3 nhóm: Cần làm ngay (lỗi / thiếu / quá hạn / sắp đến hạn giao ≤ 3 ngày), Đang dở dang (phiếu nháp, thùng khai báo chưa đóng,
    /// hàng đã đóng chờ xuất), Cần lưu ý (còn lại). Dùng cả cho kiểm thử.
    /// </summary>
    public static List<(string Bucket, TodoItem Item)> Items()
    {
        var list = new List<(string, TodoItem)>();
        foreach (var t in X.Flow.Safety()) list.Add((t.Severity == "bad" ? Urgent : Notice, t));
        if (!Edition.IsLite && Features.Has(Features.Npl))
            foreach (var t in X.Flow.Todos().Where(t => t.Group is not ("An toàn dữ liệu" or "Gói tính năng")))   // việc an toàn dữ liệu đã lấy ở trên
                list.Add((t.Group == "Phiếu nháp chờ xác nhận" ? Pending : t.Severity == "bad" ? Urgent : Notice, t));
        if (Features.Has(Features.Tp))
        {
            var today = DateTime.Today;
            foreach (var p in X.Fg.Progress())
            {
                var label = $"{p.OrderNo} – {p.Product} ({p.Customer})";
                if (p.Severity == "bad")
                    list.Add((Urgent, new TodoItem("Kho thành phẩm", "bad", label + ": " + p.Problems.First(), string.Join("; ", p.Problems.Skip(1).Take(3)), "Xuất thành phẩm", p.OrderId, Target: "fgship")));
                else if (p.Due is DateTime due && due.Date >= today && (due.Date - today).TotalDays <= 3 && p.Shipped < p.Ordered)
                    list.Add((Urgent, new TodoItem("Kho thành phẩm", "warn", $"{label}: hạn giao {due:dd/MM} – còn {AuditLog.N(p.Ordered - p.Shipped)} bộ chưa xuất",
                        $"Đã đóng {AuditLog.N(p.Packed)} / đã xuất {AuditLog.N(p.Shipped)} / đơn {AuditLog.N(p.Ordered)} bộ", "Xuất thành phẩm", p.OrderId, Target: "fgship")));
                else if (p.Severity == "warn")
                    list.Add((Notice, new TodoItem("Kho thành phẩm", "warn", label + ": " + p.Problems.First(), string.Join("; ", p.Problems.Skip(1).Take(3)), "Mở", p.OrderId, Target: "fgdash")));
                if (p.PacksDeclared > p.PacksPacked)
                    list.Add((Pending, new TodoItem("Kho thành phẩm", "info", $"{label}: {AuditLog.N(p.PacksDeclared - p.PacksPacked)} thùng / kiện đã khai báo chưa đóng",
                        "Xác nhận đã đóng khi tổ đóng gói làm xong (checklist đóng gói ở màn Đóng thùng / kiện).", "Đóng thùng", p.OrderId, Target: "fgpack")));
                if (p.Packed > p.Shipped && p.PacksPacked > p.PacksShipped)
                    list.Add((Pending, new TodoItem("Kho thành phẩm", "info", $"{label}: {AuditLog.N(p.PacksPacked - p.PacksShipped)} thùng / kiện đã đóng, chờ xuất",
                        p.Due is DateTime d2 ? $"Hạn giao {d2:dd/MM/yyyy}" : "Chưa có hạn giao", "Xuất thành phẩm", p.OrderId, Target: "fgship")));
            }
        }
        return list;
    }

    protected override Control Build()
    {
        var setup = Edition.IsLite ? new List<SetupStep>() : X.Flow.Setup();
        var items = Items();
        var last = X.LastBackup;
        var parts = new List<Control?>();
        var summary = new WrapPanel();
        void Tile(string n, string label, string kind) => summary.Children.Add(new Border
        {
            Background = Ui.Surface, BorderBrush = Ui.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 10), Margin = new Thickness(0, 0, 10, 10), MinWidth = 170,
            Child = new StackPanel { Children = { new TextBlock { Text = n, FontSize = 22, FontWeight = Avalonia.Media.FontWeight.Bold, Foreground = kind switch { "bad" => Ui.Bad, "warn" => Ui.Warn, "ok" => Ui.Ok, _ => Ui.Ink } },
                new TextBlock { Text = label, Foreground = Ui.Muted, FontSize = 12.5 } } }
        });
        int C(string b) => items.Count(x => x.Bucket == b);
        Tile(C(Urgent).ToString(), "việc cần làm ngay", C(Urgent) > 0 ? "bad" : "ok");
        Tile(C(Pending).ToString(), "việc đang dở dang", C(Pending) > 0 ? "warn" : "ok");
        Tile(C(Notice).ToString(), "việc cần lưu ý", C(Notice) > 0 ? "warn" : "ok");
        Tile(last is DateTime b ? Ui.DT(b) : "chưa có", "sao lưu gần nhất", last is DateTime b2 && (DateTime.Now - b2).TotalDays < 2 ? "ok" : "warn");
        parts.Add(summary);

        if (setup.Any(s => !s.Done))
        {
            var card = Ui.Card("Thiết lập ban đầu – làm lần lượt từ trên xuống");
            var col = (StackPanel)card.Child!;
            foreach (var s in setup)
                col.Children.Add(Ui.Row(Ui.Chip(s.Done ? "Xong" : "Chưa", s.Done ? "ok" : "warn"), Ui.Text(s.Title, s.Done ? Ui.Muted : Ui.Ink, !s.Done),
                    s.Done ? null : Ui.Btn("Mở " + s.Hint, () => App.Main.Go(s.Screen))));
            parts.Add(card);
        }
        if (items.Count == 0 && setup.All(s => s.Done)) parts.Add(Ui.Banner("Không có việc tồn đọng: mọi phiếu đã xác nhận, không có đơn quá hạn hay thiếu hàng.", "ok"));
        foreach (var (bucket, hint) in new[] { (Urgent, "Lỗi số liệu, thiếu hàng, quá hạn giao, sắp đến hạn giao (≤ 3 ngày) – xử lý trước."),
                                                (Pending, "Việc đã bắt đầu nhưng chưa xong: phiếu nháp chưa xác nhận, thùng khai báo chưa đóng, hàng đã đóng chờ xuất."),
                                                (Notice, "Nên xem trong ngày: nơi nhận dư NPL, đơn sẵn sàng đóng, sao lưu, gói tính năng…") })
        {
            var g = items.Where(x => x.Bucket == bucket).Select(x => x.Item)
                .OrderBy(t => t.Severity switch { "bad" => 0, "warn" => 1, "info" => 2, _ => 3 }).ToList();
            if (g.Count == 0) continue;
            var showAll = _all.Contains(bucket) || g.Count <= Top + 2;
            var card = Ui.Card($"{bucket} ({g.Count})");
            card.Classes.Add("home-" + (bucket == Urgent ? "urgent" : bucket == Pending ? "pending" : "notice"));
            var col = (StackPanel)card.Child!;
            col.Children.Add(Ui.Hint(hint));
            foreach (var t in showAll ? g : g.Take(Top))
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 2, 0, 6) };
                var chip = Ui.Chip(t.Group, t.Severity == "info" ? "muted" : t.Severity);
                chip.Margin = new Thickness(0, 2, 10, 0); chip.VerticalAlignment = VerticalAlignment.Top;
                var text = new StackPanel { Children = { Ui.Text(t.Title, null, true), Ui.Hint(t.Detail) } };
                var btn = Ui.Btn(t.Action, () => Open(t), primary: bucket == Urgent);
                btn.VerticalAlignment = VerticalAlignment.Top;
                Grid.SetColumn(text, 1); Grid.SetColumn(btn, 2);
                row.Children.Add(chip); row.Children.Add(text); row.Children.Add(btn);
                col.Children.Add(row);
            }
            if (g.Count > Top + 2)
            {
                var bk = bucket;
                col.Children.Add(Ui.Btn(showAll ? "Thu gọn" : $"Xem tất cả {g.Count} việc (đang hiện {Top} việc quan trọng nhất)", () => { if (!_all.Remove(bk)) _all.Add(bk); Reload(); }));
            }
            parts.Add(card);
        }
        return Ui.Col(parts.ToArray());
    }

    /// <summary>Mở đúng màn hình cho một việc, dữ liệu điền sẵn.</summary>
    public static void Open(TodoItem t)
    {
        switch (t.Target)
        {
            case "receipt": App.Main.Open("Phiếu nhập", new ReceiptScreen(docId: t.DocId)); break;
            case "receipt-short": App.Main.Open("Phiếu nhập", new ReceiptScreen(shortForOrder: t.OrderId)); break;
            case "issue": App.Main.Open("Cấp phát cho tổ", new IssueScreen(t.OrderId, t.DocId)); break;
            case "return" when t.DocId is null: App.Main.Go("Cân đối tổ"); break;
            case "supplement": App.Main.Go("Cân đối tổ"); break;
            case "return": App.Main.Open(ReturnScreen.ScreenTitle, new ReturnScreen(t.OrderId, docId: t.DocId)); break;
            case "count": App.Main.Go("Kiểm kê & điều chỉnh tồn"); break;
            case "backup": App.Main.Go("Sao lưu / Phục hồi"); break;
            case "control": App.Main.Go("Khóa sổ & kiểm tra dữ liệu"); break;
            case "config": App.Main.Go("Gói cấu hình mã hàng"); break;
            case "otherout": App.Main.Open("Xuất khác", new OtherOutScreen(t.DocId)); break;
            case "transfer": App.Main.Go("Chuyển NPL giữa khách hàng"); break;
            case "order": { if (t.OrderId is long tid) OrderScreen.OpenDetail(tid); }; break;
            case "settle": App.Main.Open("Quyết toán & đóng đơn", new SettleScreen(t.OrderId)); break;
            case "fgship": App.Main.Open("Xuất thành phẩm", new FgShipScreen(t.OrderId)); break;
            case "fgpack": App.Main.Open("Đóng thùng / kiện", new FgPackScreen(t.OrderId)); break;
            case "fgdash": App.Main.Go("Tiến độ đóng gói"); break;
        }
    }
}
