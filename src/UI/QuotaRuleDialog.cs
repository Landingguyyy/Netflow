using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using NetTraffic.Core;
using NetTraffic.Service;

namespace NetTraffic.UI
{
    /// <summary>
    /// Create/edit dialog for one "流量哨兵" quota rule. Opened from the
    /// network right-click menu or from the Settings quota page.
    /// </summary>
    internal sealed class QuotaRuleDialog : DarkDialogBase
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        private sealed class HitArea
        {
            public RectangleF Rect;
            public string Id;
        }

        private sealed class ScopeChoice
        {
            public string Key;
            public string Label;
        }

        private readonly TrafficService _service;
        private readonly string _editingId;
        private readonly List<ScopeChoice> _scopes = new List<ScopeChoice>();
        private readonly List<HitArea> _hits = new List<HitArea>();
        private readonly ContextMenuStrip _scopeMenu;
        private readonly TextBox _nameInput;
        private readonly TextBox _amountInput;
        private readonly TextBox _startInput;
        private readonly TextBox _endInput;
        private readonly FlatButton _saveButton;
        private readonly FlatButton _cancelButton;

        private string _scopeKey = "*";
        private int _period = QuotaPeriods.Monthly;
        private int _warnPercent = 80;
        private bool _useGb = true;
        private string _error = "";
        private string _hotId = "";
        private RectangleF _scopeRect;
        private bool _preserveEnabled = true;
        private string _oldWarnKey = "";
        private string _oldLimitKey = "";

        public QuotaRuleDialog(TrafficService service, string presetNetworkKey, QuotaRule existing)
            : base("FLOW QUOTA // 流量哨兵", existing == null ? "设置流量限额" : "编辑流量限额")
        {
            _service = service;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(620, 660);
            BackColor = Theme.App;

            if (existing != null)
            {
                _editingId = existing.Id;
                _scopeKey = string.IsNullOrEmpty(existing.NetworkKey) ? "*" : existing.NetworkKey;
                _period = existing.Period;
                _warnPercent = existing.WarnPercent;
                _preserveEnabled = existing.Enabled;
                _oldWarnKey = existing.LastWarnPeriodKey ?? "";
                _oldLimitKey = existing.LastLimitPeriodKey ?? "";
            }
            else
            {
                _scopeKey = string.IsNullOrEmpty(presetNetworkKey) ? "*" : presetNetworkKey;
                _period = QuotaPeriods.Monthly;
                _warnPercent = 80;
            }

            // Scope choices: "all networks" followed by every recorded network.
            _scopes.Add(new ScopeChoice { Key = "*", Label = "全部网络（汇总所有已记录网络）" });
            UsageSnapshot snapshot = _service.GetSnapshot();
            if (snapshot != null && snapshot.Networks != null)
            {
                foreach (NetworkSummary n in snapshot.Networks)
                {
                    if (n == null || string.IsNullOrEmpty(n.Key)) continue;
                    string label = (n.DisplayName ?? n.RealName ?? n.Key) + " · " + Theme.KindLabel(n.Kind);
                    if (n.IsCustom && !string.IsNullOrEmpty(n.RealName)) label += "（真实：" + n.RealName + "）";
                    _scopes.Add(new ScopeChoice { Key = n.Key, Label = label });
                }
            }
            if (FindScopeIndex() < 0)
            {
                _scopes.Add(new ScopeChoice { Key = _scopeKey, Label = _scopeKey + "（未找到当前记录）" });
            }

            _scopeMenu = new ContextMenuStrip();
            _scopeMenu.Renderer = new DarkMenuRenderer();
            _scopeMenu.BackColor = Theme.Panel;
            _scopeMenu.ForeColor = Theme.Text;
            _scopeMenu.Font = Theme.Y(12f);
            _scopeMenu.ShowImageMargin = false;
            _scopeMenu.ShowCheckMargin = false;
            _scopeMenu.Padding = new Padding(2, 4, 2, 4);

            _nameInput = MakeInput();
            _nameInput.Location = new Point(44, 174);
            _nameInput.Size = new Size(530, 24);
            _nameInput.MaxLength = 80;
            SetCue(_nameInput, "可选，例如：手机热点月度额度");
            _nameInput.Text = existing != null && existing.Name != null ? existing.Name : "";
            Controls.Add(_nameInput);

            _amountInput = MakeInput();
            _amountInput.Location = new Point(44, 361);
            _amountInput.Size = new Size(292, 26);
            _amountInput.MaxLength = 16;
            SetCue(_amountInput, "例如：1.5");
            Controls.Add(_amountInput);

            _startInput = MakeInput();
            _startInput.Location = new Point(44, 292);
            _startInput.Size = new Size(242, 24);
            _startInput.MaxLength = 10;
            SetCue(_startInput, "开始日期 yyyy-MM-dd");
            Controls.Add(_startInput);

            _endInput = MakeInput();
            _endInput.Location = new Point(334, 292);
            _endInput.Size = new Size(242, 24);
            _endInput.MaxLength = 10;
            SetCue(_endInput, "结束日期 yyyy-MM-dd");
            Controls.Add(_endInput);

            DateTime today = DateTime.Today;
            _startInput.Text = existing != null && existing.Period == QuotaPeriods.Custom && !string.IsNullOrEmpty(existing.StartDate)
                ? existing.StartDate : EpochTime.LocalDateString(today);
            _endInput.Text = existing != null && existing.Period == QuotaPeriods.Custom && !string.IsNullOrEmpty(existing.EndDate)
                ? existing.EndDate : EpochTime.LocalDateString(today.AddDays(30));

            if (existing != null)
            {
                if (existing.LimitBytes >= 1024L * 1024L * 1024L)
                {
                    _useGb = true;
                    _amountInput.Text = ((decimal)existing.LimitBytes / 1073741824m).ToString("0.##", CultureInfo.InvariantCulture);
                }
                else
                {
                    _useGb = false;
                    _amountInput.Text = ((decimal)existing.LimitBytes / 1048576m).ToString("0.##", CultureInfo.InvariantCulture);
                }
            }
            else
            {
                _useGb = true;
                _amountInput.Text = "1";
            }
            ApplyDateState();
            _amountInput.TextChanged += delegate { ClearError(); };
            _nameInput.TextChanged += delegate { ClearError(); };
            _startInput.TextChanged += delegate { ClearError(); };
            _endInput.TextChanged += delegate { ClearError(); };

            _cancelButton = new FlatButton("取消", 90f, 38f);
            _cancelButton.OutlineOnly = true;
            _cancelButton.FillColor = Theme.Panel;
            _cancelButton.BorderColor = Theme.Line;
            _cancelButton.TextColor = Theme.Text;
            _cancelButton.Location = new Point(620 - 30 - 128 - 12 - 90, 602);
            _cancelButton.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(_cancelButton);

            _saveButton = new FlatButton(existing == null ? "创建限额" : "保存修改", 128f, 38f);
            _saveButton.OutlineOnly = false;
            _saveButton.FillColor = Theme.Lime;
            _saveButton.HoverColor = Color.FromArgb(220, 255, 120);
            _saveButton.TextColor = Theme.LimeInk;
            _saveButton.Location = new Point(620 - 30 - 128, 602);
            _saveButton.Click += delegate { TrySave(); };
            Controls.Add(_saveButton);
        }

