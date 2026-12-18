using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Drawing.Drawing2D;

namespace WhiteboardClient.Controls;

/// <summary>
/// Bảng màu thiết kế hiện đại và các hàm hỗ trợ đồ họa GDI+ dùng chung cho giao diện Client.
/// </summary>
public static class ModernTheme
{
    public static readonly Color BgApp = Color.FromArgb(241, 245, 249);         // #F1F5F9
    public static readonly Color Surface = Color.FromArgb(255, 255, 255);       // #FFFFFF
    public static readonly Color SurfaceMuted = Color.FromArgb(248, 250, 252);  // #F8FAFC
    public static readonly Color Border = Color.FromArgb(226, 232, 240);        // #E2E8F0
    public static readonly Color BorderStrong = Color.FromArgb(203, 213, 225);  // #CBD5E1

    public static readonly Color Primary = Color.FromArgb(79, 70, 229);         // #4F46E5
    public static readonly Color PrimaryHover = Color.FromArgb(67, 56, 202);    // #4338CA
    public static readonly Color PrimarySoft = Color.FromArgb(238, 242, 255);   // #EEF2FF
    public static readonly Color PrimaryBorder = Color.FromArgb(165, 180, 252); // #A5B4FC

    public static readonly Color TextPrimary = Color.FromArgb(15, 23, 42);      // #0F172A
    public static readonly Color TextSecondary = Color.FromArgb(51, 65, 85);    // #334155
    public static readonly Color TextMuted = Color.FromArgb(100, 116, 139);     // #64748B

    public static readonly Color Success = Color.FromArgb(22, 163, 74);         // #16A34A
    public static readonly Color SuccessSoft = Color.FromArgb(220, 252, 231);   // #DCFCE7
    public static readonly Color Warning = Color.FromArgb(217, 119, 6);         // #D97706
    public static readonly Color WarningSoft = Color.FromArgb(254, 243, 199);   // #FEF3C7
    public static readonly Color Danger = Color.FromArgb(220, 38, 38);          // #DC2626
    public static readonly Color DangerSoft = Color.FromArgb(254, 226, 226);    // #FEE2E2

