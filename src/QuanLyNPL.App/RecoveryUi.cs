using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using QuanLyNPL.Data;

namespace QuanLyNPL.App;

/// <summary>
/// Mã khôi phục dữ liệu (bản Khách hàng / Lite): cửa sổ nhập mã khi dữ liệu không mở được bằng khóa của máy này
/// (chép từ máy khác, cài lại Windows) và hộp hiện mã cho chủ dữ liệu ghi lại.
/// </summary>
public sealed class VaultWindow : Window
{
    readonly TextBox _code = new() { Watermark = "XXXX-XXXX-XXXX-XXXX-XXXX-XXXX", Width = 360, FontSize = 15 };
    readonly TextBlock _err = new() { Foreground = Ui.Bad, TextWrapping = TextWrapping.Wrap };

    public VaultWindow(string dir, string reason, Action<DataVault> ready)
    {
        Title = Edition.Name; Width = 560; SizeToContent = SizeToContent.Height; CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen; Background = Ui.Surface;
        var open = Ui.Btn("Mở dữ liệu", () =>
        {
            try { var v = DataVault.FromCode(dir, MachineIdentity.Current, _code.Text ?? ""); ready(v); Close(); }
            catch (BusinessException ex) { _err.Text = ex.Message; }
        }, primary: true);
        var fresh = Ui.BtnAsync("Bắt đầu với dữ liệu trống…", async () =>
        {
            if (!await Confirm("Bắt đầu với dữ liệu trống",
                "Dữ liệu hiện có (không mở được) được chuyển sang một thư mục khác, KHÔNG bị xóa – có mã khôi phục vẫn mở lại được bằng cách phục hồi. Tiếp tục?")) return;
            DataVault.SetAside(dir);
            ready(DataVault.Prepare(dir, MachineIdentity.Current)); Close();
        });
        var quit = Ui.Btn("Thoát", Close);
        Content = new StackPanel
        {
            Margin = new Thickness(24), Spacing = 12,
            Children =
            {
                new TextBlock { Text = "Dữ liệu đã mã hóa", FontSize = 18, FontWeight = FontWeight.Bold, Foreground = Ui.Navy },
                new TextBlock { Text = reason, TextWrapping = TextWrapping.Wrap, Foreground = Ui.Ink },
                new TextBlock { Text = "Mã khôi phục do phần mềm cấp lần đầu sử dụng (24 ký tự, chủ dữ liệu cất giữ). Không có mã thì không mở được dữ liệu này.", TextWrapping = TextWrapping.Wrap, Foreground = Ui.Muted, FontSize = 12.5 },
                _code, _err,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { open, fresh, quit } }
            }
        };
    }

    async Task<bool> Confirm(string title, string message)
    {
        var ok = false;
        var w = new Window { Title = title, Width = 460, SizeToContent = SizeToContent.Height, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Ui.Surface };
        w.Content = new StackPanel { Margin = new Thickness(20), Spacing = 14, Children = {
            new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Foreground = Ui.Ink },
            new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8,
                Children = { Ui.Btn("Hủy", () => w.Close()), Ui.Btn("Tiếp tục", () => { ok = true; w.Close(); }, danger: true) } } } };
        if (Dialog.AutoAnswer is bool a) return a;
        await w.ShowDialog(this);
        return ok;
    }
}

public static class Recovery
{
    /// <summary>Hiện mã khôi phục (lần đầu: bắt buộc xác nhận đã ghi lại). Lưu ra tệp văn bản nếu cần.</summary>
    public static async Task ShowCode(bool firstTime)
    {
        var v = App.X.Vault;
        if (v is null) return;
        var msg = (firstTime ? "Dữ liệu của phần mềm được MÃ HÓA theo máy này. Chép thư mục dữ liệu sang máy khác sẽ không đọc được.\n\n" : "") +
                  "Mã khôi phục dùng khi máy hỏng, cài lại Windows hoặc chuyển sang máy mới: phục hồi bản sao lưu rồi nhập mã này. " +
                  "Mất mã khôi phục và máy hỏng = mất dữ liệu.\n\nChủ doanh nghiệp ghi lại / in ra và cất giữ riêng, KHÔNG để cùng máy.";
        Dialog.LastMessage = msg + "\n" + v.RecoveryCode;
        if (Dialog.AutoAnswer is not null) { if (firstTime) v.ConfirmCode(MachineIdentity.Current); return; }
        await CodeWindow(v, firstTime, msg).ShowDialog(App.Main);
    }

