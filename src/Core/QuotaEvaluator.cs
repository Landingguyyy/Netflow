using System;
using System.Collections.Generic;
using System.Globalization;

namespace NetTraffic.Core
{
    public sealed class QuotaAlert
    {
        public string RuleId = "";
        public string PeriodKey = "";
        public string PeriodLabel = "";
        public string ScopeKey = "*";
        public string ScopeName = "全部网络";
        public long UsedBytes;
        public long LimitBytes;
        public long WarnBytes;
        public int Percent;
        public bool IsLimit;
        public string Title = "";
        public string Message = "";
    }

    /// <summary>
    /// Evaluates the per-rule traffic limits. Pure logic so the alert rules can be
    /// unit-tested without a tray icon or a window.
    /// </summary>
    public static class QuotaEvaluator
    {
        public const string DateFormat = "yyyy-MM-dd";

        public static bool TryGetPeriod(QuotaRule rule, DateTime localNow, out string startDate, out string endDate, out string periodKey, out string periodLabel)
        {
            return TryGetPeriod(rule, localNow, 1, out startDate, out endDate, out periodKey, out periodLabel);
        }

        public static bool TryGetPeriod(QuotaRule rule, DateTime localNow, int billingDay, out string startDate, out string endDate, out string periodKey, out string periodLabel)
        {
            startDate = "";
            endDate = "";
            periodKey = "";
            periodLabel = "";
            if (rule == null) return false;
            DateTime today = localNow.Date;
            if (rule.Period == QuotaPeriods.Weekly)
            {
                int offset = ((int)today.DayOfWeek + 6) % 7; // Monday = 0
                DateTime start = today.AddDays(-offset);
                startDate = EpochTime.LocalDateString(start);
                endDate = EpochTime.LocalDateString(start.AddDays(6));
                periodKey = "W:" + startDate;
                periodLabel = "本周";
                return true;
            }
            if (rule.Period == QuotaPeriods.Monthly)
            {
                if (billingDay < 1) billingDay = 1;
                if (billingDay > 28) billingDay = 28;
                DateTime start;
                if (billingDay == 1)
                {
                    start = new DateTime(today.Year, today.Month, 1);
                    startDate = EpochTime.LocalDateString(start);
                    endDate = EpochTime.LocalDateString(start.AddMonths(1).AddDays(-1));
                    periodKey = "M:" + today.ToString("yyyy-MM", CultureInfo.InvariantCulture);
                    periodLabel = "本月";
                    return true;
                }
                DateTime thisCycleStart = BillingDate(today.Year, today.Month, billingDay);
                if (today >= thisCycleStart)
                {
                    start = thisCycleStart;
                }
                else
                {
                    DateTime prevMonth = new DateTime(today.Year, today.Month, 1).AddMonths(-1);
                    start = BillingDate(prevMonth.Year, prevMonth.Month, billingDay);
                }
                DateTime nextMonth = new DateTime(start.Year, start.Month, 1).AddMonths(1);
                DateTime nextCycleStart = BillingDate(nextMonth.Year, nextMonth.Month, billingDay);
                startDate = EpochTime.LocalDateString(start);
                endDate = EpochTime.LocalDateString(nextCycleStart.AddDays(-1));
                periodKey = "B:" + startDate;
                periodLabel = "本账单周期";
                return true;
            }
            if (rule.Period == QuotaPeriods.Custom)
            {
                DateTime start;
                DateTime end;
                if (!DateTime.TryParseExact(rule.StartDate ?? "", DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out start)) return false;
                if (!DateTime.TryParseExact(rule.EndDate ?? "", DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out end)) return false;
                if (start > end) return false;
                if (today < start.Date || today > end.Date) return false;
                startDate = start.ToString(DateFormat, CultureInfo.InvariantCulture);
                endDate = end.ToString(DateFormat, CultureInfo.InvariantCulture);
                periodKey = "C:" + startDate + ":" + endDate;
                periodLabel = startDate + " 至 " + endDate;
                return true;
            }
            if (rule.Period == QuotaPeriods.Daily)
            {
                startDate = EpochTime.LocalDateString(today);
                endDate = startDate;
                periodKey = "D:" + startDate;
                periodLabel = "今日";
                return true;
            }
            return false;
        }

