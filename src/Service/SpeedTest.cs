using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Threading;

namespace NetTraffic.Service
{
    /// <summary>Snapshot of the currently running speed test, safe to poll from the UI thread.</summary>
    public sealed class SpeedTestProgress
    {
        public string Phase;
        public int Percent;
        public double LatencyMs;
        public double JitterMs;
        public double DownloadMbps;
        public double UploadMbps;
        public double CurrentMbps;
        public string Message;
        public string Server;
    }

    public sealed class SpeedTestResult
    {
        public bool Success;
        public bool Cancelled;
        public string Error;
        public double LatencyMs;
        public double JitterMs;
        public double DownloadMbps;
        public double UploadMbps;
        public long DownloadedBytes;
        public long UploadedBytes;
        public string Server;
    }

    /// <summary>
    /// Measures HTTP latency / jitter plus multi-stream download and approximate
    /// upload throughput. Server selection and the parallel download design follow
    /// the approach used by speedtest-go, LibreSpeed and OpenSpeedTest: probe
    /// candidate servers, pick the lowest-latency one, then use several concurrent
    /// streams for download. Runs on a background thread; the UI polls snapshots.
    /// </summary>
    public sealed class SpeedTestRunner : IDisposable
    {
        private sealed class MirrorEndpoint
        {
            public string Label;
            public string Host;
            public string DownloadUrl;

            public MirrorEndpoint(string label, string host, string downloadUrl)
            {
                Label = label;
                Host = host;
                DownloadUrl = downloadUrl;
            }
        }

        private sealed class DownloadState
        {
            public string Url;
            public long Bytes;
            public volatile bool Stop;
            public Exception LastError;
        }

        // Domestic public mirrors verified to serve the Ubuntu ls-lR.gz index with Range support.
        private static readonly MirrorEndpoint[] Mirrors = new MirrorEndpoint[]
        {
            new MirrorEndpoint("阿里云镜像", "mirrors.aliyun.com", "https://mirrors.aliyun.com/ubuntu/ls-lR.gz"),
            new MirrorEndpoint("清华大学镜像", "mirrors.tuna.tsinghua.edu.cn", "https://mirrors.tuna.tsinghua.edu.cn/ubuntu/ls-lR.gz"),
            new MirrorEndpoint("腾讯云镜像", "mirrors.cloud.tencent.com", "https://mirrors.cloud.tencent.com/ubuntu/ls-lR.gz"),
            new MirrorEndpoint("华为云镜像", "mirrors.huaweicloud.com", "https://mirrors.huaweicloud.com/ubuntu/ls-lR.gz")
        };

        private const string UploadUrl = "https://httpbingo.org/post";
        private readonly int DownloadWindowMs;
        private readonly int UploadWindowMs;
        private readonly long DownloadMaxBytes;
        private readonly int DownloadStreams;
        private readonly int UploadBytes;
        private readonly bool LowDataMode;
        private readonly object _lock = new object();
        private readonly object _requestLock = new object();
        private readonly List<HttpWebRequest> _activeRequests = new List<HttpWebRequest>();
        private readonly ManualResetEvent _stop = new ManualResetEvent(false);
        private Thread _thread;
        private volatile bool _cancel;
        private bool _started;
        private bool _finished;
        private SpeedTestProgress _progress;
        private SpeedTestResult _result;

        public SpeedTestRunner() : this(false)
        {
        }

        public SpeedTestRunner(bool lowData)
        {
            LowDataMode = lowData;
            if (lowData)
            {
                DownloadWindowMs = 4000;
                UploadWindowMs = 7000;
                DownloadMaxBytes = 8L * 1024L * 1024L;
                DownloadStreams = 2;
                UploadBytes = 128 * 1024;
            }
            else
            {
                DownloadWindowMs = 8000;
                UploadWindowMs = 14000;
                DownloadMaxBytes = 40L * 1024L * 1024L;
                DownloadStreams = 4;
                UploadBytes = 256 * 1024;
            }
            _progress = new SpeedTestProgress
            {
                Phase = "准备中",
                Message = "正在准备测速…",
                Percent = 0
            };
        }

        public bool IsFinished
        {
            get { lock (_lock) { return _finished; } }
        }

        public SpeedTestProgress GetProgress()
        {
            lock (_lock)
            {
                return new SpeedTestProgress
                {
                    Phase = _progress.Phase,
                    Percent = _progress.Percent,
                    LatencyMs = _progress.LatencyMs,
                    JitterMs = _progress.JitterMs,
                    DownloadMbps = _progress.DownloadMbps,
                    UploadMbps = _progress.UploadMbps,
                    CurrentMbps = _progress.CurrentMbps,
                    Message = _progress.Message,
                    Server = _progress.Server
                };
            }
        }

