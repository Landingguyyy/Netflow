using System;

namespace NetTraffic.Core
{
    /// <summary>
    /// Pure formatting helpers for the tray tooltip and context-menu summary so
    /// they can be unit-tested without creating a NotifyIcon.
    /// </summary>
    public static class TrayFormatter
    {
        public const int MaxTooltipLength = 63;

        public static long TodayTotal(UsageSnapshot snapshot)
        {
            if (snapshot == null || snapshot.Networks == null) return 0;
            long total = 0;
            foreach (NetworkSummary network in snapshot.Networks)
            {
                if (network == null) continue;
                total += Math.Max(0L, network.TodayRxBytes) + Math.Max(0L, network.TodayTxBytes);
            }
            return total;
        }

        public static string Rate(long bytesPerSecond)
        {
            if (bytesPerSecond < 0) bytesPerSecond = 0;
            return ByteFormatter.Format(bytesPerSecond) + "/s";
        }

        /// <summary>
        /// Multi-line tray hover tooltip: network name, live speed, today's usage.
        /// Always within the 63-character NotifyIcon.Text limit.
        /// </summary>
        public static string BuildTooltip(UsageSnapshot snapshot)
        {
            if (snapshot == null) snapshot = new UsageSnapshot();
            long today = TodayTotal(snapshot);
            string todayText = ByteFormatter.Format(today);
            if (!snapshot.IsConnected)
            {
                return Fit("当前未连接网络\n今日 " + todayText + " · 后台计量中");
            }

            string name = CleanName(snapshot.CurrentName, 20, "当前网络");
            string speed = "↓ " + Rate(snapshot.DownBytesPerSec) + "  ↑ " + Rate(snapshot.UpBytesPerSec);
            string usage = "今日 " + todayText + " · 后台计量中";
            if ((name + "\n" + speed + "\n" + usage).Length > MaxTooltipLength)
            {
                usage = "今日 " + todayText;
            }
            int room = MaxTooltipLength - speed.Length - usage.Length - 2;
            if (room < 2) room = 2;
            if (name.Length > room) name = CleanName(name, room, "当前网络");
            return Fit(name + "\n" + speed + "\n" + usage);
        }

        /// <summary>First menu header line, e.g. "● DemoNet · Wi-Fi".</summary>
        public static string NetworkHeader(UsageSnapshot snapshot)
        {
            if (snapshot == null || !snapshot.IsConnected) return "○ 当前未连接网络";
            string name = CleanName(snapshot.CurrentName, 22, "当前网络");
            return "● " + name + " · " + KindLabel(snapshot.CurrentKind);
        }

        public static string SpeedLine(UsageSnapshot snapshot)
        {
            if (snapshot == null || !snapshot.IsConnected) return "下行 —   上行 —";
            return "下行 " + Rate(snapshot.DownBytesPerSec) + "   上行 " + Rate(snapshot.UpBytesPerSec);
        }

        public static string UsageLine(UsageSnapshot snapshot)
        {
            if (snapshot == null) snapshot = new UsageSnapshot();
            string text = "今日 " + ByteFormatter.Format(TodayTotal(snapshot));
            if (snapshot.IsConnected)
            {
                text += " · 本次 " + ByteFormatter.Format(Math.Max(0L, snapshot.SessionRxBytes) + Math.Max(0L, snapshot.SessionTxBytes));
            }
            else
            {
                text += " · 后台计量中";
            }
            return text;
        }

        public static string CleanName(string name, int maxChars, string fallback)
        {
            if (string.IsNullOrEmpty(name)) return fallback;
            string result = name.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Trim();
            if (result.Length == 0) return fallback;
            if (maxChars < 1) maxChars = 1;
            if (result.Length <= maxChars) return result;
            if (maxChars == 1) return "…";
            return result.Substring(0, maxChars - 1) + "…";
        }

        private static string KindLabel(string kind)
        {
            if (string.Equals(kind, "ethernet", StringComparison.Ordinal)) return "以太网";
            if (string.Equals(kind, "wifi", StringComparison.Ordinal)) return "Wi-Fi";
            return "其他";
        }

        private static string Fit(string text)
        {
            if (text == null) return "";
            if (text.Length <= MaxTooltipLength) return text;
            return text.Substring(0, MaxTooltipLength - 1) + "…";
        }
    }
}
