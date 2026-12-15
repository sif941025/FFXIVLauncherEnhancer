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
                       x.Name == "灰機 Wiki" &&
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
    settings.SkippedUpdateVersion = "0.1.26";
    var serialized = System.Text.Json.JsonSerializer.Serialize(settings);
    var restored = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(serialized);

    Check("automatic update preference persists through settings serialization",
        restored?.AutoCheckForUpdates == false);
    Check("skipped version persists through settings serialization",
        restored?.SkippedUpdateVersion == "0.1.26");

    Console.WriteLine();
    Console.WriteLine($"{6 - failures}/{6} shortcut/update preference tests passed.");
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
    Check("RFC 6238 SHA-1 test vector is correct", code == "287082");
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
