using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using NetTraffic.Core;
using NetTraffic.Platform;
using NetTraffic.Service;

namespace NetTraffic.UI
{
    /// <summary>
    /// Full settings window in the selected "极光数据墙" visual language.
    /// Changes are persisted immediately through TrafficService.
    /// </summary>
    internal sealed class SettingsDialog : DarkDialogBase
    {
        private sealed class HitArea
        {
            public RectangleF Rect;
            public string Id;
        }

        private static readonly string[] PageTitles = { "启动与后台", "提醒与免打扰", "流量限额与提醒", "数据与备份", "关于" };
        private static readonly string[] PageSubtitles =
        {
            "决定程序何时启动、如何停留在系统托盘，以及关闭窗口时的行为。",
            "限额提醒通过 Windows 系统通知发送；免打扰时段内暂存，不消耗提醒次数。",
            "按单个网络或全部网络设置周期额度；达到预警比例和用完额度时各提醒一次。",
            "所有记录都只保存在这台电脑上，不会上传到网络。",
            "Netflow · 本地流量监测"
        };

        private readonly TrafficService _service;
        private readonly List<HitArea> _hits = new List<HitArea>();
        private readonly System.Windows.Forms.Timer _noticeTimer;
        private AppSettings _settings;
        private bool _autoStart;
        private int _page;
        private string _hotId = "";
        private RectangleF _closeRect;
        private string _noticeText = "";
        private Color _noticeColor = Theme.Lime;
        private DateTime _noticeUntil = DateTime.MinValue;
        private float _rulesScroll;
        private float _maxRulesScroll;
        private RectangleF _rulesListRect;
        private string _pendingDeleteRuleId = "";
        private DateTime _pendingDeleteUntil = DateTime.MinValue;
        private bool _winToastEnabled = true;
        private DateTime _winToastCheckedAt = DateTime.MinValue;
        private int _csvRange;
        private readonly Action<string, string> _notifyTest;
        private readonly System.Windows.Forms.Timer _winToastTimer;

        public SettingsDialog(TrafficService service)
            : this(service, null)
        {
        }

        public SettingsDialog(TrafficService service, Action<string, string> notifyTest)
        : base("Netflow // 设置", "设置")
        {
            _service = service;
            _notifyTest = notifyTest;
            Icon = TrayIcon.CreateAppIcon(32);
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(1020, 700);
            BackColor = Theme.App;
            _settings = _service.GetSettings();
            _autoStart = _service.IsAutoStartEnabled();
            Theme.DurationInMinutes = string.Equals(_settings.DurationUnit, "minutes", StringComparison.OrdinalIgnoreCase);

            _noticeTimer = new System.Windows.Forms.Timer();
            _noticeTimer.Interval = 200;
            _noticeTimer.Tick += delegate
            {
                if (DateTime.Now >= _noticeUntil)
                {
                    _noticeTimer.Stop();
                }
                Invalidate();
            };
            _winToastTimer = new System.Windows.Forms.Timer();
            _winToastTimer.Interval = 1500;
            _winToastTimer.Tick += delegate
            {
                if (_page == 1 && Visible) Invalidate();
            };
            _winToastTimer.Start();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Theme.App);
            // Soft aurora glows echoing the dashboard backdrop.
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddEllipse(-ClientSize.Width * 0.10f, -ClientSize.Height * 0.22f, ClientSize.Width * 0.62f, ClientSize.Height * 0.72f);
                using (PathGradientBrush b = new PathGradientBrush(p))
                {
                    b.CenterColor = Color.FromArgb(16, 200, 255, 61);
                    b.SurroundColors = new Color[] { Color.FromArgb(0, 200, 255, 61) };
                    g.FillPath(b, p);
                }
            }
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddEllipse(ClientSize.Width * 0.55f, ClientSize.Height * 0.42f, ClientSize.Width * 0.55f, ClientSize.Height * 0.68f);
                using (PathGradientBrush b = new PathGradientBrush(p))
                {
                    b.CenterColor = Color.FromArgb(11, 255, 138, 61);
                    b.SurroundColors = new Color[] { Color.FromArgb(0, 255, 138, 61) };
                    g.FillPath(b, p);
                }
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            _hits.Clear();

            int W = ClientSize.Width;
            int H = ClientSize.Height;
            float contentX = 252f;
            float contentW = W - contentX - 30f;
            float contentTop = 150f;
            float contentBottom = H - 64f;
            _closeRect = new RectangleF(W - 54f, 20f, 30f, 30f);

            DrawSidebar(g, H);
            DrawHeader(g, contentX, contentW);

            if (_page == 0) DrawGeneralPage(g, contentX, contentW, contentTop, contentBottom);
            else if (_page == 1) DrawNotificationPage(g, contentX, contentW, contentTop, contentBottom);
            else if (_page == 2) DrawQuotaPage(g, contentX, contentW, contentTop, contentBottom);
            else if (_page == 3) DrawDataPage(g, contentX, contentW, contentTop, contentBottom);
            else DrawAboutPage(g, contentX, contentW, contentTop, contentBottom);

            DrawFooterArea(g, contentX, contentW, H);
            DrawCloseButton(g);
            DrawNoticeBanner(g, W);

