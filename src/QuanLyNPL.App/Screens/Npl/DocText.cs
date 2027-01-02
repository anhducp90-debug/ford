using Avalonia;
using Avalonia.Media;
using Avalonia.Controls;
using Avalonia.Layout;
using QuanLyNPL.Core;
using QuanLyNPL.Data;

namespace QuanLyNPL.App.Screens;

internal static class DocText
{
    public static string Type(DocRow d) => d.ReversalOf is not null ? "Hủy phiếu" : d.Kind == TransferService.Kind ? (d.Type == "OUT" ? "Chuyển sang KH khác" : "Nhận từ KH khác") : d.Type switch
    {
        "IN" => d.SubKind == StockService.OpeningKind ? "Tồn đầu kỳ" : "Nhập", "OUT" when StockService.OtherOutKinds.Any(k => k.Code == d.SubKind) => "Xuất khác – " + StockService.OtherOutLabel(d.SubKind), "OUT" => d.RefDocId is not null ? (d.SubKind == "BU_HAO_HUT" ? "Cấp thêm ngoài ĐM" : "Bù thiếu") : d.Scope is not null ? "Cấp phát" : "Xuất", "RETURN" => d.Note?.StartsWith("Thu hồi việc") == true ? "Thu hồi việc" : "Trả",
        "ADJUST_UP" => "Điều chỉnh tăng", "ADJUST_DOWN" => "Điều chỉnh giảm", _ => d.Type
    };
    public static string Status(string s) => s == "DRAFT" ? "Nháp" : "Đã xác nhận";
    public static string Status(DocRow d) => d.CancelledBy is not null ? "Đã hủy" : Status(d.Status);

    /// <summary>Hủy phiếu ĐÃ XÁC NHẬN bằng phiếu đảo – cần lý do + PIN quản lý.</summary>
    public static Control? ReverseButton(DocRow d, Action reload) =>
        d.Status != "CONFIRMED" || d.CancelledBy is not null || d.ReversalOf is not null || d.Kind == TransferService.Kind ? null :
        Ui.BtnAsync("Hủy phiếu đã xác nhận…", async () =>
        {
            var reason = await Dialog.ReasonAndPin("Hủy phiếu " + d.DocNo,
                $"Hệ thống lập phiếu đảo để hoàn lại tồn kho, sổ cân đối và số lượng đã cấp của phiếu {d.DocNo}. Phiếu gốc được giữ lại, ghi \"Đã hủy\".");
            if (reason is null) return;
            App.X.Stock.Reverse(d.Id, reason, App.X.Q.NextNo("HUY"));
            App.Main.Status($"Đã hủy phiếu {d.DocNo}.", "ok"); reload();
        }, danger: true);
    public static string Scope(string? s) => IssueScopes.Label(s);

    public static List<Opt<long?>> PlaceOpts(bool fromSide) =>
        new[] { new Opt<long?>("(chưa chọn)", null) }.Concat(App.X.Q.Places(fromSide, activeOnly: true).Select(p => new Opt<long?>($"{p.Code} – {p.Name}", p.Id))).ToList();

    /// <summary>Nơi xuất / nơi nhận (sửa được khi phiếu còn nháp) + in phiếu PDF.</summary>
    public static Control PlacesAndPrint(DocRow d, Action reload)
    {
        if (d.Status != "DRAFT" || d.Kind == TransferService.Kind)
            return Ui.Row(Ui.Text($"Nơi xuất: {(d.FromPlace.Length > 0 ? d.FromPlace : "—")}   ·   Nơi nhận: {(d.ToPlace.Length > 0 ? d.ToPlace : "—")}", Ui.Muted), PrintButton(d.Id), ReverseButton(d, reload), HardDeleteButton(d, reload));
        return Ui.Row(PlacesAndPrintItems(d, reload));
    }

    /// <summary>Phiếu nháp: các ô nơi xuất / nơi nhận + nút lưu, in – để ghép vào hàng đầu phiếu.</summary>
    public static Control?[] PlacesAndPrintItems(DocRow d, Action reload)
    {
        var from = Ui.Combo(PlaceOpts(true), d.FromPlaceId, 230);
        var to = Ui.Combo(PlaceOpts(false), d.ToPlaceId, 230);
        return new Control?[] { Ui.Label("Nơi xuất"), from, Ui.Label("Nơi nhận"), to,
            Ui.NoShortcut(Ui.Btn("Lưu nơi xuất/nhận", () => Ui.Try(() => { App.X.Places.SetDocPlaces(d.Id, Ui.Sel<long?>(from), Ui.Sel<long?>(to)); reload(); }, "Đã lưu nơi xuất / nơi nhận."))),
            PrintButton(d.Id) };
    }

