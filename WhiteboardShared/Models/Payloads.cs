using WhiteboardShared.Enums;

namespace WhiteboardShared.Models;

public sealed record HelloPayload(string DisplayName, Role Role);

public sealed record WelcomePayload(ushort ClientId, uint SessionToken, ushort UdpPort, int CursorColor);

public sealed record CreateRoomPayload(string RoomName, byte MaxMembers);

public sealed record JoinRoomPayload(string RoomCode);

public sealed record UdpRegisterPayload(uint SessionToken);

public sealed record PointsLivePayload(
    uint SessionToken,
    uint StrokeId,
    ushort StartIndex,
    ToolType Tool,
    int Color,
    byte Width,
    List<StrokePoint> Points);

public sealed record CursorPayload(uint SessionToken, short X, short Y, bool IsVisible);

public sealed record UndoRedoPayload(uint StrokeId);

public sealed record SetPermissionPayload(bool IsRoomLocked, ushort TargetClientId, bool CanDraw);

public sealed record RaiseHandPayload(ushort ClientId, bool IsRaised);

public sealed record KickPayload(ushort TargetClientId, string Reason);

public sealed record PingPongPayload(long TimestampUtcMs);

public sealed record ErrorPayload(ErrorCode Code, string Message);

public sealed record ChatMessageDto(
    ushort SenderId,
    string SenderName,
    Role SenderRole,
    int SenderColor,
    string Content,
    long TimestampUtcMs);
