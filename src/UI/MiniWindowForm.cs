using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using NetTraffic.Core;
using NetTraffic.Service;

namespace NetTraffic.UI
{
    /// <summary>
    /// Always-on-top floating mini window: current network live speeds and
    /// today's total, so metering can be watched without opening the dashboard.
    /// Uses a per-pixel alpha layered window so the rounded card and its soft
    /// shadow keep clean antialiased edges on any wallpaper.
    /// </summary>
    internal sealed class MiniWindowForm : Form
    {
        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst,
            ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc,
            int crKey, ref BLENDFUNCTION pblend, int dwFlags);

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr hDC);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
            public POINT(int x, int y) { X = x; Y = y; }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SIZE
        {
            public int CX;
            public int CY;
            public SIZE(int cx, int cy) { CX = cx; CY = cy; }
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct BLENDFUNCTION
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }

        private const int WM_NCLBUTTONDOWN = 0x00A1;
        private const int HTCAPTION = 2;
        private const int WS_EX_LAYERED = 0x00080000;
        private const int ULW_ALPHA = 2;
        private const byte AC_SRC_ALPHA = 1;

        // Card bounds inside the layered canvas; the margin is reserved for the
        // soft shadow so the window never looks clipped at its outer edge.
        private const float CardX = 12f;
        private const float CardY = 10f;
        private const float CardW = 288f;
        private const float CardH = 150f;
        private const float PadX = 14f;

        private readonly TrafficService _service;
        private UsageSnapshot _snapshot = new UsageSnapshot();
        private readonly RectangleF _closeRect = new RectangleF(265f, 17f, 26f, 26f);
        private bool _hoverClose;
        private bool _placed;

        public event EventHandler CloseRequested;

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_LAYERED;
                cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW
                cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
                return cp;
            }
        }

        public MiniWindowForm(TrafficService service)
        {
            _service = service;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Theme.App;
            Font = Theme.Y(11f);
            DoubleBuffered = true;
            ClientSize = new Size(312, 172);
        }

        public void RefreshFromService()
        {
            _snapshot = _service.GetSnapshot() ?? new UsageSnapshot();
            if (IsHandleCreated) Render();
            else Invalidate();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (!_placed)
            {
                _placed = true;
                Rectangle area = Screen.PrimaryScreen.WorkingArea;
                Location = new Point(area.Right - Width - 16, area.Bottom - Height - 16);
            }
            Render();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            // The layered surface is updated as a whole in Render().
        }

        protected override void OnPaint(PaintEventArgs e)
        {
        }

        private void Render()
        {
            if (!IsHandleCreated || Width <= 0 || Height <= 0) return;
            using (Bitmap bitmap = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb))
            using (Graphics g = Graphics.FromImage(bitmap))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                DrawShadow(g);
                DrawCard(g);
                Present(bitmap);
            }
        }

        private void Present(Bitmap bitmap)
        {
            IntPtr screenDc = GetDC(IntPtr.Zero);
            IntPtr memDc = CreateCompatibleDC(screenDc);
            IntPtr hBitmap = IntPtr.Zero;
            IntPtr oldBitmap = IntPtr.Zero;
            try
            {
                hBitmap = bitmap.GetHbitmap(Color.FromArgb(0));
                oldBitmap = SelectObject(memDc, hBitmap);
                POINT dst = new POINT(Left, Top);
                SIZE size = new SIZE(Width, Height);
                POINT src = new POINT(0, 0);
                BLENDFUNCTION blend = new BLENDFUNCTION();
                blend.BlendOp = 0;
                blend.BlendFlags = 0;
                blend.SourceConstantAlpha = 255;
                blend.AlphaFormat = AC_SRC_ALPHA;
                UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, ULW_ALPHA);
            }
            finally
            {
                if (oldBitmap != IntPtr.Zero) SelectObject(memDc, oldBitmap);
                if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
                if (memDc != IntPtr.Zero) DeleteDC(memDc);
                if (screenDc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        private static void DrawShadow(Graphics g)
        {
            // Layered translucent rounded rectangles build a soft halo around
            // the card instead of a hard 1px outline glued to the screen.
            for (int i = 9; i >= 1; i--)
            {
                float spread = i * 0.9f;
                RectangleF r = new RectangleF(CardX - spread, CardY - spread + 3f, CardW + spread * 2f, CardH + spread * 2f);
                int alpha = Math.Max(2, 14 - i);
                using (GraphicsPath path = Theme.RoundRect(r, 15f + spread))
                using (SolidBrush brush = new SolidBrush(Color.FromArgb(alpha, 0, 0, 0)))
                {
                    g.FillPath(brush, path);
                }
            }
        }

        private void DrawCard(Graphics g)
        {
            RectangleF card = new RectangleF(CardX, CardY, CardW, CardH);
            using (GraphicsPath cardPath = Theme.RoundRect(card, 15f))
            {
                using (LinearGradientBrush fill = new LinearGradientBrush(card,
                    Color.FromArgb(17, 24, 34), Theme.Panel, 55f))
                {
                    g.FillPath(fill, cardPath);
                }
                // Soft lime glow in the top-left corner keeps the card from
                // feeling like a flat dark rectangle.
                GraphicsState state = g.Save();
                g.SetClip(cardPath);
                using (GraphicsPath glowPath = new GraphicsPath())
                {
                    glowPath.AddEllipse(CardX - 34f, CardY - 52f, 172f, 132f);
                    using (PathGradientBrush glow = new PathGradientBrush(glowPath))
                    {
                        glow.CenterColor = Color.FromArgb(24, Theme.Lime);
                        glow.SurroundColors = new Color[] { Color.FromArgb(0, Theme.Lime) };
                        g.FillPath(glow, glowPath);
                    }
                }
                using (LinearGradientBrush sheen = new LinearGradientBrush(
                    new PointF(CardX, CardY), new PointF(CardX, CardY + 42f),
                    Color.FromArgb(18, 255, 255, 255), Color.FromArgb(0, 255, 255, 255)))
                {
                    g.FillRectangle(sheen, CardX, CardY, CardW, 42f);
                }
                g.Restore(state);
                using (Pen border = new Pen(Color.FromArgb(165, 39, 52, 68), 1f))
                {
                    g.DrawPath(border, cardPath);
                }
                // Inner top highlight line gives the rounded edge a crisp finish.
                using (Pen highlight = new Pen(Color.FromArgb(42, 255, 255, 255), 1f))
                {
                    g.DrawLine(highlight, CardX + 16f, CardY + 1.2f, CardX + CardW - 16f, CardY + 1.2f);
                }
            }

            float left = CardX + PadX;
            float right = CardX + CardW - PadX;

            // Header: live dot + title on the left, close button on the right.
            using (SolidBrush dot = new SolidBrush(_snapshot.IsConnected ? Theme.Lime : Theme.Dim))
            {
                g.FillEllipse(dot, left, CardY + 16f, 6f, 6f);
            }
            Theme.Left(g, "流量速览", Theme.Y(9.5f, FontStyle.Bold), Theme.Text,
                new RectangleF(left + 11f, CardY + 10f, 120f, 18f));

            if (_hoverClose)
            {
                Theme.FillRound(g, _closeRect, 13f, Color.FromArgb(30, 42, 58));
                Theme.DrawRound(g, _closeRect, 13f, Theme.Line, 1f);
            }
            Theme.Center(g, "×", Theme.D(13f, FontStyle.Bold), _hoverClose ? Theme.Text : Theme.Muted, _closeRect, false);

            if (!_snapshot.IsConnected)
            {
                Theme.Left(g, "当前未连接网络", Theme.Y(13.5f, FontStyle.Bold), Theme.Text,
                    new RectangleF(left, CardY + 48f, right - left, 24f));
                Theme.Left(g, "等待网络恢复后继续计量", Theme.Y(9.5f), Theme.Muted,
                    new RectangleF(left, CardY + 76f, right - left, 18f));
                return;
            }

            string name = _snapshot.CurrentName ?? "";
            if (name.Length > 17) name = name.Substring(0, 16) + "…";
            Theme.Left(g, name, Theme.Y(13f, FontStyle.Bold), Theme.Text,
                new RectangleF(left, CardY + 29f, right - left - 28f, 23f));
            string kind = Theme.KindLabel(_snapshot.CurrentKind) + " · 已连接";
            Theme.Left(g, kind, Theme.Y(9f), Theme.Muted,
                new RectangleF(left, CardY + 51f, right - left, 16f));

            float tileTop = CardY + 70f;
            float tileW = (right - left - 8f) / 2f;
            DrawSpeedTile(g, new RectangleF(left, tileTop, tileW, 40f), "下行", Theme.Lime,
                Theme.FormatRate(_snapshot.DownBytesPerSec));
            DrawSpeedTile(g, new RectangleF(left + tileW + 8f, tileTop, tileW, 40f), "上行", Theme.Cyan,
                Theme.FormatRate(_snapshot.UpBytesPerSec));

            using (Pen divider = new Pen(Theme.LineSoft, 1f))
            {
                g.DrawLine(divider, left, CardY + 120f, right, CardY + 120f);
            }

            long todayRx = 0;
            long todayTx = 0;
            foreach (NetworkSummary network in _snapshot.Networks)
            {
                todayRx += network.TodayRxBytes;
                todayTx += network.TodayTxBytes;
            }
            Theme.Left(g, "今日", Theme.Y(9f), Theme.Muted, new RectangleF(left, CardY + 126f, 34f, 18f));
            Theme.Left(g, "↓ " + ByteFormatter.Format(todayRx), Theme.Y(9.5f, FontStyle.Bold), Theme.Text,
                new RectangleF(left + 36f, CardY + 126f, 100f, 18f));
            Theme.Left(g, "↑ " + ByteFormatter.Format(todayTx), Theme.Y(9.5f, FontStyle.Bold), Theme.Text,
                new RectangleF(left + 146f, CardY + 126f, 104f, 18f));
        }

        private static void DrawSpeedTile(Graphics g, RectangleF rect, string caption, Color accent, string value)
        {
            Theme.FillRound(g, rect, 9f, Color.FromArgb(122, Theme.Inset));
            Theme.DrawRound(g, rect, 9f, Theme.LineSoft, 1f);
            Theme.Left(g, caption, Theme.Y(8f), Theme.Muted, new RectangleF(rect.X + 10f, rect.Y + 4f, rect.Width - 20f, 13f));
            Theme.Left(g, value, Theme.Y(11.5f, FontStyle.Bold), accent, new RectangleF(rect.X + 10f, rect.Y + 16f, rect.Width - 20f, 21f));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            bool hover = _closeRect.Contains(e.Location);
            if (hover != _hoverClose)
            {
                _hoverClose = hover;
                Cursor = hover ? Cursors.Hand : Cursors.Default;
                Render();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (_hoverClose)
            {
                _hoverClose = false;
                Cursor = Cursors.Default;
                Render();
            }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                if (_closeRect.Contains(e.Location))
                {
                    if (CloseRequested != null) CloseRequested(this, EventArgs.Empty);
                    return;
                }
                ReleaseCapture();
                SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
                return;
            }
            base.OnMouseDown(e);
        }
    }
}
