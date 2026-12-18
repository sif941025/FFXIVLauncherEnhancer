namespace FFXIVLauncherEnhancer.Models;

public sealed class CharacterSyncTarget
{
    public string FolderId { get; set; } = string.Empty;
    public bool AutoSyncEnabled { get; set; } = true;
    public DateTimeOffset? LastSyncedUtc { get; set; }
}