using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using NetTraffic.Core;
using NetTraffic.Platform;
using NetTraffic.Service;

namespace NetTraffic.UI
{
    /// <summary>
    /// Tray icon, context menu and the lifetime of the status window.
    /// </summary>
    public sealed class TrayAppContext : ApplicationContext
    {
        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        private const string DefaultBalloonText = "程序已留在系统托盘继续记录流量。左键单击托盘图标可显示或隐藏主界面。";

        private readonly TrafficService _service;
        private readonly StatusForm _form;
        private readonly NotifyIcon _notifyIcon;
        private readonly ContextMenuStrip _menu;
        private readonly System.Windows.Forms.Timer _timer;
        private readonly Icon _trayIconConnected;
        private readonly Icon _trayIconDisconnected;
        private readonly Icon _windowIconImage;
        private readonly ToolStripMenuItem _menuNetworkItem;
        private readonly ToolStripMenuItem _menuStatsItem;
        private readonly ToolStripMenuItem _menuUsageItem;
        private readonly ToolStripMenuItem _autoStartItem;
        private readonly ToolStripMenuItem _miniWindowItem;
        private readonly string _dataPath;
        private MiniWindowForm _miniWindow;
        private RegisteredWaitHandle _registeredWait;
        private bool? _shownConnected;
        private bool _hideHintShown;
        private bool _disposed;

        public TrayAppContext(TrafficService service, bool autostart, EventWaitHandle showSignal, string dataPath)
        {
            _service = service;
            _dataPath = dataPath;
            _windowIconImage = TrayIcon.CreateAppIcon(32);
            _trayIconConnected = TrayIcon.Create(16, true);
            _trayIconDisconnected = TrayIcon.Create(16, false);

            _form = new StatusForm(service, _windowIconImage);
            _form.FormClosing += OnFormClosing;
            _form.FormClosed += OnFormClosed;
            _form.TestNotificationRequested += SendTestNotification;
            // Force handle creation so a second-instance signal can BeginInvoke
            // even before the window has been shown for the first time.
            IntPtr ensureHandle = _form.Handle;

            _menu = new ContextMenuStrip();
            _menu.Renderer = new DarkMenuRenderer();
            _menu.BackColor = Theme.Panel;
            _menu.ForeColor = Theme.Text;
            _menu.Padding = new Padding(4, 4, 4, 4);
            _menuNetworkItem = CreateTrayHeaderItem();
            _menuNetworkItem.Font = Theme.Y(10.5f, FontStyle.Bold);
            _menuNetworkItem.ForeColor = Theme.Lime;
            _menuStatsItem = CreateTrayHeaderItem();
            _menuStatsItem.Font = Theme.Y(9f);
            _menuStatsItem.ForeColor = Theme.Muted;
            _menuUsageItem = CreateTrayHeaderItem();
            _menuUsageItem.Font = Theme.Y(9f);
            _menuUsageItem.ForeColor = Theme.Muted;

            ToolStripMenuItem openItem = new ToolStripMenuItem("打开流量记录");
            openItem.Click += delegate { ShowStatus(); };
            ToolStripMenuItem speedTestItem = new ToolStripMenuItem("测网速…");
            speedTestItem.ForeColor = Theme.Lime;
            speedTestItem.Click += delegate { OpenSpeedTest(); };
            ToolStripMenuItem settingsItem = new ToolStripMenuItem("设置…");
            settingsItem.Click += delegate { ShowStatus(); _form.OpenSettings(); };
            ToolStripMenuItem refreshItem = new ToolStripMenuItem("立即重新检测网络");
            refreshItem.Click += delegate { _service.Wake(); };
            _miniWindowItem = new ToolStripMenuItem("悬浮小窗");
            _miniWindowItem.Click += OnMiniWindowClick;
            _autoStartItem = new ToolStripMenuItem("开机自动启动");
            _autoStartItem.Checked = _service.IsAutoStartEnabled();
            _autoStartItem.Click += OnAutoStartClick;
            ToolStripMenuItem dataItem = new ToolStripMenuItem("打开数据目录");
            dataItem.Click += delegate { OpenDataFolder(); };
            ToolStripMenuItem exitItem = new ToolStripMenuItem("退出");
            exitItem.Click += delegate { ExitApp(); };

            _menu.Items.Add(_menuNetworkItem);
            _menu.Items.Add(_menuStatsItem);
            _menu.Items.Add(_menuUsageItem);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(openItem);
            _menu.Items.Add(speedTestItem);
            _menu.Items.Add(settingsItem);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(_miniWindowItem);
            _menu.Items.Add(_autoStartItem);
            _menu.Items.Add(refreshItem);
            _menu.Items.Add(dataItem);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(exitItem);
            _menu.Opening += delegate
            {
                UpdateMenuSummary(_service.GetSnapshot());
                _autoStartItem.Checked = _service.IsAutoStartEnabled();
                _miniWindowItem.Checked = _miniWindow != null && _miniWindow.Visible;
            };

            _notifyIcon = new NotifyIcon();
            _notifyIcon.Icon = _trayIconConnected;
            _notifyIcon.Text = "Netflow";
            _notifyIcon.ContextMenuStrip = _menu;
            _notifyIcon.MouseClick += OnNotifyIconClick;
            _notifyIcon.MouseDoubleClick += OnNotifyIconDoubleClick;
            _notifyIcon.BalloonTipClicked += OnBalloonTipClicked;
            _notifyIcon.BalloonTipTitle = "Netflow";
            _notifyIcon.BalloonTipText = DefaultBalloonText;
            _notifyIcon.BalloonTipIcon = ToolTipIcon.Info;

            _timer = new System.Windows.Forms.Timer();
            _timer.Interval = 1000;
            _timer.Tick += delegate { RefreshAll(); };
            _timer.Start();

            if (showSignal != null)
            {
                _registeredWait = ThreadPool.RegisterWaitForSingleObject(showSignal, OnShowSignal, null, Timeout.Infinite, false);
            }

            AppSettings startupSettings = _service.GetSettings();
            Theme.DurationInMinutes = string.Equals(startupSettings.DurationUnit, "minutes", StringComparison.OrdinalIgnoreCase);
            UpdateTray(_service.GetSnapshot());
            // Register with the shell only after icon, tooltip and menu are final.
            _notifyIcon.Visible = true;
            if (startupSettings.ShowMiniWindow)
            {
                ApplyMiniWindow(true);
            }
            bool showOnLaunch = !autostart && startupSettings.OpenWindowOnLaunch;
            if (showOnLaunch)
            {
                ShowStatus();
            }
            else if (!autostart && startupSettings.DesktopNotifications)
            {
                // Default experience: open quietly in the background and keep
                // metering from the tray. Launching the exe again (or clicking
                // the tray icon) brings the window to the front.
                _notifyIcon.BalloonTipText = "程序已在后台开始计量流量。左键单击托盘图标可显示或隐藏主界面。";
                _notifyIcon.ShowBalloonTip(3000);
            }
        }

