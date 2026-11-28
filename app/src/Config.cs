using System;
using System.IO;
using System.Web.Script.Serialization;

namespace NetCoffee
{
    /// <summary>
    /// User settings. Stored as JSON in %LOCALAPPDATA%\NetCoffee\config.json, the same file and
    /// keys the PowerShell edition uses, so the two can be swapped without losing settings.
    /// </summary>
    public class Config
    {
        public int CheckIntervalSec { get; set; }   // connectivity check cadence
        public int SpeedIntervalSec { get; set; }   // speed test cadence, start to start
        public long DownloadBytes { get; set; }     // bytes per download test
        public long UploadBytes { get; set; }       // bytes per upload test
        public bool Topmost { get; set; }           // float above other windows
        public double Opacity { get; set; }
        public double? Left { get; set; }           // remembered window position
        public double? Top { get; set; }
        public bool LogToCsv { get; set; }
        public bool AskedSetup { get; set; }        // first-run setup prompt already shown

        public Config()
        {
            CheckIntervalSec = 30;
            SpeedIntervalSec = 60;
            DownloadBytes = 10000000;
            UploadBytes = 2000000;
            Topmost = true;
            Opacity = 0.95;
            LogToCsv = true;
        }

        public static string DataDir
        {
            get
            {
                string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NetCoffee");
                try { Directory.CreateDirectory(d); } catch { }
                return d;
            }
        }
        public static string ConfigPath { get { return Path.Combine(DataDir, "config.json"); } }
        public static string LogPath { get { return Path.Combine(DataDir, "netcoffee-log.csv"); } }

        /// <summary>One-time import of settings and history from the app's earlier name (NetWidget).</summary>
        public static void MigrateFromNetWidget()
        {
            try
            {
                string old = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NetWidget");
                if (!Directory.Exists(old)) return;
                string oldLog = Path.Combine(old, "netwidget-log.csv"), oldCfg = Path.Combine(old, "config.json");
                if (File.Exists(oldLog) && !File.Exists(LogPath)) File.Copy(oldLog, LogPath);
                if (File.Exists(oldCfg) && !File.Exists(ConfigPath)) File.Copy(oldCfg, ConfigPath);
            }
            catch { }
        }

        public static Config Load()
        {
            try
            {
                if (File.Exists(ConfigPath))
                {
                    var c = new JavaScriptSerializer().Deserialize<Config>(File.ReadAllText(ConfigPath));
                    if (c != null) return c;
                }
            }
            catch { }
            return new Config();
        }

        public void Save()
        {
            try { File.WriteAllText(ConfigPath, new JavaScriptSerializer().Serialize(this)); } catch { }
        }
    }
}
