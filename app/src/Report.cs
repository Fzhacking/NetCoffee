using System;
using System.Collections.Generic;
using System.Linq;

namespace NetCoffee
{
    public class ReportTile
    {
        public string Label, Value, Sub;
        public string Tone;   // good, warn, bad, down, up, plain, hint
    }

    /// <summary>Everything the History window shows for one range. Also what the PDF report is built from.</summary>
    public class ReportData
    {
        public int RangeDays;                 // 0 = today, 7, 30, -1 = everything
        public string RangeName;
        public DateTime RangeStart, RangeEnd;
        public int LogRowCount;
        public List<ReportTile> Tiles = new List<ReportTile>();
        public List<LogRow> Speed = new List<LogRow>(), Checks = new List<LogRow>();   // oldest first
        public List<OutageRow> Outages = new List<OutageRow>();                         // oldest first
        public List<IpRow> Ips = new List<IpRow>();                                     // oldest first

        /// <summary>"HH:mm" for short ranges, with the date for longer ones.</summary>
        public string TimeFormat { get { return (RangeEnd - RangeStart).TotalHours <= 36 ? "HH:mm" : "dd MMM HH:mm"; } }
    }

    public static class ReportBuilder
    {
        public const string TimeFmt = "yyyy-MM-dd HH:mm:ss";

        public static ReportData Build(List<LogRow> all, int rangeDays, DateTime now)
        {
            var d = new ReportData { RangeDays = rangeDays, RangeEnd = now };
            d.RangeName = rangeDays == 0 ? "Today" : rangeDays > 0 ? "Last " + rangeDays + " days" : "All data";
            if (rangeDays == 0) d.RangeStart = now.Date;
            else if (rangeDays > 0) d.RangeStart = now.AddDays(-rangeDays);
            else d.RangeStart = all.Count > 0 ? all.Min(r => r.Time) : now.Date;

            var rows = all.Where(r => r.Time >= d.RangeStart && r.Time <= d.RangeEnd).OrderBy(r => r.Time).ToList();
            d.LogRowCount = rows.Count;
            d.Checks = rows.Where(r => r.Type == "check").ToList();
            d.Speed = rows.Where(r => r.Type == "speed").ToList();
            var okSpeed = d.Speed.Where(r => r.Down.HasValue).ToList();
            int failedSpeed = d.Speed.Count - okSpeed.Count;

            // outages: a run of non-Online checks, ended by the next Online check
            double downtime = 0;
            DateTime? start = null; int failed = 0; bool anyOffline = false;
            foreach (var c in d.Checks)
            {
                if (c.Status != "Online")
                {
                    if (!start.HasValue) { start = c.Time; failed = 0; anyOffline = false; }
                    failed++;
                    if (c.Status == "Offline") anyOffline = true;
                }
                else if (start.HasValue)
                {
                    double sec = (c.Time - start.Value).TotalSeconds;
                    downtime += sec;
                    d.Outages.Add(new OutageRow { Started = start.Value.ToString(TimeFmt), Ended = c.Time.ToString(TimeFmt), Duration = Util.FormatDuration(sec), Worst = anyOffline ? "Offline" : "Limited", FailedChecks = failed });
                    start = null;
                }
            }
            if (start.HasValue)
            {
                double sec = (now - start.Value).TotalSeconds;
                downtime += sec;
                d.Outages.Add(new OutageRow { Started = start.Value.ToString(TimeFmt), Ended = "ongoing", Duration = Util.FormatDuration(sec), Worst = anyOffline ? "Offline" : "Limited", FailedChecks = failed });
            }

            // IP / ISP changes (consecutive duplicates collapsed)
            string lastKey = null;
            foreach (var m in rows.Where(r => r.Type == "meta"))
            {
                var md = LogReader.ParseMeta(m.Note);
                string ip = Get(md, "ip"), isp = Get(md, "isp"), loc = Get(md, "loc");
                string key = ip + "|" + isp;
                if (key == lastKey) continue;
                lastKey = key;
                d.Ips.Add(new IpRow { Since = m.Time.ToString(TimeFmt), Ip = ip, Isp = isp, Location = loc });
            }
            var lastMeta = all.Where(r => r.Type == "meta").OrderBy(r => r.Time).LastOrDefault();
            var lastMetaD = lastMeta != null ? LogReader.ParseMeta(lastMeta.Note) : new Dictionary<string, string>();

            // summary tiles
            int checks = d.Checks.Count, online = d.Checks.Count(c => c.Status == "Online");
            var pings = d.Checks.Where(c => c.Ping.HasValue).Select(c => c.Ping.Value).ToList();
            var jitters = okSpeed.Where(s => s.Jitter.HasValue).Select(s => s.Jitter.Value).ToList();
            double uptime = checks > 0 ? 100.0 * online / checks : 0;
            Tile(d, "UPTIME", checks > 0 ? uptime.ToString("N1") + "%" : "--", checks.ToString("N0") + " checks",
                checks == 0 ? "hint" : uptime >= 99 ? "good" : uptime >= 95 ? "warn" : "bad");
            Tile(d, "OUTAGES", d.Outages.Count.ToString(), downtime > 0 ? Util.FormatDuration(downtime) + " offline" : "no downtime",
                d.Outages.Count == 0 ? "good" : "bad");
            Tile(d, "DOWNLOAD", okSpeed.Count > 0 ? Util.FormatMbps(okSpeed.Average(s => s.Down.Value)) + " Mbps" : "--",
                okSpeed.Count > 0 ? "min " + Util.FormatMbps(okSpeed.Min(s => s.Down.Value)) + "  max " + Util.FormatMbps(okSpeed.Max(s => s.Down.Value)) : "no tests", "down");
            var okUp = okSpeed.Where(s => s.Up.HasValue).ToList();
            Tile(d, "UPLOAD", okUp.Count > 0 ? Util.FormatMbps(okUp.Average(s => s.Up.Value)) + " Mbps" : "--",
                okUp.Count > 0 ? "min " + Util.FormatMbps(okUp.Min(s => s.Up.Value)) + "  max " + Util.FormatMbps(okUp.Max(s => s.Up.Value)) : "no tests", "up");
            Tile(d, "PING", pings.Count > 0 ? pings.Average().ToString("0") + " ms" : "--",
                (pings.Count > 0 ? "max " + pings.Max().ToString("0") + " ms" : "") + (jitters.Count > 0 ? "   jitter " + jitters.Average().ToString("0.#") + " ms" : ""), "plain");
            Tile(d, "SPEED TESTS", okSpeed.Count.ToString("N0"), failedSpeed > 0 ? failedSpeed + " failed" : "none failed", "plain");
            Tile(d, "PUBLIC IP", Get(lastMetaD, "ip").Length > 0 ? Get(lastMetaD, "ip") : "--",
                Get(lastMetaD, "isp").Length > 0 ? Get(lastMetaD, "isp") : "(appears after the first speed test)", "plain");
            return d;
        }

