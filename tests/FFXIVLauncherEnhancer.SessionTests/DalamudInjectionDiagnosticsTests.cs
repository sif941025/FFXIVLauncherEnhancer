using FFXIVLauncherEnhancer.Services;

public static class DalamudInjectionDiagnosticsTests
{
    public static int Run()
    {
        var failures = 0;
        var assertions = 0;
        var root = Path.Combine(
            Path.GetTempPath(),
            "FFXIVLauncherEnhancer-InjectionDiagnostics",
            Guid.NewGuid().ToString("N"));

        try
        {
            Directory.CreateDirectory(root);

            var arguments = DalamudInjectionDiagnostics.BuildArguments(
                42000,
                @"C:\Users\Test User\AppData\Roaming\XIVLauncher\addon\Hooks\14.0.0",
                @"C:\Users\Test User\AppData\Roaming\Enhancer\Profiles\profile\Dalamud\dalamudConfig.json",
                @"C:\Users\Test User\AppData\Roaming\Enhancer\Profiles\profile\Dalamud\installedPlugins",
                @"C:\Users\Test User\AppData\Roaming\XIVLauncher\dalamudAssets\123",
                "english",
                250,
                @"C:\Users\Test User\AppData\Roaming\Enhancer\Profiles\profile\Dalamud\temp",
                @"C:\Users\Test User\AppData\Roaming\Enhancer\Profiles\profile\Dalamud\logs",
                "enhancer-42000-20261217-194500000",
                noPlugins: true);

            Check("the command targets the exact running game PID using the official inject command",
                arguments.Count >= 2 &&
                arguments[0] == "inject" &&
                arguments[1] == "42000");

            Check("the command enables verbose diagnostics and per-run log naming",
                arguments.Contains("-v") &&
                arguments.Contains("--logname=enhancer-42000-20261217-194500000"));

            Check("the command preserves the official ACL and SeDebug flags",
                arguments.Contains("--fix-acl") &&
                arguments.Contains("--se-debug-privilege"));

            Check("the no-plugin option is passed only when explicitly requested",
                arguments.Contains("--no-plugin") &&
                !DalamudInjectionDiagnostics.BuildArguments(
                    42000,
                    @"C:\XIV",
                    @"C:\Profile\dalamudConfig.json",
                    @"C:\Profile\installedPlugins",
                    @"C:\XIV\dalamudAssets",
                    "english",
                    0,
                    @"C:\Profile\temp",
                    @"C:\Profile\logs",
                    "enhancer-42000-test",
                    noPlugins: false).Contains("--no-plugin"));

            Check("a zero exit code with the official Done marker is successful",
                DalamudInjectionDiagnostics.IsSuccessful(
                    0, "Done", "", "Done", "Dalamud boot completed"));

            Check("a zero exit code with Boot.Initialize failure is rejected",
                !DalamudInjectionDiagnostics.IsSuccessful(
                    0,
                    "",
                    "",
                    "Dalamud.Boot::Initialize returned 0x80070005",
                    ""));

            Check("a non-zero exit code is rejected even when a Done string appears",
                !DalamudInjectionDiagnostics.IsSuccessful(
                    -1, "Done", "", "Done", ""));

            Check("a zero exit code without the official boot completion marker is rejected",
                !DalamudInjectionDiagnostics.IsSuccessful(
                    0, "Injector started", "", "Loading assemblies...", ""));

            var logPath = Path.Combine(root, "injector.log");
            File.WriteAllLines(logPath, Enumerable.Range(1, 150).Select(i => $"line-{i}"));
            var tail = DalamudInjectionDiagnostics.ReadLogTail(logPath, maximumLines: 10)
                .Split(Environment.NewLine);
            Check("injector log tail collection returns the latest requested lines",
                tail.Length == 10 &&
                tail[0] == "line-141" &&
                tail[^1] == "line-150");

            var report = DalamudInjectionDiagnostics.BuildFailureDetails(
                exitCode: 0,
                logsDirectory: root,
                injectorLogPath: logPath,
                bootLogPath: Path.Combine(root, "boot.log"),
                standardOutput: "Injector started",
                standardError: "Warning: ACL adjustment incomplete",
                injectorLog: "Dalamud.Boot::Initialize returned 0x80070005",
                bootLog: "Access denied while initializing the boot module");

            Check("failure report includes exit code, stdout/stderr, both log files and the false-success warning",
                report.Contains("0x00000000", StringComparison.Ordinal) &&
                report.Contains("Injector started", StringComparison.Ordinal) &&
                report.Contains("ACL adjustment incomplete", StringComparison.Ordinal) &&
                report.Contains("Access denied while initializing", StringComparison.Ordinal) &&
                report.Contains("not treated as a successful injection", StringComparison.Ordinal));

            Console.WriteLine();
            Console.WriteLine($"{assertions - failures}/{assertions} Dalamud injection diagnostics tests passed.");
            return failures;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"FAIL  Dalamud injection diagnostics test setup: {ex}");
            return failures + 1;
        }
        finally
        {
            try
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, recursive: true);
            }
            catch
            {
                // Best-effort cleanup of isolated test data.
            }
        }

        void Check(string name, bool passed)
        {
            assertions++;
            Console.WriteLine($"{(passed ? "PASS" : "FAIL")}  {name}");
            if (!passed)
                failures++;
        }
    }
}
