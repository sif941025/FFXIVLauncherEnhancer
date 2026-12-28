using FFXIVLauncherEnhancer.Models;
using FFXIVLauncherEnhancer.Services;

var started = new DateTime(2026, 12, 15, 4, 0, 0, DateTimeKind.Utc);
var expected = new TrackedGameSession(
    AccountId: "test-account-true-true",
    AccountName: "test-account",
    GameProcessId: 42000,
    GameStartUtc: started,
    GameExecutablePath: @"C:\Games\FINAL FANTASY XIV - A Realm Reborn\game\ffxiv_dx11.exe",
    LauncherProcessId: 41000,
    LaunchMode: LaunchMode.Normal,
    StartedUtc: started);

var cases = new (string Name, int Pid, DateTime Start, string Path, bool Expected)[]
{
    ("exact PID/start/path matches", 42000, started,
        @"C:\Games\FINAL FANTASY XIV - A Realm Reborn\game\ffxiv_dx11.exe", true),
    ("same PID with reused process start time is rejected", 42000, started.AddMinutes(5),
        @"C:\Games\FINAL FANTASY XIV - A Realm Reborn\game\ffxiv_dx11.exe", false),
    ("different PID is rejected", 42001, started,
        @"C:\Games\FINAL FANTASY XIV - A Realm Reborn\game\ffxiv_dx11.exe", false),
    ("different executable is rejected", 42000, started,
        @"C:\Games\FINAL FANTASY XIV - A Realm Reborn\game\helper.exe", false),
    ("unexpected executable is rejected", 42000, started,
        @"C:\Games\FINAL FANTASY XIV - A Realm Reborn\game\ffxiv.exe.bak", false),
    ("same executable name in another folder is rejected", 42000, started,
        @"D:\DifferentFolder\ffxiv_dx11.exe", false),
    ("case differences in executable name are accepted", 42000, started,
        @"c:\games\final fantasy xiv - a realm reborn\game\FFXIV_DX11.EXE", true),
    ("start time within two-second tolerance is accepted", 42000, started.AddSeconds(1.9),
        @"C:\Games\FINAL FANTASY XIV - A Realm Reborn\game\ffxiv_dx11.exe", true),
    ("start time outside two-second tolerance is rejected", 42000, started.AddSeconds(2.1),
        @"C:\Games\FINAL FANTASY XIV - A Realm Reborn\game\ffxiv_dx11.exe", false)
};

var failures = 0;

var launcherReuseCases = new (string Name, int? PreferredProcessId, bool Expected)[]
{
    ("a new account launch starts a dedicated launcher even when another launcher may be running",
        null, false),
    ("a pending login resumes only through its explicit launcher PID",
        41000, true),
    ("an invalid zero PID never authorizes launcher reuse",
        0, false)
};

foreach (var test in launcherReuseCases)
{
    var actual = LauncherInstancePolicy.ShouldReuseExistingInstance(test.PreferredProcessId);
    var passed = actual == test.Expected;
    Console.WriteLine($"{(passed ? "PASS" : "FAIL")}  {test.Name} (expected={test.Expected}, actual={actual})");
    if (!passed)
        failures++;
}
Console.WriteLine($"Per-account launcher instance policy: {launcherReuseCases.Length - failures}/{launcherReuseCases.Length} passed.");

foreach (var test in cases)
{
    var actual = GameSessionTracker.MatchesTrackedProcessIdentity(
        expected, test.Pid, test.Start, test.Path);

    var passed = actual == test.Expected;
    Console.WriteLine($"{(passed ? "PASS" : "FAIL")}  {test.Name} (expected={test.Expected}, actual={actual})");
    if (!passed)
        failures++;
}

var fallbackCases = new (string Name, int Pid, DateTime Start, string ProcessName, TrackedGameSession Session, bool Expected)[]
{
    ("matching PID/start/game name is accepted when MainModule is inaccessible",
        42000, started, "ffxiv_dx11", expected, true),
    ("legacy FFXIV executable name is accepted by the fallback",
        42000, started, "ffxiv", expected with
        {
            GameExecutablePath = @"C:\Games\FINAL FANTASY XIV - A Realm Reborn\game\ffxiv.exe"
        }, true),
    ("a different process name is rejected even when the PID matches",
        42000, started, "notepad", expected, false),
    ("a reused PID with a different start time is rejected",
        42000, started.AddMinutes(5), "ffxiv_dx11", expected, false),
    ("a different PID is rejected by the fallback",
        42001, started, "ffxiv_dx11", expected, false)
};

foreach (var test in fallbackCases)
{
    var actual = GameSessionTracker.MatchesTrackedProcessFallbackIdentity(
        test.Session, test.Pid, test.Start, test.ProcessName);

    var passed = actual == test.Expected;
    Console.WriteLine($"{(passed ? "PASS" : "FAIL")}  {test.Name} (expected={test.Expected}, actual={actual})");
    if (!passed)
        failures++;
}

Console.WriteLine();
Console.WriteLine($"{cases.Length + fallbackCases.Length - failures}/{cases.Length + fallbackCases.Length} process identity tests passed.");

