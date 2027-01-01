using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;
using NetTraffic.Core;

namespace NetTraffic.UI
{
    /// <summary>
    /// Shared palette, fonts and GDI+ drawing helpers for the dark "极光数据墙"
    /// interface. All values mirror the selected option C preview.
    /// </summary>
    internal static class Theme
    {
        public static readonly Color Bg = Color.FromArgb(4, 6, 10);
        public static readonly Color App = Color.FromArgb(8, 11, 16);
        public static readonly Color TitleBar = Color.FromArgb(10, 13, 19);
        public static readonly Color Panel = Color.FromArgb(12, 17, 24);
        public static readonly Color PanelHover = Color.FromArgb(17, 24, 34);
        public static readonly Color PanelWarm = Color.FromArgb(20, 18, 14);
        public static readonly Color Inset = Color.FromArgb(9, 13, 19);
        public static readonly Color Line = Color.FromArgb(27, 37, 50);
        public static readonly Color LineSoft = Color.FromArgb(21, 29, 40);
        public static readonly Color Text = Color.FromArgb(238, 244, 250);
        public static readonly Color Muted = Color.FromArgb(125, 139, 157);
        public static readonly Color Dim = Color.FromArgb(81, 95, 112);
        public static readonly Color Lime = Color.FromArgb(200, 255, 61);
        public static readonly Color LimeDim = Color.FromArgb(126, 163, 48);
        public static readonly Color LimeInk = Color.FromArgb(5, 8, 10);
        public static readonly Color Cyan = Color.FromArgb(50, 217, 232);
        public static readonly Color Orange = Color.FromArgb(255, 138, 61);
        public static readonly Color Red = Color.FromArgb(255, 93, 108);
        public static readonly Color Green = Color.FromArgb(85, 230, 160);
        public static readonly Color Purple = Color.FromArgb(168, 139, 250);

        private static readonly Dictionary<string, Font> FontCache = new Dictionary<string, Font>(StringComparer.Ordinal);

        public static Font Y(float px, FontStyle style = FontStyle.Regular)
        {
            return GetFont("Microsoft YaHei UI", px, style);
        }

        public static Font D(float px, FontStyle style = FontStyle.Regular)
        {
            return GetFont("Segoe UI", px, style);
        }

        private static Font GetFont(string family, float px, FontStyle style)
        {
            string key = family + "|" + px.ToString("0.##", CultureInfo.InvariantCulture) + "|" + (int)style;
            Font font;
            if (!FontCache.TryGetValue(key, out font))
            {
                font = new Font(family, px, style, GraphicsUnit.Pixel);
                FontCache[key] = font;
            }
            return font;
        }

