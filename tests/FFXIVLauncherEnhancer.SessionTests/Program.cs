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
return failures == 0 ? 0 : 1;
