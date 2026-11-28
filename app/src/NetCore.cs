using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace NetCoffee
{
    public class ConnResult
    {
        public string Status;   // "Online" | "Limited" | "Offline"
        public int? PingMs;
        public DateTime Time;
    }

    public class SpeedResult
    {
        public DateTime Time;
        public double? Down, Up;        // Mbps
        public double? Latency, Jitter; // ms
        public string Server;           // "Cloudflare" | "Backup"
        public string Error;
    }

    public class MetaInfo
    {
        public string Ip, Isp, City, Country;
        public string Location
        {
            get
            {
                var parts = new List<string>();
                if (!string.IsNullOrEmpty(City)) parts.Add(City);
                if (!string.IsNullOrEmpty(Country)) parts.Add(Country);
                return string.Join(", ", parts);
            }
        }
    }

    class RateLimitedException : Exception
    {
        public RateLimitedException() : base("RATE_LIMITED") { }
    }

    /// <summary>Network measurements. Mirrors NetCoffee.Core.ps1.</summary>
    public static class NetCore
    {
        // Primary speed server: Cloudflare. It rate-limits clients that test too often (HTTP 429);
        // after a 429 the primary is rested for a cooldown and the backup server is used instead.
        const int CfCooldownMinutes = 10;
        static DateTime cfCooldownUntil = DateTime.MinValue;

        // Backup mirrors. The fastest-responding one is picked the first time it is needed and then reused.
        static readonly string[] BackupDownloadMirrors = {
            "https://sin-speed.hetzner.com/100MB.bin", "https://nbg1-speed.hetzner.com/100MB.bin", "https://ash-speed.hetzner.com/100MB.bin" };
        static readonly string[] BackupUploadMirrors = {
            "https://fra.speedtest.clouvider.net/backend/empty.php", "https://lon.speedtest.clouvider.net/backend/empty.php",
            "https://nyc.speedtest.clouvider.net/backend/empty.php", "https://la.speedtest.clouvider.net/backend/empty.php" };
        static string backupDown, backupUp;

        static NetCore()
        {
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
        }

        static HttpClient NewHttp(int timeoutSec)
        {
            var c = new HttpClient();
            c.Timeout = TimeSpan.FromSeconds(timeoutSec);
            c.DefaultRequestHeaders.UserAgent.ParseAdd("NetCoffee/1.1");
            return c;
        }

        public static int? PingMs(string target, int timeoutMs)
        {
            try
            {
                using (var p = new Ping())
                {
                    var r = p.Send(target, timeoutMs);
                    if (r != null && r.Status == IPStatus.Success) return (int)r.RoundtripTime;
                }
            }
            catch { }
            return null;
        }

        static int? TcpMs(string host, int port, int timeoutMs)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                using (var c = new TcpClient())
                {
                    var t = c.ConnectAsync(host, port);
                    if (t.Wait(timeoutMs) && c.Connected) return (int)sw.ElapsedMilliseconds;
                }
            }
            catch { }
            return null;
        }

        static bool HttpReach()
        {
            try
            {
                using (var c = NewHttp(6))
                {
                    string body = c.GetStringAsync("http://www.msftconnecttest.com/connecttest.txt").GetAwaiter().GetResult();
                    if (body.Contains("Microsoft Connect Test")) return true;
                }
            }
            catch { }
            try
            {
                using (var c = NewHttp(6))
                {
                    var r = c.GetAsync("https://www.google.com/generate_204").GetAwaiter().GetResult();
                    return (int)r.StatusCode == 204;
                }
            }
            catch { return false; }
        }

        public static ConnResult TestConnectivity()
        {
            int? ping = PingMs("1.1.1.1", 2000);
            if (!ping.HasValue) ping = PingMs("8.8.8.8", 2000);
            int? tcp = null;
            if (!ping.HasValue)
            {
                tcp = TcpMs("1.1.1.1", 443, 3000);
                if (!tcp.HasValue) tcp = TcpMs("8.8.8.8", 443, 3000);
            }
            bool reachable = ping.HasValue || tcp.HasValue;
            bool web = reachable && HttpReach();
            return new ConnResult
            {
                Status = web ? "Online" : (reachable ? "Limited" : "Offline"),
                PingMs = ping.HasValue ? ping : tcp,
                Time = DateTime.Now
            };
        }

        static void MeasureLatency(int count, out double? avg, out double? jitter)
        {
            var vals = new List<int>();
            for (int i = 0; i < count; i++)
            {
                int? m = PingMs("1.1.1.1", 1500);
                if (m.HasValue) vals.Add(m.Value);
                Thread.Sleep(100);
            }
            if (vals.Count == 0) { avg = null; jitter = null; return; }
            double sum = 0; foreach (int v in vals) sum += v;
            double j = 0;
            if (vals.Count > 1)
            {
                for (int i = 1; i < vals.Count; i++) j += Math.Abs(vals[i] - vals[i - 1]);
                j /= (vals.Count - 1);
            }
            avg = Math.Round(sum / vals.Count, 1);
            jitter = Math.Round(j, 1);
        }

        public static string CurrentServer()
        {
            return DateTime.Now < cfCooldownUntil ? "Backup" : "Cloudflare";
        }

        static string SelectFastestMirror(string[] urls)
        {
            string best = null; long bestMs = long.MaxValue;
            foreach (string u in urls)
            {
                try
                {
                    using (var c = NewHttp(6))
                    {
                        var sw = Stopwatch.StartNew();
                        using (var r = c.GetAsync(u, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult()) { sw.Stop(); }
                        if (sw.ElapsedMilliseconds < bestMs) { bestMs = sw.ElapsedMilliseconds; best = u; }
                    }
                }
                catch { }
            }
            return best ?? urls[0];
        }

        static string BackupDownloadUrl()
        {
            if (backupDown == null) backupDown = SelectFastestMirror(BackupDownloadMirrors);
            return backupDown;
        }
        static string BackupUploadUrl()
        {
            if (backupUp == null) backupUp = SelectFastestMirror(BackupUploadMirrors);
            return backupUp;
        }

        static void AssertNotRateLimited(HttpResponseMessage r)
        {
            if ((int)r.StatusCode == 429)
            {
                cfCooldownUntil = DateTime.Now.AddMinutes(CfCooldownMinutes);
                throw new RateLimitedException();
            }
            r.EnsureSuccessStatusCode();
        }

        static double Download(string server, long bytes)
        {
            string url = server == "Cloudflare" ? "https://speed.cloudflare.com/__down?bytes=" + bytes : BackupDownloadUrl();
            using (var c = NewHttp(45))
            {
                var resp = c.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult();
                AssertNotRateLimited(resp);
                using (var s = resp.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
                {
                    var buf = new byte[131072];
                    long total = 0; int n;
                    var sw = Stopwatch.StartNew();
                    while ((n = s.Read(buf, 0, buf.Length)) > 0)
                    {
                        total += n;
                        if (server != "Cloudflare" && total >= bytes) break;   // backup files are fixed-size
                    }
                    sw.Stop();
                    double sec = Math.Max(sw.Elapsed.TotalSeconds, 0.001);
                    return total * 8.0 / sec / 1e6;
                }
            }
        }

        static double Upload(string server, long bytes)
        {
            string url = server == "Cloudflare" ? "https://speed.cloudflare.com/__up" : BackupUploadUrl();
            using (var c = NewHttp(45))
            {
                var data = new byte[bytes];
                new Random().NextBytes(data);
                var content = new ByteArrayContent(data);
                content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                var sw = Stopwatch.StartNew();
                var resp = c.PostAsync(url, content).GetAwaiter().GetResult();
                sw.Stop();
                AssertNotRateLimited(resp);
                double sec = Math.Max(sw.Elapsed.TotalSeconds, 0.001);
                return bytes * 8.0 / sec / 1e6;
            }
        }

        public static SpeedResult SpeedTest(long downBytes, long upBytes)
        {
            var r = new SpeedResult { Time = DateTime.Now, Server = CurrentServer() };
            try
            {
                double? lat, jit;
                MeasureLatency(5, out lat, out jit);
                r.Latency = lat; r.Jitter = jit;
                try { r.Down = Math.Round(Download(r.Server, downBytes), 1); }
                catch (RateLimitedException) { r.Server = "Backup"; r.Down = Math.Round(Download("Backup", downBytes), 1); }
                try { r.Up = Math.Round(Upload(r.Server, upBytes), 1); }
                catch (RateLimitedException) { r.Server = "Backup"; r.Up = Math.Round(Upload("Backup", upBytes), 1); }
            }
            catch (Exception ex)
            {
                r.Error = ex.GetBaseException().Message;
            }
            return r;
        }

        public static MetaInfo GetMeta()
        {
            try
            {
                using (var c = NewHttp(8))
                {
                    string json = c.GetStringAsync("https://ipinfo.io/json").GetAwaiter().GetResult();
                    var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
                    var m = new MetaInfo();
                    object v;
                    if (d.TryGetValue("ip", out v)) m.Ip = Convert.ToString(v);
                    if (d.TryGetValue("org", out v)) m.Isp = Regex.Replace(Convert.ToString(v), @"^AS\d+\s+", "");
                    if (d.TryGetValue("city", out v)) m.City = Convert.ToString(v);
                    if (d.TryGetValue("country", out v)) m.Country = Convert.ToString(v);
                    return m;
                }
            }
            catch { return null; }
        }

        /// <summary>
        /// Appends one CSV row. Columns: timestamp,type,status,ping_ms,jitter_ms,down_mbps,up_mbps,note
        /// Row types: check (status + ping), speed (latency/jitter/down/up), meta ("ip=..;isp=..;loc=..").
        /// </summary>
        public static void Log(string path, string type, string status, object ping, object jitter, object down, object up, string note)
        {
            using (var m = new Mutex(false, @"Local\NetCoffee_Log"))
            {
                bool got = false;
                try
                {
                    got = m.WaitOne(3000);
                    if (!File.Exists(path))
                        File.WriteAllText(path, "timestamp,type,status,ping_ms,jitter_ms,down_mbps,up_mbps,note\r\n");
                    string line = string.Format("{0},{1},{2},{3},{4},{5},{6},\"{7}\"\r\n",
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), type, status,
                        Fmt(ping), Fmt(jitter), Fmt(down), Fmt(up), (note ?? "").Replace("\"", "\"\""));
                    File.AppendAllText(path, line);
                }
                catch { }
                finally { if (got) { try { m.ReleaseMutex(); } catch { } } }
            }
        }

        static string Fmt(object v)
        {
            if (v == null) return "";
            return Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
