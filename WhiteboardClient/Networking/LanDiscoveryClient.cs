using System.Net;
using System.Net.Sockets;
using System.Text;
using WhiteboardShared.Constants;

namespace WhiteboardClient.Networking;

public sealed record DiscoveredServer(
    string IpAddress,
    int TcpPort,
    int UdpPort,
    string MachineName,
    int RoomCount,
    int ClientCount)
{
    public override string ToString()
        => $"{IpAddress}:{TcpPort} ({MachineName} · {RoomCount} phòng · {ClientCount} người)";
}

/// <summary>
/// Gửi gói tin UDP Broadcast tới cổng 5002 để tự động tìm kiếm máy chủ WhiteboardServer trong mạng LAN.
/// </summary>
public static class LanDiscoveryClient
{
    public static async Task<List<DiscoveredServer>> DiscoverAsync(int timeoutMs = 900, CancellationToken ct = default)
    {
        var results = new Dictionary<string, DiscoveredServer>(StringComparer.OrdinalIgnoreCase);

        using var udp = new UdpClient(0, AddressFamily.InterNetwork);
        udp.EnableBroadcast = true;
        if (OperatingSystem.IsWindows())
        {
            const int SIO_UDP_CONNRESET = -1744830452;
            udp.Client.IOControl((IOControlCode)SIO_UDP_CONNRESET, new byte[] { 0, 0, 0, 0 }, null);
        }

        byte[] req = Encoding.UTF8.GetBytes(ProtocolConstants.DiscoveryRequestMagic);
        try
        {
            await udp.SendAsync(req, new IPEndPoint(IPAddress.Broadcast, ProtocolConstants.DefaultDiscoveryPort), ct).ConfigureAwait(false);
            await udp.SendAsync(req, new IPEndPoint(IPAddress.Loopback, ProtocolConstants.DefaultDiscoveryPort), ct).ConfigureAwait(false);
        }
        catch { }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeoutMs);

        while (!timeoutCts.IsCancellationRequested)
        {
            try
            {
                UdpReceiveResult res = await udp.ReceiveAsync(timeoutCts.Token).ConfigureAwait(false);
                string text = Encoding.UTF8.GetString(res.Buffer);
                if (TryParseResponse(text, res.RemoteEndPoint.Address.ToString(), out var server) && server != null)
                {
                    string key = $"{server.IpAddress}:{server.TcpPort}";
                    results[key] = server;
                }
            }
            catch (OperationCanceledException) { break; }
            catch (SocketException) { break; }
        }

        return results.Values.OrderBy(s => s.IpAddress == "127.0.0.1" ? 1 : 0).ThenBy(s => s.IpAddress).ToList();
    }

    public static bool TryParseResponse(string text, string remoteIp, out DiscoveredServer? server)
    {
        server = null;
        if (!text.StartsWith(ProtocolConstants.DiscoveryResponsePrefix, StringComparison.Ordinal))
            return false;

        string[] parts = text[ProtocolConstants.DiscoveryResponsePrefix.Length..].Split('|');
        if (parts.Length < 5)
            return false;

        if (!int.TryParse(parts[0], out int tcpPort) || !int.TryParse(parts[1], out int udpPort))
            return false;

        int.TryParse(parts[3], out int rooms);
        int.TryParse(parts[4], out int clients);
        server = new DiscoveredServer(remoteIp, tcpPort, udpPort, parts[2], rooms, clients);
        return true;
    }
}
