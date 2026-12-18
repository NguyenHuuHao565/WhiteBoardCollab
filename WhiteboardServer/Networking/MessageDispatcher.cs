using System.Collections.Concurrent;
using WhiteboardServer.Core;
using WhiteboardServer.Monitoring;
using WhiteboardShared.Enums;
using WhiteboardShared.Models;
using WhiteboardShared.Protocol;

namespace WhiteboardServer.Networking;

/// <summary>
/// Bộ điều phối xử lý toàn bộ thông điệp TCP theo đúng quy tắc phân quyền và đồng bộ của phòng học.
/// </summary>
public sealed class MessageDispatcher
{
    private readonly RoomManager _roomManager;
    private readonly Broadcaster _broadcaster;
    private readonly ServerMetrics _metrics;
    private readonly ConcurrentDictionary<ushort, ClientSession> _sessions;
    private readonly ushort _udpPort;

    public MessageDispatcher(
        RoomManager roomManager,
        Broadcaster broadcaster,
        ServerMetrics metrics,
        ConcurrentDictionary<ushort, ClientSession> sessions,
        ushort udpPort)
    {
        _roomManager = roomManager;
        _broadcaster = broadcaster;
        _metrics = metrics;
        _sessions = sessions;
        _udpPort = udpPort;
    }

    public void DispatchTcp(ClientSession session, PacketHeader header, byte[] payload)
    {
        session.LastSeenUtc = DateTime.UtcNow;

        try
        {
            switch (header.Type)
            {
                case MessageType.Hello:
                    HandleHello(session, payload);
                    break;
                case MessageType.CreateRoom:
                    HandleCreateRoom(session, payload);
                    break;
                case MessageType.JoinRoom:
                    HandleJoinRoom(session, payload);
                    break;
                case MessageType.LeaveRoom:
                    HandleLeaveRoom(session);
                    break;
                case MessageType.StrokeCommit:
                    HandleStrokeCommit(session, payload);
                    break;
                case MessageType.Undo:
                    HandleUndoRedo(session, payload, isUndo: true);
                    break;
                case MessageType.Redo:
                    HandleUndoRedo(session, payload, isUndo: false);
                    break;
                case MessageType.ClearBoard:
                    HandleClearBoard(session);
                    break;
                case MessageType.LoadBoard:
                    HandleLoadBoard(session, header.Flags, payload);
                    break;
                case MessageType.SetPermission:
                    HandleSetPermission(session, payload);
                    break;
                case MessageType.RaiseHand:
                    HandleRaiseHand(session, payload);
                    break;
                case MessageType.Kick:
                    HandleKick(session, payload);
                    break;
                case MessageType.ChatMessage:
                    HandleChatMessage(session, payload);
                    break;
                case MessageType.Ping:
                    var ping = PacketSerializer.DeserializePingPong(payload);
                    session.TryEnqueueTcp(PacketFraming.BuildPacket(
                        MessageType.Pong, PacketFlags.None, 0, 0,
                        PacketSerializer.SerializePingPong(ping)));
                    break;
                case MessageType.Pong:
                    // LastSeenUtc đã được cập nhật ở đầu hàm
                    break;
                default:
                    SendError(session, ErrorCode.InvalidPacket, $"Loại thông điệp không hợp lệ: {header.Type}");
                    break;
            }
        }
        catch (Exception ex)
        {
            SendError(session, ErrorCode.InvalidPacket, $"Lỗi xử lý gói tin {header.Type}: {ex.Message}");
        }
    }

    private void HandleHello(ClientSession session, byte[] payload)
    {
        var hello = PacketSerializer.DeserializeHello(payload);
        string name = string.IsNullOrWhiteSpace(hello.DisplayName)
            ? $"User-{session.ClientId}"
            : hello.DisplayName.Trim();

        if (name.Length > 50)
            name = name[..50];

        session.DisplayName = name;
        session.Role = hello.Role;
        session.CanDraw = hello.Role == Role.Teacher;
        session.IsHelloCompleted = true;

        var welcome = new WelcomePayload(session.ClientId, session.SessionToken, _udpPort, session.CursorColor);
        session.TryEnqueueTcp(PacketFraming.BuildPacket(
            MessageType.Welcome, PacketFlags.None, 0, 0,
            PacketSerializer.SerializeWelcome(welcome)));

        _metrics.Log($"Client #{session.ClientId} ({session.DisplayName}, {session.Role}) đã kết nối.");
    }

