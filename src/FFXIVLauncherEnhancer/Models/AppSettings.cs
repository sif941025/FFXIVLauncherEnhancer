using FFXIVLauncherEnhancer.Models;

namespace FFXIVLauncherEnhancer.Models;

public sealed class AppSettings
{
    // UI language: en-US or zh-TW. Defaults to English for existing installations.
    public string Language { get; set; } = "en-US";
    public string Theme { get; set; } = "Dark";
    public string? LauncherExecutablePath { get; set; }

    // Account login must be initiated from Enhancer so the selected account arguments are applied.
    public bool AutoStartLauncher { get; set; } = false;

    public LaunchMode LaunchMode { get; set; } = LaunchMode.Normal;

    // By default, close only the exact XIVLauncher instance started for a game
    // session after that game exits, preventing the old launcher window reappearing.
    public bool CloseLauncherAfterGameExit { get; set; } = true;

    // Built-in shortcuts are user-configurable (default URL, custom URL, or disabled).
    public List<QuickLinkSetting> BuiltInQuickLinks { get; set; } = QuickLinkSetting.CreateBuiltInDefaults();

    // Additional user-defined website shortcuts shown on the main screen.
    public List<QuickLinkSetting> CustomQuickLinks { get; set; } = [];

    // Named isolated Dalamud profiles. An empty profile ID means XIVLauncher's current shared setup.
    public List<DalamudProfile> DalamudProfiles { get; set; } = [];

    // Maps the synced XIVLauncher account identity to a Dalamud profile ID; missing/empty means shared.
    public Dictionary<string, string> AccountDalamudProfileIds { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);

    // Local FFXIV character data folder used by Character Sync.
    public string? CharacterDataDirectoryPath { get; set; }

    // Friendly labels keyed by the FFXIV_CHR folder ID.
    public Dictionary<string, string> CharacterFolderLabels { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);

    // Source character used for snapshots that can be applied before an account login.
    public string? CharacterSyncSourceFolderId { get; set; }

    // File-level sync selection. The conservative defaults transfer HUD, hotbars and keybinds only.
    public List<string> CharacterSyncSelectedFiles { get; set; } =
        ["ADDON.DAT", "HOTBAR.DAT", "KEYBIND.DAT"];

    // When enabled, Enhancer refreshes the master snapshot and synchronizes every enabled target
    // before starting the game. This is independent of the selected XIVLauncher account.
    public bool CharacterSyncAutoSyncBeforeLaunch { get; set; }

    // Explicit target character folders. Each target can independently opt in to launch-time sync.
    public List<CharacterSyncTarget> CharacterSyncTargets { get; set; } = [];

    // Legacy account mappings are retained only so existing installations can be migrated once.
    // New code must not use this collection for sync decisions.
    public List<CharacterSyncAccountMapping> CharacterSyncAccountMappings { get; set; } = [];

    // Startup update notifications can be disabled permanently by the user.
    public bool AutoCheckForUpdates { get; set; } = true;

    // When the user skips one version, only that exact version is suppressed.
    public string? SkippedUpdateVersion { get; set; }

    // Stable users can opt in to the separately installed Beta channel.
    public bool EnableBetaChannel { get; set; }

    // Optional local FFXIV executable used by Dalamud Fake Launch test sessions.
    public string? TestGameExecutablePath { get; set; }
}