        private static DateTime BillingDate(int year, int month, int day)
        {
            int max = DateTime.DaysInMonth(year, month);
            if (day > max) day = max;
            return new DateTime(year, month, day);
        }

        /// <summary>
        /// Returns the linear projection of the current period's usage at the end
        /// of the billing cycle based on elapsed days. Only a heuristic, not a
        /// promise: traffic is bursty.
        /// </summary>
        public static bool TryProjectUsage(AppData data, QuotaRule rule, DateTime localNow, out long usedBytes, out long projectedBytes, out string periodLabel)
        {
            usedBytes = 0;
            projectedBytes = 0;
            periodLabel = "";
            if (data == null || rule == null) return false;
            int billing = data.Settings == null ? 1 : data.Settings.BillingDay;
            string startDate;
            string endDate;
            string periodKey;
            if (!TryGetPeriod(rule, localNow, billing, out startDate, out endDate, out periodKey, out periodLabel)) return false;
            DateTime start;
            DateTime end;
            if (!DateTime.TryParseExact(startDate, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out start)) return false;
            if (!DateTime.TryParseExact(endDate, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out end)) return false;
            usedBytes = ComputeUsage(data, rule.NetworkKey, startDate, endDate);
            DateTime today = localNow.Date;
            double elapsedDays = (today - start.Date).TotalDays + 1.0;
            double totalDays = (end.Date - start.Date).TotalDays + 1.0;
            if (elapsedDays < 1.0) elapsedDays = 1.0;
            if (totalDays < 1.0) totalDays = 1.0;
            if (elapsedDays >= totalDays)
            {
                projectedBytes = usedBytes;
            }
            else
            {
                double projected = usedBytes * totalDays / elapsedDays;
                if (projected > long.MaxValue) projectedBytes = long.MaxValue;
                else projectedBytes = (long)Math.Ceiling(projected);
            }
            return true;
        }

        public static long ComputeUsage(AppData data, string networkKey, string startDate, string endDate)
        {
            if (data == null || data.Daily == null) return 0;
            long used = 0;
            bool all = string.IsNullOrEmpty(networkKey) || networkKey == "*";
            foreach (DailyUsage d in data.Daily)
            {
                if (d == null || string.IsNullOrEmpty(d.Date)) continue;
                if (!all && !string.Equals(d.NetworkKey, networkKey, StringComparison.Ordinal)) continue;
                if (string.CompareOrdinal(d.Date, startDate) < 0 || string.CompareOrdinal(d.Date, endDate) > 0) continue;
                used += Math.Max(0, d.RxBytes) + Math.Max(0, d.TxBytes);
            }
            return used;
        }

        public static long WarnBytesFor(QuotaRule rule)
        {
            if (rule == null || rule.WarnPercent <= 0 || rule.WarnPercent >= 100) return -1;
            double raw = (double)rule.LimitBytes * (double)rule.WarnPercent / 100.0;
            long value = (long)Math.Floor(raw);
            if (value < 1) value = 1;
            if (value > rule.LimitBytes) value = rule.LimitBytes;
            return value;
        }

        public static bool IsQuiet(AppSettings settings, DateTime localNow)
        {
            if (settings == null || !settings.QuietHoursEnabled) return false;
            int start = settings.QuietStartHour;
            int end = settings.QuietEndHour;
            if (start == end) return false;
            int hour = localNow.Hour;
            if (start < end) return hour >= start && hour < end;
            return hour >= start || hour < end;
        }

