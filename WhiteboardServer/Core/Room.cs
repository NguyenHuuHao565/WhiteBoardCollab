using System.Collections.Concurrent;
using WhiteboardShared.Constants;
using WhiteboardShared.Enums;
using WhiteboardShared.Models;

namespace WhiteboardServer.Core;

/// <summary>
/// Quản lý trạng thái một phòng học: danh sách thành viên, quyền vẽ và lịch sử nét vẽ đồng bộ bằng Sequence toàn cục.
/// </summary>
public sealed class Room
{
    private readonly Lock _strokesLock = new();
    private readonly List<Stroke> _strokes = new();
    private readonly Dictionary<uint, Stroke> _strokeIndex = new();
    private readonly List<ChatMessageDto> _chatMessages = new();
    private uint _nextSequence;

    public Room(string roomCode, string roomName, ushort hostId, byte maxMembers = ProtocolConstants.MaxMembersDefault)
    {
        RoomId = Guid.NewGuid();
        RoomCode = roomCode;
        RoomName = roomName;
        HostId = hostId;
        MaxMembers = maxMembers == 0 ? ProtocolConstants.MaxMembersDefault : maxMembers;
        CreatedAtUtc = DateTime.UtcNow;
    }

    public Guid RoomId { get; }
    public string RoomCode { get; }
    public string RoomName { get; }
    public ushort HostId { get; set; }
    public DateTime CreatedAtUtc { get; }
    public byte MaxMembers { get; }
    public bool IsDrawingLocked { get; set; }

    public ConcurrentDictionary<ushort, ClientSession> Members { get; } = new();

    public uint CommitStroke(Stroke stroke)
    {
        lock (_strokesLock)
        {
            stroke.RoomId = RoomId;
            stroke.Sequence = ++_nextSequence;
            stroke.IsDeleted = false;
            _strokes.Add(stroke);
            _strokeIndex[stroke.StrokeId] = stroke;
            return stroke.Sequence;
        }
    }

    public bool TrySetDeleted(ushort requesterId, uint strokeId, bool deleted)
    {
        lock (_strokesLock)
        {
            if (!_strokeIndex.TryGetValue(strokeId, out var stroke))
                return false;

            if (stroke.OwnerId != requesterId)
                return false;

            if (stroke.IsDeleted == deleted)
                return false;

            stroke.IsDeleted = deleted;
            return true;
        }
    }

    public void ClearBoard()
    {
        lock (_strokesLock)
        {
            _strokes.Clear();
            _strokeIndex.Clear();
            _nextSequence = 0;
        }
    }

    public void ReplaceBoard(IEnumerable<Stroke> newStrokes)
    {
        lock (_strokesLock)
        {
            _strokes.Clear();
            _strokeIndex.Clear();
            _nextSequence = 0;

            foreach (var src in newStrokes)
            {
                var copy = new Stroke
                {
                    StrokeId = src.StrokeId,
                    RoomId = RoomId,
                    OwnerId = src.OwnerId,
                    Sequence = ++_nextSequence,
                    Tool = src.Tool,
                    Color = src.Color,
                    Width = src.Width,
                    IsDeleted = src.IsDeleted,
                    CreatedAt = src.CreatedAt,
                    Points = new List<StrokePoint>(src.Points)
                };
                _strokes.Add(copy);
                _strokeIndex[copy.StrokeId] = copy;
            }
        }
    }

    public int StrokeCount
    {
        get
        {
            lock (_strokesLock)
            {
                return _strokes.Count;
            }
        }
    }

    public RoomStateDto BuildSnapshotDto()
    {
        List<Stroke> strokeCopies;
        List<ChatMessageDto> chatCopies;
        uint seq;

        lock (_strokesLock)
        {
            seq = _nextSequence;
            strokeCopies = new List<Stroke>(_strokes.Count);
            foreach (var s in _strokes)
            {
                strokeCopies.Add(new Stroke
                {
                    StrokeId = s.StrokeId,
                    RoomId = s.RoomId,
                    OwnerId = s.OwnerId,
                    Sequence = s.Sequence,
                    Tool = s.Tool,
                    Color = s.Color,
                    Width = s.Width,
                    IsDeleted = s.IsDeleted,
                    CreatedAt = s.CreatedAt,
                    Points = new List<StrokePoint>(s.Points)
                });
            }
            chatCopies = new List<ChatMessageDto>(_chatMessages);
        }

        var memberInfos = Members.Values
            .OrderBy(m => m.JoinedAtUtc)
            .Select(m => m.ToParticipantInfo())
            .ToList();

        return new RoomStateDto
        {
            RoomId = RoomId,
            RoomCode = RoomCode,
            RoomName = RoomName,
            HostId = HostId,
            MaxMembers = MaxMembers,
            IsDrawingLocked = IsDrawingLocked,
            NextSequence = seq,
            Members = memberInfos,
            Strokes = strokeCopies,
            ChatMessages = chatCopies
        };
    }

    public void AddChatMessage(ChatMessageDto msg)
    {
        lock (_strokesLock)
        {
            _chatMessages.Add(msg);
            if (_chatMessages.Count > 100)
                _chatMessages.RemoveAt(0);
        }
    }

    public void SetRoomLock(bool locked)
    {
        IsDrawingLocked = locked;
        foreach (var member in Members.Values)
        {
            if (member.Role == Role.Teacher || member.ClientId == HostId)
            {
                member.CanDraw = true;
            }
            else
            {
                member.CanDraw = !locked;
                if (!locked)
                    member.IsHandRaised = false;
            }
        }
    }
}
