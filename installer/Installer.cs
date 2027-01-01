using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("NetCoffee Setup")]
[assembly: AssemblyDescription("Installs NetCoffee, the always-on internet monitor for the Windows desktop")]
[assembly: AssemblyProduct("NetCoffee")]
[assembly: AssemblyCopyright("MIT License")]
[assembly: AssemblyVersion("1.3.0.0")]
[assembly: AssemblyFileVersion("1.3.0.0")]
[assembly: ComVisible(false)]

namespace NetCoffeeSetup
{
    /// <summary>
    /// NetCoffee-Setup.exe: a per-user installer (no administrator rights). NetCoffee.exe and its icon
    /// are embedded as resources. Installs to %LOCALAPPDATA%\NetCoffee, adds Start menu and Desktop
    /// shortcuts, autostart and an "Installed apps" entry, and keeps a copy of itself there as
    /// Uninstall.exe.
    ///
    /// Switches:  /S            silent (no windows)
    ///            /nodesktop    no Desktop shortcut        /noautostart  do not start with Windows
    ///            /nolaunch     do not open NetCoffee afterwards
    ///            /uninstall    remove NetCoffee           /removedata   with /uninstall: also delete settings and history
    /// </summary>
    static class Installer
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\NetCoffee";
        const string Title = "NetCoffee Setup";

