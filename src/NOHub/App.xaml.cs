using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;

namespace NOHub
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            DispatcherUnhandledException += (_, args) =>
            {
                LogCrash("DispatcherUnhandledException", args.Exception);
                args.Handled = true;
            };

            TaskScheduler.UnobservedTaskException += (_, args) =>
            {
                LogCrash("UnobservedTaskException", args.Exception);
                args.SetObserved();
            };

            AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            {
                if (args.ExceptionObject is Exception ex)
                    LogCrash("AppDomainUnhandledException", ex);
            };
        }

        private static void LogCrash(string kind, Exception ex)
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NOHub");
                Directory.CreateDirectory(dir);
                string line = $"[{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ}] [{kind}] {ex}\n";
                File.AppendAllText(Path.Combine(dir, "crash.log"), line);
            }
            catch { }
        }
    }
}