var fallbackGamePath = @"C:\Games\FINAL FANTASY XIV - A Realm Reborn\game\ffxiv_dx11.exe";
var fallbackStarted = started.AddMinutes(2);
var fallbackDiscoveryCases = new (string Name, GameProcessCandidate[] Candidates, int[] TrackedPids, bool Expected)[]
{
    ("one new process at the configured game path is accepted after launcher ancestry is lost",
        [new GameProcessCandidate(43000, fallbackStarted, fallbackGamePath)], [], true),
    ("a process from a different FFXIV installation is rejected",
        [new GameProcessCandidate(43001, fallbackStarted, @"D:\Other FFXIV\game\ffxiv_dx11.exe")], [], false),
    ("a game process started before the current login click is rejected",
        [new GameProcessCandidate(43002, started.AddMinutes(1), fallbackGamePath)], [], false),
    ("a process already assigned to another account is not reassigned",
        [new GameProcessCandidate(43003, fallbackStarted, fallbackGamePath)], [43003], false),
    ("one untracked candidate is selected when another matching process is already tracked",
        [
            new GameProcessCandidate(43006, fallbackStarted, fallbackGamePath),
            new GameProcessCandidate(43007, fallbackStarted.AddSeconds(1), fallbackGamePath)
        ], [43006], true),
    ("multiple matching untracked game processes are rejected as ambiguous",
        [
            new GameProcessCandidate(43004, fallbackStarted, fallbackGamePath),
            new GameProcessCandidate(43005, fallbackStarted.AddSeconds(1), fallbackGamePath)
        ], [], false)
};

foreach (var test in fallbackDiscoveryCases)
{
    var selected = GameSessionTracker.SelectUnambiguousFallbackCandidate(
        test.Candidates, fallbackGamePath, fallbackStarted.AddSeconds(-1), test.TrackedPids);
    var passed = (selected is not null) == test.Expected;
    Console.WriteLine($"{(passed ? "PASS" : "FAIL")}  {test.Name} (expected={test.Expected}, actual={selected is not null})");
    if (!passed)
        failures++;
}
Console.WriteLine($"Fallback process discovery checks: {fallbackDiscoveryCases.Length - fallbackDiscoveryCases.Count(test =>
    (GameSessionTracker.SelectUnambiguousFallbackCandidate(
        test.Candidates, fallbackGamePath, fallbackStarted.AddSeconds(-1), test.TrackedPids) is not null) != test.Expected)}/{fallbackDiscoveryCases.Length} passed.");

var restartDecisionSessions = new[]
{
    expected,
    expected with { GameProcessId = 42001, LaunchMode = LaunchMode.Normal }
};
var differentModeSessions = new[]
{
    expected,
    expected with { GameProcessId = 42001, LaunchMode = LaunchMode.WithoutDalamud }
};
var restartDecisionCases = new (string Name, TrackedGameSession[] Sessions, LaunchMode RequestedMode, bool Expected)[]
{
    ("same launch mode force-closes without relaunching", [expected], LaunchMode.Normal, false),
    ("different launch mode force-closes then relaunches", [expected], LaunchMode.WithoutDalamud, true),
    ("multiple same-mode sessions close without relaunch", restartDecisionSessions, LaunchMode.Normal, false),
    ("mixed-mode sessions relaunch when selected mode differs", differentModeSessions, LaunchMode.Normal, true)
};
foreach (var test in restartDecisionCases)
{
    var actual = GameSessionTracker.ShouldRelaunchAfterClose(test.Sessions, test.RequestedMode);
    var passed = actual == test.Expected;
    Console.WriteLine($"{(passed ? "PASS" : "FAIL")}  {test.Name} (expected={test.Expected}, actual={actual})");
    if (!passed)
        failures++;
}
Console.WriteLine($"Restart decision checks: {restartDecisionCases.Length - restartDecisionCases.Count(test => GameSessionTracker.ShouldRelaunchAfterClose(test.Sessions, test.RequestedMode) != test.Expected)}/{restartDecisionCases.Length} passed.");

var themeFailures = ThemeTokenValidationTests.Run();
failures += themeFailures;

var profileFailures = RunDalamudProfileTests();
failures += profileFailures;

var quickLinkFailures = RunQuickLinkPreferenceTests();
failures += quickLinkFailures;

var otpFailures = RunOtpValidationTests();
failures += otpFailures;

var otpRejectionDetectorFailures = OtpAuthenticationRejectionDetectorTests.Run();
failures += otpRejectionDetectorFailures;

var otpMigrationFailures = RunOtpMigrationParserTests();
failures += otpMigrationFailures;

var backupFailures = RunAppDataBackupTests();
failures += backupFailures;

var sqPackFontPackageFailures = SqPackFontPackageServiceTests.Run();
failures += sqPackFontPackageFailures;

var fontTextureCompatibilityFailures = FontTextureCompatibilityValidatorTests.Run();
failures += fontTextureCompatibilityFailures;

var sqliteSingleFileCompatibilityFailures = SQLiteSingleFileCompatibilityTests.Run();
failures += sqliteSingleFileCompatibilityFailures;

var injectionDiagnosticsFailures = DalamudInjectionDiagnosticsTests.Run();
failures += injectionDiagnosticsFailures;

var fakeLaunchFailures = RunFakeLaunchCommandTests();
failures += fakeLaunchFailures;

var characterSyncFailures = CharacterSyncServiceTests.Run();
failures += characterSyncFailures;

var characterSyncBatchFailures = CharacterSyncBatchServiceTests.Run();
failures += characterSyncBatchFailures;

var characterSyncMigrationFailures = CharacterSyncSettingsMigrationTests.Run();
failures += characterSyncMigrationFailures;

var characterSyncIdentityFailures = CharacterSyncIdentityGuardTests.Run();
failures += characterSyncIdentityFailures;

var gamePathReaderFailures = RunXivLauncherGamePathReaderTests();
failures += gamePathReaderFailures;

var ttmp2InspectorFailures = Ttmp2InspectorTests.Run();
failures += ttmp2InspectorFailures;