        private static TextBox MakeInput()
        {
            TextBox box = new TextBox();
            box.BorderStyle = BorderStyle.None;
            box.BackColor = Theme.Inset;
            box.ForeColor = Theme.Text;
            box.Font = Theme.Y(14f);
            box.AutoSize = false;
            return box;
        }

        private static void SetCue(TextBox box, string cue)
        {
            box.HandleCreated += delegate
            {
                SendMessage(box.Handle, 0x1501, (IntPtr)1, cue);
            };
        }

        private int FindScopeIndex()
        {
            for (int i = 0; i < _scopes.Count; i++)
            {
                if (string.Equals(_scopes[i].Key, _scopeKey, StringComparison.Ordinal)) return i;
            }
            return -1;
        }

        private void ApplyDateState()
        {
            bool custom = _period == QuotaPeriods.Custom;
            _startInput.ReadOnly = !custom;
            _endInput.ReadOnly = !custom;
            _startInput.TabStop = custom;
            _endInput.TabStop = custom;
            _startInput.ForeColor = custom ? Theme.Text : Theme.Dim;
            _endInput.ForeColor = custom ? Theme.Text : Theme.Dim;
        }

        private void ClearError()
        {
            if (!string.IsNullOrEmpty(_error))
            {
                _error = "";
                Invalidate();
            }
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

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.App);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            PaintDialogChrome(g);
            _hits.Clear();

            int W = ClientSize.Width;
            int left = 30;
            int innerW = W - 60;
            Font labelFont = Theme.Y(11.5f, FontStyle.Bold);

