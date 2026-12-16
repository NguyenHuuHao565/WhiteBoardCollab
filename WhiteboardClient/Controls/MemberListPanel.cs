using System.Drawing.Drawing2D;
using WhiteboardShared.Enums;
using WhiteboardShared.Models;

namespace WhiteboardClient.Controls;

public enum MemberAction
{
    GrantDraw,
    RevokeDraw,
    Kick
}

/// <summary>
/// Danh sách thành viên thiết kế dạng thẻ bo góc hiện đại, hiển thị avatar chữ cái, huy hiệu [GV]/[HS],
/// quyền vẽ và trạng thái giơ tay xin phép.
/// </summary>
public sealed class MemberListPanel : ListBox
{
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _grantItem;
    private readonly ToolStripMenuItem _revokeItem;
    private readonly ToolStripMenuItem _kickItem;

    private ushort _myClientId;
    private ushort _hostId;

    public MemberListPanel()
    {
        DrawMode = DrawMode.OwnerDrawFixed;
        ItemHeight = 56;
        BorderStyle = BorderStyle.None;
        BackColor = ModernTheme.Surface;
        IntegralHeight = false;
        Font = new Font("Segoe UI", 9.5f);

        _grantItem = new ToolStripMenuItem("Cấp quyền vẽ");
        _revokeItem = new ToolStripMenuItem("Thu hồi quyền vẽ");
        _kickItem = new ToolStripMenuItem("Mời rời phòng");

        _grantItem.Click += (_, _) => RaiseAction(MemberAction.GrantDraw);
        _revokeItem.Click += (_, _) => RaiseAction(MemberAction.RevokeDraw);
        _kickItem.Click += (_, _) => RaiseAction(MemberAction.Kick);

        _menu = new ContextMenuStrip();
        _menu.Items.AddRange(new ToolStripItem[] { _grantItem, _revokeItem, new ToolStripSeparator(), _kickItem });
        ContextMenuStrip = _menu;

        _menu.Opening += (_, e) =>
        {
            if (_myClientId != _hostId || SelectedItem is not ParticipantInfo target || target.ClientId == _myClientId)
            {
                e.Cancel = true;
                return;
            }

            _grantItem.Visible = !target.CanDraw;
            _revokeItem.Visible = target.CanDraw;
        };
    }

    public event Action<ushort, MemberAction>? MemberActionRequested;

    public ParticipantInfo? SelectedMember => SelectedItem as ParticipantInfo;

    public void UpdateMembers(IEnumerable<ParticipantInfo> members, ushort myClientId, ushort hostId)
    {
        _myClientId = myClientId;
        _hostId = hostId;

        ushort? prevSelectedId = (SelectedItem as ParticipantInfo)?.ClientId;

        BeginUpdate();
        Items.Clear();
        var sorted = members
            .OrderByDescending(m => m.ClientId == hostId)
            .ThenByDescending(m => m.IsHandRaised)
            .ThenBy(m => m.DisplayName, StringComparer.CurrentCultureIgnoreCase);

        foreach (var m in sorted)
        {
            int idx = Items.Add(m);
            if (prevSelectedId == m.ClientId)
                SelectedIndex = idx;
        }
        EndUpdate();
    }

    private void RaiseAction(MemberAction action)
    {
        if (SelectedItem is ParticipantInfo target && target.ClientId != _myClientId)
            MemberActionRequested?.Invoke(target.ClientId, action);
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= Items.Count)
            return;

        if (Items[e.Index] is not ParticipantInfo m)
            return;

        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        using (var clearBrush = new SolidBrush(ModernTheme.Surface))
            g.FillRectangle(clearBrush, e.Bounds);

