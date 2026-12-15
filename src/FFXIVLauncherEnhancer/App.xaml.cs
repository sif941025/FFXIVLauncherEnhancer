using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;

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
                "FFXIV Launcher Enhancer 無法完成啟動。\n\n" +
                ex.GetType().FullName + ": " + ex.Message + "\n\n" +
                "錯誤紀錄已保存至：\n" + LogPath,
                "FFXIV Launcher Enhancer 啟動失敗",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(-1);
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        WriteCrashLog("Dispatcher unhandled exception", e.Exception);
        MessageBox.Show(
            "程式執行時發生未處理錯誤：\n\n" + e.Exception.Message +
            "\n\n詳細紀錄：\n" + LogPath,
            "FFXIV Launcher Enhancer 發生錯誤",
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