        /// <summary>
        /// Returns alerts that should be shown now. It does not mutate notification
        /// state; call MarkNotified after the alert has actually been delivered.
        /// Quiet hours and disabled desktop notifications suppress alerts without
        /// consuming them, so they are delivered once notifications are allowed again.
        /// </summary>
        public static List<QuotaAlert> Evaluate(AppData data, DateTime localNow)
        {
            List<QuotaAlert> alerts = new List<QuotaAlert>();
            if (data == null || data.Settings == null || data.Settings.Rules == null) return alerts;
            AppSettings settings = data.Settings;
            if (!settings.DesktopNotifications) return alerts;
            if (IsQuiet(settings, localNow)) return alerts;
            foreach (QuotaRule rule in settings.Rules)
            {
                if (rule == null || !rule.Enabled || rule.LimitBytes <= 0) continue;
                string startDate;
                string endDate;
                string periodKey;
                string periodLabel;
                if (!TryGetPeriod(rule, localNow, settings.BillingDay, out startDate, out endDate, out periodKey, out periodLabel)) continue;
                long used = ComputeUsage(data, rule.NetworkKey, startDate, endDate);
                bool limit = used >= rule.LimitBytes && !string.Equals(rule.LastLimitPeriodKey, periodKey, StringComparison.Ordinal);
                long warnBytes = WarnBytesFor(rule);
                bool warn = !limit && warnBytes > 0 && used >= warnBytes
                    && !string.Equals(rule.LastWarnPeriodKey, periodKey, StringComparison.Ordinal);
                if (!limit && !warn) continue;
                QuotaAlert alert = new QuotaAlert();
                alert.RuleId = rule.Id;
                alert.PeriodKey = periodKey;
                alert.PeriodLabel = periodLabel;
                alert.ScopeKey = string.IsNullOrEmpty(rule.NetworkKey) ? "*" : rule.NetworkKey;
                alert.ScopeName = ScopeName(data, alert.ScopeKey);
                alert.UsedBytes = used;
                alert.LimitBytes = rule.LimitBytes;
                alert.WarnBytes = warnBytes;
                alert.IsLimit = limit;
                alert.Percent = used <= 0 ? 0 : (int)Math.Min(9999L, (long)Math.Floor(used * 100.0 / (double)rule.LimitBytes));
                alert.Title = limit ? "流量哨兵 · 限额已用完" : "流量哨兵 · 接近限额";
                string usedText = ByteFormatter.Format(used);
                string limitText = ByteFormatter.Format(rule.LimitBytes);
                if (limit)
                {
                    alert.Message = alert.ScopeName + " · " + periodLabel + "已用 " + usedText + "，达到限额 " + limitText + "。可在设置中调整限额。";
                }
                else
                {
                    alert.Message = alert.ScopeName + " · " + periodLabel + "已用 " + usedText + " / " + limitText + "（" + alert.Percent + "%），已达到预警线。";
                }
                alerts.Add(alert);
            }
            return alerts;
        }

        public static void MarkNotified(QuotaRule rule, QuotaAlert alert)
        {
            if (rule == null || alert == null) return;
            rule.LastWarnPeriodKey = alert.PeriodKey;
            if (alert.IsLimit) rule.LastLimitPeriodKey = alert.PeriodKey;
        }

        public static string ScopeName(AppData data, string scopeKey)
        {
            if (string.IsNullOrEmpty(scopeKey) || scopeKey == "*") return "全部网络";
            if (data != null && data.Networks != null)
            {
                foreach (NetworkRecord n in data.Networks)
                {
                    if (n == null || !string.Equals(n.Key, scopeKey, StringComparison.Ordinal)) continue;
                    if (!string.IsNullOrEmpty(n.CustomName)) return n.CustomName;
                    if (!string.IsNullOrEmpty(n.DisplayName)) return n.DisplayName;
                    return n.Key;
                }
            }
            return "指定网络";
        }
    }
}
