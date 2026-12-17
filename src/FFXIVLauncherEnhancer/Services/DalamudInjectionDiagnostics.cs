using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// Builds the current official Dalamud Injector manual-injection command and
/// verifies the boot-completion marker that the injector's process exit code
/// alone does not reliably represent.
/// </summary>
public static class DalamudInjectionDiagnostics
{
    private static readonly string[] FailureMarkers =
    [
        "Dalamud.Boot::Initialize returned",
        "Operation failed.",
        "No suitable target process has been found.",
        "Could not find process with PID:"
    ];

    public static string CreateLogName(int processId, DateTime utcNow) =>
        $"enhancer-{processId.ToString(CultureInfo.InvariantCulture)}-{utcNow.ToUniversalTime():yyyyMMdd-HHmmssfff}";

    public static IReadOnlyList<string> BuildArguments(
        int processId,
        string workingDirectory,
        string configurationPath,
        string pluginDirectory,
        string assetDirectory,
        string clientLanguage,
        int injectionDelayMs,
        string tempDirectory,
        string logDirectory,
        string logName,
        bool noPlugins)
    {
        if (processId <= 0)
            throw new ArgumentOutOfRangeException(nameof(processId));
        ValidatePath(workingDirectory, nameof(workingDirectory));
        ValidatePath(configurationPath, nameof(configurationPath));
        ValidatePath(pluginDirectory, nameof(pluginDirectory));
        ValidatePath(assetDirectory, nameof(assetDirectory));
        ValidatePath(tempDirectory, nameof(tempDirectory));
        ValidatePath(logDirectory, nameof(logDirectory));
        ArgumentException.ThrowIfNullOrWhiteSpace(clientLanguage);

        if (injectionDelayMs is < 0 or > 30_000)
            throw new ArgumentOutOfRangeException(nameof(injectionDelayMs));

        if (string.IsNullOrWhiteSpace(logName) ||
            logName.Length > 64 ||
            !Regex.IsMatch(logName, "^[A-Za-z0-9._-]+$", RegexOptions.CultureInvariant))
        {
            throw new ArgumentException("The injector log name contains unsupported characters.", nameof(logName));
        }

        var arguments = new List<string>
        {
            "inject",
            processId.ToString(CultureInfo.InvariantCulture),
            "-v",
            $"--dalamud-working-directory={workingDirectory}",
            $"--dalamud-configuration-path={configurationPath}",
            $"--dalamud-plugin-directory={pluginDirectory}",
            $"--dalamud-asset-directory={assetDirectory}",
            $"--dalamud-client-language={clientLanguage}",
            $"--dalamud-delay-initialize={injectionDelayMs.ToString(CultureInfo.InvariantCulture)}",
            $"--dalamud-temp-directory={tempDirectory}",
            $"--logpath={logDirectory}",
            $"--logname={logName}",
            "--fix-acl",
            "--se-debug-privilege"
        };

        if (noPlugins)
            arguments.Add("--no-plugin");

        return arguments;
    }

    public static bool IsSuccessful(
        int exitCode,
        string? standardOutput,
        string? standardError,
        string? injectorLog,
        string? bootLog)
    {
        if (exitCode != 0)
            return false;

        var combined = string.Join(
            Environment.NewLine,
            new[] { standardOutput, standardError, injectorLog, bootLog }
                .Where(value => !string.IsNullOrWhiteSpace(value)));

        if (FailureMarkers.Any(marker =>
                combined.Contains(marker, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        // Current official Dalamud.Injector logs "Done" only after
        // Dalamud.Boot::Initialize has returned a non-error result.
        return Regex.IsMatch(combined, @"\bDone\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    public static string ReadLogTail(string path, int maximumLines = 100)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (maximumLines is < 1 or > 500)
            throw new ArgumentOutOfRangeException(nameof(maximumLines));

        if (!File.Exists(path))
            return "(log file was not created)";

        try
        {
            var tail = new Queue<string>(maximumLines);
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

            while (reader.ReadLine() is { } line)
            {
                if (tail.Count == maximumLines)
                    tail.Dequeue();
                tail.Enqueue(line);
            }

            return tail.Count == 0
                ? "(log file is empty)"
                : string.Join(Environment.NewLine, tail);
        }
        catch (Exception ex)
        {
            return $"(unable to read log: {ex.GetType().Name}: {ex.Message})";
        }
    }

    public static string BuildFailureDetails(
        int exitCode,
        string logsDirectory,
        string injectorLogPath,
        string bootLogPath,
        string? standardOutput,
        string? standardError,
        string? injectorLog,
        string? bootLog)
    {
        var builder = new StringBuilder();
        builder.AppendLine(
            $"Official Dalamud Injector exit code: {exitCode} (0x{unchecked((uint)exitCode):X8}).");
        builder.AppendLine($"Profile log folder: {logsDirectory}");
        builder.AppendLine($"Injector log: {injectorLogPath}");
        builder.AppendLine($"Boot log: {bootLogPath}");

        AppendSection(builder, "Injector stdout", standardOutput);
        AppendSection(builder, "Injector stderr", standardError);
        AppendSection(builder, "dalamud.injector log (tail)", injectorLog);
        AppendSection(builder, "dalamud.boot log (tail)", bootLog);

        if (exitCode == 0 &&
            !IsSuccessful(exitCode, standardOutput, standardError, injectorLog, bootLog))
        {
            builder.AppendLine();
            builder.AppendLine(
                "The injector process exited with code 0 but did not report successful Dalamud boot initialization. " +
                "This is not treated as a successful injection.");
        }

        var report = builder.ToString().Trim();
        const int maximumCharacters = 30_000;
        return report.Length <= maximumCharacters
            ? report
            : report[^maximumCharacters..];
    }

    private static void AppendSection(StringBuilder builder, string title, string? value)
    {
        builder.AppendLine();
        builder.AppendLine($"--- {title} ---");
        builder.AppendLine(string.IsNullOrWhiteSpace(value) ? "(no output)" : value.Trim());
    }

    private static void ValidatePath(string value, string parameterName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (value.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
            throw new ArgumentException("The path contains invalid characters.", parameterName);
    }
}