    private void HandleCreateRoom(ClientSession session, byte[] payload)
    {
        if (!EnsureHello(session)) return;
        if (session.Role != Role.Teacher)
        {
            SendError(session, ErrorCode.HostOnly, "Chỉ giáo viên mới được phép tạo phòng học.");
            return;
        }

        if (session.CurrentRoom != null)
            HandleLeaveRoom(session);

        var req = PacketSerializer.DeserializeCreateRoom(payload);
        Room room = _roomManager.CreateRoom(session, req.RoomName, req.MaxMembers);

        SendRoomState(session, room);
        _metrics.Log($"Phòng [{room.RoomCode}] \"{room.RoomName}\" được tạo bởi #{session.ClientId} ({session.DisplayName}).");
    }

    private void HandleJoinRoom(ClientSession session, byte[] payload)
    {
        if (!EnsureHello(session)) return;

        if (session.CurrentRoom != null)
            HandleLeaveRoom(session);

        var req = PacketSerializer.DeserializeJoinRoom(payload);
        if (!_roomManager.TryJoinRoom(req.RoomCode, session, out Room? room, out ErrorCode error) || room == null)
        {
            string msg = error == ErrorCode.RoomFull
                ? "Phòng học đã đủ số thành viên tối đa."
                : $"Không tìm thấy phòng có mã \"{req.RoomCode}\".";
            SendError(session, error, msg);
            return;
        }

        SendRoomState(session, room);

        byte[] joinedBytes = PacketFraming.BuildPacket(
            MessageType.MemberJoined, PacketFlags.None, session.ClientId, 0,
            PacketSerializer.SerializeParticipantInfo(session.ToParticipantInfo()));
        _broadcaster.BroadcastTcp(room, joinedBytes, excludeClientId: session.ClientId);

        _metrics.Log($"Client #{session.ClientId} ({session.DisplayName}) tham gia phòng [{room.RoomCode}] (tổng {room.Members.Count}).");
    }

    public void HandleLeaveRoom(ClientSession session)
    {
        var (room, hostChanged, newHostId) = _roomManager.LeaveRoom(session);
        if (room == null) return;

        if (room.Members.IsEmpty)
        {
            _metrics.Log($"Phòng [{room.RoomCode}] đã đóng vì không còn thành viên.");
            return;
        }

        byte[] leftPacket = PacketFraming.BuildPacket(
            MessageType.MemberLeft, PacketFlags.None, session.ClientId, 0, Array.Empty<byte>());
        _broadcaster.BroadcastTcp(room, leftPacket);

        if (hostChanged)
        {
            BroadcastRoomState(room);
            _metrics.Log($"Phòng [{room.RoomCode}] chuyển quyền chủ phòng sang #{newHostId}.");
        }
    }

    private void HandleStrokeCommit(ClientSession session, byte[] payload)
    {
        Room? room = session.CurrentRoom;
        if (room == null)
        {
            SendError(session, ErrorCode.NotInRoom, "Bạn chưa tham gia phòng nào.");
            return;
        }

        if (!session.CanDraw)
        {
            SendError(session, ErrorCode.NoPermission, "Bạn chưa được cấp quyền vẽ.");
            return;
        }

        if (!session.AllowTcpCommit())
        {
            SendError(session, ErrorCode.RateLimited, "Bạn gửi nét vẽ quá nhanh, vui lòng chậm lại.");
            return;
        }

        Stroke stroke = PacketSerializer.DeserializeStroke(payload);
        if (stroke.Points.Count == 0)
            return;

        stroke.OwnerId = session.ClientId;
        stroke.CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        room.CommitStroke(stroke);
        _metrics.RecordStrokeCommitted();

        byte[] committedPayload = PacketSerializer.SerializeStroke(stroke);
        var packets = PacketFragmenter.Fragment(
            MessageType.StrokeCommitted, PacketFlags.None, session.ClientId, 0, committedPayload);
        _broadcaster.BroadcastTcpFragments(room, packets);
    }

