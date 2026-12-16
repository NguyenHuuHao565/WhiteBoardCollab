using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace WhiteboardClient.Controls;

/// <summary>
/// Bảng chọn màu nhanh dạng tròn hiện đại (12 màu hài hòa) kèm nút mở hộp thoại chọn màu tùy chỉnh.
/// </summary>
public sealed class ColorPalettePanel : FlowLayoutPanel
{
    private static readonly Color[] PresetColors =
    {
        Color.FromArgb(15, 23, 42),    // Slate 900
        Color.FromArgb(100, 116, 139), // Slate 500
        Color.FromArgb(220, 38, 38),   // Red
        Color.FromArgb(234, 88, 12),   // Orange
        Color.FromArgb(234, 179, 8),   // Yellow
        Color.FromArgb(22, 163, 74),   // Green
        Color.FromArgb(13, 148, 136),  // Teal
        Color.FromArgb(37, 99, 235),   // Blue
        Color.FromArgb(79, 70, 229),   // Indigo
        Color.FromArgb(147, 51, 234),  // Purple
        Color.FromArgb(219, 39, 119),  // Pink
        Color.FromArgb(120, 53, 15)    // Brown
    };

    private Color _selectedColor = PresetColors[0];
    private readonly List<SwatchButton> _swatches = new();
    private readonly ModernButton _customBtn;

    public ColorPalettePanel()
    {
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        WrapContents = false;
        Margin = new Padding(2, 4, 2, 2);
        Padding = new Padding(2, 2, 2, 2);
        BackColor = Color.Transparent;

        foreach (var c in PresetColors)
        {
            var swatch = new SwatchButton(c);
            swatch.Click += (_, _) => SelectColor(c);
            _swatches.Add(swatch);
            Controls.Add(swatch);
        }

        _customBtn = new ModernButton
        {
            Text = "Màu...",
            Icon = UiIcon.Palette,
            Size = new Size(76, 28),
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
            CornerRadius = 8,
            Margin = new Padding(6, 2, 0, 2)
        };
        _customBtn.Click += OnCustomColorClick;
        Controls.Add(_customBtn);

        UpdateSelectionVisuals();
    }

    public Color SelectedColor => _selectedColor;

    public event Action<Color>? ColorChanged;

    public void SelectColor(Color color)
    {
        _selectedColor = color;
        UpdateSelectionVisuals();
        ColorChanged?.Invoke(_selectedColor);
    }

    private void OnCustomColorClick(object? sender, EventArgs e)
    {
        using var dlg = new ColorDialog { Color = _selectedColor, FullOpen = true };
        if (dlg.ShowDialog(FindForm()) == DialogResult.OK)
            SelectColor(dlg.Color);
    }

    private void UpdateSelectionVisuals()
    {
        foreach (var s in _swatches)
        {
            s.IsSelected = s.SwatchColor.ToArgb() == _selectedColor.ToArgb();
            s.Invalidate();
        }
    }

    private sealed class SwatchButton : Control
    {
        private bool _hovered;

        public Color SwatchColor { get; }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool IsSelected { get; set; }

        public SwatchButton(Color color)
        {
            SwatchColor = color;
            Size = new Size(26, 26);
            Margin = new Padding(2, 3, 2, 3);
            Cursor = Cursors.Hand;
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.SupportsTransparentBackColor,
                true);
        }

        protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hovered = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            var outer = new RectangleF(2f, 2f, Width - 5f, Height - 5f);
            var inner = IsSelected
                ? new RectangleF(5f, 5f, Width - 11f, Height - 11f)
                : _hovered
                    ? new RectangleF(3f, 3f, Width - 7f, Height - 7f)
                    : new RectangleF(4f, 4f, Width - 9f, Height - 9f);

            if (IsSelected)
            {
                using var ringPen = new Pen(ModernTheme.Primary, 2f);
                g.DrawEllipse(ringPen, outer);
            }
            else if (_hovered)
            {
                using var halo = new SolidBrush(Color.FromArgb(26, 79, 70, 229));
                g.FillEllipse(halo, outer);
            }

            using var brush = new SolidBrush(SwatchColor);
            g.FillEllipse(brush, inner);
        }
    }
}
