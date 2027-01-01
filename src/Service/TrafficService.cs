using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.NetworkInformation;
using System.Text;
using System.Threading;
using NetTraffic.Core;
using NetTraffic.Platform;

namespace NetTraffic.Service
{
    /// <summary>
    /// Owns the sampling thread, the accounting tracker and persistence.
    /// UI code only reads immutable snapshots from here.
    /// </summary>
    public sealed class TrafficService : IDisposable
    {
        private readonly object _gate = new object();
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private readonly NetworkSampler _sampler = new NetworkSampler();
        private readonly UsageTracker _tracker;
        private readonly string _dataPath;
        private readonly string _executablePath;
        private readonly string _autoStartArguments;
        private Thread _worker;
        private volatile bool _stopping;
        private volatile bool _disposed;
        private UsageSnapshot _snapshot;
        private string _warning;
        private string _error;
        private string _saveError;
        private string _startupMessage;
        private readonly List<QuotaAlert> _pendingAlerts = new List<QuotaAlert>();

        public TrafficService(string dataPath, string executablePath, string autoStartArguments)
        {
            _dataPath = dataPath;
            _executablePath = executablePath;
            _autoStartArguments = autoStartArguments ?? "";

            string loadWarning;
            AppData data = AppDataStore.Load(dataPath, out loadWarning);
            _tracker = new UsageTracker(data);
            _warning = loadWarning;
            _snapshot = _tracker.Snapshot(EpochTime.LocalDateString(DateTime.Now));

            NetworkChange.NetworkAvailabilityChanged += OnNetworkChanged;
            NetworkChange.NetworkAddressChanged += OnNetworkChanged;
        }

        public void Start()
        {
            if (_worker != null) return;
            _worker = new Thread(WorkerLoop);
            _worker.IsBackground = true;
            _worker.Name = "TrafficSampler";
            _worker.Start();
        }

        public void Wake()
        {
            _wake.Set();
        }

        public UsageSnapshot GetSnapshot()
        {
            lock (_gate)
            {
                return _snapshot;
            }
        }

        public string GetNotices()
        {
            lock (_gate)
            {
                StringBuilder builder = new StringBuilder();
                if (!string.IsNullOrEmpty(_error)) builder.AppendLine("采样异常：" + _error);
                if (!string.IsNullOrEmpty(_saveError)) builder.AppendLine(_saveError);
                if (!string.IsNullOrEmpty(_warning)) builder.AppendLine(_warning);
                if (!string.IsNullOrEmpty(_startupMessage)) builder.AppendLine(_startupMessage);
                return builder.ToString().Trim();
            }
        }

        public string ExecutablePath
        {
            get { return _executablePath; }
        }

        public string DataPath
        {
            get { return _dataPath; }
        }

        public string LastAutoStartMessage
        {
            get
            {
                lock (_gate)
                {
                    return _startupMessage ?? "";
                }
            }
        }

