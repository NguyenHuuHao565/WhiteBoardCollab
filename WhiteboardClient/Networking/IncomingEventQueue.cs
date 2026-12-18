using System.Collections.Concurrent;
using WhiteboardShared.Enums;
using WhiteboardShared.Models;

namespace WhiteboardClient.Networking;

public abstract record NetworkEvent;

public sealed record RoomStateEvent(RoomStateDto State) : NetworkEvent;
public sealed record MemberJoinedEvent(ParticipantInfo Member) : NetworkEvent;
public sealed record MemberLeftEvent(ushort ClientId) : NetworkEvent;
public sealed record PointsLiveEvent(ushort SenderClientId, PointsLivePayload Payload) : NetworkEvent;
public sealed record StrokeCommittedEvent(Stroke Stroke) : NetworkEvent;
public sealed record UndoRedoEvent(ushort SenderClientId, uint StrokeId, bool IsUndo) : NetworkEvent;
public sealed record ClearBoardEvent() : NetworkEvent;
public sealed record CursorEvent(ushort SenderClientId, CursorPayload Payload) : NetworkEvent;
public sealed record SetPermissionEvent(SetPermissionPayload Payload) : NetworkEvent;
public sealed record RaiseHandEvent(RaiseHandPayload Payload) : NetworkEvent;
public sealed record ChatMessageEvent(ChatMessageDto Message) : NetworkEvent;
public sealed record KickedEvent(string Reason) : NetworkEvent;
public sealed record ErrorEvent(ErrorCode Code, string Message) : NetworkEvent;
public sealed record DisconnectedEvent(string Reason) : NetworkEvent;

/// <summary>
/// Hàng đợi an toàn đa luồng chuyển sự kiện mạng từ luồng nền sang luồng giao diện Windows Forms (STA).
/// </summary>
public sealed class IncomingEventQueue
{
    private readonly ConcurrentQueue<NetworkEvent> _queue = new();

    public void Enqueue(NetworkEvent ev) => _queue.Enqueue(ev);

    public bool TryDequeue(out NetworkEvent? ev) => _queue.TryDequeue(out ev);
}
