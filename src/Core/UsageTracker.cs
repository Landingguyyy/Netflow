using System;
using System.Collections.Generic;
using System.Text;

namespace NetTraffic.Core
{
    /// <summary>
    /// Pure accounting state machine. It never talks to Windows, so all rules can
    /// be unit tested with synthetic samples.
    /// </summary>
    public sealed class UsageTracker
    {
        public const int MaxSessions = 5000;

        private sealed class ActiveSession
        {
            public string NetworkKey;
            public string DisplayName;
            public string Kind;
            public string AdapterId;
            public string AdapterName;
            public long StartedUtc;
            public long BaselineRx;
            public long BaselineTx;
            public bool HasBaseline;
            public long LastSampleUtc;
            public long RxBytes;
            public long TxBytes;
        }

        private sealed class SessionAggregate
        {
            public int Count;
            public SessionRecord Latest;
        }

        private readonly AppData _data;
        private readonly Dictionary<string, NetworkRecord> _networks;
        private readonly Dictionary<string, DailyUsage> _daily;
        private readonly Dictionary<string, HourlyUsage> _hourly;
        private ActiveSession _active;
        private long _downRate;
        private long _upRate;

        public UsageTracker(AppData data)
        {
            _data = data ?? new AppData();
            _data.Normalize();
            _networks = new Dictionary<string, NetworkRecord>(StringComparer.Ordinal);
            _daily = new Dictionary<string, DailyUsage>(StringComparer.Ordinal);
            _hourly = new Dictionary<string, HourlyUsage>(StringComparer.Ordinal);
            RebuildMaps();
        }

        public AppData Data
        {
            get { return _data; }
        }

        public bool Dirty { get; private set; }

        public void ClearDirty()
        {
            Dirty = false;
        }

        public void MarkDirty()
        {
            Dirty = true;
        }

        /// <summary>
        /// Replaces all stored records with an imported backup. The current
        /// adapter baseline is dropped so the next sample starts a fresh session
        /// from the adapter's live counters instead of charging old bytes.
        /// </summary>
        public bool ReplaceData(AppData imported, out string error)
        {
            error = null;
            if (imported == null)
            {
                error = "备份内容无效。";
                return false;
            }
            imported.Normalize();
            if (imported.Networks == null || imported.Networks.Count == 0)
            {
                error = "备份文件中没有可恢复的网络记录。";
                return false;
            }
            _data.Version = imported.Version;
            _data.Networks = imported.Networks;
            _data.Daily = imported.Daily;
            _data.Sessions = imported.Sessions;
            _data.Hourly = imported.Hourly;
            _data.Settings = imported.Settings ?? new AppSettings();
            _active = null;
            _downRate = 0;
            _upRate = 0;
            RebuildMaps();
            Dirty = true;
            return true;
        }

        /// <summary>
        /// Replaces the persisted settings. Rules whose scope, period, dates,
        /// threshold or warning line changed start a fresh notification cycle;
        /// rules that were merely renamed or enabled/disabled keep their state.
        /// </summary>
        public bool ApplySettings(AppSettings settings, out string error)
        {
            error = null;
            if (settings == null)
            {
                error = "设置内容无效。";
                return false;
            }
            AppSettings next = settings.Clone();
            next.Normalize();
            Dictionary<string, QuotaRule> oldById = new Dictionary<string, QuotaRule>(StringComparer.Ordinal);
            if (_data.Settings != null && _data.Settings.Rules != null)
            {
                foreach (QuotaRule old in _data.Settings.Rules)
                {
                    if (old != null && !string.IsNullOrEmpty(old.Id)) oldById[old.Id] = old;
                }
            }
            foreach (QuotaRule rule in next.Rules)
            {
                QuotaRule old;
                if (oldById.TryGetValue(rule.Id, out old) && SameRuleConfig(old, rule))
                {
                    rule.LastWarnPeriodKey = old.LastWarnPeriodKey ?? "";
                    rule.LastLimitPeriodKey = old.LastLimitPeriodKey ?? "";
                }
                else
                {
                    rule.LastWarnPeriodKey = "";
                    rule.LastLimitPeriodKey = "";
                }
            }
            _data.Settings = next;
            Dirty = true;
            return true;
        }

