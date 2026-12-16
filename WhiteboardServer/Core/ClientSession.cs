using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using WhiteboardShared.Enums;
using WhiteboardShared.Models;
using WhiteboardShared.Protocol;

namespace WhiteboardServer.Core;

/// <summary>
/// Đại diện cho một phiên kết nối client trên máy chủ, sở hữu hàng đợi gửi TCP riêng (Channel)
/// để tránh một client chậm làm chặn quá trình broadcast của cả phòng.
/// </summary>
public sealed class ClientSession : IAsyncDisposable
{
    private readonly Channel<ReadOnlyMemory<byte>> _tcpSendQueue;
    private readonly Lock _enqueueLock = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly object _rateLock = new();

    private long _udpWindowStartMs;
    private int _udpWindowCount;
    private long _tcpCommitWindowStartMs;
    private int _tcpCommitWindowCount;

    private ushort _lastUdpSequence;
    private bool _hasUdpSequence;
    private int _disposed;

    public ClientSession(ushort clientId, uint sessionToken, int cursorColor, TcpClient tcpClient)
    {
        ClientId = clientId;
        SessionToken = sessionToken;
        CursorColor = cursorColor;
        TcpClient = tcpClient;
        TcpStream = tcpClient.GetStream();
        LastSeenUtc = DateTime.UtcNow;

        _tcpSendQueue = Channel.CreateBounded<ReadOnlyMemory<byte>>(new BoundedChannelOptions(4096)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.DropWrite
        });
    }

    public ushort ClientId { get; }
    public uint SessionToken { get; }
    public int CursorColor { get; }
    public TcpClient TcpClient { get; }
    public NetworkStream TcpStream { get; }
    public CancellationToken SessionTokenCt => _cts.Token;

    public string DisplayName { get; set; } = string.Empty;
    public Role Role { get; set; } = Role.Student;
    public bool CanDraw { get; set; }
    public bool IsHandRaised { get; set; }
    public bool IsHelloCompleted { get; set; }

    public Room? CurrentRoom { get; set; }
    public IPEndPoint? UdpEndPoint { get; set; }
    public DateTime JoinedAtUtc { get; set; }
    public DateTime LastSeenUtc { get; set; }

    public bool TryEnqueueTcp(byte[] packet)
    {
        if (_disposed != 0) return false;
        lock (_enqueueLock)
        {
            return _tcpSendQueue.Writer.TryWrite(packet);
        }
    }

    public bool TryEnqueueTcpPackets(IReadOnlyList<byte[]> packets)
    {
        if (_disposed != 0) return false;
        lock (_enqueueLock)
        {
            foreach (var packet in packets)
            {
                if (!_tcpSendQueue.Writer.TryWrite(packet))
                    return false;
            }
            return true;
        }
    }

    public async Task RunSendLoopAsync(Action<int> onBytesSent)
    {
        try
        {
            await foreach (var data in _tcpSendQueue.Reader.ReadAllAsync(_cts.Token).ConfigureAwait(false))
            {
                await TcpStream.WriteAsync(data, _cts.Token).ConfigureAwait(false);
                onBytesSent(data.Length);
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }
        catch (SocketException) { }
        catch (ObjectDisposedException) { }
    }

    public bool AcceptUdpSequence(ushort sequence)
    {
        lock (_rateLock)
        {
            if (!_hasUdpSequence)
            {
                _hasUdpSequence = true;
                _lastUdpSequence = sequence;
                return true;
            }

            if (SequenceHelper.IsNewer(sequence, _lastUdpSequence))
            {
                _lastUdpSequence = sequence;
                return true;
            }

            return false;
        }
    }

    public bool AllowUdpPacket(int maxPerSecond = 200)
    {
        long now = Environment.TickCount64;
        lock (_rateLock)
        {
            if (now - _udpWindowStartMs >= 1000)
            {
                _udpWindowStartMs = now;
                _udpWindowCount = 0;
            }
            return ++_udpWindowCount <= maxPerSecond;
        }
    }

    public bool AllowTcpCommit(int maxPerSecond = 50)
    {
        long now = Environment.TickCount64;
        lock (_rateLock)
        {
            if (now - _tcpCommitWindowStartMs >= 1000)
            {
                _tcpCommitWindowStartMs = now;
                _tcpCommitWindowCount = 0;
            }
            return ++_tcpCommitWindowCount <= maxPerSecond;
        }
    }

    public ParticipantInfo ToParticipantInfo() => new()
    {
        ClientId = ClientId,
        DisplayName = DisplayName,
        Role = Role,
        CursorColor = CursorColor,
        CanDraw = CanDraw,
        IsHandRaised = IsHandRaised
    };

    public void RequestClose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _tcpSendQueue.Writer.TryComplete();
            _cts.Cancel();
            try { TcpClient.Close(); } catch { }
        }
    }

    public ValueTask DisposeAsync()
    {
        RequestClose();
        _cts.Dispose();
        return ValueTask.CompletedTask;
    }
}
