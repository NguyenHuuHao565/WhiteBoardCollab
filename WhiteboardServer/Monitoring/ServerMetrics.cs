using System.Diagnostics;

namespace WhiteboardServer.Monitoring;

/// <summary>
/// Thu thập số liệu kết nối, lưu lượng mạng và ghi nhật ký máy chủ.
/// </summary>
public sealed class ServerMetrics : IDisposable
{
    private long _activeConnections;
    private long _totalConnectionsAccepted;
    private long _tcpBytesIn;
    private long _tcpBytesOut;
    private long _udpBytesIn;
    private long _udpBytesOut;
    private long _packetsIn;
    private long _packetsOut;
    private long _strokesCommitted;
    private long _udpDroppedByChaos;

    private long _prevBytesIn;
    private long _prevBytesOut;
    private long _prevSampleTick = Stopwatch.GetTimestamp();

    private readonly Lock _logLock = new();
    private readonly StreamWriter _logWriter;

    public ServerMetrics(string logPath = "server.log")
    {
        _logWriter = new StreamWriter(logPath, append: true) { AutoFlush = true };
    }

    public long ActiveConnections => Interlocked.Read(ref _activeConnections);
    public long TotalConnectionsAccepted => Interlocked.Read(ref _totalConnectionsAccepted);
    public long TcpBytesIn => Interlocked.Read(ref _tcpBytesIn);
    public long TcpBytesOut => Interlocked.Read(ref _tcpBytesOut);
    public long UdpBytesIn => Interlocked.Read(ref _udpBytesIn);
    public long UdpBytesOut => Interlocked.Read(ref _udpBytesOut);
    public long PacketsIn => Interlocked.Read(ref _packetsIn);
    public long PacketsOut => Interlocked.Read(ref _packetsOut);
    public long StrokesCommitted => Interlocked.Read(ref _strokesCommitted);
    public long UdpDroppedByChaos => Interlocked.Read(ref _udpDroppedByChaos);

    public void OnClientConnected()
    {
        Interlocked.Increment(ref _activeConnections);
        Interlocked.Increment(ref _totalConnectionsAccepted);
    }

    public void OnClientDisconnected() => Interlocked.Decrement(ref _activeConnections);

    public void RecordTcpIn(int bytes)
    {
        Interlocked.Add(ref _tcpBytesIn, bytes);
        Interlocked.Increment(ref _packetsIn);
    }

    public void RecordTcpOut(int bytes)
    {
        Interlocked.Add(ref _tcpBytesOut, bytes);
        Interlocked.Increment(ref _packetsOut);
    }

    public void RecordUdpIn(int bytes)
    {
        Interlocked.Add(ref _udpBytesIn, bytes);
        Interlocked.Increment(ref _packetsIn);
    }

    public void RecordUdpOut(int bytes)
    {
        Interlocked.Add(ref _udpBytesOut, bytes);
        Interlocked.Increment(ref _packetsOut);
    }

    public void RecordStrokeCommitted() => Interlocked.Increment(ref _strokesCommitted);

    public void RecordUdpChaosDrop() => Interlocked.Increment(ref _udpDroppedByChaos);

    public (double InKBps, double OutKBps) SampleThroughputKBps()
    {
        long now = Stopwatch.GetTimestamp();
        long prevTick = Interlocked.Exchange(ref _prevSampleTick, now);
        double elapsedSec = Math.Max(0.001, (double)(now - prevTick) / Stopwatch.Frequency);

        long totalIn = TcpBytesIn + UdpBytesIn;
        long totalOut = TcpBytesOut + UdpBytesOut;

        long prevIn = Interlocked.Exchange(ref _prevBytesIn, totalIn);
        long prevOut = Interlocked.Exchange(ref _prevBytesOut, totalOut);

        double inKBps = (totalIn - prevIn) / 1024.0 / elapsedSec;
        double outKBps = (totalOut - prevOut) / 1024.0 / elapsedSec;
        return (inKBps, outKBps);
    }

    public void Log(string message)
    {
        string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}";
        lock (_logLock)
        {
            Console.WriteLine(line);
            _logWriter.WriteLine(line);
        }
    }

    public void Dispose()
    {
        lock (_logLock)
        {
            _logWriter.Dispose();
        }
    }
}
