using System.Net;
using System.Net.Sockets;
using System.Text;
using WhiteboardServer.Core;
using WhiteboardServer.Monitoring;
using WhiteboardShared.Constants;

namespace WhiteboardServer.Networking;

/// <summary>
/// Lắng nghe gói UDP Broadcast trên cổng 5002 để phản hồi cho Client đang quét tìm máy chủ trong mạng LAN.
/// </summary>
public sealed class LanDiscoveryResponder : IDisposable
{
    private readonly int _tcpPort;
    private readonly int _udpPort;
    private readonly RoomManager _roomManager;
    private readonly ServerMetrics _metrics;
    private UdpClient? _udpListener;

    public LanDiscoveryResponder(int tcpPort, int udpPort, RoomManager roomManager, ServerMetrics metrics)
    {
        _tcpPort = tcpPort;
        _udpPort = udpPort;
        _roomManager = roomManager;
        _metrics = metrics;
    }

    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            socket.Bind(new IPEndPoint(IPAddress.Any, ProtocolConstants.DefaultDiscoveryPort));
            if (OperatingSystem.IsWindows())
            {
                const int SIO_UDP_CONNRESET = -1744830452;
                socket.IOControl((IOControlCode)SIO_UDP_CONNRESET, new byte[] { 0, 0, 0, 0 }, null);
            }
            _udpListener = new UdpClient { Client = socket };
        }
        catch (SocketException ex)
        {
            _metrics.Log($"Không thể mở cổng UDP Broadcast {ProtocolConstants.DefaultDiscoveryPort}: {ex.Message}");
            return;
        }

        while (!ct.IsCancellationRequested)
        {
            UdpReceiveResult result;
            try
            {
                result = await _udpListener.ReceiveAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { break; }
            catch (SocketException) { continue; }
            catch (ObjectDisposedException) { break; }

            string msg = Encoding.UTF8.GetString(result.Buffer);
            if (msg != ProtocolConstants.DiscoveryRequestMagic)
                continue;

            string reply = $"{ProtocolConstants.DiscoveryResponsePrefix}{_tcpPort}|{_udpPort}|{Environment.MachineName}|{_roomManager.Rooms.Count}|{_metrics.ActiveConnections}";
            byte[] replyBytes = Encoding.UTF8.GetBytes(reply);
            try
            {
                await _udpListener.SendAsync(replyBytes, result.RemoteEndPoint).ConfigureAwait(false);
            }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
        }
    }

    public void Dispose()
    {
        try { _udpListener?.Close(); } catch { }
        _udpListener?.Dispose();
    }
}
