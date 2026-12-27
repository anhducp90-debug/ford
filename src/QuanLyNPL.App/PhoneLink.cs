using System.Text.Json;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using QRCoder;
using QuanLyNPL.Data;

namespace QuanLyNPL.App;

/// <summary>
/// Cổng nhận phiếu từ điện thoại (mục 83). Chỉ mở cổng mạng khi đã ghép điện thoại hoặc đang ghép: xưởng không dùng điện thoại thì phần mềm
/// không mở cổng nào, Windows không hỏi gì. Dữ liệu chỉ đọc / ghi trên luồng giao diện như mọi thao tác khác.
/// </summary>
public static class PhoneLink
{
    static PhoneServer? _server;
    public static int Port => _server?.Port ?? 0;
    public static bool Running => _server is not null;

    public static void StartIfPaired()
    {
        if (Edition.IsAdmin || Edition.IsLite) return;
        try { if (App.X.Phone.HasDevices) Start(); } catch (Exception ex) { Log.Error("PhoneLink", ex); }
    }

    public static void Start()
    {
        if (_server is not null) return;
        var s = new PhoneServer(App.X.Phone.PcId, async (dev, body) => await Dispatcher.UIThread.InvokeAsync(() => Handle(dev, body)), ex => Log.Error("PhoneServer", ex));
        try { s.Start(); } catch (System.Net.Sockets.SocketException ex) { s.Dispose(); Log.Error("PhoneServer", ex); throw new BusinessException("Không mở được cổng nhận phiếu từ điện thoại (cổng mạng đang bận). Khởi động lại máy tính rồi thử lại."); }
        _server = s;
    }

    public static void Stop() { _server?.Dispose(); _server = null; }

    static byte[]? Handle(string dev, byte[] body)
    {
        var p = App.X.Phone; p.OrgName = App.X.Company.Name;
        int before = p.Waiting; var had = p.HasDevices;
        var res = p.Handle(dev, body);
        var n = p.Waiting - before; var paired = !had && p.HasDevices;
        if (n != 0 || paired || PairingUid == dev && p.Devices().Any(d => d.Uid == dev && d.Paired)) Dispatcher.UIThread.Post(() => App.Main?.PhoneChanged(n));
        return res;
    }

    /// <summary>Mã đang hiện trên màn hình chờ quét.</summary>
    public static string? PairingUid { get; set; }

    /// <summary>Địa chỉ máy tính trong mạng nội bộ (máy kiểm thử không có mạng: địa chỉ mẫu).</summary>
    public static List<string> Hosts() => PhoneServer.Addresses() is var a && a.Count == 0 && Environment.GetEnvironmentVariable("QLNPL_UITEST") == "1" ? new() { "192.168.1.20" } : a;

    /// <summary>Nội dung mã QR: địa chỉ máy tính trong mạng, cổng, khóa riêng của điện thoại.</summary>
    public static string QrText(PhonePairing p) => JsonSerializer.Serialize(new { g = "gsk1", pc = App.X.Phone.PcId, d = p.DeviceUid, k = PhoneCrypto.B64Url(p.Key), h = Hosts(), p = Port });

    public static Bitmap QrImage(string text)
    {
        using var g = new QRCodeGenerator(); using var d = g.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        using var ms = new MemoryStream(new PngByteQRCode(d).GetGraphic(8)); return new Bitmap(ms);
    }
}
