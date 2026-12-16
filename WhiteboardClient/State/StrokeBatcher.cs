using WhiteboardClient.Networking;
using WhiteboardShared.Constants;
using WhiteboardShared.Enums;
using WhiteboardShared.Models;

namespace WhiteboardClient.State;

/// <summary>
/// Gom điểm vẽ theo chu kỳ ~20 ms (16–33 ms) để gửi qua UDP và giới hạn tần suất gửi vị trí con trỏ <= 20 lần/giây.
/// </summary>
public sealed class StrokeBatcher
{
    private readonly List<StrokePoint> _pendingPoints = new();
    private uint _currentStrokeId;
    private ushort _batchStartIndex;
    private ToolType _currentTool;
    private int _currentColor;
    private byte _currentWidth;
    private bool _hasActiveStroke;

    private long _lastLiveFlushMs;
    private long _lastCursorSentMs;
    private short _pendingCursorX;
    private short _pendingCursorY;
    private bool _pendingCursorVisible;
    private bool _hasPendingCursor;

    public void BeginStroke(Stroke stroke)
    {
        _pendingPoints.Clear();
        _currentStrokeId = stroke.StrokeId;
        _batchStartIndex = 0;
        _currentTool = stroke.Tool;
        _currentColor = stroke.Color;
        _currentWidth = stroke.Width;
        _hasActiveStroke = true;

        if (stroke.Points.Count > 0)
            _pendingPoints.AddRange(stroke.Points);

        _lastLiveFlushMs = Environment.TickCount64;
    }

    public void AddPoint(StrokePoint point, int totalStrokePointsCount)
    {
        if (!_hasActiveStroke) return;

        if (_currentTool is ToolType.Line or ToolType.Rectangle or ToolType.Ellipse)
        {
            // Hình cơ bản chỉ cần điểm đầu và điểm cuối
            if (_pendingPoints.Count == 0)
                _pendingPoints.Add(point);
            else if (_pendingPoints.Count == 1)
                _pendingPoints.Add(point);
            else
                _pendingPoints[1] = point;
            _batchStartIndex = 0;
            return;
        }

        if (_pendingPoints.Count == 0)
            _batchStartIndex = (ushort)Math.Max(0, totalStrokePointsCount - 1);

        _pendingPoints.Add(point);
    }

    public void QueueCursor(short x, short y, bool isVisible)
    {
        _pendingCursorX = x;
        _pendingCursorY = y;
        _pendingCursorVisible = isVisible;
        _hasPendingCursor = true;
    }

    public void FlushIfDue(NetworkClient network)
    {
        long now = Environment.TickCount64;

        if (_hasPendingCursor && now - _lastCursorSentMs >= ProtocolConstants.CursorSendIntervalMs)
        {
            _lastCursorSentMs = now;
            _hasPendingCursor = false;
            _ = network.SendCursorUdpAsync(_pendingCursorX, _pendingCursorY, _pendingCursorVisible);
        }

        if (_hasActiveStroke && _pendingPoints.Count > 0 && now - _lastLiveFlushMs >= ProtocolConstants.LiveBatchIntervalMs)
        {
            FlushLivePoints(network);
        }
    }

    public void EndStroke(NetworkClient network)
    {
        if (_hasActiveStroke && _pendingPoints.Count > 0)
            FlushLivePoints(network);

        _hasActiveStroke = false;
        _pendingPoints.Clear();
    }

    private void FlushLivePoints(NetworkClient network)
    {
        _lastLiveFlushMs = Environment.TickCount64;

        const int maxPointsPerDatagram = 350; // < 1200 byte MTU an toàn
        int offset = 0;
        while (offset < _pendingPoints.Count)
        {
            int count = Math.Min(maxPointsPerDatagram, _pendingPoints.Count - offset);
            var chunk = _pendingPoints.GetRange(offset, count);
            ushort startIdx = (ushort)(_batchStartIndex + offset);

            _ = network.SendPointsLiveUdpAsync(
                _currentStrokeId,
                startIdx,
                _currentTool,
                _currentColor,
                _currentWidth,
                chunk);

            offset += count;
        }

        if (_currentTool is ToolType.Pen or ToolType.Eraser)
        {
            _batchStartIndex = (ushort)(_batchStartIndex + _pendingPoints.Count);
            _pendingPoints.Clear();
        }
    }
}
