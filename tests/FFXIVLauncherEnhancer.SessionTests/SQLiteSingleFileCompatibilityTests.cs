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
        }
        finally
        {
            Environment.SetEnvironmentVariable(
                SQLiteSingleFileCompatibility.ConfigureDirectoryEnvironmentVariable,
                previousValue,
                EnvironmentVariableTarget.Process);
        }

        Console.WriteLine();
        Console.WriteLine($"{3 - failures}/3 SQLite single-file compatibility tests passed.");
        return failures;

        void Check(string name, bool passed)
        {
            Console.WriteLine($"{(passed ? "PASS" : "FAIL")}  {name}");
            if (!passed)
                failures++;
        }
    }
}
