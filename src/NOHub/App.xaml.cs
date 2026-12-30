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
            if (e.Args.Length >= 3 && string.Equals(e.Args[0], "--steam-query", StringComparison.Ordinal))
            {
                try
                {
                    NOHub.Services.ServerBrowserService.RunSteamQueryWorker(e.Args[1], e.Args[2]);
                }
                catch (Exception ex)
                {
                    try
                    {
                        string errJson = System.Text.Json.JsonSerializer.Serialize(new { error = ex.Message });
                        File.WriteAllText(e.Args[2], errJson);
                    }
                    catch { }
                }
                Environment.Exit(0);
                return;
            }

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
