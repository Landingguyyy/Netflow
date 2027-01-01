using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.Serialization;
using System.Text;

namespace NetTraffic.Core
{
    public static class NetworkKinds
    {
        public const string Wifi = "wifi";
        public const string Ethernet = "ethernet";
        public const string Other = "other";
    }

    /// <summary>
    /// Network key helpers. Wi-Fi keys are "wifi:&lt;ssid&gt;@&lt;bssid&gt;" when the
    /// access point BSSID is available, and "wifi:&lt;ssid&gt;" otherwise. Keeping
    /// the legacy SSID-only form readable lets existing data migrate smoothly.
    /// </summary>
    public static class NetworkKeys
    {
        public const string WifiPrefix = "wifi:";

        public static string ComposeWifi(string ssid, string bssid)
        {
            ssid = ssid ?? "";
            string normalized = NormalizeBssid(bssid);
            return normalized.Length == 0
                ? WifiPrefix + ssid
                : WifiPrefix + ssid + "@" + normalized;
        }

        public static string NormalizeBssid(string bssid)
        {
            if (string.IsNullOrEmpty(bssid)) return "";
            StringBuilder sb = new StringBuilder(17);
            int digits = 0;
            for (int i = 0; i < bssid.Length; i++)
            {
                char ch = bssid[i];
                if (ch == ':' || ch == '-' || ch == ' ') continue;
                if (!Uri.IsHexDigit(ch)) return "";
                if (digits >= 12) return "";
                if (digits > 0 && (digits % 2) == 0) sb.Append(':');
                sb.Append(char.ToLowerInvariant(ch));
                digits++;
            }
            return digits == 12 ? sb.ToString() : "";
        }

