using System;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;

[assembly: AssemblyTitle("NetCoffee")]
[assembly: AssemblyDescription("Always-on internet connection and speed monitor with history, for the Windows desktop")]
[assembly: AssemblyProduct("NetCoffee")]
[assembly: AssemblyCopyright("MIT License")]
[assembly: AssemblyVersion("1.3.0.0")]
[assembly: AssemblyFileVersion("1.3.0.0")]
[assembly: ComVisible(false)]

namespace NetCoffee
{
    public static class Program
    {
        public const string MutexName = @"Local\NetCoffee_SingleInstance";
        public const string ShowHistoryEvent = @"Local\NetCoffee_ShowHistory";

        /// <summary>Set by the running instance when it wants another copy started after it exits.</summary>
        public static string RelaunchAfterExit;

        [STAThread]
        public static int Main(string[] args)
        {
            bool showHistory = args.Any(a => a.Equals("--history", StringComparison.OrdinalIgnoreCase));
            bool setup = args.Any(a => a.Equals("--setup", StringComparison.OrdinalIgnoreCase));

            // Export the log as a PDF report and exit; works whether or not NetCoffee is already running.
            if (args.Any(a => a.Equals("--pdf", StringComparison.OrdinalIgnoreCase))) return PdfReport.RunCli(args);

            if (setup)
            {
                // Silent install: copy to %LOCALAPPDATA%\NetCoffee, autostart, Desktop shortcut, then run it.
                Config.MigrateFromNetWidget();
                string exe = Setup.InstallAll();
                var cfg = Config.Load(); cfg.AskedSetup = true; cfg.Save();
                Process.Start(exe);
                return 0;
            }

            bool createdNew;
            var mutex = new Mutex(true, MutexName, out createdNew);
            if (!createdNew)
            {
                // Another NetCoffee is running: ask it to show the History window and leave.
                try
                {
                    EventWaitHandle ev;
                    if (EventWaitHandle.TryOpenExisting(ShowHistoryEvent, out ev)) { ev.Set(); ev.Dispose(); }
                }
                catch { }
                mutex.Dispose();
                return 0;
            }

            int rc;
            try
            {
                Config.MigrateFromNetWidget();
                var app = new Application();
                app.ShutdownMode = ShutdownMode.OnMainWindowClose;
                app.DispatcherUnhandledException += (s, e) =>
                {
                    MessageBox.Show("NetCoffee hit an unexpected error:\n\n" + e.Exception.Message, "NetCoffee",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                    e.Handled = true;
                };
                var window = new MainWindow(showHistory);
                rc = app.Run(window);
            }
            finally
            {
                try { mutex.ReleaseMutex(); } catch { }
                mutex.Dispose();
            }

            if (!string.IsNullOrEmpty(RelaunchAfterExit))
            {
                try { Process.Start(RelaunchAfterExit); } catch { }
            }
            return rc;
        }
    }
}
