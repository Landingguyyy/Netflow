using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using NetTraffic.Core;

namespace NetTraffic.UI
{
    internal sealed partial class DashboardView
    {
        /// <summary>Compact history row: only the network name and today's use.
        /// Cumulative and time statistics live in the hover bubble.</summary>
        private void DrawHistoryRow(Graphics g, NetworkSummary n, RectangleF r, bool compactW, bool compactH, bool isLatestHistorical)
        {
            bool current = n.IsCurrent;
            bool hovered = string.Equals(_hoverRowKey, n.Key, StringComparison.Ordinal);
            Color fill;
            Color border;
            if (current)
            {
                fill = Color.FromArgb(15, 21, 16);
                border = Color.FromArgb(58, 82, 28);
            }
            else if (isLatestHistorical)
            {
                fill = Theme.PanelWarm;
                border = Color.FromArgb(74, 51, 27);
            }
            else
            {
                fill = hovered ? Theme.PanelHover : Theme.Panel;
                border = hovered ? Color.FromArgb(40, 54, 70) : Theme.Line;
            }
            Theme.DrawPanel(g, r, 11f, fill, border);

            if (current || isLatestHistorical)
            {
                Color accent = current ? Theme.Lime : Theme.Orange;
                Theme.FillRound(g, new RectangleF(r.X + 1f, r.Y + 12f, 3f, r.Height - 24f), 1.5f, accent);
            }

            float todayColW = Math.Max(140f, r.Width * 0.24f);
            // Align the usage column with the "今日用量" header above the list.
            float rightX = r.Right - 16f - todayColW;
            // Names align with the "网络" column header; the leading icon is gone.
            float nameX = r.X + 16f;

            string badge = current ? "当前网络" : (isLatestHistorical ? "上一个网络" : null);
            float badgeW = 0f;
            Font badgeFont = Theme.Y(9f, FontStyle.Bold);
            if (badge != null)
            {
                Size bs = Theme.Measure(badge, badgeFont);
                badgeW = bs.Width + 14f;
            }
            float maxNameW = Math.Max(40f, rightX - nameX - 18f - (badge != null ? badgeW + 8f : 0f));
            string name = n.DisplayName ?? "";
            Font nameFont = Theme.Y(compactH ? 14.5f : 16f, FontStyle.Bold);
            float nameTop = r.Y + (compactH ? 13f : 16f);
            Theme.Left(g, name, nameFont, Theme.Text, new RectangleF(nameX, nameTop, maxNameW, 23f));
            Size ns = Theme.Measure(name, nameFont);
            float drawnNameW = Math.Min(ns.Width, maxNameW);
            _nameHits.Add(new NameHit { Key = n.Key, Rect = new RectangleF(nameX, nameTop, Math.Max(24f, drawnNameW + 4f), 22f) });
            if (n.IsCustom)
            {
                float px = nameX + Math.Min(drawnNameW + 5f, maxNameW - 14f);
                DrawPencil(g, px, nameTop + 6f, Theme.Muted);
            }
            if (badge != null)
            {
                RectangleF br = new RectangleF(nameX + maxNameW + 6f, nameTop + 2f, badgeW, 18f);
                if (current)
                {
                    Theme.FillRound(g, br, 4f, Theme.Alpha(Theme.Lime, 24));
                    Theme.DrawRound(g, br, 4f, Theme.Alpha(Theme.Lime, 115), 1f);
                    Theme.Center(g, badge, badgeFont, Theme.Lime, br, false);
                }
                else
                {
                    Theme.FillRound(g, br, 4f, Theme.Alpha(Theme.Orange, 22));
                    Theme.DrawRound(g, br, 4f, Theme.Alpha(Theme.Orange, 110), 1f);
                    Theme.Center(g, badge, badgeFont, Theme.Orange, br, false);
                }
            }

            string sub = Theme.KindLabel(n.Kind) + " · 已连接 " + Math.Max(0, n.ConnectionCount) + " 次";
            string bssid = NetworkKeys.GetBssid(n.Key);
            if (bssid.Length > 0 && HasDuplicateRealName(n))
                sub += " · AP " + bssid;
            if (n.IsCustom) sub += " · 自定义名称";
            if (current) sub += " · 计量中";
            else if (isLatestHistorical) sub += " · 已自动保存";
            Theme.Left(g, sub, Theme.Y(9.5f), current ? Theme.LimeDim : Theme.Muted,
                new RectangleF(nameX, nameTop + (compactH ? 23f : 25f), Math.Max(80f, rightX - nameX - 12f), 16f));

            // Today's usage is the only figure kept on the main list.
            long todayTotal = n.TodayRxBytes + n.TodayTxBytes;
            Font valueFont = Theme.D(compactH ? 16f : 18f, FontStyle.Bold);
            float valueTop = r.Y + (compactH ? 20f : 23f);
            Theme.Left(g, Theme.FormatScaled(todayTotal, 1), valueFont, current ? Theme.Lime : Theme.Text,
                new RectangleF(rightX, valueTop, todayColW, 24f));
            Theme.Left(g, "↓ " + Theme.FormatScaled(n.TodayRxBytes, 1) + "  ↑ " + Theme.FormatScaled(n.TodayTxBytes, 1),
                Theme.Y(9.5f), Theme.Dim, new RectangleF(rightX, valueTop + (compactH ? 24f : 26f), todayColW, 16f));
        }

