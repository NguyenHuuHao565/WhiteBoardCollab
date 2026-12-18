namespace WhiteboardShared.Constants;

/// <summary>
/// Các hằng số giao thức, kích thước bảng vẽ và tham số đồng bộ hóa dùng chung giữa Server và Client.
/// </summary>
public static class ProtocolConstants
{
    public const int DefaultTcpPort = 5000;
    public const int DefaultUdpPort = 5001;
    public const int DefaultDiscoveryPort = 5002;
    public const string DiscoveryRequestMagic = "WB_DISCOVER_V1";
    public const string DiscoveryResponsePrefix = "WB_SERVER_V1|";

    public const int HeaderSize = 8;
    public const int MaxUdpDatagramSize = 1200;
    public const int MaxTcpChunkPayload = 32768;
    public const int MaxReassembledSize = 16 * 1024 * 1024;

    public const short CanvasWidth = 1920;
    public const short CanvasHeight = 1080;

    public const int HeartbeatIntervalMs = 5000;
    public const int HeartbeatTimeoutMs = 15000;

    public const byte MaxMembersDefault = 50;
    public const int RoomCodeLength = 6;
    public const string RoomCodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public const byte MinBrushWidth = 1;
    public const byte MaxBrushWidth = 50;

    public const int LiveBatchIntervalMs = 20;
    public const int CursorSendIntervalMs = 50;
    public const int MinPointDistanceSq = 4; // 2 px
}