        public bool IsAutoStartEnabled()
        {
            try
            {
                return AutoStart.IsEnabled(_executablePath, _autoStartArguments);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// First-run default: register auto-start once. Later launches never
        /// override a user who turned it off.
        /// </summary>
        public void ApplyDefaultAutoStart()
        {
            try
            {
                if (AutoStart.EnsureDefaultEnabled(_executablePath, _autoStartArguments))
                {
                    lock (_gate)
                    {
                        _startupMessage = "已默认开启开机自动启动";
                        _snapshot = _tracker.Snapshot(EpochTime.LocalDateString(DateTime.Now));
                    }
                }
            }
            catch (Exception ex)
            {
                lock (_gate)
                {
                    _startupMessage = "默认开启开机自动启动失败：" + ex.Message;
                    _snapshot = _tracker.Snapshot(EpochTime.LocalDateString(DateTime.Now));
                }
            }
        }

        public bool SetAutoStart(bool enabled)
        {
            try
            {
                AutoStart.SetEnabled(_executablePath, _autoStartArguments, enabled);
                lock (_gate)
                {
                    _startupMessage = enabled ? "已开启开机自动启动" : "已关闭开机自动启动";
                    _snapshot = _tracker.Snapshot(EpochTime.LocalDateString(DateTime.Now));
                }
                return true;
            }
            catch (Exception ex)
            {
                lock (_gate)
                {
                    _startupMessage = "开机自动启动设置失败：" + ex.Message;
                    _snapshot = _tracker.Snapshot(EpochTime.LocalDateString(DateTime.Now));
                }
                return false;
            }
        }

        public AppSettings GetSettings()
        {
            lock (_gate)
            {
                return _tracker.Data.Settings.Clone();
            }
        }

        /// <summary>Usage of one quota rule for its current period, for UI display.</summary>
        public bool GetQuotaUsage(QuotaRule rule, DateTime localNow, out long usedBytes, out string periodLabel)
        {
            usedBytes = 0;
            periodLabel = "";
            lock (_gate)
            {
                string startDate;
                string endDate;
                string periodKey;
                int billingDay = _tracker.Data.Settings == null ? 1 : _tracker.Data.Settings.BillingDay;
                if (rule == null || !QuotaEvaluator.TryGetPeriod(rule, localNow, billingDay, out startDate, out endDate, out periodKey, out periodLabel))
                {
                    return false;
                }
                usedBytes = QuotaEvaluator.ComputeUsage(_tracker.Data, rule.NetworkKey, startDate, endDate);
                return true;
            }
        }

        public bool TryProjectQuota(QuotaRule rule, DateTime localNow, out long usedBytes, out long projectedBytes, out string periodLabel)
        {
            lock (_gate)
            {
                return QuotaEvaluator.TryProjectUsage(_tracker.Data, rule, localNow, out usedBytes, out projectedBytes, out periodLabel);
            }
        }

        public List<SessionRecord> GetSessions(string networkKey)
        {
            List<SessionRecord> result = new List<SessionRecord>();
            lock (_gate)
            {
                foreach (SessionRecord s in _tracker.Data.Sessions)
                {
                    if (s == null) continue;
                    if (!string.IsNullOrEmpty(networkKey) && !string.Equals(s.NetworkKey, networkKey, StringComparison.Ordinal)) continue;
                    SessionRecord copy = new SessionRecord();
                    copy.NetworkKey = s.NetworkKey;
                    copy.StartedUtc = s.StartedUtc;
                    copy.EndedUtc = s.EndedUtc;
                    copy.RxBytes = s.RxBytes;
                    copy.TxBytes = s.TxBytes;
                    result.Add(copy);
                }
            }
            result.Sort(delegate(SessionRecord a, SessionRecord b) { return b.StartedUtc.CompareTo(a.StartedUtc); });
            return result;
        }

        /// <summary>
        /// Persists settings and quota rules. Returns false and fills error when
        /// validation or the disk write fails.
        /// </summary>
        public bool SaveSettings(AppSettings settings, out string error)
        {
            error = null;
            lock (_gate)
            {
                if (!_tracker.ApplySettings(settings, out error)) return false;
                _pendingAlerts.Clear();
                _snapshot = _tracker.Snapshot(EpochTime.LocalDateString(DateTime.Now));
                SaveLocked();
                if (!string.IsNullOrEmpty(_saveError))
                {
                    error = _saveError;
                    return false;
                }
                return true;
            }
        }

        public List<QuotaAlert> DrainQuotaAlerts()
        {
            lock (_gate)
            {
                List<QuotaAlert> copy = new List<QuotaAlert>(_pendingAlerts);
                _pendingAlerts.Clear();
                return copy;
            }
        }

        /// <summary>
        /// Called by the UI after a quota alert has been delivered, so the
        /// once-per-period marker is only persisted for alerts the user saw.
        /// </summary>
        public void AcknowledgeQuotaAlerts(List<QuotaAlert> alerts)
        {
            if (alerts == null || alerts.Count == 0) return;
            lock (_gate)
            {
                if (_tracker.Data.Settings == null || _tracker.Data.Settings.Rules == null) return;
                bool changed = false;
                foreach (QuotaAlert alert in alerts)
                {
                    if (alert == null) continue;
                    foreach (QuotaRule rule in _tracker.Data.Settings.Rules)
                    {
                        if (rule != null && string.Equals(rule.Id, alert.RuleId, StringComparison.Ordinal))
                        {
                            QuotaEvaluator.MarkNotified(rule, alert);
                            changed = true;
                            break;
                        }
                    }
                }
                if (changed)
                {
                    _tracker.MarkDirty();
                    SaveLocked();
                }
            }
        }

        public bool ExportBackup(string targetPath, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(targetPath))
            {
                error = "未指定备份文件路径。";
                return false;
            }
            lock (_gate)
            {
                try
                {
                    AppDataStore.Save(_dataPath, _tracker.Data);
                    _tracker.ClearDirty();
                    _saveError = null;
                    string directory = Path.GetDirectoryName(Path.GetFullPath(targetPath));
                    if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                    File.Copy(_dataPath, targetPath, true);
                    return true;
                }
                catch (Exception ex)
                {
                    error = "备份失败：" + ex.Message;
                    return false;
                }
            }
        }

        public bool ExportCsv(string targetPath, out string error)
        {
            return ExportCsv(targetPath, out error, null, null);
        }

        public bool ExportCsv(string targetPath, out string error, DateTime? fromDate, DateTime? toDate)
        {
            error = null;
            if (string.IsNullOrEmpty(targetPath))
            {
                error = "未指定导出文件路径。";
                return false;
            }
            lock (_gate)
            {
                try
                {
                    SaveLocked();
                    if (!string.IsNullOrEmpty(_saveError))
                    {
                        error = _saveError;
                        return false;
                    }
                    Dictionary<string, NetworkRecord> byKey = new Dictionary<string, NetworkRecord>(StringComparer.Ordinal);
                    foreach (NetworkRecord network in _tracker.Data.Networks)
                    {
                        if (network != null && !string.IsNullOrEmpty(network.Key)) byKey[network.Key] = network;
                    }
                    List<DailyUsage> rows = new List<DailyUsage>();
                    foreach (DailyUsage daily in _tracker.Data.Daily)
                    {
                        if (daily == null) continue;
                        DateTime day;
                        if (!DateTime.TryParseExact(daily.Date ?? "", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out day)) continue;
                        if (fromDate.HasValue && day.Date < fromDate.Value.Date) continue;
                        if (toDate.HasValue && day.Date > toDate.Value.Date) continue;
                        rows.Add(daily);
                    }
                    rows.Sort(delegate(DailyUsage a, DailyUsage b)
                    {
                        int byDate = string.CompareOrdinal(a.Date ?? "", b.Date ?? "");
                        if (byDate != 0) return byDate;
                        return string.CompareOrdinal(a.NetworkKey ?? "", b.NetworkKey ?? "");
                    });
                    StringBuilder csv = new StringBuilder();
                    csv.Append("日期,网络,类型,接收字节,发送字节,合计字节\r\n");
                    foreach (DailyUsage daily in rows)
                    {
                        NetworkRecord network;
                        string name = byKey.TryGetValue(daily.NetworkKey ?? "", out network)
                            ? UsageTracker.EffectiveName(network)
                            : (daily.NetworkKey ?? "");
                        string kind = network == null ? "其他" : KindLabel(network.Kind);
                        long rx = Math.Max(0, daily.RxBytes);
                        long tx = Math.Max(0, daily.TxBytes);
                        csv.Append(CsvCell(daily.Date ?? "")).Append(',')
                            .Append(CsvCell(name)).Append(',')
                            .Append(CsvCell(kind)).Append(',')
                            .Append(rx.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(',')
                            .Append(tx.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(',')
                            .Append((rx + tx).ToString(System.Globalization.CultureInfo.InvariantCulture)).Append("\r\n");
                    }
                    string directory = Path.GetDirectoryName(Path.GetFullPath(targetPath));
                    if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                    File.WriteAllText(targetPath, csv.ToString(), new UTF8Encoding(true));
                    return true;
                }
                catch (Exception ex)
                {
                    error = "导出 CSV 失败：" + ex.Message;
                    return false;
                }
            }
        }

        public bool ImportBackup(string sourcePath, out string error)
        {
            error = null;
            AppData imported;
            if (!AppDataStore.TryImport(sourcePath, out imported, out error)) return false;
            lock (_gate)
            {
                if (!_tracker.ReplaceData(imported, out error)) return false;
                _pendingAlerts.Clear();
                _snapshot = _tracker.Snapshot(EpochTime.LocalDateString(DateTime.Now));
                SaveLocked();
                if (!string.IsNullOrEmpty(_saveError))
                {
                    error = _saveError;
                    return false;
                }
                return true;
            }
        }

        private static string KindLabel(string kind)
        {
            if (string.Equals(kind, NetworkKinds.Wifi, StringComparison.Ordinal)) return "Wi-Fi";
            if (string.Equals(kind, NetworkKinds.Ethernet, StringComparison.Ordinal)) return "有线";
            return "其他";
        }

        private static string CsvCell(string value)
        {
            value = value ?? "";
            if (value.IndexOfAny(new char[] { ',', '"', '\r', '\n' }) < 0) return value;
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        /// <summary>
        /// Sets or clears the user-facing alias of one network and saves
        /// immediately. The real (Windows-reported) name is never changed.
        /// </summary>
        public bool SetCustomName(string key, string customName)
        {
            lock (_gate)
            {
                bool updated = _tracker.SetCustomName(key, customName);
                if (updated)
                {
                    _snapshot = _tracker.Snapshot(EpochTime.LocalDateString(DateTime.Now));
                    SaveLocked();
                }
                return updated;
            }
        }

        /// <summary>
        /// Deletes a non-active network together with all of its history. The
        /// network currently being metered is protected by the tracker.
        /// </summary>
        public bool DeleteNetwork(string key)
        {
            lock (_gate)
            {
                bool removed = _tracker.DeleteNetwork(key);
                if (removed)
                {
                    _snapshot = _tracker.Snapshot(EpochTime.LocalDateString(DateTime.Now));
                    SaveLocked();
                }
                return removed;
            }
        }

        public void Stop()
        {
            if (_disposed) return;
            _stopping = true;
            _wake.Set();
            Thread worker = _worker;
            if (worker != null && worker.IsAlive && worker != Thread.CurrentThread)
            {
                worker.Join(4000);
            }
            lock (_gate)
            {
                _tracker.Shutdown(EpochTime.ToUnixSeconds(DateTime.Now));
                _snapshot = _tracker.Snapshot(EpochTime.LocalDateString(DateTime.Now));
                SaveLocked();
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            Stop();
            _disposed = true;
            NetworkChange.NetworkAvailabilityChanged -= OnNetworkChanged;
            NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
            _wake.Close();
        }

        private void OnNetworkChanged(object sender, EventArgs e)
        {
            // The adapter can switch networks while staying "up". A route or
            // address change is the earliest hint to sample immediately instead of
            // waiting for the next timer tick.
            if (!_stopping) _wake.Set();
        }

        private void WorkerLoop()
        {
            while (!_stopping)
            {
                try
                {
                    Tick();
                }
                catch (Exception ex)
                {
                    lock (_gate)
                    {
                        _error = "采样线程异常：" + ex.Message;
                        _snapshot = _tracker.Snapshot(EpochTime.LocalDateString(DateTime.Now));
                    }
                }
                if (_stopping) break;
                _wake.WaitOne(1000);
            }
        }

        private void Tick()
        {
            NetworkSample sample;
            try
            {
                sample = _sampler.GetSample();
            }
            catch (Exception ex)
            {
                lock (_gate)
                {
                    _error = "读取网卡失败：" + ex.Message;
                    _snapshot = _tracker.Snapshot(EpochTime.LocalDateString(DateTime.Now));
                }
                return;
            }

            bool needSave = false;
            lock (_gate)
            {
                if (sample == null)
                {
                    _error = _sampler.LastError ?? "无法读取网卡流量计数。";
                }
                else
                {
                    _error = null;
                    _tracker.ApplySample(sample);
                    needSave = _tracker.Dirty;
                }
                _snapshot = _tracker.Snapshot(EpochTime.LocalDateString(DateTime.Now));
                if (needSave)
                {
                    SaveLocked();
                }
                EnqueueQuotaAlertsLocked(DateTime.Now);
            }
        }

        private void EnqueueQuotaAlertsLocked(DateTime localNow)
        {
            List<QuotaAlert> alerts = QuotaEvaluator.Evaluate(_tracker.Data, localNow);
            foreach (QuotaAlert alert in alerts)
            {
                bool exists = false;
                foreach (QuotaAlert pending in _pendingAlerts)
                {
                    if (pending != null && pending.RuleId == alert.RuleId
                        && pending.PeriodKey == alert.PeriodKey && pending.IsLimit == alert.IsLimit)
                    {
                        exists = true;
                        break;
                    }
                }
                if (!exists) _pendingAlerts.Add(alert);
            }
        }

        private void SaveLocked()
        {
            if (!_tracker.Dirty)
            {
                return;
            }
            try
            {
                AppDataStore.Save(_dataPath, _tracker.Data);
                _tracker.ClearDirty();
                _saveError = null;
            }
            catch (Exception ex)
            {
                _saveError = "保存数据失败（将在下次更新时重试）：" + ex.Message;
            }
        }
    }
}
