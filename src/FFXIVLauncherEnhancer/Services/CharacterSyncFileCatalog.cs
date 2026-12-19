namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// Human-readable descriptions for known FFXIV per-character data files.
/// Unknown files remain visible in the preview but are deliberately not guessed.
/// </summary>
public static class CharacterSyncFileCatalog
{
    public static string GetPurpose(string relativePath)
    {
        var normalized = (relativePath ?? string.Empty).Replace('\\\\', '/');
        if (normalized.StartsWith("log/", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(normalized, "log", StringComparison.OrdinalIgnoreCase))
        {
            return "Local chat history (log folder)";
        }

        var fileName = Path.GetFileName(normalized).ToUpperInvariant();
        return fileName switch
        {
            "ACQ.DAT" or "AQC.DAT" => "Recent /tell contacts",
            "ADDON.DAT" => "HUD layout and window positions",
            "COMMON.DAT" => "Character configuration",
            "CONTROL0.DAT" => "Keyboard and mouse settings",
            "CONTROL1.DAT" => "Gamepad / controller settings",
            "GEARSET.DAT" => "Gear sets and saved equipment sets",
            "GS.DAT" => "Gold Saucer / Triple Triad data (exact scope may vary)",
            "HOTBAR.DAT" => "Hotbar contents (slot positions are stored separately)",
            "ITEMFDR.DAT" => "Item search index (exact scope is not fully documented)",
            "ITEMODR.DAT" => "Inventory and retainer item sorting order",
            "KEYBIND.DAT" => "Key bindings",
            "LOGFLTR.DAT" or "LOGFLTER.DAT" => "Chat filters and chat text colors",
            "MACRO.DAT" => "Character-specific user macros",
            "UISAVE.DAT" => "Saved UI state and timers (exact scope may vary)",
            _ => "Unclassified character data; exact purpose is not confirmed"
        };
    }
}
