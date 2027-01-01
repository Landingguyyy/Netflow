using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using NetTraffic.Core;
using NetTraffic.Service;

namespace NetTraffic.UI
{
    /// <summary>Live network speed test dialog: latency, download and upload.</summary>
    internal sealed class SpeedTestDialog : DarkDialogBase
    {
        private readonly TrafficService _service;
        private readonly System.Windows.Forms.Timer _timer;
        private readonly FlatButton _closeButton;
        private readonly FlatButton _primaryButton;
        private SpeedTestRunner _runner;
        private SpeedTestProgress _progress;
        private bool _running;
        private bool _lowData;
        private RectangleF _lowDataHit;
        private string _networkLine;

        public SpeedTestDialog(TrafficService service)
            : base("", "网络测速")
        {
            _service = service;
            ClientSize = new Size(520, 444);
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Theme.App;

            UsageSnapshot snapshot = service.GetSnapshot();
            _networkLine = snapshot != null && snapshot.IsConnected && !string.IsNullOrEmpty(snapshot.CurrentName)
                ? "当前网络：" + snapshot.CurrentName
                : "当前未连接网络，测速可能失败";
            _progress = new SpeedTestProgress();
            _progress.Phase = "就绪";
            _progress.Message = "点击「开始测速」测试当前网络速度";
            _lowDataHit = new RectangleF(28f, 366f, 208f, 20f);

            _closeButton = new FlatButton("关闭", 96f, 38f);
            _closeButton.OutlineOnly = true;
            _closeButton.FillColor = Theme.Panel;
            _closeButton.BorderColor = Theme.Line;
            _closeButton.TextColor = Theme.Text;
            _closeButton.Location = new Point(520 - 28 - 132 - 12 - 96, 386);
            _closeButton.Click += delegate { Close(); };
            Controls.Add(_closeButton);

            _primaryButton = new FlatButton("开始测速", 132f, 38f);
            _primaryButton.OutlineOnly = false;
            _primaryButton.FillColor = Theme.Lime;
            _primaryButton.HoverColor = Color.FromArgb(220, 255, 120);
            _primaryButton.TextColor = Theme.LimeInk;
            _primaryButton.Location = new Point(520 - 28 - 132, 386);
            _primaryButton.Click += delegate
            {
                if (!_primaryButton.Enabled) return;
                if (_running)
                {
                    if (_runner != null) _runner.Cancel();
                    _primaryButton.Text = "正在停止…";
                    _primaryButton.Enabled = false;
                    Invalidate();
                }
                else
                {
                    StartTest();
                }
            };
            Controls.Add(_primaryButton);

            _timer = new System.Windows.Forms.Timer();
            _timer.Interval = 120;
            _timer.Tick += delegate { Poll(); };
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
        }

        private void StartTest()
        {
            if (_runner != null)
            {
                try { _runner.Dispose(); }
                catch (Exception) { }
            }
            _progress = new SpeedTestProgress();
            _progress.Phase = "准备中";
            _progress.Message = _lowData ? "省流模式：正在准备测速…" : "正在准备测速…";
            _runner = new SpeedTestRunner(_lowData);
            _running = true;
            _primaryButton.Enabled = true;
            _primaryButton.Text = "停止测速";
            _runner.Start();
            _timer.Start();
            Invalidate();
        }

        private void Poll()
        {
            if (_runner == null) return;
            _progress = _runner.GetProgress();
            if (_runner.IsFinished)
            {
                _timer.Stop();
                _progress = _runner.GetProgress();
                _running = false;
                _primaryButton.Enabled = true;
                _primaryButton.Text = _progress.Phase == "失败" || _progress.Phase == "已停止" ? "重新测速" : "再次测速";
            }
            Invalidate();
        }