        private static bool SameRuleConfig(QuotaRule a, QuotaRule b)
        {
            if (a == null || b == null) return false;
            return string.Equals(a.NetworkKey ?? "*", b.NetworkKey ?? "*", StringComparison.Ordinal)
                && a.Period == b.Period
                && a.LimitBytes == b.LimitBytes
                && a.WarnPercent == b.WarnPercent
                && string.Equals(a.StartDate ?? "", b.StartDate ?? "", StringComparison.Ordinal)
                && string.Equals(a.EndDate ?? "", b.EndDate ?? "", StringComparison.Ordinal);
        }

        public void ApplySample(NetworkSample sample)
        {
            if (sample == null) return;

            if (!sample.IsConnected || string.IsNullOrEmpty(sample.NetworkKey))
            {
                EndActive(sample.TimestampUtc);
                _downRate = 0;
                _upRate = 0;
                return;
            }

            if (_active == null
                || !string.Equals(_active.NetworkKey, sample.NetworkKey, StringComparison.Ordinal)
                || !string.Equals(_active.AdapterId ?? "", sample.AdapterId ?? "", StringComparison.Ordinal))
            {
                EndActive(sample.TimestampUtc);
                BeginSession(sample);
                _downRate = 0;
                _upRate = 0;
                return;
            }

            if (!_active.HasBaseline)
            {
                _active.BaselineRx = sample.RxBytes;
                _active.BaselineTx = sample.TxBytes;
                _active.HasBaseline = true;
                _active.LastSampleUtc = sample.TimestampUtc;
                _downRate = 0;
                _upRate = 0;
                return;
            }

            long rx = sample.RxBytes - _active.BaselineRx;
            long tx = sample.TxBytes - _active.BaselineTx;

            // The adapter was reset or reconnected. The absolute counters are no
            // longer comparable with the old baseline, so discard this interval
            // and treat this reading as the new baseline. Never record negatives.
            if (rx < 0 || tx < 0)
            {
                _active.BaselineRx = sample.RxBytes;
                _active.BaselineTx = sample.TxBytes;
                _active.LastSampleUtc = sample.TimestampUtc;
                _downRate = 0;
                _upRate = 0;
                return;
            }

            long elapsed = sample.TimestampUtc - _active.LastSampleUtc;
            if (elapsed <= 0) elapsed = 1;
            _active.BaselineRx = sample.RxBytes;
            _active.BaselineTx = sample.TxBytes;
            _active.LastSampleUtc = sample.TimestampUtc;
            if (rx == 0 && tx == 0)
            {
                _downRate = 0;
                _upRate = 0;
                return;
            }

            _downRate = rx / elapsed;
            _upRate = tx / elapsed;

            AddUsage(sample, rx, tx);
        }

        /// <summary>
        /// Called after sleep/resume or any event that makes the stored baseline
        /// unreliable. The current connection stays alive, but the next reading
        /// becomes a fresh baseline and is not counted.
        /// </summary>
        public void ForgetBaseline()
        {
            if (_active != null) _active.HasBaseline = false;
            _downRate = 0;
            _upRate = 0;
        }

        public void Shutdown(long timestampUtc)
        {
            EndActive(timestampUtc);
            _downRate = 0;
            _upRate = 0;
        }

