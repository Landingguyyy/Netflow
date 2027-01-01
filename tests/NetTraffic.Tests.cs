using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NetTraffic.Core;

namespace NetTraffic.Tests
{
    internal static class Program
    {
        private static int _passed;
        private static int _failed;

        private static int Main(string[] args)
        {
            Run("first sample creates session but adds no traffic", TestFirstSampleBaseline);
            Run("delta adds to session, network and daily totals", TestDeltaAccumulation);
            Run("disconnect finalizes session", TestDisconnectFinalizes);
            Run("forget baseline skips exactly one interval", TestForgetBaseline);
            Run("midnight rolls over daily buckets", TestDailyRollover);
            Run("network switch closes and opens sessions", TestNetworkSwitch);
            Run("negative counter delta is discarded and rebaselined", TestCounterReset);
            Run("same SSID on a different adapter starts new session", TestAdapterChange);
            Run("one-sided counter change is still recorded", TestOneSidedDelta);
            Run("snapshot puts current network first then sorts by total", TestSnapshotOrder);
            Run("loaded duplicates and bad rows are normalized", TestNormalizeAndMerge);
            Run("byte formatting uses binary units", TestByteFormatter);
            Run("save and load round trip", TestPersistenceRoundTrip);
            Run("corrupt main data is quarantined and backup recovered", TestCorruptRecovery);
            Run("corrupt main and backup starts clean with warning", TestTotalCorruption);
            Run("empty local date falls back to timestamp date", TestEmptyLocalDate);
            Run("session stats and averages are aggregated per network", TestSessionStatsAndAverages);
            Run("custom name normalizes, persists and restores real name", TestCustomNamePersists);
            Run("delete network removes history and protects active network", TestDeleteNetwork);
            Run("quota rule warns once then alerts on limit and resets next day", TestQuotaDailyAlerts);
            Run("quota periods, custom range and scoped usage", TestQuotaPeriodsAndUsage);
        Run("quiet hours suppress without consuming alerts", TestQuotaQuietHours);
        Run("settings persist with data and changed rules reset alerts", TestSettingsPersistence);
        Run("billing day cycles and usage forecast", TestBillingDayAndForecast);
        Run("backup import validates and replaces tracker data", TestBackupImport);
            Run("BSSID keys normalise and keep duplicate SSIDs separate", TestBssidKeys);
            Run("legacy SSID bucket migrates to the BSSID key", TestLegacySsidMigration);
            Run("tray tooltip summarizes current speeds and fits length limit", TestTrayTooltip);
            Run("tray tooltip handles long names and offline state", TestTrayTooltipEdgeCases);
            Run("tray menu summary shows network, speed, session and today", TestTrayMenuSummary);

            Console.WriteLine();
            Console.WriteLine("Passed: " + _passed + ", Failed: " + _failed);
            return _failed == 0 ? 0 : 1;
        }

        private static void Run(string name, Action test)
        {
            try
            {
                test();
                _passed++;
                Console.WriteLine("[PASS] " + name);
            }
            catch (Exception ex)
            {
                _failed++;
                Console.WriteLine("[FAIL] " + name);
                Console.WriteLine("       " + ex);
            }
        }

