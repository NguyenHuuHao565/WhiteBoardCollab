namespace WhiteboardShared.Models;

/// <summary>
/// Tọa độ một điểm vẽ trên hệ tọa độ logic cố định 1920 x 1080.
/// </summary>
public readonly record struct StrokePoint(short X, short Y);
