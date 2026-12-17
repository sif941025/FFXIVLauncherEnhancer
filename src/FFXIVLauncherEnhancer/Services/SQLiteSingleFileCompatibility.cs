using System;
using System.IO;

namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// Works around System.Data.SQLite 1.0.118 failing to find its configure
/// directory when running from a .NET single-file executable.
/// Must be called before the first SQLiteConnection is constructed.
/// </summary>
public static class SQLiteSingleFileCompatibility
{
    public const string ConfigureDirectoryEnvironmentVariable = "SQLite_ConfigureDirectory";
    public const string DisableConfigureEnvironmentVariable = "SQLite_NoConfigure";

    public static string Configure(string? applicationBaseDirectory = null)
    {
        var directory = string.IsNullOrWhiteSpace(applicationBaseDirectory)
            ? AppContext.BaseDirectory
            : applicationBaseDirectory;

        if (string.IsNullOrWhiteSpace(directory))
            throw new InvalidOperationException(
                "Unable to determine the application directory required by System.Data.SQLite.");

        var fullDirectory = Path.GetFullPath(directory);
        if (!Directory.Exists(fullDirectory))
            throw new DirectoryNotFoundException(
                $"The SQLite configure directory does not exist: {fullDirectory}");

        // System.Data.SQLite's single-file workaround: its Configure directory
        // normally comes from Assembly.Location, which is empty in bundled apps.
        Environment.SetEnvironmentVariable(
            ConfigureDirectoryEnvironmentVariable,
            fullDirectory,
            EnvironmentVariableTarget.Process);

        // System.Data.SQLite 1.0.118 has a documented single-file defect in
        // ConfigureViaOneFile. This upstream-supported switch bypasses that
        // failing configuration-file lookup entirely.
        Environment.SetEnvironmentVariable(
            DisableConfigureEnvironmentVariable,
            "1",
            EnvironmentVariableTarget.Process);

        return fullDirectory;
    }
}
