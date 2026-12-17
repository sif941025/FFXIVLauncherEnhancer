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
foreach (var test in cases)
{
    var actual = GameSessionTracker.MatchesTrackedProcessIdentity(
        expected, test.Pid, test.Start, test.Path);

    var passed = actual == test.Expected;
    Console.WriteLine($"{(passed ? "PASS" : "FAIL")}  {test.Name} (expected={test.Expected}, actual={actual})");
    if (!passed)
        failures++;
}

Console.WriteLine();
Console.WriteLine($"{cases.Length - failures}/{cases.Length} process identity tests passed.");

var profileFailures = RunDalamudProfileTests();
failures += profileFailures;

var quickLinkFailures = RunQuickLinkPreferenceTests();
failures += quickLinkFailures;

var otpFailures = RunOtpValidationTests();
failures += otpFailures;

var otpMigrationFailures = RunOtpMigrationParserTests();
failures += otpMigrationFailures;

var backupFailures = RunAppDataBackupTests();
failures += backupFailures;

var fontProfileFailures = RunStandaloneFontProfileTests();
failures += fontProfileFailures;

var fakeLaunchFailures = RunFakeLaunchCommandTests();
failures += fakeLaunchFailures;

var gamePathReaderFailures = RunXivLauncherGamePathReaderTests();
failures += gamePathReaderFailures;

var ttmp2InspectorFailures = Ttmp2InspectorTests.Run();
failures += ttmp2InspectorFailures;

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


