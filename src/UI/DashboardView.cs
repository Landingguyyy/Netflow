using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;
using NetTraffic.Core;
using NetTraffic.Service;

namespace NetTraffic.UI
{
    /// <summary>
    /// Owner-painted implementation of the selected "极光数据墙" (option C)
    /// interface. The control renders a full snapshot and handles window chrome,
    /// history scrolling and the network context menu.
    /// </summary>
    internal sealed partial class DashboardView : Control
    {
        private sealed class NameHit
        {
            public string Key;
            public RectangleF Rect;
        }

        private struct SpeedSample
        {
            public long Down;
            public long Up;
        }

        private readonly TrafficService _service;
        private UsageSnapshot _snapshot = new UsageSnapshot();
        private string _noticeText = "";
        private DateTime _noticeUntil = DateTime.MinValue;
        private string _lastServiceNotices;
        private readonly System.Windows.Forms.Timer _noticeTimer;
        private readonly DateTime _startedAt = DateTime.Now;
        private DateTime _updatedAt = DateTime.Now;
        private object _lastSnapshotForSpeed;
        private readonly List<SpeedSample> _speedSamples = new List<SpeedSample>();
        private readonly List<NameHit> _nameHits = new List<NameHit>();
        private readonly System.Windows.Forms.Timer _toastTimer;
        private string _toastText;

        // Layout state shared with mouse hit testing.
        private float _appX, _appY, _appW, _appH, _padL, _contentW;
        private float _titleTop, _titleBottom;
        private RectangleF _btnMin, _btnMax, _btnClose;
        private RectangleF _settingsHit;
        private RectangleF _speedTestHit;
        private bool _hoverSpeedTest;
        private readonly NetworkBubbleForm _bubble;
        private string _bubbleKey;
        private string _hoverTitleButton = "";
        private string _hoverRowKey;
        private string _hoverScrollbar;
        private float _histX, _histW, _rowsTop, _rowsBottom, _rowH, _rowGap;
        private float _historyScroll;
        private float _maxHistoryScroll;
        private float _footerY;

        public event EventHandler MinimizeRequested;
        public event EventHandler MaximizeRequested;
        public event EventHandler CloseRequested;
        public event EventHandler TitleBarDragRequested;
        public event EventHandler TitleBarDoubleClickRequested;
        public event EventHandler SettingsRequested;
        public event EventHandler SpeedTestRequested;

        public DashboardView(TrafficService service)
        {
            _service = service;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw
                | ControlStyles.Selectable, true);
            BackColor = Theme.Bg;
            TabStop = false;
            _toastTimer = new System.Windows.Forms.Timer();
            _toastTimer.Interval = 2000;
            _toastTimer.Tick += delegate
            {
                _toastTimer.Stop();
                _toastText = null;
                Invalidate();
            };
            _noticeTimer = new System.Windows.Forms.Timer();
            _noticeTimer.Interval = 150;
            _noticeTimer.Tick += delegate
            {
                if (!string.IsNullOrEmpty(_noticeText) && DateTime.Now >= _noticeUntil)
                {
                    _noticeText = "";
                    _noticeUntil = DateTime.MinValue;
                }
                if (string.IsNullOrEmpty(_noticeText)) _noticeTimer.Stop();
                Invalidate();
            };
            _bubble = new NetworkBubbleForm();
            RefreshFromService();
        }

        public void RefreshFromService()
        {
            UsageSnapshot snapshot = _service.GetSnapshot();
            _snapshot = snapshot ?? new UsageSnapshot();
            string rawNotices = _service.GetNotices() ?? "";
            if (!string.Equals(rawNotices, _lastServiceNotices, StringComparison.Ordinal))
            {
                _lastServiceNotices = rawNotices;
                if (!string.IsNullOrEmpty(rawNotices))
                {
                    _noticeText = rawNotices;
                    _noticeUntil = DateTime.Now.AddSeconds(2.0);
                    _noticeTimer.Stop();
                    _noticeTimer.Start();
                }
                else
                {
                    _noticeText = "";
                    _noticeUntil = DateTime.MinValue;
                    _noticeTimer.Stop();
                }
            }
            _updatedAt = DateTime.Now;

            if (!object.ReferenceEquals(snapshot, _lastSnapshotForSpeed))
            {
                _lastSnapshotForSpeed = snapshot;
                SpeedSample sample = new SpeedSample();
                sample.Down = _snapshot.DownBytesPerSec;
                sample.Up = _snapshot.UpBytesPerSec;
                _speedSamples.Add(sample);
                while (_speedSamples.Count > 18) _speedSamples.RemoveAt(0);
            }
            if (_bubble != null && _bubble.Visible)
            {
                NetworkSummary bubbleNetwork = FindNetwork(_bubbleKey);
                if (bubbleNetwork == null) HideBubble();
                else _bubble.UpdateNetwork(bubbleNetwork);
            }
            Invalidate();
        }

        public void ShowToast(string text)
        {
            _toastText = text;
            _toastTimer.Stop();
            _toastTimer.Start();
            Invalidate();
        }

        public void HandleWheel(int delta)
        {
            if (_maxHistoryScroll <= 0f) return;
            float step = _rowH + _rowGap;
            _historyScroll -= (delta / 120f) * step;
            if (_historyScroll < 0f) _historyScroll = 0f;
            if (_historyScroll > _maxHistoryScroll) _historyScroll = _maxHistoryScroll;
            Invalidate();
            Update();
        }

