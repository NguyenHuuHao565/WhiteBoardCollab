using System.Net.Sockets;
using WhiteboardServer.Core;
using WhiteboardServer.Monitoring;

namespace WhiteboardServer.Networking;

/// <summary>
/// Thực hiện phát quảng bá (application-level broadcast) theo phòng qua hàng đợi Channel (TCP) và UdpClient (UDP).
/// </summary>
public sealed class Broadcaster
{
    private readonly UdpClient _udpServer;
    private readonly ServerMetrics _metrics;
    private volatile int _udpLossPercent;
    private volatile int _extraDelayMs;

    public Broadcaster(UdpClient udpServer, ServerMetrics metrics)
    {
        _udpServer = udpServer;
        _metrics = metrics;
    }

    public int UdpLossPercent
    {
        get => _udpLossPercent;
        set => _udpLossPercent = Math.Clamp(value, 0, 100);
    }

    public int ExtraDelayMs
    {
        get => _extraDelayMs;
        set => _extraDelayMs = Math.Clamp(value, 0, 2000);
    }

    public void BroadcastTcp(Room room, byte[] packet, ushort excludeClientId = 0)
    {
        foreach (var member in room.Members.Values)
        {
            if (excludeClientId != 0 && member.ClientId == excludeClientId)
                continue;

            member.TryEnqueueTcp(packet);
        }
    }

    public void BroadcastTcpFragments(Room room, IReadOnlyList<byte[]> packets, ushort excludeClientId = 0)
    {
        foreach (var member in room.Members.Values)
        {
            if (excludeClientId != 0 && member.ClientId == excludeClientId)
                continue;

            member.TryEnqueueTcpPackets(packets);
        }
    }

    public async Task BroadcastUdpAsync(Room room, byte[] datagram, ushort excludeClientId = 0)
    {
        int delay = _extraDelayMs;
        if (delay > 0)
            await Task.Delay(delay).ConfigureAwait(false);

        int lossPct = _udpLossPercent;
        foreach (var member in room.Members.Values)
        {
            if (excludeClientId != 0 && member.ClientId == excludeClientId)
                continue;

            var ep = member.UdpEndPoint;
            if (ep == null)
                continue;

            if (lossPct > 0 && Random.Shared.Next(100) < lossPct)
            {
                _metrics.RecordUdpChaosDrop();
                continue;
            }

            try
            {
                int sent = await _udpServer.SendAsync(datagram, ep).ConfigureAwait(false);
                _metrics.RecordUdpOut(sent);
            }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
        }
    }
}
