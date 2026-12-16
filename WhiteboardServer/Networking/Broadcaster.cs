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

    public Broadcaster(UdpClient udpServer, ServerMetrics metrics)
    {
        _udpServer = udpServer;
        _metrics = metrics;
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
        foreach (var member in room.Members.Values)
        {
            if (excludeClientId != 0 && member.ClientId == excludeClientId)
                continue;

            var ep = member.UdpEndPoint;
            if (ep == null)
                continue;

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