        public UsageSnapshot Snapshot(string today)
        {
            if (string.IsNullOrEmpty(today))
            {
                today = EpochTime.LocalDateString(DateTime.Now);
            }

            UsageSnapshot result = new UsageSnapshot();
            result.Today = today;
            result.IsConnected = _active != null;
            result.DownBytesPerSec = _downRate;
            result.UpBytesPerSec = _upRate;

            Dictionary<string, SessionAggregate> sessionStats = new Dictionary<string, SessionAggregate>(StringComparer.Ordinal);
            foreach (SessionRecord session in _data.Sessions)
            {
                if (session == null || string.IsNullOrEmpty(session.NetworkKey)) continue;
                SessionAggregate aggregate;
                if (!sessionStats.TryGetValue(session.NetworkKey, out aggregate))
                {
                    aggregate = new SessionAggregate();
                    sessionStats[session.NetworkKey] = aggregate;
                }
                aggregate.Count++;
                if (aggregate.Latest == null
                    || session.EndedUtc > aggregate.Latest.EndedUtc
                    || (session.EndedUtc == aggregate.Latest.EndedUtc && session.StartedUtc > aggregate.Latest.StartedUtc))
                {
                    aggregate.Latest = session;
                }
            }

            Dictionary<string, HashSet<string>> usageDays = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            foreach (DailyUsage day in _data.Daily)
            {
                if (day == null || day.RxBytes + day.TxBytes <= 0) continue;
                HashSet<string> dates;
                if (!usageDays.TryGetValue(day.NetworkKey, out dates))
                {
                    dates = new HashSet<string>(StringComparer.Ordinal);
                    usageDays[day.NetworkKey] = dates;
                }
                dates.Add(day.Date);
            }

            foreach (HourlyUsage hourly in _data.Hourly)
            {
                if (hourly == null || hourly.Hour < 0 || hourly.Hour > 23) continue;
                if (!string.Equals(hourly.Date, today, StringComparison.Ordinal)) continue;
                result.TodayHourlyRx[hourly.Hour] += hourly.RxBytes;
                result.TodayHourlyTx[hourly.Hour] += hourly.TxBytes;
            }

            if (_active != null)
            {
                result.CurrentKey = _active.NetworkKey;
                result.CurrentKind = _active.Kind;
                NetworkRecord current;
                if (_networks.TryGetValue(_active.NetworkKey, out current))
                {
                    result.CurrentName = EffectiveName(current);
                    result.CurrentRealName = current.DisplayName;
                    result.CurrentIsCustom = !string.IsNullOrEmpty(current.CustomName);
                }
                else
                {
                    result.CurrentName = _active.DisplayName;
                    result.CurrentRealName = _active.DisplayName;
                    result.CurrentIsCustom = false;
                }
                result.SessionStartedUtc = _active.StartedUtc;
                result.SessionRxBytes = _active.RxBytes;
                result.SessionTxBytes = _active.TxBytes;
            }

            foreach (NetworkRecord network in _data.Networks)
            {
                NetworkSummary summary = new NetworkSummary();
                summary.Key = network.Key;
                summary.DisplayName = EffectiveName(network);
                summary.RealName = network.DisplayName;
                summary.CustomName = network.CustomName ?? "";
                summary.IsCustom = !string.IsNullOrEmpty(network.CustomName);
                summary.Kind = network.Kind;
                summary.AdapterName = network.AdapterName ?? "";
                summary.TotalRxBytes = network.TotalRxBytes;
                summary.TotalTxBytes = network.TotalTxBytes;
                summary.LastSeenUtc = network.LastSeenUtc;
                DailyUsage daily;
                if (_daily.TryGetValue(DailyKey(network.Key, today), out daily))
                {
                    summary.TodayRxBytes = daily.RxBytes;
                    summary.TodayTxBytes = daily.TxBytes;
                }
                if (_active != null && string.Equals(_active.NetworkKey, network.Key, StringComparison.Ordinal))
                {
                    summary.IsCurrent = true;
                    summary.SessionRxBytes = _active.RxBytes;
                    summary.SessionTxBytes = _active.TxBytes;
                    summary.CurrentSessionDurationSeconds = Math.Max(0, _active.LastSampleUtc - _active.StartedUtc);
                    if (!string.IsNullOrEmpty(_active.AdapterName)) summary.AdapterName = _active.AdapterName;
                    summary.LastSeenUtc = Math.Max(summary.LastSeenUtc, _active.StartedUtc);
                }

                SessionAggregate aggregate;
                if (sessionStats.TryGetValue(network.Key, out aggregate))
                {
                    summary.HasSession = aggregate.Latest != null;
                    if (aggregate.Latest != null)
                    {
                        summary.LastSessionStartedUtc = aggregate.Latest.StartedUtc;
                        summary.LastSessionEndedUtc = aggregate.Latest.EndedUtc;
                        summary.LastDisconnectedUtc = aggregate.Latest.EndedUtc;
                        summary.LastSessionRxBytes = aggregate.Latest.RxBytes;
                        summary.LastSessionTxBytes = aggregate.Latest.TxBytes;
                        summary.LastSessionDurationSeconds = Math.Max(0, aggregate.Latest.EndedUtc - aggregate.Latest.StartedUtc);
                    }
                }
                bool activeHere = _active != null && string.Equals(_active.NetworkKey, network.Key, StringComparison.Ordinal);
                int finalizedSessions = aggregate == null ? 0 : aggregate.Count;
                summary.ConnectionCount = finalizedSessions + (activeHere ? 1 : 0);
                long totalBytes = summary.TotalRxBytes + summary.TotalTxBytes;
                if (summary.ConnectionCount <= 0 && totalBytes > 0) summary.ConnectionCount = 1;

                HashSet<string> dates;
                if (usageDays.TryGetValue(network.Key, out dates)) summary.UsageDays = dates.Count;
                if (summary.UsageDays <= 0 && totalBytes > 0) summary.UsageDays = 1;

                if (summary.ConnectionCount > 0) summary.AveragePerConnectionBytes = totalBytes / summary.ConnectionCount;
                if (summary.UsageDays > 0) summary.AveragePerDayBytes = totalBytes / summary.UsageDays;
                result.Networks.Add(summary);
            }

            result.Networks.Sort(delegate(NetworkSummary a, NetworkSummary b)
            {
                if (a.IsCurrent != b.IsCurrent) return a.IsCurrent ? -1 : 1;
                long totalA = a.TotalRxBytes + a.TotalTxBytes;
                long totalB = b.TotalRxBytes + b.TotalTxBytes;
                if (totalA != totalB) return totalB.CompareTo(totalA);
                return string.Compare(a.DisplayName, b.DisplayName, StringComparison.Ordinal);
            });
            return result;
        }