        private void DrawMetricCard(Graphics g, RectangleF r, string label, string value, Color accent)
        {
            Theme.FillRound(g, r, 10f, Theme.Panel);
            Theme.DrawRound(g, r, 10f, Theme.Line, 1f);
            Theme.Left(g, label, Theme.Y(10f), Theme.Muted, new RectangleF(r.X + 14f, r.Y + 12f, r.Width - 28f, 18f));
            Theme.Left(g, value, Theme.D(18f, FontStyle.Bold), accent, new RectangleF(r.X + 14f, r.Y + 40f, r.Width - 28f, 32f));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            base.OnPaint(e);
            PaintDialogChrome(g);

            string headerLine = _networkLine + (_lowData ? " · 省流模式" : "");
            Theme.Left(g, headerLine, Theme.Y(11f), Theme.Muted, new RectangleF(28f, 86f, ClientSize.Width - 56f, 20f));

            float gap = 12f;
            float cardW = (ClientSize.Width - 56f - gap * 2f) / 3f;
            float top = 118f;
            string latency = _progress.LatencyMs > 0d ? _progress.LatencyMs.ToString("0") + " ms" : "—";
            string download = _progress.DownloadMbps > 0d ? _progress.DownloadMbps.ToString("0.0") + " Mbps" : "—";
            string upload = _progress.UploadMbps > 0d ? _progress.UploadMbps.ToString("0.0") + " Mbps" : "—";
            DrawMetricCard(g, new RectangleF(28f, top, cardW, 104f), "延迟", latency, Theme.Lime);
            DrawMetricCard(g, new RectangleF(28f + cardW + gap, top, cardW, 104f), "下载", download, Theme.Cyan);
            DrawMetricCard(g, new RectangleF(28f + (cardW + gap) * 2f, top, cardW, 104f), "上传（仅供参考）", upload, Theme.Lime);

            // Progress bar.
            RectangleF track = new RectangleF(28f, 246f, ClientSize.Width - 56f, 8f);
            Theme.FillRound(g, track, 4f, Theme.Inset);
            float pct = _progress.Percent;
            if (pct < 0f) pct = 0f;
            if (pct > 100f) pct = 100f;
            Color barColor = _progress.Phase == "失败" ? Theme.Red : (_progress.Phase == "已停止" ? Theme.Muted : Theme.Lime);
            if (pct > 0f)
                Theme.FillRound(g, new RectangleF(track.X, track.Y, Math.Max(4f, track.Width * pct / 100f), track.Height), 4f, barColor);

            Color msgColor = _progress.Phase == "失败" ? Theme.Red : (_progress.Phase == "已停止" ? Theme.Muted : Theme.Text);
            string msg = string.IsNullOrEmpty(_progress.Message) ? "准备中…" : _progress.Message;
            if (_progress.Phase == "下载" || _progress.Phase == "上传")
            {
                // Live throughput is already part of the message; keep the card values in sync.
            }
            Theme.Left(g, msg, Theme.Y(10.5f), msgColor, new RectangleF(28f, 266f, ClientSize.Width - 56f, 22f));
            Theme.Left(g, "测速会产生真实流量并计入今日用量：标准约 5–40 MB，省流约 3–10 MB。",
                Theme.Y(9f), Theme.Dim, new RectangleF(28f, 296f, ClientSize.Width - 56f, 18f));
            Theme.Left(g, "延迟为 HTTP 请求延迟，下载采用多连接并发；上传结果仅供参考。",
                Theme.Y(9f), Theme.Dim, new RectangleF(28f, 320f, ClientSize.Width - 56f, 18f));
            string serverLine = string.IsNullOrEmpty(_progress.Server)
                ? "测速节点：自动选择最快的国内镜像（清华 / 阿里云 / 腾讯云 / 华为云）"
                : "测速节点：" + _progress.Server;
            Theme.Left(g, serverLine, Theme.Y(9f), Theme.Dim,
                new RectangleF(28f, 344f, ClientSize.Width - 56f, 18f));

            // Low-data switch (left of the action buttons).
            RectangleF box = new RectangleF(_lowDataHit.X, _lowDataHit.Y + 3f, 14f, 14f);
            Theme.DrawRound(g, box, 3f, _lowData ? Theme.Lime : Theme.Line, 1.2f);
            if (_lowData)
            {
                Theme.FillRound(g, new RectangleF(box.X + 3f, box.Y + 3f, 8f, 8f), 2f, Theme.Lime);
            }
            Theme.Left(g, "省流模式（约 3–10 MB）", Theme.Y(9.5f), _running ? Theme.Dim : Theme.Muted,
                new RectangleF(_lowDataHit.X + 22f, _lowDataHit.Y, 190f, 20f));
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && !_running && _lowDataHit.Contains(e.Location))
            {
                _lowData = !_lowData;
                Invalidate();
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _timer.Stop();
            if (_runner != null)
            {
                try { _runner.Dispose(); }
                catch (Exception) { }
                _runner = null;
            }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_timer != null) _timer.Dispose();
                if (_runner != null)
                {
                    try { _runner.Dispose(); }
                    catch (Exception) { }
                    _runner = null;
                }
            }
            base.Dispose(disposing);
        }
    }
}