    public static GraphicsPath CreateRoundedRect(RectangleF rect, float radius)
    {
        float r = Math.Max(0.5f, Math.Min(radius, Math.Min(rect.Width, rect.Height) / 2f));
        float d = r * 2f;
        var path = new GraphicsPath();
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

public enum UiIcon
{
    None,
    Pen,
    Eraser,
    Line,
    Rectangle,
    Ellipse,
    Undo,
    Redo,
    Lock,
    Unlock,
    Trash,
    Save,
    FolderOpen,
    ImageExport,
    Hand,
    Copy,
    Logout,
    Palette,
    Shield,
    Kick,
    Network,
    Search,
    Send
}

/// <summary>
/// Vẽ biểu tượng vector sắc nét bằng GDI+ khử răng cưa.
/// </summary>
public static class ModernIconDrawer
{
    public static void Draw(Graphics g, UiIcon icon, RectangleF b, Color color)
    {
        if (icon == UiIcon.None) return;

        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(color, 1.75f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };

        float x = b.X, y = b.Y, w = b.Width, h = b.Height;
        switch (icon)
        {
            case UiIcon.Pen:
                g.DrawPolygon(pen, new[]
                {
                    new PointF(x + w * 0.16f, y + h * 0.84f),
                    new PointF(x + w * 0.22f, y + h * 0.58f),
                    new PointF(x + w * 0.68f, y + h * 0.12f),
                    new PointF(x + w * 0.88f, y + h * 0.32f),
                    new PointF(x + w * 0.42f, y + h * 0.78f)
                });
                g.DrawLine(pen, x + w * 0.58f, y + h * 0.22f, x + w * 0.78f, y + h * 0.42f);
                break;

            case UiIcon.Eraser:
                g.DrawPolygon(pen, new[]
                {
                    new PointF(x + w * 0.15f, y + h * 0.65f),
                    new PointF(x + w * 0.55f, y + h * 0.22f),
                    new PointF(x + w * 0.86f, y + h * 0.52f),
                    new PointF(x + w * 0.54f, y + h * 0.84f),
                    new PointF(x + w * 0.28f, y + h * 0.84f)
                });
                g.DrawLine(pen, x + w * 0.40f, y + h * 0.39f, x + w * 0.70f, y + h * 0.68f);
                g.DrawLine(pen, x + w * 0.14f, y + h * 0.84f, x + w * 0.88f, y + h * 0.84f);
                break;

            case UiIcon.Line:
                g.DrawLine(pen, x + w * 0.18f, y + h * 0.82f, x + w * 0.82f, y + h * 0.18f);
                using (var dotBrush = new SolidBrush(color))
                {
                    g.FillEllipse(dotBrush, x + w * 0.10f, y + h * 0.74f, w * 0.16f, h * 0.16f);
                    g.FillEllipse(dotBrush, x + w * 0.74f, y + h * 0.10f, w * 0.16f, h * 0.16f);
                }
                break;

            case UiIcon.Rectangle:
                g.DrawRectangle(pen, x + w * 0.14f, y + h * 0.22f, w * 0.72f, h * 0.56f);
                break;

            case UiIcon.Ellipse:
                g.DrawEllipse(pen, x + w * 0.14f, y + h * 0.20f, w * 0.72f, h * 0.60f);
                break;

            case UiIcon.Undo:
                g.DrawArc(pen, x + w * 0.22f, y + h * 0.34f, w * 0.60f, h * 0.50f, 210, 175);
                g.DrawLine(pen, x + w * 0.24f, y + h * 0.44f, x + w * 0.24f, y + h * 0.18f);
                g.DrawLine(pen, x + w * 0.24f, y + h * 0.44f, x + w * 0.48f, y + h * 0.44f);
                break;

            case UiIcon.Redo:
                g.DrawArc(pen, x + w * 0.18f, y + h * 0.34f, w * 0.60f, h * 0.50f, 155, 175);
                g.DrawLine(pen, x + w * 0.76f, y + h * 0.44f, x + w * 0.76f, y + h * 0.18f);
                g.DrawLine(pen, x + w * 0.76f, y + h * 0.44f, x + w * 0.52f, y + h * 0.44f);
                break;

            case UiIcon.Lock:
                g.DrawRectangle(pen, x + w * 0.22f, y + h * 0.46f, w * 0.56f, h * 0.40f);
                g.DrawArc(pen, x + w * 0.32f, y + h * 0.16f, w * 0.36f, h * 0.44f, 180, 180);
                break;

            case UiIcon.Unlock:
                g.DrawRectangle(pen, x + w * 0.22f, y + h * 0.46f, w * 0.56f, h * 0.40f);
                g.DrawArc(pen, x + w * 0.32f, y + h * 0.14f, w * 0.36f, h * 0.44f, 180, 130);
                break;

            case UiIcon.Trash:
                g.DrawLine(pen, x + w * 0.18f, y + h * 0.28f, x + w * 0.82f, y + h * 0.28f);
                g.DrawLine(pen, x + w * 0.38f, y + h * 0.16f, x + w * 0.62f, y + h * 0.16f);
                g.DrawLine(pen, x + w * 0.26f, y + h * 0.28f, x + w * 0.32f, y + h * 0.84f);
                g.DrawLine(pen, x + w * 0.74f, y + h * 0.28f, x + w * 0.68f, y + h * 0.84f);
                g.DrawLine(pen, x + w * 0.32f, y + h * 0.84f, x + w * 0.68f, y + h * 0.84f);
                break;

            case UiIcon.Save:
                g.DrawPolygon(pen, new[]
                {
                    new PointF(x + w * 0.18f, y + h * 0.16f),
                    new PointF(x + w * 0.72f, y + h * 0.16f),
                    new PointF(x + w * 0.84f, y + h * 0.28f),
                    new PointF(x + w * 0.84f, y + h * 0.84f),
                    new PointF(x + w * 0.18f, y + h * 0.84f)
                });
                g.DrawRectangle(pen, x + w * 0.32f, y + h * 0.54f, w * 0.38f, h * 0.30f);
                g.DrawRectangle(pen, x + w * 0.34f, y + h * 0.16f, w * 0.28f, h * 0.20f);
                break;

            case UiIcon.FolderOpen:
                g.DrawPolygon(pen, new[]
                {
                    new PointF(x + w * 0.14f, y + h * 0.24f),
                    new PointF(x + w * 0.42f, y + h * 0.24f),
                    new PointF(x + w * 0.50f, y + h * 0.34f),
                    new PointF(x + w * 0.86f, y + h * 0.34f),
                    new PointF(x + w * 0.86f, y + h * 0.80f),
                    new PointF(x + w * 0.14f, y + h * 0.80f)
                });
                break;

            case UiIcon.ImageExport:
                g.DrawRectangle(pen, x + w * 0.14f, y + h * 0.18f, w * 0.72f, h * 0.64f);
                g.DrawLines(pen, new[]
                {
                    new PointF(x + w * 0.16f, y + h * 0.72f),
                    new PointF(x + w * 0.38f, y + h * 0.48f),
                    new PointF(x + w * 0.56f, y + h * 0.64f),
                    new PointF(x + w * 0.70f, y + h * 0.44f),
                    new PointF(x + w * 0.84f, y + h * 0.68f)
                });
                break;

            case UiIcon.Hand:
                g.DrawLine(pen, x + w * 0.34f, y + h * 0.56f, x + w * 0.34f, y + h * 0.22f);
                g.DrawLine(pen, x + w * 0.48f, y + h * 0.54f, x + w * 0.48f, y + h * 0.14f);
                g.DrawLine(pen, x + w * 0.62f, y + h * 0.54f, x + w * 0.62f, y + h * 0.20f);
                g.DrawLine(pen, x + w * 0.76f, y + h * 0.58f, x + w * 0.76f, y + h * 0.32f);
                g.DrawArc(pen, x + w * 0.26f, y + h * 0.48f, w * 0.52f, h * 0.38f, 0, 180);
                g.DrawLine(pen, x + w * 0.26f, y + h * 0.66f, x + w * 0.18f, y + h * 0.48f);
                break;

            case UiIcon.Copy:
                g.DrawRectangle(pen, x + w * 0.34f, y + h * 0.30f, w * 0.48f, h * 0.54f);
                g.DrawLines(pen, new[]
                {
                    new PointF(x + w * 0.30f, y + h * 0.68f),
                    new PointF(x + w * 0.18f, y + h * 0.68f),
                    new PointF(x + w * 0.18f, y + h * 0.16f),
                    new PointF(x + w * 0.64f, y + h * 0.16f),
                    new PointF(x + w * 0.64f, y + h * 0.26f)
                });
                break;

            case UiIcon.Logout:
                g.DrawLines(pen, new[]
                {
                    new PointF(x + w * 0.46f, y + h * 0.18f),
                    new PointF(x + w * 0.18f, y + h * 0.18f),
                    new PointF(x + w * 0.18f, y + h * 0.82f),
                    new PointF(x + w * 0.46f, y + h * 0.82f)
                });
                g.DrawLine(pen, x + w * 0.40f, y + h * 0.50f, x + w * 0.84f, y + h * 0.50f);
                g.DrawLine(pen, x + w * 0.68f, y + h * 0.34f, x + w * 0.84f, y + h * 0.50f);
                g.DrawLine(pen, x + w * 0.68f, y + h * 0.66f, x + w * 0.84f, y + h * 0.50f);
                break;

            case UiIcon.Palette:
                g.DrawEllipse(pen, x + w * 0.14f, y + h * 0.16f, w * 0.72f, h * 0.68f);
                using (var bDot = new SolidBrush(color))
                {
                    g.FillEllipse(bDot, x + w * 0.30f, y + h * 0.34f, w * 0.12f, h * 0.12f);
                    g.FillEllipse(bDot, x + w * 0.48f, y + h * 0.26f, w * 0.12f, h * 0.12f);
                    g.FillEllipse(bDot, x + w * 0.64f, y + h * 0.42f, w * 0.12f, h * 0.12f);
                }
                break;

            case UiIcon.Shield:
                g.DrawPolygon(pen, new[]
                {
                    new PointF(x + w * 0.50f, y + h * 0.14f),
                    new PointF(x + w * 0.82f, y + h * 0.28f),
                    new PointF(x + w * 0.74f, y + h * 0.66f),
                    new PointF(x + w * 0.50f, y + h * 0.86f),
                    new PointF(x + w * 0.26f, y + h * 0.66f),
                    new PointF(x + w * 0.18f, y + h * 0.28f)
                });
                break;

            case UiIcon.Kick:
                g.DrawEllipse(pen, x + w * 0.26f, y + h * 0.16f, w * 0.34f, h * 0.34f);
                g.DrawArc(pen, x + w * 0.14f, y + h * 0.54f, w * 0.58f, h * 0.40f, 180, 180);
                g.DrawLine(pen, x + w * 0.72f, y + h * 0.36f, x + w * 0.90f, y + h * 0.54f);
                g.DrawLine(pen, x + w * 0.90f, y + h * 0.36f, x + w * 0.72f, y + h * 0.54f);
                break;

            case UiIcon.Network:
                g.DrawLines(pen, new[]
                {
                    new PointF(x + w * 0.10f, y + h * 0.56f),
                    new PointF(x + w * 0.28f, y + h * 0.56f),
                    new PointF(x + w * 0.40f, y + h * 0.20f),
                    new PointF(x + w * 0.56f, y + h * 0.80f),
                    new PointF(x + w * 0.70f, y + h * 0.42f),
                    new PointF(x + w * 0.90f, y + h * 0.42f)
                });
                break;

            case UiIcon.Search:
                g.DrawEllipse(pen, x + w * 0.14f, y + h * 0.14f, w * 0.52f, h * 0.52f);
                g.DrawLine(pen, x + w * 0.58f, y + h * 0.58f, x + w * 0.86f, y + h * 0.86f);
                break;

            case UiIcon.Send:
                g.DrawPolygon(pen, new[]
                {
                    new PointF(x + w * 0.14f, y + h * 0.46f),
                    new PointF(x + w * 0.86f, y + h * 0.16f),
                    new PointF(x + w * 0.60f, y + h * 0.86f),
                    new PointF(x + w * 0.44f, y + h * 0.56f)
                });
                g.DrawLine(pen, x + w * 0.44f, y + h * 0.56f, x + w * 0.86f, y + h * 0.16f);
                break;
        }
    }
}

/// <summary>
/// Nút bấm bo góc hiện đại vẽ bằng GDI+, hỗ trợ biểu tượng vector, trạng thái active/hover/disabled.
/// </summary>
public sealed class ModernButton : Control
{
    private bool _isHovered;
    private bool _isPressed;

    public ModernButton()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.UserPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.SupportsTransparentBackColor |
            ControlStyles.ResizeRedraw,
            true);
        DoubleBuffered = true;
        Cursor = Cursors.Hand;
        Font = new Font("Segoe UI", 9f, FontStyle.Bold);
        Size = new Size(96, 34);
    }