        public static string FormatBssidBytes(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 6) return "";
            StringBuilder sb = new StringBuilder(17);
            for (int i = 0; i < 6; i++)
            {
                if (i > 0) sb.Append(':');
                sb.Append(bytes[i].ToString("x2", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        public static bool TryParseWifiKey(string key, out string ssid, out string bssid)
        {
            ssid = "";
            bssid = "";
            if (string.IsNullOrEmpty(key) || !key.StartsWith(WifiPrefix, StringComparison.Ordinal)) return false;
            string rest = key.Substring(WifiPrefix.Length);
            int at = rest.LastIndexOf('@');
            if (at >= 0 && at + 1 < rest.Length)
            {
                string tail = NormalizeBssid(rest.Substring(at + 1));
                if (tail.Length > 0 && tail.Length == rest.Length - at - 1)
                {
                    ssid = rest.Substring(0, at);
                    bssid = tail;
                    return true;
                }
            }
            ssid = rest;
            return true;
        }

        public static string GetBssid(string key)
        {
            string ssid, bssid;
            return TryParseWifiKey(key, out ssid, out bssid) ? bssid : "";
        }
    }

    /// <summary>
    /// A single reading of the active network. RxBytes/TxBytes are the adapter's
    /// cumulative counters, not deltas.
    /// </summary>
    public sealed class NetworkSample
    {
        public bool IsConnected;
        public string NetworkKey;
        public string DisplayName;
        public string Kind;
        public string AdapterId;
        public string AdapterName;
        public long RxBytes;
        public long TxBytes;
        public long TimestampUtc;
        public string LocalDate;

        public static NetworkSample Disconnected(long timestampUtc, string localDate)
        {
            NetworkSample sample = new NetworkSample();
            sample.IsConnected = false;
            sample.TimestampUtc = timestampUtc;
            sample.LocalDate = localDate;
            return sample;
        }
    }

    [DataContract]
    public sealed class NetworkRecord
    {
        [DataMember(Order = 1)] public string Key = "";
        /// <summary>Real network name as reported by Windows; never overwritten by a custom alias.</summary>
        [DataMember(Order = 2)] public string DisplayName = "";
        [DataMember(Order = 3)] public string Kind = NetworkKinds.Other;
        [DataMember(Order = 4)] public long TotalRxBytes;
        [DataMember(Order = 5)] public long TotalTxBytes;
        [DataMember(Order = 6)] public long FirstSeenUtc;
        [DataMember(Order = 7)] public long LastSeenUtc;
        /// <summary>User-defined alias. Empty means show DisplayName.</summary>
        [DataMember(Order = 8)] public string CustomName = "";
        /// <summary>Description of the physical adapter used for the latest samples.</summary>
        [DataMember(Order = 9)] public string AdapterName = "";
    }

    [DataContract]
    public sealed class DailyUsage
    {
        [DataMember(Order = 1)] public string NetworkKey = "";
        [DataMember(Order = 2)] public string Date = "";
        [DataMember(Order = 3)] public long RxBytes;
        [DataMember(Order = 4)] public long TxBytes;
    }

    [DataContract]
    public sealed class SessionRecord
    {
        [DataMember(Order = 1)] public string NetworkKey = "";
        [DataMember(Order = 2)] public long StartedUtc;
        [DataMember(Order = 3)] public long EndedUtc;
        [DataMember(Order = 4)] public long RxBytes;
        [DataMember(Order = 5)] public long TxBytes;
    }

    [DataContract]
    public sealed class HourlyUsage
    {
        [DataMember(Order = 1)] public string NetworkKey = "";
        [DataMember(Order = 2)] public string Date = "";
        [DataMember(Order = 3)] public int Hour;
        [DataMember(Order = 4)] public long RxBytes;
        [DataMember(Order = 5)] public long TxBytes;
    }

    public static class QuotaPeriods
    {
        public const int Daily = 0;
        public const int Weekly = 1;
        public const int Monthly = 2;
        public const int Custom = 3;

        public static string Label(int period)
        {
            if (period == Weekly) return "每周";
            if (period == Monthly) return "每月";
            if (period == Custom) return "自定义时段";
            return "每日";
        }
    }

    [DataContract]
    public sealed class QuotaRule
    {
        [DataMember(Order = 1)] public string Id = "";
        /// <summary>"*" applies to all networks; otherwise the NetworkRecord key.</summary>
        [DataMember(Order = 2)] public string NetworkKey = "*";
        [DataMember(Order = 3)] public int Period = QuotaPeriods.Daily;
        [DataMember(Order = 4)] public long LimitBytes;
        [DataMember(Order = 5)] public bool Enabled = true;
        [DataMember(Order = 6)] public string StartDate = "";
        [DataMember(Order = 7)] public string EndDate = "";
        /// <summary>Warn when usage reaches this percentage of LimitBytes; 0 disables the early warning.</summary>
        [DataMember(Order = 8)] public int WarnPercent = 80;
        [DataMember(Order = 9)] public string LastWarnPeriodKey = "";
        [DataMember(Order = 10)] public string LastLimitPeriodKey = "";
        [DataMember(Order = 11)] public string Name = "";

        public QuotaRule Clone()
        {
            QuotaRule copy = new QuotaRule();
            copy.Id = Id ?? "";
            copy.NetworkKey = NetworkKey ?? "*";
            copy.Period = Period;
            copy.LimitBytes = LimitBytes;
            copy.Enabled = Enabled;
            copy.StartDate = StartDate ?? "";
            copy.EndDate = EndDate ?? "";
            copy.WarnPercent = WarnPercent;
            copy.LastWarnPeriodKey = LastWarnPeriodKey ?? "";
            copy.LastLimitPeriodKey = LastLimitPeriodKey ?? "";
            copy.Name = Name ?? "";
            return copy;
        }
    }

    [DataContract]
    public sealed class AppSettings
    {
        [DataMember(Order = 1)] public bool OpenWindowOnLaunch = false;
        [DataMember(Order = 2)] public bool CloseToTray = true;
        [DataMember(Order = 3)] public bool DesktopNotifications = true;
        [DataMember(Order = 4)] public bool QuietHoursEnabled = false;
        [DataMember(Order = 5)] public int QuietStartHour = 22;
        [DataMember(Order = 6)] public int QuietEndHour = 8;
        [DataMember(Order = 7)] public List<QuotaRule> Rules = new List<QuotaRule>();
        [DataMember(Order = 8)] public string DurationUnit = "seconds";
        /// <summary>Monthly quota cycle starts on this day of the month (1..28).</summary>
        [DataMember(Order = 9)] public int BillingDay = 1;
        [DataMember(Order = 10)] public bool ShowMiniWindow = false;

        public AppSettings Clone()
        {
            AppSettings copy = new AppSettings();
            copy.OpenWindowOnLaunch = OpenWindowOnLaunch;
            copy.CloseToTray = CloseToTray;
            copy.DesktopNotifications = DesktopNotifications;
            copy.QuietHoursEnabled = QuietHoursEnabled;
            copy.QuietStartHour = QuietStartHour;
            copy.QuietEndHour = QuietEndHour;
            copy.DurationUnit = DurationUnit;
            copy.BillingDay = BillingDay;
            copy.ShowMiniWindow = ShowMiniWindow;
            copy.Rules = new List<QuotaRule>();
            if (Rules != null)
            {
                foreach (QuotaRule rule in Rules)
                {
                    if (rule != null) copy.Rules.Add(rule.Clone());
                }
            }
            return copy;
        }

        public void Normalize()
        {
            if (QuietStartHour < 0) QuietStartHour = 0;
            if (QuietStartHour > 23) QuietStartHour = 23;
            if (QuietEndHour < 0) QuietEndHour = 0;
            if (QuietEndHour > 23) QuietEndHour = 23;
            if (!string.Equals(DurationUnit, "seconds", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(DurationUnit, "minutes", StringComparison.OrdinalIgnoreCase))
            {
                DurationUnit = "seconds";
            }
            DurationUnit = DurationUnit.ToLowerInvariant();
            if (BillingDay < 1) BillingDay = 1;
            if (BillingDay > 28) BillingDay = 28;
            if (Rules == null) Rules = new List<QuotaRule>();
            Rules.RemoveAll(delegate(QuotaRule r) { return r == null || r.LimitBytes <= 0; });
            HashSet<string> ids = new HashSet<string>();
            foreach (QuotaRule r in Rules)
            {
                if (string.IsNullOrEmpty(r.Id) || ids.Contains(r.Id))
                {
                    r.Id = Guid.NewGuid().ToString("N");
                }
                ids.Add(r.Id);
                if (r.NetworkKey == null) r.NetworkKey = "*";
                else r.NetworkKey = r.NetworkKey.Trim();
                if (string.IsNullOrEmpty(r.NetworkKey)) r.NetworkKey = "*";
                if (r.Period < QuotaPeriods.Daily || r.Period > QuotaPeriods.Custom) r.Period = QuotaPeriods.Daily;
                if (r.WarnPercent < 0) r.WarnPercent = 0;
                if (r.WarnPercent > 99) r.WarnPercent = 99;
                if (r.StartDate == null) r.StartDate = "";
                if (r.EndDate == null) r.EndDate = "";
                if (r.LastWarnPeriodKey == null) r.LastWarnPeriodKey = "";
                if (r.LastLimitPeriodKey == null) r.LastLimitPeriodKey = "";
                if (r.Name == null) r.Name = "";
            }
        }
    }

    [DataContract]
    public sealed class AppData
    {
        [DataMember(Order = 1)] public int Version = 1;
        [DataMember(Order = 2)] public List<NetworkRecord> Networks = new List<NetworkRecord>();
        [DataMember(Order = 3)] public List<DailyUsage> Daily = new List<DailyUsage>();
        [DataMember(Order = 4)] public List<SessionRecord> Sessions = new List<SessionRecord>();
        [DataMember(Order = 5)] public List<HourlyUsage> Hourly = new List<HourlyUsage>();
        [DataMember(Order = 6)] public AppSettings Settings = new AppSettings();

        public void Normalize()
        {
            if (Version <= 0) Version = 1;
            if (Networks == null) Networks = new List<NetworkRecord>();
            if (Daily == null) Daily = new List<DailyUsage>();
            if (Sessions == null) Sessions = new List<SessionRecord>();
            if (Hourly == null) Hourly = new List<HourlyUsage>();
            if (Settings == null) Settings = new AppSettings();
            Settings.Normalize();
            Networks.RemoveAll(delegate(NetworkRecord n) { return n == null || string.IsNullOrEmpty(n.Key); });
            Daily.RemoveAll(delegate(DailyUsage d) { return d == null || string.IsNullOrEmpty(d.NetworkKey) || string.IsNullOrEmpty(d.Date); });
            Sessions.RemoveAll(delegate(SessionRecord s) { return s == null || string.IsNullOrEmpty(s.NetworkKey); });
            Hourly.RemoveAll(delegate(HourlyUsage h)
            {
                return h == null || string.IsNullOrEmpty(h.NetworkKey) || string.IsNullOrEmpty(h.Date) || h.Hour < 0 || h.Hour > 23;
            });
            foreach (NetworkRecord n in Networks)
            {
                if (n.DisplayName == null) n.DisplayName = n.Key;
                if (n.CustomName == null) n.CustomName = "";
                else n.CustomName = n.CustomName.Trim();
                if (string.Equals(n.CustomName, n.DisplayName, StringComparison.Ordinal)) n.CustomName = "";
                if (n.AdapterName == null) n.AdapterName = "";
                if (string.IsNullOrEmpty(n.Kind)) n.Kind = NetworkKinds.Other;
                if (n.TotalRxBytes < 0) n.TotalRxBytes = 0;
                if (n.TotalTxBytes < 0) n.TotalTxBytes = 0;
                if (n.FirstSeenUtc < 0) n.FirstSeenUtc = 0;
                if (n.LastSeenUtc < 0) n.LastSeenUtc = 0;
            }
            foreach (HourlyUsage h in Hourly)
            {
                if (h.RxBytes < 0) h.RxBytes = 0;
                if (h.TxBytes < 0) h.TxBytes = 0;
            }
        }
    }

    public sealed class NetworkSummary
    {
        public string Key;
        /// <summary>Effective display name: custom alias when set, otherwise the real name.</summary>
        public string DisplayName;
        public string RealName;
        public string CustomName;
        public bool IsCustom;
        public string Kind;
        public string AdapterName;
        public long TodayRxBytes;
        public long TodayTxBytes;
        public long TotalRxBytes;
        public long TotalTxBytes;
        public long LastSeenUtc;
        public bool IsCurrent;
        public long SessionRxBytes;
        public long SessionTxBytes;
        public bool HasSession;
        public long LastDisconnectedUtc;
        public long LastSessionStartedUtc;
        public long LastSessionEndedUtc;
        public long LastSessionRxBytes;
        public long LastSessionTxBytes;
        public long LastSessionDurationSeconds;
        public int ConnectionCount;
        public int UsageDays;
        public long AveragePerConnectionBytes;
        public long AveragePerDayBytes;
        /// <summary>Elapsed seconds of the active (ongoing) connection; 0 for historical networks.</summary>
        public long CurrentSessionDurationSeconds;
    }

    public sealed class UsageSnapshot
    {
        public string Today;
        public bool IsConnected;
        public string CurrentKey;
        public string CurrentName;
        public string CurrentRealName;
        public bool CurrentIsCustom;
        public string CurrentKind;
        public long SessionStartedUtc;
        public long SessionRxBytes;
        public long SessionTxBytes;
        public long DownBytesPerSec;
        public long UpBytesPerSec;
        public long[] TodayHourlyRx = new long[24];
        public long[] TodayHourlyTx = new long[24];
        public List<NetworkSummary> Networks = new List<NetworkSummary>();
    }

    public static class EpochTime
    {
        private static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        public static long NowUtc()
        {
            return ToUnixSeconds(DateTime.UtcNow);
        }

        public static long ToUnixSeconds(DateTime utc)
        {
            return (long)(utc.ToUniversalTime() - Epoch).TotalSeconds;
        }

        public static DateTime ToLocalTime(long unixSeconds)
        {
            return Epoch.AddSeconds(unixSeconds).ToLocalTime();
        }

        public static string LocalDateString(DateTime localTime)
        {
            return localTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
    }

    public static class ByteFormatter
    {
        private static readonly string[] Units = { "B", "KB", "MB", "GB", "TB" };

        public static string Format(long bytes)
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
                return bytes.ToString(CultureInfo.InvariantCulture) + " B";
            }
            if (value >= 100.0)
            {
                return value.ToString("0", CultureInfo.InvariantCulture) + " " + Units[unit];
            }
            return value.ToString("0.##", CultureInfo.InvariantCulture) + " " + Units[unit];
        }
    }
}