        public SpeedTestResult GetResult()
        {
            lock (_lock) { return _result; }
        }

        public void Start()
        {
            lock (_lock)
            {
                if (_started) return;
                _started = true;
            }
            _thread = new Thread(Run);
            _thread.IsBackground = true;
            _thread.Name = "NetTraffic.SpeedTest";
            _thread.Start();
        }

        public void Cancel()
        {
            _cancel = true;
            _stop.Set();
            AbortActiveRequests();
        }

        private void Update(string phase, int percent, string message, double currentMbps)
        {
            lock (_lock)
            {
                _progress.Phase = phase;
                _progress.Percent = percent;
                _progress.Message = message;
                _progress.CurrentMbps = currentMbps;
            }
        }

        private void TrackRequest(HttpWebRequest request)
        {
            lock (_requestLock) { _activeRequests.Add(request); }
        }

        private void UntrackRequest(HttpWebRequest request)
        {
            if (request == null) return;
            lock (_requestLock)
            {
                _activeRequests.Remove(request);
            }
        }

        private void AbortActiveRequests()
        {
            HttpWebRequest[] snapshot;
            lock (_requestLock) { snapshot = _activeRequests.ToArray(); }
            foreach (HttpWebRequest request in snapshot)
            {
                try { request.Abort(); }
                catch (Exception) { }
            }
        }

        private void Run()
        {
            SpeedTestResult result = new SpeedTestResult();
            try
            {
                // TLS 1.2 is disabled by default on .NET Framework 4.0; enable it.
                try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; }
                catch (Exception) { }
                ServicePointManager.DefaultConnectionLimit = Math.Max(ServicePointManager.DefaultConnectionLimit, 16);
                // Disable "Expect: 100-continue" for the whole test; httpbingo and
                // some other echo endpoints reject the 100-continue upload path.
                ServicePointManager.Expect100Continue = false;

                Update("选择节点", 2, "正在选择最快的测速节点…", 0d);
                if (CheckCancel()) { FinishCancelled(result); return; }
                MirrorEndpoint mirror = SelectMirror();
                if (mirror == null)
                {
                    if (_cancel) { FinishCancelled(result); return; }
                    throw new WebException("无法连接任何测速服务器", WebExceptionStatus.ConnectFailure);
                }
                lock (_lock)
                {
                    _progress.Server = mirror.Label + " · " + mirror.Host;
                }
                result.Server = mirror.Label + " · " + mirror.Host;

                if (CheckCancel()) { FinishCancelled(result); return; }
                Update("延迟", 10, "正在测试网络延迟（HTTP 请求）…", 0d);
                double jitter;
                double latency = MeasureLatency(mirror, out jitter);
                if (CheckCancel()) { FinishCancelled(result); return; }
                result.LatencyMs = latency;
                result.JitterMs = jitter;
                lock (_lock)
                {
                    _progress.LatencyMs = latency;
                    _progress.JitterMs = jitter;
                }
                Update("延迟", 15,
                    "延迟 " + latency.ToString("0", CultureInfo.InvariantCulture) + " ms（抖动 " + jitter.ToString("0", CultureInfo.InvariantCulture) + " ms），开始测试下载速度…",
                    0d);

                if (CheckCancel()) { FinishCancelled(result); return; }
                long downloaded;
                double downloadMbps = MeasureDownload(mirror, out downloaded);
                if (CheckCancel()) { FinishCancelled(result); return; }
                result.DownloadedBytes = downloaded;
                result.DownloadMbps = downloadMbps;
                lock (_lock) { _progress.DownloadMbps = downloadMbps; }

                if (CheckCancel()) { FinishCancelled(result); return; }
                long uploaded = 0;
                double uploadMbps = 0d;
                bool uploadSkipped = false;
                try
                {
                    uploadMbps = MeasureUpload(downloadMbps, out uploaded);
                    result.UploadedBytes = uploaded;
                    result.UploadMbps = uploadMbps;
                    lock (_lock) { _progress.UploadMbps = uploadMbps; }
                }
                catch (Exception)
                {
                    if (_cancel) throw;
                    // The upload echo endpoint is an overseas public service and may
                    // be blocked or too slow. Keep the already measured download result
                    // and leave upload as unavailable instead of failing the whole test.
                    uploadMbps = 0d;
                    uploaded = 0;
                    uploadSkipped = true;
                    result.UploadedBytes = 0;
                    result.UploadMbps = 0d;
                    Update("上传", 99, "上传节点暂不可用，正在整理测速结果…", 0d);
                }

                if (CheckCancel()) { FinishCancelled(result); return; }
                result.LatencyMs = latency;
                result.JitterMs = jitter;
                result.DownloadMbps = downloadMbps;
                result.UploadMbps = uploadMbps;
                result.Success = true;
                string finalMessage = "测速完成 · 延迟 " + latency.ToString("0", CultureInfo.InvariantCulture) +
                    " ms / 抖动 " + jitter.ToString("0", CultureInfo.InvariantCulture) + " ms";
                if (uploadSkipped) finalMessage = "测速完成（上传节点暂不可用）";
                lock (_lock)
                {
                    _progress.Phase = "完成";
                    _progress.Percent = 100;
                    _progress.Message = finalMessage;
                    _progress.CurrentMbps = 0d;
                    _progress.LatencyMs = latency;
                    _progress.JitterMs = jitter;
                    _progress.DownloadMbps = downloadMbps;
                    _progress.UploadMbps = uploadMbps;
                    _result = result;
                    _finished = true;
                }
            }
            catch (Exception ex)
            {
                if (_cancel)
                {
                    FinishCancelled(result);
                    return;
                }
                result.Success = false;
                result.Error = FriendlyError(ex);
                lock (_lock)
                {
                    _progress.Phase = "失败";
                    _progress.Message = result.Error;
                    _result = result;
                    _finished = true;
                }
            }
        }

