using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// Closes only the exact XIVLauncher process that started an ended FFXIV session.
/// It never terminates the game process or a launcher belonging to another account.
/// </summary>
public sealed class LauncherWindowRetirementManager : IDisposable
{
    private const uint EventObjectShow = 0x8002;
    private const uint WineventOutOfContext = 0x0000;
    private const int ObjectIdWindow = 0;
    private const int ChildIdSelf = 0;
    private const uint WmClose = 0x0010;
    private const int SwHide = 0;

    private readonly object _gate = new();
    private readonly Dictionary<int, HookEntry> _hooks = new();
    private bool _disposed;

    public void RetireEndedLaunchers(
        IReadOnlyList<TrackedGameSession> sessions,
        string? fallbackLauncherPath = null)
    {
        if (_disposed)
            return;

        // Resolve and hook launcher instances while their games are still running.
        // That way EVENT_OBJECT_SHOW catches XIVLauncher's restore event immediately
        // when the game exits, without waiting for the next polling tick.
        var resolvedSessions = new List<TrackedGameSession>();
        foreach (var session in sessions)
        {
            if (TryResolveLauncherIdentity(session, fallbackLauncherPath, out var resolved))
                resolvedSessions.Add(resolved);
        }

        var launcherGroups = resolvedSessions
            .GroupBy(x => (x.LauncherProcessId, x.LauncherStartUtc, x.LauncherExecutablePath))
            .ToList();

        lock (_gate)
        {
            foreach (var stale in _hooks.Values
                         .Where(x => !IsExactLauncherProcess(x.ProcessId, x.StartUtc, x.ExecutablePath))
                         .ToList())
            {
                RemoveHook(stale.ProcessId);
            }

            foreach (var group in launcherGroups)
            {
                var groupSessions = group.ToList();
                var first = groupSessions[0];

                if (!IsExactLauncherProcess(
                        first.LauncherProcessId,
                        first.LauncherStartUtc,
                        first.LauncherExecutablePath))
                {
                    continue;
                }

                if (!_hooks.ContainsKey(first.LauncherProcessId))
                    AddHook(groupSessions);

                // Only close once every game session attached to this exact
                // launcher instance is definitely gone. Unknown/access-denied
                // game processes keep their launcher untouched.
                if (groupSessions.All(GameSessionTracker.IsGameSessionDefinitelyEnded))
                    CloseVisibleMainWindows(first.LauncherProcessId);
            }
        }
    }

