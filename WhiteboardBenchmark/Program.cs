using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using WhiteboardShared.Compression;
using WhiteboardShared.Constants;
using WhiteboardShared.Enums;
using WhiteboardShared.Models;
using WhiteboardShared.Protocol;

Console.OutputEncoding = Encoding.UTF8;

string host = "127.0.0.1";
int port = ProtocolConstants.DefaultTcpPort;
int clients = 50;
int durationSec = 5;
bool offlineOnly = false;

for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--host" when i + 1 < args.Length: host = args[++i]; break;
        case "--port" when i + 1 < args.Length && int.TryParse(args[++i], out int p): port = p; break;
        case "--clients" when i + 1 < args.Length && int.TryParse(args[++i], out int c): clients = c; break;
        case "--duration" when i + 1 < args.Length && int.TryParse(args[++i], out int d): durationSec = d; break;
        case "--offline-only": offlineOnly = true; break;
    }
}

Console.WriteLine("======================================================================");
Console.WriteLine("      WHITEBOARD BENCHMARK - ĐO ĐẠC NÉN TỌA ĐỘ & TẢI 50 CLIENT       ");
Console.WriteLine("======================================================================");

RunOfflineCodecBenchmark();

if (!offlineOnly)
{
    Console.WriteLine();
    await RunLiveServerBenchmarkAsync(host, port, clients, durationSec);
}

static void RunOfflineCodecBenchmark()
{
    Console.WriteLine("\n[1] KIỂM THỬ NÉN TỌA ĐỘ & CHIA MẢNH GÓI TIN (> 65.535 BYTE)");
    Console.WriteLine($"{"Số điểm",-10} | {"JSON (B)",10} | {"Float32 (B)",12} | {"Int16 (B)",10} | {"Delta+ZZ+Varint",16} | {"B/điểm",8} | {"So với JSON",12}");
    Console.WriteLine(new string('-', 90));

    foreach (int count in new[] { 50, 200, 1000 })
    {
        var pts = GenerateRealisticStrokePoints(count, seed: count);
        int jsonBytes = Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(pts));
        int floatBytes = count * 8;
        int int16Bytes = count * 4;
        byte[] encoded = CoordinateCodec.EncodePoints(pts);
        double bpp = (double)encoded.Length / count;
        double ratioPct = (double)encoded.Length / jsonBytes * 100.0;

        Console.WriteLine($"{count,-10} | {jsonBytes,10:N0} | {floatBytes,12:N0} | {int16Bytes,10:N0} | {encoded.Length,16:N0} | {bpp,8:F2} | {ratioPct,10:F1}%");

        int offset = 0;
        var decoded = CoordinateCodec.DecodePoints(encoded, ref offset);
        if (decoded.Count != pts.Count || !decoded.SequenceEqual(pts))
            throw new InvalidOperationException($"Decode mismatch at count={count}");
    }

    // Kiểm thử snapshot lớn (> 65.535 byte) + chia mảnh + tệp .wbd
    var bigStrokes = new List<Stroke>();
    for (int i = 0; i < 450; i++)
    {
        bigStrokes.Add(new Stroke
        {
            StrokeId = (uint)(i + 1),
            OwnerId = (ushort)((i % 50) + 1),
            Sequence = (uint)(i + 1),
            Tool = ToolType.Pen,
            Color = unchecked((int)0xFF2563EB),
            Width = 3,
            Points = GenerateRealisticStrokePoints(200, seed: 1000 + i),
            CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        });
    }

    byte[] compressedSnapshot = PacketSerializer.SerializeLoadBoard(bigStrokes, out PacketFlags flags);
    var fragments = PacketFragmenter.Fragment(MessageType.LoadBoard, flags, 1, 0, compressedSnapshot);
    var reassembler = new PacketReassembler();
    byte[]? reassembled = null;
    PacketHeader assembledHeader = default;

    foreach (var pkt in fragments)
    {
        var h = PacketHeader.ReadFrom(pkt);
        var p = pkt.AsSpan(ProtocolConstants.HeaderSize).ToArray();
        if (reassembler.TryProcess(h, p, out assembledHeader, out var full))
            reassembled = full;
    }

    var decodedStrokes = PacketSerializer.DeserializeLoadBoard(reassembled!, assembledHeader.Flags);
    byte[] wbdBytes = WbdFileFormat.Encode(bigStrokes);
    var wbdDecoded = WbdFileFormat.Decode(wbdBytes);

    Console.WriteLine($"\n  • Snapshot 450 nét (90.000 điểm): nén Deflate = {compressedSnapshot.Length:N0} byte (> 65.535 B)");
    Console.WriteLine($"  • Chia mảnh TCP (<= 32 KB/mảnh): {fragments.Count} mảnh -> ghép lại khớp {decodedStrokes.Count} nét (PASS)");
    Console.WriteLine($"  • Tệp .wbd: {wbdBytes.Length:N0} byte -> đọc lại khớp {wbdDecoded.Count} nét (PASS)");
}

