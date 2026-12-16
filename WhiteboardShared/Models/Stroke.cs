using WhiteboardShared.Enums;

namespace WhiteboardShared.Models;

/// <summary>
/// Đại diện cho một nét vẽ hoặc hình cơ bản trên bảng trắng.
/// </summary>
public sealed class Stroke
{
    public uint StrokeId { get; set; }
    public Guid RoomId { get; set; }
    public ushort OwnerId { get; set; }
    public uint Sequence { get; set; }
    public ToolType Tool { get; set; }
    public int Color { get; set; }
    public byte Width { get; set; }
    public List<StrokePoint> Points { get; set; } = new();
    public bool IsDeleted { get; set; }
    public long CreatedAt { get; set; }
}
