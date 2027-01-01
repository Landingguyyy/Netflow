using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace NetTraffic.UI
{
    /// <summary>Small owner-painted rounded button used by the alias/delete dialogs.</summary>
    internal sealed class FlatButton : Control
    {
        private bool _hover;
        private bool _pressed;

        public Color FillColor;
        public Color HoverColor;
        public Color TextColor;
        public Color BorderColor;
        public bool OutlineOnly;
        public float Radius = 8f;

        public FlatButton(string text, float width, float height)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor
                | ControlStyles.ResizeRedraw, true);
            // Click is raised manually from OnMouseUp / OnKeyDown so that a
            // press only fires once. Keep the base Control from raising a
            // second Click after the overridden OnMouseUp returns.
            SetStyle(ControlStyles.StandardClick | ControlStyles.StandardDoubleClick, false);
            BackColor = Color.Transparent;
            Text = text;
            Font = Theme.Y(13f, FontStyle.Bold);
            Cursor = Cursors.Hand;
            TabStop = true;
            Size = new Size((int)Math.Round(width), (int)Math.Round(height));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            Color fill = _pressed ? (OutlineOnly ? Color.FromArgb(24, 32, 44) : Theme.Blend(FillColor, Color.Black, 0.18f))
                : (_hover ? (OutlineOnly ? Color.FromArgb(20, 28, 38) : HoverColor) : FillColor);
            if (OutlineOnly)
            {
                using (GraphicsPath p = Theme.RoundRect(r, Radius))
                using (SolidBrush b = new SolidBrush(fill))
                using (Pen pen = new Pen(Focused ? Theme.Lime : BorderColor, 1f))
                {
                    g.FillPath(b, p);
                    g.DrawPath(pen, p);
                }
            }
            else
            {
                Theme.FillRound(g, r, Radius, fill);
            }
            Theme.Center(g, Text, Font, TextColor, new RectangleF(0, 0, Width, Height), false);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) { _pressed = true; Focus(); Invalidate(); }
            base.OnMouseDown(e);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_pressed && e.Button == MouseButtons.Left)
            {
                _pressed = false;
                Invalidate();
                if (ClientRectangle.Contains(e.Location)) OnClick(EventArgs.Empty);
            }
            base.OnMouseUp(e);
        }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override bool IsInputKey(Keys keyData)
        {
            if (keyData == Keys.Enter || keyData == Keys.Space) return true;
            return base.IsInputKey(keyData);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)
            {
                e.Handled = true;
                OnClick(EventArgs.Empty);
            }
            base.OnKeyDown(e);
        }
    }

    internal sealed class DarkColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return Theme.Panel; } }
        public override Color MenuBorder { get { return Theme.Line; } }
        public override Color MenuItemBorder { get { return Theme.Line; } }
        public override Color MenuItemSelected { get { return Color.FromArgb(26, 36, 48); } }
        public override Color MenuItemSelectedGradientBegin { get { return Color.FromArgb(26, 36, 48); } }
        public override Color MenuItemSelectedGradientEnd { get { return Color.FromArgb(26, 36, 48); } }
        public override Color MenuItemPressedGradientBegin { get { return Color.FromArgb(22, 31, 42); } }
        public override Color MenuItemPressedGradientEnd { get { return Color.FromArgb(22, 31, 42); } }
        public override Color ImageMarginGradientBegin { get { return Theme.Panel; } }
        public override Color ImageMarginGradientMiddle { get { return Theme.Panel; } }
        public override Color ImageMarginGradientEnd { get { return Theme.Panel; } }
        public override Color SeparatorDark { get { return Theme.Line; } }
        public override Color SeparatorLight { get { return Theme.Panel; } }
    }

    internal sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkColorTable())
        {
            RoundedEdges = false;
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            Color color;
            if (string.Equals(e.Item.Tag as string, "tray-header", StringComparison.Ordinal))
            {
                // Disabled summary rows at the top of the tray menu keep their
                // custom colour so they read as a compact status panel.
                color = e.Item.ForeColor.IsEmpty ? Theme.Muted : e.Item.ForeColor;
            }
            else
            {
                color = e.Item.Enabled ? (e.Item.ForeColor.IsEmpty ? Theme.Text : e.Item.ForeColor) : Theme.Dim;
                if (e.Item.Enabled && e.Item.Selected)
                {
                    color = (e.Item.ForeColor == Theme.Red) ? Color.FromArgb(255, 140, 150) : Theme.Lime;
                }
            }
            e.TextColor = color;
            base.OnRenderItemText(e);
        }
    }

    /// <summary>Base for borderless dark modal dialogs.</summary>
    internal class DarkDialogBase : Form
    {
        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        protected DarkDialogBase(string eyebrow, string title)
        {
            Eyebrow = eyebrow;
            TitleText = title;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Theme.App;
            ForeColor = Theme.Text;
            Font = Theme.Y(13f);
            KeyPreview = true;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        }

        protected readonly string Eyebrow;
        protected readonly string TitleText;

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
            if (Width <= 0 || Height <= 0) return;
            using (GraphicsPath path = Theme.RoundRect(new RectangleF(0f, 0f, Width, Height), 14f))
            {
                Region = new Region(path);
            }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.App);
        }

        protected void PaintDialogChrome(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Theme.DrawRound(g, new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), 14f, Theme.Line, 1f);
            Theme.Left(g, Eyebrow, Theme.D(10.5f, FontStyle.Bold), Theme.Lime, new RectangleF(28f, 20f, Width - 56f, 16f));
            Theme.Left(g, TitleText, Theme.Y(21f, FontStyle.Bold), Theme.Text, new RectangleF(28f, 40f, Width - 56f, 32f));
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && e.Y < 62)
            {
                ReleaseCapture();
                SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero);
                return;
            }
            base.OnMouseDown(e);
        }
    }

    internal sealed class RenameDialog : DarkDialogBase
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        private readonly TextBox _input;
        private readonly FlatButton _saveButton;
        private readonly FlatButton _cancelButton;
        private readonly string _realName;
        private string _error;
        private string _value = "";
        private const int MaxNameLength = 30;

        public RenameDialog(string realName, string existingCustom)
            : base("NETWORK ALIAS // 自定义名称", "自定义网络名称")
        {
            _realName = realName ?? "";
            ClientSize = new Size(490, 272);
            Description = "真实网络名：" + _realName + "。保存后将以自定义名称显示。";

            _input = new TextBox();
            _input.BorderStyle = BorderStyle.None;
            _input.BackColor = Theme.Inset;
            _input.ForeColor = Theme.Text;
            _input.Font = Theme.Y(14f);
            _input.AutoSize = false;
            _input.Multiline = false;
            _input.MaxLength = 160;
            _input.Location = new Point(42, 149);
            _input.Size = new Size(406, 24);
            _input.Text = existingCustom ?? "";
            _input.TextChanged += delegate
            {
                if (!string.IsNullOrEmpty(_error))
                {
                    _error = null;
                    Invalidate();
                }
            };
            _input.HandleCreated += delegate
            {
                SendMessage(_input.Handle, 0x1501, (IntPtr)1, "输入自定义名称，例如：我的手机热点");
            };
            _input.GotFocus += delegate { Invalidate(); };
            _input.LostFocus += delegate { Invalidate(); };
            Controls.Add(_input);

            _cancelButton = new FlatButton("取消", 84f, 36f);
            _cancelButton.OutlineOnly = true;
            _cancelButton.FillColor = Theme.Panel;
            _cancelButton.BorderColor = Theme.Line;
            _cancelButton.TextColor = Theme.Text;
            _cancelButton.Location = new Point(490 - 28 - 104 - 10 - 84, 216);
            _cancelButton.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(_cancelButton);

            _saveButton = new FlatButton("保存", 104f, 36f);
            _saveButton.OutlineOnly = false;
            _saveButton.FillColor = Theme.Lime;
            _saveButton.HoverColor = Color.FromArgb(218, 255, 118);
            _saveButton.TextColor = Theme.LimeInk;
            _saveButton.Location = new Point(490 - 28 - 104, 216);
            _saveButton.Click += delegate { TryAccept(); };
            Controls.Add(_saveButton);
        }

        public string Description { get; private set; }
        public string Value { get { return _value; } }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            PaintDialogChrome(e.Graphics);
            Theme.Wrap(e.Graphics, Description, Theme.Y(12.5f), Theme.Muted, new RectangleF(28f, 82f, ClientSize.Width - 56f, 42f));
            RectangleF field = new RectangleF(28f, 136f, ClientSize.Width - 56f, 40f);
            Theme.FillRound(e.Graphics, field, 8f, Theme.Inset);
            Color border = !string.IsNullOrEmpty(_error) ? Theme.Red : (_input.Focused ? Theme.Lime : Theme.Line);
            Theme.DrawRound(e.Graphics, field, 8f, border, 1f);
            Theme.Left(e.Graphics, _error ?? "", Theme.Y(12f), Theme.Red, new RectangleF(30f, 184f, ClientSize.Width - 60f, 20f));
        }

        private void TryAccept()
        {
            string raw = (_input.Text ?? "").Trim();
            string normalized = Regex.Replace(raw, "\\s+", " ");
            if (normalized.Length == 0)
            {
                _error = "名称不能为空";
                Invalidate();
                _input.Focus();
                return;
            }
            if (normalized.Length > MaxNameLength)
            {
                _error = "名称最多 " + MaxNameLength + " 个字符";
                Invalidate();
                _input.Focus();
                return;
            }
            _value = normalized;
            DialogResult = DialogResult.OK;
            Close();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _input.Focus();
            _input.SelectAll();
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
                TryAccept();
                return;
            }
            base.OnKeyDown(e);
        }
    }

    internal sealed class DeleteDialog : DarkDialogBase
    {
        private readonly FlatButton _deleteButton;
        private readonly FlatButton _cancelButton;
        private readonly string _description;

        public DeleteDialog(string displayName, string realName, bool isCustom)
            : base("DELETE NETWORK // 删除确认", "删除这个网络？")
        {
            ClientSize = new Size(490, 250);
            _description = "将删除「" + (displayName ?? "") + "」的全部记录：今日流量、累计流量、连接历史与平均统计，此操作无法撤销。";
            if (isCustom && !string.IsNullOrEmpty(realName))
            {
                _description += "\r\n真实网络名称：" + realName;
            }

            _cancelButton = new FlatButton("取消", 84f, 36f);
            _cancelButton.OutlineOnly = true;
            _cancelButton.FillColor = Theme.Panel;
            _cancelButton.BorderColor = Theme.Line;
            _cancelButton.TextColor = Theme.Text;
            _cancelButton.Location = new Point(490 - 28 - 116 - 10 - 84, 194);
            _cancelButton.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(_cancelButton);

            _deleteButton = new FlatButton("确认删除", 116f, 36f);
            _deleteButton.OutlineOnly = false;
            _deleteButton.FillColor = Color.FromArgb(166, 42, 54);
            _deleteButton.HoverColor = Color.FromArgb(206, 54, 68);
            _deleteButton.TextColor = Color.White;
            _deleteButton.Location = new Point(490 - 28 - 116, 194);
            _deleteButton.Click += delegate { Confirmed = true; DialogResult = DialogResult.OK; Close(); };
            Controls.Add(_deleteButton);
        }

        public bool Confirmed { get; private set; }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            PaintDialogChrome(e.Graphics);
            Theme.Wrap(e.Graphics, _description, Theme.Y(13f), Theme.Muted, new RectangleF(28f, 86f, ClientSize.Width - 56f, 92f));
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
                Confirmed = true;
                DialogResult = DialogResult.OK;
                Close();
                return;
            }
            base.OnKeyDown(e);
        }
    }
}
