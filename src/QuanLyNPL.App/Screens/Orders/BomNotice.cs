using Avalonia.Controls;
using QuanLyNPL.Core;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

/// <summary>Mục 84: không để đơn đang mở âm thầm tính theo BOM cũ – hỏi áp dụng ngay khi có BOM mới, và báo trên màn của đơn.</summary>
public static class BomNotice
{
    /// <summary>Băng cảnh báo + nút "Áp dụng BOM mới cho đơn" khi đơn còn dùng BOM cũ; null nếu đơn đã dùng bản mới nhất.</summary>
    public static Control? For(long orderId, Action reload)
    {
        if (Edition.IsLite || App.X.BomApply.Outdated(orderId: orderId).SingleOrDefault() is not { } x) return null;
        var btn = Ui.Btn("Áp dụng BOM mới cho đơn", () => Ui.Try(() => { App.X.BomApply.Apply(orderId); reload(); }, $"Đơn {x.OrderNo} đã tính theo BOM mới."), primary: true);
        btn.Classes.Add("bom-apply");
        var box = Ui.Col(Ui.Banner($"ĐƠN ĐANG TÍNH THEO BOM CŨ. Có BOM mới hơn: {x.Text}." + Scope(x.Drafts), "warn"), Ui.Row(btn));
        box.Classes.Add("bom-outdated");
        return box;
    }

    static string Scope(int drafts) => " Áp dụng thì phần chưa cấp" + (drafts > 0 ? $" và {drafts} phiếu cấp nháp" : "") + " tính theo BOM mới; phiếu đã xác nhận giữ nguyên.";

    /// <summary>Vừa có BOM mới (lưu, nhập Excel, chép, cài gói cấu hình): hỏi áp dụng cho các đơn đang mở. productId null = mọi mã hàng.</summary>
    public static async Task Ask(long? productId, string done)
    {
        var list = Edition.IsLite ? new List<OutdatedOrder>() : App.X.BomApply.Outdated(productId);
        if (list.Count == 0) { App.Main.Status(done, "ok"); return; }
        var msg = $"{done}\n\n{list.Count} đơn đang mở còn tính theo BOM cũ:\n" +
            string.Join("\n", list.Take(10).Select(x => $"  • {x.OrderNo} ({x.ProductCode}) – {x.Text}")) + (list.Count > 10 ? $"\n  … và {list.Count - 10} đơn nữa" : "") +
            $"\n\n{Scope(list.Sum(x => x.Drafts)).Trim()}\nBấm Hủy nếu chỉ dùng BOM mới cho đơn lập sau.";
        if (!await Dialog.Confirm("Áp dụng BOM mới cho đơn đang mở?", msg, $"Áp dụng cho {list.Count} đơn"))
        { App.Main.Status($"{done} {list.Count} đơn đang mở vẫn tính theo BOM cũ.", "warn"); return; }
        var errs = new List<string>(); var ok = 0;
        foreach (var x in list) try { App.X.BomApply.Apply(x.OrderId); ok++; } catch (BusinessException ex) { errs.Add(ex.Message); }
        if (errs.Count > 0) await Dialog.Info("Có đơn chưa áp dụng được BOM mới", string.Join("\n\n", errs));
        App.Main.Status($"{done} Đã áp dụng cho {ok} đơn đang mở." + (errs.Count > 0 ? $" {errs.Count} đơn chưa áp dụng được, vẫn theo BOM cũ." : ""), errs.Count > 0 ? "warn" : "ok");
    }
}
