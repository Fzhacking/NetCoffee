using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;

[assembly: AssemblyTitle("NetWidget")]
[assembly: AssemblyDescription("Always-on internet connection and speed monitor for the Windows desktop")]
[assembly: AssemblyProduct("NetWidget")]
[assembly: AssemblyCopyright("MIT License")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]
[assembly: ComVisible(false)]

namespace NetWidget
{
    public static class Program
    {
        [STAThread]
        public static int Main()
        {
            bool createdNew;
            // Same mutex name as the PowerShell edition, so only one NetWidget of either kind runs.
            using (var mutex = new Mutex(true, @"Local\NetWidget_SingleInstance", out createdNew))
            {
                if (!createdNew) return 0;
                var app = new Application();
                app.ShutdownMode = ShutdownMode.OnMainWindowClose;
                app.DispatcherUnhandledException += (s, e) =>
                {
                    MessageBox.Show("NetWidget hit an unexpected error:\n\n" + e.Exception.Message, "NetWidget",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                    e.Handled = true;
                };
                var window = new MainWindow();
                int rc = app.Run(window);
                GC.KeepAlive(mutex);
                return rc;
            }
        }
    }
}