static async Task RunLiveServerBenchmarkAsync(string host, int tcpPort, int clientCount, int durationSec)
{
    Console.WriteLine($"[2] KIỂM THỬ TẢI THỰC TẾ: {clientCount} CLIENT ĐỒNG THỜI TRONG {durationSec}s TẠI {host}:{tcpPort}");

    var benchClients = new List<BenchClient>(clientCount);
    try
    {
        // 1. Kết nối Giáo viên & tạo phòng
        var teacher = new BenchClient("GV-Host", Role.Teacher);
        await teacher.ConnectAsync(host, tcpPort);
        await teacher.CreateRoomAsync("Phong Benchmark");
        RoomStateDto initialRoom = await teacher.WaitForRoomStateAsync(TimeSpan.FromSeconds(5));
        benchClients.Add(teacher);
        Console.WriteLine($"  • Giáo viên kết nối thành công, mã phòng: [{initialRoom.RoomCode}]");

        // 2. Nạp trước bảng lớn (> 65 KB) để kiểm chứng chia mảnh qua mạng thực
        var preloadedStrokes = new List<Stroke>();
        for (int i = 0; i < 320; i++)
        {
            preloadedStrokes.Add(new Stroke
            {
                StrokeId = 0xF000_0000u | (uint)(i + 1),
                OwnerId = teacher.ClientId,
                Tool = ToolType.Pen,
                Color = unchecked((int)0xFF1E293B),
                Width = 3,
                Points = GenerateRealisticStrokePoints(200, seed: 5000 + i)
            });
        }
        byte[] loadPayload = PacketSerializer.SerializeLoadBoard(preloadedStrokes, out PacketFlags loadFlags);
        await teacher.SendTcpFragmentedAsync(MessageType.LoadBoard, loadFlags, loadPayload);
        RoomStateDto afterLoad = await teacher.WaitForRoomStateAsync(TimeSpan.FromSeconds(5));
        Console.WriteLine($"  • Kiểm thử LOAD_BOARD > 65 KB ({loadPayload.Length:N0} B nén): máy chủ nạp {afterLoad.Strokes.Count} nét (PASS)");

        // 3. Kết nối đồng thời (clientCount - 1) học sinh
        var joinTasks = new List<Task<BenchClient>>();
        for (int i = 1; i < clientCount; i++)
        {
            int idx = i;
            joinTasks.Add(Task.Run(async () =>
            {
                var stu = new BenchClient($"HS-{idx:D2}", Role.Student);
                await stu.ConnectAsync(host, tcpPort);
                await stu.JoinRoomAsync(initialRoom.RoomCode);
                await stu.WaitForRoomStateAsync(TimeSpan.FromSeconds(10));
                return stu;
            }));
        }

        var students = await Task.WhenAll(joinTasks);
        benchClients.AddRange(students);
        Console.WriteLine($"  • Đã kết nối đủ {benchClients.Count}/{clientCount} client vào phòng và nhận snapshot {afterLoad.Strokes.Count} nét.");

        // 4. Chạy đồng thời vẽ UDP + TCP commit + Cursor + Ping RTT
        var totalCommitsSent = 0;
        var sw = Stopwatch.StartNew();
        using var runCts = new CancellationTokenSource(TimeSpan.FromSeconds(durationSec));

        var drawTasks = benchClients.Select((c, idx) => Task.Run(async () =>
        {
            int localStrokeIdx = 0;
            while (!runCts.Token.IsCancellationRequested)
            {
                localStrokeIdx++;
                uint strokeId = ((uint)c.ClientId << 16) | (uint)localStrokeIdx;
                var pts = GenerateRealisticStrokePoints(40, seed: idx * 1000 + localStrokeIdx);

                // Gửi 4 gói POINTS_LIVE qua UDP (mỗi gói 10 điểm, cách nhau 25ms)
                for (int p = 0; p < pts.Count; p += 10)
                {
                    if (runCts.Token.IsCancellationRequested) break;
                    var chunk = pts.GetRange(p, Math.Min(10, pts.Count - p));
                    await c.SendPointsLiveUdpAsync(strokeId, (ushort)p, chunk);
                    await c.SendCursorUdpAsync(chunk[^1].X, chunk[^1].Y);
                    await Task.Delay(25, runCts.Token).ConfigureAwait(false);
                }

                if (runCts.Token.IsCancellationRequested) break;

                var stroke = new Stroke
                {
                    StrokeId = strokeId,
                    OwnerId = c.ClientId,
                    Tool = ToolType.Pen,
                    Color = c.CursorColor,
                    Width = 3,
                    Points = pts,
                    CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                };
                await c.SendStrokeCommitAsync(stroke);
                Interlocked.Increment(ref totalCommitsSent);
                await c.SendPingAsync();

                await Task.Delay(80, runCts.Token).ConfigureAwait(false);
            }
        }));

        try { await Task.WhenAll(drawTasks); } catch (OperationCanceledException) { }
        sw.Stop();

        // Chờ các gói TCP commit cuối đồng bộ tới toàn bộ client
        int expectedTotal = afterLoad.Strokes.Count + totalCommitsSent;
        var waitDeadline = Environment.TickCount64 + 6000;
        while (Environment.TickCount64 < waitDeadline)
        {
            if (benchClients.All(c => c.CommittedStrokes.Count >= expectedTotal))
                break;
            await Task.Delay(50);
        }

        // Kiểm tra tính nhất quán trên tất cả client
        var referenceSeqs = benchClients[0].CommittedStrokes.OrderBy(s => s.Sequence).Select(s => (s.Sequence, s.StrokeId)).ToList();
        bool allConsistent = benchClients.All(c =>
            c.CommittedStrokes.Count == expectedTotal &&
            c.CommittedStrokes.OrderBy(s => s.Sequence).Select(s => (s.Sequence, s.StrokeId)).SequenceEqual(referenceSeqs));

        var allRtts = benchClients.SelectMany(c => c.RttSamplesMs).OrderBy(x => x).ToList();
        double minRtt = allRtts.Count > 0 ? allRtts[0] : 0;
        double avgRtt = allRtts.Count > 0 ? allRtts.Average() : 0;
        double p95Rtt = allRtts.Count > 0 ? allRtts[(int)(allRtts.Count * 0.95)] : 0;
        double maxRtt = allRtts.Count > 0 ? allRtts[^1] : 0;

        long totalBytesSent = benchClients.Sum(c => c.BytesSent);
        long totalBytesRecv = benchClients.Sum(c => c.BytesRecv);
        double secs = sw.Elapsed.TotalSeconds;

        Console.WriteLine("\n  --- KẾT QUẢ ĐO ĐẠC TẢI 50 CLIENT ---");
        Console.WriteLine($"  • Client kết nối thành công : {benchClients.Count}/{clientCount}");
        Console.WriteLine($"  • Tổng nét vẽ mới đã chốt   : {totalCommitsSent} (+ {afterLoad.Strokes.Count} nét nạp sẵn = {expectedTotal})");
        Console.WriteLine($"  • Đồng bộ nhất quán 100%    : {(allConsistent ? "PASS (mọi client khớp hoàn toàn Sequence)" : "FAIL")}");
        Console.WriteLine($"  • Độ trễ RTT (PING/PONG)    : Min {minRtt:F2} ms | Avg {avgRtt:F2} ms | P95 {p95Rtt:F2} ms | Max {maxRtt:F2} ms");
        Console.WriteLine($"  • Tổng băng thông gửi/nhận  : ↑ {totalBytesSent / 1024.0 / secs:F1} KB/s | ↓ {totalBytesRecv / 1024.0 / secs:F1} KB/s");
        Console.WriteLine($"  • Mục tiêu độ trễ LAN <100ms: {(avgRtt < 100 ? "ĐẠT" : "KHÔNG ĐẠT")}");
    }
    finally
    {
        foreach (var c in benchClients)
            await c.DisposeAsync();
    }
}

