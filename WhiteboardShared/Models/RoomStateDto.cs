namespace WhiteboardShared.Models;

/// <summary>
/// Ảnh chụp trạng thái đầy đủ của phòng học (gửi qua thông điệp ROOM_STATE).
/// </summary>
public sealed class RoomStateDto
{
    public Guid RoomId { get; set; }
    public string RoomCode { get; set; } = string.Empty;
    public string RoomName { get; set; } = string.Empty;
    public ushort HostId { get; set; }
    public byte MaxMembers { get; set; }
    public bool IsDrawingLocked { get; set; }
    public uint NextSequence { get; set; }
    public List<ParticipantInfo> Members { get; set; } = new();
    public List<Stroke> Strokes { get; set; } = new();
    public List<ChatMessageDto> ChatMessages { get; set; } = new();
}