    /// <summary>Xóa hẳn phiếu đã xác nhận không thuộc luồng đơn (nhập, điều chỉnh, chuyển NPL): lý do + PIN, sao lưu trước, tồn hoàn lại.</summary>
    public static Control? HardDeleteButton(DocRow d, Action reload) =>
        d.Status != "CONFIRMED" || (d.OrderId is not null && d.Type is "OUT" or "RETURN") ? null :
        Ui.BtnAsync("Xóa hẳn phiếu…", async () =>
        {
            if (!await Dialog.GuardedDelete("Xóa hẳn phiếu " + d.DocNo,
                    $"Xóa hẳn phiếu {d.DocNo} đã xác nhận: tồn kho hoàn lại như chưa có phiếu{(d.Kind == TransferService.Kind ? " (xóa cả cặp phiếu chuyển NPL giữa khách hàng)" : "")}. Chỉ dùng cho phiếu nhập nhầm / dữ liệu chạy thử.",
                    r => App.X.Delete.DeleteDoc(d.Id, r))) return;
            App.Main.Status($"Đã xóa hẳn phiếu {d.DocNo}.", "ok"); reload();
        }, danger: true);

    public static Button PrintButton(long docId) => Ui.BtnAsync("In phiếu (PDF)", () => Print(docId));

    /// <summary>In phiếu kho NPL ra PDF (tự lưu vào thư mục tài liệu, mở để in).</summary>
    public static async Task Print(long docId)
    {
        var d = App.X.Q.Docs().First(x => x.Id == docId);
        var kind = d.Type switch { "IN" => Ui.KPhieuNhapNpl, "OUT" => Ui.KPhieuXuatNpl, _ => Ui.KPhieuTraNpl };
        var path = await Ui.SaveDoc(kind, d.OrderId, d.CustomerCode, $"{d.DocNo} {VoucherPdf.Title(d)}", "pdf");
        using (var fs = File.Create(path)) VoucherPdf.Generate(App.X.C, docId, fs);
        App.Main.StatusFile("Đã lưu phiếu: " + path, path);
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); } catch { /* không có trình xem PDF thì bỏ qua */ }
    }

    public static Control Lines(long docId)
    {
        var order = App.X.Issue.MaterialOrder(docId);   // phiếu cấp: theo thứ tự BOM; phiếu khác: theo mã
        var lines = App.X.Q.DocLines(docId).OrderBy(l => order.IndexOf(l.Material) is var i && i >= 0 ? i : int.MaxValue).ThenBy(l => l.Material, StringComparer.Ordinal).ToList();
        var cols = new List<(string, Func<DocLineRow, string>, bool)>
        {
            ("Mã NPL", l => l.Material, false), ("Tên", l => l.MaterialName, false), ("ĐVT", l => l.Unit, false),
            ("Đề xuất", l => l.Suggested is decimal s ? Ui.N(s) : "", true), ("Số lượng", l => l.Entered ? Ui.N(l.Qty) : "(chưa nhập)", true)
        };
        if (lines.Any(l => l.DocQty is decimal q && q != l.Qty))
        {
            cols.Add(("Theo chứng từ", l => l.DocQty is decimal q ? Ui.N(q) : "", true)); cols.Add(("Ghi chú", l => l.LineNote ?? "", false));
        }
        if (lines.Any(l => l.EntryUnit is not null)) cols.Add(("Nhập theo / quy đổi", l => l.EntryText, false));
        var subs = App.X.Q.Substitutes(docId);
        var list = Ui.List(lines, cols.ToArray(), maxHeight: 300);
        return subs.Count == 0 ? list : Ui.Col(list, Ui.Text("Cấp NPL thay thế: " + string.Join(" · ", subs.Select(x => x.Text)), Ui.Muted));
    }

    /// <summary>Cột danh sách phiếu trong một đơn (bỏ cột khách hàng / đơn trùng lặp).</summary>
    public static (string, Func<DocRow, string>, bool)[] OrderCols => new (string, Func<DocRow, string>, bool)[]
    {
        ("Số phiếu", d => d.DocNo, false), ("Loại", Type, false), ("Nơi nhận cấp", d => d.IssuePlace, false), ("Loại BOM", d => Scope(d.Scope), false),
        ("Trạng thái", d => Status(d), false), ("Đã in (lần)", d => PrintLog.Count(App.X.C, "NPL", d.Id) is int k && k > 0 ? k.ToString() : "", true), ("Tạo lúc", d => Ui.DT(d.CreatedAt), false), ("Xác nhận lúc", d => d.ConfirmedAt is DateTime t ? Ui.DT(t) : "", false), ("Ghi chú", d => d.Note ?? "", false)
    };

    /// <summary>Cột danh sách phiếu nhập (không có cột cấp phát).</summary>
    public static (string, Func<DocRow, string>, bool)[] InCols => new (string, Func<DocRow, string>, bool)[]
    {
        ("Số phiếu", d => d.DocNo, false), ("Ngày CT", d => Ui.D(d.Date), false), ("Loại", Type, false), ("Khách hàng", d => d.CustomerCode, false), ("Đơn", d => d.OrderNo, false), ("Số hóa đơn", d => d.InvoiceNo ?? "", false),
        ("Nơi xuất (bên giao)", d => d.FromPlace, false), ("Nơi nhận", d => d.ToPlace, false), ("Trạng thái", d => Status(d), false), ("Đã in (lần)", d => PrintLog.Count(App.X.C, "NPL", d.Id) is int k && k > 0 ? k.ToString() : "", true),
        ("Tạo lúc", d => Ui.DT(d.CreatedAt), false), ("Xác nhận lúc", d => d.ConfirmedAt is DateTime t ? Ui.DT(t) : "", false), ("Ghi chú", d => d.Note ?? "", false)
    };
}