    private static bool TryResolveLauncherIdentity(
        TrackedGameSession session,
        string? fallbackLauncherPath,
        out TrackedGameSession resolved)
    {
        resolved = session;

        var expectedPath = !string.IsNullOrWhiteSpace(session.LauncherExecutablePath)
            ? session.LauncherExecutablePath
            : fallbackLauncherPath;

        if (string.IsNullOrWhiteSpace(expectedPath))
            return false;

        try
        {
            using var process = Process.GetProcessById(session.LauncherProcessId);
            if (process.HasExited ||
                !string.Equals(process.ProcessName, "XIVLauncher", StringComparison.OrdinalIgnoreCase))
                return false;

            var actualPath = process.MainModule?.FileName;
            if (string.IsNullOrWhiteSpace(actualPath) ||
                !string.Equals(Path.GetFullPath(actualPath), Path.GetFullPath(expectedPath),
                    StringComparison.OrdinalIgnoreCase))
                return false;

            var actualStartUtc = process.StartTime.ToUniversalTime();

            if (session.LauncherStartUtc != default)
            {
                if (Math.Abs((actualStartUtc - session.LauncherStartUtc).TotalSeconds) > 2)
                    return false;
            }
            else
            {
                // v0.1.15 session records did not store launcher start time or path.
                // Migration is allowed only when the still-running launcher started
                // before this recorded game session, which rejects PID reuse by a later instance.
                if (actualStartUtc > session.GameStartUtc.AddSeconds(2))
                    return false;
            }

            resolved = session with
            {
                LauncherStartUtc = actualStartUtc,
                LauncherExecutablePath = actualPath
            };
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void AddHook(IReadOnlyList<TrackedGameSession> sessions)
    {
        var session = sessions[0];
        HookEntry? entry = null;
        WinEventDelegate callback = (hook, eventType, hwnd, objectId, childId, eventThread, eventTime) =>
        {
            if (objectId != ObjectIdWindow || childId != ChildIdSelf || hwnd == IntPtr.Zero)
                return;

            GetWindowThreadProcessId(hwnd, out var ownerPid);
            if (ownerPid != (uint)session.LauncherProcessId)
                return;

            IReadOnlyList<TrackedGameSession>? matchingSessions;
            lock (_gate)
            {
                if (_disposed ||
                    !_hooks.TryGetValue(session.LauncherProcessId, out var current) ||
                    !ReferenceEquals(current, entry))
                {
                    return;
                }

                matchingSessions = current.Sessions;
            }

            if (!IsExactLauncherProcess(
                    session.LauncherProcessId,
                    entry!.StartUtc,
                    entry.ExecutablePath))
                return;

            if (matchingSessions.Any(x => !GameSessionTracker.IsGameSessionDefinitelyEnded(x)))
                return;

            if (!IsLauncherMainWindow(hwnd))
                return;

            // XIVLauncher restores its main window after the game exits. WM_CLOSE
            // lets that exact launcher shut down gracefully; SW_HIDE is an immediate
            // fallback so the window never remains stacked behind the next instance.
            PostMessage(hwnd, WmClose, IntPtr.Zero, IntPtr.Zero);
            ShowWindow(hwnd, SwHide);
        };

        var hook = SetWinEventHook(
            EventObjectShow,
            EventObjectShow,
            IntPtr.Zero,
            callback,
            (uint)session.LauncherProcessId,
            0,
            WineventOutOfContext);

        if (hook == IntPtr.Zero)
            return;

        entry = new HookEntry(
            session.LauncherProcessId,
            session.LauncherStartUtc,
            session.LauncherExecutablePath,
            sessions,
            hook,
            callback);

        _hooks[session.LauncherProcessId] = entry;
    }

    private void CloseVisibleMainWindows(int processId)
    {
        foreach (var hwnd in GetVisibleMainWindows(processId))
        {
            PostMessage(hwnd, WmClose, IntPtr.Zero, IntPtr.Zero);
            ShowWindow(hwnd, SwHide);
        }
    }

    private static IReadOnlyList<IntPtr> GetVisibleMainWindows(int processId)
    {
        var windows = new List<IntPtr>();
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd))
                return true;

            GetWindowThreadProcessId(hwnd, out var ownerPid);
            if (ownerPid != (uint)processId || !IsLauncherMainWindow(hwnd))
                return true;

            windows.Add(hwnd);
            return true;
        }, IntPtr.Zero);

        return windows;
    }

    private static bool IsLauncherMainWindow(IntPtr hwnd)
    {
        if (!GetWindowRect(hwnd, out var rect))
            return false;

        var width = rect.Right - rect.Left;
        var height = rect.Bottom - rect.Top;
        if (width < 500 || height < 300)
            return false;

        var title = new System.Text.StringBuilder(256);
        _ = GetWindowText(hwnd, title, title.Capacity);

        return title.ToString().Contains("XIVLauncher", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsExactLauncherProcess(int processId, DateTime expectedStartUtc, string expectedPath)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            if (process.HasExited ||
                !string.Equals(process.ProcessName, "XIVLauncher", StringComparison.OrdinalIgnoreCase))
                return false;

            var actualStartUtc = process.StartTime.ToUniversalTime();
            if (Math.Abs((actualStartUtc - expectedStartUtc).TotalSeconds) > 2)
                return false;

            var actualPath = process.MainModule?.FileName;
            if (string.IsNullOrWhiteSpace(actualPath))
                return false;

            return string.Equals(
                Path.GetFullPath(actualPath),
                Path.GetFullPath(expectedPath),
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            foreach (var processId in _hooks.Keys.ToList())
                RemoveHook(processId);
        }
    }

    private void RemoveHook(int processId)
    {
        if (!_hooks.Remove(processId, out var entry))
            return;

        if (entry.Hook != IntPtr.Zero)
            _ = UnhookWinEvent(entry.Hook);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;

            _disposed = true;
            foreach (var entry in _hooks.Values)
            {
                if (entry.Hook != IntPtr.Zero)
                    _ = UnhookWinEvent(entry.Hook);
            }

            _hooks.Clear();
        }
    }

    private sealed record HookEntry(
        int ProcessId,
        DateTime StartUtc,
        string ExecutablePath,
        IReadOnlyList<TrackedGameSession> Sessions,
        IntPtr Hook,
        WinEventDelegate Callback);

    private delegate void WinEventDelegate(
        IntPtr hook,
        uint eventType,
        IntPtr hwnd,
        int objectId,
        int childId,
        uint eventThread,
        uint eventTime);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(
        uint eventMin, uint eventMax, IntPtr eventHookModule,
        WinEventDelegate callback, uint processId, uint threadId, uint flags);

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsCallback callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hwnd, System.Text.StringBuilder text, int maxCount);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int command);

    private delegate bool EnumWindowsCallback(IntPtr hwnd, IntPtr lParam);
}
