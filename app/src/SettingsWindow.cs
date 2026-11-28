using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NetCoffee
{
    /// <summary>Settings dialog. Edits a Config in place; Saved is true when the user pressed Save.</summary>
    public class SettingsWindow : Window
    {
        readonly Config cfg;
        readonly TextBox checkSec, speedSec, downMb, upMb;
        readonly TextBlock usageText, opacityText;
        readonly Slider opacity;
        readonly CheckBox topmostBox, autostartBox, desktopBox, logBox;
        public bool Saved;
        public bool AutostartWanted, DesktopWanted;

        public static readonly Tuple<int, string>[] SpeedPresets = {
            Tuple.Create(60, "1 minute"), Tuple.Create(120, "2 minutes"), Tuple.Create(300, "5 minutes"),
            Tuple.Create(600, "10 minutes"), Tuple.Create(1800, "30 minutes"), Tuple.Create(3600, "1 hour")
        };
        public static readonly Tuple<int, string>[] CheckPresets = {
            Tuple.Create(10, "10 seconds"), Tuple.Create(30, "30 seconds"), Tuple.Create(60, "1 minute"), Tuple.Create(300, "5 minutes")
        };

        public SettingsWindow(Config cfg, Window owner, bool autostartOn, bool desktopOn)
        {
            this.cfg = cfg;
            Owner = owner;
            Title = "NetCoffee settings";
            Width = 400;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = (Brush)new BrushConverter().ConvertFromString("#1A1F24");
            Foreground = (Brush)new BrushConverter().ConvertFromString("#E8EEF2");
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 12;
            ShowInTaskbar = false;
            Icon = owner.Icon;

            var root = (FrameworkElement)Util.LoadXaml("NetCoffee.SettingsWindow.xaml");
            Content = root;
            checkSec = (TextBox)root.FindName("CheckSec");
            speedSec = (TextBox)root.FindName("SpeedSec");
            downMb = (TextBox)root.FindName("DownMB");
            upMb = (TextBox)root.FindName("UpMB");
            usageText = (TextBlock)root.FindName("UsageText");
            opacity = (Slider)root.FindName("OpacitySlider");
            opacityText = (TextBlock)root.FindName("OpacityText");
            topmostBox = (CheckBox)root.FindName("TopmostBox");
            autostartBox = (CheckBox)root.FindName("AutostartBox");
            desktopBox = (CheckBox)root.FindName("DesktopBox");
            logBox = (CheckBox)root.FindName("LogBox");
            var checkPresets = (Panel)root.FindName("CheckPresets");
            var speedPresets = (Panel)root.FindName("SpeedPresets");
            var presetStyle = (Style)root.Resources["Preset"];

            checkSec.Text = cfg.CheckIntervalSec.ToString();
            speedSec.Text = cfg.SpeedIntervalSec.ToString();
            downMb.Text = (cfg.DownloadBytes / 1048576.0).ToString("0.#", CultureInfo.InvariantCulture);
            upMb.Text = (cfg.UploadBytes / 1048576.0).ToString("0.#", CultureInfo.InvariantCulture);
            opacity.Value = cfg.Opacity;
            topmostBox.IsChecked = cfg.Topmost;
            autostartBox.IsChecked = autostartOn;
            desktopBox.IsChecked = desktopOn;
            logBox.IsChecked = cfg.LogToCsv;

            TextChangedEventHandler usage = (s, e) => UpdateUsage();
            speedSec.TextChanged += usage; downMb.TextChanged += usage; upMb.TextChanged += usage;
            UpdateUsage();
            opacity.ValueChanged += (s, e) => { opacityText.Text = opacity.Value.ToString("P0"); };
            opacityText.Text = opacity.Value.ToString("P0");

            foreach (var p in CheckPresets)
            {
                var b = new Button { Content = p.Item2, Tag = p.Item1, Style = presetStyle };
                b.Click += (s, e) => { checkSec.Text = ((Button)s).Tag.ToString(); };
                checkPresets.Children.Add(b);
            }
            foreach (var p in SpeedPresets)
            {
                var b = new Button { Content = p.Item2, Tag = p.Item1, Style = presetStyle };
                b.Click += (s, e) => { speedSec.Text = ((Button)s).Tag.ToString(); };
                speedPresets.Children.Add(b);
            }

            ((Button)root.FindName("CancelBtn")).Click += (s, e) => Close();
            ((Button)root.FindName("SaveBtn")).Click += (s, e) => Save();
        }

        void UpdateUsage()
        {
            double dn, up, sec;
            if (double.TryParse(downMb.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out dn) &&
                double.TryParse(upMb.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out up) &&
                double.TryParse(speedSec.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out sec))
            {
                double per = dn + up;
                double perDay = per * (86400.0 / Math.Max(10, sec)) / 1024;
                usageText.Text = string.Format("Data use: about {0:N1} MB per test, roughly {1:N1} GB per day if the PC stays on.", per, perDay);
            }
            else usageText.Text = "";
        }

        void Save()
        {
            int chk = 0, spd = 0; double dn = 0, up = 0;
            bool ok = int.TryParse(checkSec.Text, out chk) && int.TryParse(speedSec.Text, out spd)
                   && double.TryParse(downMb.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out dn)
                   && double.TryParse(upMb.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out up);
            if (!ok || chk < 5 || spd < 10 || dn <= 0 || up <= 0)
            {
                MessageBox.Show(this, "Check interval must be at least 5 s, speed interval at least 10 s, and sizes above 0 MB.",
                    "NetCoffee", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            cfg.CheckIntervalSec = chk;
            cfg.SpeedIntervalSec = spd;
            cfg.DownloadBytes = (long)(dn * 1048576);
            cfg.UploadBytes = (long)(up * 1048576);
            cfg.Opacity = Math.Round(opacity.Value, 2);
            cfg.Topmost = topmostBox.IsChecked == true;
            cfg.LogToCsv = logBox.IsChecked == true;
            AutostartWanted = autostartBox.IsChecked == true;
            DesktopWanted = desktopBox.IsChecked == true;
            Saved = true;
            Close();
        }
    }
}
