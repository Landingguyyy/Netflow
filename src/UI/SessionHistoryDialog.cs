using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using NetTraffic.Core;

namespace NetTraffic.UI
{
    /// <summary>
    /// Per-network connection history: every session's time range, duration and
    /// received / sent bytes, scrollable with the mouse wheel.
    /// </summary>
    internal sealed class SessionHistoryDialog : DarkDialogBase
    {
        private readonly NetworkSummary _network;
        private readonly List<SessionRecord> _sessions;
        private readonly FlatButton _closeButton;
        private float _scroll;
        private int _hoverRow = -1;
        private const int HeaderHeight = 104;
        private const int RowHeight = 56;
        private const int FooterHeight = 64;

        public SessionHistoryDialog(NetworkSummary network, List<SessionRecord> sessions)
            : base("SESSION HISTORY // 连接历史", "连接历史")
        {
            _network = network;
            _sessions = sessions ?? new List<SessionRecord>();
            _sessions.Sort(delegate(SessionRecord a, SessionRecord b)
            {
                long left = a == null ? 0 : a.StartedUtc;
                long right = b == null ? 0 : b.StartedUtc;
                return right.CompareTo(left);
            });
            ClientSize = new Size(820, 560);
            ShowInTaskbar = false;
            _closeButton = new FlatButton("关闭", 104f, 36f);
            _closeButton.OutlineOnly = true;
            _closeButton.FillColor = Theme.Panel;
            _closeButton.BorderColor = Theme.Line;
            _closeButton.TextColor = Theme.Text;
            _closeButton.Location = new Point(820 - 28 - 104, 560 - 54);
            _closeButton.Click += delegate { Close(); };
            Controls.Add(_closeButton);
        }

        private int VisibleRows
        {
            get
            {
                int h = ClientSize.Height - HeaderHeight - FooterHeight;
                return Math.Max(1, h / RowHeight);
            }
        }

        private float MaxScroll
        {
            get
            {
                int h = ClientSize.Height - HeaderHeight - FooterHeight;
                return Math.Max(0f, _sessions.Count * (float)RowHeight - h);
            }
        }

        private static string FormatDate(SessionRecord s)
        {
            if (s == null || s.StartedUtc <= 0) return "—";
            DateTime dt = EpochTime.ToLocalTime(s.StartedUtc);
            if (dt.Date == DateTime.Today) return "今天 " + dt.ToString("MM-dd");
            return dt.ToString("yyyy-MM-dd");
        }

        private static string FormatTimeRange(SessionRecord s)
        {
            if (s == null || s.StartedUtc <= 0) return "—";
            DateTime start = EpochTime.ToLocalTime(s.StartedUtc);
            if (s.EndedUtc <= s.StartedUtc) return start.ToString("HH:mm") + " → 进行中";
            DateTime end = EpochTime.ToLocalTime(s.EndedUtc);
            if (end.Date == start.Date) return start.ToString("HH:mm") + " → " + end.ToString("HH:mm");
            return start.ToString("MM-dd HH:mm") + " → " + end.ToString("MM-dd HH:mm");
        }

