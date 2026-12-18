using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using WhiteboardShared.Compression;
using WhiteboardShared.Constants;
using WhiteboardShared.Enums;
using WhiteboardShared.Models;
using WhiteboardShared.Protocol;

namespace WhiteboardClient.Networking;

public readonly record struct NetworkStatsSnapshot(
    long TcpPacketsSent,
    long TcpPacketsReceived,
    long UdpPacketsSent,
    long UdpPacketsReceived,
    long UdpDroppedOutOfOrder,
    long BytesSentTotal,
    long BytesRecvTotal,
    long EstimatedJsonCoordBytes,
    long ActualCompressedCoordBytes,
    int CurrentRttMs);

/// <summary>
/// Quản lý đồng thời hai kênh TCP (lệnh & chốt nét) và UDP (điểm vẽ tức thời & con trỏ) phía Client.
/// </summary>
public sealed class NetworkClient : IAsyncDisposable
{
    private TcpClient? _tcpClient;
    private NetworkStream? _tcpStream;
    private UdpClient? _udpClient;
    private IPEndPoint? _serverUdpEndPoint;
    private CancellationTokenSource? _cts;

    private readonly Dictionary<ushort, ushort> _lastRemoteUdpSeq = new();
    private readonly Lock _seqLock = new();

    private int _udpSendSeq;
    private long _bytesSentTotal;
    private long _bytesRecvTotal;
    private long _tcpPacketsSent;
    private long _tcpPacketsRecv;
    private long _udpPacketsSent;
    private long _udpPacketsRecv;
    private long _udpDroppedOutOfOrder;
    private long _estimatedJsonCoordBytes;
    private long _actualCompressedCoordBytes;
    private long _prevBytesSent;
    private long _prevBytesRecv;
    private long _prevSampleTick = Stopwatch.GetTimestamp();

    private TaskCompletionSource<WelcomePayload>? _welcomeTcs;
    private volatile bool _udpAcked;
    private volatile bool _suppressDisconnectEvent;
    private int _disposed;

    public IncomingEventQueue Events { get; } = new();

    public string LastHost { get; private set; } = string.Empty;
    public int LastTcpPort { get; private set; }
    public ushort ClientId { get; private set; }
    public uint SessionToken { get; private set; }
    public int CursorColor { get; private set; }
    public string DisplayName { get; private set; } = string.Empty;
    public Role Role { get; private set; }
    public bool IsConnected => _tcpClient?.Connected == true && _disposed == 0;
    public int CurrentRttMs { get; private set; }

    public async Task ConnectAsync(string host, int tcpPort, string displayName, Role role, CancellationToken ct = default)
    {
        LastHost = host.Trim();
        LastTcpPort = tcpPort;
        DisplayName = displayName.Trim();
        Role = role;
        _udpAcked = false;
        _suppressDisconnectEvent = false;
        _udpSendSeq = 0;
        lock (_seqLock) _lastRemoteUdpSeq.Clear();
        _cts = new CancellationTokenSource();

        _tcpClient = new TcpClient { NoDelay = true };
        await _tcpClient.ConnectAsync(LastHost, tcpPort, ct).ConfigureAwait(false);
        _tcpStream = _tcpClient.GetStream();

        _welcomeTcs = new TaskCompletionSource<WelcomePayload>(TaskCreationOptions.RunContinuationsAsynchronously);

        _ = Task.Run(() => TcpReceiveLoopAsync(_cts.Token));

        byte[] helloBytes = PacketFraming.BuildPacket(
            MessageType.Hello, PacketFlags.None, 0, 0,
            PacketSerializer.SerializeHello(new HelloPayload(DisplayName, role)));
        await SendTcpRawAsync(helloBytes, ct).ConfigureAwait(false);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(8));
        WelcomePayload welcome = await _welcomeTcs.Task.WaitAsync(timeoutCts.Token).ConfigureAwait(false);

        ClientId = welcome.ClientId;
        SessionToken = welcome.SessionToken;
        CursorColor = welcome.CursorColor;

        var remoteIp = ((IPEndPoint)_tcpClient.Client.RemoteEndPoint!).Address;
        if (remoteIp.IsIPv4MappedToIPv6)
            remoteIp = remoteIp.MapToIPv4();
        _serverUdpEndPoint = new IPEndPoint(remoteIp, welcome.UdpPort);