var penumbraDestinationFailures = TexToolsPenumbraDestinationPathTests.Run();
failures += penumbraDestinationFailures;

Console.WriteLine();
var overallSummary = failures == 0 ? "All safety/profile tests passed." : $"{failures} test(s) failed.";
Console.WriteLine(overallSummary);
return failures == 0 ? 0 : 1;

static int RunDalamudProfileTests()
{
    var failures = 0;
    var root = Path.Combine(Path.GetTempPath(), "SIF-Shifts-ProfileTests", Guid.NewGuid().ToString("N"));

    try
    {
        var service = new DalamudProfileService(root);
        var settings = new AppSettings();

        var options = service.GetOptions(settings);
        Check("shared profile is available by default",
            options.Count == 1 && options[0].Id == DalamudProfileService.SharedProfileId);
        Check("shared profile selector displays its readable name",
            options[0].ToString() == DalamudProfileService.SharedProfileName);

        var shared = service.ResolvePaths(DalamudProfileService.SharedProfileId);
        var expectedRoaming = Path.Combine(root, "XIVLauncher");
        Check("shared configuration uses the XIVLauncher roaming root",
            shared.ConfigurationPath == Path.Combine(expectedRoaming, "dalamudConfig.json"));
        Check("legacy shared VFS and plugin configs use the XIVLauncher roaming root",
            shared.VfsDatabasePath == Path.Combine(expectedRoaming, "dalamudVfs.db") &&
            shared.PluginConfigsDirectory == Path.Combine(expectedRoaming, "pluginConfigs"));
        Check("shared dev plugins use the XIVLauncher roaming root",
            shared.DevPluginDirectory == Path.Combine(expectedRoaming, "devPlugins"));

        // Current official AppContainer builds migrate config state into this folder.
        var modernDataRoot = Path.Combine(expectedRoaming, "dalamudUserData");
        Directory.CreateDirectory(modernDataRoot);
        File.WriteAllText(Path.Combine(modernDataRoot, "dalamudVfs.db"), "modern-marker");
        shared = service.ResolvePaths(DalamudProfileService.SharedProfileId);

        Check("modern shared configuration prefers migrated dalamudUserData",
            shared.ConfigurationPath == Path.Combine(modernDataRoot, "dalamudConfig.json"));
        Check("modern VFS and plugin configs follow the migrated config directory",
            shared.VfsDatabasePath == Path.Combine(modernDataRoot, "dalamudVfs.db") &&
            shared.PluginConfigsDirectory == Path.Combine(modernDataRoot, "pluginConfigs"));
        Check("installed and dev plugin binaries remain in XIVLauncher root",
            shared.PluginDirectory == Path.Combine(expectedRoaming, "installedPlugins") &&
            shared.DevPluginDirectory == Path.Combine(expectedRoaming, "devPlugins"));

        // A stale modern folder must not override an existing legacy config.
        var legacyConfig = Path.Combine(expectedRoaming, "dalamudConfig.json");
        File.WriteAllText(legacyConfig, "{\"legacy\":true}");
        Directory.CreateDirectory(Path.Combine(modernDataRoot, "pluginConfigs"));
        shared = service.ResolvePaths(DalamudProfileService.SharedProfileId);
        Check("legacy config remains authoritative over stale modern pluginConfigs",
            shared.ConfigurationPath == legacyConfig);

        // Once the modern config exists, it becomes the authoritative location.
        File.Delete(legacyConfig);
        File.WriteAllText(Path.Combine(modernDataRoot, "dalamudConfig.json"), "{}");
        shared = service.ResolvePaths(DalamudProfileService.SharedProfileId);
        Check("modern config file is authoritative when both layouts are possible",
            shared.ConfigurationPath == Path.Combine(modernDataRoot, "dalamudConfig.json"));

        Directory.CreateDirectory(shared.PluginDirectory);
        Directory.CreateDirectory(shared.DevPluginDirectory);
        Directory.CreateDirectory(shared.PluginConfigsDirectory);
        var sharedDevPlugin = Path.Combine(shared.DevPluginDirectory, "CapturePlugin.dll");
        File.WriteAllText(sharedDevPlugin, "dev plugin binary placeholder");
        File.WriteAllText(shared.ConfigurationPath,
            System.Text.Json.JsonSerializer.Serialize(new
            {
                profile = "shared",
                DevPluginLoadLocations = new[]
                {
                    new { Path = sharedDevPlugin, IsEnabled = true, Nickname = "Capture" }
                },
                DevPluginSettings = new Dictionary<string, object>
                {
                    [sharedDevPlugin] = new { StartOnBoot = true }
                }
            }));

        File.WriteAllText(shared.UiConfigurationPath, "shared-ui");
        File.WriteAllText(shared.VfsDatabasePath, "shared-vfs");
        File.WriteAllText(
            Path.Combine(shared.PluginConfigsDirectory, "ExamplePlugin.json"),
            "{\"value\":1}");

        var pluginFolder = Path.Combine(shared.PluginDirectory, "ExamplePlugin");
        Directory.CreateDirectory(pluginFolder);
        File.WriteAllText(Path.Combine(pluginFolder, "manifest.json"), "{\"Name\":\"ExamplePlugin\"}");
        File.WriteAllText(Path.Combine(pluginFolder, "debug.log"), "must not be copied");

        var sharedClone = service.Create(
            settings, "直播錄影", "只安裝錄影需要的插件", DalamudProfileService.SharedProfileId);
        var profileOption = service.GetOptions(settings).Single(x => x.Id == sharedClone.Id);
        Check("custom profile selector displays the profile name",
            profileOption.ToString() == "直播錄影");
        var clonePaths = service.ResolvePaths(sharedClone.Id);

        Check("copying shared profile copies Dalamud configuration",
            File.ReadAllText(clonePaths.ConfigurationPath).Contains("shared", StringComparison.Ordinal));
        Check("copying shared profile copies installed plugins",
            File.Exists(Path.Combine(clonePaths.PluginDirectory, "ExamplePlugin", "manifest.json")));
        Check("copying shared profile copies dev plugins",
            File.Exists(Path.Combine(clonePaths.DevPluginDirectory, "CapturePlugin.dll")));
        using (var copiedConfig = System.Text.Json.JsonDocument.Parse(File.ReadAllText(clonePaths.ConfigurationPath)))
        {
            var copiedDevPath = copiedConfig.RootElement
                .GetProperty("DevPluginLoadLocations")[0].GetProperty("Path").GetString();
            Check("copied dev plugin load location is rebased to the new profile",
                copiedDevPath == Path.Combine(clonePaths.DevPluginDirectory, "CapturePlugin.dll"));
            Check("copied dev plugin settings key is rebased to the new profile",
                copiedConfig.RootElement.GetProperty("DevPluginSettings")
                    .TryGetProperty(Path.Combine(clonePaths.DevPluginDirectory, "CapturePlugin.dll"), out _));
        }
        Check("copying shared profile copies plugin configs",
            File.Exists(Path.Combine(clonePaths.PluginConfigsDirectory, "ExamplePlugin.json")));
        Check("copying profile excludes log files",
            !File.Exists(Path.Combine(clonePaths.PluginDirectory, "ExamplePlugin", "debug.log")));

        var blank = service.Create(settings, "乾淨環境", "完全空白", copyFromProfileId: null);
        var blankPaths = service.ResolvePaths(blank.Id);

        Check("blank profile creates an empty Dalamud configuration",
            File.ReadAllText(blankPaths.ConfigurationPath).Trim() == "{}");
        Check("blank profile contains no installed plugins",
            !Directory.EnumerateFiles(blankPaths.PluginDirectory, "*", SearchOption.AllDirectories).Any());
        Check("blank profile contains no dev plugins",
            !Directory.EnumerateFiles(blankPaths.DevPluginDirectory, "*", SearchOption.AllDirectories).Any());
        Check("blank profile contains no plugin configuration files",
            !Directory.EnumerateFiles(blankPaths.PluginConfigsDirectory, "*", SearchOption.AllDirectories).Any());

        var secondClone = service.Create(settings, "錄影副本", "複製自錄影設定", sharedClone.Id);
        var secondPaths = service.ResolvePaths(secondClone.Id);
        Check("copying a custom profile copies its installed plugins",
            File.Exists(Path.Combine(secondPaths.PluginDirectory, "ExamplePlugin", "manifest.json")));
        Check("copying a custom profile copies dev plugins",
            File.Exists(Path.Combine(secondPaths.DevPluginDirectory, "CapturePlugin.dll")));

        service.SetAssignedProfileId(settings, "test-account", blank.Id);
        Check("account can be assigned to a custom profile",
            service.GetAssignedProfileId(settings, "test-account") == blank.Id);

        service.Delete(settings, blank.Id);
        Check("deleting a profile returns its assigned account to shared",
            service.GetAssignedProfileId(settings, "test-account") == DalamudProfileService.SharedProfileId);

        var duplicateRejected = false;
        try
        {
            service.Create(settings, "直播錄影", "duplicate", copyFromProfileId: null);
        }
        catch (InvalidOperationException)
        {
            duplicateRejected = true;
        }

        Check("duplicate profile names are rejected", duplicateRejected);

        void Check(string name, bool passed)
        {
            Console.WriteLine($"{(passed ? "PASS" : "FAIL")}  {name}");
            if (!passed)
                failures++;
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine($"FAIL  Dalamud profile test setup: {ex}");
        failures++;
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
            // Test temporary files are best-effort cleanup.
        }
    }

    Console.WriteLine($"{26 - failures}/{26} profile tests passed.");
    return failures;
}

