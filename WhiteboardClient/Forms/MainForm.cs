using System.Diagnostics;
using System.Drawing.Drawing2D;
using WhiteboardClient.Controls;
using WhiteboardClient.Networking;
using WhiteboardClient.State;
using WhiteboardShared.Constants;
using WhiteboardShared.Enums;
using WhiteboardShared.Models;
using WhiteboardShared.Protocol;

namespace WhiteboardClient.Forms;

/// <summary>
/// Giao diện chính hiện đại của Bảng trắng cộng tác thời gian thực:
/// Thanh công cụ vector dọc bên trái, chọn màu & cỡ nét phía trên, bảng vẽ GDI+ chấm lưới ở giữa,
/// thẻ phòng + danh sách thành viên dạng card bên phải và thanh trạng thái hiện đại ở đáy.
/// </summary>
public sealed class MainForm : Form
{
    private readonly NetworkClient _network;
    private readonly BoardState _boardState = new();
    private readonly StrokeBatcher _batcher = new();

    private readonly WhiteboardCanvas _canvas;
    private readonly ColorPalettePanel _palette;
    private readonly MemberListPanel _memberList;
    private readonly ToolTip _toolTip = new() { AutoPopDelay = 5000, InitialDelay = 350, ReshowDelay = 150 };

    private readonly Dictionary<ToolType, ModernButton> _toolButtons = new();
    private readonly ModernButton _btnUndo;
    private readonly ModernButton _btnRedo;
    private readonly ModernSlider _sliderWidth;
    private readonly Panel _brushPreviewDot;
    private readonly Label _lblWidthVal;

    // Nhóm nút điều khiển Giáo viên & Học sinh
    private readonly ModernButton _btnLockBoard;
    private readonly ModernButton _btnClearBoard;
    private readonly ModernButton _btnSaveWbd;
    private readonly ModernButton _btnLoadWbd;
    private readonly ModernButton _btnRaiseHand;
    private readonly ModernButton _btnExportPng;
    private readonly ModernButton _btnNetworkStats;
    private readonly ModernButton _btnLeave;
    private NetworkStatsForm? _statsForm;

    // Sidebar thông tin phòng & thao tác thành viên
    private readonly Label _lblRoomName;
    private readonly Label _lblRoomCode;
    private readonly ModernButton _btnCopyCode;
    private readonly Label _lblMemberCount;
    private readonly Panel _teacherMemberActions;
    private readonly ModernButton _btnToggleMemberDraw;
    private readonly ModernButton _btnKickMember;
    private readonly ChatPanel _chatPanel;

    // Thanh trạng thái hiện đại ở đáy
    private readonly Label _lblConn;
    private readonly Label _lblRoomStatus;
    private readonly Label _lblPerm;
    private readonly Label _lblRtt;
    private readonly Label _lblFps;
    private readonly Label _lblBw;
    private readonly Label _lblCoords;

    private readonly System.Windows.Forms.Timer _uiTimer;
    private long _lastStatsUpdateTick = Stopwatch.GetTimestamp();
    private long _copyResetAtMs;
    private bool _leavingCleanly;
    private bool _isReconnecting;
    private CancellationTokenSource? _reconnectCts;

    public MainForm(NetworkClient network, RoomStateDto initialRoomState)
    {
        _network = network;
        _boardState.MyClientId = network.ClientId;
        _boardState.MyRole = network.Role;
        _boardState.ApplyRoomState(initialRoomState);

        Text = $"Bảng Trắng Cộng Tác - {initialRoomState.RoomName} [{initialRoomState.RoomCode}]";
        MinimumSize = new Size(1180, 740);
        Size = new Size(1400, 850);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = ModernTheme.BgApp;
        Font = new Font("Segoe UI", 9.5f);
        KeyPreview = true;

        // 1. Thanh phía trên: Bảng màu, thanh trượt độ dày + xem trước, điều khiển lớp/tệp
        var topBar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 58,
            BackColor = ModernTheme.Surface,
            Padding = new Padding(12, 10, 12, 10)
        };
        topBar.Paint += (_, e) =>
        {
            using var pen = new Pen(ModernTheme.Border);
            e.Graphics.DrawLine(pen, 0, topBar.Height - 1, topBar.Width, topBar.Height - 1);
        };