    private UiIcon _icon = UiIcon.None;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public UiIcon Icon
    {
        get => _icon;
        set { _icon = value; Invalidate(); }
    }

    private bool _isActive;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsActive
    {
        get => _isActive;
        set { _isActive = value; Invalidate(); }
    }

    private bool _verticalLayout;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool VerticalLayout
    {
        get => _verticalLayout;
        set { _verticalLayout = value; Invalidate(); }
    }

    private bool _isPrimary;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsPrimary
    {
        get => _isPrimary;
        set { _isPrimary = value; Invalidate(); }
    }

    private bool _isDanger;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsDanger
    {
        get => _isDanger;
        set { _isDanger = value; Invalidate(); }
    }

    private bool _isWarningActive;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsWarningActive
    {
        get => _isWarningActive;
        set { _isWarningActive = value; Invalidate(); }
    }

    private int _cornerRadius = 9;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int CornerRadius
    {
        get => _cornerRadius;
        set { _cornerRadius = value; Invalidate(); }
    }

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        Invalidate();
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        Cursor = Enabled ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e) { _isHovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _isHovered = false; _isPressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _isPressed = true; Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _isPressed = false; Invalidate(); base.OnMouseUp(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        Color bg, fg, border;
        if (!Enabled)
        {
            bg = ModernTheme.SurfaceMuted;
            fg = Color.FromArgb(160, 174, 192);
            border = ModernTheme.Border;
        }
        else if (IsPrimary || IsActive)
        {
            bg = _isPressed ? Color.FromArgb(55, 48, 163) : _isHovered ? ModernTheme.PrimaryHover : ModernTheme.Primary;
            fg = Color.White;
            border = bg;
        }
        else if (IsWarningActive)
        {
            bg = _isHovered ? Color.FromArgb(253, 230, 138) : ModernTheme.WarningSoft;
            fg = Color.FromArgb(146, 64, 14);
            border = Color.FromArgb(251, 191, 36);
        }
        else if (IsDanger)
        {
            bg = _isHovered ? ModernTheme.DangerSoft : ModernTheme.Surface;
            fg = ModernTheme.Danger;
            border = _isHovered ? Color.FromArgb(252, 165, 165) : ModernTheme.Border;
        }
        else
        {
            bg = _isPressed ? ModernTheme.PrimarySoft : _isHovered ? ModernTheme.SurfaceMuted : ModernTheme.Surface;
            fg = _isHovered ? ModernTheme.Primary : ModernTheme.TextSecondary;
            border = _isHovered ? ModernTheme.PrimaryBorder : ModernTheme.Border;
        }

        var rect = new RectangleF(0.5f, 0.5f, Width - 2f, Height - 2f);
        using var path = ModernTheme.CreateRoundedRect(rect, _cornerRadius);
        using (var fill = new SolidBrush(bg))
            g.FillPath(fill, path);
        using (var stroke = new Pen(border, 1.2f))
            g.DrawPath(stroke, path);

        if (VerticalLayout && Icon != UiIcon.None)
        {
            float iconSize = 18f;
            float iconX = (Width - iconSize) / 2f;
            float iconY = string.IsNullOrEmpty(Text) ? (Height - iconSize) / 2f : 8f;
            ModernIconDrawer.Draw(g, Icon, new RectangleF(iconX, iconY, iconSize, iconSize), fg);

            if (!string.IsNullOrEmpty(Text))
            {
                using var textBrush = new SolidBrush(fg);
                using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Near };
                g.DrawString(Text, Font, textBrush, new RectangleF(2, 29, Width - 4, Height - 30), sf);
            }
        }
        else if (Icon != UiIcon.None)
        {
            float iconSize = 15f;
            if (string.IsNullOrEmpty(Text))
            {
                ModernIconDrawer.Draw(g, Icon, new RectangleF((Width - iconSize) / 2f, (Height - iconSize) / 2f, iconSize, iconSize), fg);
                return;
            }

            SizeF textSize = g.MeasureString(Text, Font);
            float totalW = iconSize + 6f + textSize.Width;
            float startX = Math.Max(8f, (Width - totalW) / 2f);
            float iconY = (Height - iconSize) / 2f;
            ModernIconDrawer.Draw(g, Icon, new RectangleF(startX, iconY, iconSize, iconSize), fg);

            using var textBrush = new SolidBrush(fg);
            using var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center };
            g.DrawString(Text, Font, textBrush, new RectangleF(startX + iconSize + 5f, 0, Width - (startX + iconSize + 6f), Height), sf);
        }
        else
        {
            using var textBrush = new SolidBrush(fg);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(Text, Font, textBrush, rect, sf);
        }
    }
}

