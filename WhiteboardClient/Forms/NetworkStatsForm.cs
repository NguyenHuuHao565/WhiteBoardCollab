using System.Drawing.Drawing2D;
using WhiteboardClient.Controls;
using WhiteboardClient.Networking;

namespace WhiteboardClient.Forms;

/// <summary>
/// Cửa sổ giám sát gói tin TCP/UDP và hiệu quả nén tọa độ theo thời gian thực dùng cho minh họa kỹ thuật mạng.
/// </summary>
public sealed class NetworkStatsForm : Form
{
    private readonly NetworkClient _network;
    private readonly Func<int> _fpsProvider;
    private readonly System.Windows.Forms.Timer _refreshTimer;

    private readonly Label _lblRtt;
    private readonly Label _lblFps;
    private readonly Label _lblTcpCounts;
    private readonly Label _lblUdpCounts;
    private readonly Label _lblUdpDropped;
    private readonly Label _lblTotalBytes;
    private readonly Label _lblCompressionSummary;
    private readonly Panel _compressionBar;
    private float _savedRatio;

    public NetworkStatsForm(NetworkClient network, Func<int> fpsProvider)
    {
        _network = network;
        _fpsProvider = fpsProvider;

        Text = "Giám sát Mạng & Hiệu quả Nén (Live Inspector)";
        ClientSize = new Size(430, 392);
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = ModernTheme.BgApp;
        Font = new Font("Segoe UI", 9.5f);
        TopMost = false;

        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = 52,
            BackColor = ModernTheme.Primary,
            Padding = new Padding(16, 12, 16, 10)
        };
        header.Controls.Add(new Label
        {
            Text = "THỐNG KÊ MẠNG TRỰC TIẾP (TCP / UDP)",
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(16, 15)
        });
        Controls.Add(header);