        var topFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            WrapContents = false,
            AutoScroll = true,
            BackColor = ModernTheme.Surface
        };

        _palette = new ColorPalettePanel();
        _palette.ColorChanged += color =>
        {
            _canvas!.ActiveColor = color;
            _brushPreviewDot!.Invalidate();
            if (_canvas.ActiveTool == ToolType.Eraser)
                SelectTool(ToolType.Pen);
        };
        _toolTip.SetToolTip(_palette, "Chọn màu bút vẽ");
        topFlow.Controls.Add(_palette);

        AddVerticalSeparator(topFlow);

        _brushPreviewDot = new Panel
        {
            Size = new Size(26, 26),
            Margin = new Padding(2, 5, 2, 2),
            BackColor = ModernTheme.Surface
        };
        _brushPreviewDot.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            float d = Math.Clamp(4f + (_sliderWidth!.Value / 50f) * 18f, 4f, 22f);
            float x = (_brushPreviewDot.Width - d) / 2f;
            float y = (_brushPreviewDot.Height - d) / 2f;
            Color c = _canvas?.ActiveTool == ToolType.Eraser ? ModernTheme.TextMuted : _palette.SelectedColor;
            using var b = new SolidBrush(c);
            e.Graphics.FillEllipse(b, x, y, d, d);
        };

        _sliderWidth = new ModernSlider
        {
            Minimum = ProtocolConstants.MinBrushWidth,
            Maximum = ProtocolConstants.MaxBrushWidth,
            Value = 4,
            Size = new Size(110, 28),
            Margin = new Padding(2, 4, 2, 2)
        };
        _toolTip.SetToolTip(_sliderWidth, "Kéo để chỉnh độ dày nét (1 - 50 px) hoặc lăn chuột trên bảng");

        _lblWidthVal = new Label
        {
            Text = "4 px",
            AutoSize = false,
            Width = 46,
            Height = 28,
            TextAlign = ContentAlignment.MiddleLeft,
            Margin = new Padding(2, 4, 0, 0),
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            ForeColor = ModernTheme.TextPrimary
        };
        _sliderWidth.ValueChanged += (_, _) =>
        {
            byte w = (byte)_sliderWidth.Value;
            _canvas!.ActiveWidth = w;
            _lblWidthVal.Text = $"{w} px";
            _brushPreviewDot.Invalidate();
        };
        topFlow.Controls.AddRange(new Control[] { _brushPreviewDot, _sliderWidth, _lblWidthVal });

        AddVerticalSeparator(topFlow);

        _btnLockBoard = MakeTopButton("Khóa lớp", UiIcon.Lock, 102);
        _btnClearBoard = MakeTopButton("Xóa bảng", UiIcon.Trash, 98);
        _btnSaveWbd = MakeTopButton("Lưu .wbd", UiIcon.Save, 98);
        _btnLoadWbd = MakeTopButton("Mở .wbd", UiIcon.FolderOpen, 96);
        _btnRaiseHand = MakeTopButton("Giơ tay xin vẽ", UiIcon.Hand, 134);
        _btnExportPng = MakeTopButton("Xuất PNG", UiIcon.ImageExport, 100);
        _btnNetworkStats = MakeTopButton("Mạng", UiIcon.Network, 80);
        _btnLeave = MakeTopButton("Rời phòng", UiIcon.Logout, 104);
        _btnLeave.IsDanger = true;

        _toolTip.SetToolTip(_btnLockBoard, "Khóa hoặc mở quyền vẽ cho cả lớp");
        _toolTip.SetToolTip(_btnClearBoard, "Xóa toàn bộ nét vẽ trên bảng của cả phòng");
        _toolTip.SetToolTip(_btnSaveWbd, "Lưu bảng vẽ thành tệp .wbd (Ctrl+S)");
        _toolTip.SetToolTip(_btnLoadWbd, "Mở tệp .wbd và đồng bộ nội dung lên cả phòng");
        _toolTip.SetToolTip(_btnRaiseHand, "Gửi tín hiệu giơ tay xin giáo viên cấp quyền vẽ");
        _toolTip.SetToolTip(_btnExportPng, "Xuất nội dung bảng hiện tại thành ảnh PNG (1920x1080)");
        _toolTip.SetToolTip(_btnNetworkStats, "Mở bảng giám sát gói tin TCP/UDP và hiệu quả nén tọa độ trực tiếp");
        _toolTip.SetToolTip(_btnLeave, "Rời phòng học hiện tại");

        _btnLockBoard.Click += async (_, _) =>
            await _network.SendSetPermissionAsync(!_boardState.IsDrawingLocked, 0, false);

        _btnClearBoard.Click += async (_, _) =>
        {
            if (MessageBox.Show(this, "Xóa toàn bộ nội dung bảng cho tất cả thành viên?", "Xác nhận xóa bảng",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                await _network.SendClearBoardAsync();
            }
        };

        _btnSaveWbd.Click += OnSaveWbdClick;
        _btnLoadWbd.Click += OnLoadWbdClick;
        _btnRaiseHand.Click += async (_, _) =>
            await _network.SendRaiseHandAsync(!_boardState.IsHandRaised);
        _btnExportPng.Click += OnExportPngClick;
        _btnNetworkStats.Click += OnNetworkStatsClick;
        _btnLeave.Click += (_, _) =>
        {
            _leavingCleanly = true;
            Close();
        };

        topFlow.Controls.AddRange(new Control[]
        {
            _btnLockBoard, _btnClearBoard, _btnSaveWbd, _btnLoadWbd,
            _btnRaiseHand, _btnExportPng, _btnNetworkStats, _btnLeave
        });
        topBar.Controls.Add(topFlow);

        // 2. Thanh công cụ vector dọc bên trái
        var leftBar = new Panel
        {
            Dock = DockStyle.Left,
            Width = 86,
            BackColor = ModernTheme.Surface,
            Padding = new Padding(8, 12, 8, 12)
        };
        leftBar.Paint += (_, e) =>
        {
            using var pen = new Pen(ModernTheme.Border);
            e.Graphics.DrawLine(pen, leftBar.Width - 1, 0, leftBar.Width - 1, leftBar.Height);
        };

        var leftFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            BackColor = ModernTheme.Surface
        };

        var lblToolsHeader = new Label
        {
            Text = "CÔNG CỤ",
            Font = new Font("Segoe UI", 7.5f, FontStyle.Bold),
            ForeColor = ModernTheme.TextMuted,
            AutoSize = false,
            Width = 68,
            Height = 18,
            TextAlign = ContentAlignment.MiddleCenter,
            Margin = new Padding(0, 0, 0, 6)
        };
        leftFlow.Controls.Add(lblToolsHeader);

        AddLeftToolButton(leftFlow, ToolType.Pen, UiIcon.Pen, "Bút", "Vẽ nét tự do (Phím P)");
        AddLeftToolButton(leftFlow, ToolType.Eraser, UiIcon.Eraser, "Tẩy", "Tẩy nét vẽ (Phím E)");
        AddLeftToolButton(leftFlow, ToolType.Line, UiIcon.Line, "Thẳng", "Vẽ đường thẳng (Phím L)");
        AddLeftToolButton(leftFlow, ToolType.Rectangle, UiIcon.Rectangle, "Chữ nhật", "Vẽ hình chữ nhật (Phím R)");
        AddLeftToolButton(leftFlow, ToolType.Ellipse, UiIcon.Ellipse, "Ellipse", "Vẽ hình elip/tròn (Phím O)");

        leftFlow.Controls.Add(new Panel
        {
            Width = 64,
            Height = 1,
            BackColor = ModernTheme.Border,
            Margin = new Padding(2, 8, 2, 8)
        });

        _btnUndo = MakeLeftTileButton("Hoàn tác", UiIcon.Undo);
        _btnRedo = MakeLeftTileButton("Làm lại", UiIcon.Redo);
        _toolTip.SetToolTip(_btnUndo, "Hoàn tác nét vẽ gần nhất của bạn (Ctrl+Z)");
        _toolTip.SetToolTip(_btnRedo, "Làm lại nét vừa hoàn tác (Ctrl+Y)");
        _btnUndo.Click += (_, _) => PerformUndo();
        _btnRedo.Click += (_, _) => PerformRedo();
        leftFlow.Controls.Add(_btnUndo);
        leftFlow.Controls.Add(_btnRedo);
        leftBar.Controls.Add(leftFlow);

        // 3. Thanh bên phải: Thẻ phòng bo góc + Danh sách thành viên + Khung chat
        var sidebar = new Panel
        {
            Dock = DockStyle.Right,
            Width = 300,
            BackColor = ModernTheme.Surface,
            Padding = new Padding(12)
        };
        sidebar.Paint += (_, e) =>
        {
            using var pen = new Pen(ModernTheme.Border);
            e.Graphics.DrawLine(pen, 0, 0, 0, sidebar.Height);
        };

        var roomCard = new Panel
        {
            Dock = DockStyle.Top,
            Height = 110,
            BackColor = ModernTheme.Surface,
            Padding = new Padding(12)
        };
        roomCard.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, 0.5f, roomCard.Width - 2f, roomCard.Height - 2f);
            using var path = ModernTheme.CreateRoundedRect(r, 12f);
            using var fill = new SolidBrush(ModernTheme.PrimarySoft);
            e.Graphics.FillPath(fill, path);
            using var border = new Pen(Color.FromArgb(199, 210, 254), 1.2f);
            e.Graphics.DrawPath(border, path);
        };

        _lblRoomName = new Label
        {
            Text = initialRoomState.RoomName,
            Font = new Font("Segoe UI", 10f, FontStyle.Bold),
            ForeColor = ModernTheme.TextPrimary,
            BackColor = ModernTheme.PrimarySoft,
            AutoEllipsis = true,
            Location = new Point(14, 12),
            Size = new Size(228, 22)
        };
        var lblCodeCaption = new Label
        {
            Text = "MÃ PHÒNG HỌC",
            Font = new Font("Segoe UI", 7.8f, FontStyle.Bold),
            ForeColor = ModernTheme.Primary,
            BackColor = ModernTheme.PrimarySoft,
            Location = new Point(14, 42),
            AutoSize = true
        };
        _lblRoomCode = new Label
        {
            Text = initialRoomState.RoomCode,
            Font = new Font("Consolas", 16f, FontStyle.Bold),
            ForeColor = ModernTheme.PrimaryHover,
            BackColor = ModernTheme.PrimarySoft,
            Location = new Point(12, 60),
            AutoSize = true
        };
        _btnCopyCode = new ModernButton
        {
            Text = "Sao chép",
            Icon = UiIcon.Copy,
            Size = new Size(92, 30),
            Location = new Point(150, 62),
            CornerRadius = 8,
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold)
        };
        _toolTip.SetToolTip(_btnCopyCode, "Sao chép mã phòng để gửi cho học sinh");
        _btnCopyCode.Click += (_, _) =>
        {
            Clipboard.SetText(_boardState.RoomCode);
            _btnCopyCode.Text = "Đã chép ✓";
            _btnCopyCode.IsActive = true;
            _copyResetAtMs = Environment.TickCount64 + 2000;
        };
        roomCard.Controls.AddRange(new Control[] { _lblRoomName, lblCodeCaption, _lblRoomCode, _btnCopyCode });

        _lblMemberCount = new Label
        {
            Dock = DockStyle.Top,
            Height = 30,
            TextAlign = ContentAlignment.BottomLeft,
            Text = $"Thành viên ({initialRoomState.Members.Count})",
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            ForeColor = ModernTheme.TextSecondary,
            Padding = new Padding(2, 0, 0, 4)
        };

        _teacherMemberActions = new Panel
        {
            Dock = DockStyle.Top,
            Height = 40,
            Padding = new Padding(0, 6, 0, 2)
        };
        _btnToggleMemberDraw = MakeTopButton("Cấp/Thu quyền", UiIcon.Shield, 146);
        _btnToggleMemberDraw.Dock = DockStyle.Left;
        _btnKickMember = MakeTopButton("Mời rời", UiIcon.Kick, 122);
        _btnKickMember.Dock = DockStyle.Right;
        _btnKickMember.IsDanger = true;
        _toolTip.SetToolTip(_btnToggleMemberDraw, "Cấp hoặc thu hồi quyền vẽ cho học sinh đang chọn");
        _toolTip.SetToolTip(_btnKickMember, "Mời học sinh đang chọn rời khỏi phòng");

        _btnToggleMemberDraw.Click += async (_, _) =>
        {
            var m = _memberList!.SelectedMember;
            if (m != null && m.ClientId != _boardState.MyClientId)
                await _network.SendSetPermissionAsync(_boardState.IsDrawingLocked, m.ClientId, !m.CanDraw);
        };
        _btnKickMember.Click += async (_, _) =>
        {
            var m = _memberList!.SelectedMember;
            if (m != null && m.ClientId != _boardState.MyClientId)
                await _network.SendKickAsync(m.ClientId, "Giáo viên đã mời bạn rời khỏi phòng.");
        };
        _teacherMemberActions.Controls.Add(_btnToggleMemberDraw);
        _teacherMemberActions.Controls.Add(_btnKickMember);

        _memberList = new MemberListPanel { Dock = DockStyle.Top, Height = 168 };
        _memberList.MemberActionRequested += async (targetId, action) =>
        {
            switch (action)
            {
                case MemberAction.GrantDraw:
                    await _network.SendSetPermissionAsync(_boardState.IsDrawingLocked, targetId, true);
                    break;
                case MemberAction.RevokeDraw:
                    await _network.SendSetPermissionAsync(_boardState.IsDrawingLocked, targetId, false);
                    break;
                case MemberAction.Kick:
                    await _network.SendKickAsync(targetId, "Giáo viên đã mời bạn rời khỏi phòng.");
                    break;
            }
        };

        _chatPanel = new ChatPanel { Dock = DockStyle.Fill };
        _toolTip.SetToolTip(_chatPanel, "Gửi tin nhắn trao đổi với giáo viên và các thành viên trong phòng");
        _chatPanel.MessageSubmitted += async text => await _network.SendChatMessageAsync(text);
        _chatPanel.LoadHistory(initialRoomState.ChatMessages, _boardState.MyClientId);

        sidebar.Controls.Add(_chatPanel);
        sidebar.Controls.Add(_teacherMemberActions);
        sidebar.Controls.Add(_memberList);
        sidebar.Controls.Add(_lblMemberCount);
        sidebar.Controls.Add(roomCard);

        // 4. Bảng vẽ trung tâm
        _canvas = new WhiteboardCanvas { Dock = DockStyle.Fill };
        _canvas.BindBoardState(_boardState);
        _canvas.StrokeStarted += stroke => _batcher.BeginStroke(stroke);
        _canvas.StrokePointAdded += (stroke, pt) => _batcher.AddPoint(pt, stroke.Points.Count);
        _canvas.StrokeCompleted += async stroke =>
        {
            _batcher.EndStroke(_network);
            await _network.SendStrokeCommitAsync(stroke);
        };
        _canvas.CursorMoved += (x, y, visible) =>
        {
            _batcher.QueueCursor(x, y, visible);
            _lblCoords!.Text = visible ? $"Tọa độ: ({x}, {y})" : "Tọa độ: (-, -)";
        };
        _canvas.BrushWidthChanged += w =>
        {
            _sliderWidth.Value = w;
            _lblWidthVal.Text = $"{w} px";
            _brushPreviewDot.Invalidate();
        };
        _canvas.PermissionDenied += msg =>
            MessageBox.Show(this, msg, "Thông báo quyền vẽ", MessageBoxButtons.OK, MessageBoxIcon.Information);

        // 5. Thanh trạng thái đáy hiện đại
        var statusBar = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 32,
            BackColor = ModernTheme.Surface,
            Padding = new Padding(12, 4, 14, 4)
        };
        statusBar.Paint += (_, e) =>
        {
            using var pen = new Pen(ModernTheme.Border);
            e.Graphics.DrawLine(pen, 0, 0, statusBar.Width, 0);
        };

        var statusFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Left,
            AutoSize = true,
            WrapContents = false,
            BackColor = ModernTheme.Surface
        };
        _lblConn = MakeStatusLabel("● Đã kết nối", ModernTheme.Success, true);
        _lblRoomStatus = MakeStatusLabel($"Phòng: {initialRoomState.RoomCode}", ModernTheme.Primary, true);
        _lblPerm = MakeStatusLabel("Quyền vẽ: -", ModernTheme.TextSecondary, true);
        _lblRtt = MakeStatusLabel("Ping: -- ms", ModernTheme.TextMuted, false);
        _lblFps = MakeStatusLabel("FPS: --", ModernTheme.TextMuted, false);
        _lblBw = MakeStatusLabel("↑ 0.0 KB/s | ↓ 0.0 KB/s", ModernTheme.TextMuted, false);

        statusFlow.Controls.AddRange(new Control[]
        {
            _lblConn, MakeStatusDot(), _lblRoomStatus, MakeStatusDot(),
            _lblPerm, MakeStatusDot(), _lblRtt, MakeStatusDot(),
            _lblFps, MakeStatusDot(), _lblBw
        });

        _lblCoords = new Label
        {
            Dock = DockStyle.Right,
            Width = 170,
            TextAlign = ContentAlignment.MiddleRight,
            Text = "Tọa độ: (0, 0)",
            Font = new Font("Segoe UI", 8.8f),
            ForeColor = ModernTheme.TextMuted,
            BackColor = ModernTheme.Surface
        };

        statusBar.Controls.Add(statusFlow);
        statusBar.Controls.Add(_lblCoords);

        Controls.Add(_canvas);
        Controls.Add(leftBar);
        Controls.Add(sidebar);
        Controls.Add(topBar);
        Controls.Add(statusBar);

        SelectTool(ToolType.Pen);
        RefreshAllUi();

        _uiTimer = new System.Windows.Forms.Timer { Interval = 16 };
        _uiTimer.Tick += OnUiTick;
        _uiTimer.Start();
    }

    private void OnUiTick(object? sender, EventArgs e)
    {
        if (_copyResetAtMs != 0 && Environment.TickCount64 >= _copyResetAtMs)
        {
            _copyResetAtMs = 0;
            _btnCopyCode.Text = "Sao chép";
            _btnCopyCode.IsActive = false;
        }

        int processed = 0;
        bool needRepaint = false;

        while (processed < 64 && _network.Events.TryDequeue(out var ev))
        {
            processed++;
            switch (ev)
            {
                case RoomStateEvent rse:
                    _boardState.MyClientId = _network.ClientId;
                    _boardState.ApplyRoomState(rse.State);
                    _canvas.RebuildCommittedBitmap();
                    _chatPanel.LoadHistory(rse.State.ChatMessages, _boardState.MyClientId);
                    RefreshAllUi();
                    if (_isReconnecting)
                    {
                        _isReconnecting = false;
                        _lblConn.Text = "● Đã kết nối";
                        _lblConn.ForeColor = ModernTheme.Success;
                    }
                    break;

                case MemberJoinedEvent mje:
                    _boardState.ApplyMemberJoined(mje.Member);
                    RefreshMembersUi();
                    _chatPanel.AppendSystemNotice($"{mje.Member.DisplayName} đã vào phòng.");
                    break;

                case MemberLeftEvent mle:
                    string leftName = _boardState.Members.TryGetValue(mle.ClientId, out var lm)
                        ? lm.DisplayName
                        : $"#{mle.ClientId}";
                    _boardState.ApplyMemberLeft(mle.ClientId);
                    RefreshMembersUi();
                    _chatPanel.AppendSystemNotice($"{leftName} đã rời phòng.");
                    needRepaint = true;
                    break;

                case PointsLiveEvent ple:
                    var liveStroke = _boardState.ApplyRemotePointsLive(ple.SenderClientId, ple.Payload);
                    _canvas.InvalidateStrokeRegion(liveStroke);
                    break;

                case StrokeCommittedEvent sce:
                    var (appendedAtEnd, needsRebuild) = _boardState.ApplyStrokeCommitted(sce.Stroke);
                    if (needsRebuild)
                        _canvas.RebuildCommittedBitmap();
                    else if (appendedAtEnd)
                        _canvas.AppendCommittedStroke(sce.Stroke);
                    RefreshHistoryButtons();
                    break;

                case UndoRedoEvent ure:
                    if (_boardState.ApplyUndoRedo(ure.StrokeId, ure.IsUndo))
                    {
                        _canvas.RebuildCommittedBitmap();
                        RefreshHistoryButtons();
                    }
                    break;

                case ClearBoardEvent:
                    _boardState.ApplyClearBoard();
                    _canvas.RebuildCommittedBitmap();
                    RefreshHistoryButtons();
                    break;

                case CursorEvent ce:
                    bool hadOld = _boardState.RemoteCursors.TryGetValue(ce.SenderClientId, out var oldCur) && oldCur.IsVisible;
                    short oldX = hadOld && oldCur != null ? oldCur.X : (short)0;
                    short oldY = hadOld && oldCur != null ? oldCur.Y : (short)0;
                    _boardState.ApplyRemoteCursor(ce.SenderClientId, ce.Payload);
                    _canvas.InvalidateCursorRegion(oldX, oldY, hadOld, ce.Payload.X, ce.Payload.Y, ce.Payload.IsVisible);
                    break;

                case SetPermissionEvent spe:
                    _boardState.ApplySetPermission(spe.Payload);
                    RefreshAllUi();
                    break;

                case RaiseHandEvent rhe:
                    _boardState.ApplyRaiseHand(rhe.Payload);
                    RefreshMembersUi();
                    RefreshPermissionUi();
                    if (rhe.Payload.IsRaised && _boardState.Members.TryGetValue(rhe.Payload.ClientId, out var handMember))
                        _chatPanel.AppendSystemNotice($"{handMember.DisplayName} đang giơ tay xin vẽ.");
                    break;

                case ChatMessageEvent cme:
                    _chatPanel.AppendMessage(cme.Message);
                    break;

                case KickedEvent ke:
                    _uiTimer.Stop();
                    _leavingCleanly = true;
                    MessageBox.Show(this, ke.Reason, "Đã rời phòng", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    Close();
                    return;

                case ErrorEvent ee:
                    if (_isReconnecting && ee.Code == ErrorCode.RoomNotFound)
                    {
                        _isReconnecting = false;
                        _uiTimer.Stop();
                        _leavingCleanly = true;
                        MessageBox.Show(this, "Phòng học đã đóng trong thời gian mất kết nối.", "Không thể vào lại phòng",
                            MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        Close();
                        return;
                    }
                    if (ee.Code == ErrorCode.NoPermission && _boardState.PendingLocalStrokes.Count > 0)
                    {
                        _boardState.PendingLocalStrokes.Clear();
                        _canvas.Invalidate();
                    }
                    MessageBox.Show(this, ee.Message, "Thông báo máy chủ", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    break;

                case DisconnectedEvent de:
                    if (!_leavingCleanly && !_isReconnecting)
                        _ = TryAutoReconnectAsync(de.Reason);
                    break;
            }
        }

        _batcher.FlushIfDue(_network);
        _boardState.PruneStaleCursors();
        if (needRepaint)
            _canvas.Invalidate();

        long now = Stopwatch.GetTimestamp();
        if ((double)(now - _lastStatsUpdateTick) / Stopwatch.Frequency >= 0.5)
        {
            _lastStatsUpdateTick = now;
            var (sentKBps, recvKBps) = _network.SampleBandwidthKBps();
            _lblRtt.Text = $"Ping: {_network.CurrentRttMs} ms";
            _lblFps.Text = $"FPS: {_canvas.CurrentFps}";
            _lblBw.Text = $"↑ {sentKBps:F1} KB/s | ↓ {recvKBps:F1} KB/s";
        }
    }

    private async Task TryAutoReconnectAsync(string initialReason)
    {
        _isReconnecting = true;
        _reconnectCts?.Cancel();
        _reconnectCts?.Dispose();
        _reconnectCts = new CancellationTokenSource();
        CancellationToken ct = _reconnectCts.Token;

        const int maxAttempts = 5;
        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            if (_leavingCleanly || IsDisposed || ct.IsCancellationRequested)
                return;

            _lblConn.Text = $"● Đang kết nối lại ({attempt}/{maxAttempts})...";
            _lblConn.ForeColor = ModernTheme.Warning;

            try
            {
                await _network.ReconnectAndRejoinAsync(_boardState.RoomCode, ct);
                return;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch
            {
                if (attempt < maxAttempts)
                {
                    try { await Task.Delay(2000, ct); } catch { return; }
                }
            }
        }

        if (_leavingCleanly || IsDisposed)
            return;

        _isReconnecting = false;
        _uiTimer.Stop();
        _lblConn.Text = "● Mất kết nối";
        _lblConn.ForeColor = ModernTheme.Danger;
        MessageBox.Show(this,
            $"{initialReason}\nĐã thử kết nối lại {maxAttempts} lần nhưng không thành công.",
            "Mất kết nối", MessageBoxButtons.OK, MessageBoxIcon.Error);
        _leavingCleanly = true;
        Close();
    }

    private void PerformUndo()
    {
        if (!_boardState.CanUndo) return;
        uint strokeId = _boardState.UndoStack.Pop();
        _boardState.RedoStack.Push(strokeId);
        _boardState.ApplyUndoRedo(strokeId, true);
        _canvas.RebuildCommittedBitmap();
        RefreshHistoryButtons();
        _ = _network.SendUndoAsync(strokeId);
    }

    private void PerformRedo()
    {
        if (!_boardState.CanRedo) return;
        uint strokeId = _boardState.RedoStack.Pop();
        _boardState.UndoStack.Push(strokeId);
        _boardState.ApplyUndoRedo(strokeId, false);
        _canvas.RebuildCommittedBitmap();
        RefreshHistoryButtons();
        _ = _network.SendRedoAsync(strokeId);
    }

    private void OnNetworkStatsClick(object? sender, EventArgs e)
    {
        if (_statsForm == null || _statsForm.IsDisposed)
        {
            _statsForm = new NetworkStatsForm(_network, () => _canvas.CurrentFps);
            _statsForm.Show(this);
        }
        else
        {
            _statsForm.BringToFront();
        }
    }

    private void OnSaveWbdClick(object? sender, EventArgs e)
    {
        using var dlg = new SaveFileDialog
        {
            Filter = "Whiteboard Data (*.wbd)|*.wbd",
            FileName = $"{_boardState.RoomCode}_{DateTime.Now:yyyyMMdd_HHmm}.wbd"
        };
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            WbdFileFormat.SaveToFile(dlg.FileName, _boardState.CommittedStrokes);
            MessageBox.Show(this, "Đã lưu bảng vẽ thành công.", "Lưu tệp .wbd", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    private async void OnLoadWbdClick(object? sender, EventArgs e)
    {
        using var dlg = new OpenFileDialog { Filter = "Whiteboard Data (*.wbd)|*.wbd" };
        if (dlg.ShowDialog(this) != DialogResult.OK)
            return;

        try
        {
            var strokes = WbdFileFormat.LoadFromFile(dlg.FileName);
            await _network.SendLoadBoardAsync(strokes);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Không thể mở tệp: {ex.Message}", "Lỗi đọc tệp .wbd", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnExportPngClick(object? sender, EventArgs e)
    {
        using var dlg = new SaveFileDialog
        {
            Filter = "PNG Image (*.png)|*.png",
            FileName = $"Whiteboard_{_boardState.RoomCode}_{DateTime.Now:yyyyMMdd_HHmm}.png"
        };
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            _canvas.ExportToPng(dlg.FileName);
            MessageBox.Show(this, "Đã xuất ảnh PNG (1920x1080) thành công.", "Xuất PNG", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        // Không bắt phím tắt vẽ/Ctrl+Z khi người dùng đang gõ trong ô chat
        if (_chatPanel.HasInputFocus || ActiveControl is TextBoxBase)
            return;

        if (e.Control && e.KeyCode == Keys.Z) { PerformUndo(); e.Handled = true; }
        else if (e.Control && e.KeyCode == Keys.Y) { PerformRedo(); e.Handled = true; }
        else if (e.Control && e.KeyCode == Keys.S)
        {
            if (_boardState.IsHost) OnSaveWbdClick(this, EventArgs.Empty);
            else OnExportPngClick(this, EventArgs.Empty);
            e.Handled = true;
        }
        else if (!e.Control && !e.Alt)
        {
            switch (e.KeyCode)
            {
                case Keys.P: SelectTool(ToolType.Pen); break;
                case Keys.E: SelectTool(ToolType.Eraser); break;
                case Keys.L: SelectTool(ToolType.Line); break;
                case Keys.R: SelectTool(ToolType.Rectangle); break;
                case Keys.O: SelectTool(ToolType.Ellipse); break;
            }
        }
    }

    private void SelectTool(ToolType tool)
    {
        _canvas.ActiveTool = tool;
        _brushPreviewDot.Invalidate();
        foreach (var (t, btn) in _toolButtons)
            btn.IsActive = t == tool;
    }

    private void RefreshAllUi()
    {
        _lblRoomName.Text = _boardState.RoomName;
        _lblRoomCode.Text = _boardState.RoomCode;
        _lblRoomStatus.Text = $"Phòng: {_boardState.RoomCode}";
        Text = $"Bảng Trắng Cộng Tác - {_boardState.RoomName} [{_boardState.RoomCode}]";

        bool isHost = _boardState.IsHost;
        _btnLockBoard.Visible = isHost;
        _btnClearBoard.Visible = isHost;
        _btnSaveWbd.Visible = isHost;
        _btnLoadWbd.Visible = isHost;
        _teacherMemberActions.Visible = isHost;
        _btnRaiseHand.Visible = !isHost;

        RefreshMembersUi();
        RefreshPermissionUi();
        RefreshHistoryButtons();
    }

    private void RefreshMembersUi()
    {
        _lblMemberCount.Text = $"Thành viên ({_boardState.Members.Count})";
        _memberList.UpdateMembers(_boardState.Members.Values, _boardState.MyClientId, _boardState.HostId);
    }

    private void RefreshPermissionUi()
    {
        _btnLockBoard.Text = _boardState.IsDrawingLocked ? "Mở lớp" : "Khóa lớp";
        _btnLockBoard.Icon = _boardState.IsDrawingLocked ? UiIcon.Unlock : UiIcon.Lock;
        _btnLockBoard.IsWarningActive = _boardState.IsDrawingLocked;

        _btnRaiseHand.Text = _boardState.IsHandRaised ? "Hạ tay xuống" : "Giơ tay xin vẽ";
        _btnRaiseHand.IsWarningActive = _boardState.IsHandRaised;

        _lblPerm.Text = _boardState.CanDraw ? "Quyền vẽ: Được phép" : "Quyền vẽ: Chỉ xem";
        _lblPerm.ForeColor = _boardState.CanDraw ? ModernTheme.Success : ModernTheme.Warning;
    }

    private void RefreshHistoryButtons()
    {
        _btnUndo.Enabled = _boardState.CanUndo;
        _btnRedo.Enabled = _boardState.CanRedo;
    }

    private void AddLeftToolButton(FlowLayoutPanel parent, ToolType tool, UiIcon icon, string text, string tooltipText)
    {
        var btn = MakeLeftTileButton(text, icon);
        _toolTip.SetToolTip(btn, tooltipText);
        btn.Click += (_, _) => SelectTool(tool);
        _toolButtons[tool] = btn;
        parent.Controls.Add(btn);
    }

    private static ModernButton MakeLeftTileButton(string text, UiIcon icon) => new()
    {
        Text = text,
        Icon = icon,
        VerticalLayout = true,
        Size = new Size(68, 52),
        CornerRadius = 10,
        Font = new Font("Segoe UI", 8.2f, FontStyle.Bold),
        Margin = new Padding(0, 3, 0, 3)
    };

    private static ModernButton MakeTopButton(string text, UiIcon icon, int width) => new()
    {
        Text = text,
        Icon = icon,
        Size = new Size(width, 32),
        CornerRadius = 8,
        Font = new Font("Segoe UI", 8.6f, FontStyle.Bold),
        Margin = new Padding(2, 2, 2, 2)
    };

    private static void AddVerticalSeparator(FlowLayoutPanel parent)
    {
        parent.Controls.Add(new Panel
        {
            Width = 1,
            Height = 24,
            BackColor = ModernTheme.Border,
            Margin = new Padding(8, 6, 8, 4)
        });
    }

    private static Label MakeStatusLabel(string text, Color color, bool bold) => new()
    {
        Text = text,
        AutoSize = true,
        ForeColor = color,
        BackColor = ModernTheme.Surface,
        Font = new Font("Segoe UI", 8.8f, bold ? FontStyle.Bold : FontStyle.Regular),
        Margin = new Padding(2, 4, 2, 0)
    };

    private static Label MakeStatusDot() => new()
    {
        Text = "•",
        AutoSize = true,
        ForeColor = ModernTheme.BorderStrong,
        BackColor = ModernTheme.Surface,
        Font = new Font("Segoe UI", 8.8f),
        Margin = new Padding(4, 4, 4, 0)
    };

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _leavingCleanly = true;
        _reconnectCts?.Cancel();
        _reconnectCts?.Dispose();
        _uiTimer.Stop();
        _uiTimer.Dispose();
        _toolTip.Dispose();
        if (_statsForm != null && !_statsForm.IsDisposed)
            _statsForm.Close();

        try
        {
            if (_network.IsConnected)
                _network.LeaveRoomAsync().Wait(300);
        }
        catch { }

        _ = _network.DisposeAsync();
        base.OnFormClosing(e);
    }
}