        public NetworkRecord FindNetwork(string key)
        {
            NetworkRecord record;
            return key != null && _networks.TryGetValue(key, out record) ? record : null;
        }

        public static string EffectiveName(NetworkRecord network)
        {
            if (network == null) return "";
            if (!string.IsNullOrEmpty(network.CustomName)) return network.CustomName;
            return string.IsNullOrEmpty(network.DisplayName) ? (network.Key ?? "") : network.DisplayName;
        }

        /// <summary>
        /// Sets or clears a network's custom alias. Whitespace is collapsed; an
        /// alias equal to the real name clears the alias. Returns false only when
        /// the network does not exist.
        /// </summary>
        public bool SetCustomName(string key, string customName)
        {
            NetworkRecord network;
            if (string.IsNullOrEmpty(key) || !_networks.TryGetValue(key, out network)) return false;
            string normalized = NormalizeCustomName(customName);
            if (string.Equals(normalized, network.DisplayName ?? "", StringComparison.Ordinal)) normalized = "";
            if (string.Equals(network.CustomName ?? "", normalized, StringComparison.Ordinal)) return true;
            network.CustomName = normalized;
            Dirty = true;
            return true;
        }

        /// <summary>
        /// Removes a non-active network and all of its daily, hourly and session
        /// history. The network currently being metered is protected.
        /// </summary>
        public bool DeleteNetwork(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            if (_active != null && string.Equals(_active.NetworkKey, key, StringComparison.Ordinal)) return false;
            NetworkRecord existing;
            if (!_networks.TryGetValue(key, out existing)) return false;
            _data.Networks.Remove(existing);
            _data.Daily.RemoveAll(delegate(DailyUsage d) { return string.Equals(d.NetworkKey, key, StringComparison.Ordinal); });
            _data.Sessions.RemoveAll(delegate(SessionRecord s) { return string.Equals(s.NetworkKey, key, StringComparison.Ordinal); });
            _data.Hourly.RemoveAll(delegate(HourlyUsage h) { return string.Equals(h.NetworkKey, key, StringComparison.Ordinal); });
            if (_data.Settings != null && _data.Settings.Rules != null)
            {
                _data.Settings.Rules.RemoveAll(delegate(QuotaRule r) { return r != null && string.Equals(r.NetworkKey, key, StringComparison.Ordinal); });
            }
            RebuildMaps();
            Dirty = true;
            return true;
        }