        private bool HasDuplicateRealName(NetworkSummary n)
        {
            if (n == null || _snapshot == null || _snapshot.Networks == null) return false;
            string real = n.RealName ?? n.DisplayName ?? "";
            if (real.Length == 0) return false;
            foreach (NetworkSummary other in _snapshot.Networks)
            {
                if (other == null || string.Equals(other.Key, n.Key, StringComparison.Ordinal)) continue;
                string otherReal = other.RealName ?? other.DisplayName ?? "";
                if (string.Equals(otherReal, real, StringComparison.Ordinal)
                    && NetworkKeys.GetBssid(other.Key).Length > 0)
                    return true;
            }
            return false;
        }

        private RectangleF GetRowRect(Point p)
        {
            if (_snapshot.Networks == null || _snapshot.Networks.Count == 0) return RectangleF.Empty;
            if (p.X < _padL || p.X > _padL + _contentW || p.Y < _rowsTop || p.Y >= _rowsBottom) return RectangleF.Empty;
            float stride = _rowH + _rowGap;
            if (stride <= 0f) return RectangleF.Empty;
            int startIndex = (int)Math.Round(_historyScroll / stride);
            float y = p.Y - _rowsTop;
            int visibleIndex = (int)Math.Floor(y / stride);
            int index = startIndex + visibleIndex;
            if (index < 0 || index >= _snapshot.Networks.Count) return RectangleF.Empty;
            float within = y - visibleIndex * stride;
            if (within > _rowH) return RectangleF.Empty;
            return new RectangleF(_padL, _rowsTop + visibleIndex * stride, _contentW, _rowH);
        }

        private void ShowBubble(string key, Point clientPoint)
        {
            NetworkSummary n = FindNetwork(key);
            if (n == null) return;
            RectangleF row = GetRowRect(clientPoint);
            if (row.IsEmpty) return;
            _bubble.UpdateNetwork(n);
            Point anchor = PointToScreen(new Point((int)row.X, (int)row.Y));
            Rectangle area = Screen.FromControl(this).WorkingArea;
            int x = anchor.X + 4;
            int y = anchor.Y - _bubble.Height - 8;
            if (y < area.Top + 8) y = anchor.Y + (int)row.Height + 8;
            if (y + _bubble.Height > area.Bottom - 8) y = area.Bottom - _bubble.Height - 8;
            if (y < area.Top + 8) y = area.Top + 8;
            if (x + _bubble.Width > area.Right - 8) x = area.Right - _bubble.Width - 8;
            if (x < area.Left + 8) x = area.Left + 8;
            _bubble.Location = new Point(x, y);
            _bubbleKey = key;
            if (!_bubble.Visible)
            {
                Form owner = FindForm();
                if (owner != null) _bubble.Show(owner);
                else _bubble.Show();
            }
        }

        private void HideBubble()
        {
            _bubbleKey = null;
            if (_bubble != null && _bubble.Visible) _bubble.Hide();
        }
    }
}
