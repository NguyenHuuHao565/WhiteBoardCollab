namespace WhiteboardShared.Protocol;

/// <summary>
/// Hỗ trợ so sánh số thứ tự gói tin 16-bit có quay vòng theo RFC 1982.
/// </summary>
public static class SequenceHelper
{
    public static bool IsNewer(ushort a, ushort b) => (short)(a - b) > 0;
}
