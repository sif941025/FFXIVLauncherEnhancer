using FFXIVLauncherEnhancer.Services;

internal static class TexToolsPenumbraDestinationPathTests
{
    public static int Run()
    {
        var failures = 0;
        var root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "Enhancer Penumbra Mods"));

        void Check(string name, bool passed)
        {
            Console.WriteLine($"{(passed ? "PASS" : "FAIL")}  {name}");
            if (!passed)
                failures++;
        }

        var normal = TexToolsPenumbraDestinationPath.GetUniqueDirectoryPath(
            root, "Sample Outfit", _ => false);
        Check("creates a direct child path for a normal mod name",
            string.Equals(normal, Path.Combine(root, "Sample Outfit"), StringComparison.OrdinalIgnoreCase));

        var occupied = Path.Combine(root, "Sample Outfit");
        var collision = TexToolsPenumbraDestinationPath.GetUniqueDirectoryPath(
            root,
            "Sample Outfit",
            path => string.Equals(path, occupied, StringComparison.OrdinalIgnoreCase));
        Check("uses a numbered sibling when the mod folder already exists",
            string.Equals(collision, Path.Combine(root, "Sample Outfit (2)"), StringComparison.OrdinalIgnoreCase));

        var unsafeName = TexToolsPenumbraDestinationPath.GetUniqueDirectoryPath(
            root, @"..\unsafe/name:*?", _ => false);
        Check("sanitizes path separators and invalid filename characters",
            string.Equals(Path.GetDirectoryName(unsafeName), root, StringComparison.OrdinalIgnoreCase) &&
            !Path.GetFileName(unsafeName).Contains(Path.DirectorySeparatorChar) &&
            !Path.GetFileName(unsafeName).Contains(Path.AltDirectorySeparatorChar));

        var reservedName = TexToolsPenumbraDestinationPath.GetUniqueDirectoryPath(
            root, "CON", _ => false);
        Check("prefixes reserved Windows device names",
            string.Equals(Path.GetFileName(reservedName), "_CON", StringComparison.OrdinalIgnoreCase));

        var emptyName = TexToolsPenumbraDestinationPath.GetUniqueDirectoryPath(
            root, "  ", _ => false);
        Check("uses a safe fallback for blank package names",
            string.Equals(Path.GetFileName(emptyName), "Imported Mod", StringComparison.OrdinalIgnoreCase));

        Console.WriteLine($"Penumbra destination path tests: {5 - failures}/5 passed.");
        return failures;
    }
}