        var card = new Panel
        {
            Location = new Point(14, 66),
            Size = new Size(402, 312),
            BackColor = ModernTheme.BgApp
        };
        card.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, 0.5f, card.Width - 2f, card.Height - 2f);
            using var p = ModernTheme.CreateRoundedRect(r, 12f);
            using var bg = new SolidBrush(ModernTheme.Surface);
            e.Graphics.FillPath(bg, p);
            using var border = new Pen(ModernTheme.Border, 1.1f);
            e.Graphics.DrawPath(border, p);
        };
        Controls.Add(card);

        int y = 16;
        _lblRtt = AddMetricRow(card, "Độ trễ khứ hồi (Ping / RTT):", "-- ms", ref y, ModernTheme.Primary);
        _lblFps = AddMetricRow(card, "Tốc độ khung hình GDI+:", "-- FPS", ref y, ModernTheme.Success);
        _lblTcpCounts = AddMetricRow(card, "Gói tin TCP (Gửi / Nhận):", "0 / 0", ref y, ModernTheme.TextPrimary);
        _lblUdpCounts = AddMetricRow(card, "Gói tin UDP (Gửi / Nhận):", "0 / 0", ref y, ModernTheme.TextPrimary);
        _lblUdpDropped = AddMetricRow(card, "UDP bị loại do cũ/trùng (RFC 1982):", "0 gói", ref y, ModernTheme.Warning);
        _lblTotalBytes = AddMetricRow(card, "Tổng lưu lượng (Gửi / Nhận):", "0 KB / 0 KB", ref y, ModernTheme.TextSecondary);

        y += 6;
        card.Controls.Add(new Panel
        {
            Location = new Point(16, y),
            Size = new Size(370, 1),
            BackColor = ModernTheme.Border
        });
        y += 12;

        card.Controls.Add(new Label
        {
            Text = "SO SÁNH NÉN TỌA ĐỘ (DELTA + ZIGZAG + VARINT)",
            Location = new Point(16, y),
            AutoSize = true,
            Font = new Font("Segoe UI", 8.2f, FontStyle.Bold),
            ForeColor = ModernTheme.Primary,
            BackColor = ModernTheme.Surface
        });
        y += 22;

        _lblCompressionSummary = new Label
        {
            Text = "Chưa có dữ liệu tọa độ (hãy thử vẽ lên bảng)...",
            Location = new Point(16, y),
            Size = new Size(370, 38),
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            ForeColor = ModernTheme.TextPrimary,
            BackColor = ModernTheme.Surface
        };
        card.Controls.Add(_lblCompressionSummary);
        y += 42;

        _compressionBar = new Panel
        {
            Location = new Point(16, y),
            Size = new Size(370, 16),
            BackColor = ModernTheme.Surface
        };
        _compressionBar.Paint += (_, e) =>
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var track = new RectangleF(0, 0, _compressionBar.Width - 1, _compressionBar.Height - 1);
            using (var tp = ModernTheme.CreateRoundedRect(track, 6f))
            using (var tb = new SolidBrush(ModernTheme.Border))
                g.FillPath(tb, tp);

            float fillW = Math.Clamp(_savedRatio, 0f, 1f) * (_compressionBar.Width - 1);
            if (fillW > 4f)
            {
                using var fp = ModernTheme.CreateRoundedRect(new RectangleF(0, 0, fillW, _compressionBar.Height - 1), 6f);
                using var fb = new SolidBrush(ModernTheme.Success);
                g.FillPath(fb, fp);
            }
        };
        card.Controls.Add(_compressionBar);

        _refreshTimer = new System.Windows.Forms.Timer { Interval = 250 };
        _refreshTimer.Tick += (_, _) => UpdateStats();
        _refreshTimer.Start();
        UpdateStats();
    }

    private void UpdateStats()
    {
        var s = _network.GetStatsSnapshot();
        _lblRtt.Text = $"{s.CurrentRttMs} ms";
        _lblFps.Text = $"{_fpsProvider()} FPS";
        _lblTcpCounts.Text = $"{s.TcpPacketsSent:N0} / {s.TcpPacketsReceived:N0}";
        _lblUdpCounts.Text = $"{s.UdpPacketsSent:N0} / {s.UdpPacketsReceived:N0}";
        _lblUdpDropped.Text = $"{s.UdpDroppedOutOfOrder:N0} gói";
        _lblTotalBytes.Text = $"{s.BytesSentTotal / 1024.0:F1} KB / {s.BytesRecvTotal / 1024.0:F1} KB";

        if (s.EstimatedJsonCoordBytes > 0)
        {
            double ratio = (double)s.ActualCompressedCoordBytes / s.EstimatedJsonCoordBytes;
            double savedPct = Math.Max(0, (1.0 - ratio) * 100.0);
            _savedRatio = (float)(savedPct / 100.0);
            _lblCompressionSummary.Text =
                $"JSON ước tính: {s.EstimatedJsonCoordBytes / 1024.0:F2} KB  →  Nhị phân nén: {s.ActualCompressedCoordBytes / 1024.0:F2} KB\n" +
                $"Tiết kiệm được: {savedPct:F1}% băng thông tọa độ";
            _compressionBar.Invalidate();
        }
    }

    private static Label AddMetricRow(Panel parent, string label, string value, ref int y, Color valueColor)
    {
        parent.Controls.Add(new Label
        {
            Text = label,
            Location = new Point(16, y),
            AutoSize = true,
            ForeColor = ModernTheme.TextSecondary,
            BackColor = ModernTheme.Surface,
            Font = new Font("Segoe UI", 9f)
        });
        var valLbl = new Label
        {
            Text = value,
            Location = new Point(228, y),
            Size = new Size(158, 22),
            TextAlign = ContentAlignment.MiddleRight,
            ForeColor = valueColor,
            BackColor = ModernTheme.Surface,
            Font = new Font("Segoe UI", 9.2f, FontStyle.Bold)
        };
        parent.Controls.Add(valLbl);
        y += 28;
        return valLbl;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _refreshTimer.Stop();
        _refreshTimer.Dispose();
        base.OnFormClosing(e);
    }
}