            // Scope select.
            Theme.Left(g, "适用范围", labelFont, Theme.Muted, new RectangleF(left, 84, innerW, 18));
            _scopeRect = new RectangleF(left, 104, innerW, 40);
            DrawFieldBox(g, _scopeRect, _hotId == "scope" || _scopeMenu.Visible, false);
            int scopeIndex = FindScopeIndex();
            string scopeLabel = scopeIndex >= 0 ? _scopes[scopeIndex].Label : _scopeKey;
            Theme.Left(g, scopeLabel, Theme.Y(13f, FontStyle.Bold), Theme.Text,
                new RectangleF(_scopeRect.X + 14, _scopeRect.Y, _scopeRect.Width - 50, _scopeRect.Height));
            Theme.Center(g, "▾", Theme.D(12f, FontStyle.Bold), Theme.Muted,
                new RectangleF(_scopeRect.Right - 34, _scopeRect.Y, 22, _scopeRect.Height), false);
            AddHit(_scopeRect, "scope");

            // Optional rule name.
            Theme.Left(g, "规则名称（可选）", labelFont, Theme.Muted, new RectangleF(left, 152, innerW, 18));
            DrawFieldBox(g, new RectangleF(left, 166, innerW, 38), false, _nameInput.Focused);

            // Period pills.
            Theme.Left(g, "统计周期", labelFont, Theme.Muted, new RectangleF(left, 214, innerW, 18));
            string[] periods = { "每日", "每周", "每月", "自定义时段" };
            float gap = 8f;
            float pw = (innerW - gap * 3f) / 4f;
            for (int i = 0; i < periods.Length; i++)
            {
                RectangleF r = new RectangleF(left + i * (pw + gap), 234, pw, 34);
                DrawPill(g, r, periods[i], _period == i, _hotId == "period:" + i, false);
                AddHit(r, "period:" + i);
            }

            // Custom date range.
            RectangleF startRect = new RectangleF(left, 284, 270, 38);
            RectangleF endRect = new RectangleF(left + 290, 284, 270, 38);
            DrawFieldBox(g, startRect, false, _startInput.Focused && _period == QuotaPeriods.Custom);
            DrawFieldBox(g, endRect, false, _endInput.Focused && _period == QuotaPeriods.Custom);

            // Limit amount.
            Theme.Left(g, "流量额度", labelFont, Theme.Muted, new RectangleF(left, 334, innerW, 18));
            RectangleF amountRect = new RectangleF(left, 352, innerW, 42);
            DrawFieldBox(g, amountRect, false, _amountInput.Focused);
            using (Pen pen = new Pen(Theme.LineSoft, 1f))
            {
                g.DrawLine(pen, left + 318, amountRect.Y + 9, left + 318, amountRect.Bottom - 9);
            }
            RectangleF gbRect = new RectangleF(left + 332, amountRect.Y + 5, 92, 32);
            RectangleF mbRect = new RectangleF(left + 432, amountRect.Y + 5, 92, 32);
            DrawPill(g, gbRect, "GB", _useGb, _hotId == "unit:GB", true);
            DrawPill(g, mbRect, "MB", !_useGb, _hotId == "unit:MB", true);
            AddHit(gbRect, "unit:GB");
            AddHit(mbRect, "unit:MB");

            // Quick presets.
            Theme.Left(g, "常用", Theme.Y(10f), Theme.Dim, new RectangleF(left, 402, 42, 26));
            string[][] presets = new string[][]
            {
                new string[] { "500 MB", "500", "MB" },
                new string[] { "1 GB", "1", "GB" },
                new string[] { "3 GB", "3", "GB" },
                new string[] { "5 GB", "5", "GB" },
                new string[] { "10 GB", "10", "GB" }
            };
            float px = left + 46f;
            foreach (string[] preset in presets)
            {
                float width = Math.Max(58f, Theme.Measure(preset[0], Theme.Y(10.5f)).Width + 22f);
                RectangleF r = new RectangleF(px, 402, width, 26);
                string id = "preset:" + preset[1] + ":" + preset[2];
                DrawSmallPill(g, r, preset[0], _hotId == id);
                AddHit(r, id);
                px += width + 6f;
            }

            // Warning threshold.
            Theme.Left(g, "预警提醒", labelFont, Theme.Muted, new RectangleF(left, 438, innerW, 18));
            string[][] warnings = new string[][]
            {
                new string[] { "50%", "50" },
                new string[] { "80%", "80" },
                new string[] { "90%", "90" },
                new string[] { "仅到额度时", "0" }
            };
            float ww = 122f;
            for (int i = 0; i < warnings.Length; i++)
            {
                int percent = int.Parse(warnings[i][1], CultureInfo.InvariantCulture);
                RectangleF r = new RectangleF(left + i * (ww + 8f), 458, ww, 32);
                DrawPill(g, r, warnings[i][0], _warnPercent == percent, _hotId == "warn:" + percent, true);
                AddHit(r, "warn:" + percent);
            }
            Theme.Left(g, "达到提醒比例先发一次预警，额度用完再提醒一次；每个周期各提醒一次。",
                Theme.Y(10.5f), Theme.Dim, new RectangleF(left, 498, innerW, 20));

