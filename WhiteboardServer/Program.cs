using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using WhiteboardServer.Core;
using WhiteboardShared.Constants;

int tcpPort = ProtocolConstants.DefaultTcpPort;
int udpPort = ProtocolConstants.DefaultUdpPort;
bool nonInteractive = false;

for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--tcp" && i + 1 < args.Length && int.TryParse(args[++i], out int tp))
        tcpPort = tp;
    else if (args[i] == "--udp" && i + 1 < args.Length && int.TryParse(args[++i], out int up))
        udpPort = up;
    else if (args[i] == "--daemon")
        nonInteractive = true;
}

Console.OutputEncoding = System.Text.Encoding.UTF8;
await using var host = new WhiteboardServerHost(tcpPort, udpPort);
host.Start();

PrintBanner(tcpPort, udpPort);

using var shutdownCts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    shutdownCts.Cancel();
};

if (nonInteractive)
{
    try { await Task.Delay(Timeout.Infinite, shutdownCts.Token); } catch (OperationCanceledException) { }
}
else
{
    while (!shutdownCts.IsCancellationRequested)
    {
        string? line = await Task.Run(() => Console.ReadLine(), shutdownCts.Token).ConfigureAwait(false);
        if (line == null)
        {
            try { await Task.Delay(Timeout.Infinite, shutdownCts.Token); } catch (OperationCanceledException) { }
            break;
        }

        string cmd = line.Trim().ToLowerInvariant();
        if (cmd is "quit" or "exit" or "stop")
            break;

        if (cmd == "stats")
            PrintStats(host);
        else if (cmd == "rooms")
            PrintRooms(host);
        else if (cmd.StartsWith("chaos"))
            HandleChaosCommand(host, cmd);
        else if (cmd == "help")
            Console.WriteLine("Lệnh hỗ trợ: stats | rooms | chaos <loss%> <delayMs> | chaos off | quit");
    }
}

await host.StopAsync();

static void PrintBanner(int tcpPort, int udpPort)
{
    Console.WriteLine("============================================================");
    Console.WriteLine("   MÁY CHỦ BẢNG TRẮNG CỘNG TÁC THỜI GIAN THỰC (.NET 9)     ");
    Console.WriteLine("============================================================");
    Console.WriteLine($"  TCP Port : {tcpPort}  |  UDP Port : {udpPort}  |  LAN Discovery : {ProtocolConstants.DefaultDiscoveryPort}");
    Console.WriteLine("  Địa chỉ IP LAN khả dụng:");

    foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
    {
        if (ni.OperationalStatus != OperationalStatus.Up ||
            ni.NetworkInterfaceType == NetworkInterfaceType.Loopback)
            continue;

        foreach (var ua in ni.GetIPProperties().UnicastAddresses)
        {
            if (ua.Address.AddressFamily == AddressFamily.InterNetwork)
                Console.WriteLine($"   - {ua.Address} ({ni.Name})");
        }
    }
    Console.WriteLine("   - 127.0.0.1 (Loopback)");
    Console.WriteLine("  Nhập lệnh: stats | rooms | chaos <loss%> <delayMs> | chaos off | quit");
    Console.WriteLine("============================================================");
}

static void HandleChaosCommand(WhiteboardServerHost host, string cmd)
{
    var parts = cmd.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    if (parts.Length == 2 && parts[1] == "off")
    {
        host.Broadcaster.UdpLossPercent = 0;
        host.Broadcaster.ExtraDelayMs = 0;
        Console.WriteLine("[CHAOS] Đã tắt giả lập mạng xấu (0% mất gói, 0 ms trễ).");
        return;
    }

    if (parts.Length >= 2 && int.TryParse(parts[1], out int loss))
    {
        int delay = parts.Length >= 3 && int.TryParse(parts[2], out int d) ? d : 0;
        host.Broadcaster.UdpLossPercent = loss;
        host.Broadcaster.ExtraDelayMs = delay;
        Console.WriteLine($"[CHAOS] Đã bật giả lập mạng xấu UDP: mất gói {host.Broadcaster.UdpLossPercent}%, trễ thêm {host.Broadcaster.ExtraDelayMs} ms.");
        return;
    }

    Console.WriteLine("Cú pháp: chaos <loss%> [delayMs]  (ví dụ: chaos 35 60) hoặc: chaos off");
}

static void PrintStats(WhiteboardServerHost host)
{
    var m = host.Metrics;
    var (inKBps, outKBps) = m.SampleThroughputKBps();
    Console.WriteLine($"--- THỐNG KÊ MÁY CHỦ ---");
    Console.WriteLine($"  Kết nối hiện tại : {m.ActiveConnections} (Tổng đã nhận: {m.TotalConnectionsAccepted})");
    Console.WriteLine($"  Số phòng hoạt động: {host.RoomManager.Rooms.Count}");
    Console.WriteLine($"  Nét đã chốt      : {m.StrokesCommitted}");
    Console.WriteLine($"  Lưu lượng TCP    : In {m.TcpBytesIn / 1024.0:F1} KB | Out {m.TcpBytesOut / 1024.0:F1} KB");
    Console.WriteLine($"  Lưu lượng UDP    : In {m.UdpBytesIn / 1024.0:F1} KB | Out {m.UdpBytesOut / 1024.0:F1} KB");
    Console.WriteLine($"  Tốc độ hiện tại  : ↓ {inKBps:F2} KB/s | ↑ {outKBps:F2} KB/s");
    Console.WriteLine($"  Giả lập mạng xấu : Mất gói UDP {host.Broadcaster.UdpLossPercent}%, Trễ {host.Broadcaster.ExtraDelayMs} ms (Đã bỏ: {m.UdpDroppedByChaos} gói)");
}

static void PrintRooms(WhiteboardServerHost host)
{
    if (host.RoomManager.Rooms.IsEmpty)
    {
        Console.WriteLine("(Chưa có phòng học nào đang mở)");
        return;
    }

    Console.WriteLine("--- DANH SÁCH PHÒNG HỌC ---");
    foreach (var room in host.RoomManager.Rooms.Values)
    {
        Console.WriteLine($"  [{room.RoomCode}] {room.RoomName} | Thành viên: {room.Members.Count}/{room.MaxMembers} | Nét: {room.StrokeCount} | Khóa vẽ: {room.IsDrawingLocked}");
    }
}
