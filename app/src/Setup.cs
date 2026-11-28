using System;
using System.IO;
using System.Reflection;
using Microsoft.Win32;

namespace NetCoffee
{
    /// <summary>
    /// Self-setup: copy the exe to %LOCALAPPDATA%\NetCoffee (so it keeps working if the downloaded
    /// file is moved or deleted), register autostart, and create a Desktop shortcut that opens History.
    /// </summary>
    public static class Setup
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunValue = "NetCoffee";

        public static string CurrentExe { get { return Assembly.GetExecutingAssembly().Location; } }
        public static string InstalledExe { get { return Path.Combine(Config.DataDir, "NetCoffee.exe"); } }
        public static bool IsInstalledCopy { get { return string.Equals(CurrentExe, InstalledExe, StringComparison.OrdinalIgnoreCase); } }
        /// <summary>Icon file next to the installed exe, written from the embedded resource so the Desktop
        /// shortcut keeps its icon even if the exe is replaced or moved.</summary>
        public static string InstalledIcon { get { return Path.Combine(Config.DataDir, "NetCoffee.ico"); } }

        public static string DesktopShortcut
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "NetCoffee.lnk"); }
        }

        /// <summary>The exe shortcuts should point at: the installed copy when it exists, else this one.</summary>
        static string TargetExe() { return File.Exists(InstalledExe) ? InstalledExe : CurrentExe; }

        public static string CopyToInstallDir()
        {
            if (IsInstalledCopy) return CurrentExe;
            try { File.Copy(CurrentExe, InstalledExe, true); return InstalledExe; }
            catch { return CurrentExe; }   // locked or unwritable: keep running from here
        }

        public static bool IsAutostart()
        {
            try { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) { return k != null && k.GetValue(RunValue) != null; } }
            catch { return false; }
        }

        public static void SetAutostart(bool on)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (on) k.SetValue(RunValue, "\"" + TargetExe() + "\"");
                    else k.DeleteValue(RunValue, false);
                }
            }
            catch { }
        }

        public static bool HasDesktopShortcut() { return File.Exists(DesktopShortcut); }

        public static void SetDesktopShortcut(bool on)
        {
            try
            {
                if (on) CreateShortcut(DesktopShortcut, TargetExe(), "--history", "NetCoffee - internet monitor and history");
                else if (File.Exists(DesktopShortcut)) File.Delete(DesktopShortcut);
            }
            catch { }
        }

        /// <summary>Extracts the app icon to the data folder (if missing or stale). Returns its path, or null.</summary>
        public static string WriteIcon()
        {
            try
            {
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("NetCoffee.app.ico"))
                {
                    if (s == null) return null;
                    Directory.CreateDirectory(Config.DataDir);
                    var fi = new FileInfo(InstalledIcon);
                    if (!fi.Exists || fi.Length != s.Length)
                        using (var f = File.Create(InstalledIcon)) s.CopyTo(f);
                    return InstalledIcon;
                }
            }
            catch { return null; }
        }

        static void CreateShortcut(string lnkPath, string target, string args, string description)
        {
            var t = Type.GetTypeFromProgID("WScript.Shell");
            dynamic shell = Activator.CreateInstance(t);
            dynamic lnk = shell.CreateShortcut(lnkPath);
            lnk.TargetPath = target;
            lnk.Arguments = args;
            lnk.WorkingDirectory = Path.GetDirectoryName(target);
            string ico = WriteIcon();
            lnk.IconLocation = (ico ?? target) + ",0";
            lnk.Description = description;
            lnk.Save();
        }

        /// <summary>Copy + autostart + Desktop shortcut. Returns the path of the exe that should be run.</summary>
        public static string InstallAll()
        {
            string exe = CopyToInstallDir();
            SetAutostart(true);
            SetDesktopShortcut(true);
            return exe;
        }
    }
}
