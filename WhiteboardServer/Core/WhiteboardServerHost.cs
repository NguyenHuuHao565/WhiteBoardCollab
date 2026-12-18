using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using WhiteboardServer.Monitoring;
using WhiteboardServer.Networking;
using WhiteboardShared.Constants;
using WhiteboardShared.Enums;
using WhiteboardShared.Models;
using WhiteboardShared.Protocol;

namespace WhiteboardServer.Core;

/// <summary>
/// Điều phối toàn bộ vòng đời máy chủ: lắng nghe TCP/UDP, heartbeat phát hiện mất kết nối và quản lý phiên.
/// </summary>
public sealed class WhiteboardServerHost : IAsyncDisposable
{
    private static readonly int[] CursorPalette =
    {
        unchecked((int)0xFFE11D48), // Rose
        unchecked((int)0xFF2563EB), // Blue
        unchecked((int)0xFF059669), // Emerald
        unchecked((int)0xFFD97706), // Amber
        unchecked((int)0xFF7C3AED), // Violet
        unchecked((int)0xFF0891B2), // Cyan
        unchecked((int)0xFFDB2777), // Pink
        unchecked((int)0xFF4F46E5), // Indigo
        unchecked((int)0xFF65A30D), // Lime
        unchecked((int)0xFFEA580C), // Orange
        unchecked((int)0xFF0D9488), // Teal
        unchecked((int)0xFF9333EA)  // Purple
    };

    private readonly TcpListener _tcpListener;
    private readonly UdpClient _udpServer;
    private readonly ConcurrentDictionary<ushort, ClientSession> _sessions = new();
    private readonly CancellationTokenSource _cts = new();

    private int _nextClientId;
    private Task? _tcpAcceptTask;
    private Task? _udpTask;
    private Task? _heartbeatTask;
    private Task? _discoveryTask;
    private readonly LanDiscoveryResponder _discoveryResponder;

    public WhiteboardServerHost(
        int tcpPort = ProtocolConstants.DefaultTcpPort,
        int udpPort = ProtocolConstants.DefaultUdpPort)
    {
        TcpPort = tcpPort;
        UdpPort = udpPort;

        Metrics = new ServerMetrics();
        RoomManager = new RoomManager();

        _tcpListener = new TcpListener(IPAddress.Any, tcpPort);
        _udpServer = new UdpClient(udpPort);
        // Tránh lỗi ICMP Port Unreachable làm ngắt vòng lặp nhận UDP trên Windows
        if (OperatingSystem.IsWindows())
        {
            const int SIO_UDP_CONNRESET = -1744830452;
            _udpServer.Client.IOControl((IOControlCode)SIO_UDP_CONNRESET, new byte[] { 0, 0, 0, 0 }, null);
        }

        Broadcaster = new Broadcaster(_udpServer, Metrics);
        Dispatcher = new MessageDispatcher(RoomManager, Broadcaster, Metrics, _sessions, (ushort)udpPort);
        TcpSessionHandler = new TcpSessionHandler(Dispatcher, Metrics, OnSessionDisconnected);
        UdpPacketHandler = new UdpPacketHandler(_udpServer, _sessions, Broadcaster, Metrics);
        _discoveryResponder = new LanDiscoveryResponder(tcpPort, udpPort, RoomManager, Metrics);
    }

    public int TcpPort { get; }
    public int UdpPort { get; }
    public ServerMetrics Metrics { get; }
    public RoomManager RoomManager { get; }
    public Broadcaster Broadcaster { get; }
    public MessageDispatcher Dispatcher { get; }
    public TcpSessionHandler TcpSessionHandler { get; }
    public UdpPacketHandler UdpPacketHandler { get; }

    public void Start()
    {
        _tcpListener.Start();
        _tcpAcceptTask = Task.Run(() => AcceptLoopAsync(_cts.Token));
        _udpTask = Task.Run(() => UdpPacketHandler.RunAsync(_cts.Token));
        _heartbeatTask = Task.Run(() => HeartbeatLoopAsync(_cts.Token));
        _discoveryTask = Task.Run(() => _discoveryResponder.RunAsync(_cts.Token));
        Metrics.Log($"WhiteboardServer đã khởi động trên TCP:{TcpPort}, UDP:{UdpPort}, Discovery UDP:{ProtocolConstants.DefaultDiscoveryPort}.");
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient tcpClient;
            try
            {
                tcpClient = await _tcpListener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (SocketException)
            {
                break;
            }

            tcpClient.NoDelay = true;
            ushort clientId = AllocateClientId();
            uint token = BitConverter.ToUInt32(RandomNumberGenerator.GetBytes(4));
            int color = CursorPalette[clientId % CursorPalette.Length];

            var session = new ClientSession(clientId, token, color, tcpClient);
            _sessions[clientId] = session;
            Metrics.OnClientConnected();

            _ = Task.Run(() => TcpSessionHandler.RunAsync(session, ct));
        }
    }

    private async Task HeartbeatLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(ProtocolConstants.HeartbeatIntervalMs));
        try
        {
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                DateTime nowUtc = DateTime.UtcNow;
                long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                byte[] pingPacket = PacketFraming.BuildPacket(
                    MessageType.Ping, PacketFlags.None, 0, 0,
                    PacketSerializer.SerializePingPong(new PingPongPayload(nowMs)));

                foreach (var session in _sessions.Values)
                {
                    if ((nowUtc - session.LastSeenUtc).TotalMilliseconds > ProtocolConstants.HeartbeatTimeoutMs)
                    {
                        Metrics.Log($"Client #{session.ClientId} ({session.DisplayName}) mất phản hồi quá 15s, ngắt kết nối.");
                        session.RequestClose();
                    }
                    else
                    {
                        session.TryEnqueueTcp(pingPacket);
                    }
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    private void OnSessionDisconnected(ClientSession session)
    {
        if (_sessions.TryRemove(session.ClientId, out _))
        {
            Metrics.OnClientDisconnected();
            if (session.IsHelloCompleted)
                Metrics.Log($"Client #{session.ClientId} ({session.DisplayName}) đã ngắt kết nối.");
        }
    }

    private ushort AllocateClientId()
    {
        while (true)
        {
            int next = Interlocked.Increment(ref _nextClientId);
            ushort candidate = (ushort)(next & 0xFFFF);
            if (candidate == 0)
                continue;
            if (!_sessions.ContainsKey(candidate))
                return candidate;
        }
    }

    public async Task StopAsync()
    {
        _cts.Cancel();
        try { _tcpListener.Stop(); } catch { }
        try { _udpServer.Close(); } catch { }
        _discoveryResponder.Dispose();

        foreach (var session in _sessions.Values)
            session.RequestClose();

        var tasks = new List<Task>();
        if (_tcpAcceptTask != null) tasks.Add(_tcpAcceptTask);
        if (_udpTask != null) tasks.Add(_udpTask);
        if (_heartbeatTask != null) tasks.Add(_heartbeatTask);
        if (_discoveryTask != null) tasks.Add(_discoveryTask);

        try { await Task.WhenAll(tasks).ConfigureAwait(false); } catch { }
        Metrics.Log("WhiteboardServer đã dừng.");
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        _cts.Dispose();
        Metrics.Dispose();
    }
}