        bool isSelected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
        var cardRect = new RectangleF(e.Bounds.Left + 2, e.Bounds.Top + 3, e.Bounds.Width - 6, e.Bounds.Height - 6);
        using (var cardPath = ModernTheme.CreateRoundedRect(cardRect, 9f))
        {
            Color cardBg = isSelected ? ModernTheme.PrimarySoft : ModernTheme.SurfaceMuted;
            Color cardBorder = isSelected ? ModernTheme.PrimaryBorder : ModernTheme.Border;
            using (var bgBrush = new SolidBrush(cardBg))
                g.FillPath(bgBrush, cardPath);
            using (var borderPen = new Pen(cardBorder, 1f))
                g.DrawPath(borderPen, cardPath);
        }

        // Avatar tròn với chữ cái đầu
        const int avatarSize = 32;
        var avatarRect = new RectangleF(cardRect.Left + 9, cardRect.Top + (cardRect.Height - avatarSize) / 2f, avatarSize, avatarSize);
        using (var avatarBrush = new SolidBrush(Color.FromArgb(m.CursorColor)))
            g.FillEllipse(avatarBrush, avatarRect);

        string initials = GetInitials(m.DisplayName);
        using (var initFont = new Font("Segoe UI", 9.5f, FontStyle.Bold))
        using (var whiteBrush = new SolidBrush(Color.White))
        using (var sfCenter = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            g.DrawString(initials, initFont, whiteBrush, avatarRect, sfCenter);

        // Tên hiển thị
        bool isHostMember = m.ClientId == _hostId || m.Role == Role.Teacher;
        string selfTag = m.ClientId == _myClientId ? " (Bạn)" : string.Empty;
        string title = $"{m.DisplayName}{selfTag}";

        float textLeft = avatarRect.Right + 10f;
        using var nameFont = new Font("Segoe UI", 9.2f, FontStyle.Bold);
        using var nameBrush = new SolidBrush(ModernTheme.TextPrimary);
        var nameRect = new RectangleF(textLeft, cardRect.Top + 6f, cardRect.Right - textLeft - 8f, 18f);
        using var sfClip = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        g.DrawString(title, nameFont, nameBrush, nameRect, sfClip);

        // Huy hiệu vai trò [GV] / [HS] và trạng thái quyền vẽ
        string roleText = isHostMember ? "GV" : "HS";
        Color roleBg = isHostMember ? ModernTheme.PrimarySoft : ModernTheme.Border;
        Color roleFg = isHostMember ? ModernTheme.Primary : ModernTheme.TextSecondary;
        float badgeY = cardRect.Top + 27f;

        float nextX = DrawPill(g, textLeft, badgeY, roleText, roleBg, roleFg);

        if (m.IsHandRaised)
        {
            DrawPill(g, nextX + 5f, badgeY, "✋ Xin vẽ", ModernTheme.WarningSoft, Color.FromArgb(146, 64, 14));
        }
        else if (m.CanDraw)
        {
            DrawPill(g, nextX + 5f, badgeY, "● Được vẽ", ModernTheme.SuccessSoft, ModernTheme.Success);
        }
        else
        {
            DrawPill(g, nextX + 5f, badgeY, "Chỉ xem", Color.FromArgb(241, 245, 249), ModernTheme.TextMuted);
        }
    }

    private static float DrawPill(Graphics g, float x, float y, string text, Color bg, Color fg)
    {
        using var font = new Font("Segoe UI", 7.6f, FontStyle.Bold);
        SizeF size = g.MeasureString(text, font);
        var rect = new RectangleF(x, y, size.Width + 10f, 17f);
        using var path = ModernTheme.CreateRoundedRect(rect, 5f);
        using (var bgBrush = new SolidBrush(bg))
            g.FillPath(bgBrush, path);
        using (var fgBrush = new SolidBrush(fg))
        using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            g.DrawString(text, font, fgBrush, rect, sf);
        return rect.Right;
    }

    private static string GetInitials(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "?";
        var parts = name.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 1)
            return char.ToUpperInvariant(parts[0][0]).ToString();
        return string.Concat(char.ToUpperInvariant(parts[0][0]), char.ToUpperInvariant(parts[^1][0]));
    }
}
