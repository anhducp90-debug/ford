using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace QuanLyNPL.Data;

/// <summary>
/// Cổng nhận phiếu trong mạng nội bộ của xưởng. HTTP tối giản trên TcpListener (HttpListener cần quyền quản trị Windows).
/// Chỉ nhận máy trong mạng nội bộ; nội dung đã mã hóa AES-GCM theo khóa từng điện thoại nên không cần chứng chỉ.
/// UDP: điện thoại hỏi "máy tính ở đâu" khi địa chỉ đổi. Chỉ chạy khi đã ghép điện thoại hoặc đang ghép.
/// </summary>
public sealed class PhoneServer(string pcId, Func<string, byte[], Task<byte[]?>> handle, Action<Exception>? log = null) : IDisposable
{
    public const int FirstPort = 47616, UdpPort = 47615, MaxBody = 4 * 1024 * 1024;
    const int MaxClients = 16;
    TcpListener? _tcp; UdpClient? _udp; readonly CancellationTokenSource _stop = new(); int _clients;
    public int Port { get; private set; }

    public void Start(int firstPort = FirstPort, bool discovery = true)
    {
        for (var p = firstPort; ; p++)
            try { var l = new TcpListener(IPAddress.Any, p); if (OperatingSystem.IsWindows()) l.ExclusiveAddressUse = true; l.Start(); _tcp = l; Port = ((IPEndPoint)l.LocalEndpoint).Port; break; }
            catch (SocketException) when (firstPort != 0 && p < firstPort + 9) { }   // cổng đang bị phần mềm khác dùng
        _ = Task.Run(Accept);
        if (!discovery) return;
        try { _udp = new UdpClient(new IPEndPoint(IPAddress.Any, UdpPort)); _ = Task.Run(Discover); }
        catch (SocketException) { _udp = null; }   // không có UDP (phần mềm khác đang giữ cổng): điện thoại vẫn dùng địa chỉ trong mã QR
    }

    async Task Accept()
    {
        while (!_stop.IsCancellationRequested)
            try
            {
                var s = await _tcp!.AcceptTcpClientAsync(_stop.Token);
                if (!IsLocal(((IPEndPoint)s.Client.RemoteEndPoint!).Address) || Volatile.Read(ref _clients) >= MaxClients) { s.Dispose(); continue; }
                _ = Task.Run(async () => { Interlocked.Increment(ref _clients); try { await Serve(s); } catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { } catch (Exception ex) { log?.Invoke(ex); } finally { Interlocked.Decrement(ref _clients); s.Dispose(); } });
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException) { return; }
            catch (Exception ex) { log?.Invoke(ex); try { await Task.Delay(500, _stop.Token); } catch (OperationCanceledException) { return; } }
    }

    async Task Serve(TcpClient s)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token); limit.CancelAfter(TimeSpan.FromSeconds(20));
        var net = s.GetStream(); var ct = limit.Token;
        var head = new byte[8192]; int n = 0, end;
        while ((end = head.AsSpan(0, n).IndexOf("\r\n\r\n"u8)) < 0)
        {
            if (n == head.Length) { await Reply(net, "431 Too Large", Array.Empty<byte>(), ct); return; }
            var r = await net.ReadAsync(head.AsMemory(n), ct); if (r == 0) return; n += r;
        }
        var lines = Encoding.ASCII.GetString(head, 0, end).Split("\r\n");
        string? H(string name) => lines.Skip(1).FirstOrDefault(l => l.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase))?[(name.Length + 1)..].Trim();
        if (lines[0] != "POST /gsk/1 HTTP/1.1" || H("X-GSK-Device") is not { Length: > 0 and <= 64 } dev || !int.TryParse(H("Content-Length"), out var len) || len is < 28 or > MaxBody)
        { await Reply(net, "404 Not Found", Array.Empty<byte>(), ct); return; }
        var body = new byte[len]; var have = Math.Min(n - end - 4, len);
        head.AsSpan(end + 4, have).CopyTo(body);
        await net.ReadExactlyAsync(body.AsMemory(have), ct);
        byte[]? res;
        try { res = await handle(dev, body); }
        catch (Exception ex) { log?.Invoke(ex); await Reply(net, "500 Error", Array.Empty<byte>(), ct); return; }
        await Reply(net, res is null ? "403 Forbidden" : "200 OK", res ?? Array.Empty<byte>(), ct);
    }

    static async Task Reply(NetworkStream net, string status, byte[] body, CancellationToken ct)
    {
        await net.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: application/octet-stream\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"), ct);
        await net.WriteAsync(body, ct); await net.FlushAsync(ct);
    }

    public string Hello => "GSK1?" + pcId;

    async Task Discover()
    {
        while (!_stop.IsCancellationRequested)
            try
            {
                var m = await _udp!.ReceiveAsync(_stop.Token);
                if (IsLocal(m.RemoteEndPoint.Address) && Encoding.ASCII.GetString(m.Buffer) == Hello)
                    await _udp.SendAsync(Encoding.ASCII.GetBytes($"GSK1!{pcId}|{Port}"), m.RemoteEndPoint, _stop.Token);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException) { return; }
            catch (SocketException) { try { await Task.Delay(200, _stop.Token); } catch (OperationCanceledException) { return; } }   // Windows báo ICMP "không tới được" qua ReceiveAsync
    }

    /// <summary>Địa chỉ mạng nội bộ (10.x, 172.16–31.x, 192.168.x, 169.254.x, chính máy này).</summary>
    public static bool IsLocal(IPAddress a)
    {
        if (IPAddress.IsLoopback(a)) return true;
        if (a.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = a.GetAddressBytes();
        return b[0] == 10 || b[0] == 172 && b[1] is >= 16 and <= 31 || b[0] == 192 && b[1] == 168 || b[0] == 169 && b[1] == 254;
    }

    /// <summary>Địa chỉ của máy tính này trong mạng nội bộ; mạng có cổng ra (Wi-Fi / dây thật) xếp trước mạng ảo.</summary>
    public static List<string> Addresses()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces().Where(i => i.OperationalStatus == OperationalStatus.Up && i.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .Select(i => i.GetIPProperties()).OrderByDescending(p => p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))
                .SelectMany(p => p.UnicastAddresses).Select(u => u.Address).Where(a => a.AddressFamily == AddressFamily.InterNetwork && IsLocal(a) && !IPAddress.IsLoopback(a))
                .Select(a => a.ToString()).Distinct().Take(4).ToList();
        }
        catch (NetworkInformationException) { return new(); }
    }

    public void Dispose() { _stop.Cancel(); _tcp?.Stop(); _udp?.Dispose(); }
}
