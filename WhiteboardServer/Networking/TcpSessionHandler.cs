using WhiteboardServer.Core;
using WhiteboardServer.Monitoring;
using WhiteboardShared.Constants;
using WhiteboardShared.Protocol;

namespace WhiteboardServer.Networking;

/// <summary>
/// Vòng lặp đọc/ghi bất đồng bộ cho một phiên kết nối TCP của client, hỗ trợ ghép mảnh gói tin.
/// </summary>
public sealed class TcpSessionHandler
{
    private readonly MessageDispatcher _dispatcher;
    private readonly ServerMetrics _metrics;
    private readonly Action<ClientSession> _onDisconnected;

    public TcpSessionHandler(
        MessageDispatcher dispatcher,
        ServerMetrics metrics,
        Action<ClientSession> onDisconnected)
    {
        _dispatcher = dispatcher;
        _metrics = metrics;
        _onDisconnected = onDisconnected;
    }

    public async Task RunAsync(ClientSession session, CancellationToken serverCt)
    {
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(serverCt, session.SessionTokenCt);
        CancellationToken ct = linkedCts.Token;

        Task sendTask = session.RunSendLoopAsync(bytes => _metrics.RecordTcpOut(bytes));
        var reassembler = new PacketReassembler();

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var packet = await PacketFraming.ReadPacketAsync(session.TcpStream, ct).ConfigureAwait(false);
                if (packet == null)
                    break;

                var (header, payload) = packet.Value;
                _metrics.RecordTcpIn(ProtocolConstants.HeaderSize + payload.Length);

                if (reassembler.TryProcess(header, payload, out var fullHeader, out var fullPayload))
                {
                    _dispatcher.DispatchTcp(session, fullHeader, fullPayload);
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }
        catch (Exception ex)
        {
            _metrics.Log($"Lỗi phiên TCP #{session.ClientId}: {ex.Message}");
        }
        finally
        {
            reassembler.Clear();
            _dispatcher.HandleLeaveRoom(session);
            _onDisconnected(session);
            await session.DisposeAsync().ConfigureAwait(false);
            try { await sendTask.ConfigureAwait(false); } catch { }
        }
    }
}
