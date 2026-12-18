using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using FFXIVLauncherEnhancer.Services;

namespace FFXIVLauncherEnhancer;

public partial class App : System.Windows.Application
{
#if BETA_BUILD
    private static readonly string LogDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SIF Shifts", "FFXIVLauncherEnhancer-Beta", "Logs");
#else
    private static readonly string LogDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SIF Shifts", "FFXIVLauncherEnhancer", "Logs");
#endif

    private static string LogPath => Path.Combine(LogDirectory, "startup.log");

    protected override void OnStartup(StartupEventArgs e)
    {
        // Must run before any System.Data.SQLite connection is constructed.
        SQLiteSingleFileCompatibility.Configure();
        Directory.SetCurrentDirectory(AppContext.BaseDirectory);
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        base.OnStartup(e);

        try
        {
            var window = new MainWindow();
            MainWindow = window;
            window.Show();
        }
        catch (Exception ex)
        {
            WriteCrashLog("MainWindow startup failed", ex);
            MessageBox.Show(
                "FFXIV Launcher Enhancer Unable to complete startup.\n\n" +
                ex.GetType().FullName + ": " + ex.Message + "\n\n" +
                "Error log saved to:\n" + LogPath,
                "FFXIV Launcher Enhancer Startup Failed",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(-1);
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        WriteCrashLog("Dispatcher unhandled exception", e.Exception);
        MessageBox.Show(
            "An unhandled error occurred:\n\n" + e.Exception.Message +
            "\n\nDetailed log:\n" + LogPath,
            "FFXIV Launcher Enhancer An Error Occurred",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
            WriteCrashLog("AppDomain unhandled exception", ex);
        else
            WriteCrashLog("AppDomain unhandled exception", new Exception(e.ExceptionObject?.ToString() ?? "Unknown fatal error"));
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        WriteCrashLog("Unobserved task exception", e.Exception);
        e.SetObserved();
    }

    private static void WriteCrashLog(string title, Exception exception)
    {
        try
        {
            Directory.CreateDirectory(LogDirectory);
            var entry = new StringBuilder()
                .AppendLine("==================================================")
                .AppendLine(DateTimeOffset.Now.ToString("O"))
                .AppendLine(title)
                .AppendLine(exception.ToString())
                .ToString();
            File.AppendAllText(LogPath, entry, Encoding.UTF8);
        }
        catch
        {
            // Crash reporting must never cause another startup failure.
        }
    }
}
