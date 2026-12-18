using System.Buffers.Binary;
using System.Text;
using WhiteboardShared.Compression;
using WhiteboardShared.Enums;
using WhiteboardShared.Models;

namespace WhiteboardShared.Protocol;

/// <summary>
/// Tuần tự hóa và giải mã nhị phân (Little-Endian) toàn bộ payload của giao thức Whiteboard.
/// </summary>
public static class PacketSerializer
{
    public static byte[] SerializeHello(HelloPayload payload)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write(payload.DisplayName);
        bw.Write((byte)payload.Role);
        return ms.ToArray();
    }

    public static HelloPayload DeserializeHello(ReadOnlySpan<byte> data)
    {
        using var ms = new MemoryStream(data.ToArray());
        using var br = new BinaryReader(ms, Encoding.UTF8);
        string name = br.ReadString();
        var role = (Role)br.ReadByte();
        return new HelloPayload(name, role);
    }

    public static byte[] SerializeWelcome(WelcomePayload payload)
    {
        byte[] buf = new byte[12];
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(0, 2), payload.ClientId);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(2, 4), payload.SessionToken);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(6, 2), payload.UdpPort);
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(8, 4), payload.CursorColor);
        return buf;
    }

    public static WelcomePayload DeserializeWelcome(ReadOnlySpan<byte> data)
    {
        ushort clientId = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(0, 2));
        uint token = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(2, 4));
        ushort udpPort = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(6, 2));
        int cursorColor = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(8, 4));
        return new WelcomePayload(clientId, token, udpPort, cursorColor);
    }

    public static byte[] SerializeCreateRoom(CreateRoomPayload payload)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write(payload.RoomName);
        bw.Write(payload.MaxMembers);
        return ms.ToArray();
    }

    public static CreateRoomPayload DeserializeCreateRoom(ReadOnlySpan<byte> data)
    {
        using var ms = new MemoryStream(data.ToArray());
        using var br = new BinaryReader(ms, Encoding.UTF8);
        string roomName = br.ReadString();
        byte maxMembers = br.ReadByte();
        return new CreateRoomPayload(roomName, maxMembers);
    }

    public static byte[] SerializeJoinRoom(JoinRoomPayload payload)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write(payload.RoomCode);
        return ms.ToArray();
    }

    public static JoinRoomPayload DeserializeJoinRoom(ReadOnlySpan<byte> data)
    {
        using var ms = new MemoryStream(data.ToArray());
        using var br = new BinaryReader(ms, Encoding.UTF8);
        return new JoinRoomPayload(br.ReadString());
    }

    public static byte[] SerializeUdpRegister(uint sessionToken)
    {
        byte[] buf = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(buf, sessionToken);
        return buf;
    }

    public static uint DeserializeUdpRegister(ReadOnlySpan<byte> data)
        => BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(0, 4));

    public static byte[] SerializeRoomState(RoomStateDto dto, out PacketFlags flags)
    {
        using var ms = new MemoryStream();
        using (var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
        {
            bw.Write(dto.RoomId.ToByteArray());
            bw.Write(dto.RoomCode);
            bw.Write(dto.RoomName);
            bw.Write(dto.HostId);
            bw.Write(dto.MaxMembers);
            bw.Write(dto.IsDrawingLocked);
            bw.Write(dto.NextSequence);

            bw.Write((ushort)dto.Members.Count);
            foreach (var m in dto.Members)
                WriteParticipantInfo(bw, m);

            bw.Write(dto.Strokes.Count);
            foreach (var s in dto.Strokes)
                WriteStrokeBody(bw, s);

            bw.Write(dto.ChatMessages.Count);
            foreach (var chat in dto.ChatMessages)
                WriteChatMessage(bw, chat);
        }

        byte[] raw = ms.ToArray();
        byte[] compressed = DeflateHelper.Compress(raw);
        flags = PacketFlags.Compressed;
        return compressed;
    }

    public static RoomStateDto DeserializeRoomState(ReadOnlySpan<byte> data, PacketFlags flags)
    {
        byte[] raw = flags.HasFlag(PacketFlags.Compressed)
            ? DeflateHelper.Decompress(data)
            : data.ToArray();

        using var ms = new MemoryStream(raw);
        using var br = new BinaryReader(ms, Encoding.UTF8);

        var dto = new RoomStateDto
        {
            RoomId = new Guid(br.ReadBytes(16)),
            RoomCode = br.ReadString(),
            RoomName = br.ReadString(),
            HostId = br.ReadUInt16(),
            MaxMembers = br.ReadByte(),
            IsDrawingLocked = br.ReadBoolean(),
            NextSequence = br.ReadUInt32()
        };

        ushort memberCount = br.ReadUInt16();
        dto.Members = new List<ParticipantInfo>(memberCount);
        for (int i = 0; i < memberCount; i++)
            dto.Members.Add(ReadParticipantInfo(br));

        int strokeCount = br.ReadInt32();
        dto.Strokes = new List<Stroke>(strokeCount);
        for (int i = 0; i < strokeCount; i++)
            dto.Strokes.Add(ReadStrokeBody(br));

        if (ms.Position < ms.Length)
        {
            int chatCount = br.ReadInt32();
            dto.ChatMessages = new List<ChatMessageDto>(chatCount);
            for (int i = 0; i < chatCount; i++)
                dto.ChatMessages.Add(ReadChatMessage(br));
        }

        return dto;
    }

    public static byte[] SerializeParticipantInfo(ParticipantInfo info)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        WriteParticipantInfo(bw, info);
        return ms.ToArray();
    }

    public static ParticipantInfo DeserializeParticipantInfo(ReadOnlySpan<byte> data)
    {
        using var ms = new MemoryStream(data.ToArray());
        using var br = new BinaryReader(ms, Encoding.UTF8);
        return ReadParticipantInfo(br);
    }

    public static byte[] SerializePointsLive(PointsLivePayload payload)
    {
        byte[] encodedPoints = CoordinateCodec.EncodePoints(payload.Points);
        byte[] buf = new byte[16 + encodedPoints.Length];

        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(0, 4), payload.SessionToken);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(4, 4), payload.StrokeId);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(8, 2), payload.StartIndex);
        buf[10] = (byte)payload.Tool;
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(11, 4), payload.Color);
        buf[15] = payload.Width;
        encodedPoints.CopyTo(buf.AsSpan(16));
        return buf;
    }

    public static PointsLivePayload DeserializePointsLive(ReadOnlySpan<byte> data)
    {
        uint token = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(0, 4));
        uint strokeId = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4, 4));
        ushort startIndex = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(8, 2));
        var tool = (ToolType)data[10];
        int color = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(11, 4));
        byte width = data[15];

        int offset = 16;
        var points = CoordinateCodec.DecodePoints(data, ref offset);
        return new PointsLivePayload(token, strokeId, startIndex, tool, color, width, points);
    }

    public static byte[] SerializeStroke(Stroke stroke)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        WriteStrokeBody(bw, stroke);
        return ms.ToArray();
    }

    public static Stroke DeserializeStroke(ReadOnlySpan<byte> data)
    {
        using var ms = new MemoryStream(data.ToArray());
        using var br = new BinaryReader(ms, Encoding.UTF8);
        return ReadStrokeBody(br);
    }

    public static byte[] SerializeLoadBoard(IReadOnlyList<Stroke> strokes, out PacketFlags flags)
    {
        using var ms = new MemoryStream();
        using (var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
        {
            bw.Write(strokes.Count);
            foreach (var stroke in strokes)
                WriteStrokeBody(bw, stroke);
        }

        flags = PacketFlags.Compressed;
        return DeflateHelper.Compress(ms.ToArray());
    }

    public static List<Stroke> DeserializeLoadBoard(ReadOnlySpan<byte> data, PacketFlags flags)
    {
        byte[] raw = flags.HasFlag(PacketFlags.Compressed)
            ? DeflateHelper.Decompress(data)
            : data.ToArray();

        using var ms = new MemoryStream(raw);
        using var br = new BinaryReader(ms, Encoding.UTF8);
        int count = br.ReadInt32();
        var strokes = new List<Stroke>(count);
        for (int i = 0; i < count; i++)
            strokes.Add(ReadStrokeBody(br));
        return strokes;
    }

    public static byte[] SerializeCursor(CursorPayload payload)
    {
        byte[] buf = new byte[9];
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(0, 4), payload.SessionToken);
        BinaryPrimitives.WriteInt16LittleEndian(buf.AsSpan(4, 2), payload.X);
        BinaryPrimitives.WriteInt16LittleEndian(buf.AsSpan(6, 2), payload.Y);
        buf[8] = payload.IsVisible ? (byte)1 : (byte)0;
        return buf;
    }

    public static CursorPayload DeserializeCursor(ReadOnlySpan<byte> data)
    {
        uint token = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(0, 4));
        short x = BinaryPrimitives.ReadInt16LittleEndian(data.Slice(4, 2));
        short y = BinaryPrimitives.ReadInt16LittleEndian(data.Slice(6, 2));
        bool visible = data[8] != 0;
        return new CursorPayload(token, x, y, visible);
    }

    public static byte[] SerializeUndoRedo(UndoRedoPayload payload)
    {
        byte[] buf = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(buf, payload.StrokeId);
        return buf;
    }

    public static UndoRedoPayload DeserializeUndoRedo(ReadOnlySpan<byte> data)
        => new(BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(0, 4)));

    public static byte[] SerializeSetPermission(SetPermissionPayload payload)
    {
        byte[] buf = new byte[4];
        buf[0] = payload.IsRoomLocked ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(1, 2), payload.TargetClientId);
        buf[3] = payload.CanDraw ? (byte)1 : (byte)0;
        return buf;
    }

    public static SetPermissionPayload DeserializeSetPermission(ReadOnlySpan<byte> data)
        => new(
            data[0] != 0,
            BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(1, 2)),
            data[3] != 0);

    public static byte[] SerializeRaiseHand(RaiseHandPayload payload)
    {
        byte[] buf = new byte[3];
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(0, 2), payload.ClientId);
        buf[2] = payload.IsRaised ? (byte)1 : (byte)0;
        return buf;
    }

    public static RaiseHandPayload DeserializeRaiseHand(ReadOnlySpan<byte> data)
        => new(BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(0, 2)), data[2] != 0);

    public static byte[] SerializeKick(KickPayload payload)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write(payload.TargetClientId);
        bw.Write(payload.Reason);
        return ms.ToArray();
    }

    public static KickPayload DeserializeKick(ReadOnlySpan<byte> data)
    {
        using var ms = new MemoryStream(data.ToArray());
        using var br = new BinaryReader(ms, Encoding.UTF8);
        return new KickPayload(br.ReadUInt16(), br.ReadString());
    }

    public static byte[] SerializePingPong(PingPongPayload payload)
    {
        byte[] buf = new byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(buf, payload.TimestampUtcMs);
        return buf;
    }

    public static PingPongPayload DeserializePingPong(ReadOnlySpan<byte> data)
        => new(BinaryPrimitives.ReadInt64LittleEndian(data.Slice(0, 8)));

    public static byte[] SerializeError(ErrorPayload payload)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write((ushort)payload.Code);
        bw.Write(payload.Message);
        return ms.ToArray();
    }

    public static ErrorPayload DeserializeError(ReadOnlySpan<byte> data)
    {
        using var ms = new MemoryStream(data.ToArray());
        using var br = new BinaryReader(ms, Encoding.UTF8);
        return new ErrorPayload((ErrorCode)br.ReadUInt16(), br.ReadString());
    }

    public static byte[] SerializeChatMessage(ChatMessageDto msg)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        WriteChatMessage(bw, msg);
        return ms.ToArray();
    }

    public static ChatMessageDto DeserializeChatMessage(ReadOnlySpan<byte> data)
    {
        using var ms = new MemoryStream(data.ToArray());
        using var br = new BinaryReader(ms, Encoding.UTF8);
        return ReadChatMessage(br);
    }

    public static void WriteChatMessage(BinaryWriter bw, ChatMessageDto msg)
    {
        bw.Write(msg.SenderId);
        bw.Write(msg.SenderName);
        bw.Write((byte)msg.SenderRole);
        bw.Write(msg.SenderColor);
        bw.Write(msg.Content);
        bw.Write(msg.TimestampUtcMs);
    }

    public static ChatMessageDto ReadChatMessage(BinaryReader br) => new(
        br.ReadUInt16(),
        br.ReadString(),
        (Role)br.ReadByte(),
        br.ReadInt32(),
        br.ReadString(),
        br.ReadInt64());

    public static void WriteParticipantInfo(BinaryWriter bw, ParticipantInfo info)
    {
        bw.Write(info.ClientId);
        bw.Write(info.DisplayName);
        bw.Write((byte)info.Role);
        bw.Write(info.CursorColor);
        bw.Write(info.CanDraw);
        bw.Write(info.IsHandRaised);
    }

    public static ParticipantInfo ReadParticipantInfo(BinaryReader br) => new()
    {
        ClientId = br.ReadUInt16(),
        DisplayName = br.ReadString(),
        Role = (Role)br.ReadByte(),
        CursorColor = br.ReadInt32(),
        CanDraw = br.ReadBoolean(),
        IsHandRaised = br.ReadBoolean()
    };

    public static void WriteStrokeBody(BinaryWriter bw, Stroke stroke)
    {
        bw.Write(stroke.StrokeId);
        bw.Write(stroke.OwnerId);
        bw.Write(stroke.Sequence);
        bw.Write((byte)stroke.Tool);
        bw.Write(stroke.Color);
        bw.Write(stroke.Width);
        bw.Write(stroke.IsDeleted);
        bw.Write(stroke.CreatedAt);
        CoordinateCodec.WritePoints(bw, stroke.Points);
    }

    public static Stroke ReadStrokeBody(BinaryReader br) => new()
    {
        StrokeId = br.ReadUInt32(),
        OwnerId = br.ReadUInt16(),
        Sequence = br.ReadUInt32(),
        Tool = (ToolType)br.ReadByte(),
        Color = br.ReadInt32(),
        Width = br.ReadByte(),
        IsDeleted = br.ReadBoolean(),
        CreatedAt = br.ReadInt64(),
        Points = CoordinateCodec.ReadPoints(br)
    };
}
