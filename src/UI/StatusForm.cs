using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using NetTraffic.Service;

namespace NetTraffic.UI
{
    /// <summary>
    /// Borderless dark window shell for the selected "极光数据墙" dashboard.
    /// All content is drawn by DashboardView; this form owns window chrome,
    /// moving, maximizing and border resizing.
    /// </summary>
    public sealed class StatusForm : Form
    {
        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        private const int WM_NCHITTEST = 0x0084;
        private const int WM_NCLBUTTONDOWN = 0x00A1;
        private const int HTCAPTION = 2;
        private const int HTCLIENT = 1;
        private const int HTLEFT = 10;
        private const int HTRIGHT = 11;
        private const int HTTOP = 12;
        private const int HTTOPLEFT = 13;
        private const int HTTOPRIGHT = 14;
        private const int HTBOTTOM = 15;
        private const int HTBOTTOMLEFT = 16;
        private const int HTBOTTOMRIGHT = 17;

        private readonly DashboardView _view;
        private readonly TrafficService _service;
        private bool _maximized;
        private Rectangle _restoreBounds;
        private int _resizeGrip = 7;

        public event Action<string, string> TestNotificationRequested;

        public StatusForm(TrafficService service, Icon icon)
        {
            _service = service;
            Text = "Netflow";
            Icon = icon;
            FormBorderStyle = FormBorderStyle.None;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = Theme.Y(12f);
            KeyPreview = true;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);

            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            int width = Math.Min(1280, Math.Max(1020, area.Width - 40));
            int height = Math.Min(860, Math.Max(690, area.Height - 32));
            ClientSize = new Size(width, height);
            MinimumSize = new Size(1020, 690);

            _view = new DashboardView(service);
            _view.Dock = DockStyle.Fill;
            _view.MinimizeRequested += delegate
            {
                WindowState = FormWindowState.Minimized;
            };
            _view.MaximizeRequested += delegate { ToggleMaximized(); };
            _view.CloseRequested += delegate { Close(); };
            _view.TitleBarDragRequested += delegate
            {
                if (WindowState == FormWindowState.Normal && !_maximized)
                {
                    ReleaseCapture();
                    SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
                }
            };
            _view.TitleBarDoubleClickRequested += delegate { ToggleMaximized(); };
            _view.SettingsRequested += delegate { OpenSettings(); };
            _view.SpeedTestRequested += delegate { OpenSpeedTest(); };
            Controls.Add(_view);
            _view.RefreshFromService();
        }

        public void RefreshFromService()
        {
            if (_view != null) _view.RefreshFromService();
        }

        public void ShowToast(string text)
        {
            if (_view != null) _view.ShowToast(text);
        }

        public void OpenSettings()
        {
            using (SettingsDialog dialog = new SettingsDialog(_service, delegate(string title, string body)
            {
                if (TestNotificationRequested != null) TestNotificationRequested(title, body);
            }))
            {
                dialog.ShowDialog(this);
            }
            RefreshFromService();
        }

        public void OpenSpeedTest()
        {
            using (SpeedTestDialog dialog = new SpeedTestDialog(_service))
            {
                dialog.ShowDialog(this);
            }
            RefreshFromService();
        }

        private void ToggleMaximized()
        {
            if (_maximized) RestoreFromMaximized();
            else MaximizeToWorkingArea();
        }

        private void MaximizeToWorkingArea()
        {
            _restoreBounds = Bounds;
            _maximized = true;
            Bounds = Screen.FromControl(this).WorkingArea;
            UpdateShape();
        }

        private void RestoreFromMaximized()
        {
            _maximized = false;
            if (!_restoreBounds.IsEmpty) Bounds = _restoreBounds;
            UpdateShape();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (_view != null) _view.Focus();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            UpdateShape();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            UpdateShape();
        }

        private void UpdateShape()
        {
            if (WindowState == FormWindowState.Minimized) return;
            if (Width <= 0 || Height <= 0) return;
            if (_maximized)
            {
                Region = null;
                return;
            }
            using (GraphicsPath path = Theme.RoundRect(new RectangleF(0f, 0f, Width, Height), 14f))
            {
                Region = new Region(path);
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (_view != null) _view.HandleWheel(e.Delta);
            base.OnMouseWheel(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_NCHITTEST)
            {
                base.WndProc(ref m);
                if (m.Result.ToInt64() == HTCLIENT && !_maximized && WindowState == FormWindowState.Normal)
                {
                    long lp = m.LParam.ToInt64();
                    int screenX = unchecked((short)(lp & 0xFFFF));
                    int screenY = unchecked((short)((lp >> 16) & 0xFFFF));
                    Point p = PointToClient(new Point(screenX, screenY));
                    bool left = p.X < _resizeGrip;
                    bool right = p.X >= ClientSize.Width - _resizeGrip;
                    bool top = p.Y < _resizeGrip;
                    bool bottom = p.Y >= ClientSize.Height - _resizeGrip;
                    int hit = 0;
                    if (top && left) hit = HTTOPLEFT;
                    else if (top && right) hit = HTTOPRIGHT;
                    else if (bottom && left) hit = HTBOTTOMLEFT;
                    else if (bottom && right) hit = HTBOTTOMRIGHT;
                    else if (left) hit = HTLEFT;
                    else if (right) hit = HTRIGHT;
                    else if (top) hit = HTTOP;
                    else if (bottom) hit = HTBOTTOM;
                    if (hit != 0)
                    {
                        m.Result = new IntPtr(hit);
                        return;
                    }
                }
                return;
            }
            base.WndProc(ref m);
        }
    }
}