    /// <summary>Cửa sổ hiện mã khôi phục (tách riêng để kiểm thử chụp ảnh).</summary>
    public static Window CodeWindow(DataVault v, bool firstTime, string? msg = null)
    {
        msg ??= "Mã khôi phục dùng khi máy hỏng, cài lại Windows hoặc chuyển sang máy mới.";
        var w = new Window { Title = "Mã khôi phục dữ liệu", Width = 560, SizeToContent = SizeToContent.Height, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Ui.Surface };
        var code = new SelectableTextBlock { Text = v.RecoveryCode, FontSize = 22, FontWeight = FontWeight.Bold, Foreground = Ui.Navy, FontFamily = new FontFamily("Consolas, Menlo, monospace"), HorizontalAlignment = HorizontalAlignment.Center };
        var agree = new CheckBox { Content = "Tôi đã ghi lại mã khôi phục và cất giữ riêng", IsVisible = firstTime };
        var done = Ui.Btn(firstTime ? "Đã ghi lại" : "Đóng", () => { if (firstTime) v.ConfirmCode(MachineIdentity.Current); w.Close(); }, primary: true);
        done.IsEnabled = !firstTime;
        agree.IsCheckedChanged += (_, _) => done.IsEnabled = agree.IsChecked == true;
        var save = Ui.BtnAsync("Lưu ra tệp…", async () =>
        {
            var p = await Ui.SavePath("Lưu mã khôi phục", "Ma khoi phuc GarmentStock", "txt", "Tệp văn bản");
            if (p is null) return;
            await File.WriteAllTextAsync(p, $"{Edition.Name}\r\nMã khôi phục dữ liệu: {v.RecoveryCode}\r\nNgày: {DateTime.Now:dd/MM/yyyy}\r\n\r\nCất giữ riêng, không để cùng máy.\r\n");
            App.Main.Status("Đã lưu mã khôi phục ra tệp – chép sang nơi an toàn rồi xóa khỏi máy.", "ok");
        });
        w.Content = new StackPanel { Margin = new Thickness(22), Spacing = 14, Children = {
            new TextBlock { Text = "Mã khôi phục dữ liệu", FontSize = 17, FontWeight = FontWeight.Bold, Foreground = Ui.Navy },
            new TextBlock { Text = msg, TextWrapping = TextWrapping.Wrap, Foreground = Ui.Ink },
            new Border { Background = Ui.Surface2, CornerRadius = new CornerRadius(10), Padding = new Thickness(12), Child = code },
            agree,
            new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { save, done } } } };
        // lần đầu: phải xác nhận đã ghi lại – trừ khi phần mềm tự khóa (không để mã khôi phục hiện trên màn khóa; mở khóa sẽ hiện lại)
        if (firstTime) w.Closing += (_, e) => { if (!v.CodeConfirmed && Dialog.AutoAnswer is null && App.Main?.IsLocked != true) e.Cancel = true; };
        MainWindow.TrackIdle(w);
        return w;
    }

    /// <summary>Hỏi mã khôi phục của bản sao lưu (mã hóa bằng dữ liệu khác). Null = hủy.</summary>
    public static async Task<string?> AskCode(string message)
    {
        Dialog.LastMessage = message;
        if (Dialog.AutoAnswer is not null) return Dialog.AutoAnswer == true ? AutoCode : null;
        string? result = null;
        var w = new Window { Title = "Mã khôi phục", Width = 520, SizeToContent = SizeToContent.Height, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Ui.Surface };
        var box = new TextBox { Watermark = "XXXX-XXXX-XXXX-XXXX-XXXX-XXXX", FontSize = 15 };
        var err = new TextBlock { Foreground = Ui.Bad, TextWrapping = TextWrapping.Wrap };
        w.Content = new StackPanel { Margin = new Thickness(20), Spacing = 12, Children = {
            new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Foreground = Ui.Ink }, box, err,
            new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = {
                Ui.Btn("Hủy", () => w.Close()),
                Ui.Btn("Dùng mã này", () => { if (DataVault.Normalize(box.Text) is null) { err.Text = "Mã không đúng định dạng (24 ký tự)."; return; } result = box.Text; w.Close(); }, primary: true) } } } };
        MainWindow.TrackIdle(w);
        await w.ShowDialog(App.Main);
        return result;
    }

    /// <summary>Kiểm thử tự động: mã trả về khi AutoAnswer = true.</summary>
    public static string? AutoCode { get; set; }
}
