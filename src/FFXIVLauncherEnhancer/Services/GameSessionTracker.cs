using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using FFXIVLauncherEnhancer.Models;

namespace FFXIVLauncherEnhancer.Services;

public sealed record TrackedGameSession(
    string AccountId,
    string AccountName,
    int GameProcessId,
    DateTime GameStartUtc,
    string GameExecutablePath,
    int LauncherProcessId,
    LaunchMode LaunchMode,
    DateTime StartedUtc,
    DateTime LauncherStartUtc = default,
    string LauncherExecutablePath = "",
    string DalamudProfileId = "");

/// <summary>
/// A recent FFXIV process candidate found by exact game executable path. This
/// is used only when the launcher-parent process chain has disappeared.
/// </summary>
public sealed record GameProcessCandidate(
    int ProcessId,
    DateTime StartUtc,
    string ExecutablePath);

public sealed class GameSessionTracker
{
    private static readonly HashSet<string> GameExecutableNames =
        new(StringComparer.OrdinalIgnoreCase) { "ffxiv_dx11.exe", "ffxiv.exe" };

    private readonly string _sessionsPath;
    private readonly object _gate = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public GameSessionTracker()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
#if BETA_BUILD
        var directory = Path.Combine(local, "SIF Shifts", "FFXIVLauncherEnhancer-Beta");
#else
        var directory = Path.Combine(local, "SIF Shifts", "FFXIVLauncherEnhancer");
#endif
        _sessionsPath = Path.Combine(directory, "game-sessions.json");
    }

    /// <summary>
    /// Same-mode requests only force-close the existing game. A different-mode
    /// request closes the existing process and then launches with the new mode.
    /// </summary>
    public static bool ShouldRelaunchAfterClose(
        IEnumerable<TrackedGameSession> sessions,
        LaunchMode requestedMode)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        return sessions.Any(session => session.LaunchMode != requestedMode);
    }

    public IReadOnlyList<TrackedGameSession> GetKnownSessions()
    {
        lock (_gate)
            return Load();
    }

    public IReadOnlyList<TrackedGameSession> GetActiveSessions(string? accountId = null)
    {
        lock (_gate)
        {
            // Keep ended-session metadata. The launcher retirement manager needs
            // the launcher PID/start time after FFXIV exits, when XL would otherwise
            // restore its own main window.
            var active = Load().Where(x => !IsGameSessionDefinitelyEnded(x)).ToList();

            return string.IsNullOrWhiteSpace(accountId)
                ? active
                : active.Where(x => string.Equals(x.AccountId, accountId, StringComparison.OrdinalIgnoreCase)).ToList();
        }
    }

    public static bool IsGameSessionRunning(TrackedGameSession session)
    {
        try
        {
            using var process = Process.GetProcessById(session.GameProcessId);
            return IsExpectedGameProcess(process, session);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// True only when the recorded game process is definitely gone or its PID
    /// has been reused by a different process. Access-denied/inspection failures
    /// are treated as unknown, not as proof that the game has exited.
    /// </summary>
    public static bool IsGameSessionDefinitelyEnded(TrackedGameSession session)
    {
        try
        {
            using var process = Process.GetProcessById(session.GameProcessId);
            if (process.HasExited)
                return true;

            DateTime actualStart;
            string actualProcessName;
            try
            {
                actualStart = process.StartTime.ToUniversalTime();
                actualProcessName = process.ProcessName;
            }
            catch (System.ComponentModel.Win32Exception)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return true;
            }

            // PID + start time + process name can still identify the original game
            // when Windows denies access to MainModule (for example, an elevated
            // process). A reused PID with a different name or start time is stale.
            if (!MatchesTrackedProcessFallbackIdentity(
                    session, process.Id, actualStart, actualProcessName))
                return true;

            try
            {
                var actualPath = process.MainModule?.FileName;
                return string.IsNullOrWhiteSpace(actualPath)
                    ? false
                    : !MatchesTrackedProcessIdentity(session, process.Id, actualStart, actualPath);
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // The PID, start time and game process name still match. Treat it as
                // active, but let the caller decide whether to continue launching.
                return false;
            }
            catch (InvalidOperationException)
            {
                return true;
            }
        }
        catch (ArgumentException)
        {
            return true;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
        catch
        {
            // Unknown must not be treated as ended; this prevents closing a
            // launcher while an inaccessible elevated game process is running.
            return false;
        }
    }

    /// <summary>
    /// Returns true only when the exact XIVLauncher process started for this
    /// login attempt is still running. PID reuse or a different install path
    /// must not keep an abandoned login attempt pending.
    /// </summary>
    public static bool IsExpectedLauncherProcessRunning(
        int processId,
        DateTime expectedStartUtc,
        string expectedExecutablePath)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            if (process.HasExited)
                return false;

            var actualStartUtc = process.StartTime.ToUniversalTime();
            var actualPath = process.MainModule?.FileName;
            if (string.IsNullOrWhiteSpace(actualPath) ||
                Math.Abs((actualStartUtc - expectedStartUtc.ToUniversalTime()).TotalSeconds) > 2)
                return false;

            return string.Equals(
                Path.GetFullPath(actualPath),
                Path.GetFullPath(expectedExecutablePath),
                StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Access denied is not proof that the process has exited.
            return true;
        }
        catch
        {
            // Fail closed for cleanup: unknown process state must not be used
            // to unlock an account or make assumptions about process identity.
            return true;
        }
    }

    public async Task<IReadOnlyList<TrackedGameSession>> WaitForAndTrackAsync(
        int launcherProcessId,
        DateTime launcherStartUtc,
        string launcherExecutablePath,
        string accountId,
        string accountName,
        LaunchMode launchMode,
        string? dalamudProfileId,
        TimeSpan timeout,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default,
        DateTime? gameStartNotBeforeUtc = null,
        string? expectedGameExecutablePath = null)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        var gameStartThresholdUtc = gameStartNotBeforeUtc ?? launcherStartUtc;
        var normalizedExpectedGamePath = NormalizeExpectedGamePath(expectedGameExecutablePath);

        while (DateTimeOffset.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var gameProcesses = FindGameProcessesInTree(
                launcherProcessId, gameStartThresholdUtc, normalizedExpectedGamePath);

            if (gameProcesses.Count == 0 && normalizedExpectedGamePath is not null)
            {
                // The launcher may spawn a short-lived bootstrap process that
                // exits before the snapshot. In that case the game process is
                // no longer a descendant in the current process tree. Fall back
                // only to one unambiguous, newly started process at the exact
                // GamePath configured in XIVLauncher.
                var recentCandidates = FindRecentGameProcessesByPath(
                    normalizedExpectedGamePath, gameStartThresholdUtc);
                var trackedPids = GetActiveSessions()
                    .Select(session => session.GameProcessId)
                    .ToHashSet();
                var fallback = SelectUnambiguousFallbackCandidate(
                    recentCandidates,
                    normalizedExpectedGamePath,
                    gameStartThresholdUtc,
                    trackedPids);

                if (fallback is not null)
                {
                    gameProcesses =
                    [
                        new DiscoveredGameProcess(
                            fallback.ProcessId, fallback.StartUtc, fallback.ExecutablePath)
                    ];
                    progress?.Report(
                        $"Found {accountName}'s FFXIV process by exact game path and start time after the launcher process chain disappeared.");
                }
                else if (recentCandidates.Count(candidate => !trackedPids.Contains(candidate.ProcessId)) > 1)
                {
                    progress?.Report(
                        $"More than one untracked FFXIV process from the configured game installation was found for {accountName}. Waiting to avoid assigning the wrong game process.");
                }
            }

            if (gameProcesses.Count > 0)
            {
                var tracked = new List<TrackedGameSession>();

                lock (_gate)
                {
                    var current = Load();

                    foreach (var game in gameProcesses)
                    {
                        if (current.Any(x => x.GameProcessId == game.ProcessId &&
                                             Math.Abs((x.GameStartUtc - game.StartUtc).TotalSeconds) <= 2))
                            continue;

                        var session = new TrackedGameSession(
                            accountId,
                            accountName,
                            game.ProcessId,
                            game.StartUtc,
                            game.ExecutablePath,
                            launcherProcessId,
                            launchMode,
                            DateTime.UtcNow,
                            launcherStartUtc,
                            launcherExecutablePath,
                            dalamudProfileId ?? string.Empty);
                        current.Add(session);
                        tracked.Add(session);
                    }

                    Save(current);
                }

                if (tracked.Count > 0)
                    return tracked;

                var alreadyTracked = GetActiveSessions(accountId)
                    .Where(x => x.LauncherProcessId == launcherProcessId)
                    .ToList();
                if (alreadyTracked.Count > 0)
                    return alreadyTracked;
            }

            if (!IsExpectedLauncherProcessRunning(
                    launcherProcessId, launcherStartUtc, launcherExecutablePath))
            {
                progress?.Report($"Detected that {accountName}'s XIVLauncher has closed. Cancelled waiting for this game process.");
                return [];
            }

            progress?.Report($"Login submitted for {accountName}; waiting for the FFXIV game process to start...");
            await Task.Delay(750, cancellationToken);
        }

        return [];
    }

    public IReadOnlyList<TrackedGameSession> ForceCloseAccountSessions(string accountId)
    {
        var sessions = GetActiveSessions(accountId);
        var closed = new List<TrackedGameSession>();

        foreach (var session in sessions)
        {
            try
            {
                using var process = Process.GetProcessById(session.GameProcessId);

                if (!IsExpectedGameProcess(process, session))
                    continue;

                // Intentional force close: the caller must perform the two-click
                // confirmation before invoking this method.
                process.Kill(entireProcessTree: false);
                process.WaitForExit(8000);

                if (process.HasExited)
                    closed.Add(session);
            }
            catch (ArgumentException)
            {
                closed.Add(session);
            }
            catch (InvalidOperationException)
            {
                closed.Add(session);
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // Force-close is best-effort. Preserve the session so the caller can
                // report its PID, but do not prevent other sessions from being closed.
            }
            catch (UnauthorizedAccessException)
            {
                // The game may have been started with a different elevation level.
            }
            catch (System.Security.SecurityException)
            {
                // Process access can be denied by Windows policy or security software.
            }
        }

        // Preserve historical rows so the matching XIVLauncher process can be
        // retired when its game process exits and XL restores its main window.

        return closed;
    }

    private bool IsSameRunningProcess(TrackedGameSession session)
    {
        try
        {
            using var process = Process.GetProcessById(session.GameProcessId);
            return IsExpectedGameProcess(process, session);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsExpectedGameProcess(Process process, TrackedGameSession session)
    {
        try
        {
            if (process.HasExited)
                return false;

            var actualStart = process.StartTime.ToUniversalTime();
            try
            {
                var actualPath = process.MainModule?.FileName;
                if (!string.IsNullOrWhiteSpace(actualPath))
                    return MatchesTrackedProcessIdentity(session, process.Id, actualStart, actualPath);
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // Fall back to PID + start time + process name when MainModule is
                // inaccessible. This still prevents killing a different reused PID.
            }

            return MatchesTrackedProcessFallbackIdentity(
                session, process.Id, actualStart, process.ProcessName);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Reduced-access identity guard for cases where Windows denies reading MainModule.
    /// PID, process start time and the recorded FFXIV executable name must all match.
    /// </summary>
    public static bool MatchesTrackedProcessFallbackIdentity(
        TrackedGameSession expected,
        int actualProcessId,
        DateTime actualStartUtc,
        string actualProcessName)
    {
        if (expected.GameProcessId != actualProcessId)
            return false;

        if (Math.Abs((expected.GameStartUtc - actualStartUtc.ToUniversalTime()).TotalSeconds) > 2)
            return false;

        var expectedExecutableName = Path.GetFileName(expected.GameExecutablePath);
        if (!GameExecutableNames.Contains(expectedExecutableName))
            return false;

        var expectedProcessName = Path.GetFileNameWithoutExtension(expectedExecutableName);
        return string.Equals(
            actualProcessName?.Trim(),
            expectedProcessName,
            StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Pure identity guard used before displaying or terminating a tracked game process.
    /// A PID alone is never sufficient because Windows can reuse process IDs.
    /// </summary>
    public static bool MatchesTrackedProcessIdentity(
        TrackedGameSession expected,
        int actualProcessId,
        DateTime actualStartUtc,
        string actualExecutablePath)
    {
        if (expected.GameProcessId != actualProcessId)
            return false;

        if (Math.Abs((expected.GameStartUtc - actualStartUtc.ToUniversalTime()).TotalSeconds) > 2)
            return false;

        var actualFileName = Path.GetFileName(actualExecutablePath);
        if (string.IsNullOrWhiteSpace(actualFileName) ||
            !GameExecutableNames.Contains(actualFileName))
            return false;

        try
        {
            var actualFullPath = Path.GetFullPath(actualExecutablePath);
            var expectedFullPath = Path.GetFullPath(expected.GameExecutablePath);

            // Require the exact recorded executable path as well as PID and start time.
            // This prevents matching a same-named game process from another installation.
            return string.Equals(actualFullPath, expectedFullPath, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Selects a fallback game process only if exactly one untracked candidate
    /// matches the configured FFXIV executable path and was started after login.
    /// An ambiguous result is deliberately rejected to avoid cross-account tracking.
    /// </summary>
    public static GameProcessCandidate? SelectUnambiguousFallbackCandidate(
        IEnumerable<GameProcessCandidate> candidates,
        string expectedGameExecutablePath,
        DateTime minimumGameStartUtc,
        IEnumerable<int>? alreadyTrackedProcessIds = null)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedGameExecutablePath);

        var expectedPath = NormalizeExpectedGamePath(expectedGameExecutablePath);
        if (expectedPath is null)
            return null;

        var trackedPids = alreadyTrackedProcessIds?.ToHashSet() ?? [];
        var matching = candidates
            .Where(candidate =>
                candidate.ProcessId > 0 &&
                !trackedPids.Contains(candidate.ProcessId) &&
                candidate.StartUtc.ToUniversalTime() >= minimumGameStartUtc.ToUniversalTime() &&
                IsSamePath(candidate.ExecutablePath, expectedPath))
            .GroupBy(candidate => candidate.ProcessId)
            .Select(group => group.OrderByDescending(candidate => candidate.StartUtc).First())
            .ToList();

        return matching.Count == 1 ? matching[0] : null;
    }

    private static string? NormalizeExpectedGamePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        try
        {
            var fullPath = Path.GetFullPath(path);
            var fileName = Path.GetFileName(fullPath);
            return GameExecutableNames.Contains(fileName) ? fullPath : null;
        }
        catch
        {
            return null;
        }
    }

    private static bool IsSamePath(string first, string second)
    {
        try
        {
            return string.Equals(
                Path.GetFullPath(first),
                Path.GetFullPath(second),
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static IReadOnlyList<GameProcessCandidate> FindRecentGameProcessesByPath(
        string expectedGameExecutablePath, DateTime minimumGameStartUtc)
    {
        var processName = Path.GetFileNameWithoutExtension(expectedGameExecutablePath);
        var candidates = new List<GameProcessCandidate>();
        Process[] processes;
        try
        {
            processes = Process.GetProcessesByName(processName);
        }
        catch
        {
            return candidates;
        }

        foreach (var process in processes)
        {
            using (process)
            {
                try
                {
                    if (process.HasExited)
                        continue;

                    var startUtc = process.StartTime.ToUniversalTime();
                    if (startUtc < minimumGameStartUtc)
                        continue;

                    var actualPath = process.MainModule?.FileName;
                    if (string.IsNullOrWhiteSpace(actualPath) ||
                        !IsSamePath(actualPath, expectedGameExecutablePath))
                        continue;

                    candidates.Add(new GameProcessCandidate(
                        process.Id, startUtc, actualPath));
                }
                catch
                {
                    // A process can exit or deny inspection while the snapshot is read.
                }
            }
        }

        return candidates;
    }

    private static IReadOnlyList<DiscoveredGameProcess> FindGameProcessesInTree(
        int launcherProcessId, DateTime minimumGameStartUtc, string? expectedGameExecutablePath)
    {
        var snapshot = GetProcessSnapshot();
        var children = snapshot
            .GroupBy(x => x.ParentProcessId)
            .ToDictionary(x => x.Key, x => x.ToList());

        var descendants = new HashSet<int>();
        var queue = new Queue<int>();
        queue.Enqueue(launcherProcessId);

        while (queue.Count > 0)
        {
            var parent = queue.Dequeue();
            if (!children.TryGetValue((uint)parent, out var directChildren))
                continue;

            foreach (var child in directChildren)
            {
                var childId = (int)child.ProcessId;
                if (descendants.Add(childId))
                    queue.Enqueue(childId);
            }
        }

        var found = new List<DiscoveredGameProcess>();
        foreach (var entry in snapshot)
        {
            var pid = (int)entry.ProcessId;
            var fileName = entry.ExecutableName;

            if (!descendants.Contains(pid) || !GameExecutableNames.Contains(fileName))
                continue;

            try
            {
                using var process = Process.GetProcessById(pid);
                if (process.HasExited)
                    continue;

                var startUtc = process.StartTime.ToUniversalTime();
                if (startUtc < minimumGameStartUtc)
                    continue;

                var path = process.MainModule?.FileName;
                if (string.IsNullOrWhiteSpace(path))
                    continue;

                if (expectedGameExecutablePath is not null &&
                    !IsSamePath(path, expectedGameExecutablePath))
                    continue;

                found.Add(new DiscoveredGameProcess(pid, startUtc, path));
            }
            catch
            {
                // The game process can exit while the snapshot is being inspected.
            }
        }

        return found;
    }

    private static List<ProcessSnapshotEntry> GetProcessSnapshot()
    {
        var entries = new List<ProcessSnapshotEntry>();
        var snapshot = CreateToolhelp32Snapshot(Th32csSnapProcess, 0);
        if (snapshot == InvalidHandleValue)
            return entries;

        try
        {
            var entry = new ProcessEntry32 { Size = (uint)Marshal.SizeOf<ProcessEntry32>() };
            if (!Process32First(snapshot, ref entry))
                return entries;

            do
            {
                entries.Add(new ProcessSnapshotEntry(
                    entry.ProcessId, entry.ParentProcessId, entry.ExecutableFile ?? string.Empty));
                entry.Size = (uint)Marshal.SizeOf<ProcessEntry32>();
            } while (Process32Next(snapshot, ref entry));
        }
        finally
        {
            CloseHandle(snapshot);
        }

        return entries;
    }

    private List<TrackedGameSession> Load()
    {
        try
        {
            if (!File.Exists(_sessionsPath))
                return [];

            return JsonSerializer.Deserialize<List<TrackedGameSession>>(
                File.ReadAllText(_sessionsPath), JsonOptions) ?? [];
        }
        catch
        {
            return [];
        }
    }

    private void Save(List<TrackedGameSession> sessions)
    {
        var directory = Path.GetDirectoryName(_sessionsPath)!;
        Directory.CreateDirectory(directory);

        var temporaryPath = _sessionsPath + ".tmp";
        File.WriteAllText(temporaryPath, JsonSerializer.Serialize(sessions, JsonOptions));
        File.Move(temporaryPath, _sessionsPath, overwrite: true);
    }

    private const uint Th32csSnapProcess = 0x00000002;
    private static readonly IntPtr InvalidHandleValue = new(-1);

    private sealed record ProcessSnapshotEntry(uint ProcessId, uint ParentProcessId, string ExecutableName);
    private sealed record DiscoveredGameProcess(int ProcessId, DateTime StartUtc, string ExecutablePath);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry32
    {
        public uint Size;
        public uint Usage;
        public uint ProcessId;
        public UIntPtr DefaultHeapId;
        public uint ModuleId;
        public uint Threads;
        public uint ParentProcessId;
        public int BasePriority;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string? ExecutableFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32First(IntPtr snapshot, ref ProcessEntry32 entry);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32Next(IntPtr snapshot, ref ProcessEntry32 entry);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}
