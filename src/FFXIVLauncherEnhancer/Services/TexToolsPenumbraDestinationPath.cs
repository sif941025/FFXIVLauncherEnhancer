using System.IO;

namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// Produces safe, collision-free child folder paths for TexTools exports to
/// Penumbra. The path is always a direct child of the selected Mod Directory.
/// </summary>
internal static class TexToolsPenumbraDestinationPath
{
    public static string GetUniqueDirectoryPath(
        string penumbraModDirectory,
        string? packageName,
        Func<string, bool>? directoryExists = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(penumbraModDirectory);

        var root = Path.GetFullPath(penumbraModDirectory.Trim());
        var safeName = SanitizeFolderName(packageName);
        directoryExists ??= path => Directory.Exists(path) || File.Exists(path);

        for (var suffix = 1; suffix <= 10_000; suffix++)
        {
            var folderName = suffix == 1 ? safeName : $"{safeName} ({suffix})";
            var candidate = Path.GetFullPath(Path.Combine(root, folderName));
            var relative = Path.GetRelativePath(root, candidate);

            // Keep the output exactly one level beneath the configured root.
            if (Path.IsPathRooted(relative) ||
                relative.Equals(".", StringComparison.Ordinal) ||
                relative.Equals("..", StringComparison.Ordinal) ||
                relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ||
                relative.StartsWith($"..{Path.AltDirectorySeparatorChar}", StringComparison.Ordinal) ||
                relative.Contains(Path.DirectorySeparatorChar) ||
                relative.Contains(Path.AltDirectorySeparatorChar))
            {
                throw new InvalidOperationException(
                    "The generated Penumbra mod folder must be a direct child of the selected Mod Directory.");
            }

            if (!directoryExists(candidate))
                return candidate;
        }

        throw new IOException(
            $"Could not create a unique Penumbra destination for '{safeName}'. Too many folders with the same name already exist.");
    }

    private static string SanitizeFolderName(string? packageName)
    {
        const string invalidWindowsCharacters = "<>:\"/\\|?*";
        var invalidCharacters = new HashSet<char>(
            Path.GetInvalidFileNameChars().Concat(invalidWindowsCharacters));

        var characters = (packageName ?? string.Empty)
            .Trim()
            .Select(character =>
                char.IsControl(character) || invalidCharacters.Contains(character)
                    ? '_'
                    : character)
            .ToArray();

        var safeName = new string(characters).Trim().TrimEnd('.', ' ');
        if (safeName.Length > 100)
            safeName = safeName[..100].TrimEnd('.', ' ');

        if (string.IsNullOrWhiteSpace(safeName) || safeName is "." or "..")
            safeName = "Imported Mod";

        var deviceName = safeName.Split('.')[0];
        var isReservedDeviceName =
            deviceName.Equals("CON", StringComparison.OrdinalIgnoreCase) ||
            deviceName.Equals("PRN", StringComparison.OrdinalIgnoreCase) ||
            deviceName.Equals("AUX", StringComparison.OrdinalIgnoreCase) ||
            deviceName.Equals("NUL", StringComparison.OrdinalIgnoreCase) ||
            (deviceName.Length == 4 &&
             (deviceName.StartsWith("COM", StringComparison.OrdinalIgnoreCase) ||
              deviceName.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) &&
             deviceName[3] is >= '1' and <= '9');

        return isReservedDeviceName ? $"_{safeName}" : safeName;
    }
}
