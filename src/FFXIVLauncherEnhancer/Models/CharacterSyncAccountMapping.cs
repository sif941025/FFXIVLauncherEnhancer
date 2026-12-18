namespace FFXIVLauncherEnhancer.Models;

public sealed class CharacterSyncAccountMapping
{
    public string AccountId { get; set; } = string.Empty;
    public string TargetFolderId { get; set; } = string.Empty;
    public string CharacterName { get; set; } = string.Empty;
    public string CharacterWorld { get; set; } = string.Empty;
}
