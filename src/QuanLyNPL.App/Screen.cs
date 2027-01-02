using Avalonia;
using Avalonia.Controls;

namespace QuanLyNPL.App;

/// <summary>
/// Màn hình nghiệp vụ: giữ trạng thái trong trường của lớp, Build() vẽ lại toàn bộ từ dữ liệu.
/// Mọi thao tác ghi xong gọi Reload() để thấy dữ liệu mới.
/// </summary>
public abstract class Screen : UserControl
{
    protected static Ctx X => App.X;
    /// <summary>Vùng cuộn của màn (màn thường: cả màn; màn nhập liệu: phần bảng số giữa đầu phiếu và thanh nút).</summary>
    public ScrollViewer? Scroller => Content as ScrollViewer ?? (Content as WorkPage)?.Scroll;
    /// <summary>Màn nhập liệu cần bề rộng: menu trái tự thu gọn khi cửa sổ hẹp (mục 86).</summary>
    public virtual bool Wider => false;
    public abstract string Title { get; }
    public virtual string Subtitle => "";
    protected abstract Control Build();
    /// <summary>Thẻ con vừa được chọn lại trong màn gom: đồng bộ đơn đang làm giữa các thẻ.</summary>
    public virtual void OnTabShown() { }
    /// <summary>Tính năng của mục menu đang mở (gói tính năng). Chưa cấp phép / hết hạn → màn hình chỉ xem.</summary>
    public string? Feature { get; set; }
    /// <summary>Mục menu đã mở màn này (đặt khi điều hướng) – để dải quy trình biết bước đang đứng.</summary>
    public string? NavTitle { get; set; }
    /// <summary>Nhúng trong màn có thẻ con (TabsScreen): không tiêu đề, không thanh cuộn riêng.</summary>
    public bool Embedded { get; set; }
    public bool FeatureLocked => !QuanLyNPL.Data.Features.Has(Feature);

    /// <summary>Chỉ hiện ở bản Quản trị (khai báo / sửa dữ liệu khai báo).</summary>
    protected static Control? AdminOnly(Control? c) => Edition.CanDeclare ? c : null;
    /// <summary>Khai báo NPL / BOM: bản Quản trị hoặc bản Khách hàng có gói Kho NPL.</summary>
    protected static Control? NplOnly(Control? c) => Edition.CanDeclareNpl ? c : null;
    /// <summary>Bản Khách hàng chưa có gói tính năng: dữ liệu khai báo nhận từ gói cấu hình – chỉ xem.</summary>
    protected static Control? ReadOnlyNote(string what, bool npl = false) => (npl ? Edition.CanDeclareNpl : Edition.CanDeclare) ? null :
        Ui.Banner($"{what}: nhận từ gói cấu hình của nhà cung cấp – bản Khách hàng chỉ xem, không thêm / sửa / xóa. Mua gói tính năng {(npl ? "Kho NPL" : "Core")} để tự khai báo (Thiết lập › Gói cấu hình mã hàng).", "info");

