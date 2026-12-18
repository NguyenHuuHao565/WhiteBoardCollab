using WhiteboardShared.Enums;
using WhiteboardShared.Models;

namespace WhiteboardClient.State;

public sealed class RemoteCursorState
{
    public ushort ClientId { get; init; }
    public string DisplayName { get; set; } = string.Empty;
    public int Color { get; set; }
    public short X { get; set; }
    public short Y { get; set; }
    public bool IsVisible { get; set; }
    public long UpdatedAtMs { get; set; }
}

/// <summary>
/// Trạng thái bảng vẽ cục bộ trên Client: nét đã chốt, nét đang vẽ dở, ngăn xếp Undo/Redo và thành viên.
/// </summary>
public sealed class BoardState
{
    private ushort _localStrokeCounter;

    public Guid RoomId { get; private set; }
    public string RoomCode { get; private set; } = string.Empty;
    public string RoomName { get; private set; } = string.Empty;
    public ushort HostId { get; private set; }
    public bool IsDrawingLocked { get; private set; }
    public ushort MyClientId { get; set; }
    public Role MyRole { get; set; }
    public bool CanDraw { get; private set; }
    public bool IsHandRaised { get; set; }

    public List<Stroke> CommittedStrokes { get; } = new();
    public Dictionary<uint, Stroke> LiveRemoteStrokes { get; } = new();
    public Dictionary<uint, Stroke> PendingLocalStrokes { get; } = new();
    public Stroke? LocalActiveStroke { get; set; }

    public Stack<uint> UndoStack { get; } = new();
    public Stack<uint> RedoStack { get; } = new();

    public Dictionary<ushort, ParticipantInfo> Members { get; } = new();
    public Dictionary<ushort, RemoteCursorState> RemoteCursors { get; } = new();

    public bool IsHost => MyClientId != 0 && HostId == MyClientId;
    public bool CanUndo => CanDraw && UndoStack.Count > 0;
    public bool CanRedo => CanDraw && RedoStack.Count > 0;

    public uint AllocateStrokeId()
    {
        unchecked { _localStrokeCounter++; }
        return ((uint)MyClientId << 16) | _localStrokeCounter;
    }

    public void ApplyRoomState(RoomStateDto dto)
    {
        RoomId = dto.RoomId;
        RoomCode = dto.RoomCode;
        RoomName = dto.RoomName;
        HostId = dto.HostId;
        IsDrawingLocked = dto.IsDrawingLocked;

        Members.Clear();
        foreach (var m in dto.Members)
        {
            Members[m.ClientId] = m;
            if (m.ClientId == MyClientId)
            {
                CanDraw = m.CanDraw;
                IsHandRaised = m.IsHandRaised;
            }
        }

        CommittedStrokes.Clear();
        CommittedStrokes.AddRange(dto.Strokes.OrderBy(s => s.Sequence));
        LiveRemoteStrokes.Clear();
        PendingLocalStrokes.Clear();
        RemoteCursors.Clear();
        UndoStack.Clear();
        RedoStack.Clear();

        foreach (var stroke in CommittedStrokes)
        {
            if (stroke.OwnerId == MyClientId && !stroke.IsDeleted)
                UndoStack.Push(stroke.StrokeId);
        }
    }

    public void ApplyMemberJoined(ParticipantInfo member)
    {
        Members[member.ClientId] = member;
    }

    public void ApplyMemberLeft(ushort clientId)
    {
        Members.Remove(clientId);
        RemoteCursors.Remove(clientId);

        var staleIds = LiveRemoteStrokes
            .Where(kv => kv.Value.OwnerId == clientId)
            .Select(kv => kv.Key)
            .ToList();
        foreach (var id in staleIds)
            LiveRemoteStrokes.Remove(id);
    }

