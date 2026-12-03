using Avalonia.Controls;
using Avalonia.Interactivity;

namespace QuanLyNPL.App;

/// <summary>
/// Dán từ Excel: Excel chép vùng ô thành chữ, cột cách nhau bằng Tab, dòng cách nhau bằng xuống dòng.
/// Ô nhập được "móc" để khi dán nhiều ô thì phân bổ vào lưới / bảng, dán một giá trị thì như bình thường.
/// </summary>
public static class Paste
{
    public static List<string[]> Parse(string? text)
    {
        if (string.IsNullOrEmpty(text)) return new();
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').ToList();
        while (lines.Count > 0 && lines[^1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
        return lines.Select(l => l.Split('\t').Select(c => c.Trim()).ToArray()).ToList();
    }

    public static bool IsMulti(string? text)
    {
        var t = (text ?? "").TrimEnd('\r', '\n');
        return t.Contains('\t') || t.Contains('\n') || t.Contains('\r');
    }

    /// <summary>Gắn xử lý dán cho ô nhập: dán nhiều ô → handler(text) (trả về true nếu đã xử lý); một giá trị → dán bình thường.</summary>
    public static void Hook(TextBox tb, Func<string, bool> handler)
    {
        tb.AddHandler(TextBox.PastingFromClipboardEvent, async (object? _, RoutedEventArgs e) =>
        {
            var cb = TopLevel.GetTopLevel(tb)?.Clipboard;
            if (cb is null) return;
            e.Handled = true;
            var text = await cb.GetTextAsync();
            if (text is null) return;
            try { if (IsMulti(text) && handler(text)) return; }
            catch (Exception ex) { Ui.ShowError(ex); return; }
            tb.SelectedText = text.TrimEnd('\r', '\n');
        }, RoutingStrategies.Bubble);
    }
}