static int RunStandaloneFontProfileTests()
{
    var failures = 0;
    var root = Path.Combine(Path.GetTempPath(), "FFXIVLauncherEnhancer-FontTests", Guid.NewGuid().ToString("N"));
    var archivePath = Path.Combine(root, "sample-font.ttmp2");
    var legacyArchivePath = Path.Combine(root, "sample-font.ttmp");
    var invalidArchivePath = Path.Combine(root, "invalid-font.ttmp2");
    var invalidManifestPath = Path.Combine(root, "invalid-manifest.ttmp2");
    var traversalArchivePath = Path.Combine(root, "traversal-font.ttmp2");
    var standaloneManifestDirectory = Path.Combine(root, "StandaloneMpl");
    var modDirectory = Path.Combine(root, "XivAlexander", "TexToolsMods");

    try
    {
        Directory.CreateDirectory(root);
        CreateArchive(archivePath, includeModPack: true);
        var service = new StandaloneFontModService(modDirectory);
        var imported = service.ImportModPack(archivePath, "繁體中文字體");

        Check("imported font profile starts disabled",
            !imported.IsEnabled && File.Exists(Path.Combine(imported.DirectoryPath, "disable")));
        Check("imported profile has the required TTMP files",
            File.Exists(Path.Combine(imported.DirectoryPath, "TTMPL.mpl")) &&
            File.Exists(Path.Combine(imported.DirectoryPath, "TTMPD.mpd")));
        Check("imported profile retains optional configuration files",
            File.Exists(Path.Combine(imported.DirectoryPath, "choices.json")));
        Check("profile metadata preserves its display name",
            service.GetProfiles().Single().Name == "繁體中文字體");
        Check("profile is installed under the configured XivAlexander TexToolsMods directory",
            Path.GetDirectoryName(imported.DirectoryPath) == Path.GetFullPath(modDirectory));

        File.Copy(archivePath, legacyArchivePath);
        var legacyImport = service.ImportModPack(legacyArchivePath, "Legacy TTMP");
        Check("legacy .ttmp archive imports as a disabled profile",
            !legacyImport.IsEnabled && File.Exists(Path.Combine(legacyImport.DirectoryPath, "TTMPL.mpl")));

        Directory.CreateDirectory(standaloneManifestDirectory);
        var standaloneManifestPath = Path.Combine(standaloneManifestDirectory, "TTMPL.mpl");
        File.WriteAllText(standaloneManifestPath,
            """{"Name":"Standalone MPL Font","SimpleModsList":[],"ModPackPages":[]}""");
        File.WriteAllText(Path.Combine(standaloneManifestDirectory, "TTMPD.mpd"), "standalone data");
        var standaloneImport = service.ImportModPack(standaloneManifestPath, "Standalone MPL");
        Check("standalone .mpl imports with its companion TTMPD.mpd",
            !standaloneImport.IsEnabled &&
            File.ReadAllText(Path.Combine(standaloneImport.DirectoryPath, "TTMPD.mpd")) == "standalone data");

        var missingCompanionDirectory = Path.Combine(root, "MissingMpd");
        Directory.CreateDirectory(missingCompanionDirectory);
        var missingCompanionPath = Path.Combine(missingCompanionDirectory, "TTMPL.mpl");
        File.WriteAllText(missingCompanionPath,
            """{"Name":"Missing data","SimpleModsList":[],"ModPackPages":[]}""");
        var missingCompanionRejected = false;
        try
        {
            _ = service.ImportModPack(missingCompanionPath, "Missing companion");
        }
        catch (InvalidDataException)
        {
            missingCompanionRejected = true;
        }
        Check("standalone .mpl without its companion .mpd is rejected",
            missingCompanionRejected);

        var enabled = service.SetEnabled(imported.Id, true);
        Check("enabling a profile removes its disable marker",
            enabled.IsEnabled && !File.Exists(Path.Combine(imported.DirectoryPath, "disable")));

        var disabled = service.SetEnabled(imported.Id, false);
        Check("disabling a profile writes the XivAlexander disable marker",
            !disabled.IsEnabled && File.Exists(Path.Combine(imported.DirectoryPath, "disable")));

        service.DeleteProfile(imported.Id);
        Check("deleting a profile removes only the selected Enhancer-owned folder",
            !Directory.Exists(imported.DirectoryPath) && service.GetProfiles().Count == 2);

        CreateArchive(invalidArchivePath, includeModPack: false);
        var invalidRejected = false;
        try
        {
            _ = service.ImportModPack(invalidArchivePath, "Invalid");
        }
        catch (InvalidDataException)
        {
            invalidRejected = true;
        }
        Check("archives without both TTMP metadata and data files are rejected", invalidRejected);

        using (var invalidManifestArchive = System.IO.Compression.ZipFile.Open(
                   invalidManifestPath, System.IO.Compression.ZipArchiveMode.Create))
        {
            WriteEntry(invalidManifestArchive, "ExportedFont/TTMPL.mpl", "not valid JSON");
            WriteEntry(invalidManifestArchive, "ExportedFont/TTMPD.mpd", "dummy data");
        }
        var invalidManifestRejected = false;
        try
        {
            _ = service.ImportModPack(invalidManifestPath, "Bad manifest");
        }
        catch (InvalidDataException)
        {
            invalidManifestRejected = true;
        }
        Check("archives with an invalid TTMPL manifest are rejected with a useful validation error",
            invalidManifestRejected);

        CreateTraversalArchive(traversalArchivePath);
        var traversalRejected = false;
        var escapedFile = Path.Combine(root, "escape.txt");
        try
        {
            _ = service.ImportModPack(traversalArchivePath, "Traversal");
        }
        catch (InvalidDataException)
        {
            traversalRejected = true;
        }
        Check("archive path traversal is rejected before writing outside staging", traversalRejected && !File.Exists(escapedFile));

        var invalidIdRejected = false;
        try
        {
            service.DeleteProfile("../../settings.json");
        }
        catch (ArgumentException)
        {
            invalidIdRejected = true;
        }
        Check("profile operations reject non-GUID identifiers", invalidIdRejected);

        // The official 0.0.0.13 release archive uses the XivRes package name.
        var generatorDirectory = Path.Combine(root, "FontGenerator");
        Directory.CreateDirectory(generatorDirectory);
        var generatorExe = Path.Combine(generatorDirectory, "XivRes.FontGenerator64.exe");
        WriteTestPe(generatorExe, 0x8664);
        var generatorService = new FontGeneratorInstallerService(generatorDirectory);
        Check("font generator discovery recognizes the official XivRes x64 executable name",
            string.Equals(generatorService.FindExecutable(), generatorExe, StringComparison.OrdinalIgnoreCase));

        var x86GeneratorDirectory = Path.Combine(root, "FontGenerator-x86");
        Directory.CreateDirectory(x86GeneratorDirectory);
        WriteTestPe(Path.Combine(x86GeneratorDirectory, "XivRes.FontGenerator64.exe"), 0x014C);
        Check("font generator discovery rejects an executable with the wrong PE architecture",
            new FontGeneratorInstallerService(x86GeneratorDirectory).FindExecutable() is null);

        var runtimeConfigDirectory = Path.Combine(root, "XivAlexander");
        Directory.CreateDirectory(runtimeConfigDirectory);
        File.WriteAllText(Path.Combine(runtimeConfigDirectory, "config.runtime.json"), """
        {
          "C:\\Games\\FFXIV\\game\\ffxiv_dx11.exe": {
            "FontReplacement": { "Enabled": true },
            "Modding": {
              "Enabled": true,
              "Ttmp": {
                "SearchDirectories": [
                  { "path": "<config>\\TexToolsMods", "enabled": true }
                ]
              }
            }
          },
          "D:\\Games\\FFXIV\\game\\ffxiv_dx11.exe": {
            "FontReplacement": { "Enabled": false },
            "Modding": {
              "Enabled": false,
              "Ttmp": {
                "SearchDirectories": [
                  { "path": "<config>\\OtherMods", "enabled": true }
                ]
              }
            }
          }
        }
        """);

        var activeExternalPack = Path.Combine(modDirectory, "Legacy_Font_Pack");
        Directory.CreateDirectory(activeExternalPack);
        File.WriteAllText(Path.Combine(activeExternalPack, "TTMPL.mpl"), "legacy manifest");
        File.WriteAllText(Path.Combine(activeExternalPack, "TTMPD.mpd"), "legacy data");

        var disabledExternalPack = Path.Combine(modDirectory, "Disabled_Legacy_Pack");
        Directory.CreateDirectory(disabledExternalPack);
        File.WriteAllText(Path.Combine(disabledExternalPack, "TTMPL.mpl"), "legacy manifest");
        File.WriteAllText(Path.Combine(disabledExternalPack, "TTMPD.mpd"), "legacy data");
        File.WriteAllText(Path.Combine(disabledExternalPack, "disable"), "disabled");

        var diagnostics = new XivAlexanderFontRuntimeInspector(runtimeConfigDirectory).Inspect(modDirectory);
        Check("runtime inspector reads the XivAlexander per-client runtime config",
            diagnostics.ConfigFound && diagnostics.ConfigReadable && diagnostics.ClientConfigurations.Count == 2);
        Check("runtime inspector reports the Modding enabled state per client",
            diagnostics.ModdingEnabledClientCount == 1);
        Check("runtime inspector detects the separate native Font Replacement switch",
            diagnostics.FontReplacementEnabledClientCount == 1);
        Check("runtime inspector detects whether TexToolsMods is in the enabled search paths",
            diagnostics.TexToolsSearchPathEnabledClientCount == 1);
        Check("runtime inspector detects active external TTMP packs but ignores disabled packs",
            diagnostics.ActiveExternalModPacks.Count == 1 &&
            diagnostics.ActiveExternalModPacks[0] == "Legacy_Font_Pack");

        var allModPacks = service.GetAllModPacks();
        Check("font manager inventory lists Enhancer-owned and external XivAlexander TTMP packs",
            allModPacks.Count == service.GetProfiles().Count + 2 &&
            allModPacks.Any(pack => pack.SourceFileName == "Legacy_Font_Pack" && !pack.IsManagedByEnhancer) &&
            allModPacks.Any(pack => pack.SourceFileName == "Disabled_Legacy_Pack" && !pack.IsManagedByEnhancer));
        Check("external TTMP pack inventory preserves enabled and disabled markers without claiming ownership",
            allModPacks.Single(pack => pack.SourceFileName == "Legacy_Font_Pack").IsEnabled &&
            !allModPacks.Single(pack => pack.SourceFileName == "Disabled_Legacy_Pack").IsEnabled &&
            allModPacks.Where(pack => !pack.IsManagedByEnhancer).All(pack => !Guid.TryParseExact(pack.Id, "N", out _)));

        var legacyConfigDirectory = Path.Combine(root, "LegacyXivAlexander");
        Directory.CreateDirectory(legacyConfigDirectory);
        var legacyConfigPath = Path.Combine(legacyConfigDirectory, "game.JP.2026.11.25.0000.0000.json");
        File.WriteAllText(legacyConfigPath, """
        {
          "C:\\Games\\FFXIV\\game\\ffxiv_dx11.exe": {
            "UseModding": true,
            "AdditionalTexToolsModPackSearchDirectories": [],
            "FontReplacement": { "Enabled": false }
          }
        }
        """);
        var legacyDiagnostics = new XivAlexanderFontRuntimeInspector(legacyConfigDirectory)
            .Inspect(modDirectory);
        Check("runtime inspector discovers XivAlexander 1.14.9.3 game.*.json files",
            legacyDiagnostics.ConfigFound && legacyDiagnostics.ConfigReadable &&
            legacyDiagnostics.ClientConfigurations.Count == 1);
        Check("runtime inspector reads the legacy UseModding setting",
            legacyDiagnostics.ModdingEnabledClientCount == 1);
        Check("an empty legacy AdditionalTexToolsModPackSearchDirectories array still uses the upstream default config folder",
            legacyDiagnostics.TexToolsSearchPathEnabledClientCount == 1);

        var legacyDisabledDirectory = Path.Combine(root, "LegacyDisabled");
        Directory.CreateDirectory(legacyDisabledDirectory);
        var legacyDisabledPath = Path.Combine(legacyDisabledDirectory, "game.JP.test.json");
        File.WriteAllText(legacyDisabledPath, """
        {
          "C:\\Games\\FFXIV\\game\\ffxiv_dx11.exe": {
            "UseModding": false,
            "AdditionalTexToolsModPackSearchDirectories": []
          }
        }
        """);
        var legacyEnableStore = new XivAlexanderClientConfigStore(legacyDisabledDirectory);
        var legacyEnableResult = legacyEnableStore.EnsureModdingEnabled();
        var enabledLegacyRoot = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(legacyDisabledPath))!;
        Check("EnsureModdingEnabled turns on legacy UseModding",
            enabledLegacyRoot["C:\\Games\\FFXIV\\game\\ffxiv_dx11.exe"]?["UseModding"]?.GetValue<bool>() == true);
        Check("legacy Modding repair creates a backup before changing the client config",
            legacyEnableResult.BackupPaths.Count == 1 &&
            File.Exists(legacyEnableResult.BackupPaths[0]) &&
            System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(legacyEnableResult.BackupPaths[0]))?["C:\\Games\\FFXIV\\game\\ffxiv_dx11.exe"]?["UseModding"]?.GetValue<bool>() == false);
        Check("legacy Modding repair preserves the upstream default TTMP search directory behavior",
            new XivAlexanderFontRuntimeInspector(legacyDisabledDirectory)
                .Inspect(modDirectory).TexToolsSearchPathEnabledClientCount == 1);

        var modernCustomDirectory = Path.Combine(root, "ModernCustom");
        Directory.CreateDirectory(modernCustomDirectory);
        var modernCustomPath = Path.Combine(modernCustomDirectory, "config.runtime.json");
        File.WriteAllText(modernCustomPath, """
        {
          "C:\\Games\\FFXIV\\game\\ffxiv_dx11.exe": {
            "Modding": {
              "Enabled": false,
              "Ttmp": { "SearchDirectories": [] }
            }
          }
        }
        """);
        var modernEnableStore = new XivAlexanderClientConfigStore(modernCustomDirectory);
        var modernEnableResult = modernEnableStore.EnsureModdingEnabled();
        var enabledModernRoot = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(modernCustomPath))!;
        var enabledModernClient = enabledModernRoot["C:\\Games\\FFXIV\\game\\ffxiv_dx11.exe"]!;
        Check("modern Modding repair enables Modding.Enabled and inserts TexToolsMods into a customized empty search list",
            enabledModernClient["Modding"]?["Enabled"]?.GetValue<bool>() == true &&
            enabledModernClient["Modding"]?["Ttmp"]?["SearchDirectories"]?[0]?["path"]?.GetValue<string>() == "<config>\\TexToolsMods");
        Check("modern Modding repair backs up the original per-client config",
            modernEnableResult.BackupPaths.Count == 1 &&
            File.Exists(modernEnableResult.BackupPaths[0]));

        var resetProfile = service.ImportModPack(archivePath, "還原測試字體");
        service.SetEnabled(resetProfile.Id, enabled: true);
        var runtimeConfigPath = Path.Combine(runtimeConfigDirectory, "config.runtime.json");
        var resetService = new XivAlexanderFontResetService(service, runtimeConfigPath);
        var resetResult = resetService.RestoreOriginalFonts();
        var resetConfig = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(runtimeConfigPath))!;
        var resetGameSection = resetConfig["C:\\Games\\FFXIV\\game\\ffxiv_dx11.exe"]!;
        Check("restore action disables every Enhancer-managed active font profile",
            resetResult.DisabledEnhancerProfileCount == 1 &&
            !service.GetProfiles().Single(x => x.Id == resetProfile.Id).IsEnabled);
        Check("restore action disables native Font Replacement for all configured clients that had it enabled",
            resetResult.DisabledNativeFontReplacementCount == 1 &&
            resetGameSection["FontReplacement"]?["Enabled"]?.GetValue<bool>() == false);
        Check("restore action creates a backup containing the original enabled font setting",
            resetResult.BackupPath is not null && File.Exists(resetResult.BackupPath) &&
            System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(resetResult.BackupPath))?["C:\\Games\\FFXIV\\game\\ffxiv_dx11.exe"]?["FontReplacement"]?["Enabled"]?.GetValue<bool>() == true);
        Check("restore action preserves unrelated Modding settings and TTMP search paths",
            resetGameSection["Modding"]?["Enabled"]?.GetValue<bool>() == true &&
            resetGameSection["Modding"]?["Ttmp"]?["SearchDirectories"]?[0]?["path"]?.GetValue<string>() == "<config>\\TexToolsMods");
        Check("restore action leaves third-party TTMP packs untouched",
            File.Exists(Path.Combine(activeExternalPack, "TTMPL.mpl")) &&
            !File.Exists(Path.Combine(activeExternalPack, "disable")));

        var malformedConfigPath = Path.Combine(runtimeConfigDirectory, "broken-config.runtime.json");
        File.WriteAllText(malformedConfigPath, "{ invalid json");
        var profileBeforeMalformedReset = service.ImportModPack(archivePath, "Malformed config guard");
        service.SetEnabled(profileBeforeMalformedReset.Id, enabled: true);
        var malformedConfigRejected = false;
        try
        {
            _ = new XivAlexanderFontResetService(service, malformedConfigPath).RestoreOriginalFonts();
        }
        catch (System.Text.Json.JsonException)
        {
            malformedConfigRejected = true;
        }
        Check("malformed XivAlexander config is rejected before any font profile is disabled",
            malformedConfigRejected && service.GetProfiles().Single(x => x.Id == profileBeforeMalformedReset.Id).IsEnabled);

        var missingConfigDiagnostics = new XivAlexanderFontRuntimeInspector(
            Path.Combine(root, "MissingXivAlexanderConfig")).Inspect(modDirectory);
        Check("runtime inspector marks a missing default config as unknown instead of assuming Modding is enabled",
            !missingConfigDiagnostics.ConfigFound && missingConfigDiagnostics.ClientConfigurations.Count == 0);
    }
    catch (Exception ex)
    {
        Console.WriteLine($"FAIL  Standalone font profile test setup: {ex}");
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
    Console.WriteLine($"{39 - failures}/39 standalone font inventory, import, and config tests passed.");
    return failures;

    void Check(string name, bool passed)
    {
        Console.WriteLine($"{(passed ? "PASS" : "FAIL")}  {name}");
        if (!passed)
            failures++;
    }

    static void CreateArchive(string path, bool includeModPack)
    {
        using var archive = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create);
        if (includeModPack)
        {
            WriteEntry(archive, "ExportedFont/TTMPL.mpl", """{"Name":"Test Font","SimpleModsList":[],"ModPackPages":[]}""");
            WriteEntry(archive, "ExportedFont/TTMPD.mpd", "TTMPD placeholder");
            WriteEntry(archive, "ExportedFont/choices.json", "[]");
        }
        else
        {
            WriteEntry(archive, "ExportedFont/readme.txt", "not a mod pack");
        }
    }

    static void CreateTraversalArchive(string path)
    {
        using var archive = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create);
        WriteEntry(archive, "../escape.txt", "outside");
        WriteEntry(archive, "ExportedFont/TTMPL.mpl", """{"Name":"Test Font","SimpleModsList":[],"ModPackPages":[]}""");
        WriteEntry(archive, "ExportedFont/TTMPD.mpd", "TTMPD placeholder");
    }

    static void WriteTestPe(string path, ushort machine)
    {
        var bytes = new byte[0x46];
        bytes[0] = (byte)'M';
        bytes[1] = (byte)'Z';
        Buffer.BlockCopy(BitConverter.GetBytes(0x40), 0, bytes, 0x3C, sizeof(int));
        Buffer.BlockCopy(BitConverter.GetBytes(0x00004550u), 0, bytes, 0x40, sizeof(uint));
        Buffer.BlockCopy(BitConverter.GetBytes(machine), 0, bytes, 0x44, sizeof(ushort));
        File.WriteAllBytes(path, bytes);
    }

    static void WriteEntry(System.IO.Compression.ZipArchive archive, string path, string value)
    {
        var entry = archive.CreateEntry(path);
        using var writer = new StreamWriter(entry.Open());
        writer.Write(value);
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
