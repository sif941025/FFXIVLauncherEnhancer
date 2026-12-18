using FFXIVLauncherEnhancer.Services;

public static class CharacterSyncIdentityGuardTests
{
    public static int Run()
    {
        var failures = 0;
        Check("missing XIVLauncher identity is treated as unavailable, not mismatch",
            Compare(null, null, "Alt Character", "Alpha") == CharacterSyncIdentityStatus.Unavailable);
        Check("missing live character name remains manually mappable",
            Compare(null, "Alpha", "Alt Character", "Alpha") == CharacterSyncIdentityStatus.Unavailable);
        Check("missing live world remains manually mappable",
            Compare("Alt Character", null, "Alt Character", "Alpha") == CharacterSyncIdentityStatus.Unavailable);
        Check("missing mapped identity remains unverified until the user re-links",
            Compare("Alt Character", "Alpha", null, null) == CharacterSyncIdentityStatus.Unavailable);
        Check("matching identity is accepted case-insensitively",
            Compare("alt character", "alpha", "Alt Character", "Alpha") == CharacterSyncIdentityStatus.Matches);
        Check("matching identity trims surrounding whitespace",
            Compare(" Alt Character ", " Alpha ", "Alt Character", "Alpha") == CharacterSyncIdentityStatus.Matches);
        Check("a changed character name is rejected",
            Compare("Different Character", "Alpha", "Alt Character", "Alpha") == CharacterSyncIdentityStatus.Mismatch);
        Check("a changed world is rejected",
            Compare("Alt Character", "Beta", "Alt Character", "Alpha") == CharacterSyncIdentityStatus.Mismatch);

        Console.WriteLine();
        Console.WriteLine($"Character Sync identity guard: {8 - failures}/8 checks passed.");
        return failures;

        void Check(string name, bool passed)
        {
            Console.WriteLine($"{(passed ? "PASS" : "FAIL")}  {name}");
            if (!passed)
                failures++;
        }
    }

    private static CharacterSyncIdentityStatus Compare(
        string? currentName,
        string? currentWorld,
        string? mappedName,
        string? mappedWorld) =>
        CharacterSyncIdentityGuard.Compare(currentName, currentWorld, mappedName, mappedWorld);
}