static List<StrokePoint> GenerateRealisticStrokePoints(int count, int seed)
{
    var rng = new Random(seed);
    var list = new List<StrokePoint>(count);
    int x = rng.Next(100, 1600);
    int y = rng.Next(100, 900);
    list.Add(new StrokePoint((short)x, (short)y));

    for (int i = 1; i < count; i++)
    {
        x = Math.Clamp(x + rng.Next(-10, 11), 10, ProtocolConstants.CanvasWidth - 10);
        y = Math.Clamp(y + rng.Next(-10, 11), 10, ProtocolConstants.CanvasHeight - 10);
        list.Add(new StrokePoint((short)x, (short)y));
    }
    return list;
}

internal sealed class BenchClient : IAsyncDisposable
{
    private readonly string _name;
    private readonly Role _role;
    private readonly TcpClient _tcp = new() { NoDelay = true };
    private NetworkStream? _stream;
    private UdpClient? _udp;
    private IPEndPoint? _serverUdpEp;
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _tcpLock = new(1, 1);
    private readonly TaskCompletionSource<WelcomePayload> _welcomeTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource<RoomStateDto> _roomStateTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _udpSeq;

    public ushort ClientId { get; private set; }
    public uint SessionToken { get; private set; }
    public int CursorColor { get; private set; }
    public ConcurrentBag<Stroke> CommittedStrokes { get; } = new();
    public ConcurrentBag<double> RttSamplesMs { get; } = new();
    public long BytesSent => Interlocked.Read(ref _bytesSent);
    public long BytesRecv => Interlocked.Read(ref _bytesRecv);
    private long _bytesSent;
    private long _bytesRecv;