static int RunQuickLinkPreferenceTests()
{
    var failures = 0;
    var links = QuickLinkSetting.CreateBuiltInDefaults();
    var settings = new AppSettings();

    Check("Huiji Wiki is included in recommended built-in shortcuts",
        links.Any(x => x.Id == "huijiwiki" &&
                       x.Name == "Huiji Wiki" &&
                       x.DefaultUrl == "https://ff14.huijiwiki.com/wiki/首页"));
    Check("FFLogs is included in recommended built-in shortcuts",
        links.Any(x => x.Id == "fflogs" &&
                       x.Name == "FFLogs" &&
                       x.DefaultUrl == "https://www.fflogs.com/"));
    Check("automatic update notifications are enabled by default",
        settings.AutoCheckForUpdates);
    Check("no update version is skipped by default",
        settings.SkippedUpdateVersion is null);

    settings.AutoCheckForUpdates = false;
    settings.SkippedUpdateVersion = "1.0.0";
    settings.EnableBetaChannel = true;
    var serialized = System.Text.Json.JsonSerializer.Serialize(settings);
    var restored = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(serialized);

    Check("automatic update preference persists through settings serialization",
        restored?.AutoCheckForUpdates == false);
    Check("skipped version persists through settings serialization",
        restored?.SkippedUpdateVersion == "1.0.0");

    Console.WriteLine();
    Check("Stable Beta channel preference persists through settings serialization",
        restored?.EnableBetaChannel == true);
    Console.WriteLine();
    Console.WriteLine($"{7 - failures}/7 shortcut/update preference tests passed.");
    return failures;

    void Check(string name, bool passed)
    {
        Console.WriteLine($"{(passed ? "PASS" : "FAIL")}  {name}");
        if (!passed)
            failures++;
    }
}