    /// <summary>Vùng làm việc giãn theo bề rộng cửa sổ (mọi khung cùng bề rộng), tối đa 1500, căn trái.</summary>
    static Grid Wide(Control c)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star) { MaxWidth = 1500 });
        g.ColumnDefinitions.Add(new ColumnDefinition(0, GridUnitType.Auto));
        g.Children.Add(c);
        return g;
    }

    /// <summary>Nút được dùng khi khóa tính năng: chỉ xem / xuất / in / lọc.</summary>
    static bool ViewOnlyButton(string? t) => t is not null && (t.StartsWith("Xuất Excel") || t.StartsWith("Xuất PDF") || t.StartsWith("In PDF") || t.StartsWith("In phiếu")
        || t.StartsWith("Packing list") || t.StartsWith("Cột") || t is "▾" or "▼" || t.StartsWith("Xóa lọc") || t.StartsWith("Lọc"));

    /// <summary>Khóa thao tác: tắt nút (trừ xem / xuất / in / lọc), ô nhập chỉ đọc (trừ ô tìm kiếm). Chọn đơn, lọc ngày vẫn dùng được để xem.</summary>
    static void LockControls(Control root)
    {
        foreach (var c in Avalonia.LogicalTree.LogicalExtensions.GetSelfAndLogicalDescendants(root).OfType<Control>())
            switch (c)
            {
                case Button b when !b.Classes.Contains("view-toggle") && !ViewOnlyButton(b.Content as string ?? (b.Content as TextBlock)?.Text):
                    b.IsEnabled = false; break;
                case TextBox t when !(t.Watermark as string ?? "").StartsWith("Tìm"):
                    t.IsReadOnly = true; break;
            }
    }

    /// <summary>Câu đầu của mô tả (không cắt ở "vd." hay số thập phân); dài hơn một dòng thì ô chữ tự thêm "…".</summary>
    public static string ShortSubtitle(string s)
    {
        var m = System.Text.RegularExpressions.Regex.Match(s, @"^.*?(?<!\bvd|\bv\.v|\d)\.(?=\s|$)");
        var first = m.Success ? m.Value.Trim() : s.Trim();
        return first.Length >= 12 ? first : s.Trim();
    }

    public void Reload()
    {
        // vẽ lại màn: con trỏ trở về đúng ô đang làm, giữ vị trí cuộn (mục 85)
        var mark = KeyNav.Remember(this);
        if (mark is not null)
        {
            var at = Scroller?.Offset;
            KeyNav.RestoreLater(this, mark, () => { if (at is { } o && Scroller is { } sv) sv.Offset = o; });
        }
        Control body;
        try { body = Build(); }
        catch (Exception ex)
        {   // tự phục hồi: dựng lại màn mới hoàn toàn (không dùng trạng thái cũ) – người dùng không bị kẹt
            Log.Error("Build " + GetType().Name, ex);
            var again = Ui.Btn("Mở lại màn hình", () => App.Main.Reopen(), primary: true);
            again.Classes.Add("reopen");
            body = Ui.Col(Ui.Banner("Không hiển thị được màn hình: " + ex.Message + " – đã ghi nhật ký lỗi. Bấm \"Mở lại màn hình\" để làm tiếp.", "bad"), again);
        }
        if (FeatureLocked && Feature is string f)
        {
            LockControls(body);
            var bar = Ui.Banner("KHÓA TÍNH NĂNG – " + QuanLyNPL.Data.Features.LockText(f) + " Màn hình chỉ để xem: không lập / sửa chứng từ được (vẫn lọc, xem, xuất Excel / PDF). " +
                "Liên hệ nhà cung cấp để mua / gia hạn gói tính năng (Thiết lập › Gói cấu hình mã hàng).", "warn");
            if (body is WorkPage locked) locked.Notice(bar);
            else { bar.Margin = new Thickness(0, 0, 0, 12); body = Ui.Col(bar, body); }
        }
        if (body is WorkPage) { Content = body; return; }   // màn nhập liệu: tự có đầu phiếu, vùng cuộn và thanh nút ghim đáy
        if (Embedded)
        {   // thẻ con: chỉ một dòng mô tả của màn gốc + nội dung
            var note = Subtitle.Length > 0 ? Ui.Hint(Subtitle) : null;
            if (note is not null) { note.MaxLines = 2; note.TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis; ToolTip.SetTip(note, Subtitle); note.Margin = new Thickness(2, 0, 0, 12); }
            Content = Ui.Col(note, body);
            return;
        }
        // Đầu trang: tiêu đề + một dòng mô tả gọn (đủ nội dung ở chú thích khi rê chuột); màn quy trình có dải quy trình
        TextBlock? sub = null;
        if (Subtitle.Length > 0)
        {   // mô tả ngắn: câu đầu, một dòng; giải thích đầy đủ khi rê chuột (con trỏ dấu hỏi)
            var shortText = ShortSubtitle(Subtitle);
            // câu đầu dài hơn một dòng thì xuống dòng (tối đa 2 dòng) – không cắt chữ "…"
            sub = Ui.Hint(shortText); sub.TextWrapping = Avalonia.Media.TextWrapping.Wrap; sub.MaxLines = 2; sub.TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis; sub.MaxWidth = 1100; sub.Classes.Add("screen-sub");
            sub.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
            if (shortText != Subtitle) { ToolTip.SetTip(sub, Subtitle); sub.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Help); sub.Classes.Add("subtitle-more"); }
        }
        var head = Ui.Col(Ui.H1(Title), sub);
        head.Spacing = 3; head.Margin = new Thickness(0, 0, 0, 16);
        Content = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,   // nội dung co theo cửa sổ; bảng tự cuộn ngang
            // Giới hạn bề rộng vùng làm việc để form không bị kéo giãn trên màn hình rất rộng
            Content = Wide(new StackPanel { Margin = new Thickness(28, 20, 28, 28), Children = { head, body } })
        };
    }
}