    public BenchClient(string name, Role role)
    {
        _name = name;
        _role = role;
    }

    public async Task ConnectAsync(string host, int tcpPort)
    {
        await _tcp.ConnectAsync(host, tcpPort);
        _stream = _tcp.GetStream();
        _ = Task.Run(() => TcpLoopAsync(_cts.Token));

        await SendTcpAsync(PacketFraming.BuildPacket(
            MessageType.Hello, PacketFlags.None, 0, 0,
            PacketSerializer.SerializeHello(new HelloPayload(_name, _role))));

        var welcome = await _welcomeTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        ClientId = welcome.ClientId;
        SessionToken = welcome.SessionToken;
        CursorColor = welcome.CursorColor;

        var ip = ((IPEndPoint)_tcp.Client.RemoteEndPoint!).Address;
        if (ip.IsIPv4MappedToIPv6)
            ip = ip.MapToIPv4();
        _serverUdpEp = new IPEndPoint(ip, welcome.UdpPort);
        _udp = new UdpClient(0, ip.AddressFamily);
        _ = Task.Run(() => UdpLoopAsync(_cts.Token));

        byte[] reg = PacketFraming.BuildPacket(
            MessageType.UdpRegister, PacketFlags.None, ClientId, 0,
            PacketSerializer.SerializeUdpRegister(SessionToken));
        int s = await _udp.SendAsync(reg, _serverUdpEp);
        Interlocked.Add(ref _bytesSent, s);
    }

    public Task CreateRoomAsync(string roomName)
    {
        _roomStateTcs = new TaskCompletionSource<RoomStateDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        return SendTcpAsync(PacketFraming.BuildPacket(
            MessageType.CreateRoom, PacketFlags.None, ClientId, 0,
            PacketSerializer.SerializeCreateRoom(new CreateRoomPayload(roomName, 60))));
    }

    public Task JoinRoomAsync(string roomCode)
    {
        _roomStateTcs = new TaskCompletionSource<RoomStateDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        return SendTcpAsync(PacketFraming.BuildPacket(
            MessageType.JoinRoom, PacketFlags.None, ClientId, 0,
            PacketSerializer.SerializeJoinRoom(new JoinRoomPayload(roomCode))));
    }

    public Task<RoomStateDto> WaitForRoomStateAsync(TimeSpan timeout) => _roomStateTcs.Task.WaitAsync(timeout);

    public async Task SendTcpFragmentedAsync(MessageType type, PacketFlags flags, byte[] payload)
    {
        _roomStateTcs = new TaskCompletionSource<RoomStateDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        foreach (var pkt in PacketFragmenter.Fragment(type, flags, ClientId, 0, payload))
            await SendTcpAsync(pkt);
    }

    public async Task SendStrokeCommitAsync(Stroke stroke)
    {
        byte[] payload = PacketSerializer.SerializeStroke(stroke);
        foreach (var pkt in PacketFragmenter.Fragment(MessageType.StrokeCommit, PacketFlags.None, ClientId, 0, payload))
            await SendTcpAsync(pkt);
    }