/// <summary>
/// Thanh trượt hiện đại mượt mà thay thế TrackBar truyền thống để chỉnh độ dày nét (1 - 50 px).
/// </summary>
public sealed class ModernSlider : Control
{
    private bool _dragging;

    public ModernSlider()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.UserPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.SupportsTransparentBackColor |
            ControlStyles.ResizeRedraw,
            true);
        DoubleBuffered = true;
        Cursor = Cursors.Hand;
        Size = new Size(112, 28);
    }

    private int _minimum = 1;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Minimum { get => _minimum; set { _minimum = value; Invalidate(); } }

    private int _maximum = 50;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Maximum { get => _maximum; set { _maximum = value; Invalidate(); } }

    private int _value = 4;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Value
    {
        get => _value;
        set
        {
            int clamped = Math.Clamp(value, Minimum, Maximum);
            if (_value != clamped)
            {
                _value = clamped;
                Invalidate();
                ValueChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public event EventHandler? ValueChanged;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left)
        {
            _dragging = true;
            UpdateFromX(e.X);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragging) UpdateFromX(e.X);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _dragging = false;
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        Value += e.Delta > 0 ? 1 : -1;
    }

    private void UpdateFromX(int x)
    {
        const float pad = 9f;
        float trackW = Math.Max(1f, Width - pad * 2);
        float t = Math.Clamp((x - pad) / trackW, 0f, 1f);
        Value = Minimum + (int)Math.Round(t * (Maximum - Minimum));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        const float pad = 9f;
        float trackH = 5f;
        float trackY = (Height - trackH) / 2f;
        float trackW = Math.Max(10f, Width - pad * 2);
        float ratio = Maximum > Minimum ? (float)(Value - Minimum) / (Maximum - Minimum) : 0f;
        float thumbX = pad + ratio * trackW;

        using (var trackPath = ModernTheme.CreateRoundedRect(new RectangleF(pad, trackY, trackW, trackH), 2.5f))
        using (var trackBrush = new SolidBrush(ModernTheme.Border))
            g.FillPath(trackBrush, trackPath);

        if (thumbX > pad + 1)
        {
            using var fillPath = ModernTheme.CreateRoundedRect(new RectangleF(pad, trackY, thumbX - pad, trackH), 2.5f);
            using var fillBrush = new SolidBrush(ModernTheme.Primary);
            g.FillPath(fillBrush, fillPath);
        }

        float thumbR = 7f;
        float cy = Height / 2f;
        using (var shadow = new SolidBrush(Color.FromArgb(28, 15, 23, 42)))
            g.FillEllipse(shadow, thumbX - thumbR, cy - thumbR + 1.5f, thumbR * 2, thumbR * 2);
        using (var white = new SolidBrush(Color.White))
            g.FillEllipse(white, thumbX - thumbR, cy - thumbR, thumbR * 2, thumbR * 2);
        using (var ring = new Pen(ModernTheme.Primary, 2.2f))
            g.DrawEllipse(ring, thumbX - thumbR, cy - thumbR, thumbR * 2, thumbR * 2);
    }
}