        private static string NormalizeCustomName(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            StringBuilder builder = new StringBuilder(value.Length);
            bool pendingSpace = false;
            for (int i = 0; i < value.Length; i++)
            {
                char ch = value[i];
                if (char.IsWhiteSpace(ch))
                {
                    if (builder.Length > 0) pendingSpace = true;
                    continue;
                }
                if (pendingSpace)
                {
                    builder.Append(' ');
                    pendingSpace = false;
                }
                builder.Append(ch);
            }
            return builder.ToString();
        }

        private void BeginSession(NetworkSample sample)
        {
            MigrateLegacyWifiKey(sample);
            NetworkRecord network = EnsureNetwork(sample);
            ActiveSession session = new ActiveSession();
            session.NetworkKey = sample.NetworkKey;
            session.DisplayName = network.DisplayName;
            session.Kind = network.Kind;
            session.AdapterId = sample.AdapterId ?? "";
            session.AdapterName = sample.AdapterName ?? "";
            session.StartedUtc = sample.TimestampUtc;
            session.BaselineRx = sample.RxBytes;
            session.BaselineTx = sample.TxBytes;
            session.HasBaseline = true;
            session.LastSampleUtc = sample.TimestampUtc;
            _active = session;
            network.LastSeenUtc = Math.Max(network.LastSeenUtc, sample.TimestampUtc);
            if (!string.IsNullOrEmpty(sample.AdapterName)) network.AdapterName = sample.AdapterName;
            Dirty = true;
        }

        /// <summary>
        /// Earlier versions merged every access point sharing an SSID under
        /// "wifi:&lt;ssid&gt;". When the first sample carrying a BSSID arrives we
        /// move that legacy bucket (including custom alias, daily/hourly/session
        /// history and scoped quota rules) onto "wifi:&lt;ssid&gt;@&lt;bssid&gt;".
        /// If a BSSID-specific bucket already exists the legacy bucket is left
        /// untouched as historical data.
        /// </summary>
        private void MigrateLegacyWifiKey(NetworkSample sample)
        {
            if (sample == null || string.IsNullOrEmpty(sample.NetworkKey)) return;
            if (!string.Equals(sample.Kind, NetworkKinds.Wifi, StringComparison.Ordinal)) return;
            string ssid, bssid;
            if (!NetworkKeys.TryParseWifiKey(sample.NetworkKey, out ssid, out bssid)) return;
            if (string.IsNullOrEmpty(bssid)) return;
            if (_networks.ContainsKey(sample.NetworkKey)) return;

            string legacyKey = NetworkKeys.ComposeWifi(ssid, "");
            NetworkRecord legacy;
            if (!_networks.TryGetValue(legacyKey, out legacy)) return;

            string newKey = sample.NetworkKey;
            legacy.Key = newKey;
            foreach (DailyUsage daily in _data.Daily)
            {
                if (daily != null && string.Equals(daily.NetworkKey, legacyKey, StringComparison.Ordinal))
                    daily.NetworkKey = newKey;
            }
            foreach (SessionRecord session in _data.Sessions)
            {
                if (session != null && string.Equals(session.NetworkKey, legacyKey, StringComparison.Ordinal))
                    session.NetworkKey = newKey;
            }
            foreach (HourlyUsage hourly in _data.Hourly)
            {
                if (hourly != null && string.Equals(hourly.NetworkKey, legacyKey, StringComparison.Ordinal))
                    hourly.NetworkKey = newKey;
            }
            if (_data.Settings != null && _data.Settings.Rules != null)
            {
                foreach (QuotaRule rule in _data.Settings.Rules)
                {
                    if (rule != null && string.Equals(rule.NetworkKey, legacyKey, StringComparison.Ordinal))
                        rule.NetworkKey = newKey;
                }
            }
            RebuildMaps();
            Dirty = true;
        }