    public Stroke ApplyRemotePointsLive(ushort senderClientId, PointsLivePayload payload)
    {
        if (!LiveRemoteStrokes.TryGetValue(payload.StrokeId, out var stroke))
        {
            stroke = new Stroke
            {
                StrokeId = payload.StrokeId,
                OwnerId = senderClientId,
                Tool = payload.Tool,
                Color = payload.Color,
                Width = payload.Width,
                Points = new List<StrokePoint>(payload.Points.Count)
            };
            LiveRemoteStrokes[payload.StrokeId] = stroke;
        }

        if (payload.Tool is ToolType.Line or ToolType.Rectangle or ToolType.Ellipse)
        {
            stroke.Points.Clear();
            stroke.Points.AddRange(payload.Points);
            return stroke;
        }

        int startIdx = payload.StartIndex;
        if (startIdx <= stroke.Points.Count)
        {
            int overlap = stroke.Points.Count - startIdx;
            if (overlap > 0 && overlap <= payload.Points.Count)
            {
                for (int i = overlap; i < payload.Points.Count; i++)
                    stroke.Points.Add(payload.Points[i]);
            }
            else if (overlap == 0)
            {
                stroke.Points.AddRange(payload.Points);
            }
        }
        else
        {
            // Có gói UDP bị mất trước đó -> nối từ điểm hiện tại
            stroke.Points.AddRange(payload.Points);
        }

        return stroke;
    }

    public (bool AppendedAtEnd, bool NeedsRebuild) ApplyStrokeCommitted(Stroke committed)
    {
        LiveRemoteStrokes.Remove(committed.StrokeId);
        PendingLocalStrokes.Remove(committed.StrokeId);

        int existingIdx = CommittedStrokes.FindIndex(s => s.StrokeId == committed.StrokeId);
        if (existingIdx >= 0)
        {
            CommittedStrokes[existingIdx] = committed;
            return (false, true);
        }

        bool appendedAtEnd = CommittedStrokes.Count == 0 || CommittedStrokes[^1].Sequence < committed.Sequence;
        if (appendedAtEnd)
        {
            CommittedStrokes.Add(committed);
        }
        else
        {
            CommittedStrokes.Add(committed);
            CommittedStrokes.Sort((a, b) => a.Sequence.CompareTo(b.Sequence));
        }

        if (committed.OwnerId == MyClientId)
        {
            UndoStack.Push(committed.StrokeId);
            RedoStack.Clear();
        }

        return (appendedAtEnd, !appendedAtEnd);
    }

    public bool ApplyUndoRedo(uint strokeId, bool isUndo)
    {
        var stroke = CommittedStrokes.FirstOrDefault(s => s.StrokeId == strokeId);
        if (stroke == null) return false;
        stroke.IsDeleted = isUndo;
        return true;
    }

    public void ApplyClearBoard()
    {
        CommittedStrokes.Clear();
        LiveRemoteStrokes.Clear();
        PendingLocalStrokes.Clear();
        UndoStack.Clear();
        RedoStack.Clear();
    }

    public void ApplySetPermission(SetPermissionPayload payload)
    {
        if (payload.TargetClientId == 0)
        {
            IsDrawingLocked = payload.IsRoomLocked;
            foreach (var m in Members.Values)
            {
                if (m.Role == Role.Teacher || m.ClientId == HostId)
                {
                    m.CanDraw = true;
                }
                else
                {
                    m.CanDraw = !payload.IsRoomLocked;
                    if (!payload.IsRoomLocked)
                        m.IsHandRaised = false;
                }
            }
        }
        else if (Members.TryGetValue(payload.TargetClientId, out var target))
        {
            target.CanDraw = payload.CanDraw;
            if (payload.CanDraw)
                target.IsHandRaised = false;
        }

        if (Members.TryGetValue(MyClientId, out var me))
        {
            CanDraw = me.CanDraw;
            IsHandRaised = me.IsHandRaised;
        }
    }

    public void ApplyRaiseHand(RaiseHandPayload payload)
    {
        if (Members.TryGetValue(payload.ClientId, out var m))
            m.IsHandRaised = payload.IsRaised;

        if (payload.ClientId == MyClientId)
            IsHandRaised = payload.IsRaised;
    }

    public void ApplyRemoteCursor(ushort clientId, CursorPayload payload)
    {
        if (!Members.TryGetValue(clientId, out var member))
            return;

        RemoteCursors[clientId] = new RemoteCursorState
        {
            ClientId = clientId,
            DisplayName = member.DisplayName,
            Color = member.CursorColor,
            X = payload.X,
            Y = payload.Y,
            IsVisible = payload.IsVisible,
            UpdatedAtMs = Environment.TickCount64
        };
    }

    public void PruneStaleCursors(long maxAgeMs = 4000)
    {
        long now = Environment.TickCount64;
        foreach (var cursor in RemoteCursors.Values)
        {
            if (cursor.IsVisible && now - cursor.UpdatedAtMs > maxAgeMs)
                cursor.IsVisible = false;
        }
    }
}
