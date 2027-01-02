using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Microsoft.Data.Sqlite;
using QuanLyNPL.Data;

namespace QuanLyNPL.App;

/// <summary>Hộp thoại xác nhận / thông báo (modal).</summary>
public static class Dialog
{
    /// <summary>
    /// Chỉ dùng cho kiểm thử tự động: trả lời sẵn thay vì hiện hộp thoại (bỏ qua cả PIN quản lý).
    /// Chỉ có hiệu lực khi công cụ kiểm thử đặt biến môi trường QLNPL_UITEST=1; bản chạy thật không có biến này nên không bật được.
    /// </summary>
    public static bool? AutoAnswer
    {
        get => _auto;
        set => _auto = Environment.GetEnvironmentVariable("QLNPL_UITEST") == "1" ? value : null;
    }
    static bool? _auto;
    public static string? LastMessage { get; internal set; }

    /// <summary>Nút xóa: hỏi xác nhận (nút đỏ), xóa, báo kết quả; lỗi (đang được dùng) hiện rõ lý do.</summary>
    public static Button DeleteBtn(string text, Func<string?> what, Action delete, Action after) =>
        Ui.BtnAsync(text, async () =>
        {
            var w = what() ?? throw new BusinessException("Chọn một dòng trong danh sách trước.");
            if (!await Dialog.Confirm("Xóa", $"Xóa hẳn {w}?\nChỉ xóa được khi chưa phát sinh dữ liệu (phiếu, đơn hàng, BOM…). Không hoàn tác được (có sao lưu tự động hằng ngày).", "Xóa", danger: true)) return;
            delete(); after();
            App.Main.Status($"Đã xóa {w}.", "ok");
        }, danger: true);

    /// <summary>Xóa dữ liệu đã phát sinh: hỏi lý do + PIN quản lý, tự sao lưu trước rồi mới xóa. Trả về false nếu người dùng bỏ.</summary>
    public static async Task<bool> GuardedDelete(string title, string message, Action<string> delete)
    {
        var reason = await ReasonAndPin(title, message + "\n\nPhần mềm sẽ tự sao lưu dữ liệu trước khi xóa (thư mục backups).");
        if (reason is null) return false;
        Directory.CreateDirectory(App.X.BackupDir);
        App.X.Backup.Backup(Path.Combine(App.X.BackupDir, $"TruocXoa_{DateTime.Now:yyyy-MM-dd_HHmmss}.db"));
        delete(reason);
        return true;
    }

