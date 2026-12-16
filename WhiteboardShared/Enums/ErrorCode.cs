namespace WhiteboardShared.Enums;

/// <summary>
/// Mã lỗi chuẩn trả về từ máy chủ qua thông điệp ERROR (0x7F).
/// </summary>
public enum ErrorCode : ushort
{
    Unknown = 0,
    InvalidPacket = 1,
    RoomNotFound = 2,
    RoomFull = 3,
    NoPermission = 4,
    NotInRoom = 5,
    RateLimited = 6,
    InvalidToken = 7,
    HostOnly = 8
}