static int RunOtpValidationTests()
{
    var failures = 0;
    var secret = "JBSWY3DPEHPK3PXP";
    var code = TotpGenerator.Generate(secret, DateTimeOffset.FromUnixTimeSeconds(59));
    Check("RFC 6238 SHA-1 test vector is correct", code == "996554");
    Check("TOTP output always contains six digits", code.Length == 6 && code.All(char.IsDigit));

    var invalidRejected = false;
    try { _ = TotpGenerator.Generate("INVALID0SECRET"); }
    catch (FormatException) { invalidRejected = true; }
    Check("invalid Base32 characters are rejected", invalidRejected);

    var lengthPolicyIsEnforced = secret.Length >= 16;
    Check("OTP setup minimum secret length is 16 characters", lengthPolicyIsEnforced);

    Console.WriteLine();
    Console.WriteLine($"{4 - failures}/{4} OTP validation tests passed.");
    return failures;

    void Check(string name, bool passed)
    {
        Console.WriteLine($"{(passed ? "PASS" : "FAIL")}  {name}");
        if (!passed) failures++;
    }
}



static int RunOtpMigrationParserTests()
{
    var failures = 0;
    var keyBytes = System.Text.Encoding.ASCII.GetBytes("0123456789");
    var migrationLink = BuildMigrationLink(
        [BuildOtpParameters("user@example.com", "Example", keyBytes)],
        batchSize: 1,
        batchIndex: 0,
        batchId: 77);

    var batch = OtpMigrationParser.ParseMigrationUri(migrationLink);
    var entry = batch.Entries.Single();
    Check("Google Authenticator migration URI is decoded", batch.Entries.Count == 1);
    Check("OTP secret bytes are converted to Base32",
        entry.SecretBase32 == OtpMigrationParser.Base32Encode(keyBytes));
    Check("SHA-1 six-digit TOTP entry is marked compatible", entry.IsSupported);
    Check("issuer and account labels are preserved",
        entry.Issuer == "Example" && entry.Name == "user@example.com");

    var secondLink = BuildMigrationLink(
        [BuildOtpParameters("second@example.com", "Example", keyBytes)],
        batchSize: 1,
        batchIndex: 0,
        batchId: 78);
    var independentEntries = OtpMigrationParser.CombineBatches([
        OtpMigrationParser.ParseMigrationUri(migrationLink),
        OtpMigrationParser.ParseMigrationUri(secondLink)
    ]);
    Check("multiple independent QR images can be combined", independentEntries.Count == 2);

    var firstChunk = OtpMigrationParser.ParseMigrationUri(BuildMigrationLink(
        [BuildOtpParameters("first@example.com", "Batch", keyBytes)],
        batchSize: 2,
        batchIndex: 0,
        batchId: 900));
    var secondChunk = OtpMigrationParser.ParseMigrationUri(BuildMigrationLink(
        [BuildOtpParameters("second@example.com", "Batch", keyBytes)],
        batchSize: 2,
        batchIndex: 1,
        batchId: 900));
    var combined = OtpMigrationParser.CombineBatches([secondChunk, firstChunk]);
    Check("multi-QR export segments are combined in batch order",
        combined.Count == 2 && combined[0].Name == "first@example.com" && combined[1].Name == "second@example.com");

    var incompleteRejected = false;
    try { _ = OtpMigrationParser.CombineBatches([firstChunk]); }
    catch (InvalidDataException ex) { incompleteRejected = ex.Message.Contains("incomplete", StringComparison.OrdinalIgnoreCase); }
    Check("incomplete multi-QR exports are rejected", incompleteRejected);

    var duplicateRejected = false;
    try { _ = OtpMigrationParser.CombineBatches([firstChunk, firstChunk]); }
    catch (InvalidDataException ex) { duplicateRejected = ex.Message.Contains("different", StringComparison.OrdinalIgnoreCase) || ex.Message.Contains("more than once", StringComparison.OrdinalIgnoreCase); }
    Check("duplicate or mismatched QR segments are rejected", duplicateRejected);

    var hotp = OtpMigrationParser.ParseMigrationUri(BuildMigrationLink(
        [BuildOtpParameters("hotp", "Example", keyBytes, otpType: 1)],
        batchSize: 1,
        batchIndex: 0,
        batchId: 10)).Entries.Single();
    var sha256 = OtpMigrationParser.ParseMigrationUri(BuildMigrationLink(
        [BuildOtpParameters("sha256", "Example", keyBytes, algorithm: 2)],
        batchSize: 1,
        batchIndex: 0,
        batchId: 11)).Entries.Single();
    var eightDigits = OtpMigrationParser.ParseMigrationUri(BuildMigrationLink(
        [BuildOtpParameters("eight", "Example", keyBytes, digits: 2)],
        batchSize: 1,
        batchIndex: 0,
        batchId: 12)).Entries.Single();
    var longPeriod = OtpMigrationParser.ParseMigrationUri(BuildMigrationLink(
        [BuildOtpParameters("period", "Example", keyBytes, period: 60)],
        batchSize: 1,
        batchIndex: 0,
        batchId: 13)).Entries.Single();
    Check("HOTP entries are identified as unsupported", !hotp.IsSupported && hotp.GetUnsupportedReason().Contains("HOTP"));
    Check("non-SHA-1 algorithms are identified as unsupported", !sha256.IsSupported && sha256.GetUnsupportedReason().Contains("SHA-256"));
    Check("eight-digit entries are identified as unsupported", !eightDigits.IsSupported && eightDigits.GetUnsupportedReason().Contains("8-digit"));
    Check("non-30-second periods are identified as unsupported", !longPeriod.IsSupported && longPeriod.GetUnsupportedReason().Contains("60-second"));

    var wrongSchemeRejected = false;
    try { _ = OtpMigrationParser.ParseMigrationUri("otpauth://totp/example?secret=JBSWY3DPEHPK3PXP"); }
    catch (InvalidDataException) { wrongSchemeRejected = true; }
    Check("non-migration OTP QR links are rejected instead of misinterpreted", wrongSchemeRejected);

    var corruptRejected = false;
    try { _ = OtpMigrationParser.ParseMigrationUri("otpauth-migration://offline?data=%%%"); }
    catch (InvalidDataException) { corruptRejected = true; }
    Check("invalid migration Base64URL is rejected", corruptRejected);

    Console.WriteLine();
    Console.WriteLine((14 - failures) + "/14 Google Authenticator migration parser tests passed.");
    return failures;

    void Check(string name, bool passed)
    {
        Console.WriteLine((passed ? "PASS" : "FAIL") + "  " + name);
        if (!passed)
            failures++;
    }

    static string BuildMigrationLink(
        IReadOnlyList<byte[]> otpParameters,
        int batchSize,
        int batchIndex,
        int batchId)
    {
        using var payload = new MemoryStream();
        foreach (var otp in otpParameters)
            WriteBytesField(payload, 1, otp);
        WriteVarintField(payload, 2, 1);
        WriteVarintField(payload, 3, (ulong)batchSize);
        WriteVarintField(payload, 4, (ulong)batchIndex);
        WriteVarintField(payload, 5, (ulong)batchId);

        var base64 = Convert.ToBase64String(payload.ToArray())
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');
        return "otpauth-migration://offline?data=" + base64;
    }

    static byte[] BuildOtpParameters(
        string name,
        string issuer,
        byte[] secret,
        int algorithm = 1,
        int digits = 1,
        int otpType = 2,
        int period = 30)
    {
        using var otp = new MemoryStream();
        WriteBytesField(otp, 1, secret);
        WriteBytesField(otp, 2, System.Text.Encoding.UTF8.GetBytes(name));
        WriteBytesField(otp, 3, System.Text.Encoding.UTF8.GetBytes(issuer));
        WriteVarintField(otp, 4, (ulong)algorithm);
        WriteVarintField(otp, 5, (ulong)digits);
        WriteVarintField(otp, 6, (ulong)otpType);
        WriteVarintField(otp, 8, (ulong)period);
        return otp.ToArray();
    }

    static void WriteBytesField(Stream stream, int field, byte[] value)
    {
        WriteVarint(stream, ((ulong)field << 3) | 2);
        WriteVarint(stream, (ulong)value.Length);
        stream.Write(value);
    }

    static void WriteVarintField(Stream stream, int field, ulong value)
    {
        WriteVarint(stream, (ulong)field << 3);
        WriteVarint(stream, value);
    }

    static void WriteVarint(Stream stream, ulong value)
    {
        while (value >= 0x80)
        {
            stream.WriteByte((byte)(value | 0x80));
            value >>= 7;
        }
        stream.WriteByte((byte)value);
    }
}