        private static long SessionDuration(SessionRecord s)
        {
            if (s == null) return 0;
            long end = s.EndedUtc > 0 ? s.EndedUtc : EpochTime.NowUtc();
            return Math.Max(0, end - s.StartedUtc);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            base.OnPaint(e);
            PaintDialogChrome(g);
            string name = _network == null ? "未知网络" : ((_network.DisplayName ?? _network.RealName ?? _network.Key ?? "未知网络")
                + " · " + _sessions.Count + " 次连接");
            Theme.Left(g, name, Theme.Y(12f), Theme.Muted, new RectangleF(28f, 76f, ClientSize.Width - 56f, 22f));

            RectangleF header = new RectangleF(28f, HeaderHeight, ClientSize.Width - 56f, 38f);
            Theme.FillRound(g, header, 8f, Theme.Inset);
            float x = header.X + 16f;
            float w = header.Width - 32f;
            float col1 = w * 0.15f; // date
            float col2 = w * 0.29f; // time range
            float col3 = w * 0.14f; // duration
            float col4 = w * 0.14f; // rx
            float col5 = w * 0.14f; // tx
            float col6 = w - col1 - col2 - col3 - col4 - col5;
            Color headColor = Theme.Dim;
            Font headFont = Theme.Y(9.5f, FontStyle.Bold);
            Theme.Left(g, "日期", headFont, headColor, new RectangleF(x, header.Y, col1, header.Height));
            Theme.Left(g, "连接时段", headFont, headColor, new RectangleF(x + col1, header.Y, col2, header.Height));
            Theme.Left(g, "时长", headFont, headColor, new RectangleF(x + col1 + col2, header.Y, col3, header.Height));
            Theme.Left(g, "接收", headFont, headColor, new RectangleF(x + col1 + col2 + col3, header.Y, col4, header.Height));
            Theme.Left(g, "发送", headFont, headColor, new RectangleF(x + col1 + col2 + col3 + col4, header.Y, col5, header.Height));
            Theme.Left(g, "合计", headFont, headColor, new RectangleF(x + col1 + col2 + col3 + col4 + col5, header.Y, col6, header.Height));

            RectangleF body = new RectangleF(28f, HeaderHeight + 44f, ClientSize.Width - 56f, ClientSize.Height - HeaderHeight - 44f - FooterHeight + 6f);
            if (_sessions.Count == 0)
            {
                Theme.Center(g, "暂无连接明细", Theme.Y(13f), Theme.Muted, body, false);
                return;
            }

            float totalW = 16f + col1 + col2 + col3 + col4 + col5 + col6 + 14f;
            Region oldClip = g.Clip;
            g.SetClip(body);
            int first = Math.Max(0, (int)(_scroll / RowHeight));
            int visible = VisibleRows + 2;
            for (int i = first; i < _sessions.Count && i < first + visible; i++)
            {
                SessionRecord s = _sessions[i];
                float y = body.Y + i * RowHeight - _scroll;
                RectangleF row = new RectangleF(body.X, y + 2f, body.Width, RowHeight - 4f);
                if (_hoverRow == i)
                {
                    Theme.FillRound(g, row, 8f, Theme.PanelHover);
                }
                float tx = row.X + 16f;
                bool active = s.EndedUtc <= s.StartedUtc;
                Theme.Left(g, FormatDate(s), Theme.Y(11f), active ? Theme.Lime : Theme.Text, new RectangleF(tx, row.Y, col1 - 8f, row.Height));
                Theme.Left(g, FormatTimeRange(s), Theme.Y(11f), active ? Theme.Lime : Theme.Text, new RectangleF(tx + col1, row.Y, col2 - 8f, row.Height));
                Theme.Left(g, Theme.FormatDuration(SessionDuration(s)), Theme.Y(11f), Theme.Muted, new RectangleF(tx + col1 + col2, row.Y, col3 - 8f, row.Height));
                Theme.Left(g, Theme.FormatScaled(s.RxBytes, 1), Theme.Y(11f), Theme.Muted, new RectangleF(tx + col1 + col2 + col3, row.Y, col4 - 8f, row.Height));
                Theme.Left(g, Theme.FormatScaled(s.TxBytes, 1), Theme.Y(11f), Theme.Muted, new RectangleF(tx + col1 + col2 + col3 + col4, row.Y, col5 - 8f, row.Height));
                Theme.Left(g, Theme.FormatScaled(s.RxBytes + s.TxBytes, 1), Theme.Y(11f, FontStyle.Bold), Theme.Text,
                    new RectangleF(tx + col1 + col2 + col3 + col4 + col5, row.Y, col6 - 4f, row.Height));
                if (i < _sessions.Count - 1)
                {
                    using (Pen sep = new Pen(Theme.LineSoft, 1f))
                    {
                        g.DrawLine(sep, row.X + 16f, y + RowHeight, row.Right - 16f, y + RowHeight);
                    }
                }
            }
            g.Clip = oldClip;

            // Scrollbar
            if (_sessions.Count * RowHeight > body.Height)
            {
                float trackH = body.Height - 8f;
                float thumbH = Math.Max(28f, trackH * body.Height / (_sessions.Count * RowHeight));
                float ratio = MaxScroll <= 0f ? 0f : _scroll / MaxScroll;
                float thumbY = body.Y + 4f + (trackH - thumbH) * ratio;
                Theme.FillRound(g, new RectangleF(ClientSize.Width - 18f, body.Y + 4f, 4f, trackH), 2f, Theme.Inset);
                Theme.FillRound(g, new RectangleF(ClientSize.Width - 18f, thumbY, 4f, thumbH), 2f, Theme.LimeDim);
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            float next = _scroll - (e.Delta / 120f) * RowHeight * 1.5f;
            if (next < 0f) next = 0f;
            if (next > MaxScroll) next = MaxScroll;
            if (Math.Abs(next - _scroll) > 0.01f)
            {
                _scroll = next;
                Invalidate();
            }
            base.OnMouseWheel(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int index = -1;
            int bodyTop = HeaderHeight + 44;
            int bodyBottom = ClientSize.Height - FooterHeight + 6;
            if (e.Y >= bodyTop && e.Y < bodyBottom && e.X >= 28 && e.X <= ClientSize.Width - 28)
            {
                int idx = (int)((e.Y - bodyTop + _scroll) / RowHeight);
                if (idx >= 0 && idx < _sessions.Count) index = idx;
            }
            if (index != _hoverRow)
            {
                _hoverRow = index;
                Invalidate();
            }
            base.OnMouseMove(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                Close();
                return;
            }
            base.OnKeyDown(e);
        }
    }
}
