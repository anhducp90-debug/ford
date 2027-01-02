using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace QuanLyNPL.App;

/// <summary>
/// Nhập liệu bằng bàn phím, dùng chung cho mọi màn (mục 85):
/// Enter = sang ô kế tiếp (ô cuối → đứng ở nút chính, KHÔNG tự lưu); Shift+Enter = ô trước; mũi tên = ô bên cạnh trong bảng số;
/// gõ chữ trong ô chọn = tìm; vẽ lại màn thì con trỏ trở về đúng ô đang làm.
/// Ô số nhận biết bằng căn phải – mọi bảng số lượng của phần mềm đều căn phải nên không phải khai báo từng bảng.
/// </summary>
public static class KeyNav
{
    /// <summary>Ô tự xử lý Enter (ô tìm kiếm có nghiệp vụ riêng).</summary>
    public const string OwnEnter = "own-enter";
    /// <summary>Bỏ qua khi Enter sang ô kế tiếp (ô tiện ích, không phải số liệu cần nhập).</summary>
    public const string Skip = "enter-skip";
    /// <summary>Việc riêng khi bấm Enter ở một ô (trả true = đã xử lý), vd. thêm dòng ở dòng cuối.</summary>
    public static readonly AttachedProperty<Func<bool>?> OnEnterProperty = AvaloniaProperty.RegisterAttached<Control, Func<bool>?>("OnEnter", typeof(KeyNav));

    static bool IsCell(Control c) => c is TextBox { HorizontalContentAlignment: HorizontalAlignment.Right };
    static bool Usable(Control c) => c.IsEffectivelyVisible && c.IsEffectivelyEnabled && c.Focusable && c is not TextBox { IsReadOnly: true };
    public static Border? CardOf(Visual v) => v.GetVisualAncestors().OfType<Border>().FirstOrDefault(b => b.Classes.Contains("card"));

    /// <summary>Ô nhập chứa phần tử đang có con trỏ (ô ngày: ô chữ bên trong → cả ô ngày).</summary>
    static Control? InputOf(object? source)
    {
        if (source is not Control c) return null;
        if (c.FindAncestorOfType<CalendarDatePicker>(true) is { } d) return d;
        if (c.FindAncestorOfType<AutoCompleteBox>(true) is { } a) return a;
        return c is TextBox or ComboBox ? c : null;
    }

    static List<Control> Inputs(Visual scope) => scope.GetVisualDescendants().OfType<Control>()
        .Where(c => c is ComboBox or CalendarDatePicker or AutoCompleteBox || c is TextBox && c.TemplatedParent is null)
        .Where(Usable).ToList();

    public static void Focus(Control c)
    {
        if (c is CalendarDatePicker d && d.GetVisualDescendants().OfType<TextBox>().FirstOrDefault() is { } t) c = t;
        c.Focus(NavigationMethod.Tab);   // như bấm Tab: bôi đen số cũ, gõ là thay
        if (c is TextBox tb) tb.SelectAll();
        if (c.Bounds.Height > 0) c.BringIntoView(new Rect(0, -64, c.Bounds.Width, c.Bounds.Height + 84));   // không để ô nằm khuất sau tiêu đề cột dính trên đầu
    }

    /// <summary>Xử lý phím di chuyển; true = đã xử lý.</summary>
    public static bool Handle(KeyEventArgs e)
    {
        if (InputOf(e.Source) is not { } cur) return false;
        if (e.Key == Key.Enter && (e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift)) return Enter(cur, e.KeyModifiers == KeyModifiers.Shift);
        if (e.KeyModifiers != KeyModifiers.None || cur is not TextBox tb || !IsCell(tb)) return false;
        return e.Key switch
        {
            Key.Down => Move(tb, 0, 1), Key.Up => Move(tb, 0, -1),
            Key.Right when AtEdge(tb, true) => Move(tb, 1, 0), Key.Left when AtEdge(tb, false) => Move(tb, -1, 0),
            _ => false
        };
    }

    /// <summary>Mũi tên trái / phải chỉ sang ô khi con trỏ ở mép chữ hoặc cả ô đang bôi đen – vẫn sửa được từng chữ số.</summary>
    static bool AtEdge(TextBox t, bool right)
    {
        var n = t.Text?.Length ?? 0;
        if (n == 0 || Math.Abs(t.SelectionEnd - t.SelectionStart) == n) return true;
        return t.SelectionStart == t.SelectionEnd && t.CaretIndex == (right ? n : 0);
    }

