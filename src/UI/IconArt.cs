using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace NetTraffic.UI
{
    /// <summary>
    /// Netflow 品牌图标：深色圆角底板上，用亮绿到青色的流线箭头组成一个
    /// 双向流动的字母 "N" —— 左侧向下表示下载，右侧向上表示上传，
    /// 中间的斜线连接两端，呼应 Netflow（网络流量）的名称与用途。
    /// 同一套绘制逻辑用于 exe 图标、窗口图标与托盘图标。
    /// </summary>
    public static class IconArt
    {
        public const string BrandName = "Netflow";

        public static Bitmap Render(int size, bool connected, bool stateDot)
        {
            if (size < 8) size = 8;
            Bitmap bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bitmap))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);
                Draw(g, size, connected, stateDot);
            }
            return bitmap;
        }

        public static void Draw(Graphics g, float size, bool connected, bool stateDot)
        {
            float scale = size / 32f;
            GraphicsState state = g.Save();
            try
            {
                g.ScaleTransform(scale, scale);

                RectangleF plate = new RectangleF(1.4f, 1.4f, 29.2f, 29.2f);
                using (GraphicsPath path = RoundedRect(plate, 8.2f))
                using (LinearGradientBrush bg = new LinearGradientBrush(
                    new PointF(2f, 2f), new PointF(30f, 30f),
                    Color.FromArgb(10, 17, 27), Color.FromArgb(16, 38, 52)))
                {
                    g.FillPath(bg, path);
                    using (Pen border = new Pen(Color.FromArgb(54, 82, 102), 1.1f))
                    {
                        g.DrawPath(border, path);
                    }
                }

                // 柔和的顶部高光，增加 16/24px 下的层次感。
                using (GraphicsPath highlightPath = RoundedRect(new RectangleF(2.4f, 2.4f, 27.2f, 12.5f), 6.5f))
                using (LinearGradientBrush highlight = new LinearGradientBrush(
                    new PointF(0f, 2f), new PointF(0f, 16f),
                    Color.FromArgb(28, 200, 255, 61), Color.FromArgb(0, 200, 255, 61)))
                {
                    g.FillPath(highlight, highlightPath);
                }

                Color c1 = connected ? Color.FromArgb(200, 255, 61) : Color.FromArgb(148, 163, 184);
                Color c2 = connected ? Color.FromArgb(87, 235, 210) : Color.FromArgb(120, 136, 154);
                Color c3 = connected ? Color.FromArgb(34, 211, 238) : Color.FromArgb(100, 116, 139);
                using (LinearGradientBrush ink = new LinearGradientBrush(
                    new PointF(7f, 24f), new PointF(25f, 8f), c1, c3))
                {
                    ColorBlend blend = new ColorBlend(3);
                    blend.Colors = new Color[] { c1, c2, c3 };
                    blend.Positions = new float[] { 0f, 0.5f, 1f };
                    ink.InterpolationColors = blend;

                    using (Pen pen = new Pen(ink, 2.9f))
                    {
                        pen.StartCap = LineCap.Round;
                        pen.EndCap = LineCap.Round;
                        pen.LineJoin = LineJoin.Round;

                        // 左侧下载箭头（向下）。
                        g.DrawLine(pen, 8.6f, 8.1f, 8.6f, 23.7f);
                        g.DrawLine(pen, 6.2f, 21.2f, 8.6f, 23.8f);
                        g.DrawLine(pen, 11.0f, 21.2f, 8.6f, 23.8f);

                        // 中间斜线：把两条流向连成 "N"。
                        g.DrawLine(pen, 8.6f, 8.1f, 22.2f, 23.8f);

                        // 右侧上传箭头（向上）。
                        g.DrawLine(pen, 22.2f, 23.8f, 22.2f, 8.0f);
                        g.DrawLine(pen, 19.8f, 10.6f, 22.2f, 8.0f);
                        g.DrawLine(pen, 24.6f, 10.6f, 22.2f, 8.0f);
                    }
                }

                if (stateDot)
                {
                    using (SolidBrush halo = new SolidBrush(Color.FromArgb(8, 11, 16)))
                    {
                        g.FillEllipse(halo, 20.6f, 20.6f, 10.8f, 10.8f);
                    }
                    using (SolidBrush dot = new SolidBrush(connected
                        ? Color.FromArgb(200, 255, 61)
                        : Color.FromArgb(160, 172, 187)))
                    {
                        g.FillEllipse(dot, 22.3f, 22.3f, 7.4f, 7.4f);
                    }
                }
            }
            finally
            {
                g.Restore(state);
            }
        }

        private static GraphicsPath RoundedRect(RectangleF r, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
            path.AddArc(r.X, r.Y, d, d, 180f, 90f);
            path.AddArc(r.Right - d, r.Y, d, d, 270f, 90f);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0f, 90f);
            path.AddArc(r.X, r.Bottom - d, d, d, 90f, 90f);
            path.CloseFigure();
            return path;
        }
    }
}