        private static ToolStripMenuItem CreateTrayHeaderItem()
        {
            ToolStripMenuItem item = new ToolStripMenuItem();
            item.Enabled = false;
            item.Tag = "tray-header";
            item.Padding = new Padding(0);
            return item;
        }

        private void OnShowSignal(object state, bool timedOut)
        {
            if (_disposed) return;
            try
            {
                _form.BeginInvoke(new MethodInvoker(delegate { ShowStatus(); }));
            }
            catch (ObjectDisposedException)
            {
            }
            catch (InvalidOperationException)
            {
            }
        }

        private void OnNotifyIconClick(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            bool active = _form.Visible && _form.Enabled && _form.WindowState != FormWindowState.Minimized
                && (GetForegroundWindow() == _form.Handle || _form.ContainsFocus);
            if (active)
            {
                _form.Hide();
                return;
            }
            ShowStatus();
        }

        private void OnNotifyIconDoubleClick(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                ShowStatus();
            }
        }

        private void OnBalloonTipClicked(object sender, EventArgs e)
        {
            ShowStatus();
        }

        private void OpenSpeedTest()
        {
            using (SpeedTestDialog dialog = new SpeedTestDialog(_service))
            {
                if (_form.Visible)
                {
                    dialog.ShowDialog(_form);
                }
                else
                {
                    dialog.StartPosition = FormStartPosition.CenterScreen;
                    dialog.ShowDialog();
                }
            }
            if (_form.Visible) _form.RefreshFromService();
        }

        private void OnAutoStartClick(object sender, EventArgs e)
        {
            _service.SetAutoStart(!_service.IsAutoStartEnabled());
            _autoStartItem.Checked = _service.IsAutoStartEnabled();
            if (_form.Visible) _form.RefreshFromService();
        }