        private void AddUsage(NetworkSample sample, long rx, long tx)
        {
            if (_active == null) return;
            NetworkRecord network;
            if (!_networks.TryGetValue(_active.NetworkKey, out network))
            {
                network = EnsureNetwork(sample);
            }
            _active.RxBytes += rx;
            _active.TxBytes += tx;
            network.TotalRxBytes += rx;
            network.TotalTxBytes += tx;
            network.LastSeenUtc = Math.Max(network.LastSeenUtc, sample.TimestampUtc);

            string date = string.IsNullOrEmpty(sample.LocalDate)
                ? EpochTime.LocalDateString(EpochTime.ToLocalTime(sample.TimestampUtc))
                : sample.LocalDate;
            DailyUsage daily = GetOrCreateDaily(_active.NetworkKey, date);
            daily.RxBytes += rx;
            daily.TxBytes += tx;

            int hour = EpochTime.ToLocalTime(sample.TimestampUtc).Hour;
            HourlyUsage hourly = GetOrCreateHourly(_active.NetworkKey, date, hour);
            hourly.RxBytes += rx;
            hourly.TxBytes += tx;
            Dirty = true;
        }

        private void EndActive(long timestampUtc)
        {
            if (_active == null) return;
            if (_active.RxBytes > 0 || _active.TxBytes > 0)
            {
                SessionRecord record = new SessionRecord();
                record.NetworkKey = _active.NetworkKey;
                record.StartedUtc = _active.StartedUtc;
                record.EndedUtc = Math.Max(timestampUtc, _active.StartedUtc);
                record.RxBytes = _active.RxBytes;
                record.TxBytes = _active.TxBytes;
                _data.Sessions.Add(record);
                if (_data.Sessions.Count > MaxSessions)
                {
                    _data.Sessions.RemoveRange(0, _data.Sessions.Count - MaxSessions);
                }
            }
            NetworkRecord network;
            if (_networks.TryGetValue(_active.NetworkKey, out network))
            {
                network.LastSeenUtc = Math.Max(network.LastSeenUtc, timestampUtc);
            }
            _active = null;
            Dirty = true;
        }

        private NetworkRecord EnsureNetwork(NetworkSample sample)
        {
            NetworkRecord network;
            if (!_networks.TryGetValue(sample.NetworkKey, out network))
            {
                network = new NetworkRecord();
                network.Key = sample.NetworkKey;
                network.DisplayName = string.IsNullOrEmpty(sample.DisplayName) ? sample.NetworkKey : sample.DisplayName;
                network.CustomName = "";
                network.Kind = string.IsNullOrEmpty(sample.Kind) ? NetworkKinds.Other : sample.Kind;
                network.AdapterName = sample.AdapterName ?? "";
                network.FirstSeenUtc = sample.TimestampUtc;
                network.LastSeenUtc = sample.TimestampUtc;
                _data.Networks.Add(network);
                _networks[sample.NetworkKey] = network;
            }
            else
            {
                if (!string.IsNullOrEmpty(sample.DisplayName) && network.DisplayName != sample.DisplayName)
                {
                    network.DisplayName = sample.DisplayName;
                }
                if (!string.IsNullOrEmpty(sample.Kind) && network.Kind != sample.Kind)
                {
                    network.Kind = sample.Kind;
                }
                if (!string.IsNullOrEmpty(sample.AdapterName) && network.AdapterName != sample.AdapterName)
                {
                    network.AdapterName = sample.AdapterName;
                }
            }
            return network;
        }