        static void Tile(ReportData d, string label, string value, string sub, string tone)
        {
            d.Tiles.Add(new ReportTile { Label = label, Value = value, Sub = sub, Tone = tone });
        }

        static string Get(Dictionary<string, string> d, string k) { string v; return d.TryGetValue(k, out v) ? v : ""; }

        public static double NiceMax(double v)
        {
            if (v <= 0) return 10;
            double mag = Math.Pow(10, Math.Floor(Math.Log10(v)));
            double n = v / mag;
            double step = n <= 1 ? 1 : n <= 2 ? 2 : n <= 5 ? 5 : 10;
            return step * mag;
        }

        /// <summary>Worst status per bucket across the range: 0 no data, 1 online, 2 limited, 3 offline.</summary>
        public static int[] TimelineLevels(List<LogRow> checks, DateTime rangeStart, DateTime rangeEnd, int buckets)
        {
            buckets = Math.Max(1, buckets);
            var level = new int[buckets];
            long x0 = rangeStart.Ticks, x1 = rangeEnd.Ticks;
            if (x1 <= x0) x1 = x0 + TimeSpan.TicksPerMinute;
            double ticksPerBucket = (double)(x1 - x0) / buckets;
            for (int i = 0; i < checks.Count; i++)
            {
                var c = checks[i];
                int lv = c.Status == "Online" ? 1 : c.Status == "Limited" ? 2 : 3;
                long segEnd = i + 1 < checks.Count ? checks[i + 1].Time.Ticks : Math.Min(x1, c.Time.Ticks + TimeSpan.TicksPerMinute * 5);
                segEnd = Math.Min(segEnd, c.Time.Ticks + TimeSpan.TicksPerMinute * 5);   // longer gaps stay grey
                int b0 = (int)((c.Time.Ticks - x0) / ticksPerBucket), b1 = (int)((segEnd - x0) / ticksPerBucket);
                b0 = Math.Max(0, Math.Min(buckets - 1, b0)); b1 = Math.Max(b0, Math.Min(buckets - 1, b1));
                for (int b = b0; b <= b1; b++) if (lv > level[b]) level[b] = lv;
            }
            return level;
        }

        /// <summary>
        /// Connectivity checks collapsed into periods of one status: From, To, Status, Duration, Checks, Avg ping.
        /// A gap of more than 5 minutes (app not running) also ends a period. Oldest first.
        /// </summary>
        public static List<string[]> CheckPeriods(List<LogRow> checks)
        {
            var list = new List<string[]>();
            int i = 0;
            while (i < checks.Count)
            {
                int j = i;
                double pingSum = 0; int pingN = 0;
                while (j < checks.Count && checks[j].Status == checks[i].Status && (j == i || (checks[j].Time - checks[j - 1].Time).TotalMinutes <= 5))
                {
                    if (checks[j].Ping.HasValue) { pingSum += checks[j].Ping.Value; pingN++; }
                    j++;
                }
                DateTime from = checks[i].Time, to = checks[j - 1].Time;
                list.Add(new[] { from.ToString(TimeFmt), to.ToString(TimeFmt), checks[i].Status, Util.FormatDuration((to - from).TotalSeconds),
                    (j - i).ToString("N0"), pingN > 0 ? (pingSum / pingN).ToString("0") + " ms" : "--" });
                i = j;
            }
            return list;
        }
    }
}
