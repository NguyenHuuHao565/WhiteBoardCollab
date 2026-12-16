using System.Collections.Concurrent;
using System.Security.Cryptography;
using WhiteboardShared.Constants;
using WhiteboardShared.Enums;

namespace WhiteboardServer.Core;

/// <summary>
/// Quản lý tập phòng học đang hoạt động trên máy chủ theo mã phòng 6 ký tự.
/// </summary>
public sealed class RoomManager
{
    public ConcurrentDictionary<string, Room> Rooms { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Room CreateRoom(ClientSession host, string roomName, byte maxMembers)
    {
        string code = GenerateUniqueCode();
        string safeName = string.IsNullOrWhiteSpace(roomName) ? $"Phòng {code}" : roomName.Trim();
        var room = new Room(code, safeName, host.ClientId, maxMembers);

        host.CanDraw = true;
        host.IsHandRaised = false;
        host.JoinedAtUtc = DateTime.UtcNow;
        host.CurrentRoom = room;
        room.Members[host.ClientId] = host;

        Rooms[code] = room;
        return room;
    }

    public bool TryJoinRoom(string roomCode, ClientSession session, out Room? room, out ErrorCode error)
    {
        string normalized = roomCode.Trim().ToUpperInvariant();
        if (!Rooms.TryGetValue(normalized, out room))
        {
            error = ErrorCode.RoomNotFound;
            return false;
        }

        if (room.Members.Count >= room.MaxMembers)
        {
            room = null;
            error = ErrorCode.RoomFull;
            return false;
        }

        session.JoinedAtUtc = DateTime.UtcNow;
        session.IsHandRaised = false;
        session.CanDraw = session.Role == Role.Teacher || !room.IsDrawingLocked;
        session.CurrentRoom = room;
        room.Members[session.ClientId] = session;

        error = ErrorCode.Unknown;
        return true;
    }

    public (Room? Room, bool HostChanged, ushort NewHostId) LeaveRoom(ClientSession session)
    {
        Room? room = session.CurrentRoom;
        if (room == null)
            return (null, false, 0);

        session.CurrentRoom = null;
        room.Members.TryRemove(session.ClientId, out _);

        if (room.Members.IsEmpty)
        {
            Rooms.TryRemove(room.RoomCode, out _);
            return (room, false, 0);
        }

        bool hostChanged = false;
        ushort newHostId = room.HostId;
        if (room.HostId == session.ClientId)
        {
            var nextHost = room.Members.Values
                .OrderByDescending(m => m.Role == Role.Teacher)
                .ThenBy(m => m.JoinedAtUtc)
                .FirstOrDefault();

            if (nextHost != null)
            {
                room.HostId = nextHost.ClientId;
                nextHost.CanDraw = true;
                nextHost.IsHandRaised = false;
                newHostId = nextHost.ClientId;
                hostChanged = true;
            }
        }

        return (room, hostChanged, newHostId);
    }

    private string GenerateUniqueCode()
    {
        Span<char> chars = stackalloc char[ProtocolConstants.RoomCodeLength];
        for (int attempt = 0; attempt < 64; attempt++)
        {
            for (int i = 0; i < chars.Length; i++)
            {
                int idx = RandomNumberGenerator.GetInt32(ProtocolConstants.RoomCodeAlphabet.Length);
                chars[i] = ProtocolConstants.RoomCodeAlphabet[idx];
            }
            string code = new(chars);
            if (!Rooms.ContainsKey(code))
                return code;
        }

        return Guid.NewGuid().ToString("N")[..ProtocolConstants.RoomCodeLength].ToUpperInvariant();
    }
}