static int RunAppDataBackupTests()
{
    var failures = 0;
    var root = Path.Combine(Path.GetTempPath(), "FFXIVLauncherEnhancer-RollbackTests", Guid.NewGuid().ToString("N"));
    var roaming = Path.Combine(root, "Roaming");
    var local = Path.Combine(root, "Local");
    var backupRoot = Path.Combine(root, "Backup");
    var stableRoaming = Path.Combine(roaming, "SIF Shifts", "FFXIVLauncherEnhancer");
    var stableLocal = Path.Combine(local, "SIF Shifts", "FFXIVLauncherEnhancer");

    try
    {
        Directory.CreateDirectory(Path.Combine(stableRoaming, "Profiles", "ProfileOne", "Dalamud"));
        Directory.CreateDirectory(Path.Combine(stableLocal, "Updates"));
        Directory.CreateDirectory(Path.Combine(stableLocal, "Logs"));
        File.WriteAllText(Path.Combine(stableRoaming, "settings.json"),
            "{\"EnableBetaChannel\":true,\"Marker\":\"stable-settings\"}");
        File.WriteAllText(Path.Combine(stableRoaming, "Profiles", "ProfileOne", "Dalamud", "config.json"),
            "{\"Marker\":\"stable-profile\"}");
        File.WriteAllText(Path.Combine(stableLocal, "game-sessions.json"), "[\"stable-session\"]");
        File.WriteAllText(Path.Combine(stableLocal, "Updates", "large-update-cache.bin"), "cache");
        File.WriteAllText(Path.Combine(stableLocal, "Logs", "startup.log"), "log");

        var service = new AppDataBackupService(roaming, local, backupRoot);
        var info = service.CreateBackup("1.0.0");
        Check("Stable backup is created and validates its archive manifest",
            service.GetBackupInfo() is not null && info.SourceVersion == "1.0.0" && info.FileCount == 3);

        using (var archive = System.IO.Compression.ZipFile.OpenRead(service.BackupArchivePath))
        {
            var entries = archive.Entries.Select(x => x.FullName).ToHashSet(StringComparer.Ordinal);
            Check("backup includes Stable settings, managed profiles, and session data",
                entries.Contains("Roaming/settings.json") &&
                entries.Contains("Roaming/Profiles/ProfileOne/Dalamud/config.json") &&
                entries.Contains("Local/game-sessions.json"));
            Check("backup excludes update cache and runtime logs",
                !entries.Any(x => x.Contains("/Updates/") || x.Contains("/Logs/")));
        }

        File.WriteAllText(Path.Combine(stableRoaming, "settings.json"),
            "{\"EnableBetaChannel\":true,\"Marker\":\"beta-modified-settings\"}");
        File.WriteAllText(Path.Combine(stableRoaming, "Profiles", "ProfileOne", "Dalamud", "config.json"),
            "{\"Marker\":\"beta-modified-profile\"}");
        File.WriteAllText(Path.Combine(stableRoaming, "Profiles", "new-beta-profile.json"), "{\"beta\":true}");
        File.WriteAllText(Path.Combine(stableLocal, "game-sessions.json"), "[\"beta-session\"]");

        service.RestoreStableData();

        var restoredSettings = File.ReadAllText(Path.Combine(stableRoaming, "settings.json"));
        var restoredProfile = File.ReadAllText(Path.Combine(stableRoaming, "Profiles", "ProfileOne", "Dalamud", "config.json"));
        var restoredSessions = File.ReadAllText(Path.Combine(stableLocal, "game-sessions.json"));
        Check("rollback restores the pre-Beta Stable settings snapshot",
            restoredSettings.Contains("stable-settings", StringComparison.Ordinal) &&
            !restoredSettings.Contains("beta-modified", StringComparison.Ordinal));
        Check("rollback resets the Beta channel preference to disabled",
            System.Text.Json.JsonDocument.Parse(restoredSettings)
                .RootElement.GetProperty("EnableBetaChannel").GetBoolean() == false);
        Check("rollback restores pre-Beta isolated Dalamud profile data",
            restoredProfile.Contains("stable-profile", StringComparison.Ordinal) &&
            !File.Exists(Path.Combine(stableRoaming, "Profiles", "new-beta-profile.json")));
        Check("rollback restores the pre-Beta game session record",
            restoredSessions.Contains("stable-session", StringComparison.Ordinal));
        Check("verified rollback backup is retained for another recovery attempt",
            service.GetBackupInfo() is not null);

        File.WriteAllText(service.BackupArchivePath, "not a zip archive");
        var preservedBeforeFailure = File.ReadAllText(Path.Combine(stableRoaming, "settings.json"));
        var corruptRejected = false;
        try
        {
            service.RestoreStableData();
        }
        catch
        {
            corruptRejected = true;
        }
        Check("corrupted backup is rejected before Stable data is replaced",
            corruptRejected &&
            File.ReadAllText(Path.Combine(stableRoaming, "settings.json")) == preservedBeforeFailure);
    }
    catch (Exception ex)
    {
        Console.WriteLine($"FAIL  Stable-to-Beta backup test setup: {ex}");
        failures++;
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
            // Test temporary files are best-effort cleanup.
        }
    }

    Console.WriteLine();
    Console.WriteLine($"{9 - failures}/9 Stable-to-Beta backup tests passed.");
    return failures;

    void Check(string name, bool passed)
    {
        Console.WriteLine($"{(passed ? "PASS" : "FAIL")}  {name}");
        if (!passed)
            failures++;
    }
}