        _udpClient = new UdpClient(0, remoteIp.AddressFamily);
        if (OperatingSystem.IsWindows())
        {
            const int SIO_UDP_CONNRESET = -1744830452;
            _udpClient.Client.IOControl((IOControlCode)SIO_UDP_CONNRESET, new byte[] { 0, 0, 0, 0 }, null);
        }

        _ = Task.Run(() => UdpReceiveLoopAsync(_cts.Token));
        _ = Task.Run(() => RegisterUdpAsync(_cts.Token));
        _ = Task.Run(() => RttProbeLoopAsync(_cts.Token));
    }

    public async Task ReconnectAndRejoinAsync(string roomCode, CancellationToken ct = default)
    {
        if (_disposed != 0 || string.IsNullOrEmpty(LastHost))
            throw new InvalidOperationException("Không thể kết nối lại khi phiên đã đóng.");

        CloseTransportOnly();
        await ConnectAsync(LastHost, LastTcpPort, DisplayName, Role, ct).ConfigureAwait(false);
        await JoinRoomAsync(roomCode).ConfigureAwait(false);
    }

    private void CloseTransportOnly()
    {
        _suppressDisconnectEvent = true;
        try { _cts?.Cancel(); } catch { }
        try { _tcpClient?.Close(); } catch { }
        try { _udpClient?.Close(); } catch { }
        try { _cts?.Dispose(); } catch { }
        _cts = null;
        _tcpStream = null;
        _tcpClient = null;
        _udpClient = null;
    }

    private async Task RegisterUdpAsync(CancellationToken ct)
    {
        byte[] payload = PacketSerializer.SerializeUdpRegister(SessionToken);
        byte[] datagram = PacketFraming.BuildPacket(MessageType.UdpRegister, PacketFlags.None, ClientId, 0, payload);

        for (int i = 0; i < 4 && !_udpAcked && !ct.IsCancellationRequested; i++)
        {
            await SendUdpRawAsync(datagram).ConfigureAwait(false);
            try { await Task.Delay(150, ct).ConfigureAwait(false); } catch { break; }
        }
    }

    private async Task RttProbeLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        try
        {
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                byte[] ping = PacketFraming.BuildPacket(
                    MessageType.Ping, PacketFlags.None, ClientId, 0,
                    PacketSerializer.SerializePingPong(new PingPongPayload(nowMs)));
                await SendTcpRawAsync(ping, ct).ConfigureAwait(false);
            }
        }
        catch { }
    }

    private async Task TcpReceiveLoopAsync(CancellationToken ct)
    {
        var reassembler = new PacketReassembler();
        try
        {
            while (!ct.IsCancellationRequested && _tcpStream != null)
            {
                var packet = await PacketFraming.ReadPacketAsync(_tcpStream, ct).ConfigureAwait(false);
                if (packet == null)
                {
                    if (!_suppressDisconnectEvent && !ct.IsCancellationRequested)
                        Events.Enqueue(new DisconnectedEvent("Máy chủ đã đóng kết nối."));
                    break;
                }

                var (header, payload) = packet.Value;
                Interlocked.Add(ref _bytesRecvTotal, ProtocolConstants.HeaderSize + payload.Length);
                Interlocked.Increment(ref _tcpPacketsRecv);

                if (reassembler.TryProcess(header, payload, out var fullHeader, out var fullPayload))
                {
                    HandleTcpMessage(fullHeader, fullPayload);
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (_disposed == 0 && !_suppressDisconnectEvent && !ct.IsCancellationRequested)
            {
                _welcomeTcs?.TrySetException(ex);
                Events.Enqueue(new DisconnectedEvent($"Mất kết nối tới máy chủ: {ex.Message}"));
            }
        }
        finally
        {
            reassembler.Clear();
        }
    }

    private void HandleTcpMessage(PacketHeader header, byte[] payload)
    {
        switch (header.Type)
        {
            case MessageType.Welcome:
                _welcomeTcs?.TrySetResult(PacketSerializer.DeserializeWelcome(payload));
                break;

            case MessageType.RoomState:
                Events.Enqueue(new RoomStateEvent(PacketSerializer.DeserializeRoomState(payload, header.Flags)));
                break;

            case MessageType.MemberJoined:
                Events.Enqueue(new MemberJoinedEvent(PacketSerializer.DeserializeParticipantInfo(payload)));
                break;

            case MessageType.MemberLeft:
                Events.Enqueue(new MemberLeftEvent(header.ClientId));
                break;

            case MessageType.StrokeCommitted:
                var committed = PacketSerializer.DeserializeStroke(payload);
                RecordCoordCompressionSample(committed.Points);
                Events.Enqueue(new StrokeCommittedEvent(committed));
                break;

            case MessageType.Undo:
            case MessageType.Redo:
                var ur = PacketSerializer.DeserializeUndoRedo(payload);
                Events.Enqueue(new UndoRedoEvent(header.ClientId, ur.StrokeId, header.Type == MessageType.Undo));
                break;

            case MessageType.ClearBoard:
                Events.Enqueue(new ClearBoardEvent());
                break;

            case MessageType.SetPermission:
                Events.Enqueue(new SetPermissionEvent(PacketSerializer.DeserializeSetPermission(payload)));
                break;

            case MessageType.RaiseHand:
                Events.Enqueue(new RaiseHandEvent(PacketSerializer.DeserializeRaiseHand(payload)));
                break;

            case MessageType.ChatMessage:
                Events.Enqueue(new ChatMessageEvent(PacketSerializer.DeserializeChatMessage(payload)));
                break;

            case MessageType.Kick:
                var kick = PacketSerializer.DeserializeKick(payload);
                Events.Enqueue(new KickedEvent(string.IsNullOrWhiteSpace(kick.Reason) ? "Bạn đã được giáo viên mời rời phòng." : kick.Reason));
                break;

            case MessageType.Ping:
                var ping = PacketSerializer.DeserializePingPong(payload);
                _ = SendTcpRawAsync(PacketFraming.BuildPacket(
                    MessageType.Pong, PacketFlags.None, ClientId, 0,
                    PacketSerializer.SerializePingPong(ping)), CancellationToken.None);
                break;

            case MessageType.Pong:
                var pong = PacketSerializer.DeserializePingPong(payload);
                long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                CurrentRttMs = (int)Math.Max(0, nowMs - pong.TimestampUtcMs);
                break;

            case MessageType.Error:
                var err = PacketSerializer.DeserializeError(payload);
                Events.Enqueue(new ErrorEvent(err.Code, err.Message));
                break;
        }
    }

    private async Task UdpReceiveLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _udpClient != null)
        {
            UdpReceiveResult result;
            try
            {
                result = await _udpClient.ReceiveAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { break; }
            catch (SocketException) { continue; }
            catch (ObjectDisposedException) { break; }

            byte[] buf = result.Buffer;
            Interlocked.Add(ref _bytesRecvTotal, buf.Length);
            Interlocked.Increment(ref _udpPacketsRecv);

            if (buf.Length < ProtocolConstants.HeaderSize)
                continue;

            PacketHeader header = PacketHeader.ReadFrom(buf);
            if (header.PayloadLength != buf.Length - ProtocolConstants.HeaderSize)
                continue;

            if (header.Type == MessageType.UdpRegister)
            {
                _udpAcked = true;
                continue;
            }

            if (header.ClientId == ClientId)
                continue;

            lock (_seqLock)
            {
                if (_lastRemoteUdpSeq.TryGetValue(header.ClientId, out ushort prevSeq) &&
                    !SequenceHelper.IsNewer(header.Sequence, prevSeq))
                {
                    Interlocked.Increment(ref _udpDroppedOutOfOrder);
                    continue;
                }
                _lastRemoteUdpSeq[header.ClientId] = header.Sequence;
            }

            ReadOnlySpan<byte> payload = buf.AsSpan(ProtocolConstants.HeaderSize);
            try
            {
                if (header.Type == MessageType.PointsLive)
                {
                    var pl = PacketSerializer.DeserializePointsLive(payload);
                    RecordCoordCompressionSample(pl.Points);
                    Events.Enqueue(new PointsLiveEvent(header.ClientId, pl));
                }
                else if (header.Type == MessageType.Cursor)
                {
                    var cur = PacketSerializer.DeserializeCursor(payload);
                    Events.Enqueue(new CursorEvent(header.ClientId, cur));
                }
            }
            catch { }
        }
    }

    public Task CreateRoomAsync(string roomName, byte maxMembers = ProtocolConstants.MaxMembersDefault)
        => SendTcpMessageAsync(MessageType.CreateRoom, PacketFlags.None,
            PacketSerializer.SerializeCreateRoom(new CreateRoomPayload(roomName, maxMembers)));

    public Task JoinRoomAsync(string roomCode)
        => SendTcpMessageAsync(MessageType.JoinRoom, PacketFlags.None,
            PacketSerializer.SerializeJoinRoom(new JoinRoomPayload(roomCode.Trim().ToUpperInvariant())));

    public Task LeaveRoomAsync()
        => SendTcpMessageAsync(MessageType.LeaveRoom, PacketFlags.None, Array.Empty<byte>());

    public Task SendStrokeCommitAsync(Stroke stroke)
    {
        RecordCoordCompressionSample(stroke.Points);
        return SendTcpFragmentedAsync(MessageType.StrokeCommit, PacketFlags.None, PacketSerializer.SerializeStroke(stroke));
    }

    public Task SendUndoAsync(uint strokeId)
        => SendTcpMessageAsync(MessageType.Undo, PacketFlags.None,
            PacketSerializer.SerializeUndoRedo(new UndoRedoPayload(strokeId)));

    public Task SendRedoAsync(uint strokeId)
        => SendTcpMessageAsync(MessageType.Redo, PacketFlags.None,
            PacketSerializer.SerializeUndoRedo(new UndoRedoPayload(strokeId)));

    public Task SendClearBoardAsync()
        => SendTcpMessageAsync(MessageType.ClearBoard, PacketFlags.None, Array.Empty<byte>());

    public Task SendLoadBoardAsync(IReadOnlyList<Stroke> strokes)
    {
        byte[] payload = PacketSerializer.SerializeLoadBoard(strokes, out PacketFlags flags);
        return SendTcpFragmentedAsync(MessageType.LoadBoard, flags, payload);
    }

    public Task SendSetPermissionAsync(bool isRoomLocked, ushort targetClientId, bool canDraw)
        => SendTcpMessageAsync(MessageType.SetPermission, PacketFlags.None,
            PacketSerializer.SerializeSetPermission(new SetPermissionPayload(isRoomLocked, targetClientId, canDraw)));

    public Task SendRaiseHandAsync(bool isRaised)
        => SendTcpMessageAsync(MessageType.RaiseHand, PacketFlags.None,
            PacketSerializer.SerializeRaiseHand(new RaiseHandPayload(ClientId, isRaised)));

    public Task SendKickAsync(ushort targetClientId, string reason = "")
        => SendTcpMessageAsync(MessageType.Kick, PacketFlags.None,
            PacketSerializer.SerializeKick(new KickPayload(targetClientId, reason)));

    public Task SendChatMessageAsync(string content)
    {
        var dto = new ChatMessageDto(ClientId, DisplayName, Role, CursorColor, content, 0);
        return SendTcpMessageAsync(MessageType.ChatMessage, PacketFlags.None,
            PacketSerializer.SerializeChatMessage(dto));
    }

    public Task SendPointsLiveUdpAsync(
        uint strokeId,
        ushort startIndex,
        ToolType tool,
        int color,
        byte width,
        List<StrokePoint> points)
    {
        if (points.Count == 0) return Task.CompletedTask;

        RecordCoordCompressionSample(points);
        ushort seq = NextUdpSeq();
        byte[] payload = PacketSerializer.SerializePointsLive(
            new PointsLivePayload(SessionToken, strokeId, startIndex, tool, color, width, points));
        byte[] datagram = PacketFraming.BuildPacket(MessageType.PointsLive, PacketFlags.None, ClientId, seq, payload);
        return SendUdpRawAsync(datagram);
    }

    public NetworkStatsSnapshot GetStatsSnapshot() => new(
        Interlocked.Read(ref _tcpPacketsSent),
        Interlocked.Read(ref _tcpPacketsRecv),
        Interlocked.Read(ref _udpPacketsSent),
        Interlocked.Read(ref _udpPacketsRecv),
        Interlocked.Read(ref _udpDroppedOutOfOrder),
        Interlocked.Read(ref _bytesSentTotal),
        Interlocked.Read(ref _bytesRecvTotal),
        Interlocked.Read(ref _estimatedJsonCoordBytes),
        Interlocked.Read(ref _actualCompressedCoordBytes),
        CurrentRttMs);

    private void RecordCoordCompressionSample(IReadOnlyList<StrokePoint> points)
    {
        if (points.Count == 0) return;
        long jsonEst = points.Count * 18L + 2L; // ~18 byte/điểm định dạng {"x":1234,"y":567}
        int compressedLen = CoordinateCodec.EncodePoints(points).Length;
        Interlocked.Add(ref _estimatedJsonCoordBytes, jsonEst);
        Interlocked.Add(ref _actualCompressedCoordBytes, compressedLen);
    }

    public Task SendCursorUdpAsync(short x, short y, bool isVisible)
    {
        ushort seq = NextUdpSeq();
        byte[] payload = PacketSerializer.SerializeCursor(new CursorPayload(SessionToken, x, y, isVisible));
        byte[] datagram = PacketFraming.BuildPacket(MessageType.Cursor, PacketFlags.None, ClientId, seq, payload);
        return SendUdpRawAsync(datagram);
    }

    public (double SentKBps, double RecvKBps) SampleBandwidthKBps()
    {
        long now = Stopwatch.GetTimestamp();
        long prevTick = Interlocked.Exchange(ref _prevSampleTick, now);
        double elapsed = Math.Max(0.001, (double)(now - prevTick) / Stopwatch.Frequency);

        long sent = Interlocked.Read(ref _bytesSentTotal);
        long recv = Interlocked.Read(ref _bytesRecvTotal);

        long prevSent = Interlocked.Exchange(ref _prevBytesSent, sent);
        long prevRecv = Interlocked.Exchange(ref _prevBytesRecv, recv);

        return ((sent - prevSent) / 1024.0 / elapsed, (recv - prevRecv) / 1024.0 / elapsed);
    }

    private ushort NextUdpSeq() => unchecked((ushort)Interlocked.Increment(ref _udpSendSeq));

    private Task SendTcpMessageAsync(MessageType type, PacketFlags flags, byte[] payload)
        => SendTcpRawAsync(PacketFraming.BuildPacket(type, flags, ClientId, 0, payload), CancellationToken.None);

    private async Task SendTcpFragmentedAsync(MessageType type, PacketFlags flags, byte[] payload)
    {
        var packets = PacketFragmenter.Fragment(type, flags, ClientId, 0, payload);
        foreach (var pkt in packets)
            await SendTcpRawAsync(pkt, CancellationToken.None).ConfigureAwait(false);
    }

    private readonly SemaphoreSlim _tcpWriteLock = new(1, 1);

    private async Task SendTcpRawAsync(byte[] packet, CancellationToken ct)
    {
        if (_tcpStream == null || _disposed != 0) return;

        await _tcpWriteLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_tcpStream == null || _disposed != 0) return;
            await _tcpStream.WriteAsync(packet, ct).ConfigureAwait(false);
            Interlocked.Add(ref _bytesSentTotal, packet.Length);
            Interlocked.Increment(ref _tcpPacketsSent);
        }
        catch { }
        finally
        {
            _tcpWriteLock.Release();
        }
    }

    private async Task SendUdpRawAsync(byte[] datagram)
    {
        if (_udpClient == null || _serverUdpEndPoint == null || _disposed != 0) return;
        try
        {
            int sent = await _udpClient.SendAsync(datagram, _serverUdpEndPoint).ConfigureAwait(false);
            Interlocked.Add(ref _bytesSentTotal, sent);
            Interlocked.Increment(ref _udpPacketsSent);
        }
        catch { }
    }

    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            CloseTransportOnly();
            _tcpWriteLock.Dispose();
        }
        return ValueTask.CompletedTask;
    }
}