        private void FinishCancelled(SpeedTestResult result)
        {
            result.Cancelled = true;
            lock (_lock)
            {
                _progress.Phase = "已停止";
                _progress.Message = "测速已停止";
                _result = result;
                _finished = true;
            }
        }

        private bool CheckCancel()
        {
            return _cancel;
        }

        private static string FriendlyError(Exception ex)
        {
            WebException web = ex as WebException;
            if (web != null)
            {
                if (web.Status == WebExceptionStatus.Timeout) return "测速超时，请检查网络连接后重试";
                if (web.Status == WebExceptionStatus.NameResolutionFailure) return "无法解析测速服务器地址";
                if (web.Status == WebExceptionStatus.ConnectFailure) return "无法连接测速服务器";
                return "测速失败：" + web.Message;
            }
            return "测速失败：" + ex.Message;
        }

        private HttpWebRequest BuildRequest(string url, int timeoutMs, string method)
        {
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = method;
            request.UserAgent = "Netflow/0.6.4";
            request.Timeout = timeoutMs;
            request.ReadWriteTimeout = timeoutMs;
            request.KeepAlive = false;
            request.AllowAutoRedirect = true;
            request.AutomaticDecompression = DecompressionMethods.None;
            request.ServicePoint.Expect100Continue = false;
            TrackRequest(request);
            return request;
        }

        /// <summary>
        /// Ranks candidate mirrors by a warmed-up HTTP Range request (the approach
        /// used by speed test servers for ping-based server selection) and returns
        /// the lowest-latency reachable mirror.
        /// </summary>
        private MirrorEndpoint SelectMirror()
        {
            MirrorEndpoint best = null;
            double bestMs = double.MaxValue;
            foreach (MirrorEndpoint mirror in Mirrors)
            {
                if (CheckCancel()) return null;
                Update("选择节点", 4, "正在选择测速节点（" + mirror.Label + "）…", 0d);
                double ms = ProbeMirror(mirror);
                if (ms > 0d && ms < bestMs)
                {
                    bestMs = ms;
                    best = mirror;
                }
            }
            return best;
        }