        private static void TestFirstSampleBaseline()
        {
            UsageTracker tracker = new UsageTracker(new AppData());
            tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 1000, 2000, 100, "2027-01-01"));
            UsageSnapshot snapshot = tracker.Snapshot("2027-01-01");
            AssertTrue(snapshot.IsConnected, "should be connected");
            AssertEqual("wifi:A", snapshot.CurrentKey, "current key");
            AssertEqual("A", snapshot.CurrentName, "current name");
            AssertEqual(1, snapshot.Networks.Count, "network count");
            AssertEqual(0L, snapshot.Networks[0].TotalRxBytes, "first sample must not be counted");
            AssertEqual(0L, snapshot.Networks[0].TotalTxBytes, "first sample must not be counted");
            AssertEqual(0L, snapshot.SessionRxBytes, "session starts at zero");
            AssertEqual(0, tracker.Data.Sessions.Count, "session is still active");
            AssertEqual(0, tracker.Data.Daily.Count, "no daily row before traffic");
            AssertTrue(tracker.Dirty, "new network/session should be persisted");
        }

        private static void TestDeltaAccumulation()
        {
            UsageTracker tracker = new UsageTracker(new AppData());
            tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 1000, 2000, 100, "2027-01-01"));
            tracker.ClearDirty();
            tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 1500, 2600, 101, "2027-01-01"));
            UsageSnapshot snapshot = tracker.Snapshot("2027-01-01");
            AssertEqual(500L, snapshot.SessionRxBytes, "session rx");
            AssertEqual(600L, snapshot.SessionTxBytes, "session tx");
            AssertEqual(500L, snapshot.Networks[0].TodayRxBytes, "today rx");
            AssertEqual(600L, snapshot.Networks[0].TodayTxBytes, "today tx");
            AssertEqual(500L, snapshot.Networks[0].TotalRxBytes, "total rx");
            AssertEqual(500L, tracker.Data.Daily[0].RxBytes, "daily rx");
            AssertEqual(1, tracker.Data.Daily.Count, "one daily bucket");
            AssertTrue(tracker.Dirty, "delta marks dirty");
            tracker.ClearDirty();
            tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 1500, 2600, 102, "2027-01-01"));
            AssertEqual(500L, tracker.Snapshot("2027-01-01").SessionRxBytes, "no change adds nothing");
            AssertTrue(!tracker.Dirty, "zero delta does not dirty the data");
        }

        private static void TestDisconnectFinalizes()
        {
            UsageTracker tracker = new UsageTracker(new AppData());
            tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 1000, 2000, 100, "2027-01-01"));
            tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 1100, 2250, 120, "2027-01-01"));
            tracker.ApplySample(NetworkSample.Disconnected(130, "2027-01-01"));
            UsageSnapshot snapshot = tracker.Snapshot("2027-01-01");
            AssertTrue(!snapshot.IsConnected, "disconnected snapshot");
            AssertEqual(100L, snapshot.Networks[0].TotalRxBytes, "total rx stays");
            AssertEqual(250L, snapshot.Networks[0].TotalTxBytes, "total tx stays");
            AssertEqual(1, tracker.Data.Sessions.Count, "one finalized session");
            SessionRecord session = tracker.Data.Sessions[0];
            AssertEqual(100L, session.StartedUtc, "session start");
            AssertEqual(130L, session.EndedUtc, "session end");
            AssertEqual(100L, session.RxBytes, "session rx");
            AssertEqual(250L, session.TxBytes, "session tx");
            tracker.ApplySample(NetworkSample.Disconnected(140, "2027-01-01"));
            AssertEqual(1, tracker.Data.Sessions.Count, "second disconnect adds no session");
        }

        private static void TestForgetBaseline()
        {
            UsageTracker tracker = new UsageTracker(new AppData());
            tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 1000, 1000, 100, "2027-01-01"));
            tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 1500, 1200, 110, "2027-01-01"));
            tracker.ForgetBaseline();
            tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 2000, 1700, 120, "2027-01-01"));
            AssertEqual(500L, tracker.Snapshot("2027-01-01").SessionRxBytes, "interval after forget is skipped");
            tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 2100, 1800, 130, "2027-01-01"));
            AssertEqual(600L, tracker.Snapshot("2027-01-01").SessionRxBytes, "counted from new baseline");
            AssertEqual(300L, tracker.Snapshot("2027-01-01").SessionTxBytes, "counted from new baseline tx");
        }

        private static void TestDailyRollover()
        {
            UsageTracker tracker = new UsageTracker(new AppData());
            tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 1000, 1000, 100, "2027-01-01"));
            tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 1100, 1200, 86500, "2027-01-02"));
            tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 1150, 1250, 86600, "2027-01-02"));
            tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 1175, 1300, 172900, "2027-01-03"));
            AssertEqual(2, tracker.Data.Daily.Count, "two days with traffic");
            AssertEqual(0L, tracker.Snapshot("2027-01-01").Networks[0].TodayRxBytes, "day one had no positive delta");
            AssertEqual(150L, tracker.Snapshot("2027-01-02").Networks[0].TodayRxBytes, "day two rx");
            AssertEqual(25L, tracker.Snapshot("2027-01-03").Networks[0].TodayRxBytes, "day three rx");
            AssertEqual(175L, tracker.Snapshot("2027-01-03").Networks[0].TotalRxBytes, "all-time rx");
            AssertEqual(300L, tracker.Snapshot("2027-01-03").Networks[0].TotalTxBytes, "all-time tx");
        }

        private static void TestNetworkSwitch()
        {
            UsageTracker tracker = new UsageTracker(new AppData());
            tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 1000, 1000, 100, "2027-01-01"));
            tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 1100, 1100, 110, "2027-01-01"));
            tracker.ApplySample(Sample("wifi:B", "B", "wifi", "adapter-1", 5000, 6000, 120, "2027-01-01"));
            AssertEqual("wifi:B", tracker.Snapshot("2027-01-01").CurrentKey, "B is current");
            AssertEqual(0L, tracker.Snapshot("2027-01-01").SessionRxBytes, "B's first sample is only a baseline");
            tracker.ApplySample(Sample("wifi:B", "B", "wifi", "adapter-1", 5300, 6400, 130, "2027-01-01"));
            tracker.ApplySample(NetworkSample.Disconnected(140, "2027-01-01"));
            AssertEqual(2, tracker.Data.Sessions.Count, "two sessions");
            AssertEqual("wifi:A", tracker.Data.Sessions[0].NetworkKey, "first session network");
            AssertEqual(100L, tracker.Data.Sessions[0].RxBytes, "first session rx");
            AssertEqual(120L, tracker.Data.Sessions[0].EndedUtc, "first session ended at switch");
            AssertEqual("wifi:B", tracker.Data.Sessions[1].NetworkKey, "second session network");
            AssertEqual(300L, tracker.Data.Sessions[1].RxBytes, "second session rx");
            AssertEqual(400L, tracker.Data.Sessions[1].TxBytes, "second session tx");
            UsageSnapshot snapshot = tracker.Snapshot("2027-01-01");
            AssertEqual(2, snapshot.Networks.Count, "two networks recorded");
            AssertEqual("wifi:B", snapshot.Networks[0].Key, "larger network first after disconnect");
            AssertEqual(300L, snapshot.Networks[0].TodayRxBytes, "B today rx");
            AssertEqual(100L, snapshot.Networks[1].TodayRxBytes, "A today rx");
        }

        private static void TestCounterReset()
        {
            UsageTracker tracker = new UsageTracker(new AppData());
            tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 1000, 1000, 100, "2027-01-01"));
            tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 2000, 2000, 110, "2027-01-01"));
            tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 300, 400, 120, "2027-01-01"));
            UsageSnapshot afterReset = tracker.Snapshot("2027-01-01");
            AssertEqual(1000L, afterReset.SessionRxBytes, "counter reset does not subtract");
            AssertEqual(1000L, afterReset.SessionTxBytes, "counter reset does not subtract tx");
            AssertEqual(100L, afterReset.SessionStartedUtc, "session survives counter reset");
            tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 500, 900, 130, "2027-01-01"));
            UsageSnapshot snapshot = tracker.Snapshot("2027-01-01");
            AssertEqual(1200L, snapshot.SessionRxBytes, "new baseline deltas counted");
            AssertEqual(1500L, snapshot.SessionTxBytes, "new baseline deltas counted tx");
            AssertEqual(1200L, snapshot.Networks[0].TotalRxBytes, "network rx");
            tracker.ApplySample(NetworkSample.Disconnected(140, "2027-01-01"));
            AssertEqual(1, tracker.Data.Sessions.Count, "one session for the reset connection");
            AssertEqual(1200L, tracker.Data.Sessions[0].RxBytes, "final session rx");
            AssertEqual(1500L, tracker.Data.Sessions[0].TxBytes, "final session tx");
        }

        private static void TestAdapterChange()
        {
            UsageTracker tracker = new UsageTracker(new AppData());
            tracker.ApplySample(Sample("wifi:X", "X", "wifi", "adapter-1", 1000, 1000, 100, "2027-01-01"));
            tracker.ApplySample(Sample("wifi:X", "X", "wifi", "adapter-1", 1500, 1500, 110, "2027-01-01"));
            tracker.ApplySample(Sample("wifi:X", "X", "wifi", "adapter-2", 5000, 5000, 120, "2027-01-01"));
            AssertEqual(1, tracker.Data.Sessions.Count, "adapter change finalized first session");
            AssertEqual(500L, tracker.Data.Sessions[0].RxBytes, "first session traffic");
            AssertEqual(0L, tracker.Snapshot("2027-01-01").SessionRxBytes, "second adapter baseline is zero");
            tracker.ApplySample(Sample("wifi:X", "X", "wifi", "adapter-2", 5200, 5300, 130, "2027-01-01"));
            AssertEqual(200L, tracker.Snapshot("2027-01-01").SessionRxBytes, "second adapter count");
            AssertEqual(700L, tracker.Snapshot("2027-01-01").Networks[0].TotalRxBytes, "same network totals merge");
            tracker.ApplySample(NetworkSample.Disconnected(140, "2027-01-01"));
            AssertEqual(2, tracker.Data.Sessions.Count, "two sessions");
            AssertEqual("wifi:X", tracker.Data.Sessions[1].NetworkKey, "sessions keyed by network");
            AssertEqual(200L, tracker.Data.Sessions[1].RxBytes, "second session rx");
        }

        private static void TestOneSidedDelta()
        {
            UsageTracker tracker = new UsageTracker(new AppData());
            tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 1000, 1000, 100, "2027-01-01"));
            tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 1000, 1100, 110, "2027-01-01"));
            UsageSnapshot first = tracker.Snapshot("2027-01-01");
            AssertEqual(0L, first.SessionRxBytes, "rx unchanged");
            AssertEqual(100L, first.SessionTxBytes, "tx increased");
            AssertTrue(tracker.Dirty, "one-sided change marks dirty");
            tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 1050, 1100, 120, "2027-01-01"));
            UsageSnapshot second = tracker.Snapshot("2027-01-01");
            AssertEqual(50L, second.SessionRxBytes, "rx delta");
            AssertEqual(100L, second.SessionTxBytes, "tx stays");
        }

        private static void TestSnapshotOrder()
        {
            UsageTracker tracker = new UsageTracker(new AppData());
            tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 1000, 1000, 100, "2027-01-01"));
            tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 1100, 1100, 110, "2027-01-01"));
            tracker.ApplySample(Sample("wifi:B", "B", "wifi", "adapter-1", 5000, 5000, 120, "2027-01-01"));
            tracker.ApplySample(Sample("wifi:B", "B", "wifi", "adapter-1", 5300, 5300, 130, "2027-01-01"));
            tracker.ApplySample(Sample("wifi:C", "C", "wifi", "adapter-1", 8000, 8000, 140, "2027-01-01"));
            UsageSnapshot snapshot = tracker.Snapshot("2027-01-01");
            AssertEqual(3, snapshot.Networks.Count, "three networks");
            AssertEqual("wifi:C", snapshot.Networks[0].Key, "current always first despite zero total");
            AssertTrue(snapshot.Networks[0].IsCurrent, "current flag");
            AssertEqual("wifi:B", snapshot.Networks[1].Key, "second by total");
            AssertEqual("wifi:A", snapshot.Networks[2].Key, "third by total");
            AssertTrue(!snapshot.Networks[2].IsCurrent, "inactive flag");
        }

        private static void TestNormalizeAndMerge()
        {
            AppData data = new AppData();
            data.Networks.Add(new NetworkRecord { Key = "wifi:A", DisplayName = null, Kind = "", TotalRxBytes = 100, TotalTxBytes = 20, FirstSeenUtc = 50, LastSeenUtc = 200 });
            data.Networks.Add(new NetworkRecord { Key = "wifi:A", DisplayName = "A", Kind = "wifi", TotalRxBytes = 50, TotalTxBytes = 30, FirstSeenUtc = 60, LastSeenUtc = 100 });
            data.Networks.Add(new NetworkRecord { Key = "", DisplayName = "bad" });
            data.Networks.Add(null);
            data.Daily.Add(new DailyUsage { NetworkKey = "wifi:A", Date = "2027-01-01", RxBytes = 10, TxBytes = 2 });
            data.Daily.Add(new DailyUsage { NetworkKey = "wifi:A", Date = "2027-01-01", RxBytes = 5, TxBytes = 3 });
            data.Daily.Add(null);
            data.Sessions.Add(null);
            UsageTracker tracker = new UsageTracker(data);
            AssertEqual(1, tracker.Data.Networks.Count, "one unique network");
            AssertEqual(150L, tracker.Data.Networks[0].TotalRxBytes, "merged rx");
            AssertEqual(50L, tracker.Data.Networks[0].TotalTxBytes, "merged tx");
            AssertEqual(50L, tracker.Data.Networks[0].FirstSeenUtc, "earliest first seen");
            AssertEqual(200L, tracker.Data.Networks[0].LastSeenUtc, "latest last seen");
            AssertEqual(1, tracker.Data.Daily.Count, "one daily bucket");
            AssertEqual(15L, tracker.Data.Daily[0].RxBytes, "merged daily rx");
            AssertEqual(5L, tracker.Data.Daily[0].TxBytes, "merged daily tx");
            UsageSnapshot snapshot = tracker.Snapshot("2027-01-01");
            AssertEqual(15L, snapshot.Networks[0].TodayRxBytes, "snapshot daily rx");
            AssertEqual(150L, snapshot.Networks[0].TotalRxBytes, "snapshot total rx");
        }

        private static void TestByteFormatter()
        {
            AssertEqual("0 B", ByteFormatter.Format(0), "zero");
            AssertEqual("0 B", ByteFormatter.Format(-5), "negative");
            AssertEqual("1023 B", ByteFormatter.Format(1023), "bytes");
            AssertEqual("1 KB", ByteFormatter.Format(1024), "kilobyte");
            AssertEqual("1.5 KB", ByteFormatter.Format(1536), "fractional kilobyte");
            AssertEqual("1 MB", ByteFormatter.Format(1048576), "megabyte");
            AssertEqual("150 MB", ByteFormatter.Format(150L * 1024 * 1024), "round large megabytes");
            AssertEqual("1 GB", ByteFormatter.Format(1024L * 1024 * 1024), "gigabyte");
        }

        private static void TestPersistenceRoundTrip()
        {
            string dir = NewTestDirectory();
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "data.json");
            try
            {
                UsageTracker tracker = new UsageTracker(new AppData());
                tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 1000, 1000, 100, "2027-01-01"));
                tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 1500, 1600, 110, "2027-01-01"));
                tracker.ApplySample(NetworkSample.Disconnected(120, "2027-01-01"));
                AppData data = tracker.Data;

                AppDataStore.Save(path, data);
                AssertTrue(File.Exists(path), "main file written");
                AppDataStore.Save(path, data);
                AssertTrue(File.Exists(path + ".bak"), "backup written on second save");

                string warning;
                AppData loaded = AppDataStore.Load(path, out warning);
                AssertTrue(string.IsNullOrEmpty(warning), "clean load has no warning");
                AssertEqual(1, loaded.Networks.Count, "networks round trip");
                AssertEqual("wifi:A", loaded.Networks[0].Key, "key round trip");
                AssertEqual(500L, loaded.Networks[0].TotalRxBytes, "rx round trip");
                AssertEqual(600L, loaded.Networks[0].TotalTxBytes, "tx round trip");
                AssertEqual(1, loaded.Daily.Count, "daily round trip");
                AssertEqual(500L, loaded.Daily[0].RxBytes, "daily rx round trip");
                AssertEqual(1, loaded.Sessions.Count, "sessions round trip");
                AssertEqual(500L, loaded.Sessions[0].RxBytes, "session rx round trip");
                AssertEqual(120L, loaded.Sessions[0].EndedUtc, "session end round trip");
                UsageSnapshot snapshot = new UsageTracker(loaded).Snapshot("2027-01-01");
                AssertEqual(500L, snapshot.Networks[0].TotalRxBytes, "snapshot after load");
                AssertEqual(500L, snapshot.Networks[0].TodayRxBytes, "today after load");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        private static void TestCorruptRecovery()
        {
            string dir = NewTestDirectory();
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "data.json");
            try
            {
                AppData data = new AppData();
                data.Networks.Add(new NetworkRecord { Key = "wifi:A", DisplayName = "A", Kind = "wifi", TotalRxBytes = 500, TotalTxBytes = 600, FirstSeenUtc = 100, LastSeenUtc = 110 });
                AppDataStore.Save(path, data);
                AppDataStore.Save(path, data);
                File.WriteAllText(path, "{ this is not valid json", Encoding.UTF8);

                string warning;
                AppData loaded = AppDataStore.Load(path, out warning);
                AssertTrue(!string.IsNullOrEmpty(warning), "recovery warning expected");
                AssertTrue(warning.Contains("备份"), "warning mentions backup: " + warning);
                AssertEqual(1, loaded.Networks.Count, "restored network count");
                AssertEqual(500L, loaded.Networks[0].TotalRxBytes, "restored totals");
                AssertTrue(!File.Exists(path), "corrupt main was moved away");
                AssertEqual(1, Directory.GetFiles(dir, "data.json.corrupt-*").Length, "corrupt main is quarantined");
                AssertTrue(File.Exists(path + ".bak"), "backup remains available");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        private static void TestTotalCorruption()
        {
            string dir = NewTestDirectory();
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "data.json");
            try
            {
                AppData data = new AppData();
                data.Networks.Add(new NetworkRecord { Key = "wifi:A", DisplayName = "A", Kind = "wifi", TotalRxBytes = 500 });
                AppDataStore.Save(path, data);
                AppDataStore.Save(path, data);
                File.WriteAllText(path, "garbage main", Encoding.UTF8);
                File.WriteAllText(path + ".bak", "garbage backup", Encoding.UTF8);

                string warning;
                AppData loaded = AppDataStore.Load(path, out warning);
                AssertTrue(loaded != null, "returns an AppData object");
                AssertEqual(0, loaded.Networks.Count, "starts clean");
                AssertTrue(!string.IsNullOrEmpty(warning) && warning.Contains("重新开始记录"), "warning explains reset: " + warning);
                AssertEqual(1, Directory.GetFiles(dir, "data.json.corrupt-*").Length, "corrupt main is quarantined");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        private static void TestEmptyLocalDate()
        {
            UsageTracker tracker = new UsageTracker(new AppData());
            long now = EpochTime.NowUtc();
            string today = EpochTime.LocalDateString(DateTime.Now);
            tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 1000, 1000, now, ""));
            tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 1100, 1250, now + 1, ""));
            UsageSnapshot snapshot = tracker.Snapshot(null);
            AssertEqual(today, snapshot.Today, "null today uses local date");
            AssertEqual(100L, snapshot.Networks[0].TodayRxBytes, "empty date uses timestamp date");
            AssertEqual(250L, snapshot.Networks[0].TodayTxBytes, "empty date uses timestamp date tx");
        }

        private static void TestSessionStatsAndAverages()
        {
            UsageTracker tracker = new UsageTracker(new AppData());
            tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 1000, 2000, 1000, "2027-01-01"));
            tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 1600, 2300, 1010, "2027-01-01"));
            tracker.ApplySample(NetworkSample.Disconnected(1040, "2027-01-01"));
            tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 1000, 2000, 2000, "2027-01-01"));
            tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 1500, 2100, 2010, "2027-01-01"));

            UsageSnapshot snapshot = tracker.Snapshot("2027-01-01");
            NetworkSummary network = snapshot.Networks[0];
            AssertEqual(1100L, network.TotalRxBytes, "total rx across sessions");
            AssertEqual(400L, network.TotalTxBytes, "total tx across sessions");
            AssertEqual(500L, snapshot.SessionRxBytes, "active session rx");
            AssertEqual(100L, snapshot.SessionTxBytes, "active session tx");
            AssertEqual(50L, snapshot.DownBytesPerSec, "download rate");
            AssertEqual(10L, snapshot.UpBytesPerSec, "upload rate");
            AssertEqual(2, network.ConnectionCount, "two connections including active");
            AssertTrue(network.HasSession, "has finalized session");
            AssertEqual(1000L, network.LastSessionStartedUtc, "last session start");
            AssertEqual(1040L, network.LastSessionEndedUtc, "last session end");
            AssertEqual(1040L, network.LastDisconnectedUtc, "last disconnect");
            AssertEqual(40L, network.LastSessionDurationSeconds, "last session duration");
            AssertEqual(750L, network.AveragePerConnectionBytes, "average per connection");
            AssertEqual(1500L, network.AveragePerDayBytes, "average per usage day");
            AssertEqual(1, network.UsageDays, "one usage day");
        }

        private static void TestCustomNamePersists()
        {
            string dir = NewTestDirectory();
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "data.json");
            try
            {
                UsageTracker tracker = new UsageTracker(new AppData());
                tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 1000, 2000, 100, "2027-01-01"));
                AssertTrue(tracker.SetCustomName("wifi:A", "  我的   热点 "), "setting alias succeeds");
                UsageSnapshot snapshot = tracker.Snapshot("2027-01-01");
                AssertEqual("我的 热点", snapshot.CurrentName, "current display name uses alias");
                AssertEqual("A", snapshot.CurrentRealName, "real name preserved");
                AssertTrue(snapshot.CurrentIsCustom, "current alias flag");
                AssertEqual("我的 热点", snapshot.Networks[0].CustomName, "alias normalized");
                AssertEqual("A", snapshot.Networks[0].RealName, "summary real name");

                AppDataStore.Save(path, tracker.Data);
                string warning;
                AppData loaded = AppDataStore.Load(path, out warning);
                AssertTrue(string.IsNullOrEmpty(warning), "clean load has no warning");
                AssertEqual("我的 热点", loaded.Networks[0].CustomName, "alias persisted");
                AssertEqual("A", loaded.Networks[0].DisplayName, "real name persisted unchanged");
                AssertEqual("我的 热点", UsageTracker.EffectiveName(loaded.Networks[0]), "loaded effective name");

                AssertTrue(tracker.SetCustomName("wifi:A", "A"), "restoring real name succeeds");
                AssertEqual("", tracker.FindNetwork("wifi:A").CustomName, "alias cleared when equal to real name");
                AssertTrue(!tracker.Snapshot("2027-01-01").CurrentIsCustom, "no longer custom");
                AssertTrue(!tracker.SetCustomName("wifi:missing", "x"), "missing network rejected");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        private static void TestDeleteNetwork()
        {
            UsageTracker tracker = new UsageTracker(new AppData());
            tracker.ApplySample(Sample("wifi:B", "B", "wifi", "adapter-1", 100, 200, 100, "2027-01-01"));
            tracker.ApplySample(Sample("wifi:B", "B", "wifi", "adapter-1", 150, 260, 110, "2027-01-01"));
            tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 1000, 2000, 120, "2027-01-01"));
            tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 1100, 2100, 130, "2027-01-01"));
            AssertTrue(tracker.Data.Networks.Count == 2, "two networks before delete");
            AssertTrue(tracker.Data.Sessions.Count == 1, "finalized B session before delete");
            tracker.ClearDirty();

            AssertTrue(tracker.DeleteNetwork("wifi:B"), "deleting inactive network succeeds");
            AssertTrue(tracker.FindNetwork("wifi:B") == null, "network removed");
            AssertTrue(tracker.FindNetwork("wifi:A") != null, "active network kept");
            AssertEqual(0, CountRows(tracker.Data.Daily, "wifi:B"), "daily rows removed");
            AssertEqual(0, CountRows(tracker.Data.Sessions, "wifi:B"), "session rows removed");
            AssertEqual(0, CountRows(tracker.Data.Hourly, "wifi:B"), "hourly rows removed");
            AssertEqual(1, CountRows(tracker.Data.Daily, "wifi:A"), "active daily rows kept");
            AssertTrue(tracker.Dirty, "delete marks dirty");

            AssertTrue(!tracker.DeleteNetwork("wifi:A"), "active network cannot be deleted");
            AssertTrue(tracker.FindNetwork("wifi:A") != null, "active network still present");
            AssertTrue(!tracker.DeleteNetwork("wifi:missing"), "missing network rejected");
        }

        private static AppData QuotaData()
        {
            AppData data = new AppData();
            data.Networks.Add(new NetworkRecord { Key = "wifi:A", DisplayName = "A", Kind = "wifi" });
            data.Networks.Add(new NetworkRecord { Key = "wifi:B", DisplayName = "B", Kind = "wifi" });
            data.Settings.DesktopNotifications = true;
            data.Settings.Rules.Add(new QuotaRule { Id = "r1", NetworkKey = "wifi:A", Period = QuotaPeriods.Daily, LimitBytes = 1000, WarnPercent = 80, Enabled = true });
            return data;
        }

        private static void AddDaily(AppData data, string key, string date, long rx, long tx)
        {
            data.Daily.Add(new DailyUsage { NetworkKey = key, Date = date, RxBytes = rx, TxBytes = tx });
        }

        private static void TestQuotaDailyAlerts()
        {
            AppData data = QuotaData();
            DateTime now = new DateTime(2027, 1, 1, 12, 0, 0);
            AddDaily(data, "wifi:A", "2027-01-01", 700, 100);
            List<QuotaAlert> alerts = QuotaEvaluator.Evaluate(data, now);
            AssertEqual(1, alerts.Count, "warning raised at 80%");
            AssertTrue(!alerts[0].IsLimit, "first alert is a warning");
            AssertEqual(80, alerts[0].Percent, "warning percent");
            AssertTrue(alerts[0].Message.Contains("80%"), "warning message carries percent");
            QuotaEvaluator.MarkNotified(data.Settings.Rules[0], alerts[0]);
            AssertEqual(0, QuotaEvaluator.Evaluate(data, now).Count, "warning only once per period");

            AddDaily(data, "wifi:A", "2027-01-01", 200, 0);
            alerts = QuotaEvaluator.Evaluate(data, now);
            AssertEqual(1, alerts.Count, "limit alert after crossing 100%");
            AssertTrue(alerts[0].IsLimit, "limit flag set");
            AssertEqual(100, alerts[0].Percent, "limit percent");
            QuotaEvaluator.MarkNotified(data.Settings.Rules[0], alerts[0]);
            AssertEqual(0, QuotaEvaluator.Evaluate(data, now).Count, "limit alert only once per period");

            AddDaily(data, "wifi:A", "2027-01-02", 800, 0);
            alerts = QuotaEvaluator.Evaluate(data, new DateTime(2027, 1, 2, 9, 0, 0));
            AssertEqual(1, alerts.Count, "new day starts a fresh warning cycle");
            AssertTrue(!alerts[0].IsLimit, "new day warning");

            data.Settings.Rules[0].WarnPercent = 0;
            data.Settings.Rules[0].LastWarnPeriodKey = "";
            data.Settings.Rules[0].LastLimitPeriodKey = "";
            data.Settings.Rules[0].LimitBytes = 50;
            alerts = QuotaEvaluator.Evaluate(data, now);
            AssertEqual(1, alerts.Count, "warning disabled still alerts on limit");
            AssertTrue(alerts[0].IsLimit, "limit reached with warning disabled");
        }

        private static void TestQuotaPeriodsAndUsage()
        {
            AppData data = QuotaData();
            QuotaRule rule = data.Settings.Rules[0];
            string start, end, key, label;
            DateTime friday = new DateTime(2027, 1, 1, 10, 0, 0);
            rule.Period = QuotaPeriods.Weekly;
            AssertTrue(QuotaEvaluator.TryGetPeriod(rule, friday, out start, out end, out key, out label), "weekly period valid");
            AssertEqual("2026-12-28", start, "week starts on Monday");
            AssertEqual("2027-01-03", end, "week ends on Sunday");
            AssertEqual("W:2026-12-28", key, "weekly key");
            rule.Period = QuotaPeriods.Monthly;
            AssertTrue(QuotaEvaluator.TryGetPeriod(rule, friday, out start, out end, out key, out label), "monthly period valid");
            AssertEqual("2027-01-01", start, "month starts on first");
            AssertEqual("M:2027-01", key, "monthly key");
            rule.Period = QuotaPeriods.Custom;
            rule.StartDate = "2027-01-01";
            rule.EndDate = "2027-01-03";
            AssertTrue(QuotaEvaluator.TryGetPeriod(rule, friday, out start, out end, out key, out label), "custom range starts today");
            AssertEqual("C:2027-01-01:2027-01-03", key, "custom key");
            AssertTrue(QuotaEvaluator.TryGetPeriod(rule, new DateTime(2027, 1, 3, 23, 0, 0), out start, out end, out key, out label), "custom end date inclusive");
            AssertTrue(!QuotaEvaluator.TryGetPeriod(rule, new DateTime(2027, 1, 4, 0, 0, 0), out start, out end, out key, out label), "custom expired");
            rule.StartDate = "2027-01-03";
            rule.EndDate = "2027-01-01";
            AssertTrue(!QuotaEvaluator.TryGetPeriod(rule, friday, out start, out end, out key, out label), "reversed range rejected");

            AddDaily(data, "wifi:A", "2026-12-31", 500, 0);
            AddDaily(data, "wifi:A", "2027-01-01", 100, 20);
            AddDaily(data, "wifi:B", "2027-01-02", 300, 5);
            AddDaily(data, "wifi:A", "2027-01-03", 50, 0);
            AddDaily(data, "wifi:A", "2027-01-04", 999, 0);
            AssertEqual(170L, QuotaEvaluator.ComputeUsage(data, "wifi:A", "2027-01-01", "2027-01-03"), "scoped range sum");
            AssertEqual(475L, QuotaEvaluator.ComputeUsage(data, "*", "2027-01-01", "2027-01-03"), "all networks range sum");
            rule.NetworkKey = "wifi:B";
            rule.LimitBytes = 1000;
            rule.Period = QuotaPeriods.Custom;
            rule.StartDate = "2027-01-01";
            rule.EndDate = "2027-01-03";
            rule.WarnPercent = 30;
            rule.LastWarnPeriodKey = "";
            rule.LastLimitPeriodKey = "";
            List<QuotaAlert> alerts = QuotaEvaluator.Evaluate(data, new DateTime(2027, 1, 2, 12, 0, 0));
            AssertEqual(1, alerts.Count, "custom rule evaluated");
            AssertEqual("B", alerts[0].ScopeName, "scope name");
            AssertEqual(30, alerts[0].Percent, "percent computed from scope usage");
        }

        private static void TestQuotaQuietHours()
        {
            AppData data = QuotaData();
            data.Settings.Rules[0].Period = QuotaPeriods.Custom;
            data.Settings.Rules[0].StartDate = "2027-01-01";
            data.Settings.Rules[0].EndDate = "2027-01-02";
            data.Settings.Rules[0].LimitBytes = 100;
            data.Settings.Rules[0].WarnPercent = 0;
            AddDaily(data, "wifi:A", "2027-01-01", 150, 0);
            data.Settings.QuietHoursEnabled = true;
            data.Settings.QuietStartHour = 22;
            data.Settings.QuietEndHour = 8;
            AssertTrue(QuotaEvaluator.IsQuiet(data.Settings, new DateTime(2027, 1, 1, 23, 0, 0)), "quiet inside evening");
            AssertTrue(QuotaEvaluator.IsQuiet(data.Settings, new DateTime(2027, 1, 1, 7, 59, 0)), "quiet after midnight");
            AssertTrue(!QuotaEvaluator.IsQuiet(data.Settings, new DateTime(2027, 1, 1, 8, 0, 0)), "quiet ends at end hour");
            AssertTrue(!QuotaEvaluator.IsQuiet(data.Settings, new DateTime(2027, 1, 1, 21, 59, 0)), "not yet quiet");
            AssertEqual(0, QuotaEvaluator.Evaluate(data, new DateTime(2027, 1, 1, 23, 0, 0)).Count, "quiet suppresses");
            AssertEqual("", data.Settings.Rules[0].LastLimitPeriodKey, "suppressed alert not consumed");
            AssertEqual(1, QuotaEvaluator.Evaluate(data, new DateTime(2027, 1, 2, 8, 0, 0)).Count, "alert delivered after quiet hours");

            data.Settings.DesktopNotifications = false;
            AssertEqual(0, QuotaEvaluator.Evaluate(data, new DateTime(2027, 1, 2, 9, 0, 0)).Count, "disabled notifications suppress");
            AssertEqual("", data.Settings.Rules[0].LastLimitPeriodKey, "still not consumed");
        }

        private static void TestSettingsPersistence()
        {
            string dir = NewTestDirectory();
            try
            {
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, "data.json");
                AppData data = QuotaData();
                data.Settings.OpenWindowOnLaunch = true;
                data.Settings.CloseToTray = false;
                data.Settings.DesktopNotifications = false;
                data.Settings.QuietHoursEnabled = true;
                data.Settings.QuietStartHour = 23;
                data.Settings.QuietEndHour = 7;
                data.Settings.DurationUnit = "minutes";
                data.Settings.BillingDay = 15;
                data.Settings.ShowMiniWindow = true;
                data.Settings.Rules[0].StartDate = "2027-01-01";
                data.Settings.Rules[0].EndDate = "2027-01-05";
                data.Settings.Rules[0].WarnPercent = 70;
                data.Settings.Rules[0].Name = "手机热点日限额";
                data.Settings.Rules.Add(new QuotaRule { Id = "bad" });
                AppDataStore.Save(path, data);
                string warning;
                AppData loaded = AppDataStore.Load(path, out warning);
                AssertTrue(warning == null, "no load warning");
                AssertEqual(1, loaded.Settings.Rules.Count, "invalid rule dropped by normalize");
                AssertTrue(loaded.Settings.OpenWindowOnLaunch, "open-on-launch persisted");
                AssertTrue(!loaded.Settings.CloseToTray, "close-to-tray persisted");
                AssertTrue(!loaded.Settings.DesktopNotifications, "notifications persisted");
                AssertEqual(23, loaded.Settings.QuietStartHour, "quiet start persisted");
                AssertEqual(7, loaded.Settings.QuietEndHour, "quiet end persisted");
                AssertEqual("minutes", loaded.Settings.DurationUnit, "duration unit persisted");
                AssertEqual(15, loaded.Settings.BillingDay, "billing day persisted");
                AssertTrue(loaded.Settings.ShowMiniWindow, "mini window preference persisted");
                AssertEqual(70, loaded.Settings.Rules[0].WarnPercent, "warn percent persisted");
                AssertEqual("手机热点日限额", loaded.Settings.Rules[0].Name, "rule name persisted");
                AssertEqual("2027-01-01", loaded.Settings.Rules[0].StartDate, "rule start persisted");

                UsageTracker tracker = new UsageTracker(new AppData());
                AppSettings settings = new AppSettings();
                settings.DurationUnit = "bogus";
                settings.BillingDay = 99;
                settings.Normalize();
                AssertEqual("seconds", settings.DurationUnit, "invalid duration unit falls back to seconds");
                AssertEqual(28, settings.BillingDay, "billing day is clamped to 28");
                settings.Rules.Add(new QuotaRule { Id = "r1", NetworkKey = "*", Period = QuotaPeriods.Daily, LimitBytes = 1000, WarnPercent = 80, Name = "a" });
                string error;
                AssertTrue(tracker.ApplySettings(settings, out error), "apply settings");
                tracker.Data.Settings.Rules[0].LastWarnPeriodKey = "D:2027-01-01";
                tracker.Data.Settings.Rules[0].LastLimitPeriodKey = "D:2027-01-01";
                AppSettings same = tracker.Data.Settings.Clone();
                same.Rules[0].Name = "renamed";
                same.Rules[0].Enabled = false;
                AssertTrue(tracker.ApplySettings(same, out error), "apply renamed rule");
                AssertEqual("D:2027-01-01", tracker.Data.Settings.Rules[0].LastWarnPeriodKey, "rename preserves notification state");
                AppSettings changed = tracker.Data.Settings.Clone();
                changed.Rules[0].LimitBytes = 2000;
                AssertTrue(tracker.ApplySettings(changed, out error), "apply changed limit");
                AssertEqual("", tracker.Data.Settings.Rules[0].LastWarnPeriodKey, "limit change resets notification state");
                AssertEqual("", tracker.Data.Settings.Rules[0].LastLimitPeriodKey, "limit change resets limit state");

                tracker = new UsageTracker(QuotaData());
                tracker.Data.Settings.Rules.Add(new QuotaRule { Id = "r2", NetworkKey = "wifi:B", LimitBytes = 100 });
                tracker.ApplySample(Sample("wifi:A", "A", "wifi", "adapter-1", 100, 100, 100, "2027-01-01"));
                AssertTrue(tracker.DeleteNetwork("wifi:B"), "delete inactive network");
                AssertEqual(1, tracker.Data.Settings.Rules.Count, "rules scoped to deleted network removed");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        private static void TestBillingDayAndForecast()
        {
            AppData data = QuotaData();
            QuotaRule rule = data.Settings.Rules[0];
            rule.Period = QuotaPeriods.Monthly;
            string start, end, key, label;
            DateTime jan20 = new DateTime(2027, 1, 20, 12, 0, 0);
            AssertTrue(QuotaEvaluator.TryGetPeriod(rule, jan20, 15, out start, out end, out key, out label), "shifted billing period valid");
            AssertEqual("2027-01-15", start, "billing cycle starts on billing day");
            AssertEqual("2027-02-14", end, "billing cycle ends before next billing day");
            AssertEqual("B:2027-01-15", key, "billing cycle key");
            AssertEqual("本账单周期", label, "billing cycle label");
            DateTime jan10 = new DateTime(2027, 1, 10, 12, 0, 0);
            AssertTrue(QuotaEvaluator.TryGetPeriod(rule, jan10, 15, out start, out end, out key, out label), "period before billing day");
            AssertEqual("2026-12-15", start, "previous cycle start in December");
            AssertEqual("2027-01-14", end, "previous cycle ends Jan 14");
            AssertTrue(QuotaEvaluator.TryGetPeriod(rule, jan20, 1, out start, out end, out key, out label), "natural month valid");
            AssertEqual("M:2027-01", key, "natural month key");

            data = QuotaData();
            data.Settings.BillingDay = 1;
            data.Settings.Rules[0].Period = QuotaPeriods.Monthly;
            data.Settings.Rules[0].LimitBytes = 1000;
            AddDaily(data, "wifi:A", "2027-01-01", 100, 0);
            long used, projected;
            string periodLabel;
            AssertTrue(QuotaEvaluator.TryProjectUsage(data, data.Settings.Rules[0],
                new DateTime(2027, 1, 10, 12, 0, 0), out used, out projected, out periodLabel), "forecast valid");
            AssertEqual(100L, used, "forecast used bytes");
            AssertEqual(310L, projected, "forecast projects through month end");
            AssertEqual("本月", periodLabel, "forecast period label");
        }

        private static void TestBackupImport()
        {
            string dir = NewTestDirectory();
            try
            {
                Directory.CreateDirectory(dir);
                string validPath = Path.Combine(dir, "backup.json");
                string emptyPath = Path.Combine(dir, "empty.json");
                AppData source = QuotaData();
                source.Settings.BillingDay = 20;
                AppDataStore.Save(validPath, source);
                AppDataStore.Save(emptyPath, new AppData());
                string error;
                AppData imported;
                AssertTrue(AppDataStore.TryImport(validPath, out imported, out error), "valid backup imports");
                AssertEqual(20, imported.Settings.BillingDay, "backup keeps billing day");
                AssertTrue(!AppDataStore.TryImport(emptyPath, out imported, out error), "empty backup rejected");
                AssertTrue(!AppDataStore.TryImport(Path.Combine(dir, "missing.json"), out imported, out error), "missing backup rejected");

                UsageTracker tracker = new UsageTracker(new AppData());
                tracker.ApplySample(Sample("wifi:OLD", "old", "wifi", "adapter-1", 100, 100, 100, "2027-01-01"));
                AssertTrue(tracker.ReplaceData(source, out error), "replace tracker data");
                AssertTrue(tracker.Data.Networks.Count == 2 && tracker.Data.Networks[0].Key == "wifi:A" && tracker.Data.Networks[1].Key == "wifi:B",
                    "imported networks replace old data");
                AssertTrue(!tracker.Snapshot("2027-01-01").IsConnected, "import clears active connection");
                AssertEqual(20, tracker.Data.Settings.BillingDay, "imported settings active");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        private static void TestBssidKeys()
        {
            AssertEqual("wifi:Home@02:11:22:33:44:55", NetworkKeys.ComposeWifi("Home", "02:11:22:33:44:55"), "composed BSSID key");
            AssertEqual("wifi:Home", NetworkKeys.ComposeWifi("Home", ""), "legacy composed key");
            string ssid, bssid;
            AssertTrue(NetworkKeys.TryParseWifiKey("wifi:Home@02:11:22:33:44:55", out ssid, out bssid), "BSSID key parses");
            AssertEqual("Home", ssid, "parsed SSID");
            AssertEqual("02:11:22:33:44:55", bssid, "parsed BSSID");
            AssertTrue(NetworkKeys.TryParseWifiKey("wifi:Home", out ssid, out bssid), "legacy key parses");
            AssertEqual("Home", ssid, "legacy parsed SSID");
            AssertEqual("", bssid, "legacy has no BSSID");
            AssertEqual("", NetworkKeys.NormalizeBssid("not-a-bssid"), "invalid BSSID rejected");
            AssertEqual("02:11:22:33:44:55", NetworkKeys.FormatBssidBytes(new byte[] { 0x02, 0x11, 0x22, 0x33, 0x44, 0x55 }), "BSSID byte formatting");

            UsageTracker tracker = new UsageTracker(new AppData());
            string ap1 = "wifi:Home@02:11:22:33:44:01";
            string ap2 = "wifi:Home@02:11:22:33:44:02";
            tracker.ApplySample(Sample(ap1, "Home", "wifi", "adapter-1", 1000, 2000, 100, "2027-01-01"));
            tracker.ApplySample(Sample(ap1, "Home", "wifi", "adapter-1", 1200, 2300, 110, "2027-01-01"));
            tracker.ApplySample(NetworkSample.Disconnected(111, "2027-01-01"));
            tracker.ApplySample(Sample(ap2, "Home", "wifi", "adapter-1", 5000, 6000, 200, "2027-01-01"));
            tracker.ApplySample(Sample(ap2, "Home", "wifi", "adapter-1", 5300, 6400, 210, "2027-01-01"));
            AssertEqual(2, tracker.Data.Networks.Count, "two access points stay separate");
            UsageSnapshot snapshot = tracker.Snapshot("2027-01-01");
            AssertEqual(ap2, snapshot.CurrentKey, "current key is BSSID-specific");
            long ap1Total = 0, ap2Total = 0;
            foreach (NetworkSummary n in snapshot.Networks)
            {
                if (n.Key == ap1) ap1Total = n.TotalRxBytes + n.TotalTxBytes;
                if (n.Key == ap2) ap2Total = n.TotalRxBytes + n.TotalTxBytes;
            }
            AssertEqual(500L, ap1Total, "first access point traffic kept separate");
            AssertEqual(700L, ap2Total, "second access point traffic kept separate");
        }

        private static void TestLegacySsidMigration()
        {
            UsageTracker tracker = new UsageTracker(new AppData());
            tracker.ApplySample(Sample("wifi:Home", "Home", "wifi", "adapter-1", 1000, 2000, 100, "2027-01-01"));
            tracker.ApplySample(Sample("wifi:Home", "Home", "wifi", "adapter-1", 1500, 2600, 110, "2027-01-01"));
            tracker.ApplySample(NetworkSample.Disconnected(111, "2027-01-01"));
            AssertTrue(tracker.SetCustomName("wifi:Home", "家"), "legacy alias set");
            AppSettings settings = tracker.Data.Settings.Clone();
            settings.Rules.Add(new QuotaRule { Id = "legacy", NetworkKey = "wifi:Home", LimitBytes = 999999, Enabled = true });
            string error;
            AssertTrue(tracker.ApplySettings(settings, out error), "legacy rule applies");

            string newKey = "wifi:Home@02:11:22:33:44:55";
            tracker.ApplySample(Sample(newKey, "Home", "wifi", "adapter-1", 3000, 4000, 200, "2027-01-02"));
            tracker.ApplySample(Sample(newKey, "Home", "wifi", "adapter-1", 3500, 4500, 210, "2027-01-02"));
            UsageSnapshot snapshot = tracker.Snapshot("2027-01-02");
            AssertEqual(1, tracker.Data.Networks.Count, "legacy bucket moved not duplicated");
            AssertEqual(newKey, snapshot.CurrentKey, "current key BSSID-specific");
            AssertEqual("家", snapshot.CurrentName, "custom alias kept after migration");
            AssertEqual(2100L, snapshot.Networks[0].TotalRxBytes + snapshot.Networks[0].TotalTxBytes, "legacy and new totals combined");
            AssertEqual(1, tracker.Data.Sessions.Count, "session moved");
            AssertEqual(newKey, tracker.Data.Sessions[0].NetworkKey, "session key migrated");
            AssertEqual(2, tracker.Data.Daily.Count, "daily rows kept");
            bool dailyOk = true;
            foreach (DailyUsage daily in tracker.Data.Daily)
                if (daily.NetworkKey != newKey) dailyOk = false;
            AssertTrue(dailyOk, "daily rows point to new key");
            AssertEqual(newKey, tracker.Data.Settings.Rules[0].NetworkKey, "rule scope migrated");
        }

        private static void TestTrayTooltip()
        {
            UsageSnapshot snapshot = new UsageSnapshot();
            snapshot.IsConnected = true;
            snapshot.CurrentName = "DemoNet";
            snapshot.CurrentKind = "wifi";
            snapshot.DownBytesPerSec = 2048;
            snapshot.UpBytesPerSec = 512;
            snapshot.SessionRxBytes = 1024 * 1024;
            snapshot.SessionTxBytes = 512 * 1024;
            snapshot.Networks.Add(new NetworkSummary
            {
                TodayRxBytes = 2L * 1024 * 1024 * 1024,
                TodayTxBytes = 1L * 1024 * 1024 * 1024
            });
            string tooltip = TrayFormatter.BuildTooltip(snapshot);
            AssertTrue(tooltip.Length <= TrayFormatter.MaxTooltipLength, "tooltip length <= 63: " + tooltip.Length);
            AssertTrue(tooltip.Contains("DemoNet"), "tooltip has network name: " + tooltip);
            AssertTrue(tooltip.Contains("↓ 2 KB/s"), "tooltip has download rate: " + tooltip);
            AssertTrue(tooltip.Contains("↑ 512 B/s"), "tooltip has upload rate: " + tooltip);
            AssertTrue(tooltip.Contains("今日 3 GB"), "tooltip has today's total: " + tooltip);
            AssertEqual(3L * 1024 * 1024 * 1024, TrayFormatter.TodayTotal(snapshot), "today total");
        }

        private static void TestTrayTooltipEdgeCases()
        {
            UsageSnapshot snapshot = new UsageSnapshot();
            snapshot.IsConnected = true;
            snapshot.CurrentName = new string('热', 40);
            snapshot.CurrentKind = "wifi";
            snapshot.DownBytesPerSec = 123456789;
            snapshot.UpBytesPerSec = 98765432;
            snapshot.Networks.Add(new NetworkSummary { TodayRxBytes = 9876543210L, TodayTxBytes = 1234567890L });
            string longName = TrayFormatter.BuildTooltip(snapshot);
            AssertTrue(longName.Length <= TrayFormatter.MaxTooltipLength, "long tooltip stays within 63 chars");
            AssertTrue(longName.StartsWith("热"), "long name is kept at the front: " + longName);

            snapshot.IsConnected = false;
            snapshot.CurrentName = "gone";
            snapshot.Networks[0].TodayRxBytes = 1536;
            snapshot.Networks[0].TodayTxBytes = 0;
            string offline = TrayFormatter.BuildTooltip(snapshot);
            AssertTrue(offline.Length <= TrayFormatter.MaxTooltipLength, "offline tooltip length");
            AssertTrue(offline.Contains("当前未连接网络"), "offline title: " + offline);
            AssertTrue(offline.Contains("今日 1.5 KB"), "offline still shows today's usage: " + offline);
            AssertTrue(offline.Contains("后台计量中"), "offline notes background metering: " + offline);
        }

        private static void TestTrayMenuSummary()
        {
            UsageSnapshot snapshot = new UsageSnapshot();
            snapshot.IsConnected = true;
            snapshot.CurrentName = "热点";
            snapshot.CurrentKind = "wifi";
            snapshot.DownBytesPerSec = 1024;
            snapshot.UpBytesPerSec = 0;
            snapshot.SessionRxBytes = 100;
            snapshot.SessionTxBytes = 200;
            snapshot.Networks.Add(new NetworkSummary
            {
                TodayRxBytes = 2L * 1024 * 1024 * 1024,
                TodayTxBytes = 1L * 1024 * 1024 * 1024
            });
            AssertEqual("● 热点 · Wi-Fi", TrayFormatter.NetworkHeader(snapshot), "menu network header");
            AssertTrue(TrayFormatter.SpeedLine(snapshot).Contains("下行 1 KB/s"), "menu download line");
            AssertTrue(TrayFormatter.SpeedLine(snapshot).Contains("上行 0 B/s"), "menu upload line");
            string usage = TrayFormatter.UsageLine(snapshot);
            AssertTrue(usage.Contains("今日 3 GB"), "menu today total: " + usage);
            AssertTrue(usage.Contains("本次 300 B"), "menu current session: " + usage);

            snapshot.IsConnected = false;
            AssertEqual("○ 当前未连接网络", TrayFormatter.NetworkHeader(snapshot), "offline menu header");
            AssertEqual("下行 —   上行 —", TrayFormatter.SpeedLine(snapshot), "offline speed line");
            AssertTrue(TrayFormatter.UsageLine(snapshot).Contains("后台计量中"), "offline usage line");
        }

        private static int CountRows<T>(List<T> rows, string key) where T : class
        {
            int count = 0;
            foreach (T row in rows)
            {
                string rowKey = null;
                DailyUsage daily = row as DailyUsage;
                SessionRecord session = row as SessionRecord;
                HourlyUsage hourly = row as HourlyUsage;
                if (daily != null) rowKey = daily.NetworkKey;
                else if (session != null) rowKey = session.NetworkKey;
                else if (hourly != null) rowKey = hourly.NetworkKey;
                if (rowKey == key) count++;
            }
            return count;
        }

        private static NetworkSample Sample(string key, string name, string kind, string adapterId, long rx, long tx, long timestampUtc, string localDate)
        {
            NetworkSample sample = new NetworkSample();
            sample.IsConnected = true;
            sample.NetworkKey = key;
            sample.DisplayName = name;
            sample.Kind = kind;
            sample.AdapterId = adapterId;
            sample.RxBytes = rx;
            sample.TxBytes = tx;
            sample.TimestampUtc = timestampUtc;
            sample.LocalDate = localDate;
            return sample;
        }

        private static string NewTestDirectory()
        {
            string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "test-temp");
            return Path.Combine(root, "NetTrafficMeterTests-" + Guid.NewGuid().ToString("N"));
        }

        private static void AssertTrue(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        private static void AssertEqual(object expected, object actual, string message)
        {
            if (!object.Equals(expected, actual))
            {
                throw new Exception(message + ": expected [" + expected + "] but was [" + actual + "]");
            }
        }
    }
}
