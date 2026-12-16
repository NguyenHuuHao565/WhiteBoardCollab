using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using WhiteboardClient.State;
using WhiteboardShared.Compression;
using WhiteboardShared.Constants;
using WhiteboardShared.Enums;
using WhiteboardShared.Models;

namespace WhiteboardClient.Controls;

/// <summary>
/// Bảng vẽ tương tác GDI+ sử dụng hệ tọa độ logic 1920x1080, đệm kép (DoubleBuffered),
/// Bitmap đệm nét đã chốt, vẽ lại theo vùng thay đổi và hiển thị con trỏ cộng tác thời gian thực.
/// </summary>
public sealed class WhiteboardCanvas : Panel
{
    private readonly Bitmap _committedBitmap;
    private readonly Graphics _committedGraphics;
    private RectangleF _viewportRect;

    private BoardState? _boardState;
    private Stroke? _activeLocalStroke;
    private bool _isDrawing;
    private StrokePoint? _hoverLogicalPoint;

    private long _fpsWindowStartTick = Stopwatch.GetTimestamp();
    private int _frameCount;

    public WhiteboardCanvas()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.UserPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw,
            true);
        DoubleBuffered = true;
        BackColor = ModernTheme.BgApp;
        Cursor = Cursors.Cross;

        _committedBitmap = new Bitmap(
            ProtocolConstants.CanvasWidth,
            ProtocolConstants.CanvasHeight,
            PixelFormat.Format32bppPArgb);
        _committedGraphics = Graphics.FromImage(_committedBitmap);
        _committedGraphics.SmoothingMode = SmoothingMode.AntiAlias;
        _committedGraphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        _committedGraphics.Clear(Color.White);

        UpdateViewportRect();
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public ToolType ActiveTool { get; set; } = ToolType.Pen;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color ActiveColor { get; set; } = Color.FromArgb(30, 41, 59);

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public byte ActiveWidth { get; set; } = 4;

    public int CurrentFps { get; private set; }

    public event Action<Stroke>? StrokeStarted;
    public event Action<Stroke, StrokePoint>? StrokePointAdded;
    public event Action<Stroke>? StrokeCompleted;
    public event Action<short, short, bool>? CursorMoved;
    public event Action<byte>? BrushWidthChanged;
    public event Action<string>? PermissionDenied;

    public void BindBoardState(BoardState state)
    {
        _boardState = state;
        RebuildCommittedBitmap();
    }

    public void RebuildCommittedBitmap()
    {
        _committedGraphics.Clear(Color.White);
        if (_boardState != null)
        {
            foreach (var stroke in _boardState.CommittedStrokes)
            {
                if (!stroke.IsDeleted)
                    DrawStroke(_committedGraphics, stroke);
            }
        }
        Invalidate();
    }

    public void AppendCommittedStroke(Stroke stroke)
    {
        if (!stroke.IsDeleted)
            DrawStroke(_committedGraphics, stroke);
        InvalidateStrokeRegion(stroke);
    }

    public void InvalidateStrokeRegion(Stroke stroke)
    {
        if (stroke.Points.Count == 0 || _viewportRect.Width <= 0)
        {
            Invalidate();
            return;
        }

        int minX = int.MaxValue, minY = int.MaxValue;
        int maxX = int.MinValue, maxY = int.MinValue;
        foreach (var p in stroke.Points)
        {
            if (p.X < minX) minX = p.X;
            if (p.Y < minY) minY = p.Y;
            if (p.X > maxX) maxX = p.X;
            if (p.Y > maxY) maxY = p.Y;
        }

        int pad = Math.Max(20, stroke.Width + 16);
        Rectangle screenRect = LogicalToScreenRect(minX - pad, minY - pad, (maxX - minX) + pad * 2, (maxY - minY) + pad * 2);
        Invalidate(screenRect);
    }

    public void ExportToPng(string filePath)
    {
        _committedBitmap.Save(filePath, ImageFormat.Png);
    }

    protected override void OnResize(EventArgs eventargs)
    {
        base.OnResize(eventargs);
        UpdateViewportRect();
    }

    private void UpdateViewportRect()
    {
        const int margin = 16;
        float availW = Math.Max(100, Width - margin * 2);
        float availH = Math.Max(100, Height - margin * 2);
        float targetAspect = (float)ProtocolConstants.CanvasWidth / ProtocolConstants.CanvasHeight;

        float drawW = availW;
        float drawH = drawW / targetAspect;
        if (drawH > availH)
        {
            drawH = availH;
            drawW = drawH * targetAspect;
        }

        float x = (Width - drawW) / 2f;
        float y = (Height - drawH) / 2f;
        _viewportRect = new RectangleF(x, y, drawW, drawH);
    }

    private StrokePoint ScreenToLogical(Point p)
    {
        float nx = (p.X - _viewportRect.X) / _viewportRect.Width;
        float ny = (p.Y - _viewportRect.Y) / _viewportRect.Height;
        short lx = (short)Math.Clamp((int)Math.Round(nx * ProtocolConstants.CanvasWidth), 0, ProtocolConstants.CanvasWidth);
        short ly = (short)Math.Clamp((int)Math.Round(ny * ProtocolConstants.CanvasHeight), 0, ProtocolConstants.CanvasHeight);
        return new StrokePoint(lx, ly);
    }

    private Rectangle LogicalToScreenRect(float lx, float ly, float lw, float lh)
    {
        float sx = _viewportRect.Width / ProtocolConstants.CanvasWidth;
        float sy = _viewportRect.Height / ProtocolConstants.CanvasHeight;
        int x = (int)Math.Floor(_viewportRect.X + lx * sx) - 2;
        int y = (int)Math.Floor(_viewportRect.Y + ly * sy) - 2;
        int w = (int)Math.Ceiling(lw * sx) + 4;
        int h = (int)Math.Ceiling(lh * sy) + 4;
        return new Rectangle(x, y, Math.Max(1, w), Math.Max(1, h));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || _boardState == null)
            return;

        if (!_boardState.CanDraw)
        {
            PermissionDenied?.Invoke("Bạn chưa được cấp quyền vẽ. Hãy nhấn \"Giơ tay\" để xin phép giáo viên.");
            return;
        }

        StrokePoint pt = ScreenToLogical(e.Location);
        _isDrawing = true;
        _activeLocalStroke = new Stroke
        {
            StrokeId = _boardState.AllocateStrokeId(),
            OwnerId = _boardState.MyClientId,
            Tool = ActiveTool,
            Color = ActiveTool == ToolType.Eraser ? Color.White.ToArgb() : ActiveColor.ToArgb(),
            Width = ActiveWidth,
            Points = new List<StrokePoint> { pt },
            CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        };

        _boardState.LocalActiveStroke = _activeLocalStroke;
        StrokeStarted?.Invoke(_activeLocalStroke);
        InvalidateStrokeRegion(_activeLocalStroke);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        StrokePoint pt = ScreenToLogical(e.Location);
        _hoverLogicalPoint = pt;
        CursorMoved?.Invoke(pt.X, pt.Y, true);

        if (!_isDrawing || _activeLocalStroke == null)
        {
            Invalidate();
            return;
        }

        if (ActiveTool is ToolType.Line or ToolType.Rectangle or ToolType.Ellipse)
        {
            if (_activeLocalStroke.Points.Count == 1)
                _activeLocalStroke.Points.Add(pt);
            else
                _activeLocalStroke.Points[1] = pt;

            StrokePointAdded?.Invoke(_activeLocalStroke, pt);
            Invalidate();
            return;
        }

        StrokePoint prev = _activeLocalStroke.Points[^1];
        int dx = pt.X - prev.X;
        int dy = pt.Y - prev.Y;
        if (dx * dx + dy * dy < ProtocolConstants.MinPointDistanceSq)
            return;

        _activeLocalStroke.Points.Add(pt);
        StrokePointAdded?.Invoke(_activeLocalStroke, pt);
        InvalidateStrokeRegion(_activeLocalStroke);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left || !_isDrawing || _activeLocalStroke == null || _boardState == null)
            return;

        _isDrawing = false;
        Stroke completed = _activeLocalStroke;
        _activeLocalStroke = null;
        _boardState.LocalActiveStroke = null;

        if (completed.Tool is ToolType.Pen or ToolType.Eraser && completed.Points.Count > 6)
            completed.Points = CoordinateCodec.SimplifyRdp(completed.Points, 0.9);

        StrokeCompleted?.Invoke(completed);
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hoverLogicalPoint = null;
        CursorMoved?.Invoke(0, 0, false);
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        int delta = e.Delta > 0 ? 1 : -1;
        int next = Math.Clamp(ActiveWidth + delta, ProtocolConstants.MinBrushWidth, ProtocolConstants.MaxBrushWidth);
        if (next != ActiveWidth)
        {
            ActiveWidth = (byte)next;
            BrushWidthChanged?.Invoke(ActiveWidth);
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        UpdateFpsCounter();

        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;

        // Lưới chấm mờ hiện đại trên nền ngoài tờ giấy (giống Figma/Excalidraw)
        using (var dotBrush = new SolidBrush(Color.FromArgb(203, 213, 225)))
        {
            const int step = 24;
            int startX = (e.ClipRectangle.Left / step) * step;
            int startY = (e.ClipRectangle.Top / step) * step;
            for (int gx = startX; gx <= e.ClipRectangle.Right; gx += step)
            {
                for (int gy = startY; gy <= e.ClipRectangle.Bottom; gy += step)
                {
                    if (!_viewportRect.Contains(gx, gy))
                        g.FillRectangle(dotBrush, gx, gy, 2, 2);
                }
            }
        }

        // Đổ bóng mềm 2 lớp cho tờ giấy bảng trắng
        using (var shadowFar = new SolidBrush(Color.FromArgb(14, 15, 23, 42)))
            g.FillRectangle(shadowFar, _viewportRect.X + 4, _viewportRect.Y + 8, _viewportRect.Width, _viewportRect.Height);
        using (var shadowNear = new SolidBrush(Color.FromArgb(24, 15, 23, 42)))
            g.FillRectangle(shadowNear, _viewportRect.X + 2, _viewportRect.Y + 3, _viewportRect.Width, _viewportRect.Height);

        // Vẽ Bitmap đệm các nét đã chốt
        g.DrawImage(_committedBitmap, _viewportRect);

        // Vẽ viền tờ giấy
        using (var borderPen = new Pen(ModernTheme.BorderStrong, 1f))
        {
            g.DrawRectangle(borderPen, _viewportRect.X, _viewportRect.Y, _viewportRect.Width, _viewportRect.Height);
        }

        if (_boardState == null) return;

        // Vẽ các nét đang vẽ dở (của người khác và của chính mình) trong hệ tọa độ logic
        GraphicsState saved = g.Save();
        g.SetClip(_viewportRect);
        float scaleX = _viewportRect.Width / ProtocolConstants.CanvasWidth;
        float scaleY = _viewportRect.Height / ProtocolConstants.CanvasHeight;
        using (var matrix = new Matrix())
        {
            matrix.Translate(_viewportRect.X, _viewportRect.Y);
            matrix.Scale(scaleX, scaleY);
            g.Transform = matrix;

            foreach (var live in _boardState.LiveRemoteStrokes.Values)
                DrawStroke(g, live);

            if (_boardState.LocalActiveStroke != null)
                DrawStroke(g, _boardState.LocalActiveStroke);
        }
        g.Restore(saved);

        // Vẽ con trỏ & nhãn tên của các thành viên khác
        foreach (var cursor in _boardState.RemoteCursors.Values)
        {
            if (!cursor.IsVisible) continue;
            DrawRemoteCursor(g, cursor, scaleX, scaleY);
        }

        // Vẽ vòng tròn xem trước cỡ bút của người dùng hiện tại
        if (_hoverLogicalPoint is { } hp && _boardState.CanDraw &&
            ActiveTool is ToolType.Pen or ToolType.Eraser)
        {
            float sx = _viewportRect.X + hp.X * scaleX;
            float sy = _viewportRect.Y + hp.Y * scaleY;
            float r = Math.Max(2f, (ActiveWidth * scaleX) / 2f);
            using var previewPen = new Pen(
                ActiveTool == ToolType.Eraser ? Color.FromArgb(140, 100, 116, 139) : Color.FromArgb(150, ActiveColor),
                1.2f);
            g.DrawEllipse(previewPen, sx - r, sy - r, r * 2, r * 2);
        }
    }

    private void DrawRemoteCursor(Graphics g, RemoteCursorState cursor, float scaleX, float scaleY)
    {
        float sx = _viewportRect.X + cursor.X * scaleX;
        float sy = _viewportRect.Y + cursor.Y * scaleY;
        Color c = Color.FromArgb(cursor.Color);

        using var dotBrush = new SolidBrush(c);
        using var whitePen = new Pen(Color.White, 1.8f);
        g.FillEllipse(dotBrush, sx - 5, sy - 5, 10, 10);
        g.DrawEllipse(whitePen, sx - 5, sy - 5, 10, 10);

        if (string.IsNullOrWhiteSpace(cursor.DisplayName))
            return;

        using var font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
        SizeF textSize = g.MeasureString(cursor.DisplayName, font);
        RectangleF pill = new(sx + 8, sy + 8, textSize.Width + 10, textSize.Height + 4);

        using var path = CreateRoundedRect(pill, 6f);
        g.FillPath(dotBrush, path);
        using var textBrush = new SolidBrush(Color.White);
        g.DrawString(cursor.DisplayName, font, textBrush, pill.X + 5, pill.Y + 2);
    }

    private static GraphicsPath CreateRoundedRect(RectangleF rect, float radius)
    {
        float d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static void DrawStroke(Graphics g, Stroke stroke)
    {
        if (stroke.Points.Count == 0)
            return;

        Color drawColor = stroke.Tool == ToolType.Eraser
            ? Color.White
            : Color.FromArgb(stroke.Color);
        float width = Math.Max(1f, stroke.Width);

        if (stroke.Tool is ToolType.Pen or ToolType.Eraser)
        {
            if (stroke.Points.Count == 1)
            {
                using var brush = new SolidBrush(drawColor);
                float r = width / 2f;
                g.FillEllipse(brush, stroke.Points[0].X - r, stroke.Points[0].Y - r, width, width);
                return;
            }

            using var pen = new Pen(drawColor, width)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round
            };

            var pts = new PointF[stroke.Points.Count];
            for (int i = 0; i < stroke.Points.Count; i++)
                pts[i] = new PointF(stroke.Points[i].X, stroke.Points[i].Y);

            if (pts.Length == 2)
                g.DrawLine(pen, pts[0], pts[1]);
            else
                g.DrawCurve(pen, pts, 0.35f);
            return;
        }

        StrokePoint start = stroke.Points[0];
        StrokePoint end = stroke.Points[^1];
        using var shapePen = new Pen(drawColor, width)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };

        if (stroke.Tool == ToolType.Line)
        {
            g.DrawLine(shapePen, start.X, start.Y, end.X, end.Y);
            return;
        }

        float rx = Math.Min(start.X, end.X);
        float ry = Math.Min(start.Y, end.Y);
        float rw = Math.Abs(end.X - start.X);
        float rh = Math.Abs(end.Y - start.Y);

        if (rw < 1 && rh < 1)
        {
            g.DrawLine(shapePen, start.X, start.Y, end.X + 0.5f, end.Y + 0.5f);
            return;
        }

        if (stroke.Tool == ToolType.Rectangle)
            g.DrawRectangle(shapePen, rx, ry, rw, rh);
        else if (stroke.Tool == ToolType.Ellipse)
            g.DrawEllipse(shapePen, rx, ry, rw, rh);
    }

    private void UpdateFpsCounter()
    {
        _frameCount++;
        long now = Stopwatch.GetTimestamp();
        double elapsedMs = (double)(now - _fpsWindowStartTick) * 1000.0 / Stopwatch.Frequency;
        if (elapsedMs >= 500)
        {
            CurrentFps = (int)Math.Round(_frameCount * 1000.0 / elapsedMs);
            _frameCount = 0;
            _fpsWindowStartTick = now;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _committedGraphics.Dispose();
            _committedBitmap.Dispose();
        }
        base.Dispose(disposing);
    }
}