    static bool Enter(Control cur, bool back)
    {
        if (cur.Classes.Contains(OwnEnter) || cur is TextBox { AcceptsReturn: true } || cur is ComboBox { IsDropDownOpen: true } || cur is AutoCompleteBox { IsDropDownOpen: true }) return false;
        if (CardOf(cur) is not { } card) return false;
        if (!back && cur.GetValue(OnEnterProperty)?.Invoke() == true) return true;
        var all = Inputs(card).Where(c => c == cur || CardOf(c) == card).ToList();   // không nhảy vào khung khác lồng bên trong (danh sách phiếu…)
        var at = all.IndexOf(cur);
        bool Take(Control c) => c is not TextBox { IsTabStop: false } && (!c.Classes.Contains(Skip) || cur.Classes.Contains(Skip));
        var rest = (back ? all.Take(Math.Max(0, at)).Reverse() : all.Skip(at + 1)).Where(Take).ToList();
        // đang ở bảng số: đi hết các ô số trước, rồi mới tới ô khác phía sau bảng
        var next = (IsCell(cur) ? rest.FirstOrDefault(IsCell) : null) ?? rest.FirstOrDefault();
        if (next is not null) { Focus(next); return true; }
        if (back) return true;
        if (MainButton(card) is not { } b) return false;
        if (all.Count(c => c is TextBox) == 1 && cur is TextBox && !IsCell(cur)) b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));   // khung chỉ có một ô: Enter là làm luôn
        else b.Focus(NavigationMethod.Tab);   // ô cuối của phiếu: đứng ở nút chính, người dùng bấm Enter lần nữa mới thực hiện
        return true;
    }

    public static bool InActionBar(Button b) => b.GetVisualAncestors().OfType<Border>().Any(x => x.Classes.Contains("action-bar"));

    /// <summary>Nút chính của khung: "Xác nhận…" → nút chính ở thanh thao tác → nút chính khác (trừ Xuất Excel của bảng).</summary>
    public static Button? MainButton(Visual card)
    {
        var bs = card.GetVisualDescendants().OfType<Button>().Where(b => CardOf(b) == card && !b.Classes.Contains("view-toggle") && b.IsEffectivelyEnabled && b.IsEffectivelyVisible).ToList();
        var main = bs.Where(b => b.Classes.Contains("primary") && !((b.Content as string) ?? "").StartsWith("Xuất Excel")).ToList();
        return bs.FirstOrDefault(b => InActionBar(b) && ((b.Content as string) ?? "").StartsWith("Xác nhận")) ?? main.LastOrDefault(InActionBar) ?? main.FirstOrDefault();
    }

    static bool Move(TextBox cur, int dx, int dy)
    {
        if (CardOf(cur) is not { } card || Center(cur, card) is not Point p) return false;
        var best = Inputs(card).Where(c => c != cur && IsCell(c)).Select(c => (c, q: Center(c, card))).Where(x => x.q is not null)
            .Select(x => (x.c, a: (x.q!.Value.X - p.X) * dx + (x.q.Value.Y - p.Y) * dy, off: Math.Abs(dx != 0 ? x.q.Value.Y - p.Y : x.q.Value.X - p.X), tol: dx != 0 ? cur.Bounds.Height / 2 : cur.Bounds.Width / 2))
            .Where(x => x.a > 2 && x.off < x.tol).OrderBy(x => x.a).FirstOrDefault().c;
        if (best is not null) Focus(best);
        return true;   // hết bảng thì đứng yên
    }

    static Point? Center(Control c, Visual card) => c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), card);

    /// <summary>Đứng ở ô nhập số đầu tiên của màn (mở màn bằng phím tắt, vừa lập phiếu nháp…). cls: chỉ tìm ô có lớp này.</summary>
    public static void FocusEntryLater(Visual root, string? cls = null) => Dispatcher.UIThread.Post(() =>
    {
        var all = Inputs(root).Where(c => !c.Classes.Contains(Skip) && c is not TextBox { IsTabStop: false }).ToList();
        if ((cls is null ? all.FirstOrDefault(c => IsCell(c) && CardOf(c) is not null) ?? all.FirstOrDefault(c => CardOf(c) is not null) : all.FirstOrDefault(c => c.Classes.Contains(cls))) is { } c0) Focus(c0);
    }, DispatcherPriority.Background);

    // ---------- Giữ con trỏ khi màn vẽ lại ----------
    public sealed record Mark(Type Type, string Id, int Nth, bool Keyboard);

    static string IdOf(Control c) => string.Join(" ", c.Classes.Where(x => !x.StartsWith(':') && x != "over" && x != "busy")) + "|" + (c.Tag as string) + "|" + (c is Button b ? b.Content as string : "");
    static IEnumerable<Control> Same(Visual root, Type t) => root.GetVisualDescendants().OfType<Control>().Where(c => c.GetType() == t && !(c is TextBox && c.TemplatedParent is not null));

    public static Mark? Remember(Visual root)
    {
        if (TopLevel.GetTopLevel(root)?.FocusManager?.GetFocusedElement() is not Control f) return null;
        // dòng trong danh sách thả xuống → ô chọn; ô chữ trong ô ngày → ô ngày; ô trong bảng → bảng
        var c = (f is ComboBoxItem ? Avalonia.LogicalTree.LogicalExtensions.GetLogicalAncestors(f).OfType<ComboBox>().FirstOrDefault() : null)
                ?? f.FindAncestorOfType<DataGrid>(true) ?? InputOf(f) ?? (f is Button or CheckBox or RadioButton ? f : null);
        if (c is null || !root.IsVisualAncestorOf(c)) return null;
        var id = IdOf(c);
        return new Mark(c.GetType(), id, Same(root, c.GetType()).Where(x => IdOf(x) == id).TakeWhile(x => x != c).Count(), c is TextBox or ComboBox or CalendarDatePicker);
    }

    /// <summary>Trả con trỏ về đúng ô sau khi vẽ lại – trừ khi trong lúc đó con trỏ đã được đặt chỗ khác.</summary>
    public static void RestoreLater(Visual root, Mark? m, Action? before = null)
    {
        if (m is null) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (TopLevel.GetTopLevel(root) is not { } top || top.FocusManager?.GetFocusedElement() is Control now && now is not TopLevel && now.IsEffectivelyVisible && now.IsAttachedToVisualTree()) return;
            var c = Same(root, m.Type).Where(x => IdOf(x) == m.Id).ElementAtOrDefault(m.Nth);
            if (c is null || !c.IsEffectivelyVisible || !c.IsEffectivelyEnabled) return;
            before?.Invoke();
            if (m.Keyboard) Focus(c); else c.Focus();
        }, DispatcherPriority.Loaded);
    }

    // ---------- Gõ để tìm trong ô chọn ----------
    /// <summary>Bỏ dấu, chữ thường: "Đỏ tươi" → "do tuoi" (gõ không dấu vẫn tìm ra).</summary>
    public static string Plain(string s)
    {
        var sb = new StringBuilder();
        foreach (var ch in s.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch is 'đ' or 'Đ' ? 'd' : char.ToLowerInvariant(ch));
        return sb.ToString();
    }

    /// <summary>Dòng khớp nhất với chữ đang gõ: đầu dòng → đầu một từ → ở giữa; -1 nếu không có.</summary>
    public static int Match(IReadOnlyList<string> items, string typed)
    {
        var k = Plain(typed).Trim(); if (k.Length == 0) return -1;
        var ps = items.Select(Plain).ToList();
        var i = ps.FindIndex(p => p.StartsWith(k, StringComparison.Ordinal));
        if (i < 0) i = ps.FindIndex(p => p.Split(' ', '-', '_', '/', '–', '·', '(').Any(w => w.StartsWith(k, StringComparison.Ordinal)));
        return i >= 0 ? i : ps.FindIndex(p => p.Contains(k, StringComparison.Ordinal));
    }

    /// <summary>Gõ chữ khi đứng ở ô chọn: mở danh sách, đứng ở dòng khớp; Enter chọn, Esc bỏ. Chưa bấm Enter thì chưa đổi lựa chọn.</summary>
    public static void TypeToFind(ComboBox cb)
    {
        var typed = ""; var last = DateTime.MinValue;
        void Find()
        {
            if (typed.Length == 0) return;
            var i = Match(cb.Items.Select(x => x?.ToString() ?? "").ToList(), typed);
            App.Main?.Status(i < 0 ? $"Tìm \"{typed}\": không có dòng nào khớp." : $"Tìm \"{typed}\" – Enter để chọn, Esc để bỏ.", i < 0 ? "warn" : "muted");
            if (i < 0) return;
            cb.IsDropDownOpen = true;
            Dispatcher.UIThread.Post(() => { cb.ScrollIntoView(i); cb.UpdateLayout(); cb.ContainerFromIndex(i)?.Focus(NavigationMethod.Directional); }, DispatcherPriority.Loaded);
        }
        cb.DropDownClosed += (_, _) => typed = "";
        cb.AddHandler(InputElement.TextInputEvent, (_, e) =>
        {
            if (string.IsNullOrEmpty(e.Text) || char.IsControl(e.Text[0])) return;
            if (DateTime.Now - last > TimeSpan.FromSeconds(2)) typed = "";   // ngừng gõ 2 giây: tìm từ đầu
            last = DateTime.Now; typed += e.Text; e.Handled = true; Find();
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);   // trước phần tìm có sẵn của ComboBox (phần đó đổi lựa chọn ngay và không hiểu chữ không dấu)
        cb.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Back || typed.Length == 0) return;
            last = DateTime.Now; typed = typed[..^1]; e.Handled = true; Find();
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }
}