        private double ProbeMirror(MirrorEndpoint mirror)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (CheckCancel()) return -1d;
                HttpWebRequest request = null;
                try
                {
                    request = BuildRequest(mirror.DownloadUrl, 6000, "GET");
                    request.KeepAlive = true;
                    request.AddRange(0, 1023);
                    Stopwatch sw = Stopwatch.StartNew();
                    using (WebResponse response = request.GetResponse())
                    using (Stream stream = response.GetResponseStream())
                    {
                        if (stream != null)
                        {
                            byte[] small = new byte[256];
                            while (stream.Read(small, 0, small.Length) > 0) { }
                        }
                    }
                    sw.Stop();
                    UntrackRequest(request);
                    request = null;
                    if (attempt == 0)
                    {
                        continue;
                    }
                    // The second request reuses the connection, so it reflects
                    // HTTP latency without the one-time DNS/TLS handshake cost.
                    return sw.Elapsed.TotalMilliseconds;
                }
                catch (Exception)
                {
                    if (request != null)
                    {
                        try { request.Abort(); }
                        catch (Exception) { }
                        UntrackRequest(request);
                    }
                    return -1d;
                }
            }
            return -1d;
        }

        private double MeasureLatency(MirrorEndpoint mirror, out double jitter)
        {
            jitter = 0d;
            const int sampleTarget = 4;
            double[] samples = new double[sampleTarget];
            int count = 0;
            // One warm-up request establishes/reuses the TLS connection; four
            // measured requests then yield average latency and mean jitter.
            for (int i = 0; i < sampleTarget + 1; i++)
            {
                if (CheckCancel()) return 0d;
                HttpWebRequest request = null;
                try
                {
                    request = BuildRequest(mirror.DownloadUrl, 8000, "GET");
                    request.KeepAlive = true;
                    request.AddRange(0, 1023);
                    Stopwatch sw = Stopwatch.StartNew();
                    using (WebResponse response = request.GetResponse())
                    using (Stream stream = response.GetResponseStream())
                    {
                        if (stream != null)
                        {
                            byte[] small = new byte[256];
                            while (stream.Read(small, 0, small.Length) > 0) { }
                        }
                    }
                    sw.Stop();
                    if (i > 0 && count < sampleTarget)
                    {
                        samples[count] = sw.Elapsed.TotalMilliseconds;
                        count++;
                        lock (_lock)
                        {
                            _progress.Message = "正在测试网络延迟（" + count + "/" + sampleTarget + "）…";
                            _progress.CurrentMbps = 0d;
                        }
                    }
                }
                finally
                {
                    UntrackRequest(request);
                }
            }
            if (count == 0) return 0d;
            double sum = 0d;
            for (int i = 0; i < count; i++) sum += samples[i];
            double average = sum / count;
            if (count > 1)
            {
                double differences = 0d;
                for (int i = 1; i < count; i++) differences += Math.Abs(samples[i] - samples[i - 1]);
                jitter = differences / (count - 1);
            }
            lock (_lock)
            {
                _progress.LatencyMs = average;
                _progress.JitterMs = jitter;
            }
            return average;
        }

        private void DownloadWorker(object argument)
        {
            DownloadState state = (DownloadState)argument;
            byte[] buffer = new byte[64 * 1024];
            while (!state.Stop && !_cancel)
            {
                HttpWebRequest request = null;
                try
                {
                    request = BuildRequest(state.Url, 15000, "GET");
                    request.KeepAlive = false;
                    using (WebResponse response = request.GetResponse())
                    using (Stream stream = response.GetResponseStream())
                    {
                        if (stream == null) throw new IOException("测速服务器未返回数据");
                        while (!state.Stop && !_cancel)
                        {
                            int read = stream.Read(buffer, 0, buffer.Length);
                            if (read <= 0) break;
                            Interlocked.Add(ref state.Bytes, read);
                            if (Interlocked.Read(ref state.Bytes) >= DownloadMaxBytes)
                            {
                                state.Stop = true;
                                break;
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    if (!state.Stop && !_cancel)
                    {
                        state.LastError = ex;
                    }
                    break;
                }
                finally
                {
                    UntrackRequest(request);
                }
                // When a mirror closes a response early, restart a fresh request on
                // this worker while the time / byte budget still allows it.
            }
        }

        private double MeasureDownload(MirrorEndpoint mirror, out long totalBytes)
        {
            totalBytes = 0;
            DownloadState state = new DownloadState();
            state.Url = mirror.DownloadUrl;
            Thread[] threads = new Thread[DownloadStreams];
            for (int i = 0; i < threads.Length; i++)
            {
                threads[i] = new Thread(DownloadWorker);
                threads[i].IsBackground = true;
                threads[i].Name = "NetTraffic.SpeedTest.Download." + i;
            }
            Stopwatch sw = Stopwatch.StartNew();
            for (int i = 0; i < threads.Length; i++) threads[i].Start(state);

            long lastReport = -1;
            while (true)
            {
                if (_cancel) break;
                long bytes = Interlocked.Read(ref state.Bytes);
                long elapsed = sw.ElapsedMilliseconds;
                if (bytes >= DownloadMaxBytes || elapsed >= DownloadWindowMs) break;
                bool anyAlive = false;
                for (int i = 0; i < threads.Length; i++)
                {
                    if (threads[i].IsAlive) { anyAlive = true; break; }
                }
                if (!anyAlive) break;
                if (elapsed - lastReport >= 160)
                {
                    lastReport = elapsed;
                    double seconds = Math.Max(0.15, elapsed / 1000d);
                    double current = bytes * 8d / 1000000d / seconds;
                    int percent = 16 + (int)Math.Min(38d, elapsed / (double)DownloadWindowMs * 38d);
                    Update("下载", percent,
                        "正在测试下载速度（" + DownloadStreams + " 连接并发）… " + current.ToString("0.0", CultureInfo.InvariantCulture) + " Mbps",
                        current);
                    lock (_lock) { _progress.DownloadMbps = current; }
                }
                Thread.Sleep(40);
            }
            state.Stop = true;
            AbortActiveRequests();
            for (int i = 0; i < threads.Length; i++)
            {
                try { threads[i].Join(1500); }
                catch (Exception) { }
            }
            sw.Stop();
            totalBytes = Interlocked.Read(ref state.Bytes);
            if (_cancel) return 0d;
            if (totalBytes < 32 * 1024)
            {
                Exception lastError = state.LastError;
                if (lastError != null) throw lastError;
                throw new IOException("下载数据过少，测速结果不可用");
            }
            double totalSeconds = Math.Max(0.05, sw.Elapsed.TotalSeconds);
            double mbps = totalBytes * 8d / 1000000d / totalSeconds;
            Update("下载", 55, "下载测试完成，开始测试上传速度（仅供参考）…", 0d);
            lock (_lock) { _progress.DownloadMbps = mbps; }
            return mbps;
        }

        private double MeasureUpload(double downloadMbps, out long totalBytes)
        {
            int uploadBytes = UploadBytes;
            totalBytes = uploadBytes;

            HttpWebRequest request = BuildRequest(UploadUrl, 18000, "POST");
            try
            {
                Update("上传", 56, "正在测试上传速度（仅供参考）…", 0d);
                // httpbingo rejects octet-stream bodies with HTTP 400; text/plain is accepted.
                request.ContentType = "text/plain";
                request.ContentLength = uploadBytes;
                request.AllowWriteStreamBuffering = false;
                Stopwatch sw = Stopwatch.StartNew();
                long written = 0;
                long lastReport = 0;
                byte[] buffer = new byte[64 * 1024];
                for (int i = 0; i < buffer.Length; i++) buffer[i] = (byte)(i * 31 + 7);

                using (Stream stream = request.GetRequestStream())
                {
                    while (written < uploadBytes)
                    {
                        if (CheckCancel()) break;
                        if (sw.ElapsedMilliseconds >= UploadWindowMs) throw new WebException("上传超时", WebExceptionStatus.Timeout);
                        int chunk = (int)Math.Min(buffer.Length, uploadBytes - written);
                        stream.Write(buffer, 0, chunk);
                        written += chunk;
                        long elapsed = sw.ElapsedMilliseconds;
                        if (elapsed - lastReport >= 160)
                        {
                            lastReport = elapsed;
                            double seconds = Math.Max(0.15, sw.Elapsed.TotalSeconds);
                            double current = written * 8d / 1000000d / seconds;
                            int percent = 56 + (int)Math.Min(43d, (double)written / uploadBytes * 43d);
                            Update("上传", percent,
                                "正在测试上传速度（仅供参考）… " + current.ToString("0.0", CultureInfo.InvariantCulture) + " Mbps",
                                current);
                            lock (_lock) { _progress.UploadMbps = current; }
                        }
                    }
                }
                if (_cancel) return 0d;
                using (WebResponse response = request.GetResponse())
                {
                    using (Stream stream = response.GetResponseStream())
                    {
                        if (stream != null)
                        {
                            byte[] drain = new byte[512];
                            try { while (stream.Read(drain, 0, drain.Length) > 0) { } }
                            catch (Exception) { }
                        }
                    }
                }
                sw.Stop();
                double seconds2 = Math.Max(0.05, sw.Elapsed.TotalSeconds);
                double mbps = written * 8d / 1000000d / seconds2;
                totalBytes = written;
                lock (_lock) { _progress.UploadMbps = mbps; }
                return mbps;
            }
            finally
            {
                UntrackRequest(request);
            }
        }

        public void Dispose()
        {
            Cancel();
            try { if (_thread != null && _thread.IsAlive) _thread.Join(1500); }
            catch (Exception) { }
            _stop.Close();
        }
    }
}
