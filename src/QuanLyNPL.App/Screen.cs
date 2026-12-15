using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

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

    /// <summary>Chỉ hiện ở bản Quản trị (khai báo / sửa dữ liệu khai báo).</summary>
    protected static Control? AdminOnly(Control? c) => Edition.CanDeclare ? c : null;
    /// <summary>Bản Khách hàng: dữ liệu khai báo nhận từ gói cấu hình – chỉ xem.</summary>
    protected static Control? ReadOnlyNote(string what) => Edition.CanDeclare ? null :
        Ui.Banner($"{what}: nhận từ gói cấu hình của nhà cung cấp (Quản trị › Gói cấu hình mã hàng) – bản Khách hàng chỉ xem, không thêm / sửa / xóa.", "info");

    /// <summary>Vùng làm việc giãn theo bề rộng cửa sổ (mọi khung cùng bề rộng), tối đa 1500, căn trái.</summary>
    static Grid Wide(Control c)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star) { MaxWidth = 1500 });
        g.ColumnDefinitions.Add(new ColumnDefinition(0, GridUnitType.Auto));
        g.Children.Add(c);
        return g;
    }

    public void Reload()
    {
        Control body;
        try { body = Build(); }
        catch (Exception ex) { Log.Error("Build " + GetType().Name, ex); body = Ui.Banner("Không hiển thị được màn hình: " + ex.Message, "bad"); }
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
