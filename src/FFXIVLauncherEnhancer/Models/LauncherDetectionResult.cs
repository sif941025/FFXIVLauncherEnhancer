namespace FFXIVLauncherEnhancer.Models;

public sealed class LauncherDetectionResult
{
    public LauncherDetectionResult(IReadOnlyList<LauncherCandidate> candidates)
    {
        Candidates = candidates;
    }

    public IReadOnlyList<LauncherCandidate> Candidates { get; }

    public LauncherCandidate? BestCandidate =>
        Candidates.Count > 0 ? Candidates[0] : null;
}
