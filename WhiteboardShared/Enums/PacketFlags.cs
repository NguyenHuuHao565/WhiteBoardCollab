namespace WhiteboardShared.Enums;

/// <summary>
/// Cờ điều khiển trong PacketHeader (kết hợp theo bit).
/// </summary>
[Flags]
public enum PacketFlags : byte
{
    None = 0,
    Compressed = 1,
    EndOfStroke = 2,
    Fragmented = 4,
    LastFragment = 8
}
