namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// Describes whether XIVLauncher provides enough character identity data to verify
/// an explicitly configured account-to-folder mapping.
/// </summary>
public enum CharacterSyncIdentityStatus
{
    Unavailable,
    Matches,
    Mismatch
}

public static class CharacterSyncIdentityGuard
{
    public static CharacterSyncIdentityStatus Compare(
        string? currentCharacterName,
        string? currentCharacterWorld,
        string? mappedCharacterName,
        string? mappedCharacterWorld)
    {
        // Some XIVLauncher account records do not populate the optional chosen-character
        // fields. In that case, the user's explicit target-folder selection is authoritative.
        if (string.IsNullOrWhiteSpace(currentCharacterName) ||
            string.IsNullOrWhiteSpace(currentCharacterWorld) ||
            string.IsNullOrWhiteSpace(mappedCharacterName) ||
            string.IsNullOrWhiteSpace(mappedCharacterWorld))
        {
            return CharacterSyncIdentityStatus.Unavailable;
        }

        return string.Equals(currentCharacterName.Trim(), mappedCharacterName.Trim(),
                   StringComparison.OrdinalIgnoreCase) &&
               string.Equals(currentCharacterWorld.Trim(), mappedCharacterWorld.Trim(),
                   StringComparison.OrdinalIgnoreCase)
            ? CharacterSyncIdentityStatus.Matches
            : CharacterSyncIdentityStatus.Mismatch;
    }
}
