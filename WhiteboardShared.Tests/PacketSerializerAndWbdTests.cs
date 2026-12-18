using WhiteboardShared.Enums;
using WhiteboardShared.Models;
using WhiteboardShared.Protocol;

namespace WhiteboardShared.Tests;

public class PacketSerializerAndWbdTests
{
    [Fact]
    public void ControlPayloads_RoundTrip()
    {
        var hello = PacketSerializer.DeserializeHello(
            PacketSerializer.SerializeHello(new HelloPayload("Nguyễn Văn A", Role.Teacher)));
        Assert.Equal("Nguyễn Văn A", hello.DisplayName);
        Assert.Equal(Role.Teacher, hello.Role);

        var welcome = PacketSerializer.DeserializeWelcome(
            PacketSerializer.SerializeWelcome(new WelcomePayload(12, 0xDEADBEEF, 5001, unchecked((int)0xFF2563EB))));
        Assert.Equal((ushort)12, welcome.ClientId);
        Assert.Equal(0xDEADBEEFu, welcome.SessionToken);
        Assert.Equal((ushort)5001, welcome.UdpPort);

        var perm = PacketSerializer.DeserializeSetPermission(
            PacketSerializer.SerializeSetPermission(new SetPermissionPayload(true, 9, false)));
        Assert.True(perm.IsRoomLocked);
        Assert.Equal((ushort)9, perm.TargetClientId);
        Assert.False(perm.CanDraw);

        var err = PacketSerializer.DeserializeError(
            PacketSerializer.SerializeError(new ErrorPayload(ErrorCode.RoomNotFound, "Không tìm thấy phòng.")));
        Assert.Equal(ErrorCode.RoomNotFound, err.Code);
        Assert.Equal("Không tìm thấy phòng.", err.Message);
    }

    [Fact]
    public void PointsLiveAndStroke_RoundTrip()
    {
        var pts = new List<StrokePoint> { new(120, 240), new(125, 246), new(131, 250) };
        var live = new PointsLivePayload(0x12345678, 0x00010002, 10, ToolType.Pen, unchecked((int)0xFFE11D48), 6, pts);
        var decodedLive = PacketSerializer.DeserializePointsLive(PacketSerializer.SerializePointsLive(live));

        Assert.Equal(live.SessionToken, decodedLive.SessionToken);
        Assert.Equal(live.StrokeId, decodedLive.StrokeId);
        Assert.Equal(live.StartIndex, decodedLive.StartIndex);
        Assert.Equal(live.Tool, decodedLive.Tool);
        Assert.Equal(live.Width, decodedLive.Width);
        Assert.Equal(live.Points, decodedLive.Points);

        var stroke = new Stroke
        {
            StrokeId = 0x00020005,
            OwnerId = 2,
            Sequence = 99,
            Tool = ToolType.Rectangle,
            Color = unchecked((int)0xFF059669),
            Width = 12,
            IsDeleted = false,
            CreatedAt = 1700000000000L,
            Points = new List<StrokePoint> { new(100, 100), new(500, 350) }
        };

        var decodedStroke = PacketSerializer.DeserializeStroke(PacketSerializer.SerializeStroke(stroke));
        Assert.Equal(stroke.StrokeId, decodedStroke.StrokeId);
        Assert.Equal(stroke.OwnerId, decodedStroke.OwnerId);
        Assert.Equal(stroke.Sequence, decodedStroke.Sequence);
        Assert.Equal(stroke.Tool, decodedStroke.Tool);
        Assert.Equal(stroke.Color, decodedStroke.Color);
        Assert.Equal(stroke.Width, decodedStroke.Width);
        Assert.Equal(stroke.Points, decodedStroke.Points);
    }

    [Fact]
    public void RoomState_DeflateCompressed_RoundTrip()
    {
        var dto = new RoomStateDto
        {
            RoomId = Guid.NewGuid(),
            RoomCode = "K7M9P2",
            RoomName = "Toán 10A1",
            HostId = 1,
            MaxMembers = 50,
            IsDrawingLocked = true,
            NextSequence = 2,
            Members = new List<ParticipantInfo>
            {
                new() { ClientId = 1, DisplayName = "Thầy Hưng", Role = Role.Teacher, CursorColor = -16776961, CanDraw = true },
                new() { ClientId = 2, DisplayName = "Bạn Hảo", Role = Role.Student, CursorColor = -65536, CanDraw = false, IsHandRaised = true }
            },
            Strokes = new List<Stroke>
            {
                new()
                {
                    StrokeId = 65537,
                    OwnerId = 1,
                    Sequence = 1,
                    Tool = ToolType.Pen,
                    Color = -16777216,
                    Width = 5,
                    Points = new List<StrokePoint> { new(50, 50), new(60, 65), new(72, 70) }
                }
            },
            ChatMessages = new List<ChatMessageDto>
            {
                new(1, "Thầy Hưng", Role.Teacher, unchecked((int)0xFF4F46E5), "Chào cả lớp!", 1700000001000L),
                new(2, "Bạn Hảo", Role.Student, unchecked((int)0xFF16A34A), "Em chào thầy ạ", 1700000002000L)
            }
        };

        byte[] payload = PacketSerializer.SerializeRoomState(dto, out PacketFlags flags);
        Assert.True(flags.HasFlag(PacketFlags.Compressed));

        RoomStateDto decoded = PacketSerializer.DeserializeRoomState(payload, flags);
        Assert.Equal(dto.RoomId, decoded.RoomId);
        Assert.Equal(dto.RoomCode, decoded.RoomCode);
        Assert.Equal(dto.RoomName, decoded.RoomName);
        Assert.True(decoded.IsDrawingLocked);
        Assert.Equal(2, decoded.Members.Count);
        Assert.True(decoded.Members[1].IsHandRaised);
        Assert.Single(decoded.Strokes);
        Assert.Equal(dto.Strokes[0].Points, decoded.Strokes[0].Points);
        Assert.Equal(2, decoded.ChatMessages.Count);
        Assert.Equal("Chào cả lớp!", decoded.ChatMessages[0].Content);
        Assert.Equal(Role.Student, decoded.ChatMessages[1].SenderRole);
    }

    [Fact]
    public void ChatMessage_RoundTrip()
    {
        var msg = new ChatMessageDto(5, "Nguyễn Hữu Hảo", Role.Student, unchecked((int)0xFFE11D48), "Thầy ơi cho em xin quyền vẽ ạ!", 1700000123456L);
        var decoded = PacketSerializer.DeserializeChatMessage(PacketSerializer.SerializeChatMessage(msg));
        Assert.Equal(msg, decoded);
    }

    [Fact]
    public void WbdFileFormat_RoundTrip_AndInvalidMagicThrows()
    {
        var strokes = new List<Stroke>
        {
            new()
            {
                StrokeId = 1,
                OwnerId = 1,
                Sequence = 1,
                Tool = ToolType.Ellipse,
                Color = unchecked((int)0xFF4F46E5),
                Width = 8,
                Points = new List<StrokePoint> { new(200, 200), new(600, 500) }
            }
        };

        byte[] fileBytes = WbdFileFormat.Encode(strokes);
        var decoded = WbdFileFormat.Decode(fileBytes);
        Assert.Single(decoded);
        Assert.Equal(strokes[0].Points, decoded[0].Points);
        Assert.Equal(ToolType.Ellipse, decoded[0].Tool);

        Assert.Throws<InvalidDataException>(() => WbdFileFormat.Decode("BAD!"u8));
    }
}