    private void HandleUndoRedo(ClientSession session, byte[] payload, bool isUndo)
    {
        Room? room = session.CurrentRoom;
        if (room == null)
        {
            SendError(session, ErrorCode.NotInRoom, "Bạn chưa tham gia phòng nào.");
            return;
        }

        if (!session.CanDraw)
        {
            SendError(session, ErrorCode.NoPermission, "Bạn chưa được cấp quyền thao tác trên bảng.");
            return;
        }

        var req = PacketSerializer.DeserializeUndoRedo(payload);
        if (!room.TrySetDeleted(session.ClientId, req.StrokeId, deleted: isUndo))
            return;

        byte[] broadcast = PacketFraming.BuildPacket(
            isUndo ? MessageType.Undo : MessageType.Redo,
            PacketFlags.None,
            session.ClientId,
            0,
            PacketSerializer.SerializeUndoRedo(req));
        _broadcaster.BroadcastTcp(room, broadcast);
    }

    private void HandleClearBoard(ClientSession session)
    {
        Room? room = session.CurrentRoom;
        if (room == null) return;

        if (room.HostId != session.ClientId)
        {
            SendError(session, ErrorCode.HostOnly, "Chỉ giáo viên chủ phòng mới được xóa toàn bộ bảng.");
            return;
        }

        room.ClearBoard();
        byte[] packet = PacketFraming.BuildPacket(
            MessageType.ClearBoard, PacketFlags.None, session.ClientId, 0, Array.Empty<byte>());
        _broadcaster.BroadcastTcp(room, packet);
        _metrics.Log($"Phòng [{room.RoomCode}] đã được xóa bảng bởi #{session.ClientId}.");
    }

    private void HandleLoadBoard(ClientSession session, PacketFlags flags, byte[] payload)
    {
        Room? room = session.CurrentRoom;
        if (room == null) return;

        if (room.HostId != session.ClientId)
        {
            SendError(session, ErrorCode.HostOnly, "Chỉ giáo viên chủ phòng mới được nạp tệp bảng vẽ.");
            return;
        }

        List<Stroke> strokes = PacketSerializer.DeserializeLoadBoard(payload, flags);
        room.ReplaceBoard(strokes);
        BroadcastRoomState(room);
        _metrics.Log($"Phòng [{room.RoomCode}] nạp {strokes.Count} nét từ tệp bởi #{session.ClientId}.");
    }

    private void HandleSetPermission(ClientSession session, byte[] payload)
    {
        Room? room = session.CurrentRoom;
        if (room == null) return;

        if (room.HostId != session.ClientId)
        {
            SendError(session, ErrorCode.HostOnly, "Chỉ giáo viên chủ phòng mới được thay đổi quyền vẽ.");
            return;
        }

        var req = PacketSerializer.DeserializeSetPermission(payload);
        if (req.TargetClientId == 0)
        {
            room.SetRoomLock(req.IsRoomLocked);
        }
        else if (room.Members.TryGetValue(req.TargetClientId, out var target))
        {
            target.CanDraw = req.CanDraw;
            if (req.CanDraw)
                target.IsHandRaised = false;
        }
        else
        {
            return;
        }

        byte[] packet = PacketFraming.BuildPacket(
            MessageType.SetPermission, PacketFlags.None, session.ClientId, 0,
            PacketSerializer.SerializeSetPermission(req));
        _broadcaster.BroadcastTcp(room, packet);
    }

