using System;
using System.IO;
using FFXIVLauncherEnhancer.Services;

public static class SQLiteSingleFileCompatibilityTests
{
    public static int Run()
    {
        var failures = 0;
        var previousValue = Environment.GetEnvironmentVariable(
            SQLiteSingleFileCompatibility.ConfigureDirectoryEnvironmentVariable);
        var previousNoConfigureValue = Environment.GetEnvironmentVariable(
            SQLiteSingleFileCompatibility.DisableConfigureEnvironmentVariable);

        try
        {
            var expectedDirectory = Path.GetFullPath(AppContext.BaseDirectory);
            var actualDirectory = SQLiteSingleFileCompatibility.Configure();

            Check("SQLite configure directory resolves to the application base directory",
                string.Equals(actualDirectory, expectedDirectory, StringComparison.OrdinalIgnoreCase));

            Check("SQLite_ConfigureDirectory is set for the current process before database initialization",
                string.Equals(
                    Environment.GetEnvironmentVariable(
                        SQLiteSingleFileCompatibility.ConfigureDirectoryEnvironmentVariable),
                    expectedDirectory,
                    StringComparison.OrdinalIgnoreCase));

            Check("SQLite configure directory is an existing absolute directory",
                Path.IsPathFullyQualified(actualDirectory) && Directory.Exists(actualDirectory));

            Check("SQLite_NoConfigure disables the broken 1.0.118 single-file configure path",
                Environment.GetEnvironmentVariable(
                    SQLiteSingleFileCompatibility.DisableConfigureEnvironmentVariable) == "1");
        }
        finally
        {
            Environment.SetEnvironmentVariable(
                SQLiteSingleFileCompatibility.ConfigureDirectoryEnvironmentVariable,
                previousValue,
                EnvironmentVariableTarget.Process);
            Environment.SetEnvironmentVariable(
                SQLiteSingleFileCompatibility.DisableConfigureEnvironmentVariable,
                previousNoConfigureValue,
                EnvironmentVariableTarget.Process);
        }

        Console.WriteLine();
        Console.WriteLine($"{4 - failures}/4 SQLite single-file compatibility tests passed.");
        return failures;

        void Check(string name, bool passed)
        {
            Console.WriteLine($"{(passed ? "PASS" : "FAIL")}  {name}");
            if (!passed)
                failures++;
        }
    }
}