            // Error and footer.
            if (!string.IsNullOrEmpty(_error))
            {
                Theme.Left(g, _error, Theme.Y(11.5f, FontStyle.Bold), Theme.Red, new RectangleF(left, 526, innerW, 22));
            }
            using (Pen pen = new Pen(Theme.LineSoft, 1f))
            {
                g.DrawLine(pen, left, 562, W - left, 562);
            }
            Theme.Left(g, "提醒只在系统托盘弹出，不会中断网络；跨天 / 跨周 / 跨月自动进入新周期。",
                Theme.Y(10f), Theme.Dim, new RectangleF(left, 574, innerW, 20));
        }

        private void DrawFieldBox(Graphics g, RectangleF r, bool hover, bool focused)
        {
            Theme.FillRound(g, r, 8f, Theme.Inset);
            Color border = focused ? Theme.Lime : (hover ? Theme.LimeDim : Theme.Line);
            Theme.DrawRound(g, r, 8f, border, 1f);
        }

        private void DrawPill(Graphics g, RectangleF r, string text, bool selected, bool hover, bool compact)
        {
            Color fill = selected ? Theme.Lime : (hover ? Theme.PanelHover : Theme.Panel);
            if (!selected) fill = Color.FromArgb(218, fill);
            Theme.FillRound(g, r, 7f, fill);
            if (!selected) Theme.DrawRound(g, r, 7f, hover ? Theme.LimeDim : Theme.Line, 1f);
            Theme.Center(g, text, Theme.Y(compact ? 11.5f : 12f, selected ? FontStyle.Bold : FontStyle.Regular),
                selected ? Theme.LimeInk : Theme.Text, r, false);
        }

        private void DrawSmallPill(Graphics g, RectangleF r, string text, bool hover)
        {
            Theme.FillRound(g, r, 6f, hover ? Theme.PanelHover : Theme.Inset);
            Theme.DrawRound(g, r, 6f, hover ? Theme.LimeDim : Theme.LineSoft, 1f);
            Theme.Center(g, text, Theme.Y(10.5f), hover ? Theme.Lime : Theme.Muted, r, false);
        }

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

        private void HandleHit(string id)
        {
            if (id == "scope")
            {
                ShowScopeMenu();
                return;
            }
            if (id == "cancel")
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }
            if (id == "save")
            {
                TrySave();
                return;
            }
            if (id.StartsWith("period:", StringComparison.Ordinal))
            {
                int period = int.Parse(id.Substring("period:".Length), CultureInfo.InvariantCulture);
                if (period >= 0 && period <= QuotaPeriods.Custom)
                {
                    _period = period;
                    ApplyDateState();
                    if (_period == QuotaPeriods.Custom)
                    {
                        if (string.IsNullOrWhiteSpace(_startInput.Text))
                            _startInput.Text = EpochTime.LocalDateString(DateTime.Today);
                        if (string.IsNullOrWhiteSpace(_endInput.Text))
                            _endInput.Text = EpochTime.LocalDateString(DateTime.Today.AddDays(30));
                    }
                    ClearError();
                    Invalidate();
                }
                return;
            }
            if (id == "unit:GB" || id == "unit:MB")
            {
                _useGb = id == "unit:GB";
                ClearError();
                Invalidate();
                return;
            }
            if (id.StartsWith("warn:", StringComparison.Ordinal))
            {
                _warnPercent = int.Parse(id.Substring("warn:".Length), CultureInfo.InvariantCulture);
                ClearError();
                Invalidate();
                return;
            }
            if (id.StartsWith("preset:", StringComparison.Ordinal))
            {
                string[] parts = id.Split(':');
                if (parts.Length == 3)
                {
                    _amountInput.Text = parts[1];
                    _useGb = parts[2] == "GB";
                    ClearError();
                    Invalidate();
                }
            }
        }

        private void ShowScopeMenu()
        {
            _scopeMenu.Items.Clear();
            foreach (ScopeChoice choice in _scopes)
            {
                ToolStripMenuItem item = new ToolStripMenuItem(choice.Label);
                item.ForeColor = string.Equals(choice.Key, _scopeKey, StringComparison.Ordinal) ? Theme.Lime : Theme.Text;
                item.Padding = new Padding(4, 4, 4, 4);
                string key = choice.Key;
                item.Click += delegate
                {
                    _scopeKey = key;
                    ClearError();
                    Invalidate();
                };
                _scopeMenu.Items.Add(item);
            }
            _scopeMenu.Show(this, new Point((int)_scopeRect.X, (int)_scopeRect.Bottom + 2));
        }

        private void TrySave()
        {
            string name = (_nameInput.Text ?? "").Trim();
            name = Regex.Replace(name, "\\s+", " ");
            if (name.Length > 40)
            {
                Fail("规则名称最多 40 个字符");
                return;
            }
            string rawAmount = (_amountInput.Text ?? "").Trim();
            decimal amount;
            if (!decimal.TryParse(rawAmount, NumberStyles.Number, CultureInfo.InvariantCulture, out amount) || amount <= 0m)
            {
                Fail("请输入大于 0 的流量额度（例如 1.5）");
                _amountInput.Focus();
                _amountInput.SelectAll();
                return;
            }
            decimal bytesDecimal = _useGb ? amount * 1073741824m : amount * 1048576m;
            if (bytesDecimal > 10995116277760m)
            {
                Fail("流量额度上限为 10 TB");
                _amountInput.Focus();
                _amountInput.SelectAll();
                return;
            }
            long limitBytes = (long)Math.Round(bytesDecimal, MidpointRounding.AwayFromZero);
            if (limitBytes < 1)
            {
                Fail("流量额度过小，请至少输入 1 MB");
                _amountInput.Focus();
                _amountInput.SelectAll();
                return;
            }

            string startDate = "";
            string endDate = "";
            if (_period == QuotaPeriods.Custom)
            {
                DateTime start;
                DateTime end;
                if (!DateTime.TryParseExact((_startInput.Text ?? "").Trim(), QuotaEvaluator.DateFormat,
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out start))
                {
                    Fail("开始日期格式应为 yyyy-MM-dd，例如 2027-01-01");
                    _startInput.Focus();
                    _startInput.SelectAll();
                    return;
                }
                if (!DateTime.TryParseExact((_endInput.Text ?? "").Trim(), QuotaEvaluator.DateFormat,
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out end))
                {
                    Fail("结束日期格式应为 yyyy-MM-dd，例如 2027-01-31");
                    _endInput.Focus();
                    _endInput.SelectAll();
                    return;
                }
                if (start > end)
                {
                    Fail("结束日期不能早于开始日期");
                    _endInput.Focus();
                    _endInput.SelectAll();
                    return;
                }
                startDate = EpochTime.LocalDateString(start);
                endDate = EpochTime.LocalDateString(end);
            }

            AppSettings settings = _service.GetSettings();
            if (settings.Rules == null) settings.Rules = new List<QuotaRule>();
            QuotaRule rule = null;
            if (!string.IsNullOrEmpty(_editingId))
            {
                foreach (QuotaRule existing in settings.Rules)
                {
                    if (existing != null && string.Equals(existing.Id, _editingId, StringComparison.Ordinal))
                    {
                        rule = existing;
                        break;
                    }
                }
            }
            bool isNew = rule == null;
            if (isNew)
            {
                rule = new QuotaRule();
                rule.Id = string.IsNullOrEmpty(_editingId) ? Guid.NewGuid().ToString("N") : _editingId;
                rule.Enabled = true;
            }
            rule.NetworkKey = string.IsNullOrEmpty(_scopeKey) ? "*" : _scopeKey;
            rule.Period = _period;
            rule.LimitBytes = limitBytes;
            rule.WarnPercent = _warnPercent;
            rule.Name = name;
            rule.StartDate = startDate;
            rule.EndDate = endDate;
            rule.Enabled = _preserveEnabled;
            rule.LastWarnPeriodKey = _oldWarnKey;
            rule.LastLimitPeriodKey = _oldLimitKey;
            if (isNew) settings.Rules.Add(rule);

            string error;
            if (!_service.SaveSettings(settings, out error))
            {
                Fail(string.IsNullOrEmpty(error) ? "保存限额失败" : error);
                return;
            }
            DialogResult = DialogResult.OK;
            Close();
        }

        private void Fail(string message)
        {
            _error = message ?? "";
            Invalidate();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _amountInput.Focus();
            _amountInput.SelectAll();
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
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                if (_scopeMenu.Visible)
                {
                    _scopeMenu.Close();
                    return;
                }
                TrySave();
                return;
            }
            base.OnKeyDown(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _scopeMenu != null) _scopeMenu.Dispose();
            base.Dispose(disposing);
        }
    }
}