        private void OnMiniWindowClick(object sender, EventArgs e)
        {
            AppSettings settings = _service.GetSettings();
            settings.ShowMiniWindow = !(_miniWindow != null && _miniWindow.Visible);
            string error;
            if (!_service.SaveSettings(settings, out error))
            {
                MessageBox.Show("无法保存悬浮小窗设置：\n" + (string.IsNullOrEmpty(error) ? "请稍后重试" : error),
                "Netflow", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            ApplyMiniWindow(settings.ShowMiniWindow);
            _miniWindowItem.Checked = settings.ShowMiniWindow;
        }

        private void ApplyMiniWindow(bool show)
        {
            if (show)
            {
                if (_miniWindow == null || _miniWindow.IsDisposed)
                {
                    _miniWindow = new MiniWindowForm(_service);
                    _miniWindow.CloseRequested += delegate { RequestMiniWindowClose(); };
                }
                _miniWindow.RefreshFromService();
                if (!_miniWindow.Visible) _miniWindow.Show();
                _miniWindow.BringToFront();
            }
            else if (_miniWindow != null)
            {
                _miniWindow.Hide();
            }
        }

        private void RequestMiniWindowClose()
        {
            AppSettings settings = _service.GetSettings();
            settings.ShowMiniWindow = false;
            string error;
            _service.SaveSettings(settings, out error);
            ApplyMiniWindow(false);
            _miniWindowItem.Checked = false;
        }

        private void SendTestNotification(string title, string body)
        {
            if (WindowsNotifications.IsToastEnabled())
            {
                try
                {
            _notifyIcon.BalloonTipTitle = string.IsNullOrEmpty(title) ? "Netflow" : title;
                    _notifyIcon.BalloonTipText = string.IsNullOrEmpty(body) ? "测试通知" : body;
                    _notifyIcon.BalloonTipIcon = ToolTipIcon.Info;
                    _notifyIcon.ShowBalloonTip(5000);
                }
                catch (Exception)
                {
                }
                finally
                {
            _notifyIcon.BalloonTipTitle = "Netflow";
                    _notifyIcon.BalloonTipText = DefaultBalloonText;
                    _notifyIcon.BalloonTipIcon = ToolTipIcon.Info;
                }
                return;
            }
            if (!_form.Visible) ShowStatus();
            _form.ShowToast("Windows 系统通知已关闭：" + (body ?? ""));
        }

        private void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                AppSettings settings = _service.GetSettings();
                if (settings.CloseToTray)
                {
                    e.Cancel = true;
                    _form.Hide();
                    if (!_hideHintShown && settings.DesktopNotifications)
                    {
                        _hideHintShown = true;
                        _notifyIcon.ShowBalloonTip(3000);
                    }
                }
                // Otherwise let the window close; OnFormClosed exits the tray app.
            }
        }

        private void OnFormClosed(object sender, FormClosedEventArgs e)
        {
            ExitApp();
        }

        private void ShowStatus()
        {
            if (_disposed) return;
            if (!_form.Visible) _form.Show();
            if (_form.WindowState == FormWindowState.Minimized) _form.WindowState = FormWindowState.Normal;
            _form.RefreshFromService();
            _form.Activate();
            _form.BringToFront();
        }

        private void RefreshAll()
        {
            if (_disposed) return;
            ProcessQuotaAlerts();
            UpdateTray(_service.GetSnapshot());
            if (_form.Visible) _form.RefreshFromService();
            if (_miniWindow != null && _miniWindow.Visible)
            {
                try { _miniWindow.RefreshFromService(); }
                catch (ObjectDisposedException) { }
            }
        }