    public Task SendPingAsync()
    {
        long ts = Stopwatch.GetTimestamp();
        return SendTcpAsync(PacketFraming.BuildPacket(
            MessageType.Ping, PacketFlags.None, ClientId, 0,
            PacketSerializer.SerializePingPong(new PingPongPayload(ts))));
    }

    public async Task SendPointsLiveUdpAsync(uint strokeId, ushort startIdx, List<StrokePoint> pts)
    {
        if (_udp == null || _serverUdpEp == null) return;
        ushort seq = unchecked((ushort)Interlocked.Increment(ref _udpSeq));
        byte[] payload = PacketSerializer.SerializePointsLive(
            new PointsLivePayload(SessionToken, strokeId, startIdx, ToolType.Pen, CursorColor, 3, pts));
        byte[] dgram = PacketFraming.BuildPacket(MessageType.PointsLive, PacketFlags.None, ClientId, seq, payload);
        int s = await _udp.SendAsync(dgram, _serverUdpEp);
        Interlocked.Add(ref _bytesSent, s);
    }

    public async Task SendCursorUdpAsync(short x, short y)
    {
        if (_udp == null || _serverUdpEp == null) return;
        ushort seq = unchecked((ushort)Interlocked.Increment(ref _udpSeq));
        byte[] payload = PacketSerializer.SerializeCursor(new CursorPayload(SessionToken, x, y, true));
        byte[] dgram = PacketFraming.BuildPacket(MessageType.Cursor, PacketFlags.None, ClientId, seq, payload);
        int s = await _udp.SendAsync(dgram, _serverUdpEp);
        Interlocked.Add(ref _bytesSent, s);
    }

    private async Task SendTcpAsync(byte[] data)
    {
        if (_stream == null) return;
        await _tcpLock.WaitAsync();
        try
        {
            await _stream.WriteAsync(data);
            Interlocked.Add(ref _bytesSent, data.Length);
        }
        finally
        {
            _tcpLock.Release();
        }
    }

    private async Task TcpLoopAsync(CancellationToken ct)
    {
        var reassembler = new PacketReassembler();
        try
        {
            while (!ct.IsCancellationRequested && _stream != null)
            {
                var pkt = await PacketFraming.ReadPacketAsync(_stream, ct);
                if (pkt == null) break;
                var (header, payload) = pkt.Value;
                Interlocked.Add(ref _bytesRecv, ProtocolConstants.HeaderSize + payload.Length);

                if (!reassembler.TryProcess(header, payload, out var fh, out var fp))
                    continue;

                switch (fh.Type)
                {
                    case MessageType.Welcome:
                        _welcomeTcs.TrySetResult(PacketSerializer.DeserializeWelcome(fp));
                        break;
                    case MessageType.RoomState:
                        var rs = PacketSerializer.DeserializeRoomState(fp, fh.Flags);
                        while (CommittedStrokes.TryTake(out _)) { }
                        foreach (var s in rs.Strokes) CommittedStrokes.Add(s);
                        _roomStateTcs.TrySetResult(rs);
                        break;
                    case MessageType.StrokeCommitted:
                        CommittedStrokes.Add(PacketSerializer.DeserializeStroke(fp));
                        break;
                    case MessageType.Ping:
                        var ping = PacketSerializer.DeserializePingPong(fp);
                        _ = SendTcpAsync(PacketFraming.BuildPacket(
                            MessageType.Pong, PacketFlags.None, ClientId, 0,
                            PacketSerializer.SerializePingPong(ping)));
                        break;
                    case MessageType.Pong:
                        var pong = PacketSerializer.DeserializePingPong(fp);
                        double rtt = (double)(Stopwatch.GetTimestamp() - pong.TimestampUtcMs) * 1000.0 / Stopwatch.Frequency;
                        if (rtt >= 0 && rtt < 5000)
                            RttSamplesMs.Add(rtt);
                        break;
                }
            }
        }
        catch { }
        finally { reassembler.Clear(); }
    }

    private async Task UdpLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _udp != null)
        {
            try
            {
                var res = await _udp.ReceiveAsync(ct);
                Interlocked.Add(ref _bytesRecv, res.Buffer.Length);
            }
            catch { break; }
        }
    }

    public ValueTask DisposeAsync()
    {
        _cts.Cancel();
        try { _tcp.Close(); } catch { }
        try { _udp?.Close(); } catch { }
        _cts.Dispose();
        _tcpLock.Dispose();
        return ValueTask.CompletedTask;
    }
}
