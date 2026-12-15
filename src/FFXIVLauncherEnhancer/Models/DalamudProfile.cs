namespace FFXIVLauncherEnhancer.Models;

/// <summary>
/// User-defined, isolated collection of official Dalamud configuration and installed plugins.
/// </summary>
public sealed class DalamudProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;

    public DalamudProfile Clone() => new()
    {
        Id = Id,
        Name = Name,
        Description = Description
    };
}

/// <summary>
/// Profile selector item. The empty ID represents the built-in shared XIVLauncher environment.
/// </summary>
public sealed record DalamudProfileOption(string Id, string Name)
{
    // Keep the selected ComboBox text human-readable when a custom template
    // falls back to rendering the selected item's string representation.
    public override string ToString() => Name;
}