            using (GraphicsPath outline = Theme.RoundRect(new RectangleF(0.5f, 0.5f, W - 1f, H - 1f), 14f))
            using (Pen pen = new Pen(Theme.Line, 1f))
            {
                g.DrawPath(pen, outline);
            }
        }

        private void DrawSidebar(Graphics g, int H)
        {
            RectangleF bar = new RectangleF(0, 0, 230, H);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(232, Theme.TitleBar)))
            {
                g.FillRectangle(b, bar);
            }
            using (Pen pen = new Pen(Theme.LineSoft, 1f))
            {
                g.DrawLine(pen, 230f, 0f, 230f, H);
            }
            // Brand.
            using (Bitmap brandBitmap = IconArt.Render(64, true, false))
            {
                g.DrawImage(brandBitmap, new RectangleF(18f, 22f, 40f, 40f));
            }
            Theme.Left(g, "Netflow", Theme.Y(14f, FontStyle.Bold), Theme.Text, new RectangleF(68f, 25f, 150f, 22f));
            Theme.Left(g, "网络流量监测", Theme.Y(8.5f), Theme.Dim, new RectangleF(69f, 46f, 150f, 14f));

            string[] nav = { "常规", "通知与免打扰", "流量哨兵", "数据与备份", "关于" };
            string[] captions = { "GENERAL", "NOTIFICATIONS", "FLOW QUOTA", "DATA & BACKUP", "ABOUT" };
            float y = 98f;
            for (int i = 0; i < nav.Length; i++)
            {
                RectangleF r = new RectangleF(14f, y, 202f, 54f);
                bool selected = i == _page;
                string id = "nav:" + i;
                bool hover = _hotId == id;
                if (selected)
                {
                    Theme.FillRound(g, r, 9f, Color.FromArgb(21, 27, 22));
                    Theme.DrawRound(g, r, 9f, Color.FromArgb(56, 78, 32), 1f);
                    Theme.FillRound(g, new RectangleF(r.X + 1f, r.Y + 12f, 3f, r.Height - 24f), 1.5f, Theme.Lime);
                }
                else if (hover)
                {
                    Theme.FillRound(g, r, 9f, Theme.Panel);
                }
                Theme.Left(g, nav[i], Theme.Y(13.5f, selected ? FontStyle.Bold : FontStyle.Regular),
                    selected ? Theme.Text : (hover ? Color.FromArgb(200, 212, 225) : Theme.Muted),
                    new RectangleF(r.X + 20f, r.Y + 16f, r.Width - 34f, 22f));
                AddHit(r, id);
                y += 60f;
            }

            // Sidebar footer.
            using (Pen pen = new Pen(Theme.LineSoft, 1f))
            {
                g.DrawLine(pen, 22f, H - 92f, 208f, H - 92f);
            }
            Theme.FillCircle(g, 27f, H - 69f, 2.4f, Theme.Lime);
            Theme.Left(g, "后台计量中 · 本地存储", Theme.Y(10.5f, FontStyle.Bold), Theme.Muted,
                new RectangleF(36f, H - 80f, 176f, 22f));
            Theme.Left(g, "Netflow v0.6.5", Theme.D(9.5f), Theme.Dim,
                new RectangleF(40f, H - 58f, 186f, 18f));
            Theme.Left(g, "极光数据墙", Theme.D(9.5f), Theme.Dim,
                new RectangleF(40f, H - 40f, 186f, 18f));
        }

        private void DrawHeader(Graphics g, float x, float w)
        {
            Theme.Left(g, PageTitles[_page], Theme.Y(25f, FontStyle.Bold), Theme.Text,
                new RectangleF(x, 76f, w - 70f, 34f));
            Theme.Left(g, PageSubtitles[_page], Theme.Y(11.5f), Theme.Muted,
                new RectangleF(x, 116f, w - 70f, 20f));
        }

        private void DrawNoticeBanner(Graphics g, int W)
        {
            if (string.IsNullOrEmpty(_noticeText) || DateTime.Now >= _noticeUntil) return;
            Font nf = Theme.Y(10.5f, FontStyle.Bold);
            Size ns = Theme.Measure(_noticeText, nf);
            float nw = Math.Min(W - 80f, ns.Width + 40f);
            float nx = (W - nw) / 2f;
            RectangleF nr = new RectangleF(nx, 18f, nw, 36f);
            Theme.FillRound(g, new RectangleF(nx - 4f, 14f, nw + 8f, 44f), 11f, Color.FromArgb(5, 8, 12));
            Theme.FillRound(g, nr, 9f, Color.FromArgb(16, 23, 29));
            Theme.DrawRound(g, nr, 9f, Theme.Alpha(_noticeColor, 150), 1f);
            Theme.Center(g, _noticeText, nf, _noticeColor, nr, true);
        }

        private void DrawCloseButton(Graphics g)
        {
            bool hover = _hotId == "close";
            if (hover) Theme.FillRound(g, _closeRect, 7f, Theme.PanelHover);
            Color c = hover ? Theme.Text : Theme.Muted;
            float cx = _closeRect.X + _closeRect.Width / 2f;
            float cy = _closeRect.Y + _closeRect.Height / 2f;
            using (Pen pen = new Pen(c, 1.5f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawLine(pen, cx - 5f, cy - 5f, cx + 5f, cy + 5f);
                g.DrawLine(pen, cx + 5f, cy - 5f, cx - 5f, cy + 5f);
            }
            AddHit(_closeRect, "close");
        }

        private void DrawFooterArea(Graphics g, float x, float w, int H)
        {
            using (Pen pen = new Pen(Theme.LineSoft, 1f))
            {
                g.DrawLine(pen, x, H - 54f, x + w, H - 54f);
            }
            if (!string.IsNullOrEmpty(_noticeText) && DateTime.Now >= _noticeUntil)
            {
                _noticeText = "";
            }
            string hint;
            if (_page == 0) hint = "更改会立即保存到本机，无需点击确认。";
            else if (_page == 1) hint = "免打扰期间不弹窗、不消耗提醒次数；关闭桌面通知后不会产生新提醒。";
            else if (_page == 2) hint = "流量额度按接收 + 发送合计计算；每个周期预警与限额各提醒一次。";
            else if (_page == 3) hint = "数据仅保存在这台电脑上 · 支持 CSV 导出与 JSON 备份。";
            else hint = "Netflow · 本地计量工具 · 不依赖云端账户。";
            Theme.Left(g, hint, Theme.Y(10f), Theme.Dim, new RectangleF(x, H - 44f, w - 140f, 24f));
            Theme.Right(g, "Esc 关闭", Theme.Y(10f), Theme.Dim, new RectangleF(x + w - 130f, H - 44f, 130f, 24f));
        }

        private void AddHit(RectangleF rect, string id)
        {
            HitArea h = new HitArea();
            h.Rect = rect;
            h.Id = id;
            _hits.Add(h);
        }

        private HitArea HitAt(Point p)
        {
            for (int i = _hits.Count - 1; i >= 0; i--)
            {
                if (_hits[i].Rect.Contains(p.X, p.Y)) return _hits[i];
            }
            return null;
        }

        // ------------------------------------------------------------------
        // Shared visuals
        // ------------------------------------------------------------------

        private void DrawToggle(Graphics g, RectangleF track, bool on)
        {
            Theme.FillRound(g, track, track.Height / 2f, on ? Theme.Lime : Theme.Inset);
            if (!on) Theme.DrawRound(g, track, track.Height / 2f, Theme.Line, 1f);
            float d = track.Height - 6f;
            float x = on ? track.Right - d - 3f : track.X + 3f;
            Theme.FillCircle(g, x, track.Y + 3f, d, d, on ? Theme.LimeInk : Theme.Muted);
        }

        private float DrawToggleCard(Graphics g, RectangleF card, string id, string title, string subtitle, bool on)
        {
            bool hover = _hotId == id;
            Theme.DrawPanel(g, card, 11f, hover ? Theme.PanelHover : Theme.Panel, hover ? Theme.LimeDim : Theme.Line);
            Theme.Left(g, title, Theme.Y(13f, FontStyle.Bold), Theme.Text, new RectangleF(card.X + 18f, card.Y + 12f, card.Width - 100f, 22f));
            Theme.Left(g, subtitle, Theme.Y(10.5f), Theme.Muted, new RectangleF(card.X + 18f, card.Y + 36f, card.Width - 100f, 20f));
            RectangleF track = new RectangleF(card.Right - 18f - 46f, card.Y + (card.Height - 24f) / 2f, 46f, 24f);
            DrawToggle(g, track, on);
            AddHit(card, id);
            return card.Bottom;
        }

        private void DrawInfoCard(Graphics g, RectangleF card, string title, string body, Color accent)
        {
            Theme.FillRound(g, card, 11f, Theme.Inset);
            Theme.DrawRound(g, card, 11f, Theme.LineSoft, 1f);
            Theme.FillRound(g, new RectangleF(card.X + 16f, card.Y + 17f, 3f, card.Height - 34f), 1.5f, accent);
            Theme.Left(g, title, Theme.Y(12f, FontStyle.Bold), Theme.Text, new RectangleF(card.X + 30f, card.Y + 12f, card.Width - 46f, 22f));
            Theme.Wrap(g, body, Theme.Y(10.5f), Theme.Muted, new RectangleF(card.X + 30f, card.Y + 34f, card.Width - 46f, card.Height - 42f));
        }

        private void DrawActionButton(Graphics g, RectangleF r, string id, string text, bool primary, bool danger)
        {
            bool hover = _hotId == id;
            if (primary)
            {
                Theme.FillRound(g, r, 8f, hover ? Color.FromArgb(220, 255, 120) : Theme.Lime);
                Theme.Center(g, text, Theme.Y(12f, FontStyle.Bold), Theme.LimeInk, r, false);
            }
            else
            {
                Color fill = hover ? Theme.PanelHover : Theme.Panel;
                Theme.FillRound(g, r, 8f, fill);
                Theme.DrawRound(g, r, 8f, hover ? (danger ? Theme.Red : Theme.LimeDim) : Theme.Line, 1f);
                Theme.Center(g, text, Theme.Y(11.5f, FontStyle.Bold), danger ? Theme.Red : Theme.Text, r, false);
            }
            AddHit(r, id);
        }

        // ------------------------------------------------------------------
        // Page 0: General
        // ------------------------------------------------------------------

        private void DrawGeneralPage(Graphics g, float x, float w, float top, float bottom)
        {
            float y = top;
            y = DrawToggleCard(g, new RectangleF(x, y, w, 64f), "toggle:autostart", "开机自动启动",
                "登录 Windows 后自动在后台运行，无需手动打开。", _autoStart) + 10f;
            y = DrawToggleCard(g, new RectangleF(x, y, w, 64f), "toggle:openwindow", "手动启动时打开主窗口",
                "关闭时，双击程序也只在后台计量；之后点击托盘图标仍可打开主窗口。", _settings.OpenWindowOnLaunch) + 10f;
            y = DrawToggleCard(g, new RectangleF(x, y, w, 64f), "toggle:closetotray", "关闭窗口时最小化到托盘",
                "关闭主窗口不会退出计量；关闭此项后点击窗口 × 将直接退出程序。", _settings.CloseToTray) + 10f;

            y = DrawDurationUnitCard(g, new RectangleF(x, y, w, 64f)) + 10f;
            y = DrawBillingDayCard(g, new RectangleF(x, y, w, 62f)) + 10f;

            DrawInfoCard(g, new RectangleF(x, y, w, 86f), "计量说明",
                "程序每秒读取本机网卡的累计收发字节数，并按网络名称归档。切换网络时自动保存上一次连接，不会把不同网络的流量混在一起。",
                Theme.Lime);
            y += 96f;

            Theme.Left(g, "当前版本：v0.6.5 · 数据目录", Theme.Y(10.5f), Theme.Dim,
                new RectangleF(x, Math.Min(y, bottom - 24f), w, 22f));
        }

        private float DrawBillingDayCard(Graphics g, RectangleF card)
        {
            Theme.DrawPanel(g, card, 11f, Theme.Panel, Theme.Line);
            Theme.Left(g, "每月账单日", Theme.Y(13f, FontStyle.Bold), Theme.Text,
                new RectangleF(card.X + 18f, card.Y + 9f, card.Width - 300f, 22f));
            Theme.Left(g, "月度限额从这一天开始新一轮统计（1–28 日）。", Theme.Y(10.5f), Theme.Muted,
                new RectangleF(card.X + 18f, card.Y + 32f, card.Width - 300f, 20f));
            RectangleF box = new RectangleF(card.Right - 216f, card.Y + (card.Height - 32f) / 2f, 198f, 32f);
            Theme.FillRound(g, box, 8f, Theme.Inset);
            Theme.DrawRound(g, box, 8f, Theme.LineSoft, 1f);
            Theme.Left(g, "每月", Theme.Y(10f), Theme.Muted, new RectangleF(box.X + 12f, box.Y, 38f, box.Height));
            Theme.Center(g, _settings.BillingDay.ToString(CultureInfo.InvariantCulture) + " 日",
                Theme.Y(11.5f, FontStyle.Bold), Theme.Lime,
                new RectangleF(box.X + 46f, box.Y, 76f, box.Height), false);
            RectangleF minus = new RectangleF(box.Right - 66f, box.Y + 2f, 28f, 28f);
            RectangleF plus = new RectangleF(box.Right - 34f, box.Y + 2f, 28f, 28f);
            DrawStepButton(g, minus, false, _hotId == "bill:dec");
            DrawStepButton(g, plus, true, _hotId == "bill:inc");
            AddHit(new RectangleF(minus.X - 2f, minus.Y - 2f, minus.Width + 4f, minus.Height + 4f), "bill:dec");
            AddHit(new RectangleF(plus.X - 2f, plus.Y - 2f, plus.Width + 4f, plus.Height + 4f), "bill:inc");
            return card.Bottom;
        }

        private float DrawDurationUnitCard(Graphics g, RectangleF card)
        {
            Theme.DrawPanel(g, card, 11f, Theme.Panel, Theme.Line);
            Theme.Left(g, "时间单位", Theme.Y(13f, FontStyle.Bold), Theme.Text,
                new RectangleF(card.X + 18f, card.Y + 12f, card.Width - 240f, 22f));
            Theme.Left(g, "连接时长等时间数据的显示单位。", Theme.Y(10.5f), Theme.Muted,
                new RectangleF(card.X + 18f, card.Y + 36f, card.Width - 240f, 20f));

            float segW = 168f;
            float segH = 32f;
            RectangleF seg = new RectangleF(card.Right - 18f - segW, card.Y + (card.Height - segH) / 2f, segW, segH);
            Theme.FillRound(g, seg, 8f, Theme.Inset);
            Theme.DrawRound(g, seg, 8f, Theme.Line, 1f);
            bool minutes = string.Equals(_settings.DurationUnit, "minutes", StringComparison.OrdinalIgnoreCase);
            Font optionFont = Theme.Y(11f, FontStyle.Bold);
            RectangleF secRect = new RectangleF(seg.X + 3f, seg.Y + 3f, seg.Width / 2f - 4.5f, seg.Height - 6f);
            RectangleF minRect = new RectangleF(seg.X + seg.Width / 2f + 1.5f, seg.Y + 3f, seg.Width / 2f - 4.5f, seg.Height - 6f);
            if (!minutes)
            {
                Theme.FillRound(g, secRect, 6f, Theme.Lime);
                Theme.Center(g, "秒", optionFont, Theme.LimeInk, secRect, false);
                Theme.Center(g, "分钟", optionFont, Theme.Muted, minRect, false);
            }
            else
            {
                Theme.Center(g, "秒", optionFont, Theme.Muted, secRect, false);
                Theme.FillRound(g, minRect, 6f, Theme.Lime);
                Theme.Center(g, "分钟", optionFont, Theme.LimeInk, minRect, false);
            }
            AddHit(secRect, "unit:seconds");
            AddHit(minRect, "unit:minutes");
            return card.Bottom;
        }

        // ------------------------------------------------------------------
        // Page 1: Notifications and quiet hours
        // ------------------------------------------------------------------

        private void DrawNotificationPage(Graphics g, float x, float w, float top, float bottom)
        {
            float y = top;
            bool winOn = WindowsToastEnabled(false);
            RectangleF winCard = new RectangleF(x, y, w, 128f);
            Theme.DrawPanel(g, winCard, 11f, Theme.Panel, Theme.Line);
            Theme.Left(g, "Windows 系统通知", Theme.Y(13f, FontStyle.Bold), Theme.Text,
                new RectangleF(winCard.X + 18f, winCard.Y + 12f, 260f, 22f));
            Theme.Left(g, winOn ? "Windows 通知已开启，限额提醒会通过系统通知弹出。" : "Windows 通知已关闭，限额提醒只在应用内顶部横幅显示。",
                Theme.Y(10.5f), winOn ? Theme.Muted : Theme.Orange,
                new RectangleF(winCard.X + 18f, winCard.Y + 36f, winCard.Width - 280f, 20f));
            // Right-hand state pill and shortcut to the Windows settings page.
            string stateText = winOn ? "已开启" : "已关闭";
            Font stateFont = Theme.Y(10f, FontStyle.Bold);
            Size stSize = Theme.Measure(stateText, stateFont);
            RectangleF pill = new RectangleF(winCard.Right - 18f - stSize.Width - 30f, winCard.Y + 12f, stSize.Width + 30f, 22f);
            Theme.FillRound(g, pill, 5f, Theme.Alpha(winOn ? Theme.Green : Theme.Red, 20));
            Theme.DrawRound(g, pill, 5f, Theme.Alpha(winOn ? Theme.Green : Theme.Red, 95), 1f);
            Theme.FillCircle(g, pill.X + 12f, pill.Y + pill.Height / 2f, 2f, winOn ? Theme.Green : Theme.Red);
            Theme.Left(g, stateText, stateFont, winOn ? Theme.Green : Theme.Red, new RectangleF(pill.X + 18f, pill.Y, pill.Width - 20f, pill.Height));
            RectangleF btn = new RectangleF(winCard.Right - 18f - 124f, winCard.Y + 86f, 124f, 30f);
            DrawActionButton(g, btn, "btn:winotsettings", "打开系统通知设置", false, false);
            AddHit(btn, "btn:winotsettings");
            RectangleF testBtn = new RectangleF(winCard.X + 18f, winCard.Y + 86f, 116f, 30f);
            DrawActionButton(g, testBtn, "btn:testnotify", "发送测试通知", false, false);
            AddHit(testBtn, "btn:testnotify");
            y = winCard.Bottom + 10f;

            y = DrawToggleCard(g, new RectangleF(x, y, w, 72f), "toggle:notifications", "桌面通知",
                "允许通过 Windows 系统通知弹出流量预警和额度用完提示。", _settings.DesktopNotifications) + 10f;
            y = DrawToggleCard(g, new RectangleF(x, y, w, 72f), "toggle:quiet", "免打扰时段",
                "开启后，在设定时段内不弹出限额提醒；提醒会保留到时段结束后发送。", _settings.QuietHoursEnabled) + 12f;

            RectangleF card = new RectangleF(x, y, w, 148f);
            Theme.DrawPanel(g, card, 11f, Theme.Panel, Theme.Line);
            Theme.Left(g, "免打扰时间", Theme.Y(13f, FontStyle.Bold), Theme.Text, new RectangleF(card.X + 18f, card.Y + 12f, 240f, 22f));
            Theme.Left(g, "时段内暂存未发送的提醒，结束后自动补发，不消耗提醒次数。", Theme.Y(10.5f), Theme.Muted,
                new RectangleF(card.X + 18f, card.Y + 34f, card.Width - 36f, 20f));

            float boxY = card.Y + 62f;
            float boxW = 238f;
            float boxH = 68f;
            RectangleF startRect = new RectangleF(card.X + 18f, boxY, boxW, boxH);
            RectangleF endRect = new RectangleF(startRect.Right + 44f, boxY, boxW, boxH);
            DrawTimeBox(g, startRect, "开始", _settings.QuietStartHour, "quiet:start", _settings.QuietHoursEnabled);
            DrawTimeBox(g, endRect, "结束", _settings.QuietEndHour, "quiet:end", _settings.QuietHoursEnabled);
            Theme.Center(g, "→", Theme.Y(16f, FontStyle.Bold), Theme.Dim,
                new RectangleF(startRect.Right, boxY, 44f, boxH), false);

            float noteX = endRect.Right + 18f;
            float noteW = card.Right - 18f - noteX;
            Theme.Wrap(g, "跨夜会自动识别，例如 22:00 → 08:00。\r\n开始与结束相同视为关闭免打扰。",
                Theme.Y(10f), Theme.Dim, new RectangleF(noteX, boxY + 4f, noteW, boxH - 8f));

        }

        private bool WindowsToastEnabled(bool force)
        {
            if (force || (DateTime.Now - _winToastCheckedAt).TotalSeconds >= 2.0)
            {
                _winToastEnabled = WindowsNotifications.IsToastEnabled();
                _winToastCheckedAt = DateTime.Now;
            }
            return _winToastEnabled;
        }

        private void DrawTimeBox(Graphics g, RectangleF r, string caption, int hour, string prefix, bool enabled)
        {
            Theme.FillRound(g, r, 9f, Theme.Inset);
            Theme.DrawRound(g, r, 9f, Theme.LineSoft, 1f);
            Theme.Left(g, caption, Theme.Y(10f), Theme.Muted, new RectangleF(r.X + 14f, r.Y + 8f, r.Width - 28f, 16f));
            string time = hour.ToString("00", CultureInfo.InvariantCulture) + ":00";
            Theme.Left(g, time, Theme.D(27f, FontStyle.Bold), enabled ? Theme.Lime : Theme.Dim,
                new RectangleF(r.X + 14f, r.Y + 25f, r.Width - 90f, 36f));

            float cy = r.Y + r.Height / 2f;
            RectangleF minus = new RectangleF(r.Right - 66f, cy - 14f, 28f, 28f);
            RectangleF plus = new RectangleF(r.Right - 32f, cy - 14f, 28f, 28f);
            DrawStepButton(g, minus, false, _hotId == prefix + ":-1");
            DrawStepButton(g, plus, true, _hotId == prefix + ":+1");
            AddHit(new RectangleF(minus.X - 2f, minus.Y - 2f, minus.Width + 4f, minus.Height + 4f), prefix + ":-1");
            AddHit(new RectangleF(plus.X - 2f, plus.Y - 2f, plus.Width + 4f, plus.Height + 4f), prefix + ":+1");
        }

        private void DrawStepButton(Graphics g, RectangleF r, bool plus, bool hover)
        {
            Theme.FillRound(g, r, 7f, hover ? Theme.PanelHover : Color.FromArgb(16, 22, 31));
            Theme.DrawRound(g, r, 7f, hover ? Theme.LimeDim : Theme.Line, 1f);
            float cx = r.X + r.Width / 2f;
            float cy = r.Y + r.Height / 2f;
            Color c = hover ? Theme.Lime : Theme.Muted;
            using (Pen pen = new Pen(c, 1.6f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawLine(pen, cx - 5f, cy, cx + 5f, cy);
                if (plus) g.DrawLine(pen, cx, cy - 5f, cx, cy + 5f);
            }
        }

        // ------------------------------------------------------------------
        // Page 2: Quota rules
        // ------------------------------------------------------------------

        private void DrawQuotaPage(Graphics g, float x, float w, float top, float bottom)
        {
            // New-rule button in header.
            DrawActionButton(g, new RectangleF(x + w - 124f, 76f, 124f, 36f), "btn:addrule", "+ 新建限额", true, false);

            List<QuotaRule> rules = _settings.Rules ?? new List<QuotaRule>();
            RectangleF list = new RectangleF(x, top, w, bottom - top);
            _rulesListRect = list;
            if (rules.Count == 0)
            {
                _rulesScroll = 0f;
                _maxRulesScroll = 0f;
                RectangleF empty = new RectangleF(x, top + 6f, w, 214f);
                Theme.FillRound(g, empty, 12f, Theme.Panel);
                Theme.DrawRound(g, empty, 12f, Theme.Line, 1f);
                float cx = empty.X + empty.Width / 2f;
                Theme.FillCircle(g, cx - 20f, empty.Y + 54f, 20f, Theme.Alpha(Theme.Lime, 16));
                Theme.DrawRound(g, new RectangleF(cx - 40f, empty.Y + 34f, 40f, 40f), 20f, Theme.Alpha(Theme.Lime, 80), 1f);
                Theme.Center(g, "额", Theme.Y(15f, FontStyle.Bold), Theme.Lime, new RectangleF(cx - 40f, empty.Y + 34f, 40f, 40f), false);
                Theme.Center(g, "还没有流量限额规则", Theme.Y(15f, FontStyle.Bold), Theme.Text,
                    new RectangleF(empty.X + 20f, empty.Y + 86f, empty.Width - 40f, 26f));
                Theme.Center(g, "右键历史网络名称选择「设置流量限额…」，或点击下方按钮创建。",
                    Theme.Y(11f), Theme.Muted, new RectangleF(empty.X + 20f, empty.Y + 114f, empty.Width - 40f, 22f));
                RectangleF add = new RectangleF(cx - 66f, empty.Y + 152f, 132f, 36f);
                DrawActionButton(g, add, "btn:addrule", "+ 新建限额规则", true, false);
                return;
            }

            float cardH = 108f;
            float gap = 10f;
            float contentH = rules.Count * (cardH + gap) - gap;
            _maxRulesScroll = Math.Max(0f, contentH - list.Height);
            if (_rulesScroll < 0f) _rulesScroll = 0f;
            if (_rulesScroll > _maxRulesScroll) _rulesScroll = _maxRulesScroll;

            GraphicsState state = g.Save();
            Region oldClip = g.Clip;
            g.SetClip(list);
            UsageSnapshot snapshot = _service.GetSnapshot();
            for (int i = 0; i < rules.Count; i++)
            {
                QuotaRule rule = rules[i];
                if (rule == null) continue;
                RectangleF card = new RectangleF(x, top - _rulesScroll + i * (cardH + gap), w - 10f, cardH);
                if (card.Bottom <= list.Top || card.Y >= list.Bottom) continue;
                DrawRuleCard(g, card, i, rule, snapshot, list);
            }
            g.Clip = oldClip;
            g.Restore(state);

            // Custom slim scrollbar.
            if (_maxRulesScroll > 0f)
            {
                RectangleF track = new RectangleF(x + w - 4f, top, 4f, list.Height);
                Theme.FillRound(g, track, 2f, Theme.Inset);
                float thumbH = Math.Max(34f, list.Height * list.Height / contentH);
                float thumbY = top + (list.Height - thumbH) * (_rulesScroll / _maxRulesScroll);
                Theme.FillRound(g, new RectangleF(track.X, thumbY, 4f, thumbH), 2f, Theme.LimeDim);
            }
        }

        private void DrawRuleCard(Graphics g, RectangleF card, int index, QuotaRule rule, UsageSnapshot snapshot, RectangleF clip)
        {
            bool enabled = rule.Enabled;
            bool cardHover = _hotId == "rule:edit:" + index || _hotId == "rule:delete:" + index || _hotId == "rule:toggle:" + index;
            Color fill = enabled ? (cardHover ? Theme.PanelHover : Theme.Panel) : Theme.Blend(Theme.Panel, Theme.App, 0.35f);
            Theme.DrawPanel(g, card, 11f, fill, cardHover ? Theme.LimeDim : (enabled ? Theme.Line : Theme.LineSoft));
            if (enabled)
            {
                Theme.FillRound(g, new RectangleF(card.X + 2f, card.Y + 16f, 3f, card.Height - 32f), 1.5f, Theme.Lime);
            }

            NetworkSummary network = null;
            if (snapshot != null && snapshot.Networks != null && rule.NetworkKey != "*")
            {
                foreach (NetworkSummary n in snapshot.Networks)
                {
                    if (n != null && string.Equals(n.Key, rule.NetworkKey, StringComparison.Ordinal)) { network = n; break; }
                }
            }
            Color accent = !enabled ? Theme.Dim : (rule.NetworkKey == "*" ? Theme.Cyan : (network != null ? KindColor(network.Kind) : Theme.Lime));
            RectangleF icon = new RectangleF(card.X + 18f, card.Y + 18f, 40f, 40f);
            Theme.FillRound(g, icon, 9f, Theme.Alpha(accent, enabled ? 22 : 10));
            Theme.DrawRound(g, icon, 9f, Theme.Alpha(accent, enabled ? 86 : 40), 1f);
            string glyph = rule.NetworkKey == "*" ? "ALL" : (network != null ? Theme.KindLetter(network.Kind) : "网");
            Theme.Center(g, glyph, Theme.D(rule.NetworkKey == "*" ? 10f : 13f, FontStyle.Bold), accent, icon, false);

            string scopeName = rule.NetworkKey == "*" ? "全部网络" : (network != null ? (network.DisplayName ?? network.RealName ?? rule.NetworkKey) : "指定网络");
            string title = string.IsNullOrEmpty(rule.Name) ? scopeName + " · " + PeriodShort(rule) : rule.Name;
            string periodText = PeriodText(rule);
            string warnText = rule.WarnPercent > 0 ? ("预警线 " + rule.WarnPercent + "%") : "仅到额度提醒";
            float textX = card.X + 70f;
            float textW = card.Width - 70f - 150f;
            Theme.Left(g, title, Theme.Y(12.5f, FontStyle.Bold), enabled ? Theme.Text : Theme.Muted,
                new RectangleF(textX, card.Y + 11f, textW, 21f));
            Theme.Left(g, scopeName + " · " + periodText + " · " + warnText,
                Theme.Y(10f), Theme.Muted, new RectangleF(textX, card.Y + 32f, textW, 18f));

            long used = 0;
            string periodLabel;
            bool inPeriod = _service.GetQuotaUsage(rule, DateTime.Now, out used, out periodLabel);
            long limit = Math.Max(1L, rule.LimitBytes);
            double fraction = inPeriod ? Math.Max(0.0, Math.Min(1.0, (double)used / (double)limit)) : 0.0;
            int percent = inPeriod ? (int)Math.Min(9999.0, Math.Floor((double)used * 100.0 / (double)limit)) : 0;
            bool nearWarn = rule.WarnPercent > 0 && used >= QuotaEvaluator.WarnBytesFor(rule) && used < rule.LimitBytes;
            bool overLimit = used >= rule.LimitBytes;
            Color barColor = !enabled ? Theme.Dim : (overLimit ? Theme.Red : (nearWarn ? Theme.Orange : Theme.Lime));
            string progress;
            if (inPeriod)
            {
                progress = periodLabel + "已用 " + ByteFormatter.Format(used) + " / " + ByteFormatter.Format(rule.LimitBytes)
                    + (overLimit ? " · 已超额" : " · " + percent + "%");
            }
            else
            {
                progress = "当前不在生效日期内（" + (rule.StartDate ?? "") + " 至 " + (rule.EndDate ?? "") + "）";
            }
            Theme.Left(g, progress, Theme.Y(10.5f, FontStyle.Bold), enabled ? barColor : Theme.Dim,
                new RectangleF(textX, card.Y + 49f, textW, 18f));
            if (inPeriod && enabled)
            {
                long projected;
                long projectedUsed;
                string forecastLabel;
                if (_service.TryProjectQuota(rule, DateTime.Now, out projectedUsed, out projected, out forecastLabel))
                {
                    string forecastText = "按当前速度预计本期 " + ByteFormatter.Format(projected)
                        + (projected > rule.LimitBytes ? " · 可能超出限额" : " · 在限额内");
                    Theme.Left(g, forecastText, Theme.Y(9.5f), projected > rule.LimitBytes ? Theme.Orange : Theme.Dim,
                        new RectangleF(textX, card.Y + 67f, textW, 16f));
                }
            }
            float barW = textW;
            RectangleF barTrack = new RectangleF(textX, card.Y + 90f, barW, 5f);
            Theme.FillRound(g, barTrack, 2.5f, Theme.Inset);
            if (fraction > 0.0)
            {
                float fillW = Math.Max(4f, (float)(barW * fraction));
                Theme.FillRound(g, new RectangleF(textX, card.Y + 90f, fillW, 5f), 2.5f, barColor);
            }

            // Right-hand controls.
            RectangleF trackRect = new RectangleF(card.Right - 20f - 44f, card.Y + 16f, 44f, 24f);
            DrawToggle(g, trackRect, enabled);
            RectangleF toggleHit = new RectangleF(trackRect.X - 4f, trackRect.Y - 4f, trackRect.Width + 8f, trackRect.Height + 8f);
            AddRuleHit(toggleHit, clip, "rule:toggle:" + index);

            RectangleF edit = new RectangleF(card.Right - 20f - 112f, card.Y + 54f, 54f, 26f);
            RectangleF del = new RectangleF(card.Right - 20f - 52f, card.Y + 54f, 52f, 26f);
            DrawSmallButton(g, edit, "编辑", "rule:edit:" + index, false);
            bool pendingDelete = string.Equals(_pendingDeleteRuleId, rule.Id, StringComparison.Ordinal) && DateTime.Now < _pendingDeleteUntil;
            DrawSmallButton(g, del, pendingDelete ? "确认" : "删除", "rule:delete:" + index, true, pendingDelete);
            AddRuleHit(edit, clip, "rule:edit:" + index);
            AddRuleHit(del, clip, "rule:delete:" + index);
        }

        private void AddRuleHit(RectangleF rect, RectangleF clip, string id)
        {
            RectangleF visible = RectangleF.Intersect(rect, clip);
            if (visible.Width > 0f && visible.Height > 0f) AddHit(visible, id);
        }

        private void DrawSmallButton(Graphics g, RectangleF r, string text, string id, bool danger)
        {
            DrawSmallButton(g, r, text, id, danger, false);
        }

        private void DrawSmallButton(Graphics g, RectangleF r, string text, string id, bool danger, bool hotDanger)
        {
            bool hover = _hotId == id;
            Color fill = hotDanger ? Color.FromArgb(150, 36, 48) : (hover ? (danger ? Color.FromArgb(54, 28, 34) : Theme.PanelHover) : Theme.Inset);
            Theme.FillRound(g, r, 6f, fill);
            Theme.DrawRound(g, r, 6f, hotDanger ? Theme.Red : (hover ? (danger ? Theme.Red : Theme.LimeDim) : Theme.LineSoft), 1f);
            Color c = hotDanger ? Color.White : (danger ? Theme.Red : Theme.Text);
            Theme.Center(g, text, Theme.Y(10f, FontStyle.Bold), c, r, false);
        }

        private static Color KindColor(string kind)
        {
            if (string.Equals(kind, NetworkKinds.Wifi, StringComparison.Ordinal)) return Theme.Lime;
            if (string.Equals(kind, NetworkKinds.Ethernet, StringComparison.Ordinal)) return Theme.Purple;
            return Theme.Cyan;
        }

        private static string PeriodShort(QuotaRule rule)
        {
            if (rule.Period == QuotaPeriods.Daily) return "每日";
            if (rule.Period == QuotaPeriods.Weekly) return "每周";
            if (rule.Period == QuotaPeriods.Monthly) return "每月";
            return "自定义";
        }

        private static string PeriodText(QuotaRule rule)
        {
            if (rule.Period == QuotaPeriods.Daily) return "每日";
            if (rule.Period == QuotaPeriods.Weekly) return "每周（周一起）";
            if (rule.Period == QuotaPeriods.Monthly) return "每月";
            return "自定义 " + (rule.StartDate ?? "") + " 至 " + (rule.EndDate ?? "");
        }

        // ------------------------------------------------------------------
        // Page 3: Data and backup
        // ------------------------------------------------------------------

        private void DrawDataPage(Graphics g, float x, float w, float top, float bottom)
        {
            float y = top;
            RectangleF pathCard = new RectangleF(x, y, w, 84f);
            Theme.DrawPanel(g, pathCard, 11f, Theme.Panel, Theme.Line);
            Theme.Left(g, "数据文件位置", Theme.Y(13f, FontStyle.Bold), Theme.Text, new RectangleF(pathCard.X + 18f, pathCard.Y + 12f, 320f, 22f));
            RectangleF pathBox = new RectangleF(pathCard.X + 18f, pathCard.Y + 44f, pathCard.Width - 160f, 30f);
            Theme.FillRound(g, pathBox, 7f, Theme.Inset);
            Theme.DrawRound(g, pathBox, 7f, Theme.LineSoft, 1f);
            Theme.Left(g, _service.DataPath ?? "", Theme.D(10.5f), Theme.Muted, new RectangleF(pathBox.X + 12f, pathBox.Y, pathBox.Width - 24f, pathBox.Height));
            DrawActionButton(g, new RectangleF(pathCard.Right - 132f, pathCard.Y + 42f, 114f, 34f), "btn:datadir", "打开数据目录", false, false);
            y = pathCard.Bottom + 12f;

            RectangleF csvCard = new RectangleF(x, y, w, 86f);
            Theme.DrawPanel(g, csvCard, 11f, Theme.Panel, Theme.Line);
            Theme.Left(g, "导出流量报表（CSV）", Theme.Y(13f, FontStyle.Bold), Theme.Text, new RectangleF(csvCard.X + 18f, csvCard.Y + 12f, 420f, 22f));
            string[] rangeNames = { "全部", "近 7 天", "近 30 天" };
            float rangeX = csvCard.X + 18f;
            Font rangeFont = Theme.Y(10.5f, FontStyle.Bold);
            for (int i = 0; i < rangeNames.Length; i++)
            {
                float rw = i == 0 ? 50f : 68f;
                RectangleF r = new RectangleF(rangeX, csvCard.Y + 44f, rw, 28f);
                bool active = _csvRange == i;
                Theme.FillRound(g, r, 6f, active ? Theme.Lime : (_hotId == "csvrange:" + i ? Theme.PanelHover : Theme.Inset));
                Theme.DrawRound(g, r, 6f, active ? Theme.Lime : Theme.LineSoft, 1f);
                Theme.Center(g, rangeNames[i], rangeFont, active ? Theme.LimeInk : Theme.Muted, r, false);
                AddHit(r, "csvrange:" + i);
                rangeX += rw + 6f;
            }
            DrawActionButton(g, new RectangleF(csvCard.Right - 130f, csvCard.Y + 24f, 112f, 36f), "btn:exportcsv", "导出 CSV", false, false);
            y = csvCard.Bottom + 12f;

            RectangleF backupCard = new RectangleF(x, y, w, 86f);
            Theme.DrawPanel(g, backupCard, 11f, Theme.Panel, Theme.Line);
            Theme.Left(g, "备份与恢复（JSON）", Theme.Y(13f, FontStyle.Bold), Theme.Text, new RectangleF(backupCard.X + 18f, backupCard.Y + 12f, 420f, 22f));
            DrawActionButton(g, new RectangleF(backupCard.Right - 250f, backupCard.Y + 38f, 112f, 34f), "btn:backup", "备份数据", false, false);
            DrawActionButton(g, new RectangleF(backupCard.Right - 130f, backupCard.Y + 38f, 112f, 34f), "btn:restore", "恢复备份…", false, false);
        }

        // ------------------------------------------------------------------
        // Page 4: About
        // ------------------------------------------------------------------

        private void DrawAboutPage(Graphics g, float x, float w, float top, float bottom)
        {
            RectangleF hero = new RectangleF(x, top, w, 116f);
            Theme.DrawPanel(g, hero, 12f, Theme.Panel, Theme.Line);
            using (Bitmap brandBitmap = IconArt.Render(96, true, false))
            {
                g.DrawImage(brandBitmap, new RectangleF(hero.X + 18f, hero.Y + 20f, 56f, 56f));
            }
            Theme.Left(g, "Netflow", Theme.Y(19f, FontStyle.Bold), Theme.Text, new RectangleF(hero.X + 88f, hero.Y + 20f, hero.Width - 110f, 30f));
            Theme.Left(g, "极光数据墙 · v0.6.5", Theme.Y(10f, FontStyle.Bold), Theme.Lime,
                new RectangleF(hero.X + 89f, hero.Y + 53f, hero.Width - 110f, 18f));
            Theme.Left(g, "本地计量工具 · C# / WinForms（.NET Framework 4.x）", Theme.Y(10.5f), Theme.Muted,
                new RectangleF(hero.X + 89f, hero.Y + 75f, hero.Width - 110f, 20f));

            float y = hero.Bottom + 14f;
            RectangleF features = new RectangleF(x, y, w, 276f);
            Theme.DrawPanel(g, features, 12f, Theme.Panel, Theme.Line);
            Theme.Left(g, "主要能力", Theme.Y(13f, FontStyle.Bold), Theme.Text, new RectangleF(features.X + 20f, features.Y + 14f, 200f, 22f));
            string[] bullets =
            {
                "后台计量：每秒读取网卡累计字节数，切换网络时自动归档上一次连接。",
                "历史网络：今日 / 累计流量、上次断开时间、上次使用时长、连接次数、日均与次均用量。",
                "网络别名：右键网络名称可自定义显示名称、恢复真实名称或删除历史网络。",
                "流量哨兵：按网络或全部网络设置每日 / 每周 / 每月 / 自定义时段限额，支持账单日周期与本期用量预测。",
                "测网速与提醒：延迟、4 连接下载测速和省流模式；Windows 系统通知、应用内 2 秒横幅与免打扰时段。",
                "数据与备份：数据仅保存在本机，支持按时间范围导出 CSV、完整 JSON 备份与恢复、连接历史明细。"
            };
            float by = features.Y + 46f;
            foreach (string bullet in bullets)
            {
                Theme.FillCircle(g, features.X + 26f, by + 10f, 2.4f, Theme.Lime);
                Theme.Wrap(g, bullet, Theme.Y(11f), Theme.Muted, new RectangleF(features.X + 38f, by, features.Width - 58f, 42f));
                by += 43f;
            }
            y = features.Bottom + 14f;

            DrawInfoCard(g, new RectangleF(x, y, w, 76f), "数据与隐私",
                "本程序不创建云端账户、不上传流量数据；所有统计只写入 %LOCALAPPDATA%\\NetTrafficMeter\\data.json。",
                Theme.Lime);
        }

        // ------------------------------------------------------------------
        // Events and actions
        // ------------------------------------------------------------------

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            HitArea hit = HitAt(e.Location);
            string id = hit != null ? hit.Id : "";
            if (!string.Equals(id, _hotId, StringComparison.Ordinal))
            {
                _hotId = id;
                Invalidate();
            }
            Cursor = hit != null ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hotId = "";
            Cursor = Cursors.Default;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                HitArea hit = HitAt(e.Location);
                if (hit != null)
                {
                    HandleHit(hit.Id);
                    return;
                }
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (_page == 2)
            {
                _rulesScroll -= (e.Delta / 120f) * 84f;
                if (_rulesScroll < 0f) _rulesScroll = 0f;
                if (_rulesScroll > _maxRulesScroll) _rulesScroll = _maxRulesScroll;
                Invalidate();
                return;
            }
            base.OnMouseWheel(e);
        }

        private void HandleHit(string id)
        {
            if (id == "close")
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }
            if (id.StartsWith("nav:", StringComparison.Ordinal))
            {
                int page;
                if (int.TryParse(id.Substring(4), NumberStyles.Integer, CultureInfo.InvariantCulture, out page)
                    && page >= 0 && page < PageTitles.Length)
                {
                    _page = page;
                    _hotId = "";
                    Invalidate();
                }
                return;
            }
            if (id == "toggle:autostart")
            {
                bool target = !_autoStart;
                bool ok = _service.SetAutoStart(target);
                _autoStart = _service.IsAutoStartEnabled();
                if (ok)
                {
                    ShowNotice(_autoStart ? "已开启开机自动启动" : "已关闭开机自动启动", Theme.Lime);
                }
                else
                {
                    ShowNotice(string.IsNullOrEmpty(_service.LastAutoStartMessage) ? "开机自动启动设置失败" : _service.LastAutoStartMessage, Theme.Red);
                }
                Invalidate();
                return;
            }
            if (id == "toggle:openwindow")
            {
                _settings.OpenWindowOnLaunch = !_settings.OpenWindowOnLaunch;
                SaveSettings("已保存启动设置");
                return;
            }
            if (id == "toggle:closetotray")
            {
                _settings.CloseToTray = !_settings.CloseToTray;
                SaveSettings("已保存关闭窗口设置");
                return;
            }
            if (id == "toggle:notifications")
            {
                _settings.DesktopNotifications = !_settings.DesktopNotifications;
                SaveSettings(_settings.DesktopNotifications ? "已开启桌面通知" : "已关闭桌面通知");
                return;
            }
            if (id == "unit:seconds" || id == "unit:minutes")
            {
                string target = id == "unit:minutes" ? "minutes" : "seconds";
                if (string.Equals(_settings.DurationUnit, target, StringComparison.OrdinalIgnoreCase)) return;
                _settings.DurationUnit = target;
                SaveSettings(target == "minutes" ? "已切换为按分钟显示" : "已切换为按秒显示");
                return;
            }
            if (id == "bill:dec" || id == "bill:inc")
            {
                int day = _settings.BillingDay + (id == "bill:inc" ? 1 : -1);
                if (day < 1) day = 28;
                if (day > 28) day = 1;
                if (day == _settings.BillingDay) return;
                _settings.BillingDay = day;
                SaveSettings("已将每月账单日设为 " + day + " 日");
                return;
            }
            if (id == "btn:winotsettings")
            {
                WindowsNotifications.OpenSettings();
                _winToastCheckedAt = DateTime.MinValue;
                ShowNotice("已打开 Windows 通知设置", Theme.Lime);
                Invalidate();
                return;
            }
            if (id == "btn:testnotify")
            {
                bool winOn = WindowsToastEnabled(true);
                if (_notifyTest != null)
                {
                    try
                    {
                        _notifyTest("流量记录 · 测试通知", "Windows 系统通知工作正常。");
                    }
                    catch (Exception)
                    {
                    }
                }
                ShowNotice(winOn ? "已发送系统测试通知" : "Windows 系统通知已关闭，已改为显示应用内提示", winOn ? Theme.Lime : Theme.Orange);
                Invalidate();
                return;
            }
            if (id.StartsWith("csvrange:", StringComparison.Ordinal))
            {
                int range;
                if (int.TryParse(id.Substring(9), NumberStyles.Integer, CultureInfo.InvariantCulture, out range) && range >= 0 && range <= 2)
                {
                    _csvRange = range;
                    Invalidate();
                }
                return;
            }
            if (id == "toggle:quiet")
            {
                _settings.QuietHoursEnabled = !_settings.QuietHoursEnabled;
                SaveSettings(_settings.QuietHoursEnabled ? "已开启免打扰时段" : "已关闭免打扰时段");
                return;
            }
            if (id.StartsWith("quiet:", StringComparison.Ordinal))
            {
                bool isStart = id.StartsWith("quiet:start:", StringComparison.Ordinal);
                int delta = id.EndsWith(":+1", StringComparison.Ordinal) ? 1 : -1;
                bool turnedOn = false;
                if (!_settings.QuietHoursEnabled)
                {
                    _settings.QuietHoursEnabled = true;
                    turnedOn = true;
                }
                if (isStart) _settings.QuietStartHour = ((_settings.QuietStartHour + delta) % 24 + 24) % 24;
                else _settings.QuietEndHour = ((_settings.QuietEndHour + delta) % 24 + 24) % 24;
                SaveSettings(turnedOn ? "已开启免打扰时段并保存时间" : "已保存免打扰时间");
                return;
            }
            if (id == "btn:addrule")
            {
                OpenRuleDialog(null, null);
                return;
            }
            if (id.StartsWith("rule:toggle:", StringComparison.Ordinal))
            {
                int index = ParseIndex(id, "rule:toggle:");
                List<QuotaRule> rules = _settings.Rules;
                if (rules != null && index >= 0 && index < rules.Count && rules[index] != null)
                {
                    rules[index].Enabled = !rules[index].Enabled;
                    bool now = rules[index].Enabled;
                    SaveSettings(now ? "已启用该限额规则" : "已停用该限额规则");
                }
                return;
            }
            if (id.StartsWith("rule:edit:", StringComparison.Ordinal))
            {
                int index = ParseIndex(id, "rule:edit:");
                List<QuotaRule> rules = _settings.Rules;
                if (rules != null && index >= 0 && index < rules.Count && rules[index] != null)
                {
                    OpenRuleDialog(null, rules[index]);
                }
                return;
            }
            if (id.StartsWith("rule:delete:", StringComparison.Ordinal))
            {
                int index = ParseIndex(id, "rule:delete:");
                List<QuotaRule> rules = _settings.Rules;
                if (rules != null && index >= 0 && index < rules.Count && rules[index] != null)
                {
                    QuotaRule rule = rules[index];
                    if (string.Equals(_pendingDeleteRuleId, rule.Id, StringComparison.Ordinal) && DateTime.Now < _pendingDeleteUntil)
                    {
                        _pendingDeleteRuleId = "";
                        _pendingDeleteUntil = DateTime.MinValue;
                        rules.RemoveAt(index);
                        SaveSettings("已删除限额规则");
                    }
                    else
                    {
                        _pendingDeleteRuleId = rule.Id;
                        _pendingDeleteUntil = DateTime.Now.AddSeconds(3.5);
                        ShowNotice("再次点击「删除」确认删除该限额规则", Theme.Orange);
                        Invalidate();
                    }
                }
                return;
            }
            if (id == "btn:datadir")
            {
                OpenDataFolder();
                return;
            }
            if (id == "btn:exportcsv")
            {
                ExportCsv();
                return;
            }
            if (id == "btn:backup")
            {
                ExportBackup();
                return;
            }
            if (id == "btn:restore")
            {
                RestoreBackup();
            }
        }

        private static int ParseIndex(string id, string prefix)
        {
            int index;
            if (id.StartsWith(prefix, StringComparison.Ordinal)
                && int.TryParse(id.Substring(prefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out index))
            {
                return index;
            }
            return -1;
        }

        private void OpenRuleDialog(string presetKey, QuotaRule existing)
        {
            using (QuotaRuleDialog dialog = new QuotaRuleDialog(_service, presetKey, existing))
            {
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    _settings = _service.GetSettings();
                    ShowNotice(existing == null ? "已创建流量限额规则" : "已保存限额规则", Theme.Lime);
                    Invalidate();
                }
            }
        }

        private bool SaveSettings(string okNotice)
        {
            string error;
            if (!_service.SaveSettings(_settings, out error))
            {
                _settings = _service.GetSettings();
                Theme.DurationInMinutes = string.Equals(_settings.DurationUnit, "minutes", StringComparison.OrdinalIgnoreCase);
                ShowNotice("保存失败：" + (string.IsNullOrEmpty(error) ? "请稍后重试" : error), Theme.Red);
                Invalidate();
                return false;
            }
            Theme.DurationInMinutes = string.Equals(_settings.DurationUnit, "minutes", StringComparison.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(okNotice)) ShowNotice(okNotice, Theme.Lime);
            Invalidate();
            return true;
        }

        private void OpenDataFolder()
        {
            try
            {
                string directory = Path.GetDirectoryName(_service.DataPath);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                if (!string.IsNullOrEmpty(_service.DataPath) && File.Exists(_service.DataPath))
                {
                    Process.Start("explorer.exe", "/select,\"" + _service.DataPath + "\"");
                }
                else if (!string.IsNullOrEmpty(directory))
                {
                    Process.Start("explorer.exe", "\"" + directory + "\"");
                }
                ShowNotice("已在资源管理器中打开数据目录", Theme.Lime);
            }
            catch (Exception ex)
            {
                ShowNotice("无法打开数据目录：" + ex.Message, Theme.Red);
            }
        }

        private void ExportCsv()
        {
            using (SaveFileDialog dialog = new SaveFileDialog())
            {
                dialog.Title = "导出流量报表";
                dialog.Filter = "CSV 文件 (*.csv)|*.csv|所有文件 (*.*)|*.*";
                dialog.DefaultExt = "csv";
                dialog.AddExtension = true;
                dialog.OverwritePrompt = true;
                dialog.FileName = "流量报表_" + DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".csv";
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                string error;
                DateTime? from = null;
                DateTime? to = null;
                if (_csvRange == 1) from = DateTime.Now.Date.AddDays(-6);
                else if (_csvRange == 2) from = DateTime.Now.Date.AddDays(-29);
                if (from.HasValue) to = DateTime.Now.Date;
                bool ok = _service.ExportCsv(dialog.FileName, out error, from, to);
                ShowNotice(ok ? "已导出流量报表：" + Path.GetFileName(dialog.FileName) : (string.IsNullOrEmpty(error) ? "导出失败" : error),
                    ok ? Theme.Lime : Theme.Red);
                Invalidate();
            }
        }

        private void ExportBackup()
        {
            using (SaveFileDialog dialog = new SaveFileDialog())
            {
                dialog.Title = "备份全部数据";
                dialog.Filter = "JSON 备份 (*.json)|*.json|所有文件 (*.*)|*.*";
                dialog.DefaultExt = "json";
                dialog.AddExtension = true;
                dialog.OverwritePrompt = true;
                dialog.FileName = "流量备份_" + DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".json";
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                string error;
                bool ok = _service.ExportBackup(dialog.FileName, out error);
                ShowNotice(ok ? "已备份全部数据：" + Path.GetFileName(dialog.FileName) : (string.IsNullOrEmpty(error) ? "备份失败" : error),
                    ok ? Theme.Lime : Theme.Red);
                Invalidate();
            }
        }

        private void RestoreBackup()
        {
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = "恢复流量备份";
                dialog.Filter = "JSON 备份 (*.json)|*.json|所有文件 (*.*)|*.*";
                dialog.CheckFileExists = true;
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                if (MessageBox.Show(this, "恢复备份将覆盖当前的全部流量记录和设置，是否继续？", "恢复备份",
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
                {
                    return;
                }
                string error;
                bool ok = _service.ImportBackup(dialog.FileName, out error);
                if (ok)
                {
                    _settings = _service.GetSettings();
                    _autoStart = _service.IsAutoStartEnabled();
                    Theme.DurationInMinutes = string.Equals(_settings.DurationUnit, "minutes", StringComparison.OrdinalIgnoreCase);
                    ShowNotice("已恢复备份：" + Path.GetFileName(dialog.FileName), Theme.Lime);
                }
                else
                {
                    ShowNotice(string.IsNullOrEmpty(error) ? "恢复备份失败" : error, Theme.Red);
                }
                Invalidate();
            }
        }

        private void ShowNotice(string text, Color color)
        {
            _noticeText = text ?? "";
            _noticeColor = color;
            _noticeUntil = DateTime.Now.AddSeconds(2.0);
            _noticeTimer.Stop();
            _noticeTimer.Start();
            Invalidate();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                e.Handled = true;
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }
            base.OnKeyDown(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _noticeTimer != null)
            {
                _noticeTimer.Stop();
                _noticeTimer.Dispose();
            }
            if (disposing && _winToastTimer != null)
            {
                _winToastTimer.Stop();
                _winToastTimer.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
