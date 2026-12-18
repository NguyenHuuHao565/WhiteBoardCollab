using System.Drawing.Drawing2D;
using WhiteboardShared.Enums;
using WhiteboardShared.Models;

namespace WhiteboardClient.Controls;

/// <summary>
/// Khung trò chuyện thời gian thực giữa Giáo viên và Học sinh trong phòng học.
/// </summary>
public sealed class ChatPanel : UserControl
{
    private readonly RichTextBox _historyBox;
    private readonly ModernTextBox _inputBox;
    private readonly ModernButton _sendBtn;
    private ushort _myClientId;

    public ChatPanel()
    {
        BackColor = ModernTheme.Surface;
        Padding = new Padding(0, 8, 0, 0);

        var header = new Label
        {
            Dock = DockStyle.Top,
            Height = 26,
            Text = "Trò chuyện lớp học",
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            ForeColor = ModernTheme.TextSecondary,
            TextAlign = ContentAlignment.MiddleLeft
        };

        // Khung danh sách tin nhắn bo góc nhẹ
        var logContainer = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = ModernTheme.Surface,
            Padding = new Padding(8)
        };
        logContainer.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, 0.5f, logContainer.Width - 2f, logContainer.Height - 2f);
            using var path = ModernTheme.CreateRoundedRect(r, 10f);
            using var bg = new SolidBrush(ModernTheme.SurfaceMuted);
            e.Graphics.FillPath(bg, path);
            using var border = new Pen(ModernTheme.Border, 1f);
            e.Graphics.DrawPath(border, path);
        };

        _historyBox = new RichTextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            BorderStyle = BorderStyle.None,
            BackColor = ModernTheme.SurfaceMuted,
            ForeColor = ModernTheme.TextPrimary,
            Font = new Font("Segoe UI", 9f),
            DetectUrls = true,
            WordWrap = true,
            ScrollBars = RichTextBoxScrollBars.Vertical,
            TabStop = false
        };
        logContainer.Controls.Add(_historyBox);

        // Thanh nhập tin nhắn + nút gửi ở đáy
        var inputBar = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 46,
            Padding = new Padding(0, 8, 0, 0),
            BackColor = ModernTheme.Surface
        };

        _sendBtn = new ModernButton
        {
            Dock = DockStyle.Right,
            Width = 42,
            Icon = UiIcon.Send,
            IsPrimary = true,
            CornerRadius = 8,
            Text = string.Empty
        };
        _sendBtn.Click += (_, _) => SubmitCurrentInput();

        var spacer = new Panel { Dock = DockStyle.Right, Width = 6, BackColor = ModernTheme.Surface };

        _inputBox = new ModernTextBox
        {
            Dock = DockStyle.Fill,
            Placeholder = "Nhập tin nhắn...",
            MaxLength = 500
        };
        _inputBox.InputKeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter && !e.Shift)
            {
                e.SuppressKeyPress = true;
                e.Handled = true;
                SubmitCurrentInput();
            }
        };

        inputBar.Controls.Add(_inputBox);
        inputBar.Controls.Add(spacer);
        inputBar.Controls.Add(_sendBtn);

        Controls.Add(logContainer);
        Controls.Add(inputBar);
        Controls.Add(header);
    }

    public event Action<string>? MessageSubmitted;

    public bool HasInputFocus => _inputBox.IsInputFocused || _inputBox.ContainsFocus;

    public void LoadHistory(IEnumerable<ChatMessageDto> messages, ushort myClientId)
    {
        _myClientId = myClientId;
        _historyBox.Clear();
        foreach (var m in messages)
            AppendMessage(m);
    }

    public void AppendMessage(ChatMessageDto msg)
    {
        string timeText = DateTimeOffset.FromUnixTimeMilliseconds(msg.TimestampUtcMs)
            .ToLocalTime()
            .ToString("HH:mm");

        bool isTeacher = msg.SenderRole == Role.Teacher;
        bool isMe = msg.SenderId == _myClientId && _myClientId != 0;
        string rolePrefix = isTeacher ? "[GV] " : "";
        string selfSuffix = isMe ? " (Bạn)" : "";
        Color senderColor = isTeacher ? ModernTheme.Primary : Color.FromArgb(msg.SenderColor);

        _historyBox.SelectionStart = _historyBox.TextLength;
        _historyBox.SelectionLength = 0;

        _historyBox.SelectionColor = ModernTheme.TextMuted;
        _historyBox.SelectionFont = new Font("Segoe UI", 8f, FontStyle.Regular);
        _historyBox.AppendText($"[{timeText}] ");

        _historyBox.SelectionColor = senderColor;
        _historyBox.SelectionFont = new Font("Segoe UI", 9f, FontStyle.Bold);
        _historyBox.AppendText($"{rolePrefix}{msg.SenderName}{selfSuffix}: ");

        _historyBox.SelectionColor = ModernTheme.TextPrimary;
        _historyBox.SelectionFont = new Font("Segoe UI", 9f, FontStyle.Regular);
        _historyBox.AppendText($"{msg.Content}{Environment.NewLine}");

        ScrollToBottom();
    }

    public void AppendSystemNotice(string text)
    {
        _historyBox.SelectionStart = _historyBox.TextLength;
        _historyBox.SelectionLength = 0;
        _historyBox.SelectionColor = ModernTheme.TextMuted;
        _historyBox.SelectionFont = new Font("Segoe UI", 8.3f, FontStyle.Italic);
        _historyBox.AppendText($"• {text}{Environment.NewLine}");
        ScrollToBottom();
    }

    private void SubmitCurrentInput()
    {
        string text = _inputBox.Text.Trim();
        if (string.IsNullOrEmpty(text))
            return;

        _inputBox.Text = string.Empty;
        MessageSubmitted?.Invoke(text);
        _inputBox.FocusInput();
    }

    private void ScrollToBottom()
    {
        _historyBox.SelectionStart = _historyBox.TextLength;
        _historyBox.ScrollToCaret();
    }
}
