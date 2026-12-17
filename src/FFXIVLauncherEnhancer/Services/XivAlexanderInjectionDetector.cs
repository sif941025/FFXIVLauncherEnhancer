using System.Diagnostics;
using System.IO;

namespace FFXIVLauncherEnhancer.Services;

public sealed record XivAlexanderInjectionStatus(
    bool GameRunning,
    bool InjectionDetected,
    bool ModuleInspectionSucceeded,
    string? ProcessName,
    int? ProcessId,
    string? GameExecutablePath,
    string? XivAlexanderModulePath,
    string? Version,
    string? ErrorMessage);

/// <summary>
/// Read-only check of modules loaded inside the current FFXIV process.
/// Does not inject, unload, or modify game processes.
/// </summary>
public sealed class XivAlexanderInjectionDetector
{
    public XivAlexanderInjectionStatus Inspect()
    {
        var gameRunning = false;
        var allProcessesInspected = true;
        string? lastProcessName = null;
        int? lastProcessId = null;
        string? lastGamePath = null;
        string? inspectionError = null;

        foreach (var processName in new[] { "ffxiv_dx11", "ffxiv" })
        {
            Process[] processes;
            try
            {
                processes = Process.GetProcessesByName(processName);
            }
            catch (Exception ex)
            {
                allProcessesInspected = false;
                inspectionError ??= ex.Message;
                continue;
            }

            foreach (var process in processes)
            {
                using (process)
                {
                    try
                    {
                        if (process.HasExited)
                            continue;

                        gameRunning = true;
                        lastProcessName = process.ProcessName;
                        lastProcessId = process.Id;

                        try
                        {
                            lastGamePath = process.MainModule?.FileName;
                        }
                        catch (Exception ex)
                        {
                            allProcessesInspected = false;
                            inspectionError ??= ex.Message;
                        }

                        try
                        {
                            foreach (ProcessModule module in process.Modules)
                            {
                                var modulePath = module.FileName;
                                if (!IsXivAlexanderModule(module.ModuleName, modulePath, out var version))
                                    continue;

                                return new XivAlexanderInjectionStatus(
                                    true,
                                    true,
                                    true,
                                    process.ProcessName,
                                    process.Id,
                                    lastGamePath,
                                    modulePath,
                                    version,
                                    null);
                            }
                        }
                        catch (Exception ex)
                        {
                            allProcessesInspected = false;
                            inspectionError ??= ex.Message;
                        }
                    }
                    catch (Exception ex)
                    {
                        allProcessesInspected = false;
                        inspectionError ??= ex.Message;
                    }
                }
            }
        }

        return new XivAlexanderInjectionStatus(
            gameRunning,
            false,
            allProcessesInspected,
            lastProcessName,
            lastProcessId,
            lastGamePath,
            null,
            null,
            inspectionError);
    }

    private static bool IsXivAlexanderModule(string moduleName, string modulePath, out string? version)
    {
        version = null;
        var name = Path.GetFileName(moduleName);

        if (name.Equals("XivAlexander64.dll", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("XivAlexander32.dll", StringComparison.OrdinalIgnoreCase))
        {
            version = TryGetVersion(modulePath);
            return true;
        }

        // In the current loader, the proxy may be named d3d11.dll while its
        // PE version metadata identifies it as "XivAlexander Main DLL".
        try
        {
            var info = FileVersionInfo.GetVersionInfo(modulePath);
            var description = info.FileDescription ?? string.Empty;
            var product = info.ProductName ?? string.Empty;
            if (!description.Contains("XivAlexander", StringComparison.OrdinalIgnoreCase) &&
                !product.Contains("XivAlexander", StringComparison.OrdinalIgnoreCase))
                return false;

            version = !string.IsNullOrWhiteSpace(info.ProductVersion)
                ? info.ProductVersion
                : info.FileVersion;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    private static string? TryGetVersion(string path)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            return !string.IsNullOrWhiteSpace(info.ProductVersion)
                ? info.ProductVersion
                : info.FileVersion;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}
