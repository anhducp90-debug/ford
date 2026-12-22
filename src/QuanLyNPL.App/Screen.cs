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
    public abstract string Title { get; }
    public virtual string Subtitle => "";
    protected abstract Control Build();
    /// <summary>Tính năng của mục menu đang mở (gói tính năng). Chưa cấp phép / hết hạn → màn hình chỉ xem.</summary>
    public string? Feature { get; set; }
    public bool FeatureLocked => !QuanLyNPL.Data.Features.Has(Feature);

    /// <summary>Chỉ hiện ở bản Quản trị (khai báo / sửa dữ liệu khai báo).</summary>
    protected static Control? AdminOnly(Control? c) => Edition.CanDeclare ? c : null;
    /// <summary>Khai báo NPL / BOM: bản Quản trị hoặc bản Khách hàng có gói Kho NPL.</summary>
    protected static Control? NplOnly(Control? c) => Edition.CanDeclareNpl ? c : null;
    /// <summary>Bản Khách hàng chưa có gói tính năng: dữ liệu khai báo nhận từ gói cấu hình – chỉ xem.</summary>
    protected static Control? ReadOnlyNote(string what, bool npl = false) => (npl ? Edition.CanDeclareNpl : Edition.CanDeclare) ? null :
        Ui.Banner($"{what}: nhận từ gói cấu hình của nhà cung cấp – bản Khách hàng chỉ xem, không thêm / sửa / xóa. Mua gói tính năng {(npl ? "Kho NPL" : "Core")} để tự khai báo (Danh mục & định mức › Gói cấu hình mã hàng).", "info");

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

    public void Reload()
    {
        Control body;
        try { body = Build(); }
        catch (Exception ex) { Log.Error("Build " + GetType().Name, ex); body = Ui.Banner("Không hiển thị được màn hình: " + ex.Message, "bad"); }
        if (FeatureLocked && Feature is string f)
        {
            LockControls(body);
            var bar = Ui.Banner("KHÓA TÍNH NĂNG – " + QuanLyNPL.Data.Features.LockText(f) + " Màn hình chỉ để xem: không lập / sửa chứng từ được (vẫn lọc, xem, xuất Excel / PDF). " +
                "Liên hệ nhà cung cấp để mua / gia hạn gói tính năng (Danh mục & định mức › Gói cấu hình mã hàng).", "warn");
            bar.Margin = new Thickness(0, 0, 0, 12);
            body = Ui.Col(bar, body);
        }
        var head = Ui.Col(Ui.H1(Title), Subtitle.Length > 0 ? Ui.Hint(Subtitle) : null);
        head.Margin = new Thickness(0, 0, 0, 16);
        Content = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,   // nội dung co theo cửa sổ; bảng tự cuộn ngang
            // Giới hạn bề rộng vùng làm việc để form không bị kéo giãn trên màn hình rất rộng
            Content = Wide(new StackPanel { Margin = new Thickness(28, 22), Children = { head, body } })
        };
    }
}