        private DailyUsage GetOrCreateDaily(string networkKey, string date)
        {
            string key = DailyKey(networkKey, date);
            DailyUsage daily;
            if (!_daily.TryGetValue(key, out daily))
            {
                daily = new DailyUsage();
                daily.NetworkKey = networkKey;
                daily.Date = date;
                _daily[key] = daily;
                _data.Daily.Add(daily);
            }
            return daily;
        }

        private static string DailyKey(string networkKey, string date)
        {
            return networkKey + "\n" + date;
        }

        private HourlyUsage GetOrCreateHourly(string networkKey, string date, int hour)
        {
            string key = HourlyKey(networkKey, date, hour);
            HourlyUsage hourly;
            if (!_hourly.TryGetValue(key, out hourly))
            {
                hourly = new HourlyUsage();
                hourly.NetworkKey = networkKey;
                hourly.Date = date;
                hourly.Hour = hour;
                _hourly[key] = hourly;
                _data.Hourly.Add(hourly);
            }
            return hourly;
        }

        private static string HourlyKey(string networkKey, string date, int hour)
        {
            return networkKey + "\n" + date + "\n" + hour.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        private void RebuildMaps()
        {
            _networks.Clear();
            List<NetworkRecord> uniqueNetworks = new List<NetworkRecord>();
            foreach (NetworkRecord network in _data.Networks)
            {
                NetworkRecord existing;
                if (_networks.TryGetValue(network.Key, out existing))
                {
                    existing.TotalRxBytes += network.TotalRxBytes;
                    existing.TotalTxBytes += network.TotalTxBytes;
                    existing.FirstSeenUtc = MinNonZero(existing.FirstSeenUtc, network.FirstSeenUtc);
                    existing.LastSeenUtc = Math.Max(existing.LastSeenUtc, network.LastSeenUtc);
                }
                else
                {
                    _networks[network.Key] = network;
                    uniqueNetworks.Add(network);
                }
            }
            _data.Networks = uniqueNetworks;

            _daily.Clear();
            List<DailyUsage> uniqueDaily = new List<DailyUsage>();
            foreach (DailyUsage daily in _data.Daily)
            {
                string key = DailyKey(daily.NetworkKey, daily.Date);
                DailyUsage existing;
                if (_daily.TryGetValue(key, out existing))
                {
                    existing.RxBytes += daily.RxBytes;
                    existing.TxBytes += daily.TxBytes;
                }
                else
                {
                    _daily[key] = daily;
                    uniqueDaily.Add(daily);
                }
            }
            _data.Daily = uniqueDaily;

            _hourly.Clear();
            List<HourlyUsage> uniqueHourly = new List<HourlyUsage>();
            foreach (HourlyUsage hourly in _data.Hourly)
            {
                if (hourly == null || string.IsNullOrEmpty(hourly.NetworkKey) || string.IsNullOrEmpty(hourly.Date) || hourly.Hour < 0 || hourly.Hour > 23) continue;
                string key = HourlyKey(hourly.NetworkKey, hourly.Date, hourly.Hour);
                HourlyUsage existing;
                if (_hourly.TryGetValue(key, out existing))
                {
                    existing.RxBytes += hourly.RxBytes;
                    existing.TxBytes += hourly.TxBytes;
                }
                else
                {
                    _hourly[key] = hourly;
                    uniqueHourly.Add(hourly);
                }
            }
            _data.Hourly = uniqueHourly;
        }

        private static long MinNonZero(long a, long b)
        {
            if (a <= 0) return b;
            if (b <= 0) return a;
            return Math.Min(a, b);
        }
    }
}
