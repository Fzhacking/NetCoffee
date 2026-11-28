using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace NetCoffee
{
    static class Util
    {
        public static object LoadXaml(string resourceName)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName))
            {
                if (s == null) throw new InvalidOperationException("Missing embedded resource " + resourceName);
                return XamlReader.Load(s);
            }
        }

        public static string FormatMbps(double? v)
        {
            if (!v.HasValue) return "--";
            return v.Value >= 100 ? v.Value.ToString("N0") : v.Value.ToString("N1");
        }

        public static string FormatDuration(double s)
        {
            if (s < 60) return ((int)s) + "s";
            if (s < 3600) return string.Format("{0}m {1:00}s", (int)Math.Floor(s / 60), (int)(s % 60));
            if (s < 86400) return string.Format("{0}h {1:00}m", (int)Math.Floor(s / 3600), (int)((s % 3600) / 60));
            return string.Format("{0}d {1}h", (int)Math.Floor(s / 86400), (int)((s % 86400) / 3600));
        }
    }

    class HistoryPoint { public DateTime Time; public double Down; public double Up; }

    class Stats
    {
        public DateTime StartedAt = DateTime.Now;
        public int Checks, Online, Outages;
        public DateTime? OutageStart, LastOutageStart;
        public double? LastOutageSec;
        public void Reset()
        {
            StartedAt = DateTime.Now; Checks = Online = Outages = 0;
            OutageStart = null; LastOutageStart = null; LastOutageSec = null;
        }
    }

    /// <summary>The desktop card. Owns the worker threads, the tray icon and the History window.</summary>
    public class MainWindow : Window
    {
        readonly Config cfg;
        readonly object gate = new object();
        readonly bool showHistoryAtStart;

        // shared with worker threads
        volatile bool stop, runSpeedNow, runCheckNow, speedBusy;
        volatile ConnResult conn;
        volatile SpeedResult speed;
        volatile MetaInfo meta;
        volatile string speedNote, workerError;
        DateTime metaTime = DateTime.MinValue;
        string lastMetaKey;
        long nextSpeedTicks = DateTime.Now.AddSeconds(5).Ticks;
        readonly List<HistoryPoint> history = new List<HistoryPoint>();
        int historyVersion, drawnVersion = -1;
        readonly Stats stats = new Stats();
        EventWaitHandle showEvent;

        // ui
        Border card; Ellipse statusDot; Canvas spark; Button settingsBtn, historyBtn;
        TextBlock statusText, clockText, downText, upText, testText, pingText, jitterText, uptimeText, outagesText, ispText, ipText, footerText;
        DispatcherTimer timer;
        Forms.NotifyIcon tray;
        Forms.ToolStripMenuItem trayPin, trayAuto, trayDesk;
        MenuItem wpfPin, wpfAuto, wpfDesk;
        readonly List<Tuple<object, string, int>> intervalItems = new List<Tuple<object, string, int>>();
        Dictionary<string, Brush> brush, brushDim;
        Dictionary<string, Drawing.Icon> icons;
        Brush sparkBar, sparkDim;
        string trayStatus = "";
        bool exiting;
        HistoryWindow historyWindow;

        DateTime NextSpeedAt
        {
            get { return new DateTime(Interlocked.Read(ref nextSpeedTicks)); }
            set { Interlocked.Exchange(ref nextSpeedTicks, value.Ticks); }
        }

        public MainWindow(bool showHistory)
        {
            showHistoryAtStart = showHistory;
            cfg = Config.Load();

            Title = "NetCoffee";
            Width = 280;
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = cfg.Topmost;
            Opacity = cfg.Opacity;
            FontFamily = new FontFamily("Segoe UI");
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            var root = (FrameworkElement)Util.LoadXaml("NetCoffee.MainCard.xaml");
            Content = root;
            card = (Border)root;
            statusDot = (Ellipse)root.FindName("StatusDot");
            statusText = (TextBlock)root.FindName("StatusText");
            clockText = (TextBlock)root.FindName("ClockText");
            settingsBtn = (Button)root.FindName("SettingsBtn");
            historyBtn = (Button)root.FindName("HistoryBtn");
            downText = (TextBlock)root.FindName("DownText");
            upText = (TextBlock)root.FindName("UpText");
            spark = (Canvas)root.FindName("SparkCanvas");
            testText = (TextBlock)root.FindName("TestText");
            pingText = (TextBlock)root.FindName("PingText");
            jitterText = (TextBlock)root.FindName("JitterText");
            uptimeText = (TextBlock)root.FindName("UptimeText");
            outagesText = (TextBlock)root.FindName("OutagesText");
            ispText = (TextBlock)root.FindName("IspText");
            ipText = (TextBlock)root.FindName("IpText");
            footerText = (TextBlock)root.FindName("FooterText");

            var bc = new BrushConverter();
            Func<string, Brush> B = hex => { var b = (Brush)bc.ConvertFromString(hex); b.Freeze(); return b; };
            brush = new Dictionary<string, Brush> { { "Online", B("#3DDC84") }, { "Limited", B("#FFB547") }, { "Offline", B("#FF5C5C") }, { "Unknown", B("#8899A6") } };
            brushDim = new Dictionary<string, Brush> { { "Online", B("#553DDC84") }, { "Limited", B("#55FFB547") }, { "Offline", B("#66FF5C5C") }, { "Unknown", B("#33FFFFFF") } };
            sparkBar = B("#4FA3FF");
            sparkDim = B("#664FA3FF");

            icons = new Dictionary<string, Drawing.Icon>
            {
                { "Online", TrayIcon(Drawing.Color.FromArgb(61, 220, 132)) },
                { "Limited", TrayIcon(Drawing.Color.FromArgb(255, 181, 71)) },
                { "Offline", TrayIcon(Drawing.Color.FromArgb(255, 92, 92)) },
                { "Unknown", TrayIcon(Drawing.Color.FromArgb(136, 153, 166)) }
            };
            try
            {
                // multi-size ICO embedded at build time: WPF picks the right frame for the title bar, taskbar and Alt-Tab
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("NetCoffee.app.ico"))
                {
                    if (s != null)
                        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(s, System.Windows.Media.Imaging.BitmapCreateOptions.None,
                            System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                }
                if (Icon == null)
                {
                    var exeIcon = Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
                    if (exeIcon != null)
                        Icon = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(exeIcon.Handle, Int32Rect.Empty,
                            System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
                }
            }
            catch { }

            PlaceWindow();
            BuildTray();
            BuildContextMenu();
            UpdateIntervalChecks();
            UpdateSetupChecks();

            MouseLeftButtonDown += (s, e) => { try { DragMove(); SavePosition(); } catch { } };
            settingsBtn.PreviewMouseLeftButtonDown += (s, e) => { e.Handled = true; ShowSettings(); };
            historyBtn.PreviewMouseLeftButtonDown += (s, e) => { e.Handled = true; ShowHistory(); };
            Closing += (s, e) => Cleanup();
            Loaded += (s, e) => OnFirstShown();

            StartWorkers();
            StartShowHistoryListener();

            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += (s, e) => { try { UpdateUi(); } catch (Exception ex) { footerText.Text = "UI error: " + ex.Message; } };
            timer.Start();
        }

        void OnFirstShown()
        {
            MaybeOfferSetup();
            if (showHistoryAtStart && !exiting) ShowHistory();
        }

        // ------------------------------------------------------------------ placement
        void PlaceWindow()
        {
            double vsL = SystemParameters.VirtualScreenLeft, vsT = SystemParameters.VirtualScreenTop;
            double vsW = SystemParameters.VirtualScreenWidth, vsH = SystemParameters.VirtualScreenHeight;
            if (cfg.Left.HasValue && cfg.Top.HasValue &&
                cfg.Left.Value >= vsL - 50 && cfg.Left.Value < vsL + vsW - 50 &&
                cfg.Top.Value >= vsT - 50 && cfg.Top.Value < vsT + vsH - 50)
            {
                Left = cfg.Left.Value; Top = cfg.Top.Value;
            }
            else
            {
                var wa = SystemParameters.WorkArea;
                Left = wa.Right - Width - 8;
                Top = wa.Top + 8;
            }
        }

        void SavePosition()
        {
            cfg.Left = Math.Round(Left); cfg.Top = Math.Round(Top);
            cfg.Save();
        }

        // ------------------------------------------------------------------ workers
        void StartWorkers()
        {
            new Thread(ConnLoop) { IsBackground = true, Name = "NetCoffee.Conn" }.Start();
            new Thread(SpeedLoop) { IsBackground = true, Name = "NetCoffee.Speed" }.Start();
        }

        /// <summary>A second NetCoffee.exe (Desktop shortcut) signals this event instead of starting again.</summary>
        void StartShowHistoryListener()
        {
            try
            {
                showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ShowHistoryEvent);
                new Thread(() =>
                {
                    while (!stop)
                    {
                        if (showEvent.WaitOne(500)) Dispatcher.BeginInvoke(new Action(() => { ShowHistory(); }));
                    }
                }) { IsBackground = true, Name = "NetCoffee.ShowHistory" }.Start();
            }
            catch { }
        }

        void ConnLoop()
        {
            while (!stop)
            {
                try
                {
                    var r = NetCore.TestConnectivity();
                    lock (gate)
                    {
                        stats.Checks++;
                        bool wasDown = stats.OutageStart.HasValue;
                        if (r.Status == "Online")
                        {
                            stats.Online++;
                            if (wasDown)
                            {
                                stats.LastOutageSec = (r.Time - stats.OutageStart.Value).TotalSeconds;
                                stats.OutageStart = null;
                            }
                        }
                        else if (!wasDown)
                        {
                            stats.OutageStart = r.Time; stats.LastOutageStart = r.Time; stats.Outages++;
                        }
                    }
                    conn = r;
                    workerError = null;
                    if (cfg.LogToCsv) NetCore.Log(Config.LogPath, "check", r.Status, r.PingMs, null, null, null, null);
                }
                catch (Exception ex) { workerError = "Check failed: " + ex.Message; }

                var deadline = DateTime.Now.AddSeconds(cfg.CheckIntervalSec);
                while (!stop && !runCheckNow && DateTime.Now < deadline) Thread.Sleep(250);
                runCheckNow = false;
            }
        }

        void SpeedLoop()
        {
            while (!stop)
            {
                while (!stop && !runSpeedNow && DateTime.Now < NextSpeedAt) Thread.Sleep(250);
                if (stop) break;
                runSpeedNow = false;
                var startedAt = DateTime.Now;
                speedBusy = true;
                try
                {
                    var c = conn;
                    string status = c != null ? c.Status : "";
                    if (c != null && c.Status == "Offline")
                    {
                        speedNote = "Speed test skipped - offline";
                        if (cfg.LogToCsv) NetCore.Log(Config.LogPath, "speed", "Offline", null, null, null, null, "skipped");
                    }
                    else
                    {
                        if ((DateTime.Now - metaTime).TotalMinutes >= 10)
                        {
                            var m = NetCore.GetMeta();
                            if (m != null)
                            {
                                meta = m; metaTime = DateTime.Now;
                                string key = m.Ip + "|" + m.Isp;
                                if (cfg.LogToCsv && key != lastMetaKey)
                                {
                                    lastMetaKey = key;
                                    NetCore.Log(Config.LogPath, "meta", status, null, null, null, null, "ip=" + m.Ip + ";isp=" + m.Isp + ";loc=" + m.Location);
                                }
                            }
                        }
                        var r = NetCore.SpeedTest(cfg.DownloadBytes, cfg.UploadBytes);
                        speed = r;
                        if (r.Down.HasValue)
                        {
                            lock (gate)
                            {
                                history.Add(new HistoryPoint { Time = r.Time, Down = r.Down.Value, Up = r.Up ?? 0 });
                                while (history.Count > 60) history.RemoveAt(0);
                            }
                            Interlocked.Increment(ref historyVersion);
                        }
                        speedNote = r.Error != null ? "Speed test error: " + r.Error : null;
                        if (cfg.LogToCsv)
                        {
                            string note = r.Error != null ? r.Error : (r.Server == "Backup" ? "backup server" : "");
                            NetCore.Log(Config.LogPath, "speed", status, r.Latency, r.Jitter, r.Down, r.Up, note);
                        }
                    }
                }
                catch (Exception ex) { speedNote = "Speed test error: " + ex.Message; }
                speedBusy = false;
                var next = startedAt.AddSeconds(cfg.SpeedIntervalSec);
                if (next < DateTime.Now.AddSeconds(5)) next = DateTime.Now.AddSeconds(5);
                NextSpeedAt = next;
            }
        }

        // ------------------------------------------------------------------ ui refresh
        void UpdateUi()
        {
            var now = DateTime.Now;
            var c = conn; var sp = speed; var m = meta;
            string status = c != null ? c.Status : "Unknown";

            int checks, online, outages; DateTime? outageStart, lastOutageStart; double? lastOutageSec; DateTime startedAt;
            lock (gate)
            {
                checks = stats.Checks; online = stats.Online; outages = stats.Outages;
                outageStart = stats.OutageStart; lastOutageStart = stats.LastOutageStart; lastOutageSec = stats.LastOutageSec; startedAt = stats.StartedAt;
            }

            clockText.Text = now.ToString("HH:mm:ss");
            statusDot.Fill = brush[status];
            statusText.Foreground = brush[status];
            card.BorderBrush = brushDim[status];
            switch (status)
            {
                case "Online": statusText.Text = "ONLINE"; break;
                case "Limited": statusText.Text = "LIMITED - NO WEB ACCESS"; break;
                case "Offline":
                    statusText.Text = "OFFLINE" + (outageStart.HasValue ? "  " + Util.FormatDuration((now - outageStart.Value).TotalSeconds) : "");
                    break;
                default: statusText.Text = "CHECKING..."; break;
            }

            pingText.Text = (c != null && c.PingMs.HasValue) ? c.PingMs.Value + " ms" : "--";
            jitterText.Text = (sp != null && sp.Jitter.HasValue) ? sp.Jitter.Value.ToString("0.#") + " ms" : "--";
            downText.Text = Util.FormatMbps(sp != null ? sp.Down : null);
            upText.Text = Util.FormatMbps(sp != null ? sp.Up : null);

            uptimeText.Text = checks > 0 ? string.Format("{0:N1}%  ({1} checks)", 100.0 * online / checks, checks) : "--";
            if (outages == 0) outagesText.Text = "none";
            else if (outageStart.HasValue) outagesText.Text = outages + "  (ongoing)";
            else if (lastOutageSec.HasValue && lastOutageStart.HasValue)
                outagesText.Text = string.Format("{0}  (last {1}, {2})", outages, lastOutageStart.Value.ToString("HH:mm"), Util.FormatDuration(lastOutageSec.Value));
            else outagesText.Text = outages.ToString();

            ispText.Text = (m != null && !string.IsNullOrEmpty(m.Isp)) ? m.Isp : "--";
            if (m != null && !string.IsNullOrEmpty(m.Ip))
            {
                string loc = m.Location;
                ipText.Text = m.Ip + (loc.Length > 0 ? "   " + loc : "");
            }
            else ipText.Text = "--";

            if (speedBusy) testText.Text = "Running speed test...";
            else
            {
                int secs = (int)Math.Max(0, (NextSpeedAt - now).TotalSeconds);
                var parts = new List<string>();
                string note = speedNote;
                if (!string.IsNullOrEmpty(note)) parts.Add(note);
                else if (sp != null) parts.Add("Last test " + sp.Time.ToString("HH:mm:ss") + (sp.Server == "Backup" ? " (backup server)" : ""));
                parts.Add("next in " + secs + "s");
                testText.Text = string.Join("   -   ", parts);
            }

            string we = workerError;
            footerText.Text = !string.IsNullOrEmpty(we) ? we
                : string.Format("Since {0}  -  check every {1}s, speed test every {2}s", startedAt.ToString("HH:mm"), cfg.CheckIntervalSec, cfg.SpeedIntervalSec);

            int hv = historyVersion;
            if (hv != drawnVersion) { DrawSpark(); drawnVersion = hv; }

            if (status != trayStatus) { tray.Icon = icons[status]; trayStatus = status; }
            string tip = "NetCoffee - " + status;
            if (c != null && c.PingMs.HasValue) tip += " - " + c.PingMs.Value + " ms";
            if (sp != null && sp.Down.HasValue) tip += " - " + Util.FormatMbps(sp.Down) + "/" + Util.FormatMbps(sp.Up) + " Mbps";
            if (tip.Length > 63) tip = tip.Substring(0, 63);
            if (tray.Text != tip) tray.Text = tip;
        }

        void DrawSpark()
        {
            spark.Children.Clear();
            HistoryPoint[] items;
            lock (gate) { items = history.Skip(Math.Max(0, history.Count - 30)).ToArray(); }
            if (items.Length == 0) return;
            double w = spark.ActualWidth; if (w <= 0) w = 246;
            double h = spark.Height;
            const int n = 30;
            double max = items.Max(p => p.Down); if (max <= 0) max = 1;
            double slot = w / n, bw = Math.Max(2, slot - 2);
            int offset = n - items.Length;
            for (int i = 0; i < items.Length; i++)
            {
                double bh = Math.Max(2, items[i].Down / max * (h - 2));
                var rect = new Rectangle { Width = bw, Height = bh, RadiusX = 1, RadiusY = 1, Fill = i == items.Length - 1 ? sparkBar : sparkDim };
                rect.ToolTip = string.Format("{0}  down {1} / up {2} Mbps", items[i].Time.ToString("HH:mm:ss"), Util.FormatMbps(items[i].Down), Util.FormatMbps(items[i].Up));
                Canvas.SetLeft(rect, (offset + i) * slot);
                Canvas.SetTop(rect, h - bh);
                spark.Children.Add(rect);
            }
        }

        // ------------------------------------------------------------------ actions
        void Cleanup()
        {
            if (exiting) return;
            exiting = true;
            stop = true;
            try { timer.Stop(); } catch { }
            SavePosition();
            try { if (historyWindow != null) historyWindow.Close(); } catch { }
            try { tray.Visible = false; tray.Dispose(); } catch { }
            try { if (showEvent != null) showEvent.Dispose(); } catch { }
        }
        void ExitWidget() { Cleanup(); try { Close(); } catch { } }
        void ToggleVisible() { if (IsVisible) Hide(); else { Show(); Activate(); } }
        void OpenFolder() { try { Process.Start("explorer.exe", "\"" + Config.DataDir + "\""); } catch { } }

        public void ShowHistory()
        {
            if (exiting) return;
            if (historyWindow == null)
            {
                historyWindow = new HistoryWindow(Icon);
                historyWindow.Closed += (s, e) => { historyWindow = null; };
                historyWindow.Show();
            }
            else
            {
                if (historyWindow.WindowState == WindowState.Minimized) historyWindow.WindowState = WindowState.Normal;
                historyWindow.Activate();
            }
        }

        void ResetStats()
        {
            lock (gate) { stats.Reset(); history.Clear(); }
            Interlocked.Increment(ref historyVersion);
            speed = null; speedNote = null;
        }

        void ApplyConfig()
        {
            cfg.Save();
            Opacity = cfg.Opacity;
            Topmost = cfg.Topmost;
            var due = DateTime.Now.AddSeconds(cfg.SpeedIntervalSec);
            if (NextSpeedAt > due) NextSpeedAt = due;
            UpdateIntervalChecks();
        }
        void SetTopmost(bool on) { cfg.Topmost = on; ApplyConfig(); }
        void SetSpeedInterval(int sec) { cfg.SpeedIntervalSec = sec; ApplyConfig(); }
        void SetCheckInterval(int sec) { cfg.CheckIntervalSec = sec; ApplyConfig(); }

        void UpdateIntervalChecks()
        {
            foreach (var e in intervalItems)
            {
                bool on = e.Item2 == "speed" ? cfg.SpeedIntervalSec == e.Item3 : cfg.CheckIntervalSec == e.Item3;
                var ts = e.Item1 as Forms.ToolStripMenuItem;
                if (ts != null) ts.Checked = on; else ((MenuItem)e.Item1).IsChecked = on;
            }
            trayPin.Checked = cfg.Topmost;
            wpfPin.IsChecked = cfg.Topmost;
        }

        void UpdateSetupChecks()
        {
            bool auto = Setup.IsAutostart(), desk = Setup.HasDesktopShortcut();
            trayAuto.Checked = auto; wpfAuto.IsChecked = auto;
            trayDesk.Checked = desk; wpfDesk.IsChecked = desk;
        }

        /// <summary>First run: offer to install (AppData copy + autostart + Desktop shortcut).</summary>
        void MaybeOfferSetup()
        {
            if (cfg.AskedSetup) return;
            cfg.AskedSetup = true;
            cfg.Save();
            if (Setup.IsAutostart() && Setup.HasDesktopShortcut()) return;
            var r = MessageBox.Show(this,
                "Set up NetCoffee on this PC?\n\n" +
                "  -  start automatically when you sign in to Windows\n" +
                "  -  shortcut on the Desktop that opens the History window\n\n" +
                "NetCoffee will be copied to " + Config.DataDir + " so it keeps working even if you move or delete this file.\n" +
                "You can change all of this later in Settings.",
                "NetCoffee", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r != MessageBoxResult.Yes) return;
            string exe = Setup.InstallAll();
            UpdateSetupChecks();
            if (!Setup.IsInstalledCopy && string.Equals(exe, Setup.InstalledExe, StringComparison.OrdinalIgnoreCase))
            {
                // hand over to the installed copy
                Program.RelaunchAfterExit = exe + (showHistoryAtStart ? " --history" : "");
                ExitWidget();
            }
        }

        void ShowSettings()
        {
            var dlg = new SettingsWindow(cfg, this, Setup.IsAutostart(), Setup.HasDesktopShortcut());
            dlg.ShowDialog();
            if (dlg.Saved)
            {
                ApplyConfig();
                if (dlg.AutostartWanted != Setup.IsAutostart()) Setup.SetAutostart(dlg.AutostartWanted);
                if (dlg.DesktopWanted != Setup.HasDesktopShortcut()) Setup.SetDesktopShortcut(dlg.DesktopWanted);
                UpdateSetupChecks();
            }
        }

        // ------------------------------------------------------------------ tray + menus
        /// <summary>Tray icon: the 16 px coffee cup from the embedded ICO with a status dot in the corner.</summary>
        static Drawing.Icon TrayIcon(Drawing.Color color)
        {
            try
            {
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("NetCoffee.app.ico"))
                {
                    if (s == null) return DotIcon(color);
                    using (var cup = new Drawing.Icon(s, 16, 16))
                    {
                        var bmp = new Drawing.Bitmap(16, 16);
                        using (var g = Drawing.Graphics.FromImage(bmp))
                        {
                            g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
                            g.Clear(Drawing.Color.Transparent);
                            g.DrawIcon(cup, new Drawing.Rectangle(0, 0, 16, 16));
                            using (var ring = new Drawing.SolidBrush(Drawing.Color.FromArgb(17, 21, 26))) g.FillEllipse(ring, 8, 8, 8, 8);
                            using (var b = new Drawing.SolidBrush(color)) g.FillEllipse(b, 9, 9, 6, 6);
                        }
                        return Drawing.Icon.FromHandle(bmp.GetHicon());
                    }
                }
            }
            catch { return DotIcon(color); }
        }

        static Drawing.Icon DotIcon(Drawing.Color color)
        {
            var bmp = new Drawing.Bitmap(16, 16);
            using (var g = Drawing.Graphics.FromImage(bmp))
            {
                g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(Drawing.Color.Transparent);
                using (var b = new Drawing.SolidBrush(color)) g.FillEllipse(b, 2, 2, 12, 12);
            }
            return Drawing.Icon.FromHandle(bmp.GetHicon());
        }

        Forms.ToolStripMenuItem TrayItem(Forms.ToolStripItemCollection into, string text, Action onClick, bool checkOnClick)
        {
            var it = new Forms.ToolStripMenuItem(text);
            it.CheckOnClick = checkOnClick;
            it.Click += (s, e) => onClick();
            into.Add(it);
            return it;
        }

        void BuildTray()
        {
            tray = new Forms.NotifyIcon { Icon = icons["Unknown"], Text = "NetCoffee", Visible = true };
            var menu = new Forms.ContextMenuStrip();
            var open = TrayItem(menu.Items, "Open History", ShowHistory, false);
            open.Font = new Drawing.Font(open.Font, Drawing.FontStyle.Bold);
            TrayItem(menu.Items, "Show / hide widget", ToggleVisible, false);
            TrayItem(menu.Items, "Run speed test now", () => { runSpeedNow = true; }, false);
            TrayItem(menu.Items, "Check connection now", () => { runCheckNow = true; }, false);
            menu.Items.Add(new Forms.ToolStripSeparator());
            TrayItem(menu.Items, "Settings...", ShowSettings, false);
            var speedSub = new Forms.ToolStripMenuItem("Speed test every");
            foreach (var p in SettingsWindow.SpeedPresets)
            {
                int sec = p.Item1;
                intervalItems.Add(Tuple.Create((object)TrayItem(speedSub.DropDownItems, p.Item2, () => SetSpeedInterval(sec), false), "speed", sec));
            }
            menu.Items.Add(speedSub);
            var checkSub = new Forms.ToolStripMenuItem("Check connection every");
            foreach (var p in SettingsWindow.CheckPresets)
            {
                int sec = p.Item1;
                intervalItems.Add(Tuple.Create((object)TrayItem(checkSub.DropDownItems, p.Item2, () => SetCheckInterval(sec), false), "check", sec));
            }
            menu.Items.Add(checkSub);
            trayPin = TrayItem(menu.Items, "Keep on top of other windows", () => SetTopmost(!cfg.Topmost), true);
            trayAuto = TrayItem(menu.Items, "Start with Windows", () => { Setup.SetAutostart(!Setup.IsAutostart()); UpdateSetupChecks(); }, true);
            trayDesk = TrayItem(menu.Items, "Desktop shortcut", () => { Setup.SetDesktopShortcut(!Setup.HasDesktopShortcut()); UpdateSetupChecks(); }, true);
            menu.Items.Add(new Forms.ToolStripSeparator());
            TrayItem(menu.Items, "Reset session statistics", ResetStats, false);
            TrayItem(menu.Items, "Open log / config folder", OpenFolder, false);
            menu.Items.Add(new Forms.ToolStripSeparator());
            TrayItem(menu.Items, "Exit NetCoffee", ExitWidget, false);
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += (s, e) => ShowHistory();
        }

        MenuItem WpfItem(ItemCollection into, string header, Action onClick, bool checkable)
        {
            var mi = new MenuItem { Header = header, IsCheckable = checkable };
            mi.Click += (s, e) => onClick();
            into.Add(mi);
            return mi;
        }

        void BuildContextMenu()
        {
            var cm = new ContextMenu();
            var open = WpfItem(cm.Items, "Open History", ShowHistory, false);
            open.FontWeight = FontWeights.SemiBold;
            WpfItem(cm.Items, "Run speed test now", () => { runSpeedNow = true; }, false);
            WpfItem(cm.Items, "Check connection now", () => { runCheckNow = true; }, false);
            cm.Items.Add(new Separator());
            WpfItem(cm.Items, "Settings...", ShowSettings, false);
            var speedSub = new MenuItem { Header = "Speed test every" };
            foreach (var p in SettingsWindow.SpeedPresets)
            {
                int sec = p.Item1;
                intervalItems.Add(Tuple.Create((object)WpfItem(speedSub.Items, p.Item2, () => SetSpeedInterval(sec), false), "speed", sec));
            }
            cm.Items.Add(speedSub);
            var checkSub = new MenuItem { Header = "Check connection every" };
            foreach (var p in SettingsWindow.CheckPresets)
            {
                int sec = p.Item1;
                intervalItems.Add(Tuple.Create((object)WpfItem(checkSub.Items, p.Item2, () => SetCheckInterval(sec), false), "check", sec));
            }
            cm.Items.Add(checkSub);
            wpfPin = WpfItem(cm.Items, "Keep on top of other windows", () => SetTopmost(!cfg.Topmost), true);
            wpfAuto = WpfItem(cm.Items, "Start with Windows", () => { Setup.SetAutostart(!Setup.IsAutostart()); UpdateSetupChecks(); }, true);
            wpfDesk = WpfItem(cm.Items, "Desktop shortcut", () => { Setup.SetDesktopShortcut(!Setup.HasDesktopShortcut()); UpdateSetupChecks(); }, true);
            cm.Items.Add(new Separator());
            WpfItem(cm.Items, "Reset session statistics", ResetStats, false);
            WpfItem(cm.Items, "Open log / config folder", OpenFolder, false);
            WpfItem(cm.Items, "Hide widget (tray icon stays)", Hide, false);
            cm.Items.Add(new Separator());
            WpfItem(cm.Items, "Exit NetCoffee", ExitWidget, false);
            ContextMenu = cm;
        }
    }
}
