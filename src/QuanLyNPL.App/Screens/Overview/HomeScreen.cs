using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

/// <summary>Trang chủ: các bước thiết lập (khi mới dùng) và việc cần làm hằng ngày; bấm vào việc để mở đúng phiếu / màn hình với dữ liệu điền sẵn.</summary>
public sealed class HomeScreen : Screen
{
    public override string Title => "Việc cần làm";
    public override string Subtitle => Edition.IsLite ? "Mở máy là biết việc cần làm ngay, việc đang dở dang và việc cần lưu ý của kho thành phẩm. Bấm nút bên phải mỗi việc để mở đúng màn hình, dữ liệu điền sẵn."
        : "Mở máy là biết việc cần làm ngay, việc đang dở dang và việc cần lưu ý – cả kho NPL và kho thành phẩm. Bấm nút bên phải mỗi việc để mở đúng phiếu / màn hình, dữ liệu điền sẵn.";

    protected override bool ShowFlow => false;   // dải quy trình bản lớn nằm trong thân màn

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
        if (!Edition.IsLite && X.Phone.Waiting is > 0 and var pw)
            list.Add((Pending, new TodoItem("Phiếu từ điện thoại", "warn", $"{pw} phiếu nhập trên điện thoại chờ xác nhận", "Chưa tính vào tồn kho. Kiểm tra số rồi bấm Xác nhận.", "Mở", Target: "phone")));
        if (!Edition.IsLite && Features.Has(Features.Npl))
            foreach (var t in X.Flow.Todos().Where(t => t.Group is not ("An toàn dữ liệu" or "Gói tính năng")))   // việc an toàn dữ liệu đã lấy ở trên
                list.Add((t.Group == "Phiếu nháp chờ xác nhận" ? Pending : t.Severity == "bad" || t.Group == WorkflowService.DueGroup ? Urgent : Notice, t));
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
        // Quy trình hôm nay: 5 bước, việc đang chờ ở từng bước – bấm để làm
        var flowHead = Ui.Overline("Quy trình kho hôm nay · " + DateTime.Today.ToString("dddd, dd/MM/yyyy", new System.Globalization.CultureInfo("vi-VN")));
        flowHead.Margin = new Thickness(2, 0, 0, 8);
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        flowHead.VerticalAlignment = VerticalAlignment.Bottom; top.Children.Add(flowHead);
        if (!Edition.IsLite && Features.Has(Features.Npl))
        { var all = Ui.Btn("Xem tổng quan mọi đơn & NPL", () => App.Main.Go("Tổng quan đơn hàng & NPL")); Grid.SetColumn(all, 1); top.Children.Add(all); }
        parts.Add(top);
        parts.Add(Flow.Ribbon(null, large: true));
        var summary = new WrapPanel();
        int C(string b) => items.Count(x => x.Bucket == b);
        summary.Children.Add(Ui.Stat("Cần làm ngay", C(Urgent).ToString(), C(Urgent) > 0 ? "bad" : "ok", C(Urgent) > 0 ? "thiếu hàng, quá hạn, lỗi số liệu" : "không có việc gấp", 210));
        summary.Children.Add(Ui.Stat("Đang dở dang", C(Pending).ToString(), C(Pending) > 0 ? "warn" : "ok", "phiếu nháp, thùng chưa đóng / chờ xuất", 210));
        summary.Children.Add(Ui.Stat("Cần lưu ý", C(Notice).ToString(), C(Notice) > 0 ? "warn" : "ok", "nên xem trong ngày", 210));
        summary.Children.Add(Ui.Stat("Sao lưu gần nhất", last is DateTime b ? b.ToString("dd/MM HH:mm") : "chưa có", last is DateTime b2 && (DateTime.Now - b2).TotalDays < 2 ? "ok" : "warn",
            last is DateTime b3 && (DateTime.Now - b3).TotalDays < 2 ? "dữ liệu an toàn" : "nên sao lưu ra USB / ổ mạng", 210));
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
                                                (Notice, Edition.IsLite ? "Nên xem trong ngày: nhập vượt đơn, đơn sẵn sàng đóng, sao lưu…" : "Nên xem trong ngày: nơi nhận dư NPL, đơn sẵn sàng đóng, sao lưu, gói tính năng…") })
        {
            var g = items.Where(x => x.Bucket == bucket).Select(x => x.Item)
                .OrderBy(t => t.Severity switch { "bad" => 0, "warn" => 1, "info" => 2, _ => 3 }).ToList();
            if (g.Count == 0) continue;
            var showAll = _all.Contains(bucket) || g.Count <= Top + 2;
            var card = Ui.Card($"{bucket} ({g.Count})");
            card.Classes.Add("home-" + (bucket == Urgent ? "urgent" : bucket == Pending ? "pending" : "notice"));
            var col = (StackPanel)card.Child!;
            col.Children.Add(Ui.Hint(hint));
            var first = true;
            foreach (var t in showAll ? g : g.Take(Top))
            {
                // một việc = vạch màu mức độ + nhóm (chữ nhỏ) + việc + chi tiết + nút xử lý; các việc cách nhau bằng đường kẻ mảnh
                if (!first) col.Children.Add(new Border { Height = 1, Background = Ui.Line, Margin = new Thickness(0, 2) });
                first = false;
                var sev = t.Severity switch { "bad" => Ui.Bad, "warn" => Ui.Warn, "ok" => Ui.Ok, _ => Ui.LineStrong };
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 4, 0, 4) };
                var bar = new Border { Width = 3, CornerRadius = new CornerRadius(2), Background = sev, Margin = new Thickness(0, 2, 12, 2) };
                var group = Ui.Overline(t.Group, t.Severity switch { "bad" => Ui.Bad, "warn" => Ui.Warn, _ => Ui.Muted }); group.FontSize = 10.5;
                var text = new StackPanel { Spacing = 1, Children = { group, Ui.Text(t.Title, null, true), Ui.Hint(t.Detail) } };
                var btn = Ui.Btn(t.Action, () => Open(t), primary: bucket == Urgent);
                btn.VerticalAlignment = VerticalAlignment.Center; btn.Margin = new Thickness(12, 0, 0, 0);
                Grid.SetColumn(text, 1); Grid.SetColumn(btn, 2);
                row.Children.Add(bar); row.Children.Add(text); row.Children.Add(btn);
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
            case "return": ReturnScreen.OpenDoc(t.DocId!.Value); break;
            case "count": App.Main.Go("Kiểm kê & điều chỉnh tồn"); break;
            case "stock": App.Main.Go("Tồn hiện tại"); break;
            case "backup": App.Main.Go("Sao lưu / Phục hồi"); break;
            case "control": App.Main.Go("Khóa sổ & kiểm tra dữ liệu"); break;
            case "config": App.Main.Go("Gói cấu hình mã hàng"); break;
            case "otherout": App.Main.Open("Xuất khác", new OtherOutScreen(t.DocId)); break;
            case "transfer": App.Main.Go("Chuyển NPL giữa khách hàng"); break;
            case "order": { if (t.OrderId is long tid) OrderScreen.OpenDetail(tid); }; break;
            case "settle": App.Main.Open("Quyết toán & đóng đơn", new SettleScreen(t.OrderId)); break;
            case "fgship": App.Main.Open("Xuất thành phẩm", new FgShipScreen(t.OrderId)); break;
            case "fgpack": App.Main.Open("Đóng thùng / kiện", new FgPackScreen(t.OrderId)); break;
            case "phone": App.Main.Go(PhoneScreen.ScreenTitle); break;
            case "fgdash": App.Main.Go("Tiến độ đóng gói"); break;
        }
    }
}
