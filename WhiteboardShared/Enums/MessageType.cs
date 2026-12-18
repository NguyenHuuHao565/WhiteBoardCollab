namespace WhiteboardShared.Enums;

/// <summary>
/// Loại thông điệp trao đổi trên kênh TCP và UDP.
/// </summary>
public enum MessageType : byte
{
    Hello = 0x01,
    Welcome = 0x02,
    CreateRoom = 0x03,
    JoinRoom = 0x04,
    RoomState = 0x05,
    MemberJoined = 0x06,
    MemberLeft = 0x07,
    LeaveRoom = 0x08,
    UdpRegister = 0x09,

    PointsLive = 0x10,
    StrokeCommit = 0x11,
    StrokeCommitted = 0x12,
    Undo = 0x13,
    Redo = 0x14,
    ClearBoard = 0x15,
    LoadBoard = 0x16,

    Cursor = 0x20,

    SetPermission = 0x30,
    RaiseHand = 0x31,
    Kick = 0x32,
    ChatMessage = 0x33,

    Ping = 0x40,
    Pong = 0x41,
    Error = 0x7F
}
