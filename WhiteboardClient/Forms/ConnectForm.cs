using System.Drawing.Drawing2D;
using WhiteboardClient.Controls;
using WhiteboardClient.Networking;
using WhiteboardShared.Constants;
using WhiteboardShared.Enums;
using WhiteboardShared.Models;

namespace WhiteboardClient.Forms;

/// <summary>
/// Màn hình kết nối hiện đại: Header gradient, thẻ nhập liệu bo góc, bộ chọn vai trò dạng viên thuốc.
/// </summary>
public sealed class ConnectForm : Form
{
    private readonly ModernTextBox _txtHost;
    private readonly ModernButton _btnScanLan;
    private readonly NumericUpDown _numPort;
    private readonly ModernTextBox _txtName;
    private readonly ModernSegmentedToggle _roleToggle;
    private readonly Label _lblRoomInput;
    private readonly ModernTextBox _txtRoomInput;
    private readonly Panel _alertPanel;
    private readonly Label _lblStatus;
    private readonly ModernButton _btnConnect;
    private readonly ToolTip _toolTip = new() { AutoPopDelay = 5000, InitialDelay = 350 };

    private bool _isErrorAlert;
    private bool _hasAlert;

    public NetworkClient? ConnectedClient { get; private set; }
    public RoomStateDto? InitialRoomState { get; private set; }

    public ConnectForm()
    {
        Text = "Bảng Trắng Cộng Tác Thời Gian Thực";
        ClientSize = new Size(496, 560);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = ModernTheme.BgApp;
        Font = new Font("Segoe UI", 10f);
        KeyPreview = true;

        // 1. Hero Header Gradient
        var header = new Panel { Dock = DockStyle.Top, Height = 104 };
        header.Paint += (_, e) =>
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var grad = new LinearGradientBrush(
                new Rectangle(0, 0, header.Width, header.Height),
                Color.FromArgb(67, 56, 202),
                Color.FromArgb(99, 102, 241),
                LinearGradientMode.ForwardDiagonal);
            g.FillRectangle(grad, header.ClientRectangle);

            var badgeRect = new RectangleF(24, 24, 52, 52);
            using var badgePath = ModernTheme.CreateRoundedRect(badgeRect, 14f);
            using var badgeBrush = new SolidBrush(Color.FromArgb(48, 255, 255, 255));
            g.FillPath(badgeBrush, badgePath);
            ModernIconDrawer.Draw(g, UiIcon.Pen, new RectangleF(37, 37, 26, 26), Color.White);
        };

        var lblTitle = new Label
        {
            Text = "BẢNG TRẮNG CỘNG TÁC",
            ForeColor = Color.White,
            BackColor = Color.Transparent,
            Font = new Font("Segoe UI", 15f, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(90, 26)
        };
        var lblSub = new Label
        {
            Text = "Lớp học trực tuyến thời gian thực · TCP/UDP",
            ForeColor = Color.FromArgb(224, 231, 255),
            BackColor = Color.Transparent,
            Font = new Font("Segoe UI", 9.5f),
            AutoSize = true,
            Location = new Point(92, 56)
        };
        header.Controls.AddRange(new Control[] { lblTitle, lblSub });
        Controls.Add(header);

        // 2. Thẻ nội dung bo góc ở giữa
        var card = new Panel
        {
            Location = new Point(22, 122),
            Size = new Size(452, 416),
            BackColor = ModernTheme.BgApp
        };
        card.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new RectangleF(0.5f, 0.5f, card.Width - 2f, card.Height - 2f);
            using var path = ModernTheme.CreateRoundedRect(rect, 14f);
            using var fill = new SolidBrush(ModernTheme.Surface);
            e.Graphics.FillPath(fill, path);
            using var border = new Pen(ModernTheme.Border, 1.2f);
            e.Graphics.DrawPath(border, path);
        };
        Controls.Add(card);

        int left = 22;
        int y = 20;

        // Hàng 1: IP, Quét LAN & Port
        card.Controls.Add(MakeFieldLabel("Địa chỉ máy chủ (IP)", left, y));
        card.Controls.Add(MakeFieldLabel("Cổng TCP", 310, y));
        y += 22;

