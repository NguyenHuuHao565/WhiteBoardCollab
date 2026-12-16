using WhiteboardShared.Enums;

namespace WhiteboardShared.Models;

/// <summary>
/// Thông tin thành viên trong phòng truyền qua mạng.
/// </summary>
public sealed class ParticipantInfo
{
    public ushort ClientId { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public Role Role { get; set; }
    public int CursorColor { get; set; }
    public bool CanDraw { get; set; }
    public bool IsHandRaised { get; set; }
}