    private void HandleRaiseHand(ClientSession session, byte[] payload)
    {
        Room? room = session.CurrentRoom;
        if (room == null) return;

        var req = PacketSerializer.DeserializeRaiseHand(payload);
        session.IsHandRaised = req.IsRaised;

        var sanitized = new RaiseHandPayload(session.ClientId, session.IsHandRaised);
        byte[] packet = PacketFraming.BuildPacket(
            MessageType.RaiseHand, PacketFlags.None, session.ClientId, 0,
            PacketSerializer.SerializeRaiseHand(sanitized));
        _broadcaster.BroadcastTcp(room, packet);
    }

    private void HandleChatMessage(ClientSession session, byte[] payload)
    {
        Room? room = session.CurrentRoom;
        if (room == null)
        {
            SendError(session, ErrorCode.NotInRoom, "Bạn chưa tham gia phòng nào.");
            return;
        }

        var incoming = PacketSerializer.DeserializeChatMessage(payload);
        string content = (incoming.Content ?? string.Empty).Trim();
        if (content.Length == 0)
            return;

        if (content.Length > 500)
            content = content[..500];

        Role effectiveRole = room.HostId == session.ClientId ? Role.Teacher : session.Role;
        var authoritativeMsg = new ChatMessageDto(
            session.ClientId,
            session.DisplayName,
            effectiveRole,
            session.CursorColor,
            content,
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

        room.AddChatMessage(authoritativeMsg);

        byte[] packet = PacketFraming.BuildPacket(
            MessageType.ChatMessage, PacketFlags.None, session.ClientId, 0,
            PacketSerializer.SerializeChatMessage(authoritativeMsg));
        _broadcaster.BroadcastTcp(room, packet);
    }

    private void HandleKick(ClientSession session, byte[] payload)
    {
        Room? room = session.CurrentRoom;
        if (room == null) return;

        if (room.HostId != session.ClientId)
        {
            SendError(session, ErrorCode.HostOnly, "Chỉ giáo viên chủ phòng mới được mời thành viên rời phòng.");
            return;
        }

        var req = PacketSerializer.DeserializeKick(payload);
        if (req.TargetClientId == session.ClientId)
            return;

        if (!room.Members.TryGetValue(req.TargetClientId, out var target))
            return;

        byte[] kickPacket = PacketFraming.BuildPacket(
            MessageType.Kick, PacketFlags.None, session.ClientId, 0,
            PacketSerializer.SerializeKick(req));
        target.TryEnqueueTcp(kickPacket);

        HandleLeaveRoom(target);
        _metrics.Log($"Client #{target.ClientId} ({target.DisplayName}) bị mời rời phòng [{room.RoomCode}] bởi #{session.ClientId}.");

        _ = Task.Run(async () =>
        {
            await Task.Delay(150).ConfigureAwait(false);
            target.RequestClose();
            _sessions.TryRemove(target.ClientId, out _);
        });
    }

    private void SendRoomState(ClientSession target, Room room)
    {
        var dto = room.BuildSnapshotDto();
        byte[] payload = PacketSerializer.SerializeRoomState(dto, out PacketFlags flags);
        var packets = PacketFragmenter.Fragment(MessageType.RoomState, flags, 0, 0, payload);
        target.TryEnqueueTcpPackets(packets);
    }

    private void BroadcastRoomState(Room room)
    {
        var dto = room.BuildSnapshotDto();
        byte[] payload = PacketSerializer.SerializeRoomState(dto, out PacketFlags flags);
        var packets = PacketFragmenter.Fragment(MessageType.RoomState, flags, 0, 0, payload);
        _broadcaster.BroadcastTcpFragments(room, packets);
    }

    private bool EnsureHello(ClientSession session)
    {
        if (session.IsHelloCompleted) return true;
        SendError(session, ErrorCode.InvalidPacket, "Phiên chưa thực hiện bắt tay HELLO.");
        return false;
    }

    private static void SendError(ClientSession session, ErrorCode code, string message)
    {
        byte[] packet = PacketFraming.BuildPacket(
            MessageType.Error, PacketFlags.None, 0, 0,
            PacketSerializer.SerializeError(new ErrorPayload(code, message)));
        session.TryEnqueueTcp(packet);
    }
}