        private void ProcessQuotaAlerts()
        {
            AppSettings settings = _service.GetSettings();
            if (!settings.DesktopNotifications) return;
            List<QuotaAlert> alerts = _service.DrainQuotaAlerts();
            if (alerts == null || alerts.Count == 0) return;
            string title = alerts.Count == 1 ? alerts[0].Title : "流量哨兵 · " + alerts.Count + " 条限额提醒";
            StringBuilder body = new StringBuilder();
            for (int i = 0; i < alerts.Count; i++)
            {
                if (i > 0) body.Append("\r\n");
                body.Append(alerts[i].Message ?? "");
            }
            string text = body.ToString();
            // BalloonTipText is capped at 255 characters by the WinForms NotifyIcon.
            if (text.Length > 250) text = text.Substring(0, 249) + "…";
            bool delivered = false;
            if (WindowsNotifications.IsToastEnabled())
            {
                try
                {
                    _notifyIcon.BalloonTipTitle = title;
                    _notifyIcon.BalloonTipText = text;
                    _notifyIcon.BalloonTipIcon = ToolTipIcon.Warning;
                    _notifyIcon.ShowBalloonTip(7000);
                    delivered = true;
                }
                catch (Exception)
                {
                    // Fall through to the in-app banner when the system
                    // notification path is unavailable.
                }
                finally
                {
            _notifyIcon.BalloonTipTitle = "Netflow";
                    _notifyIcon.BalloonTipText = DefaultBalloonText;
                    _notifyIcon.BalloonTipIcon = ToolTipIcon.Info;
                }
            }
            if (!delivered)
            {
                // Windows notifications are turned off (or unavailable): fall
                // back to the in-app top banner, which hides after 2 seconds.
                if (!_form.Visible) ShowStatus();
                string banner = alerts.Count == 1
                    ? (alerts[0].Title ?? "流量哨兵") + "：" + (alerts[0].Message ?? "")
                    : title;
                _form.ShowToast(banner);
            }
            _service.AcknowledgeQuotaAlerts(alerts);
        }

        private void UpdateTray(UsageSnapshot snapshot)
        {
            if (_notifyIcon == null) return;
            if (snapshot == null) snapshot = new UsageSnapshot();
            bool connected = snapshot.IsConnected;
            if (!_shownConnected.HasValue || _shownConnected.Value != connected)
            {
                _shownConnected = connected;
                try
                {
                    _notifyIcon.Icon = connected ? _trayIconConnected : _trayIconDisconnected;
                }
                catch (ArgumentException)
                {
                }
            }
            string text = TrayFormatter.BuildTooltip(snapshot);
            // NotifyIcon.Text is limited to 63 characters on .NET Framework.
            if (text.Length > 63) text = text.Substring(0, 62) + "…";
            try
            {
                _notifyIcon.Text = text;
            }
            catch (ArgumentException)
            {
            _notifyIcon.Text = "Netflow";
            }
            UpdateMenuSummary(snapshot);
        }

        private void UpdateMenuSummary(UsageSnapshot snapshot)
        {
            if (_menuNetworkItem == null || snapshot == null) return;
            string network = TrayFormatter.NetworkHeader(snapshot);
            string stats = TrayFormatter.SpeedLine(snapshot);
            string usage = TrayFormatter.UsageLine(snapshot);
            if (!string.Equals(_menuNetworkItem.Text, network, StringComparison.Ordinal))
            {
                _menuNetworkItem.Text = network;
            }
            _menuNetworkItem.ForeColor = snapshot.IsConnected ? Theme.Lime : Theme.Muted;
            if (!string.Equals(_menuStatsItem.Text, stats, StringComparison.Ordinal))
            {
                _menuStatsItem.Text = stats;
            }
            if (!string.Equals(_menuUsageItem.Text, usage, StringComparison.Ordinal))
            {
                _menuUsageItem.Text = usage;
            }
        }

        private void OpenDataFolder()
        {
            try
            {
                string directory = Path.GetDirectoryName(_dataPath);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                if (File.Exists(_dataPath))
                {
                    Process.Start("explorer.exe", "/select,\"" + _dataPath + "\"");
                }
                else if (!string.IsNullOrEmpty(directory))
                {
                    Process.Start("explorer.exe", "\"" + directory + "\"");
                }
            }
            catch (Exception ex)
            {
            MessageBox.Show("无法打开数据目录：\n" + ex.Message, "Netflow", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void ExitApp()
        {
            _timer.Stop();
            ExitThread();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_disposed)
            {
                _disposed = true;
                if (_timer != null)
                {
                    _timer.Stop();
                    _timer.Dispose();
                }
                if (_registeredWait != null)
                {
                    _registeredWait.Unregister(null);
                    _registeredWait = null;
                }
                if (_notifyIcon != null)
                {
                    _notifyIcon.Visible = false;
                    _notifyIcon.Dispose();
                }
                if (_form != null)
                {
                    _form.FormClosing -= OnFormClosing;
                    _form.Dispose();
                }
                if (_miniWindow != null)
                {
                    _miniWindow.Hide();
                    _miniWindow.Dispose();
                    _miniWindow = null;
                }
                if (_menu != null) _menu.Dispose();
                if (_trayIconConnected != null) _trayIconConnected.Dispose();
                if (_trayIconDisconnected != null) _trayIconDisconnected.Dispose();
                if (_windowIconImage != null) _windowIconImage.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