        // ------------------------------------------------------------------
        // Painting
        // ------------------------------------------------------------------

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.Bg);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Theme.Bg);
            _nameHits.Clear();
            _settingsHit = RectangleF.Empty;
            _speedTestHit = RectangleF.Empty;
            _hoverSpeedTest = false;
            _btnMin = RectangleF.Empty;
            _btnMax = RectangleF.Empty;
            _btnClose = RectangleF.Empty;

            int W = ClientSize.Width;
            int H = ClientSize.Height;
            if (W < 260 || H < 200) return;

            bool compactW = W < 1230;
            bool compactH = H < 860;
            _appX = 8f;
            _appY = 8f;
            _appW = W - 16f;
            _appH = H - 16f;
            _titleTop = _appY;
            _titleBottom = _appY + 40f;

            using (GraphicsPath frame = Theme.RoundRect(new RectangleF(_appX, _appY, _appW, _appH), 14f))
            {
                GraphicsState state = g.Save();
                g.SetClip(frame);
                DrawBackdrop(g, W, H);
                DrawTitleBar(g, compactW);
                g.Restore(state);
            }

            float padX = compactW ? 20f : 24f;
            _padL = _appX + padX;
            _contentW = _appW - padX * 2f;
            float y = _titleBottom + (compactH ? 12f : 16f);
            float footerH = 34f;
            _footerY = _appY + _appH - footerH;

            float headerH = compactH ? 54f : 62f;
            DrawHeader(g, y, headerH, compactW, compactH);
            y += headerH + (compactH ? 8f : 10f);

            if (!string.IsNullOrEmpty(_noticeText) && DateTime.Now < _noticeUntil)
            {
                string notice = _noticeText.Replace("\r\n", " · ").Replace("\n", " · ").Replace("\r", " · ");
                RectangleF nr = new RectangleF(_padL, y, _contentW, 26f);
                Theme.FillRound(g, nr, 6f, Color.FromArgb(30, 24, 12));
                Theme.DrawRound(g, nr, 6f, Color.FromArgb(92, 64, 26), 1f);
                Theme.Left(g, "提示  " + notice, Theme.Y(10.5f), Color.FromArgb(255, 201, 120),
                    new RectangleF(nr.X + 12f, nr.Y, nr.Width - 24f, nr.Height));
                y += 34f;
            }

            float heroTop = y;
            float available = _footerY - 8f - heroTop;
            float desiredHero = compactH ? 232f : 258f;
            if (H > 930) desiredHero = 294f;
            float minBelow = 176f;
            float heroH;
            if (desiredHero + minBelow <= available) heroH = desiredHero;
            else heroH = Math.Max(170f, available - minBelow);
            if (heroH > available - 120f) heroH = Math.Max(150f, available - 120f);

            float gap = compactW ? 12f : 14f;
            float todayW = (float)Math.Round(_contentW * 0.455f);
            float speedW = (float)Math.Round(_contentW * 0.235f);
            float currentW = _contentW - todayW - speedW - gap * 2f;
            RectangleF todayRect = new RectangleF(_padL, heroTop, todayW, heroH);
            RectangleF currentRect = new RectangleF(todayRect.Right + gap, heroTop, currentW, heroH);
            RectangleF speedRect = new RectangleF(currentRect.Right + gap, heroTop, speedW, heroH);

            long todayRx = 0;
            long todayTx = 0;
            for (int i = 0; i < _snapshot.Networks.Count; i++)
            {
                todayRx += _snapshot.Networks[i].TodayRxBytes;
                todayTx += _snapshot.Networks[i].TodayTxBytes;
            }
            DrawTodayCard(g, todayRect, todayRx, todayTx, compactW, compactH);
            DrawCurrentCard(g, currentRect, compactW, compactH);
            DrawSpeedCard(g, speedRect, compactW, compactH);

            float historyTop = heroTop + heroH + (compactH ? 8f : 12f);
            DrawHistory(g, historyTop, compactW, compactH);
            DrawFooter(g, compactW);
            DrawTooltipAndToast(g, W, H);

            using (GraphicsPath outline = Theme.RoundRect(new RectangleF(_appX + 0.5f, _appY + 0.5f, _appW - 1f, _appH - 1f), 14f))
            using (Pen pen = new Pen(Theme.Line, 1f))
            {
                g.DrawPath(pen, outline);
            }
        }

        private void DrawBackdrop(Graphics g, int W, int H)
        {
            g.Clear(Theme.App);

            // Soft lime glow top-left and orange glow bottom-right.
            using (GraphicsPath p = new GraphicsPath())
            {
                RectangleF glow = new RectangleF(-W * 0.20f, -H * 0.25f, W * 0.72f, H * 0.72f);
                p.AddEllipse(glow);
                using (PathGradientBrush b = new PathGradientBrush(p))
                {
                    b.CenterColor = Color.FromArgb(26, 200, 255, 61);
                    b.SurroundColors = new Color[] { Color.FromArgb(0, 200, 255, 61) };
                    g.FillPath(b, p);
                }
            }
            using (GraphicsPath p = new GraphicsPath())
            {
                RectangleF glow = new RectangleF(W * 0.62f, H * 0.42f, W * 0.55f, H * 0.70f);
                p.AddEllipse(glow);
                using (PathGradientBrush b = new PathGradientBrush(p))
                {
                    b.CenterColor = Color.FromArgb(16, 255, 138, 61);
                    b.SurroundColors = new Color[] { Color.FromArgb(0, 255, 138, 61) };
                    g.FillPath(b, p);
                }
            }

            // Very quiet blueprint grid.
            Color grid = Color.FromArgb(11, 16, 23);
            using (Pen pen = new Pen(grid, 1f))
            {
                for (float x = _appX + 46f; x < _appX + _appW; x += 46f)
                    g.DrawLine(pen, x, _appY + _titleBottom, x, _appY + _appH);
                for (float yy = _appY + 88f; yy < _appY + _appH; yy += 46f)
                    g.DrawLine(pen, _appX, yy, _appX + _appW, yy);
            }
        }

        private void DrawTitleBar(Graphics g, bool compactW)
        {
            // Title bar background and divider.
            using (SolidBrush b = new SolidBrush(Theme.TitleBar))
            {
                g.FillRectangle(b, _appX, _titleTop, _appW, 40f);
            }
            using (Pen pen = new Pen(Theme.LineSoft, 1f))
            {
                g.DrawLine(pen, _appX, _titleBottom - 0.5f, _appX + _appW, _titleBottom - 0.5f);
            }

            float dotY = _titleTop + 20f;
            Theme.FillCircle(g, _appX + 18f, dotY, 3.2f, Color.FromArgb(203, 91, 95));
            Theme.FillCircle(g, _appX + 29f, dotY, 3.2f, Color.FromArgb(203, 165, 86));
            Theme.FillCircle(g, _appX + 40f, dotY, 3.2f, Color.FromArgb(104, 176, 117));
            Theme.Left(g, "Netflow  //  网络流量控制台", Theme.D(10f, FontStyle.Bold), Theme.Muted,
                new RectangleF(_appX + 56f, _titleTop, 360f, 40f));

            // Custom caption buttons.
            float bw = 38f;
            float bh = 28f;
            float by = _titleTop + 6f;
            _btnClose = new RectangleF(_appX + _appW - 6f - bw, by, bw, bh);
            _btnMax = new RectangleF(_btnClose.X - bw, by, bw, bh);
            _btnMin = new RectangleF(_btnMax.X - bw, by, bw, bh);
            _settingsHit = new RectangleF(_btnMin.X - 76f, by, 68f, bh);
            DrawSettingsButton(g, _settingsHit, _hoverTitleButton == "settings");
            DrawCaptionButton(g, _btnMin, 0, _hoverTitleButton == "min");
            DrawCaptionButton(g, _btnMax, 1, _hoverTitleButton == "max");
            DrawCaptionButton(g, _btnClose, 2, _hoverTitleButton == "close");
        }

        private void DrawSettingsButton(Graphics g, RectangleF r, bool hover)
        {
            if (hover)
            {
                Theme.FillRound(g, r, 6f, Color.FromArgb(22, 30, 41));
                Theme.DrawRound(g, r, 6f, Theme.LimeDim, 1f);
            }
            Color color = hover ? Theme.Lime : Theme.Muted;
            using (Pen pen = new Pen(color, 1.3f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                float ix = r.X + 9f;
                float iy = r.Y + r.Height / 2f;
                g.DrawLine(pen, ix, iy - 5f, ix + 12f, iy - 5f);
                g.DrawLine(pen, ix, iy, ix + 12f, iy);
                g.DrawLine(pen, ix, iy + 5f, ix + 12f, iy + 5f);
                Theme.FillCircle(g, ix + 4f, iy - 5f, 1.8f, color);
                Theme.FillCircle(g, ix + 8f, iy, 1.8f, color);
                Theme.FillCircle(g, ix + 5f, iy + 5f, 1.8f, color);
            }
            Theme.Left(g, "设置", Theme.Y(10.5f, FontStyle.Bold), hover ? Theme.Text : Theme.Muted,
                new RectangleF(r.X + 28f, r.Y, r.Width - 32f, r.Height));
        }

        private void DrawCaptionButton(Graphics g, RectangleF r, int kind, bool hover)
        {
            if (hover)
            {
                Color fill = kind == 2 ? Color.FromArgb(196, 54, 68) : Color.FromArgb(22, 30, 41);
                Theme.FillRound(g, r, 6f, fill);
            }
            Color color = hover && kind == 2 ? Color.White : (hover ? Theme.Text : Theme.Muted);
            float cx = r.X + r.Width / 2f;
            float cy = r.Y + r.Height / 2f;
            using (Pen pen = new Pen(color, 1.4f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                if (kind == 0)
                {
                    g.DrawLine(pen, cx - 5f, cy + 0.5f, cx + 5f, cy + 0.5f);
                }
                else if (kind == 1)
                {
                    g.DrawRectangle(pen, cx - 4.5f, cy - 4.5f, 9f, 9f);
                }
                else
                {
                    g.DrawLine(pen, cx - 4.5f, cy - 4.5f, cx + 4.5f, cy + 4.5f);
                    g.DrawLine(pen, cx + 4.5f, cy - 4.5f, cx - 4.5f, cy + 4.5f);
                }
            }
        }

        private void DrawHeader(Graphics g, float top, float height, bool compactW, bool compactH)
        {
            // Right-side live status. Uptime and last-refresh time are kept
            // internal so the header only shows what matters at a glance.
            string statusText = "后台计量中";
            Font labelFont = Theme.Y(9f, FontStyle.Bold);
            Font statusFont = Theme.Y(11f, FontStyle.Bold);
            Size sSize = Theme.Measure(statusText, statusFont);
            float sw = sSize.Width + 28f;
            float sx = _padL + _contentW - sw;
            float labelY = top + 8f;
            float valueY = top + 24f;
            Theme.Left(g, "状态", labelFont, Theme.Dim, new RectangleF(sx, labelY, sw, 13f));
            Theme.FillCircle(g, sx + 3f, valueY + 9f, 2.4f, Theme.Lime);
            Theme.Left(g, statusText, statusFont, Theme.Lime, new RectangleF(sx + 11f, valueY, sw - 11f, 20f));
        }

        private void DrawCard(Graphics g, RectangleF r)
        {
            Theme.DrawPanel(g, r, 12f, Theme.Panel, Theme.Line);
        }

        private void DrawTodayCard(Graphics g, RectangleF r, long todayRx, long todayTx, bool compactW, bool compactH)
        {
            DrawCard(g, r);
            float px = r.X + (compactW ? 18f : 20f);
            float py = r.Y + 15f;
            float pw = r.Width - (compactW ? 36f : 40f);

            string dateText = Theme.DateBadge(DateTime.Now);
            Font dateFont = Theme.D(9.5f, FontStyle.Bold);
            Size dateSize = Theme.Measure(dateText, dateFont);
            float pillW = dateSize.Width + 24f;
            RectangleF pill = new RectangleF(r.Right - (compactW ? 16f : 18f) - pillW, r.Y + 11f, pillW, 23f);
            Theme.FillRound(g, pill, 11.5f, Theme.Inset);
            Theme.DrawRound(g, pill, 11.5f, Theme.Line, 1f);
            Theme.Center(g, dateText, dateFont, Theme.Muted, pill, false);
            Theme.Left(g, "今日总用量", Theme.Y(10f, FontStyle.Bold), Theme.Text, new RectangleF(px, py, 170f, 16f));

            string unit;
            string numText = Theme.BigValue(todayRx + todayTx, out unit);
            float bigSize = compactH ? 58f : 72f;
            if (pw < 390f) bigSize = compactH ? 50f : 58f;
            Font bigFont = Theme.D(bigSize, FontStyle.Bold);
            Size numSize = Theme.Measure(numText, bigFont);
            float numTop = py + 20f;
            Theme.Left(g, numText, bigFont, Theme.Lime, new RectangleF(px, numTop, numSize.Width + 12f, bigSize * 1.15f), false);
            Theme.Left(g, unit, Theme.D(compactH ? 16f : 19f, FontStyle.Bold), Theme.Muted,
                new RectangleF(px + numSize.Width + 5f, numTop + bigSize * 0.64f, 60f, 26f));

            float boxW = Math.Min(compactW ? 168f : 188f, Math.Max(128f, pw * 0.32f));
            float boxH = compactH ? 32f : 35f;
            float boxX = px + pw - boxW;
            float boxY = numTop + (compactH ? 1f : 5f);
            DrawStatBox(g, new RectangleF(boxX, boxY, boxW, boxH), "↓ 今日接收", Theme.FormatScaled(todayRx, 2), Theme.Lime);
            DrawStatBox(g, new RectangleF(boxX, boxY + boxH + 7f, boxW, boxH), "↑ 今日发送", Theme.FormatScaled(todayTx, 2), Theme.Orange);

            // Hourly chart.
            float chartTop = numTop + bigSize * 1.15f + 7f;
            float chartBottom = r.Bottom - 38f;
            if (chartBottom - chartTop < 30f) chartTop = chartBottom - 30f;
            float chartX = px;
            float chartW = pw;
            float chartH = chartBottom - chartTop;
            long max = 0;
            int peakHour = 0;
            for (int i = 0; i < 24; i++)
            {
                long v = 0;
                if (_snapshot.TodayHourlyRx != null && i < _snapshot.TodayHourlyRx.Length) v += _snapshot.TodayHourlyRx[i];
                if (_snapshot.TodayHourlyTx != null && i < _snapshot.TodayHourlyTx.Length) v += _snapshot.TodayHourlyTx[i];
                if (v > max) { max = v; peakHour = i; }
            }
            float slot = chartW / 24f;
            float barW = Math.Max(3f, Math.Min(9f, slot * 0.58f));
            int nowHour = DateTime.Now.Hour;
            for (int i = 0; i < 24; i++)
            {
                long v = 0;
                if (_snapshot.TodayHourlyRx != null && i < _snapshot.TodayHourlyRx.Length) v += _snapshot.TodayHourlyRx[i];
                if (_snapshot.TodayHourlyTx != null && i < _snapshot.TodayHourlyTx.Length) v += _snapshot.TodayHourlyTx[i];
                float h = max > 0 ? (float)((double)v / max) * (chartH - 4f) : 0f;
                if (v > 0 && h < 3f) h = 3f;
                if (v <= 0) h = 2f;
                Color barColor;
                if (v <= 0) barColor = Color.FromArgb(21, 29, 24);
                else if (i == nowHour) barColor = Theme.Lime;
                else barColor = Theme.Blend(Color.FromArgb(52, 72, 25), Theme.Lime, 0.25f + 0.50f * (i / 23f));
                float bx = chartX + i * slot + (slot - barW) / 2f;
                Theme.FillRound(g, new RectangleF(bx, chartBottom - h, barW, h), Math.Min(2.5f, barW / 2f), barColor);
            }
            float hintY = chartBottom + 6f;
            string peakText = max > 0
                ? "峰值 " + peakHour.ToString("00", CultureInfo.InvariantCulture) + ":00 · " + Theme.FormatRate(max / 3600)
                : "尚无今日流量";
            Theme.Right(g, peakText, Theme.D(9.5f, FontStyle.Bold), max > 0 ? Theme.Muted : Theme.Dim,
                new RectangleF(px + pw * 0.55f, hintY, pw * 0.45f, 16f));
        }

        private void DrawStatBox(Graphics g, RectangleF r, string label, string value, Color valueColor)
        {
            Theme.FillRound(g, r, 7f, Theme.Inset);
            Theme.DrawRound(g, r, 7f, Theme.LineSoft, 1f);
            Theme.Left(g, label, Theme.Y(9.5f), Theme.Muted, new RectangleF(r.X + 10f, r.Y, r.Width * 0.55f, r.Height));
            Theme.Right(g, value, Theme.D(12.5f, FontStyle.Bold), valueColor,
                new RectangleF(r.X + r.Width * 0.42f, r.Y, r.Width * 0.58f - 9f, r.Height));
        }

        private void DrawCurrentCard(Graphics g, RectangleF r, bool compactW, bool compactH)
        {
            DrawCard(g, r);
            float px = r.X + (compactW ? 18f : 20f);
            float py = r.Y + 15f;
            float pw = r.Width - (compactW ? 36f : 40f);
            Theme.Left(g, "当前网络", Theme.Y(10f, FontStyle.Bold), Theme.Text,
                new RectangleF(px, py, pw - 88f, 16f));

            bool connected = _snapshot.IsConnected && !string.IsNullOrEmpty(_snapshot.CurrentKey);
            string badge = connected ? "● 已连接" : "未连接";
            Font badgeFont = Theme.Y(9.5f, FontStyle.Bold);
            Size badgeSize = Theme.Measure(badge, badgeFont);
            float badgeW = badgeSize.Width + 18f;
            RectangleF badgeRect = new RectangleF(r.Right - (compactW ? 14f : 18f) - badgeW, r.Y + 11f, badgeW, 22f);
            if (connected)
            {
                Theme.FillRound(g, badgeRect, 5f, Theme.Lime);
                Theme.Center(g, badge, badgeFont, Theme.LimeInk, badgeRect, false);
            }
            else
            {
                Theme.FillRound(g, badgeRect, 5f, Theme.Inset);
                Theme.DrawRound(g, badgeRect, 5f, Theme.Line, 1f);
                Theme.Center(g, badge, badgeFont, Theme.Muted, badgeRect, false);
            }

            string name = connected ? (_snapshot.CurrentName ?? "") : "当前未连接网络";
            float nameTop = py + 27f;
            Font nameFont = Theme.Y(compactW ? 17f : 19.5f, FontStyle.Bold);
            float nameMax = pw;
            Theme.Left(g, name, nameFont, connected ? Theme.Text : Theme.Muted,
                new RectangleF(px, nameTop, nameMax, 28f));
            if (connected)
            {
                Size ns = Theme.Measure(name, nameFont);
                float hitW = Math.Min(nameMax, ns.Width + 6f);
                _nameHits.Add(new NameHit { Key = _snapshot.CurrentKey, Rect = new RectangleF(px, nameTop, Math.Max(24f, hitW), 26f) });
                if (_snapshot.CurrentIsCustom)
                {
                    DrawPencil(g, px + Math.Min(ns.Width + 6f, nameMax - 16f), nameTop + 8f, Theme.LimeDim);
                }
            }

            float midY = r.Y + (compactH ? 86f : 92f);
            Theme.Left(g, "本次连接已用", Theme.Y(10.5f), Theme.Muted, new RectangleF(px, midY, pw, 16f));
            long sessionTotal = _snapshot.SessionRxBytes + _snapshot.SessionTxBytes;
            if (connected)
            {
                string unit;
                string num = Theme.BigValue(sessionTotal, out unit);
                float bigSize = compactW ? 27f : 32f;
                Font bigFont = Theme.D(bigSize, FontStyle.Bold);
                Size numSize = Theme.Measure(num, bigFont);
                float bigTop = midY + 17f;
                Theme.Left(g, num, bigFont, Theme.Text, new RectangleF(px, bigTop, numSize.Width + 8f, bigSize * 1.15f), false);
                Theme.Left(g, unit, Theme.D(13f, FontStyle.Bold), Theme.Muted,
                    new RectangleF(px + numSize.Width + 4f, bigTop + bigSize * 0.52f, 42f, 22f));

                float sx = r.Right - (compactW ? 16f : 19f) - Math.Min(pw * 0.46f, 140f);
                float sw = r.Right - (compactW ? 16f : 19f) - sx;
                Theme.Right(g, "↓ 接收 " + Theme.FormatScaled(_snapshot.SessionRxBytes, 2), Theme.Y(10.5f, FontStyle.Bold),
                    Theme.Lime, new RectangleF(sx, bigTop + 4f, sw, 18f));
                Theme.Right(g, "↑ 发送 " + Theme.FormatScaled(_snapshot.SessionTxBytes, 2), Theme.Y(10.5f, FontStyle.Bold),
                    Theme.Orange, new RectangleF(sx, bigTop + 23f, sw, 18f));

            }
            else
            {
                Theme.Left(g, "—", Theme.D(30f, FontStyle.Bold), Theme.Dim, new RectangleF(px, midY + 17f, 80f, 36f));
            }
        }

        private void DrawSpeedCard(Graphics g, RectangleF r, bool compactW, bool compactH)
        {
            DrawCard(g, r);
            float px = r.X + (compactW ? 14f : 16f);
            float py = r.Y + 15f;
            float pw = r.Width - (compactW ? 28f : 32f);
            Theme.Left(g, "实时速率", Theme.Y(10f, FontStyle.Bold), Theme.Text,
                new RectangleF(px, py, pw - 122f, 16f));
            _speedTestHit = new RectangleF(r.Right - (compactW ? 14f : 16f) - 104f, r.Y + 8f, 104f, 30f);
            Theme.FillRound(g, _speedTestHit, 9f, _hoverSpeedTest ? Color.FromArgb(216, 255, 108) : Theme.Lime);
            if (_hoverSpeedTest) Theme.DrawRound(g, _speedTestHit, 9f, Color.FromArgb(235, 255, 180), 1.2f);
            using (Pen gauge = new Pen(Theme.LimeInk, 1.5f))
            {
                gauge.StartCap = LineCap.Round;
                gauge.EndCap = LineCap.Round;
                float gx = _speedTestHit.X + 19f;
                float gy = _speedTestHit.Y + _speedTestHit.Height / 2f;
                g.DrawArc(gauge, gx - 6f, gy - 5.5f, 12f, 11f, 195f, 150f);
                g.DrawLine(gauge, gx, gy + 2f, gx + 4f, gy - 3.5f);
                Theme.FillCircle(g, gx, gy + 2f, 1.5f, Theme.LimeInk);
            }
            Theme.Left(g, "测网速", Theme.Y(10.5f, FontStyle.Bold), Theme.LimeInk,
                new RectangleF(_speedTestHit.X + 30f, _speedTestHit.Y, _speedTestHit.Width - 34f, _speedTestHit.Height));

            float boxH = compactH ? 46f : 52f;
            float boxY = py + 27f;
            DrawRateBox(g, new RectangleF(px, boxY, pw, boxH), "下行 ↓", Theme.FormatRate(_snapshot.DownBytesPerSec), Theme.Lime, compactH);
            DrawRateBox(g, new RectangleF(px, boxY + boxH + 8f, pw, boxH), "上行 ↑", Theme.FormatRate(_snapshot.UpBytesPerSec), Theme.Cyan, compactH);

            float barsTop = boxY + boxH * 2f + 22f;
            float barsBottom = r.Bottom - 16f;
            if (barsBottom - barsTop < 12f) return;
            float barsH = barsBottom - barsTop;
            int count = 18;
            long max = 1;
            for (int i = 0; i < _speedSamples.Count; i++)
            {
                long total = _speedSamples[i].Down + _speedSamples[i].Up;
                if (total > max) max = total;
            }
            float slot = pw / count;
            float barW = Math.Max(3f, Math.Min(7f, slot * 0.55f));
            int offset = count - _speedSamples.Count;
            for (int i = 0; i < count; i++)
            {
                long down = 0;
                long up = 0;
                if (i >= offset && i - offset < _speedSamples.Count)
                {
                    down = _speedSamples[i - offset].Down;
                    up = _speedSamples[i - offset].Up;
                }
                float totalH = (float)((double)(down + up) / max) * (barsH - 2f);
                if (totalH < 2f) totalH = 2f;
                float downH = down + up > 0 ? totalH * ((float)down / (down + up)) : totalH;
                float upH = totalH - downH;
                float bx = px + i * slot + (slot - barW) / 2f;
                if (down + up <= 0)
                {
                    Theme.FillRound(g, new RectangleF(bx, barsBottom - 2f, barW, 2f), 1f, Color.FromArgb(25, 35, 45));
                }
                else
                {
                    if (downH >= 1f) Theme.FillRound(g, new RectangleF(bx, barsBottom - downH, barW, downH), 1.5f, Theme.Blend(Theme.LimeDim, Theme.Lime, 0.55f));
                    if (upH >= 1f) Theme.FillRound(g, new RectangleF(bx, barsBottom - totalH, barW, upH), 1.5f, Theme.Blend(Theme.Cyan, Theme.Purple, 0.35f));
                }
            }
        }

        private void DrawRateBox(Graphics g, RectangleF r, string label, string value, Color color, bool compactH)
        {
            Theme.FillRound(g, r, 8f, Theme.Inset);
            Theme.DrawRound(g, r, 8f, Theme.LineSoft, 1f);
            Theme.Left(g, label, Theme.D(9f, FontStyle.Bold), Theme.Muted, new RectangleF(r.X + 12f, r.Y + 5f, r.Width - 24f, 13f));
            Theme.Left(g, value, Theme.D(compactH ? 15.5f : 18f, FontStyle.Bold), color,
                new RectangleF(r.X + 12f, r.Y + (compactH ? 19f : 21f), r.Width - 24f, 24f));
        }

        private float[] _colX = new float[7];
        private float[] _colW = new float[7];

        private void ComputeColumns(float rowX, float rowW)
        {
            float left = rowX + 16f;
            float usable = rowW - 32f;
            float[] fractions = { 0f, 0.245f, 0.385f, 0.505f, 0.63f, 0.755f, 0.87f, 1f };
            for (int i = 0; i < 7; i++)
            {
                _colX[i] = left + usable * fractions[i];
                _colW[i] = usable * (fractions[i + 1] - fractions[i]) - (i == 6 ? 0f : 10f);
            }
        }

        private void DrawHistory(Graphics g, float top, bool compactW, bool compactH)
        {
            _histX = _padL;
            _histW = _contentW;
            int count = _snapshot.Networks == null ? 0 : _snapshot.Networks.Count;

            float colHeaderY = top + (compactH ? 2f : 4f);
            _rowsTop = colHeaderY + 23f;
            _rowsBottom = _footerY - 8f;
            _rowH = compactH ? 70f : 82f;
            _rowGap = compactH ? 8f : 10f;
            ComputeColumns(_padL, _contentW);
            Font colFont = Theme.Y(9.5f, FontStyle.Bold);
            float todayColW = Math.Max(140f, _contentW * 0.24f);
            Theme.Left(g, "网络", colFont, Theme.Muted, new RectangleF(_padL + 16f, colHeaderY, 160f, 18f));
            Theme.Left(g, "今日用量", colFont, Theme.Muted,
                new RectangleF(_padL + _contentW - 16f - todayColW, colHeaderY, todayColW, 18f));

            if (count == 0)
            {
                _maxHistoryScroll = 0f;
                _historyScroll = 0f;
                RectangleF empty = new RectangleF(_padL, _rowsTop, _contentW, Math.Max(80f, _rowsBottom - _rowsTop - 4f));
                Theme.DrawPanel(g, empty, 12f, Theme.Panel, Theme.Line);
                Theme.Center(g, "还没有网络流量记录", Theme.Y(16f, FontStyle.Bold), Theme.Text,
                    new RectangleF(empty.X, empty.Y + empty.Height / 2f - 28f, empty.Width, 26f), false);
                Theme.Center(g, "连接网络后约 1 秒开始统计；切换到其他网络时会自动归档上一个网络。", Theme.Y(11f), Theme.Muted,
                    new RectangleF(empty.X + 20f, empty.Y + empty.Height / 2f + 2f, empty.Width - 40f, 20f), false);
                return;
            }

            float totalContent = count * _rowH + (count - 1) * _rowGap;
            float viewport = Math.Max(0f, _rowsBottom - _rowsTop);
            float stride = _rowH + _rowGap;
            int visibleRows = Math.Max(1, (int)Math.Floor((viewport + _rowGap) / stride));
            int maxStart = Math.Max(0, count - visibleRows);
            _maxHistoryScroll = maxStart * stride;
            if (_historyScroll < 0f) _historyScroll = 0f;
            if (_historyScroll > _maxHistoryScroll) _historyScroll = _maxHistoryScroll;
            int startIndex = (int)Math.Round(_historyScroll / stride);
            if (startIndex < 0) startIndex = 0;
            if (startIndex > maxStart) startIndex = maxStart;
            _historyScroll = startIndex * stride;

            string latestHistoricalKey = null;
            long latest = 0;
            for (int i = 0; i < count; i++)
            {
                NetworkSummary n = _snapshot.Networks[i];
                if (n.IsCurrent) continue;
                if (n.LastDisconnectedUtc > latest) { latest = n.LastDisconnectedUtc; latestHistoricalKey = n.Key; }
            }

            // Draw whole rows only. TextRenderer uses GDI and ignores a GDI+ clip, so
            // snapping to row boundaries keeps partially hidden text from spilling
            // under the footer. Wheel and scrollbar movement still step by rows.
            for (int visibleIndex = 0; visibleIndex < visibleRows; visibleIndex++)
            {
                int i = startIndex + visibleIndex;
                if (i >= count) break;
                float rowY = _rowsTop + visibleIndex * stride;
                NetworkSummary network = _snapshot.Networks[i];
                bool isLatestHistorical = string.Equals(network.Key, latestHistoricalKey, StringComparison.Ordinal);
                DrawHistoryRow(g, network, new RectangleF(_padL, rowY, _contentW, _rowH), compactW, compactH, isLatestHistorical);
            }

            if (_maxHistoryScroll > 0f)
            {
                float trackX = _padL + _contentW - 4f;
                RectangleF track = new RectangleF(trackX, _rowsTop, 4f, viewport);
                Theme.FillRound(g, track, 2f, Color.FromArgb(18, 25, 34));
                float thumbH = Math.Max(28f, viewport * viewport / totalContent);
                float thumbY = _rowsTop + (viewport - thumbH) * (_historyScroll / _maxHistoryScroll);
                Theme.FillRound(g, new RectangleF(trackX, thumbY, 4f, thumbH), 2f,
                    _hoverScrollbar == "1" ? Theme.Lime : Theme.Muted);
            }
        }

        private void DrawHistoryRowLegacy(Graphics g, NetworkSummary n, RectangleF r, bool compactW, bool compactH, bool isLatestHistorical)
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

            ComputeColumns(r.X, r.Width);
            int valueOffset = compactH ? 8 : 10;
            Font labelFont = Theme.Y(9.5f);
            Font bigFont = Theme.D(compactH ? 17f : 19f, FontStyle.Bold);
            Font subFont = Theme.Y(9.5f);
            float labelH = 14f;
            float valueTop = r.Y + valueOffset + 13f;
            float valueH = 25f;
            float subTop = valueTop + valueH - 1f;

            // Icon + name.
            float iconSize = compactH ? 30f : 34f;
            float iconX = _colX[0] + 1f;
            float iconY = r.Y + (r.Height - iconSize) / 2f;
            Color kindColor = KindColor(n.Kind);
            Theme.FillRound(g, new RectangleF(iconX, iconY, iconSize, iconSize), 8f, Color.FromArgb(15, 21, 24));
            Theme.DrawRound(g, new RectangleF(iconX, iconY, iconSize, iconSize), 8f, Theme.Alpha(kindColor, 115), 1f);
            Theme.Center(g, Theme.KindLetter(n.Kind), Theme.D(compactH ? 13f : 14.5f, FontStyle.Bold), kindColor,
                new RectangleF(iconX, iconY, iconSize, iconSize), false);

            string badge = current ? "当前网络" : (isLatestHistorical ? "上一个网络" : null);
            float badgeW = 0f;
            Font badgeFont = Theme.Y(9f, FontStyle.Bold);
            if (badge != null)
            {
                Size bs = Theme.Measure(badge, badgeFont);
                badgeW = bs.Width + 14f;
            }
            float nameX = iconX + iconSize + 10f;
            float maxNameW = Math.Max(40f, _colX[0] + _colW[0] - nameX - (badge != null ? badgeW + 8f : 0f));
            string name = n.DisplayName ?? "";
            Font nameFont = Theme.Y(compactH ? 14f : 15.5f, FontStyle.Bold);
            float nameTop = r.Y + (compactH ? 11f : 14f);
            Theme.Left(g, name, nameFont, Theme.Text, new RectangleF(nameX, nameTop, maxNameW, 22f));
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

            string sub = Theme.KindLabel(n.Kind) + " · 连接 " + Math.Max(0, n.ConnectionCount) + " 次";
            if (n.IsCustom) sub += " · 已自定义";
            if (current) sub += " · ● 计量中";
            else if (isLatestHistorical) sub += " · ● 已自动保存";
            Theme.Left(g, sub, subFont, current ? Theme.LimeDim : Theme.Muted,
                new RectangleF(nameX, nameTop + (compactH ? 23f : 25f), _colW[0] - (nameX - _colX[0]) - 2f, 16f));

            // Column 1: last disconnected.
            DrawColumnLabel(g, "上次断开", 1, r.Y + valueOffset, labelH);
            DateTime now = DateTime.Now;
            string disMain;
            string disSub;
            Color disColor;
            if (n.LastDisconnectedUtc > 0)
            {
                DateTime ld = EpochTime.ToLocalTime(n.LastDisconnectedUtc);
                if (ld.Date == now.Date)
                {
                    disMain = "今天 " + ld.ToString("HH:mm", CultureInfo.InvariantCulture);
                    disSub = current ? "当前重新连接中" : (isLatestHistorical ? "● 已自动保存" : ld.ToString("HH:mm:ss", CultureInfo.InvariantCulture));
                }
                else
                {
                    disMain = ld.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    disSub = current ? "当前重新连接中" : ld.ToString("HH:mm", CultureInfo.InvariantCulture);
                }
                disColor = Theme.Text;
            }
            else
            {
                disMain = current ? "尚未断开" : "无断开记录";
                disSub = current && n.LastSessionStartedUtc > 0
                    ? "始于 " + EpochTime.ToLocalTime(n.LastSessionStartedUtc).ToString("HH:mm", CultureInfo.InvariantCulture)
                    : (current ? "后台计量中" : "—");
                disColor = current ? Theme.Text : Theme.Dim;
            }
            Theme.Left(g, disMain, compactW ? Theme.D(compactH ? 15f : 16.5f, FontStyle.Bold) : bigFont, disColor,
                new RectangleF(_colX[1], valueTop, _colW[1], valueH));
            Theme.Left(g, disSub, subFont, isLatestHistorical ? Theme.LimeDim : Theme.Dim,
                new RectangleF(_colX[1], subTop, _colW[1], 16f));

            // Column 2: last session duration.
            DrawColumnLabel(g, "上次使用时长", 2, r.Y + valueOffset, labelH);
            bool hasLast = n.LastSessionEndedUtc > 0 || n.LastSessionDurationSeconds > 0;
            if (hasLast)
            {
                Theme.Left(g, Theme.FormatDuration(n.LastSessionDurationSeconds), compactW ? Theme.Y(compactH ? 14f : 16f, FontStyle.Bold) : Theme.Y(compactH ? 15f : 17f, FontStyle.Bold), Theme.Orange,
                    new RectangleF(_colX[2], valueTop, _colW[2], valueH));
                Theme.Left(g, Theme.FormatClockRange(n.LastSessionStartedUtc, n.LastSessionEndedUtc), subFont, Theme.Dim,
                    new RectangleF(_colX[2], subTop, _colW[2], 16f));
            }
            else
            {
                Theme.Left(g, "—", bigFont, Theme.Dim, new RectangleF(_colX[2], valueTop, _colW[2], valueH));
                Theme.Left(g, current ? "断开后开始计时" : "无时长记录", subFont, Theme.Dim,
                    new RectangleF(_colX[2], subTop, _colW[2], 16f));
            }

            // Column 3: cumulative total.
            DrawColumnLabel(g, "累计计量", 3, r.Y + valueOffset, labelH);
            Theme.Left(g, Theme.FormatScaled(n.TotalRxBytes + n.TotalTxBytes, 1), compactW ? Theme.D(compactH ? 15f : 16.5f, FontStyle.Bold) : bigFont, Theme.Lime,
                new RectangleF(_colX[3], valueTop, _colW[3], valueH));
            Theme.Left(g, "↓ " + Theme.FormatScaled(n.TotalRxBytes, 1) + "  ↑ " + Theme.FormatScaled(n.TotalTxBytes, 1), subFont, Theme.Dim,
                new RectangleF(_colX[3], subTop, _colW[3], 16f));

            // Column 4: average usage.
            DrawColumnLabel(g, "平均用量", 4, r.Y + valueOffset, labelH);
            if (n.ConnectionCount > 0)
            {
                Theme.Left(g, Theme.FormatScaled(n.AveragePerConnectionBytes, 1) + " / 次", Theme.Y(compactH ? 14.5f : 16f, FontStyle.Bold), Theme.Cyan,
                    new RectangleF(_colX[4], valueTop, _colW[4], valueH));
                Theme.Left(g, n.UsageDays > 0 ? "日均 " + Theme.FormatScaled(n.AveragePerDayBytes, 1) : "暂无日均数据", subFont, Theme.Dim,
                    new RectangleF(_colX[4], subTop, _colW[4], 16f));
            }
            else
            {
                Theme.Left(g, "—", bigFont, Theme.Dim, new RectangleF(_colX[4], valueTop, _colW[4], valueH));
                Theme.Left(g, "连接完成后计算", subFont, Theme.Dim,
                    new RectangleF(_colX[4], subTop, _colW[4], 16f));
            }

            // Column 5: last session usage.
            DrawColumnLabel(g, "上次用量", 5, r.Y + valueOffset, labelH);
            if (hasLast)
            {
                Theme.Left(g, Theme.FormatScaled(n.LastSessionRxBytes + n.LastSessionTxBytes, 1), compactW ? Theme.D(compactH ? 15f : 16.5f, FontStyle.Bold) : bigFont, Theme.Text,
                    new RectangleF(_colX[5], valueTop, _colW[5], valueH));
                Theme.Left(g, "最近一次", subFont, Theme.Dim, new RectangleF(_colX[5], subTop, _colW[5], 16f));
            }
            else
            {
                Theme.Left(g, "—", bigFont, Theme.Dim, new RectangleF(_colX[5], valueTop, _colW[5], valueH));
                Theme.Left(g, "无记录", subFont, Theme.Dim, new RectangleF(_colX[5], subTop, _colW[5], 16f));
            }

            // Column 6: status pill.
            DrawColumnLabel(g, "状态", 6, r.Y + valueOffset, labelH);
            string stateText = current ? "计量中" : "已保存";
            Font stateFont = Theme.Y(9.5f, FontStyle.Bold);
            Size ss = Theme.Measure(stateText, stateFont);
            float stateW = ss.Width + 26f;
            RectangleF sr = new RectangleF(_colX[6], r.Y + (r.Height - 22f) / 2f + 6f, Math.Min(stateW, _colW[6]), 22f);
            Color sc = current ? Theme.Lime : Theme.Green;
            Theme.FillRound(g, sr, 5f, Theme.Alpha(sc, current ? 22 : 13));
            Theme.DrawRound(g, sr, 5f, Theme.Alpha(sc, current ? 105 : 60), 1f);
            Theme.FillCircle(g, sr.X + 12f, sr.Y + sr.Height / 2f, 2f, sc);
            Theme.Left(g, stateText, stateFont, sc, new RectangleF(sr.X + 18f, sr.Y, sr.Width - 20f, sr.Height));
        }

        private void DrawColumnLabel(Graphics g, string text, int col, float y, float h)
        {
            Theme.Left(g, text, Theme.Y(9.5f), Theme.Muted, new RectangleF(_colX[col], y, _colW[col], h));
        }

        private static Color KindColor(string kind)
        {
            if (string.Equals(kind, NetworkKinds.Wifi, StringComparison.Ordinal)) return Theme.Lime;
            if (string.Equals(kind, NetworkKinds.Ethernet, StringComparison.Ordinal)) return Theme.Purple;
            return Theme.Cyan;
        }

        private void DrawPencil(Graphics g, float x, float y, Color color)
        {
            using (Pen pen = new Pen(color, 1.4f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawLine(pen, x, y + 9f, x + 8f, y + 1f);
                g.DrawLine(pen, x + 7f, y, x + 9.5f, y + 0.5f);
                g.DrawLine(pen, x + 9.5f, y + 0.5f, x + 10f, y + 3f);
                g.DrawLine(pen, x + 10f, y + 3f, x + 2f, y + 11f);
                g.DrawLine(pen, x + 2f, y + 11f, x - 1f, y + 11.5f);
                g.DrawLine(pen, x - 1f, y + 11.5f, x, y + 9f);
            }
        }

        private void DrawFooter(Graphics g, bool compactW)
        {
            using (Pen pen = new Pen(Theme.LineSoft, 1f))
            {
                g.DrawLine(pen, _padL, _footerY - 0.5f, _padL + _contentW, _footerY - 0.5f);
            }
            float cy = _footerY + 15f;
            float x = _padL;
            Theme.FillCircle(g, x + 4f, cy, 2.4f, Theme.Lime);
            Theme.Left(g, "后台计量中", Theme.Y(10f, FontStyle.Bold), Theme.Muted, new RectangleF(x + 12f, _footerY + 4f, 86f, 22f));
            Theme.Right(g, "数据仅保存在本机", Theme.Y(9.5f), Theme.Dim,
                new RectangleF(_padL + _contentW - 240f, _footerY + 4f, 240f, 22f));
        }

        private void DrawTooltipAndToast(Graphics g, int W, int H)
        {
            if (!string.IsNullOrEmpty(_toastText))
            {
                Font tf = Theme.Y(11.5f, FontStyle.Bold);
                Size ts = Theme.Measure(_toastText, tf);
                float tw = Math.Min(_appW - 40f, ts.Width + 36f);
                float th = 36f;
                float tx = (W - tw) / 2f;
                float ty = _titleBottom + 8f;
                // Opaque shadow-ish plate to keep the toast legible above charts.
                RectangleF back = new RectangleF(tx - 4f, ty - 4f, tw + 8f, th + 8f);
                Theme.FillRound(g, back, 12f, Color.FromArgb(5, 8, 12));
                RectangleF tr = new RectangleF(tx, ty, tw, th);
                Theme.FillRound(g, tr, 9f, Color.FromArgb(15, 22, 29));
                Theme.DrawRound(g, tr, 9f, Theme.LimeDim, 1f);
                Theme.Center(g, _toastText, tf, Theme.Text, new RectangleF(tr.X + 10f, tr.Y, tr.Width - 20f, tr.Height), true);
            }
        }

        // ------------------------------------------------------------------
        // Mouse and context menu
        // ------------------------------------------------------------------

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            string titleBtn = "";
            if (_btnMin.Contains(e.X, e.Y)) titleBtn = "min";
            else if (_btnMax.Contains(e.X, e.Y)) titleBtn = "max";
            else if (_btnClose.Contains(e.X, e.Y)) titleBtn = "close";
            else if (_settingsHit.Contains(e.X, e.Y)) titleBtn = "settings";
            if (titleBtn != _hoverTitleButton) _hoverTitleButton = titleBtn;

            bool overSpeedTest = _speedTestHit.Width > 0f && _speedTestHit.Contains(e.X, e.Y);
            _hoverSpeedTest = overSpeedTest;

            string rowKey = FindRowKey(e.Location);
            string prevRow = _hoverRowKey;
            _hoverRowKey = rowKey;

            NameHit hit = HitName(e.Location);

            bool overScrollbar = _maxHistoryScroll > 0f && e.X >= _padL + _contentW - 6f && e.X <= _padL + _contentW + 2f
                && e.Y >= _rowsTop && e.Y <= _rowsBottom;
            _hoverScrollbar = overScrollbar ? "1" : "";

            Cursor = (titleBtn == "settings" || hit != null || overSpeedTest) ? Cursors.Hand : Cursors.Default;
            if (string.IsNullOrEmpty(rowKey)) HideBubble();
            else if (rowKey != _bubbleKey || !_bubble.Visible) ShowBubble(rowKey, e.Location);
            else
            {
                NetworkSummary bn = FindNetwork(rowKey);
                if (bn != null) _bubble.UpdateNetwork(bn);
            }
            if (!string.IsNullOrEmpty(titleBtn) || prevRow != rowKey || overScrollbar || overSpeedTest)
            {
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hoverTitleButton = "";
            _hoverRowKey = null;
            _hoverScrollbar = "";
            _hoverSpeedTest = false;
            Cursor = Cursors.Default;
            HideBubble();
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            if (e.Button == MouseButtons.Right)
            {
                NameHit hit = HitName(e.Location);
                if (hit == null)
                {
                    // The whole history row is a valid context-menu target, not just the name text.
                    string rowKey = FindRowKey(e.Location);
                    if (!string.IsNullOrEmpty(rowKey))
                    {
                        hit = new NameHit { Key = rowKey, Rect = RectangleF.Empty };
                    }
                }
                if (hit != null)
                {
                    ShowNameMenu(hit, PointToScreen(e.Location));
                    return;
                }
            }
            if (e.Button == MouseButtons.Left)
            {
                if (_btnMin.Contains(e.X, e.Y)) { Raise(MinimizeRequested); return; }
                if (_btnMax.Contains(e.X, e.Y)) { Raise(MaximizeRequested); return; }
                if (_btnClose.Contains(e.X, e.Y)) { Raise(CloseRequested); return; }
                if (_settingsHit.Width > 0f && _settingsHit.Contains(e.X, e.Y)) { Raise(SettingsRequested); return; }
                if (_speedTestHit.Width > 0f && _speedTestHit.Contains(e.X, e.Y)) { Raise(SpeedTestRequested); return; }
                if (e.Y >= _appY && e.Y <= _titleBottom && e.X >= _appX && e.X <= _appX + _appW)
                {
                    Raise(TitleBarDragRequested);
                    return;
                }
                if (_maxHistoryScroll > 0f && e.X >= _padL + _contentW - 8f && e.Y >= _rowsTop && e.Y <= _rowsBottom)
                {
                    // Click in the scrollbar track pages the history list.
                    float page = Math.Max(40f, (_rowsBottom - _rowsTop) - _rowH);
                    _historyScroll += (e.Y < _rowsTop + (_rowsBottom - _rowsTop) * (_historyScroll + page) / Math.Max(1f, _maxHistoryScroll + page)) ? -page : page;
                    if (_historyScroll < 0f) _historyScroll = 0f;
                    if (_historyScroll > _maxHistoryScroll) _historyScroll = _maxHistoryScroll;
                    Invalidate();
                    Update();
                    return;
                }
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && e.Y >= _appY && e.Y <= _titleBottom && HitTitleButton(e.Location) < 0
                && !_settingsHit.Contains(e.Location))
            {
                Raise(TitleBarDoubleClickRequested);
                return;
            }
            base.OnMouseDoubleClick(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            HandleWheel(e.Delta);
            base.OnMouseWheel(e);
        }

        private int HitTitleButton(Point p)
        {
            if (_btnClose.Contains(p.X, p.Y)) return 2;
            if (_btnMax.Contains(p.X, p.Y)) return 1;
            if (_btnMin.Contains(p.X, p.Y)) return 0;
            return -1;
        }

        private NameHit HitName(Point p)
        {
            for (int i = _nameHits.Count - 1; i >= 0; i--)
            {
                if (_nameHits[i].Rect.Contains(p.X, p.Y)) return _nameHits[i];
            }
            return null;
        }

        private string FindRowKey(Point p)
        {
            if (_snapshot.Networks == null || _snapshot.Networks.Count == 0) return null;
            if (p.X < _padL || p.X > _padL + _contentW || p.Y < _rowsTop || p.Y >= _rowsBottom) return null;
            float stride = _rowH + _rowGap;
            if (stride <= 0f) return null;
            int startIndex = (int)Math.Round(_historyScroll / stride);
            float y = p.Y - _rowsTop;
            int visibleIndex = (int)Math.Floor(y / stride);
            int index = startIndex + visibleIndex;
            if (index < 0 || index >= _snapshot.Networks.Count) return null;
            float within = y - visibleIndex * stride;
            if (within > _rowH) return null;
            return _snapshot.Networks[index].Key;
        }

        private NetworkSummary FindNetwork(string key)
        {
            if (string.IsNullOrEmpty(key) || _snapshot.Networks == null) return null;
            for (int i = 0; i < _snapshot.Networks.Count; i++)
            {
                if (string.Equals(_snapshot.Networks[i].Key, key, StringComparison.Ordinal)) return _snapshot.Networks[i];
            }
            return null;
        }

        private void Raise(EventHandler handler)
        {
            if (handler != null) handler(this, EventArgs.Empty);
        }

        private void ShowNameMenu(NameHit hit, Point screenLocation)
        {
            NetworkSummary n = FindNetwork(hit.Key);
            if (n == null) return;
            HideBubble();
            Invalidate();
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Renderer = new DarkMenuRenderer();
            menu.BackColor = Theme.Panel;
            menu.ForeColor = Theme.Text;
            menu.Font = Theme.Y(12.5f);
            menu.ShowImageMargin = false;
            menu.ShowCheckMargin = false;
            menu.Padding = new Padding(2, 4, 2, 4);
            menu.Closed += delegate
            {
                // Dispose after the menu's own mouse/click processing has unwound.
                try
                {
                    if (IsHandleCreated) BeginInvoke(new Action(delegate { menu.Dispose(); }));
                }
                catch (InvalidOperationException) { }
            };

            ToolStripMenuItem rename = new ToolStripMenuItem(n.IsCustom ? "修改自定义名称…" : "自定义名称…");
            rename.ForeColor = Theme.Text;
            rename.Padding = new Padding(4, 4, 4, 4);
            rename.Click += delegate
            {
                PostUi(delegate { BeginRename(n.Key, n.RealName ?? "", n.CustomName ?? ""); });
            };
            menu.Items.Add(rename);

            if (n.IsCustom)
            {
                ToolStripMenuItem restore = new ToolStripMenuItem("恢复真实名称");
                restore.ForeColor = Theme.Text;
                restore.Padding = new Padding(4, 4, 4, 4);
                restore.Click += delegate { PostUi(delegate { RestoreRealName(n.Key); }); };
                menu.Items.Add(restore);
            }
            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem history = new ToolStripMenuItem("连接历史…");
            history.ForeColor = Theme.Text;
            history.Padding = new Padding(4, 4, 4, 4);
            history.Click += delegate { PostUi(delegate { OpenHistoryForNetwork(n); }); };
            menu.Items.Add(history);

            ToolStripMenuItem quota = new ToolStripMenuItem("设置流量限额…");
            quota.ForeColor = Theme.Text;
            quota.Padding = new Padding(4, 4, 4, 4);
            quota.Click += delegate { PostUi(delegate { OpenQuotaForNetwork(n.Key); }); };
            menu.Items.Add(quota);
            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem delete = new ToolStripMenuItem(n.IsCurrent ? "删除该网络（当前使用中）" : "删除该网络…");
            delete.ForeColor = n.IsCurrent ? Theme.Orange : Theme.Red;
            delete.Padding = new Padding(4, 4, 4, 4);
            delete.Click += delegate { PostUi(delegate { ConfirmDelete(n.Key); }); };
            menu.Items.Add(delete);
            menu.Show(screenLocation);
        }

        private void OpenQuotaForNetwork(string key)
        {
            Form owner = FindForm();
            using (QuotaRuleDialog dialog = new QuotaRuleDialog(_service, key, null))
            {
                if (dialog.ShowDialog(owner) == DialogResult.OK)
                {
                    RefreshFromService();
                    ShowToast("已保存流量限额规则");
                }
            }
        }

        private void OpenHistoryForNetwork(NetworkSummary network)
        {
            if (network == null) return;
            List<SessionRecord> sessions = _service.GetSessions(network.Key);
            using (SessionHistoryDialog dialog = new SessionHistoryDialog(network, sessions))
            {
                dialog.ShowDialog(FindForm());
            }
            RefreshFromService();
        }

        private void PostUi(Action action)
        {
            if (IsDisposed) return;
            try
            {
                if (IsHandleCreated) BeginInvoke(action);
                else action();
            }
            catch (InvalidOperationException) { }
        }

        private void BeginRename(string key, string realName, string existingCustom)
        {
            Form owner = FindForm();
            using (RenameDialog dialog = new RenameDialog(realName, existingCustom))
            {
                if (dialog.ShowDialog(owner) != DialogResult.OK) return;
                bool ok = _service.SetCustomName(key, dialog.Value);
                RefreshFromService();
                if (!ok)
                {
                    ShowToast("保存失败：该网络记录已不存在");
                    return;
                }
                NetworkSummary after = FindNetwork(key);
                if (after != null && after.IsCustom)
                    ShowToast("已自定义名称为「" + after.DisplayName + "」");
                else
                    ShowToast("已恢复真实名称");
            }
        }

        private void RestoreRealName(string key)
        {
            NetworkSummary before = FindNetwork(key);
            if (before == null) return;
            string real = before.RealName ?? "";
            bool ok = _service.SetCustomName(key, "");
            RefreshFromService();
            if (!ok)
            {
                ShowToast("恢复失败：该网络记录已不存在");
                return;
            }
            ShowToast("已恢复真实名称「" + real + "」");
        }

        private void ConfirmDelete(string key)
        {
            NetworkSummary n = FindNetwork(key);
            if (n == null) return;
            if (n.IsCurrent)
            {
                ShowToast("当前正在使用的网络不能删除，请先切换网络");
                return;
            }
            string display = n.DisplayName ?? "";
            using (DeleteDialog dialog = new DeleteDialog(display, n.RealName ?? "", n.IsCustom))
            {
                if (dialog.ShowDialog(FindForm()) != DialogResult.OK || !dialog.Confirmed) return;
                bool ok = _service.DeleteNetwork(key);
                RefreshFromService();
                ShowToast(ok ? "已删除网络「" + display + "」" : "删除失败：该网络可能正在使用或已被删除");
            }
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
            {
                if (_toastTimer != null)
                {
                    _toastTimer.Stop();
                    _toastTimer.Dispose();
                }
                if (_noticeTimer != null)
                {
                    _noticeTimer.Stop();
                    _noticeTimer.Dispose();
                }
                if (_bubble != null)
                {
                    _bubble.Dispose();
                }
            }
        }
    }
}
