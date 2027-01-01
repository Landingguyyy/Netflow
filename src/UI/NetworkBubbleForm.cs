using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using NetTraffic.Core;

namespace NetTraffic.UI
{
    /// <summary>
    /// Small hover bubble that carries the cumulative and time statistics of one
    /// network, keeping the main dashboard focused on live information. For the
    /// current network the live session (elapsed time and bytes) is shown first.
    /// </summary>
    internal sealed class NetworkBubbleForm : Form
    {
        private NetworkSummary _network;

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
                cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW
                return cp;
            }
        }

        public NetworkBubbleForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Theme.App;
            DoubleBuffered = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            ClientSize = new Size(398, 384);
        }

        public void UpdateNetwork(NetworkSummary network)
        {
            _network = network;
            int wanted = network != null && network.IsCurrent ? 448 : 384;
            if (ClientSize.Height != wanted)
            {
                ClientSize = new Size(398, wanted);
            }
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.App);
        }

        private static string FormatLocal(long utc)
        {
            if (utc <= 0) return "—";
            DateTime t = EpochTime.ToLocalTime(utc);
            if (t.Date == DateTime.Today) return "今天 " + t.ToString("HH:mm");
            if (t.Year == DateTime.Now.Year) return t.ToString("MM-dd HH:mm");
            return t.ToString("yyyy-MM-dd HH:mm");
        }

        private static string FormatDuration(long seconds)
        {
            if (seconds <= 0) return "—";
            return Theme.FormatDuration(seconds);
        }

        private static string FormatScaled(long bytes)
        {
            return Theme.FormatScaled(bytes, 1);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Bg);
            Theme.FillRound(g, new RectangleF(1f, 1f, ClientSize.Width - 2f, ClientSize.Height - 2f), 13f, Theme.Panel);
            Theme.DrawRound(g, new RectangleF(1f, 1f, ClientSize.Width - 2f, ClientSize.Height - 2f), 13f, Theme.Line, 1f);
            // A small lime accent marks this as a detail bubble.
            Theme.FillRound(g, new RectangleF(1f, 22f, 3f, 48f), 1.5f, Theme.Lime);

            NetworkSummary n = _network;
            Theme.Left(g, "网络详情", Theme.Y(9.5f, FontStyle.Bold), Theme.Lime,
                new RectangleF(20f, 16f, 180f, 18f));
            if (n == null)
            {
                Theme.Left(g, "没有可显示的网络", Theme.Y(11f), Theme.Muted, new RectangleF(20f, 70f, 350f, 22f));
                return;
            }

            string badge = n.IsCurrent ? "当前连接" : "历史网络";
            Color badgeColor = n.IsCurrent ? Theme.Lime : Theme.Muted;
            using (GraphicsPath bp = Theme.RoundRect(new RectangleF(ClientSize.Width - 102f, 14f, 82f, 22f), 11f))
            using (SolidBrush bb = new SolidBrush(n.IsCurrent ? Color.FromArgb(28, 36, 22) : Theme.Inset))
            using (Pen bpen = new Pen(n.IsCurrent ? Theme.LimeDim : Theme.Line, 1f))
            {
                g.FillPath(bb, bp);
                g.DrawPath(bpen, bp);
            }
            Theme.Center(g, badge, Theme.Y(9f, FontStyle.Bold), badgeColor, new RectangleF(ClientSize.Width - 102f, 14f, 82f, 22f), false);

            string name = string.IsNullOrEmpty(n.DisplayName) ? (n.RealName ?? n.Key ?? "") : n.DisplayName;
            Theme.Left(g, name, Theme.Y(17f, FontStyle.Bold), Theme.Text, new RectangleF(20f, 39f, 358f, 28f));
            string sub = Theme.KindLabel(n.Kind) + " · 连接 " + n.ConnectionCount + " 次";
            if (n.IsCustom && !string.IsNullOrEmpty(n.RealName))
                sub += " · 真实名称：" + n.RealName;
            Theme.Left(g, sub, Theme.Y(9.5f), Theme.Muted, new RectangleF(20f, 69f, 358f, 18f));

            float x1 = 20f, x2 = 208f;
            if (n.IsCurrent)
            {
                using (Pen sep = new Pen(Theme.LineSoft, 1f))
                {
                    g.DrawLine(sep, 20f, 97f, ClientSize.Width - 20f, 97f);
                    g.DrawLine(sep, 20f, 174f, ClientSize.Width - 20f, 174f);
                    g.DrawLine(sep, 20f, 250f, ClientSize.Width - 20f, 250f);
                    g.DrawLine(sep, 20f, 342f, ClientSize.Width - 20f, 342f);
                }

                // Live session comes first for the current network.
                Theme.Left(g, "本次已用时长", Theme.Y(9.5f), Theme.Muted, new RectangleF(x1, 109f, 170f, 16f));
                Theme.Left(g, "本次已用流量", Theme.Y(9.5f), Theme.Muted, new RectangleF(x2, 109f, 170f, 16f));
                string liveDur = n.CurrentSessionDurationSeconds <= 0 ? "刚刚" : Theme.FormatDuration(n.CurrentSessionDurationSeconds);
                Theme.Left(g, liveDur, Theme.Y(13.5f, FontStyle.Bold), Theme.Text, new RectangleF(x1, 127f, 176f, 23f));
                Theme.Left(g, FormatScaled(n.SessionRxBytes + n.SessionTxBytes), Theme.Y(13.5f, FontStyle.Bold), Theme.Text,
                    new RectangleF(x2, 127f, 170f, 23f));
                Theme.Left(g, "本次连接中", Theme.Y(9f), Theme.Dim, new RectangleF(x1, 153f, 176f, 16f));
                Theme.Left(g, "接收 " + FormatScaled(n.SessionRxBytes) + " · 发送 " + FormatScaled(n.SessionTxBytes),
                    Theme.Y(9f), Theme.Dim, new RectangleF(x2, 153f, 170f, 16f));

                // Previous session still available below when it exists.
                Theme.Left(g, "上次断开时间", Theme.Y(9.5f), Theme.Muted, new RectangleF(x1, 186f, 170f, 16f));
                Theme.Left(g, "上次使用时长", Theme.Y(9.5f), Theme.Muted, new RectangleF(x2, 186f, 170f, 16f));
                string lastDisc = n.LastDisconnectedUtc > 0 ? FormatLocal(n.LastDisconnectedUtc) : "尚未断开";
                string lastDur = n.HasSession && n.LastSessionDurationSeconds > 0 ? FormatDuration(n.LastSessionDurationSeconds) : "—";
                Theme.Left(g, lastDisc, Theme.Y(13.5f, FontStyle.Bold), Theme.Text, new RectangleF(x1, 204f, 176f, 23f));
                Theme.Left(g, lastDur, Theme.Y(13.5f, FontStyle.Bold), Theme.Text, new RectangleF(x2, 204f, 170f, 23f));
                string discSub = n.LastSessionStartedUtc > 0 && n.LastSessionEndedUtc > 0
                    ? Theme.FormatClockRange(n.LastSessionStartedUtc, n.LastSessionEndedUtc)
                    : "当前连接中";
                Theme.Left(g, discSub, Theme.Y(9f), Theme.Dim, new RectangleF(x1, 230f, 176f, 16f));
                Theme.Left(g, n.HasSession ? "最近一次连接" : "断开后开始计时", Theme.Y(9f), Theme.Dim,
                    new RectangleF(x2, 230f, 170f, 16f));

                Theme.Left(g, "累计计量", Theme.Y(9.5f), Theme.Muted, new RectangleF(20f, 262f, 200f, 16f));
                Theme.Left(g, FormatScaled(n.TotalRxBytes + n.TotalTxBytes), Theme.Y(25f, FontStyle.Bold), Theme.Lime,
                    new RectangleF(20f, 278f, 358f, 38f));
                Theme.Left(g, "接收 " + FormatScaled(n.TotalRxBytes) + "  ·  发送 " + FormatScaled(n.TotalTxBytes),
                    Theme.Y(9.5f), Theme.Muted, new RectangleF(20f, 319f, 358f, 17f));

                Theme.Left(g, "平均用量", Theme.Y(9.5f), Theme.Muted, new RectangleF(x1, 354f, 170f, 16f));
                Theme.Left(g, "上次用量", Theme.Y(9.5f), Theme.Muted, new RectangleF(x2, 354f, 170f, 16f));
                Theme.Left(g, FormatScaled(n.AveragePerConnectionBytes) + " / 次", Theme.Y(13f, FontStyle.Bold), Theme.Text,
                    new RectangleF(x1, 371f, 176f, 23f));
                string lastUse = n.HasSession ? FormatScaled(n.LastSessionRxBytes + n.LastSessionTxBytes) : "—";
                Theme.Left(g, lastUse, Theme.Y(13f, FontStyle.Bold), Theme.Text, new RectangleF(x2, 371f, 170f, 23f));
                Theme.Left(g, "日均 " + FormatScaled(n.AveragePerDayBytes), Theme.Y(9f), Theme.Dim,
                    new RectangleF(x1, 397f, 176f, 16f));
                string lastSub = n.HasSession
                    ? "接收 " + FormatScaled(n.LastSessionRxBytes) + " · 发送 " + FormatScaled(n.LastSessionTxBytes)
                    : "无记录";
                Theme.Left(g, lastSub, Theme.Y(9f), Theme.Dim, new RectangleF(x2, 397f, 170f, 16f));
            }
            else
            {
                using (Pen sep = new Pen(Theme.LineSoft, 1f))
                {
                    g.DrawLine(sep, 20f, 97f, ClientSize.Width - 20f, 97f);
                    g.DrawLine(sep, 20f, 178f, ClientSize.Width - 20f, 178f);
                    g.DrawLine(sep, 20f, 270f, ClientSize.Width - 20f, 270f);
                }

                // 上次断开时间 / 上次使用时长
                Theme.Left(g, "上次断开时间", Theme.Y(9.5f), Theme.Muted, new RectangleF(x1, 109f, 170f, 16f));
                Theme.Left(g, "上次使用时长", Theme.Y(9.5f), Theme.Muted, new RectangleF(x2, 109f, 170f, 16f));
                string lastDisc = n.LastDisconnectedUtc > 0 ? FormatLocal(n.LastDisconnectedUtc) : "无断开记录";
                string lastDur = n.HasSession && n.LastSessionDurationSeconds > 0 ? FormatDuration(n.LastSessionDurationSeconds) : "—";
                Theme.Left(g, lastDisc, Theme.Y(13.5f, FontStyle.Bold), Theme.Text, new RectangleF(x1, 127f, 176f, 23f));
                Theme.Left(g, lastDur, Theme.Y(13.5f, FontStyle.Bold), Theme.Text, new RectangleF(x2, 127f, 170f, 23f));
                string discSub = n.LastSessionStartedUtc > 0 && n.LastSessionEndedUtc > 0
                    ? Theme.FormatClockRange(n.LastSessionStartedUtc, n.LastSessionEndedUtc)
                    : "—";
                string durSub = n.HasSession ? "最近一次连接" : "无时长记录";
                Theme.Left(g, discSub, Theme.Y(9f), Theme.Dim, new RectangleF(x1, 153f, 176f, 16f));
                Theme.Left(g, durSub, Theme.Y(9f), Theme.Dim, new RectangleF(x2, 153f, 170f, 16f));

                // 累计计量
                Theme.Left(g, "累计计量", Theme.Y(9.5f), Theme.Muted, new RectangleF(20f, 190f, 200f, 16f));
                Theme.Left(g, FormatScaled(n.TotalRxBytes + n.TotalTxBytes), Theme.Y(25f, FontStyle.Bold), Theme.Lime,
                    new RectangleF(20f, 206f, 358f, 38f));
                Theme.Left(g, "接收 " + FormatScaled(n.TotalRxBytes) + "  ·  发送 " + FormatScaled(n.TotalTxBytes),
                    Theme.Y(9.5f), Theme.Muted, new RectangleF(20f, 247f, 358f, 17f));

                // 平均用量 / 上次用量
                Theme.Left(g, "平均用量", Theme.Y(9.5f), Theme.Muted, new RectangleF(x1, 282f, 170f, 16f));
                Theme.Left(g, "上次用量", Theme.Y(9.5f), Theme.Muted, new RectangleF(x2, 282f, 170f, 16f));
                Theme.Left(g, FormatScaled(n.AveragePerConnectionBytes) + " / 次", Theme.Y(13f, FontStyle.Bold), Theme.Text,
                    new RectangleF(x1, 299f, 176f, 23f));
                string lastUse = n.HasSession ? FormatScaled(n.LastSessionRxBytes + n.LastSessionTxBytes) : "—";
                Theme.Left(g, lastUse, Theme.Y(13f, FontStyle.Bold), Theme.Text, new RectangleF(x2, 299f, 170f, 23f));
                Theme.Left(g, "日均 " + FormatScaled(n.AveragePerDayBytes), Theme.Y(9f), Theme.Dim, new RectangleF(x1, 325f, 176f, 16f));
                string lastSub = n.HasSession
                    ? "接收 " + FormatScaled(n.LastSessionRxBytes) + " · 发送 " + FormatScaled(n.LastSessionTxBytes)
                    : "无记录";
                Theme.Left(g, lastSub, Theme.Y(9f), Theme.Dim, new RectangleF(x2, 325f, 170f, 16f));
            }

            // The physical adapter behind this network's counters.
            string bssid = NetworkKeys.GetBssid(n.Key);
            string adapterLine = string.IsNullOrEmpty(n.AdapterName) ? "统计网卡：—" : "统计网卡：" + n.AdapterName;
            if (bssid.Length > 0) adapterLine = "AP " + bssid + " · " + adapterLine;
            Theme.Left(g, adapterLine, Theme.Y(8.5f), Theme.Dim,
                new RectangleF(20f, ClientSize.Height - 26f, ClientSize.Width - 40f, 16f));
        }
    }
}