        public static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            if (radius < 0.1f) radius = 0.1f;
            float d = radius * 2f;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            GraphicsPath path = new GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180f, 90f);
            path.AddArc(r.Right - d, r.Y, d, d, 270f, 90f);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0f, 90f);
            path.AddArc(r.X, r.Bottom - d, d, d, 90f, 90f);
            path.CloseFigure();
            return path;
        }

        public static void FillRound(Graphics g, RectangleF r, float radius, Color color)
        {
            if (r.Width <= 0f || r.Height <= 0f) return;
            using (GraphicsPath path = RoundRect(r, radius))
            using (SolidBrush brush = new SolidBrush(color))
            {
                g.FillPath(brush, path);
            }
        }

        public static void DrawRound(Graphics g, RectangleF r, float radius, Color color, float width)
        {
            if (r.Width <= 0f || r.Height <= 0f) return;
            using (GraphicsPath path = RoundRect(r, radius))
            using (Pen pen = new Pen(color, width))
            {
                g.DrawPath(pen, path);
            }
        }

        public static void DrawPanel(Graphics g, RectangleF r, float radius, Color fill, Color border)
        {
            using (GraphicsPath path = RoundRect(r, radius))
            {
                using (SolidBrush brush = new SolidBrush(fill))
                {
                    g.FillPath(brush, path);
                }
                using (Pen pen = new Pen(border, 1f))
                {
                    g.DrawPath(pen, path);
                }
            }
        }

        public static void FillCircle(Graphics g, float cx, float cy, float radius, Color color)
        {
            using (SolidBrush brush = new SolidBrush(color))
            {
                g.FillEllipse(brush, cx - radius, cy - radius, radius * 2f, radius * 2f);
            }
        }

        public static void FillCircle(Graphics g, float x, float y, float width, float height, Color color)
        {
            using (SolidBrush brush = new SolidBrush(color))
            {
                g.FillEllipse(brush, x, y, width, height);
            }
        }

        private const TextFormatFlags LeftMidFlags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        private const TextFormatFlags RightMidFlags = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        private const TextFormatFlags CenterMidFlags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        private const TextFormatFlags TopLeftFlags = TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPrefix;

        public static void Left(Graphics g, string text, Font font, Color color, RectangleF r, bool ellipsis = true)
        {
            TextRenderer.DrawText(g, text ?? "", font, Rectangle.Round(r), color, LeftMidFlags | (ellipsis ? TextFormatFlags.EndEllipsis : 0));
        }

        public static void Right(Graphics g, string text, Font font, Color color, RectangleF r, bool ellipsis = true)
        {
            TextRenderer.DrawText(g, text ?? "", font, Rectangle.Round(r), color, RightMidFlags | (ellipsis ? TextFormatFlags.EndEllipsis : 0));
        }

        public static void Center(Graphics g, string text, Font font, Color color, RectangleF r, bool ellipsis = true)
        {
            TextRenderer.DrawText(g, text ?? "", font, Rectangle.Round(r), color, CenterMidFlags | (ellipsis ? TextFormatFlags.EndEllipsis : 0));
        }

        public static void Wrap(Graphics g, string text, Font font, Color color, RectangleF r)
        {
            TextRenderer.DrawText(g, text ?? "", font, Rectangle.Round(r), color, TopLeftFlags | TextFormatFlags.WordBreak);
        }

        public static Size Measure(string text, Font font)
        {
            return TextRenderer.MeasureText(text ?? "", font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }

        public static Color Blend(Color a, Color b, float t)
        {
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            return Color.FromArgb(
                (int)Math.Round(a.R + (b.R - a.R) * t),
                (int)Math.Round(a.G + (b.G - a.G) * t),
                (int)Math.Round(a.B + (b.B - a.B) * t));
        }

        public static Color Alpha(Color color, int alpha)
        {
            if (alpha < 0) alpha = 0;
            if (alpha > 255) alpha = 255;
            return Color.FromArgb(alpha, color.R, color.G, color.B);
        }

        private static readonly string[] Units = { "B", "KB", "MB", "GB", "TB" };

        /// <summary>Formats a byte amount with the chosen unit and fixed decimals.</summary>
        public static string FormatScaled(long bytes, int decimals)
        {
            if (bytes < 0) bytes = 0;
            double value = bytes;
            int unit = 0;
            while (value >= 1024.0 && unit < Units.Length - 1)
            {
                value /= 1024.0;
                unit++;
            }
            if (unit == 0)
            {
                return bytes.ToString("0", CultureInfo.InvariantCulture) + " B";
            }
            string format = decimals <= 0 ? "0" : "0." + new string('0', decimals);
            return value.ToString(format, CultureInfo.InvariantCulture) + " " + Units[unit];
        }

        /// <summary>Returns the numeric part and the unit separately for the large hero value.</summary>
        public static string BigValue(long bytes, out string unit)
        {
            if (bytes < 0) bytes = 0;
            double value = bytes;
            int index = 0;
            while (value >= 1024.0 && index < Units.Length - 1)
            {
                value /= 1024.0;
                index++;
            }
            unit = Units[index];
            return value.ToString("0.00", CultureInfo.InvariantCulture);
        }

        public static string FormatRate(long bytesPerSecond)
        {
            if (bytesPerSecond < 0) bytesPerSecond = 0;
            if (bytesPerSecond < 1024) return bytesPerSecond.ToString(CultureInfo.InvariantCulture) + " B/s";
            return FormatScaled(bytesPerSecond, 1) + "/s";
        }

        /// <summary>False shows durations in seconds; true switches the display to minutes.</summary>
        public static bool DurationInMinutes = false;

        public static string FormatDuration(long seconds)
        {
            if (seconds < 0) seconds = 0;
            if (DurationInMinutes)
            {
                if (seconds < 3600)
                {
                    double minutesValue = seconds / 60d;
                    return minutesValue.ToString("0.#", CultureInfo.InvariantCulture) + " 分钟";
                }
                long mins = seconds / 60;
                long hrs = mins / 60;
                long restMins = mins % 60;
                if (hrs < 24)
                {
                    return hrs.ToString(CultureInfo.InvariantCulture) + " 小时 " + restMins.ToString("00", CultureInfo.InvariantCulture) + " 分";
                }
                long days = hrs / 24;
                long restHours = hrs % 24;
                return days.ToString(CultureInfo.InvariantCulture) + " 天 " + restHours.ToString(CultureInfo.InvariantCulture) + " 小时";
            }
            return seconds.ToString(CultureInfo.InvariantCulture) + " 秒";
        }

        public static string FormatClockRange(long startUtc, long endUtc)
        {
            if (startUtc <= 0) return "";
            DateTime start = EpochTime.ToLocalTime(startUtc);
            DateTime end = EpochTime.ToLocalTime(endUtc);
            string left = start.ToString(start.Date == end.Date ? "HH:mm" : "MM-dd HH:mm", CultureInfo.InvariantCulture);
            return left + " → " + end.ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        public static string DateBadge(DateTime localNow)
        {
            return localNow.ToString("yyyy.MM.dd", CultureInfo.InvariantCulture) + " "
                + localNow.ToString("ddd", CultureInfo.InvariantCulture).ToUpperInvariant();
        }

        public static string Uptime(TimeSpan span)
        {
            if (span < TimeSpan.Zero) span = TimeSpan.Zero;
            int hours = (int)span.TotalHours;
            return hours.ToString("00", CultureInfo.InvariantCulture) + ":"
                + span.Minutes.ToString("00", CultureInfo.InvariantCulture) + ":"
                + span.Seconds.ToString("00", CultureInfo.InvariantCulture);
        }

        public static string KindLabel(string kind)
        {
            if (string.Equals(kind, NetworkKinds.Wifi, StringComparison.Ordinal)) return "Wi-Fi";
            if (string.Equals(kind, NetworkKinds.Ethernet, StringComparison.Ordinal)) return "以太网";
            return "其他";
        }

        public static string KindLetter(string kind)
        {
            if (string.Equals(kind, NetworkKinds.Wifi, StringComparison.Ordinal)) return "W";
            if (string.Equals(kind, NetworkKinds.Ethernet, StringComparison.Ordinal)) return "E";
            return "O";
        }
    }
}