        _txtHost = new ModernTextBox
        {
            Text = "127.0.0.1",
            Placeholder = "127.0.0.1",
            Location = new Point(left, y),
            Size = new Size(180, 38)
        };
        _btnScanLan = new ModernButton
        {
            Text = "Quét LAN",
            Icon = UiIcon.Search,
            Location = new Point(208, y),
            Size = new Size(96, 38),
            CornerRadius = 8,
            Font = new Font("Segoe UI", 8.6f, FontStyle.Bold)
        };
        _btnScanLan.Click += OnScanLanClick;

        var portBox = new Panel
        {
            Location = new Point(310, y),
            Size = new Size(120, 38),
            BackColor = ModernTheme.Surface,
            Padding = new Padding(10, 8, 8, 6)
        };
        portBox.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, 0.5f, portBox.Width - 2f, portBox.Height - 2f);
            using var p = ModernTheme.CreateRoundedRect(r, 8f);
            using var pen = new Pen(ModernTheme.BorderStrong, 1.1f);
            e.Graphics.DrawPath(pen, p);
        };
        _numPort = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 65535,
            Value = ProtocolConstants.DefaultTcpPort,
            BorderStyle = BorderStyle.None,
            Dock = DockStyle.Fill,
            Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
            ForeColor = ModernTheme.TextPrimary,
            BackColor = ModernTheme.Surface
        };
        portBox.Controls.Add(_numPort);
        card.Controls.Add(_txtHost);
        card.Controls.Add(_btnScanLan);
        card.Controls.Add(portBox);
        y += 50;

        // Hàng 2: Tên hiển thị
        card.Controls.Add(MakeFieldLabel("Tên hiển thị của bạn", left, y));
        y += 22;
        _txtName = new ModernTextBox
        {
            Text = Environment.UserName,
            MaxLength = 50,
            Placeholder = "Nhập họ tên...",
            Location = new Point(left, y),
            Size = new Size(408, 38)
        };
        card.Controls.Add(_txtName);
        y += 50;

        // Hàng 3: Vai trò (Segmented Toggle)
        card.Controls.Add(MakeFieldLabel("Vai trò tham gia", left, y));
        y += 24;
        _roleToggle = new ModernSegmentedToggle
        {
            Location = new Point(left, y),
            Size = new Size(408, 40)
        };
        _roleToggle.SelectionChanged += (_, _) => UpdateRoleMode();
        card.Controls.Add(_roleToggle);
        y += 52;

        // Hàng 4: Tên phòng hoặc Mã phòng
        _lblRoomInput = MakeFieldLabel("Tên phòng học", left, y);
        card.Controls.Add(_lblRoomInput);
        y += 22;
        _txtRoomInput = new ModernTextBox
        {
            Text = "Lớp học Lập trình mạng",
            MaxLength = 100,
            Location = new Point(left, y),
            Size = new Size(408, 38)
        };
        card.Controls.Add(_txtRoomInput);
        y += 48;

        // Khung thông báo trạng thái / lỗi
        _alertPanel = new Panel
        {
            Location = new Point(left, y),
            Size = new Size(408, 38),
            BackColor = ModernTheme.Surface,
            Visible = false,
            Padding = new Padding(12, 8, 12, 8)
        };
        _alertPanel.Paint += (_, e) =>
        {
            if (!_hasAlert) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, 0.5f, _alertPanel.Width - 2f, _alertPanel.Height - 2f);
            using var p = ModernTheme.CreateRoundedRect(r, 8f);
            using var bg = new SolidBrush(_isErrorAlert ? ModernTheme.DangerSoft : ModernTheme.PrimarySoft);
            e.Graphics.FillPath(bg, p);
        };
        _lblStatus = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            BackColor = Color.Transparent
        };
        _alertPanel.Controls.Add(_lblStatus);
        card.Controls.Add(_alertPanel);
        y += 46;

        // Nút kết nối chính
        _btnConnect = new ModernButton
        {
            Text = "Kết nối & Vào phòng",
            IsPrimary = true,
            CornerRadius = 10,
            Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
            Location = new Point(left, y),
            Size = new Size(408, 44)
        };
        _btnConnect.Click += OnConnectClick;
        card.Controls.Add(_btnConnect);

        _toolTip.SetToolTip(_txtHost, "Nhập IP máy chủ (127.0.0.1 nếu chạy cùng máy, hoặc IP LAN)");
        _toolTip.SetToolTip(_btnScanLan, "Gửi UDP Broadcast cổng 5002 để tự động tìm máy chủ trong LAN");
        _toolTip.SetToolTip(_numPort, "Cổng TCP máy chủ (mặc định 5000)");
        _toolTip.SetToolTip(_txtName, "Tên hiển thị bên cạnh con trỏ và trong danh sách thành viên");
        _toolTip.SetToolTip(_roleToggle, "Chuyển đổi giữa Giáo viên tạo phòng mới và Học sinh nhập mã");
        _toolTip.SetToolTip(_btnConnect, "Kết nối tới máy chủ và mở bảng trắng (Enter)");

        UpdateRoleMode();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Enter && _btnConnect.Enabled)
        {
            e.SuppressKeyPress = true;
            OnConnectClick(this, EventArgs.Empty);
        }
    }

    private void UpdateRoleMode()
    {
        if (_roleToggle.IsLeftSelected)
        {
            _lblRoomInput.Text = "Tên phòng học";
            _txtRoomInput.CharacterCasing = CharacterCasing.Normal;
            _txtRoomInput.MaxLength = 100;
            _txtRoomInput.Placeholder = "Nhập tên phòng học...";
            if (string.IsNullOrWhiteSpace(_txtRoomInput.Text) || _txtRoomInput.Text.Length == ProtocolConstants.RoomCodeLength)
                _txtRoomInput.Text = "Lớp học Lập trình mạng";
        }
        else
        {
            _lblRoomInput.Text = "Mã phòng (6 ký tự)";
            _txtRoomInput.CharacterCasing = CharacterCasing.Upper;
            _txtRoomInput.MaxLength = ProtocolConstants.RoomCodeLength;
            _txtRoomInput.Placeholder = "Ví dụ: K7M9P2";
            if (_txtRoomInput.Text == "Lớp học Lập trình mạng")
                _txtRoomInput.Text = string.Empty;
        }
    }

    private async void OnScanLanClick(object? sender, EventArgs e)
    {
        _btnScanLan.Enabled = false;
        ShowInfo("Đang quét máy chủ trong mạng LAN (UDP Broadcast :5002)...");
        try
        {
            var servers = await LanDiscoveryClient.DiscoverAsync(900);
            if (servers.Count == 0)
            {
                SetError("Không tìm thấy WhiteboardServer nào đang mở trong LAN.");
                return;
            }

            if (servers.Count == 1)
            {
                ApplyDiscoveredServer(servers[0]);
                return;
            }

            var menu = new ContextMenuStrip();
            foreach (var srv in servers)
            {
                var captured = srv;
                var item = new ToolStripMenuItem(captured.ToString());
                item.Click += (_, _) => ApplyDiscoveredServer(captured);
                menu.Items.Add(item);
            }
            menu.Show(_btnScanLan, new Point(0, _btnScanLan.Height));
            ShowInfo($"Tìm thấy {servers.Count} máy chủ, hãy chọn máy chủ cần kết nối.");
        }
        catch (Exception ex)
        {
            SetError($"Lỗi quét LAN: {ex.Message}");
        }
        finally
        {
            _btnScanLan.Enabled = true;
        }
    }

    private void ApplyDiscoveredServer(DiscoveredServer srv)
    {
        _txtHost.Text = srv.IpAddress;
        _numPort.Value = Math.Clamp(srv.TcpPort, (int)_numPort.Minimum, (int)_numPort.Maximum);
        ShowInfo($"Đã chọn máy chủ: {srv.MachineName} ({srv.IpAddress}:{srv.TcpPort})");
    }

    private async void OnConnectClick(object? sender, EventArgs e)
    {
        string host = _txtHost.Text.Trim();
        int port = (int)_numPort.Value;
        string displayName = _txtName.Text.Trim();
        string roomInput = _txtRoomInput.Text.Trim();
        Role role = _roleToggle.IsLeftSelected ? Role.Teacher : Role.Student;

        if (string.IsNullOrWhiteSpace(host))
        {
            SetError("Vui lòng nhập địa chỉ IP máy chủ.");
            return;
        }
        if (string.IsNullOrWhiteSpace(displayName))
        {
            SetError("Vui lòng nhập tên hiển thị.");
            return;
        }
        if (role == Role.Student && roomInput.Length != ProtocolConstants.RoomCodeLength)
        {
            SetError($"Mã phòng phải gồm đúng {ProtocolConstants.RoomCodeLength} ký tự.");
            return;
        }

        SetBusy(true, "Đang kết nối tới máy chủ...");
        NetworkClient? client = null;
        try
        {
            client = new NetworkClient();
            await client.ConnectAsync(host, port, displayName, role);

            if (role == Role.Teacher)
                await client.CreateRoomAsync(roomInput);
            else
                await client.JoinRoomAsync(roomInput);

            var deadline = Environment.TickCount64 + 6000;
            while (Environment.TickCount64 < deadline)
            {
                while (client.Events.TryDequeue(out var ev))
                {
                    switch (ev)
                    {
                        case RoomStateEvent rse:
                            ConnectedClient = client;
                            InitialRoomState = rse.State;
                            DialogResult = DialogResult.OK;
                            Close();
                            return;

                        case ErrorEvent err:
                            await client.DisposeAsync();
                            SetBusy(false, string.Empty);
                            SetError(err.Message);
                            return;

                        case DisconnectedEvent disc:
                            await client.DisposeAsync();
                            SetBusy(false, string.Empty);
                            SetError(disc.Reason);
                            return;
                    }
                }
                await Task.Delay(25);
            }

            await client.DisposeAsync();
            SetBusy(false, string.Empty);
            SetError("Hết thời gian chờ phản hồi từ máy chủ.");
        }
        catch (Exception ex)
        {
            if (client != null)
                await client.DisposeAsync();
            SetBusy(false, string.Empty);
            SetError($"Không thể kết nối: {ex.Message}");
        }
    }

    private void SetBusy(bool busy, string status)
    {
        _btnConnect.Enabled = !busy;
        _btnScanLan.Enabled = !busy;
        _txtHost.ReadOnlyMode = busy;
        _numPort.Enabled = !busy;
        _txtName.ReadOnlyMode = busy;
        _roleToggle.Enabled = !busy;
        _txtRoomInput.ReadOnlyMode = busy;

        ShowInfo(busy ? status : string.Empty);
    }

    private void ShowInfo(string message)
    {
        _hasAlert = !string.IsNullOrEmpty(message);
        _isErrorAlert = false;
        _alertPanel.Visible = _hasAlert;
        _lblStatus.ForeColor = ModernTheme.Primary;
        _lblStatus.BackColor = ModernTheme.PrimarySoft;
        _lblStatus.Text = message;
        _alertPanel.Invalidate();
    }

    private void SetError(string message)
    {
        _hasAlert = true;
        _isErrorAlert = true;
        _alertPanel.Visible = true;
        _lblStatus.ForeColor = ModernTheme.Danger;
        _lblStatus.BackColor = ModernTheme.DangerSoft;
        _lblStatus.Text = message;
        _alertPanel.Invalidate();
    }

    private static Label MakeFieldLabel(string text, int x, int y) => new()
    {
        Text = text,
        Location = new Point(x, y),
        AutoSize = true,
        BackColor = ModernTheme.Surface,
        ForeColor = ModernTheme.TextSecondary,
        Font = new Font("Segoe UI", 9f, FontStyle.Bold)
    };

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _toolTip.Dispose();
        base.Dispose(disposing);
    }
}
