using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net.Sockets;
using WhiteboardServer.Core;
using WhiteboardServer.Monitoring;
using WhiteboardShared.Constants;
using WhiteboardShared.Enums;
using WhiteboardShared.Models;

namespace WhiteboardServer.Networking;

/// <summary>
/// Vòng lặp nhận gói UDP trên cổng 5001, xác thực SessionToken, lọc gói cũ và chuyển tiếp tức thời theo phòng.
/// </summary>
public sealed class UdpPacketHandler
{
    private readonly UdpClient _udpServer;
    private readonly ConcurrentDictionary<ushort, ClientSession> _sessions;
    private readonly Broadcaster _broadcaster;
    private readonly ServerMetrics _metrics;

    public UdpPacketHandler(
        UdpClient udpServer,
        ConcurrentDictionary<ushort, ClientSession> sessions,
        Broadcaster broadcaster,
        ServerMetrics metrics)
    {
        _udpServer = udpServer;
        _sessions = sessions;
        _broadcaster = broadcaster;
        _metrics = metrics;
    }

    public async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            UdpReceiveResult result;
            try
            {
                result = await _udpServer.ReceiveAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (SocketException)
            {
                continue;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            byte[] buffer = result.Buffer;
            _metrics.RecordUdpIn(buffer.Length);

            if (buffer.Length < ProtocolConstants.HeaderSize + 4 || buffer.Length > ProtocolConstants.MaxUdpDatagramSize)
                continue;

            PacketHeader header = PacketHeader.ReadFrom(buffer);
            if (header.PayloadLength != buffer.Length - ProtocolConstants.HeaderSize)
                continue;

            if (!_sessions.TryGetValue(header.ClientId, out var session))
                continue;

            uint token = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(ProtocolConstants.HeaderSize, 4));
            if (token != session.SessionToken)
                continue;

            session.LastSeenUtc = DateTime.UtcNow;
            if (!session.AllowUdpPacket())
                continue;

            if (header.Type == MessageType.UdpRegister)
            {
                session.UdpEndPoint = result.RemoteEndPoint;
                try
                {
                    int sent = await _udpServer.SendAsync(buffer, result.RemoteEndPoint).ConfigureAwait(false);
                    _metrics.RecordUdpOut(sent);
                }
                catch (SocketException) { }
                continue;
            }

            if (header.Type != MessageType.PointsLive && header.Type != MessageType.Cursor)
                continue;

            if (!session.AcceptUdpSequence(header.Sequence))
                continue;

            session.UdpEndPoint ??= result.RemoteEndPoint;

            Room? room = session.CurrentRoom;
            if (room == null)
                continue;

            if (header.Type == MessageType.PointsLive && !session.CanDraw)
                continue;

            _ = _broadcaster.BroadcastUdpAsync(room, buffer, excludeClientId: session.ClientId);
        }
    }
}