/// <summary>
/// Ô nhập liệu bo góc hiện đại có viền sáng Indigo khi focus.
/// </summary>
public sealed class ModernTextBox : UserControl
{
    private readonly TextBox _inner;
    private bool _focused;

    public ModernTextBox()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        DoubleBuffered = true;
        BackColor = ModernTheme.BgApp;
        Size = new Size(300, 38);
        Padding = new Padding(12, 9, 12, 7);

        _inner = new TextBox
        {
            BorderStyle = BorderStyle.None,
            Dock = DockStyle.Fill,
            BackColor = ModernTheme.Surface,
            ForeColor = ModernTheme.TextPrimary,
            Font = new Font("Segoe UI", 10f)
        };
        _inner.GotFocus += (_, _) => { _focused = true; Invalidate(); };
        _inner.LostFocus += (_, _) => { _focused = false; Invalidate(); };
        _inner.TextChanged += (_, e) => OnTextChanged(e);
        _inner.KeyDown += (_, e) => InputKeyDown?.Invoke(this, e);
        Controls.Add(_inner);
    }

    public event KeyEventHandler? InputKeyDown;

    public bool IsInputFocused => _inner.Focused;

    public void FocusInput() => _inner.Focus();

    [AllowNull]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public override string Text
    {
        get => _inner.Text;
        set => _inner.Text = value ?? string.Empty;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Placeholder
    {
        get => _inner.PlaceholderText;
        set => _inner.PlaceholderText = value;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int MaxLength
    {
        get => _inner.MaxLength;
        set => _inner.MaxLength = value;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public CharacterCasing CharacterCasing
    {
        get => _inner.CharacterCasing;
        set => _inner.CharacterCasing = value;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ReadOnlyMode
    {
        get => !_inner.Enabled;
        set
        {
            _inner.Enabled = !value;
            _inner.BackColor = value ? ModernTheme.SurfaceMuted : ModernTheme.Surface;
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var rect = new RectangleF(1f, 1f, Width - 3f, Height - 3f);
        using var path = ModernTheme.CreateRoundedRect(rect, 8f);
        using (var fill = new SolidBrush(_inner.Enabled ? ModernTheme.Surface : ModernTheme.SurfaceMuted))
            g.FillPath(fill, path);

        Color borderColor = _focused ? ModernTheme.Primary : ModernTheme.BorderStrong;
        float borderW = _focused ? 1.8f : 1.1f;
        using var pen = new Pen(borderColor, borderW);
        g.DrawPath(pen, path);
    }
}

/// <summary>
/// Bộ chuyển đổi 2 chế độ dạng viên thuốc (Segmented Control).
/// </summary>
public sealed class ModernSegmentedToggle : Control
{
    public ModernSegmentedToggle()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        DoubleBuffered = true;
        Cursor = Cursors.Hand;
        Size = new Size(424, 40);
        Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
    }

    private string _leftText = "Giáo viên · Tạo phòng mới";
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string LeftText { get => _leftText; set { _leftText = value; Invalidate(); } }

    private string _rightText = "Học sinh · Vào bằng mã";
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string RightText { get => _rightText; set { _rightText = value; Invalidate(); } }

    private bool _isLeftSelected = true;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsLeftSelected
    {
        get => _isLeftSelected;
        set
        {
            if (_isLeftSelected != value)
            {
                _isLeftSelected = value;
                Invalidate();
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public event EventHandler? SelectionChanged;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left)
            IsLeftSelected = e.X < Width / 2;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var outer = new RectangleF(0.5f, 0.5f, Width - 2f, Height - 2f);
        using (var bgPath = ModernTheme.CreateRoundedRect(outer, 10f))
        using (var bgBrush = new SolidBrush(ModernTheme.Border))
            g.FillPath(bgBrush, bgPath);

        float halfW = (Width - 8f) / 2f;
        RectangleF pill = _isLeftSelected
            ? new RectangleF(4f, 4f, halfW, Height - 9f)
            : new RectangleF(4f + halfW, 4f, halfW, Height - 9f);

        using (var pillPath = ModernTheme.CreateRoundedRect(pill, 7f))
        using (var pillBrush = new SolidBrush(ModernTheme.Surface))
            g.FillPath(pillBrush, pillPath);

        var leftRect = new RectangleF(4f, 4f, halfW, Height - 9f);
        var rightRect = new RectangleF(4f + halfW, 4f, halfW, Height - 9f);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

        using var leftBrush = new SolidBrush(_isLeftSelected ? ModernTheme.Primary : ModernTheme.TextMuted);
        using var rightBrush = new SolidBrush(!_isLeftSelected ? ModernTheme.Primary : ModernTheme.TextMuted);
        g.DrawString(LeftText, Font, leftBrush, leftRect, sf);
        g.DrawString(RightText, Font, rightBrush, rightRect, sf);
    }
}