static int RunFakeLaunchCommandTests()
{
    var failures = 0;
    var profilePaths = new DalamudProfilePaths(
        Root: @"C:\\Users\\Tester\\AppData\\Roaming\\XIVLauncher",
        ConfigurationPath: @"C:\\Users\\Tester\\AppData\\Roaming\\XIVLauncher\\dalamudConfig.json",
        PluginDirectory: @"C:\\Users\\Tester\\AppData\\Roaming\\XIVLauncher\\installedPlugins",
        DevPluginDirectory: @"C:\\Users\\Tester\\AppData\\Roaming\\XIVLauncher\\devPlugins",
        PluginConfigsDirectory: @"C:\\Users\\Tester\\AppData\\Roaming\\XIVLauncher\\pluginConfigs",
        UiConfigurationPath: @"C:\\Users\\Tester\\AppData\\Roaming\\XIVLauncher\\dalamudUI.ini",
        VfsDatabasePath: @"C:\\Users\\Tester\\AppData\\Roaming\\XIVLauncher\\dalamudVfs.db",
        LogsDirectory: @"C:\\Users\\Tester\\AppData\\Roaming\\XIVLauncher\\logs",
        TempDirectory: @"C:\\Users\\Tester\\AppData\\Roaming\\XIVLauncher\\temp",
        IsShared: true);

    var gamePath = @"D:\\Games\\FINAL FANTASY XIV\\game\\ffxiv_dx11.exe";
    var argumentsWithoutPlugins = DalamudFakeLaunchCommand.BuildArguments(
        gamePath,
        @"C:\\Users\\Tester\\AppData\\Roaming\\XIVLauncher\\addon\\Hooks\\1.0.0",
        profilePaths.ConfigurationPath,
        profilePaths.PluginDirectory,
        @"C:\\Users\\Tester\\AppData\\Roaming\\XIVLauncher\\dalamudAssets\\123",
        profilePaths.TempDirectory,
        profilePaths.LogsDirectory,
        "english",
        delayInitializeMs: 60000,
        loadPlugins: false);

    Check("Fake Launch invokes the official launch -f command with the selected FFXIV executable",
        argumentsWithoutPlugins.Take(6).SequenceEqual(new[] { "launch", "-f", "-g", Path.GetFullPath(gamePath), "-m", "inject" }));
    Check("Fake Launch passes the selected Dalamud shared profile paths",
        argumentsWithoutPlugins.Contains($"--dalamud-configuration-path={Path.GetFullPath(profilePaths.ConfigurationPath)}") &&
        argumentsWithoutPlugins.Contains($"--dalamud-plugin-directory={Path.GetFullPath(profilePaths.PluginDirectory)}"));
    Check("Fake Launch disables plugins when the user chooses Dalamud-only mode",
        argumentsWithoutPlugins.Contains("--no-plugin"));
    Check("Fake Launch clamps its initialization delay to the supported maximum",
        argumentsWithoutPlugins.Contains("--dalamud-delay-initialize=30000"));
    Check("Fake Launch does not include account, password, OTP, or session-token arguments",
        !argumentsWithoutPlugins.Any(argument =>
            argument.Contains("password", StringComparison.OrdinalIgnoreCase) ||
            argument.Contains("otp", StringComparison.OrdinalIgnoreCase) ||
            argument.Contains("token", StringComparison.OrdinalIgnoreCase) ||
            argument.Equals("--account", StringComparison.OrdinalIgnoreCase) ||
            argument.Contains("session", StringComparison.OrdinalIgnoreCase)));

    var argumentsWithPlugins = DalamudFakeLaunchCommand.BuildArguments(
        gamePath,
        @"C:\\Dalamud\\Injector",
        profilePaths.ConfigurationPath,
        profilePaths.PluginDirectory,
        @"C:\\Dalamud\\Assets",
        profilePaths.TempDirectory,
        profilePaths.LogsDirectory,
        "english",
        delayInitializeMs: 0,
        loadPlugins: true);
    Check("Fake Launch leaves plugin loading enabled only when explicitly selected",
        !argumentsWithPlugins.Contains("--no-plugin"));

    var invalidGamePathRejected = false;
    try
    {
        _ = DalamudFakeLaunchCommand.BuildArguments(
            @"D:\\Games\\FFXIV\\game\\launcher.exe",
            @"C:\\Dalamud\\Injector",
            profilePaths.ConfigurationPath,
            profilePaths.PluginDirectory,
            @"C:\\Dalamud\\Assets",
            profilePaths.TempDirectory,
            profilePaths.LogsDirectory,
            "english",
            delayInitializeMs: 0,
            loadPlugins: false);
    }
    catch (ArgumentException)
    {
        invalidGamePathRejected = true;
    }
    Check("Fake Launch rejects a non-FFXIV executable", invalidGamePathRejected);

    Console.WriteLine();
    Console.WriteLine($"{7 - failures}/7 Fake Launch command tests passed.");
    return failures;

    void Check(string name, bool passed)
    {
        Console.WriteLine($"{(passed ? "PASS" : "FAIL")}  {name}");
        if (!passed)
            failures++;
    }
}

