using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace NetCoffee
{
    public class SpeedRow
    {
        public string Time { get; set; }
        public double? Down { get; set; }
        public double? Up { get; set; }
        public double? Ping { get; set; }
        public double? Jitter { get; set; }
        public string Status { get; set; }
        public string Note { get; set; }
    }
    public class OutageRow
    {
        public string Started { get; set; }
        public string Ended { get; set; }
        public string Duration { get; set; }
        public string Worst { get; set; }
        public int FailedChecks { get; set; }
    }
    public class IpRow
    {
        public string Since { get; set; }
        public string Ip { get; set; }
        public string Isp { get; set; }
        public string Location { get; set; }
    }
    public class CheckRow
    {
        public string Time { get; set; }
        public string Status { get; set; }
        public double? Ping { get; set; }
    }

    /// <summary>The History app window: everything the widget has ever logged, filtered by range.</summary>
    public class HistoryWindow : Window
    {
        const string TimeFmt = "yyyy-MM-dd HH:mm:ss";

        int rangeDays;   // 0 = today, 7, 30, -1 = everything
        readonly Button[] rangeButtons;
        readonly TextBlock rangeInfo, chartInfo, tlStart, tlEnd;
        readonly UniformGrid tiles;
        readonly Canvas chart, timeline;
        readonly DataGrid speedGrid, outageGrid, ipGrid, checkGrid;
        readonly DispatcherTimer refresh;

        List<LogRow> all = new List<LogRow>();
        List<LogRow> checkRows = new List<LogRow>(), speedRows = new List<LogRow>();
        DateTime rangeStart, rangeEnd;

        static readonly Brush HintBrush = Frozen("#8899A6"), GridBrush = Frozen("#2A3139"), DownBrush = Frozen("#4FA3FF"),
            UpBrush = Frozen("#3DDC84"), OnlineBrush = Frozen("#3DDC84"), LimitedBrush = Frozen("#FFB547"), OfflineBrush = Frozen("#FF5C5C"),
            NoDataBrush = Frozen("#2A3139"), TileBrush = Frozen("#1A1F24"), TextBrush = Frozen("#E8EEF2");

        static Brush Frozen(string hex) { var b = (Brush)new BrushConverter().ConvertFromString(hex); b.Freeze(); return b; }

        public HistoryWindow(ImageSource icon)
        {
            Title = "NetCoffee - History";
            Width = 1000; Height = 740; MinWidth = 780; MinHeight = 540;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Frozen("#14181C");
            FontFamily = new FontFamily("Segoe UI");
            Icon = icon;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            var root = (FrameworkElement)Util.LoadXaml("NetCoffee.HistoryWindow.xaml");
            Content = root;
            rangeInfo = (TextBlock)root.FindName("RangeInfo");
            chartInfo = (TextBlock)root.FindName("ChartInfo");
            tlStart = (TextBlock)root.FindName("TimelineStart");
            tlEnd = (TextBlock)root.FindName("TimelineEnd");
            tiles = (UniformGrid)root.FindName("Tiles");
            chart = (Canvas)root.FindName("SpeedChart");
            timeline = (Canvas)root.FindName("Timeline");
            speedGrid = (DataGrid)root.FindName("SpeedGrid");
            outageGrid = (DataGrid)root.FindName("OutageGrid");
            ipGrid = (DataGrid)root.FindName("IpGrid");
            checkGrid = (DataGrid)root.FindName("CheckGrid");

            rangeButtons = new[] { (Button)root.FindName("RangeToday"), (Button)root.FindName("Range7"), (Button)root.FindName("Range30"), (Button)root.FindName("RangeAll") };
            int[] days = { 0, 7, 30, -1 };
            for (int i = 0; i < rangeButtons.Length; i++)
            {
                int d = days[i];
                rangeButtons[i].Click += (s, e) => { rangeDays = d; Apply(); };
            }
            ((Button)root.FindName("RefreshBtn")).Click += (s, e) => Reload();
            ((Button)root.FindName("OpenCsvBtn")).Click += (s, e) => { try { if (File.Exists(Config.LogPath)) Process.Start(Config.LogPath); } catch { } };
            ((Button)root.FindName("OpenFolderBtn")).Click += (s, e) => { try { Process.Start("explorer.exe", "\"" + Config.DataDir + "\""); } catch { } };

            chart.SizeChanged += (s, e) => DrawChart();
            timeline.SizeChanged += (s, e) => DrawTimeline();

            refresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
            refresh.Tick += (s, e) => Reload();
            Loaded += (s, e) => { Reload(); refresh.Start(); };
            Closed += (s, e) => refresh.Stop();
        }

        public void Reload()
        {
            try { all = LogReader.Read(Config.LogPath); }
            catch (Exception ex) { all = new List<LogRow>(); rangeInfo.Text = "Could not read log: " + ex.Message; }
            Apply();
        }

        void Apply()
        {
            int[] days = { 0, 7, 30, -1 };
            for (int i = 0; i < rangeButtons.Length; i++) rangeButtons[i].Tag = days[i] == rangeDays ? "active" : null;

            DateTime now = DateTime.Now;
            rangeEnd = now;
            if (rangeDays == 0) rangeStart = now.Date;
            else if (rangeDays > 0) rangeStart = now.AddDays(-rangeDays);
            else rangeStart = all.Count > 0 ? all.Min(r => r.Time) : now.Date;

            var rows = all.Where(r => r.Time >= rangeStart && r.Time <= rangeEnd).OrderBy(r => r.Time).ToList();
            checkRows = rows.Where(r => r.Type == "check").ToList();
            speedRows = rows.Where(r => r.Type == "speed").ToList();
            var okSpeed = speedRows.Where(r => r.Down.HasValue).ToList();
            var failedSpeed = speedRows.Count - okSpeed.Count;

            // outages: a run of non-Online checks, ended by the next Online check
            var outages = new List<OutageRow>();
            double downtime = 0;
            DateTime? start = null; int failed = 0; bool anyOffline = false;
            foreach (var c in checkRows)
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
                    outages.Add(new OutageRow { Started = start.Value.ToString(TimeFmt), Ended = c.Time.ToString(TimeFmt), Duration = Util.FormatDuration(sec), Worst = anyOffline ? "Offline" : "Limited", FailedChecks = failed });
                    start = null;
                }
            }
            if (start.HasValue)
            {
                double sec = (now - start.Value).TotalSeconds;
                downtime += sec;
                outages.Add(new OutageRow { Started = start.Value.ToString(TimeFmt), Ended = "ongoing", Duration = Util.FormatDuration(sec), Worst = anyOffline ? "Offline" : "Limited", FailedChecks = failed });
            }

            // IP / ISP changes (consecutive duplicates collapsed)
            var ipRows = new List<IpRow>();
            string lastKey = null;
            foreach (var m in rows.Where(r => r.Type == "meta"))
            {
                var d = LogReader.ParseMeta(m.Note);
                string ip = Get(d, "ip"), isp = Get(d, "isp"), loc = Get(d, "loc");
                string key = ip + "|" + isp;
                if (key == lastKey) continue;
                lastKey = key;
                ipRows.Add(new IpRow { Since = m.Time.ToString(TimeFmt), Ip = ip, Isp = isp, Location = loc });
            }
            var lastMeta = all.Where(r => r.Type == "meta").OrderBy(r => r.Time).LastOrDefault();
            var lastMetaD = lastMeta != null ? LogReader.ParseMeta(lastMeta.Note) : new Dictionary<string, string>();

            // tiles
            tiles.Children.Clear();
            int checks = checkRows.Count, online = checkRows.Count(c => c.Status == "Online");
            var pings = checkRows.Where(c => c.Ping.HasValue).Select(c => c.Ping.Value).ToList();
            var jitters = okSpeed.Where(s => s.Jitter.HasValue).Select(s => s.Jitter.Value).ToList();
            double uptime = checks > 0 ? 100.0 * online / checks : 0;
            AddTile("UPTIME", checks > 0 ? uptime.ToString("N1") + "%" : "--", checks.ToString("N0") + " checks",
                checks == 0 ? HintBrush : uptime >= 99 ? OnlineBrush : uptime >= 95 ? LimitedBrush : OfflineBrush);
            AddTile("OUTAGES", outages.Count.ToString(), downtime > 0 ? Util.FormatDuration(downtime) + " offline" : "no downtime",
                outages.Count == 0 ? OnlineBrush : OfflineBrush);
            AddTile("DOWNLOAD", okSpeed.Count > 0 ? Util.FormatMbps(okSpeed.Average(s => s.Down.Value)) + " Mbps" : "--",
                okSpeed.Count > 0 ? "min " + Util.FormatMbps(okSpeed.Min(s => s.Down.Value)) + "  max " + Util.FormatMbps(okSpeed.Max(s => s.Down.Value)) : "no tests", DownBrush);
            var okUp = okSpeed.Where(s => s.Up.HasValue).ToList();
            AddTile("UPLOAD", okUp.Count > 0 ? Util.FormatMbps(okUp.Average(s => s.Up.Value)) + " Mbps" : "--",
                okUp.Count > 0 ? "min " + Util.FormatMbps(okUp.Min(s => s.Up.Value)) + "  max " + Util.FormatMbps(okUp.Max(s => s.Up.Value)) : "no tests", UpBrush);
            AddTile("PING", pings.Count > 0 ? pings.Average().ToString("0") + " ms" : "--",
                (pings.Count > 0 ? "max " + pings.Max().ToString("0") + " ms" : "") + (jitters.Count > 0 ? "   jitter " + jitters.Average().ToString("0.#") + " ms" : ""), TextBrush);
            AddTile("SPEED TESTS", okSpeed.Count.ToString("N0"), failedSpeed > 0 ? failedSpeed + " failed" : "none failed", TextBrush);
            AddTile("PUBLIC IP", Get(lastMetaD, "ip").Length > 0 ? Get(lastMetaD, "ip") : "--",
                Get(lastMetaD, "isp").Length > 0 ? Get(lastMetaD, "isp") : "(appears after the first speed test)", TextBrush);
            tiles.Columns = tiles.Children.Count;

            // grids, newest first
            speedGrid.ItemsSource = speedRows.AsEnumerable().Reverse().Select(s => new SpeedRow
            {
                Time = s.Time.ToString(TimeFmt), Down = s.Down, Up = s.Up, Ping = s.Ping, Jitter = s.Jitter, Status = s.Status, Note = s.Note
            }).ToList();
            outageGrid.ItemsSource = outages.AsEnumerable().Reverse().ToList();
            ipGrid.ItemsSource = ipRows.AsEnumerable().Reverse().ToList();
            checkGrid.ItemsSource = checkRows.AsEnumerable().Reverse().Select(c => new CheckRow { Time = c.Time.ToString(TimeFmt), Status = c.Status, Ping = c.Ping }).ToList();

            string fmt = RangeFormat();
            rangeInfo.Text = string.Format("{0}  to  {1}   -   {2:N0} log rows", rangeStart.ToString(fmt), rangeEnd.ToString(fmt), rows.Count);
            DrawChart();
            DrawTimeline();
        }

        static string Get(Dictionary<string, string> d, string k) { string v; return d.TryGetValue(k, out v) ? v : ""; }

        string RangeFormat() { return (rangeEnd - rangeStart).TotalHours <= 36 ? "HH:mm" : "dd MMM HH:mm"; }

        void AddTile(string label, string value, string sub, Brush valueBrush)
        {
            var b = new Border { Background = TileBrush, CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(6, 0, 6, 0) };
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = label, Foreground = HintBrush, FontSize = 10, FontWeight = FontWeights.SemiBold });
            sp.Children.Add(new TextBlock { Text = value, Foreground = valueBrush, FontSize = 20, FontWeight = FontWeights.Light, Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
            sp.Children.Add(new TextBlock { Text = sub, Foreground = HintBrush, FontSize = 10, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = sub });
            b.Child = sp;
            tiles.Children.Add(b);
        }

        // ------------------------------------------------------------------ speed chart
        static double NiceMax(double v)
        {
            if (v <= 0) return 10;
            double mag = Math.Pow(10, Math.Floor(Math.Log10(v)));
            double n = v / mag;
            double step = n <= 1 ? 1 : n <= 2 ? 2 : n <= 5 ? 5 : 10;
            return step * mag;
        }

        void DrawChart()
        {
            chart.Children.Clear();
            double W = chart.ActualWidth, H = chart.ActualHeight;
            if (W < 60 || H < 40) return;
            const double L = 44, R = 12, T = 8, B = 22;
            var pts = speedRows.Where(r => r.Down.HasValue).ToList();
            double maxV = NiceMax(pts.Count > 0 ? pts.Max(p => Math.Max(p.Down ?? 0, p.Up ?? 0)) : 100);
            long x0 = rangeStart.Ticks, x1 = rangeEnd.Ticks;
            if (x1 <= x0) x1 = x0 + TimeSpan.TicksPerMinute;
            Func<DateTime, double> X = t => L + (double)(t.Ticks - x0) / (x1 - x0) * (W - L - R);
            Func<double, double> Y = v => T + (1 - v / maxV) * (H - T - B);

            for (int i = 0; i <= 4; i++)
            {
                double v = maxV * i / 4;
                chart.Children.Add(new Line { X1 = L, X2 = W - R, Y1 = Y(v), Y2 = Y(v), Stroke = GridBrush, StrokeThickness = 1 });
                var tb = new TextBlock { Text = v.ToString("0"), FontSize = 10, Foreground = HintBrush };
                Canvas.SetLeft(tb, 4); Canvas.SetTop(tb, Y(v) - 7);
                chart.Children.Add(tb);
            }
            string fmt = RangeFormat();
            foreach (double f in new[] { 0.0, 0.25, 0.5, 0.75, 1.0 })
            {
                var t = new DateTime((long)(x0 + (x1 - x0) * f));
                var tb = new TextBlock { Text = t.ToString(fmt), FontSize = 10, Foreground = HintBrush };
                tb.Measure(new Size(300, 30));
                double x = X(t) - (f == 0 ? 0 : f == 1 ? tb.DesiredSize.Width : tb.DesiredSize.Width / 2);
                Canvas.SetLeft(tb, x); Canvas.SetTop(tb, H - B + 5);
                chart.Children.Add(tb);
            }

            if (pts.Count == 0)
            {
                var tb = new TextBlock { Text = "No speed tests in this range yet", Foreground = HintBrush, FontSize = 12 };
                Canvas.SetLeft(tb, L + 10); Canvas.SetTop(tb, T + 10);
                chart.Children.Add(tb);
                chartInfo.Text = "";
                return;
            }
            DrawSeries(pts, p => p.Down, DownBrush, X, Y, "down");
            DrawSeries(pts, p => p.Up, UpBrush, X, Y, "up");
            chartInfo.Text = string.Format("blue download  -  green upload  -  {0} tests, scale 0-{1} Mbps", pts.Count, maxV.ToString("0"));
        }

        void DrawSeries(List<LogRow> pts, Func<LogRow, double?> sel, Brush brush, Func<DateTime, double> X, Func<double, double> Y, string name)
        {
            var poly = new Polyline { Stroke = brush, StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round };
            DateTime? prev = null;
            foreach (var p in pts)
            {
                double? v = sel(p);
                if (!v.HasValue) continue;
                if (prev.HasValue && (p.Time - prev.Value).TotalMinutes > 20)      // app was not running: break the line
                {
                    Flush(poly);
                    poly = new Polyline { Stroke = brush, StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round };
                }
                poly.Points.Add(new Point(X(p.Time), Y(v.Value)));
                prev = p.Time;
            }
            Flush(poly);
            if (pts.Count <= 120)
            {
                foreach (var p in pts)
                {
                    double? v = sel(p);
                    if (!v.HasValue) continue;
                    var dot = new Ellipse { Width = 6, Height = 6, Fill = brush, ToolTip = string.Format("{0}  {1} {2} Mbps", p.Time.ToString(TimeFmt), name, Util.FormatMbps(v)) };
                    Canvas.SetLeft(dot, X(p.Time) - 3); Canvas.SetTop(dot, Y(v.Value) - 3);
                    chart.Children.Add(dot);
                }
            }
        }

        void Flush(Polyline poly)
        {
            if (poly.Points.Count >= 2) chart.Children.Add(poly);
            else if (poly.Points.Count == 1)
            {
                var pt = poly.Points[0];
                var dot = new Ellipse { Width = 5, Height = 5, Fill = poly.Stroke };
                Canvas.SetLeft(dot, pt.X - 2.5); Canvas.SetTop(dot, pt.Y - 2.5);
                chart.Children.Add(dot);
            }
        }

        // ------------------------------------------------------------------ online/offline strip
        void DrawTimeline()
        {
            timeline.Children.Clear();
            double W = timeline.ActualWidth, H = timeline.ActualHeight;
            if (W < 10 || H < 4) return;
            timeline.Children.Add(new Rectangle { Width = W, Height = H, Fill = NoDataBrush, RadiusX = 3, RadiusY = 3 });
            string fmt = RangeFormat();
            tlStart.Text = rangeStart.ToString(fmt);
            tlEnd.Text = rangeEnd.ToString(fmt);
            if (checkRows.Count == 0) return;

            long x0 = rangeStart.Ticks, x1 = rangeEnd.Ticks;
            if (x1 <= x0) x1 = x0 + TimeSpan.TicksPerMinute;
            int buckets = Math.Max(1, (int)W);
            // worst status per pixel bucket: 0 none, 1 online, 2 limited, 3 offline
            var level = new int[buckets];
            var ticksPerBucket = (double)(x1 - x0) / buckets;
            for (int i = 0; i < checkRows.Count; i++)
            {
                var c = checkRows[i];
                int lv = c.Status == "Online" ? 1 : c.Status == "Limited" ? 2 : 3;
                long segEnd = i + 1 < checkRows.Count ? checkRows[i + 1].Time.Ticks : Math.Min(x1, c.Time.Ticks + TimeSpan.TicksPerMinute * 5);
                segEnd = Math.Min(segEnd, c.Time.Ticks + TimeSpan.TicksPerMinute * 5);   // longer gaps stay grey
                int b0 = (int)((c.Time.Ticks - x0) / ticksPerBucket), b1 = (int)((segEnd - x0) / ticksPerBucket);
                b0 = Math.Max(0, Math.Min(buckets - 1, b0)); b1 = Math.Max(b0, Math.Min(buckets - 1, b1));
                for (int b = b0; b <= b1; b++) if (lv > level[b]) level[b] = lv;
            }
            int runStart = 0;
            for (int b = 1; b <= buckets; b++)
            {
                if (b == buckets || level[b] != level[runStart])
                {
                    if (level[runStart] > 0)
                    {
                        double x = runStart * W / buckets, w = Math.Max(1, (b - runStart) * W / buckets);
                        var r = new Rectangle { Width = w, Height = H, Fill = level[runStart] == 1 ? OnlineBrush : level[runStart] == 2 ? LimitedBrush : OfflineBrush };
                        var tFrom = new DateTime((long)(x0 + runStart * ticksPerBucket)); var tTo = new DateTime((long)(x0 + b * ticksPerBucket));
                        r.ToolTip = (level[runStart] == 1 ? "Online" : level[runStart] == 2 ? "Limited" : "Offline") + "  " + tFrom.ToString(fmt) + " - " + tTo.ToString(fmt);
                        Canvas.SetLeft(r, x);
                        timeline.Children.Add(r);
                    }
                    runStart = b;
                }
            }
        }
    }
}