        public static string InstallDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NetCoffee"); } }
        public static string AppExe { get { return Path.Combine(InstallDir, "NetCoffee.exe"); } }
        static string AppIcon { get { return Path.Combine(InstallDir, "NetCoffee.ico"); } }
        static string Uninstaller { get { return Path.Combine(InstallDir, "Uninstall.exe"); } }
        static string ConfigPath { get { return Path.Combine(InstallDir, "config.json"); } }
        static string DesktopLnk { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "NetCoffee.lnk"); } }
        static string StartMenuLnk { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "NetCoffee.lnk"); } }
        static string Self { get { return Assembly.GetExecutingAssembly().Location; } }
        public static string Version { get { return Assembly.GetExecutingAssembly().GetName().Version.ToString(3); } }

        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        static bool Has(string[] args, params string[] names)
        {
            return args.Any(a => names.Any(n => a.TrimStart('/', '-').Equals(n, StringComparison.OrdinalIgnoreCase)));
        }

        [STAThread]
        static int Main(string[] args)
        {
            bool silent = Has(args, "S", "silent", "quiet");
            bool uninstall = Has(args, "uninstall") ||
                             Path.GetFileName(Self).Equals("Uninstall.exe", StringComparison.OrdinalIgnoreCase);

            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            try
            {
                if (uninstall) return RunUninstall(silent, Has(args, "removedata"));

                if (silent)
                {
                    Install(!Has(args, "nodesktop"), !Has(args, "noautostart"));
                    if (!Has(args, "nolaunch")) Launch();
                    return 0;
                }

                Application.Run(new SetupForm());
                return 0;
            }
            catch (Exception ex)
            {
                if (!silent) MessageBox.Show("Setup could not finish:\n\n" + ex.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        public static bool IsInstalled { get { return File.Exists(AppExe); } }

        public static string InstalledVersion
        {
            get
            {
                try { return FileVersionInfo.GetVersionInfo(AppExe).FileVersion; } catch { return null; }
            }
        }

        public static bool AutostartOn
        {
            get
            {
                try { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) { return k != null && k.GetValue("NetCoffee") != null; } }
                catch { return false; }
            }
        }

        public static bool DesktopShortcutExists { get { return File.Exists(DesktopLnk); } }

        // ---------------------------------------------------------------- install

        public static void Install(bool desktopShortcut, bool autostart)
        {
            StopApp();
            Directory.CreateDirectory(InstallDir);

            Extract("NetCoffeeSetup.NetCoffee.exe", AppExe);
            Extract("NetCoffeeSetup.app.ico", AppIcon);
            if (!Self.Equals(Uninstaller, StringComparison.OrdinalIgnoreCase)) Retry(delegate { File.Copy(Self, Uninstaller, true); });

            CreateShortcut(StartMenuLnk, "", "NetCoffee - internet monitor");
            if (desktopShortcut) CreateShortcut(DesktopLnk, "--history", "NetCoffee - internet monitor and history");
            else TryDelete(DesktopLnk);

            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (autostart) k.SetValue("NetCoffee", "\"" + AppExe + "\"");
                else k.DeleteValue("NetCoffee", false);
            }

            using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", "NetCoffee");
                k.SetValue("DisplayVersion", Version);
                k.SetValue("Publisher", "NetCoffee (open source)");
                k.SetValue("DisplayIcon", AppIcon);
                k.SetValue("InstallLocation", InstallDir);
                k.SetValue("URLInfoAbout", "https://github.com/Fzhacking/NetCoffee");
                k.SetValue("UninstallString", "\"" + Uninstaller + "\" /uninstall");
                k.SetValue("QuietUninstallString", "\"" + Uninstaller + "\" /uninstall /S");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                long kb = (new FileInfo(AppExe).Length + new FileInfo(AppIcon).Length + new FileInfo(Uninstaller).Length) / 1024;
                k.SetValue("EstimatedSize", (int)kb, RegistryValueKind.DWord);
            }

            MarkSetupDone();
        }

        public static void Launch()
        {
            try { Process.Start(new ProcessStartInfo(AppExe) { WorkingDirectory = InstallDir }); } catch { }
        }

        /// <summary>The app offers its own first-run setup once; tell it that has been done. Other settings are kept.</summary>
        static void MarkSetupDone()
        {
            try
            {
                var js = new JavaScriptSerializer();
                var cfg = new Dictionary<string, object>();
                if (File.Exists(ConfigPath))
                {
                    cfg = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(ConfigPath));
                    if (cfg == null) return;
                }
                cfg["AskedSetup"] = true;
                File.WriteAllText(ConfigPath, js.Serialize(cfg));
            }
            catch { }   // unreadable settings: leave them alone, the app will simply ask once
        }

        // ---------------------------------------------------------------- uninstall

        static int RunUninstall(bool silent, bool removeData)
        {
            if (!silent)
            {
                if (MessageBox.Show("Remove NetCoffee from this PC?", "Uninstall NetCoffee", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                    return 0;
                removeData = MessageBox.Show("Also delete your NetCoffee settings and history log?\n\nChoose No to keep them for a later reinstall.",
                    "Uninstall NetCoffee", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
            }

            StopApp();
            TryDelete(DesktopLnk);
            TryDelete(StartMenuLnk);
            try { using (var k = Registry.CurrentUser.CreateSubKey(RunKey)) k.DeleteValue("NetCoffee", false); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch { }
            TryDelete(AppExe);
            TryDelete(AppIcon);

            bool runningFromInstallDir = Self.Equals(Uninstaller, StringComparison.OrdinalIgnoreCase);
            if (!runningFromInstallDir) TryDelete(Uninstaller);

            if (removeData && !runningFromInstallDir)
            {
                try { Directory.Delete(InstallDir, true); } catch { }
            }
            else if (runningFromInstallDir)
            {
                // A running exe cannot delete itself: hand the last step to cmd, which waits for us to exit.
                // Without /removedata the folder is only removed if nothing else (settings, log) is left in it.
                string rd = removeData ? "rmdir /s /q \"" + InstallDir + "\"" : "rmdir \"" + InstallDir + "\"";
                var psi = new ProcessStartInfo("cmd.exe", "/c ping 127.0.0.1 -n 3 >nul & del /f /q \"" + Uninstaller + "\" & " + rd);
                psi.CreateNoWindow = true; psi.UseShellExecute = false;
                psi.WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                try { Process.Start(psi); } catch { }
            }
            else
            {
                try { Directory.Delete(InstallDir, false); } catch { }   // only if empty
            }

            if (!silent)
                MessageBox.Show(removeData ? "NetCoffee has been removed." : "NetCoffee has been removed. Your settings and history were kept in\n" + InstallDir,
                    "Uninstall NetCoffee", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }

        // ---------------------------------------------------------------- helpers

        static void StopApp()
        {
            foreach (var p in Process.GetProcessesByName("NetCoffee"))
            {
                try { p.Kill(); p.WaitForExit(5000); } catch { }
                finally { p.Dispose(); }
            }
        }

        static void Retry(Action action)
        {
            for (int i = 0; ; i++)
            {
                try { action(); return; }
                catch (IOException) { if (i >= 14) throw; Thread.Sleep(300); }
                catch (UnauthorizedAccessException) { if (i >= 14) throw; Thread.Sleep(300); }
            }
        }

        static void Extract(string resource, string path)
        {
            Retry(delegate
            {
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource))
                {
                    if (s == null) throw new InvalidOperationException("This setup file is incomplete (missing " + resource + ").");
                    using (var f = File.Create(path)) s.CopyTo(f);
                }
            });
        }

        static void TryDelete(string path)
        {
            try { if (File.Exists(path)) Retry(delegate { File.Delete(path); }); } catch { }
        }

        static void CreateShortcut(string lnkPath, string args, string description)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(lnkPath));
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic lnk = shell.CreateShortcut(lnkPath);
            lnk.TargetPath = AppExe;
            lnk.Arguments = args;
            lnk.WorkingDirectory = InstallDir;
            lnk.IconLocation = AppIcon + ",0";
            lnk.Description = description;
            lnk.Save();
        }

        public static Icon LoadIcon(int size)
        {
            try
            {
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("NetCoffeeSetup.app.ico"))
                    return s == null ? null : new Icon(s, size, size);
            }
            catch { return null; }
        }
    }

    /// <summary>The one-page setup window.</summary>
    class SetupForm : Form
    {
        readonly CheckBox cbDesktop = new CheckBox(), cbAutostart = new CheckBox(), cbLaunch = new CheckBox();
        readonly Button btnInstall = new Button(), btnCancel = new Button();

        public SetupForm()
        {
            bool upgrade = Installer.IsInstalled;

            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9F);
            Text = "NetCoffee Setup";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(460, 330);
            BackColor = SystemColors.Window;
            var formIcon = Installer.LoadIcon(32);
            if (formIcon != null) Icon = formIcon;

            var big = Installer.LoadIcon(48);
            var pic = new PictureBox { Location = new Point(24, 20), Size = new Size(48, 48), SizeMode = PictureBoxSizeMode.Zoom };
            if (big != null) pic.Image = big.ToBitmap();

            var title = new Label { Text = "NetCoffee " + Installer.Version, Font = new Font("Segoe UI", 15F), AutoSize = true, Location = new Point(84, 18) };
            var sub = new Label { Text = "Always-on internet monitor for the Windows desktop", ForeColor = SystemColors.GrayText, AutoSize = true, Location = new Point(86, 50) };

            string intro = upgrade
                ? "NetCoffee " + (Installer.InstalledVersion ?? "") + " is already on this PC. Setup will replace it and keep your settings and history."
                : "Setup installs NetCoffee for your Windows account only. No administrator rights are needed.";
            var info = new Label { Text = intro, Location = new Point(24, 88), Size = new Size(412, 36) };
            var where = new Label { Text = "Folder: " + Installer.InstallDir, ForeColor = SystemColors.GrayText, AutoEllipsis = true, Location = new Point(24, 128), Size = new Size(412, 18) };

            cbDesktop.Text = "Add a Desktop shortcut";
            cbDesktop.Checked = !upgrade || Installer.DesktopShortcutExists;
            cbDesktop.Location = new Point(26, 160); cbDesktop.AutoSize = true;

            cbAutostart.Text = "Start NetCoffee when I sign in to Windows";
            cbAutostart.Checked = !upgrade || Installer.AutostartOn;
            cbAutostart.Location = new Point(26, 186); cbAutostart.AutoSize = true;

            cbLaunch.Text = "Open NetCoffee when setup finishes";
            cbLaunch.Checked = true;
            cbLaunch.Location = new Point(26, 212); cbLaunch.AutoSize = true;

            var bar = new Panel { BackColor = SystemColors.Control, Location = new Point(0, 270), Size = new Size(460, 60) };
            btnInstall.Text = upgrade ? "Update" : "Install";
            btnInstall.Size = new Size(96, 30); btnInstall.Location = new Point(244, 15);
            btnInstall.Click += OnInstall;
            btnCancel.Text = "Cancel";
            btnCancel.Size = new Size(96, 30); btnCancel.Location = new Point(348, 15);
            btnCancel.Click += delegate { Close(); };
            bar.Controls.Add(btnInstall); bar.Controls.Add(btnCancel);

            Controls.AddRange(new Control[] { pic, title, sub, info, where, cbDesktop, cbAutostart, cbLaunch, bar });
            AcceptButton = btnInstall; CancelButton = btnCancel;
            ResumeLayout(false);
            PerformLayout();
        }

        void OnInstall(object sender, EventArgs e)
        {
            btnInstall.Enabled = false; btnCancel.Enabled = false;
            Cursor = Cursors.WaitCursor;
            try
            {
                Installer.Install(cbDesktop.Checked, cbAutostart.Checked);
            }
            catch (Exception ex)
            {
                Cursor = Cursors.Default;
                MessageBox.Show(this, "Setup could not finish:\n\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                btnInstall.Enabled = true; btnCancel.Enabled = true;
                return;
            }
            Cursor = Cursors.Default;
            MessageBox.Show(this, "NetCoffee is installed.\n\nYou can open it from the Start menu" + (cbDesktop.Checked ? " or the Desktop shortcut." : "."),
                Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            if (cbLaunch.Checked) Installer.Launch();
            Close();
        }
    }
}