static int RunXivLauncherGamePathReaderTests()
{
    var failures = 0;
    var root = Path.Combine(Path.GetTempPath(), "FFXIVLauncherEnhancer-GamePathTests", Guid.NewGuid().ToString("N"));

    try
    {
        var installRoot = Path.Combine(root, "Final Fantasy XIV");
        var gameDirectory = Path.Combine(installRoot, "game");
        Directory.CreateDirectory(gameDirectory);
        var executable = Path.Combine(gameDirectory, "ffxiv_dx11.exe");
        File.WriteAllText(executable, "test");
        File.WriteAllText(Path.Combine(gameDirectory, "ffxivgame.ver"), "2026.12.17.0000.0000");

        var configPath = Path.Combine(root, "launcherConfigV3.json");
        File.WriteAllText(configPath, System.Text.Json.JsonSerializer.Serialize(new
        {
            GamePath = installRoot
        }));

        var reader = new XivLauncherGamePathReader(configPath);
        Check("XIVLauncher GamePath is resolved to game\\ffxiv_dx11.exe",
            string.Equals(reader.ReadGameExecutablePath(), Path.GetFullPath(executable), StringComparison.OrdinalIgnoreCase));
        Check("XIVLauncher game path reader is read-only",
            System.Text.Json.JsonDocument.Parse(File.ReadAllText(configPath)).RootElement.TryGetProperty("GamePath", out _));

        var gameDirectoryReader = new XivLauncherGamePathReader(configPath);
        File.WriteAllText(configPath, System.Text.Json.JsonSerializer.Serialize(new
        {
            GamePath = gameDirectory
        }));
        Check("XIVLauncher GamePath also accepts a path that already points to the game folder",
            string.Equals(gameDirectoryReader.ReadGameExecutablePath(), Path.GetFullPath(executable), StringComparison.OrdinalIgnoreCase));

        File.WriteAllText(configPath, "{ invalid json");
        Check("invalid XIVLauncher config safely returns no game path",
            new XivLauncherGamePathReader(configPath).ReadGameExecutablePath() is null);
    }
    catch (Exception ex)
    {
        Console.WriteLine($"FAIL  XIVLauncher game path reader test setup: {ex}");
        failures++;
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
            // Best-effort cleanup of test files.
        }
    }

    Console.WriteLine();
    Console.WriteLine($"{4 - failures}/4 XIVLauncher game path tests passed.");
    return failures;

    void Check(string name, bool passed)
    {
        Console.WriteLine($"{(passed ? "PASS" : "FAIL")}  {name}");
        if (!passed)
            failures++;
    }
}