    public static async Task<bool> Confirm(string title, string message, string ok = "Đồng ý", bool danger = false)
    {
        LastMessage = message;
        if (AutoAnswer is bool auto) return auto;
        var result = false;
        var w = Make(title, message);
        var okBtn = Ui.Btn(ok, () => { result = true; w.Close(); }, primary: !danger, danger: danger);
        var cancel = Ui.Btn("Hủy", () => w.Close());
        ((StackPanel)w.Content!).Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { cancel, okBtn } });
        await w.ShowDialog(App.Main);
        return result;
    }

    public static async Task Info(string title, string message)
    {
        LastMessage = message;
        if (AutoAnswer is not null) return;
        var w = Make(title, message);
        ((StackPanel)w.Content!).Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { Ui.Btn("Đóng", () => w.Close(), primary: true) } });
        await w.ShowDialog(App.Main);
    }

    /// <summary>Duyệt ngoại lệ: nhập lý do + PIN quản lý. Trả lý do nếu PIN đúng, null nếu hủy.</summary>
    public static async Task<string?> ReasonAndPin(string title, string message)
    {
        LastMessage = message;
        if (AutoAnswer is not null) return AutoAnswer == true ? "Kiểm thử tự động" : null;
        string? result = null;
        var w = Make(title, message);
        var reason = new TextBox { Watermark = "Lý do (bắt buộc)", AcceptsReturn = false };
        var pin = new TextBox { Watermark = "PIN quản lý", PasswordChar = '•', Width = 160, HorizontalAlignment = HorizontalAlignment.Left };
        var err = new TextBlock { Foreground = Ui.Bad };
        var ok = Ui.Btn("Đồng ý", () =>
        {
            if (string.IsNullOrWhiteSpace(reason.Text)) { err.Text = "Chưa nhập lý do."; return; }
            try { if (!App.X.Pin.VerifyManager(pin.Text ?? "")) { err.Text = App.X.Pin.BlockedSeconds > 0 ? $"Nhập sai nhiều lần. Tạm khóa {App.X.Pin.BlockedSeconds} giây." : "PIN quản lý không đúng."; pin.Text = ""; return; } }
            catch (BusinessException ex) { err.Text = ex.Message; pin.Text = ""; return; }
            result = reason.Text!.Trim(); w.Close();
        }, primary: true);
        var panel = (StackPanel)w.Content!;
        panel.Children.Add(reason); panel.Children.Add(pin); panel.Children.Add(err);
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { Ui.Btn("Hủy", () => w.Close()), ok } });
        await w.ShowDialog(App.Main);
        return result;
    }

    /// <summary>Cấp thêm ngoài định mức: chọn nhóm lý do (hỏng hóc, mất mát, lỗi NPL, khác – ghi rõ) + PIN quản lý. Trả lý do đã ghép, null nếu hủy.</summary>
    public static async Task<string?> ExtraIssueReason(string message)
    {
        LastMessage = message;
        if (AutoAnswer is not null) return AutoAnswer == true ? "Hỏng hóc: Kiểm thử tự động" : null;
        string? result = null;
        var w = Make(ExtraIssue.Label, message);
        var group = new ComboBox { ItemsSource = ExtraIssue.Reasons, SelectedIndex = 0, Width = 200, HorizontalAlignment = HorizontalAlignment.Left };
        var detail = new TextBox { Watermark = "Chi tiết (bắt buộc khi chọn \"Khác\")", AcceptsReturn = false };
        var pin = new TextBox { Watermark = "PIN quản lý", PasswordChar = '•', Width = 160, HorizontalAlignment = HorizontalAlignment.Left };
        var err = new TextBlock { Foreground = Ui.Bad };
        var ok = Ui.Btn("Đồng ý", () =>
        {
            string why;
            try { why = ExtraIssue.Reason(group.SelectedItem as string, detail.Text); } catch (BusinessException ex) { err.Text = ex.Message; return; }
            try { if (!App.X.Pin.VerifyManager(pin.Text ?? "")) { err.Text = App.X.Pin.BlockedSeconds > 0 ? $"Nhập sai nhiều lần. Tạm khóa {App.X.Pin.BlockedSeconds} giây." : "PIN quản lý không đúng."; pin.Text = ""; return; } }
            catch (BusinessException ex) { err.Text = ex.Message; pin.Text = ""; return; }
            result = why; w.Close();
        }, primary: true);
        var panel = (StackPanel)w.Content!;
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { new TextBlock { Text = "Lý do", VerticalAlignment = VerticalAlignment.Center, Foreground = Ui.Ink }, group } });
        panel.Children.Add(detail); panel.Children.Add(pin); panel.Children.Add(err);
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { Ui.Btn("Hủy", () => w.Close()), ok } });
        await w.ShowDialog(App.Main);
        return result;
    }

    static Window Make(string title, string message) { var w = MakeWindow(title, message); MainWindow.TrackIdle(w); Keys(w); return w; }

    /// <summary>
    /// Hộp thoại dùng bằng phím: Enter = ô kế tiếp còn trống rồi nút chính; Esc = bỏ. Nút nguy hiểm (xóa, hủy) không nhận Enter.
    /// Enter còn giữ từ lần bấm trước (Ctrl+Enter, hoặc trong 0,4 giây đầu) không được tính là đồng ý.
    /// </summary>
    public static void Keys(Window w)
    {
        var opened = DateTime.MaxValue;
        IEnumerable<T> All<T>() => Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(w).OfType<T>();
        w.Opened += (_, _) => { opened = DateTime.Now; if (All<TextBox>().FirstOrDefault(t => t.IsEffectivelyVisible) is { } t) t.Focus(); };
        w.AddHandler(Avalonia.Input.InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Escape) { if (w.FocusManager?.GetFocusedElement() is ComboBoxItem) return; e.Handled = true; w.Close(); return; }
            if (e.Key != Avalonia.Input.Key.Enter) return;
            var f = w.FocusManager?.GetFocusedElement();
            if (e.KeyModifiers != Avalonia.Input.KeyModifiers.None || DateTime.Now - opened < TimeSpan.FromMilliseconds(400)) { e.Handled = true; return; }
            if (f is Button or ComboBox or ComboBoxItem) return;
            e.Handled = true;
            if (f is TextBox cur && All<TextBox>().SkipWhile(t => t != cur).Skip(1).FirstOrDefault(t => t.IsEffectivelyVisible && string.IsNullOrEmpty(t.Text)) is { } next) { next.Focus(); return; }
            All<Button>().LastOrDefault(b => b.Classes.Contains("primary") && b.IsEffectivelyEnabled)?.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    static Window MakeWindow(string title, string message) => new()
    {
        Title = title, Width = 520, SizeToContent = SizeToContent.Height, MaxHeight = 640, CanResize = false,
        WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Ui.Surface, FontFamily = Ui.AppFont, FontSize = 13.5,
        Content = new StackPanel
        {
            Margin = new Thickness(24, 20, 24, 18), Spacing = 14,
            Children =
            {
                new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeight.Bold, Foreground = Ui.Navy },
                new ScrollViewer { MaxHeight = 440, Content = new SelectableTextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Foreground = Ui.Ink, LineHeight = 20 } }
            }
        }
    };
}
