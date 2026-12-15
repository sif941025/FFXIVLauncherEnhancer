using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using FFXIVLauncherEnhancer.Models;

namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// Fully automates the login controls of the exact XIVLauncher process started
/// by Enhancer. Window/process scoping prevents cross-account clicks during multi-open.
/// </summary>
public sealed class LauncherUiAutomationService
{
    private const int LoginWindowTimeoutSeconds = 300;
    private const int OtpDialogTimeoutSeconds = 45;

    public async Task<LoginAutomationResult> ClickLoginAndHandleOtpAsync(
        Process launchedProcess,
        string? otpSecret,
        LaunchMode launchMode,
        IProgress<string>? status = null,
        CancellationToken cancellationToken = default)
    {
        var processId = launchedProcess.Id;
        status?.Report("Waiting for the XIVLauncher window launched by this session...");

        var mainWindow = await WaitForMainWindowAsync(
            launchedProcess, TimeSpan.FromSeconds(LoginWindowTimeoutSeconds), status, cancellationToken);

        if (mainWindow == IntPtr.Zero)
        {
            return new LoginAutomationResult(false, false, true,
                "XIVLauncher did not finish its update check and display an interactive login form within 5 minutes. Check for update errors or confirmation dialogs. Enhancer did not click any unidentified buttons.");
        }

        // --autologin can start the native login flow immediately. Check for an
        // OTP dialog before trying to click the main login button.
        if (!string.IsNullOrWhiteSpace(otpSecret))
        {
            var preOpenedOtp = FindOtpWindow(processId);
            if (preOpenedOtp != IntPtr.Zero)
            {
                status?.Report("XIVLauncher is requesting OTP verification. Filling in the code...");
                return await FillOtpAsync(preOpenedOtp, otpSecret, cancellationToken);
            }
        }

        AutomationElement root;
        try
        {
            root = AutomationElement.FromHandle(mainWindow);
        }
        catch (Exception ex)
        {
            return new LoginAutomationResult(false, false, true,
                $"Unable to read XIVLauncher window controls: {ex.Message}");
        }

        status?.Report("Locating the XIVLauncher Login button...");
        var loginButton = FindLoginButton(root);

        if (loginButton is null)
        {
            var diagnostic = GetButtonDiagnostics(root);
            return new LoginAutomationResult(false, false, true,
                $"No Login button could be safely identified, so Enhancer did not click anything. Buttons detected by UI Automation: {diagnostic}");
        }

        status?.Report(launchMode == LaunchMode.Normal
            ? "Login button located. Submitting login in Normal mode..."
            : "Opening the native XIVLauncher launch-mode menu...");

        var clicked = false;
        if (launchMode == LaunchMode.Normal)
        {
            clicked = InvokeOrClick(loginButton, mainWindow);
        }
        else
        {
            var optionsButton = FindLoginOptionsButton(root, loginButton);
            if (optionsButton is null || !InvokeOrClick(optionsButton, mainWindow))
            {
                return new LoginAutomationResult(false, false, true,
                    "The Login button was found, but the native launch-mode menu could not be opened. Enhancer did not fall back to Normal mode, to avoid loading Dalamud unexpectedly.");
            }

            status?.Report($"Selecting "{launchMode.ToDisplayName()}」...");
            var menuItem = await WaitForLaunchModeMenuItemAsync(
                processId, root, launchMode, TimeSpan.FromSeconds(12), cancellationToken);

            if (menuItem is null)
            {
                return new LoginAutomationResult(false, false, true,
                    $"XIVLauncher opened the launch-mode menu, but the option "{launchMode.ToDisplayName()}" was not found. Login was stopped to avoid launching in the wrong mode.");
            }

            clicked = InvokeOrClick(menuItem, mainWindow);
        }

        if (!clicked)
        {
            return new LoginAutomationResult(false, false, true,
                "The launch control was located, but Windows could not activate it. Make sure Enhancer and XIVLauncher are running at the same privilege level, then try again.");
        }

        if (string.IsNullOrWhiteSpace(otpSecret))
        {
            return new LoginAutomationResult(true, false, false,
                "Login was submitted automatically. If OTP is enabled for this account, enter the current code manually when the verification prompt appears in XIVLauncher.");
        }

        status?.Report("Login submitted. Waiting for this account's OTP dialog...");
        var otpWindow = await WaitForOtpWindowAsync(
            processId, TimeSpan.FromSeconds(OtpDialogTimeoutSeconds), cancellationToken);

        if (otpWindow == IntPtr.Zero)
        {
            return new LoginAutomationResult(true, false, true,
                "Login was submitted automatically, but no OTP dialog appeared. UID Cache may have skipped verification, or XIVLauncher may still be processing the login. Check the launcher window.");
        }

        status?.Report("OTP dialog found. Entering the verification code...");
        return await FillOtpAsync(otpWindow, otpSecret, cancellationToken);
    }

    /// <summary>
    /// Selects an XIVLauncher launch mode without submitting the login form.
    /// This is used when the user must enter the password manually.
    /// </summary>
    public async Task<bool> SelectLaunchModeAsync(
        Process launchedProcess,
        LaunchMode launchMode,
        IProgress<string>? status = null,
        CancellationToken cancellationToken = default)
    {
        if (launchMode == LaunchMode.Normal)
            return true;

        status?.Report("Preparing the manual login launch mode in XIVLauncher...");
        var mainWindow = await WaitForMainWindowAsync(
            launchedProcess, TimeSpan.FromSeconds(LoginWindowTimeoutSeconds), status, cancellationToken);

        if (mainWindow == IntPtr.Zero)
            return false;

        AutomationElement root;
        try
        {
            root = AutomationElement.FromHandle(mainWindow);
        }
        catch
        {
            return false;
        }

        var loginButton = FindLoginButton(root);
        if (loginButton is null)
            return false;

        var optionsButton = FindLoginOptionsButton(root, loginButton);
        if (optionsButton is null || !InvokeOrClick(optionsButton, mainWindow))
            return false;

        status?.Report("Setting the launch mode to "" + launchMode.ToDisplayName() + "」...");
        var menuItem = await WaitForLaunchModeMenuItemAsync(
            launchedProcess.Id, root, launchMode, TimeSpan.FromSeconds(12), cancellationToken);

        if (menuItem is null || !InvokeOrClick(menuItem, mainWindow))
            return false;

        status?.Report("Selected "" + launchMode.ToDisplayName() + "". Enter your password, then click Login.");
        return true;
    }

    private static AutomationElement? FindLoginButton(AutomationElement root)
    {
        var buttons = root.FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));

        // First pass: exact localized button names.
        for (var i = 0; i < buttons.Count; i++)
        {
            var button = buttons[i];
            if (!IsUsable(button))
                continue;

            var name = GetAccessibleName(button);
            if (IsLoginLabel(name))
                return button;
        }

        // Second pass: some WPF/MaterialDesign templates expose the visual
        // label as a child Text element rather than as the Button's own Name.
        var textElements = root.FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text));
        for (var i = 0; i < textElements.Count; i++)
        {
            var label = textElements[i];
            if (!IsLoginLabel(label.Current.Name ?? string.Empty))
                continue;

            var parent = TreeWalker.ControlViewWalker.GetParent(label);
            while (parent is not null && parent != AutomationElement.RootElement)
            {
                if (parent.Current.ControlType == ControlType.Button && IsUsable(parent))
                    return parent;
                parent = TreeWalker.ControlViewWalker.GetParent(parent);
            }
        }

        // Third pass: geometry fallback. XIVLauncher's login button is directly
        // below the username/password controls in the right-hand credentials card.
        // Choose the nearest suitably sized button below those fields, not the
        // small adjacent dropdown/social buttons.
        var rootRect = root.Current.BoundingRectangle;
        if (rootRect.IsEmpty || rootRect.Width <= 0 || rootRect.Height <= 0)
            return null;

        var edits = root.FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
        var credentialBottom = double.NaN;
        var credentialLeft = double.NaN;
        var credentialRight = double.NaN;

        for (var i = 0; i < edits.Count; i++)
        {
            var rect = edits[i].Current.BoundingRectangle;
            if (rect.IsEmpty || rect.Width <= 0 || rect.Height <= 0)
                continue;

            if (double.IsNaN(credentialBottom) || rect.Bottom > credentialBottom)
            {
                credentialBottom = rect.Bottom;
                credentialLeft = rect.Left;
                credentialRight = rect.Right;
            }
        }

        AutomationElement? best = null;
        var bestScore = double.MaxValue;

        for (var i = 0; i < buttons.Count; i++)
        {
            var button = buttons[i];
            if (!IsUsable(button))
                continue;

            var rect = button.Current.BoundingRectangle;
            if (rect.IsEmpty || rect.Width < 48 || rect.Width > 170 ||
                rect.Height < 16 || rect.Height > 64)
                continue;

            var centerX = rect.Left + rect.Width / 2;
            var relativeX = (centerX - rootRect.Left) / rootRect.Width;
            var relativeY = (rect.Top - rootRect.Top) / rootRect.Height;

            if (relativeX < 0.60 || relativeX > 0.90)
                continue;

            double verticalGap;
            if (!double.IsNaN(credentialBottom))
            {
                verticalGap = rect.Top - credentialBottom;
                if (verticalGap < -4 || verticalGap > 130)
                    continue;

                // Keep the button aligned with the username/password card.
                if (rect.Right < credentialLeft - 15 || rect.Left > credentialRight + 130)
                    continue;
            }
            else
            {
                if (relativeY < 0.35 || relativeY > 0.78)
                    continue;
                verticalGap = relativeY * 100;
            }

            var score = Math.Abs(verticalGap) + Math.Abs(relativeX - 0.74) * 35;
            if (score < bestScore)
            {
                bestScore = score;
                best = button;
            }
        }

        return best;
    }

    private static AutomationElement? FindLoginOptionsButton(
        AutomationElement root, AutomationElement loginButton)
    {
        var loginRect = loginButton.Current.BoundingRectangle;
        if (loginRect.IsEmpty)
            return null;

        var all = root.FindAll(TreeScope.Descendants, System.Windows.Automation.Condition.TrueCondition);
        AutomationElement? best = null;
        var bestScore = double.MaxValue;

        for (var i = 0; i < all.Count; i++)
        {
            var element = all[i];
            try
            {
                if (!element.Current.IsEnabled || element.Equals(loginButton))
                    continue;

                var type = element.Current.ControlType;
                if (type != ControlType.Button && type != ControlType.Custom &&
                    type != ControlType.SplitButton && type != ControlType.Pane)
                    continue;

                var rect = element.Current.BoundingRectangle;
                if (rect.IsEmpty || rect.Width < 14 || rect.Width > 55 ||
                    rect.Height < 16 || rect.Height > 55)
                    continue;

                var verticalDistance = Math.Abs(
                    (rect.Top + rect.Height / 2) - (loginRect.Top + loginRect.Height / 2));
                var horizontalGap = rect.Left - loginRect.Right;

                if (verticalDistance > 12 || horizontalGap < -2 || horizontalGap > 28)
                    continue;

                var score = verticalDistance + Math.Abs(horizontalGap - 4);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = element;
                }
            }
            catch
            {
                // Ignore controls that disappear while querying the tree.
            }
        }

        return best;
    }

    private static async Task<AutomationElement?> WaitForLaunchModeMenuItemAsync(
        int processId,
        AutomationElement mainRoot,
        LaunchMode mode,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var roots = new List<AutomationElement> { mainRoot };

            foreach (var handle in GetTopLevelWindows(processId))
            {
                try
                {
                    roots.Add(AutomationElement.FromHandle(handle));
                }
                catch
                {
                    // Ignore transient popup windows.
                }
            }

            foreach (var root in roots)
            {
                AutomationElementCollection menuItems;
                try
                {
                    menuItems = root.FindAll(TreeScope.Descendants,
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem));
                }
                catch
                {
                    continue;
                }

                for (var i = 0; i < menuItems.Count; i++)
                {
                    var name = menuItems[i].Current.Name ?? string.Empty;
                    if (IsLaunchModeMenuLabel(name, mode) && IsUsable(menuItems[i]))
                        return menuItems[i];
                }

                var texts = root.FindAll(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text));
                for (var i = 0; i < texts.Count; i++)
                {
                    if (!IsLaunchModeMenuLabel(texts[i].Current.Name ?? string.Empty, mode))
                        continue;

                    var parent = TreeWalker.ControlViewWalker.GetParent(texts[i]);
                    while (parent is not null && parent != AutomationElement.RootElement)
                    {
                        if (parent.Current.ControlType == ControlType.MenuItem && IsUsable(parent))
                            return parent;
                        parent = TreeWalker.ControlViewWalker.GetParent(parent);
                    }
                }
            }

            await Task.Delay(200, cancellationToken);
        }

        return null;
    }

    private static bool IsLaunchModeMenuLabel(string name, LaunchMode mode)
    {
        if (string.IsNullOrWhiteSpace(name))
            return false;

        return mode switch
        {
            LaunchMode.WithoutDalamud =>
                name.Contains("停用 Dalamud", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Without Dalamud", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Disable Dalamud", StringComparison.OrdinalIgnoreCase),
            LaunchMode.WithoutAllPlugins =>
                name.Contains("停用所有外掛程式", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("停用所有插件", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Without All Plugins", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Without Plugins", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("No Plugins", StringComparison.OrdinalIgnoreCase),
            _ => false
        };
    }

    private static bool IsUsable(AutomationElement element)
    {
        try
        {
            return element.Current.IsEnabled &&
                   !element.Current.IsOffscreen &&
                   element.Current.BoundingRectangle is { IsEmpty: false };
        }
        catch
        {
            return false;
        }
    }

    private static string GetAccessibleName(AutomationElement element)
    {
        try
        {
            var name = element.Current.Name ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(name))
                return name;

        }
        catch
        {
            // The element may disappear while the UI is changing.
        }

        return string.Empty;
    }

    private static bool IsLoginLabel(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var normalized = value.Trim();
        return normalized.Contains("登入", StringComparison.OrdinalIgnoreCase) ||
               normalized.Contains("登錄", StringComparison.OrdinalIgnoreCase) ||
               normalized.Contains("登录", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("Login", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("Log in", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("Sign in", StringComparison.OrdinalIgnoreCase) ||
               normalized.Contains("ログイン", StringComparison.OrdinalIgnoreCase) ||
               normalized.Contains("로그인", StringComparison.OrdinalIgnoreCase) ||
               normalized.Contains("Anmelden", StringComparison.OrdinalIgnoreCase) ||
               normalized.Contains("Connexion", StringComparison.OrdinalIgnoreCase) ||
               normalized.Contains("Iniciar sesión", StringComparison.OrdinalIgnoreCase);
    }

    private static bool InvokeOrClick(AutomationElement button, IntPtr ownerWindow)
    {
        try
        {
            if (button.TryGetCurrentPattern(InvokePattern.Pattern, out var invoke))
            {
                ((InvokePattern)invoke).Invoke();
                return true;
            }

            // Last resort: click the center of the identified button rectangle.
            var rect = button.Current.BoundingRectangle;
            if (rect.IsEmpty || rect.Width <= 0 || rect.Height <= 0)
                return false;

            SetForegroundWindow(ownerWindow);
            Thread.Sleep(180);
            SetCursorPos((int)(rect.Left + rect.Width / 2), (int)(rect.Top + rect.Height / 2));
            mouse_event(MouseLeftDown, 0, 0, 0, UIntPtr.Zero);
            mouse_event(MouseLeftUp, 0, 0, 0, UIntPtr.Zero);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<LoginAutomationResult> FillOtpAsync(
        IntPtr otpWindow, string secret, CancellationToken cancellationToken)
    {
        try
        {
            var otpRoot = AutomationElement.FromHandle(otpWindow);
            var otpTextBox = FindOtpTextBox(otpRoot);
            if (otpTextBox is null)
                return new LoginAutomationResult(true, false, true,
                    "The OTP window was found, but its input field could not be identified. Enter the code shown in Enhancer manually.");

            var valuePattern = (ValuePattern)otpTextBox.GetCurrentPattern(ValuePattern.Pattern);
            var code = TotpGenerator.Generate(secret);

            var remaining = 30 - (DateTimeOffset.UtcNow.ToUnixTimeSeconds() % 30);
            if (remaining <= 3)
            {
                await Task.Delay(TimeSpan.FromSeconds(remaining + 1), cancellationToken);
                code = TotpGenerator.Generate(secret);
            }

            valuePattern.SetValue(code);

            var okButton = FindOtpConfirmButton(otpRoot);
            if (okButton is not null && InvokeOrClick(okButton, otpWindow))
            {
                return new LoginAutomationResult(true, true, false,
                    "OTP was entered and submitted automatically. XIVLauncher is logging in to the game.");
            }

            SetForegroundWindow(otpWindow);
            otpTextBox.SetFocus();
            SendEnterKey();
            return new LoginAutomationResult(true, true, false,
                "OTP was entered automatically and the confirmation key was sent. XIVLauncher is logging in to the game.");
        }
        catch (Exception ex)
        {
            return new LoginAutomationResult(true, false, true,
                $"Login was submitted, but automatic OTP entry failed: {ex.Message}");
        }
    }

    private static AutomationElement? FindOtpTextBox(AutomationElement root)
    {
        var byId = root.FindFirst(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.AutomationIdProperty, "OtpTextBox"));
        if (byId is not null)
            return byId;

        return root.FindFirst(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
    }

    private static AutomationElement? FindOtpConfirmButton(AutomationElement root)
    {
        var buttons = root.FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));

        for (var i = 0; i < buttons.Count; i++)
        {
            var name = GetAccessibleName(buttons[i]);
            if (name.Equals("OK", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("確定", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("確認", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("确定", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("提交", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("OK", StringComparison.OrdinalIgnoreCase))
                return buttons[i];
        }

        return null;
    }

    private static string GetButtonDiagnostics(AutomationElement root)
    {
        try
        {
            var buttons = root.FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
            var descriptions = new List<string>();

            for (var i = 0; i < buttons.Count && descriptions.Count < 16; i++)
            {
                var button = buttons[i];
                var name = GetAccessibleName(button);
                var rect = button.Current.BoundingRectangle;
                descriptions.Add($"{(string.IsNullOrWhiteSpace(name) ? "(unnamed)" : name)} [{rect.Left:0},{rect.Top:0},{rect.Width:0}x{rect.Height:0}]");
            }

            return descriptions.Count == 0 ? "No accessible buttons" : string.Join("; ", descriptions);
        }
        catch (Exception ex)
        {
            return $"Failed to read button information: {ex.Message}";
        }
    }

    private static async Task<IntPtr> WaitForMainWindowAsync(
        Process process, TimeSpan timeout, IProgress<string>? status, CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        var lastStatus = string.Empty;

        while (DateTimeOffset.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                process.Refresh();
                if (process.HasExited)
                    return IntPtr.Zero;

                // IMPORTANT: XIVLauncher first shows a separate, small
                // "XIVLauncher Update" window while checking/downloading updates.
                // Process.MainWindowHandle can point at that window. Never treat
                // it as the login form. Wait until the real 845x376 main window
                // exists and exposes the login control.
                var windows = GetTopLevelWindows(process.Id);
                var updateCheckVisible = false;
                var mainWindowSeen = false;

                foreach (var handle in windows)
                {
                    var bounds = GetWindowBounds(handle);
                    if (bounds.IsEmpty)
                        continue;

                    string title;
                    try
                    {
                        title = AutomationElement.FromHandle(handle).Current.Name ?? string.Empty;
                    }
                    catch
                    {
                        continue;
                    }

                    if (title.Contains("XIVLauncher Update", StringComparison.OrdinalIgnoreCase) ||
                        title.Contains("Checking for updates", StringComparison.OrdinalIgnoreCase) ||
                        title.Contains("正在檢查更新", StringComparison.OrdinalIgnoreCase) ||
                        title.Contains("正在检查更新", StringComparison.OrdinalIgnoreCase))
                    {
                        updateCheckVisible = true;
                        continue;
                    }

                    // The XL update dialog is about 269x170; the real login
                    // window is much larger. Also reject any other small dialogs.
                    if (bounds.Width < 500 || bounds.Height < 300)
                        continue;

                    if (!string.IsNullOrWhiteSpace(title) &&
                        !title.Contains("XIVLauncher", StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (title.Contains("Update", StringComparison.OrdinalIgnoreCase))
                        continue;

                    mainWindowSeen = true;

                    try
                    {
                        var root = AutomationElement.FromHandle(handle);
                        var loginButton = FindLoginButton(root);
                        if (loginButton is not null && loginButton.Current.IsEnabled)
                            return handle;
                    }
                    catch
                    {
                        // WPF controls can be temporarily unavailable while XL initializes.
                    }
                }

                var nextStatus = updateCheckVisible
                    ? "XIVLauncher is checking for or installing updates. Login will continue automatically when it is done..."
                    : mainWindowSeen
                        ? "The XIVLauncher main window is visible. Waiting for the account field and Login button to load..."
                        : "Waiting for XIVLauncher to finish starting and checking for updates...";

                if (!string.Equals(lastStatus, nextStatus, StringComparison.Ordinal))
                {
                    status?.Report(nextStatus);
                    lastStatus = nextStatus;
                }
            }
            catch
            {
                // Keep waiting through transient WPF/COM errors during startup.
            }

            await Task.Delay(TimeSpan.FromMilliseconds(400), cancellationToken);
        }

        return IntPtr.Zero;
    }

    private static IntPtr FindOtpWindow(int processId)
    {
        foreach (var handle in GetTopLevelWindows(processId))
        {
            try
            {
                var element = AutomationElement.FromHandle(handle);
                var title = element.Current.Name ?? string.Empty;
                if (IsOtpWindowTitle(title))
                    return handle;
            }
            catch
            {
                // Ignore windows that close while enumerating.
            }
        }

        return IntPtr.Zero;
    }

    private static async Task<IntPtr> WaitForOtpWindowAsync(
        int processId, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var handle = FindOtpWindow(processId);
            if (handle != IntPtr.Zero)
                return handle;

            await Task.Delay(250, cancellationToken);
        }

        return IntPtr.Zero;
    }

    private static bool IsOtpWindowTitle(string title) =>
        title.Contains("OTP", StringComparison.OrdinalIgnoreCase) ||
        title.Contains("One-Time", StringComparison.OrdinalIgnoreCase) ||
        title.Contains("一次性", StringComparison.OrdinalIgnoreCase) ||
        title.Contains("驗證碼", StringComparison.OrdinalIgnoreCase);

    private static IReadOnlyList<IntPtr> GetTopLevelWindows(int processId)
    {
        var handles = new List<IntPtr>();
        EnumWindows((handle, lParam) =>
        {
            GetWindowThreadProcessId(handle, out var ownerProcessId);
            if (ownerProcessId == (uint)processId && IsWindowVisible(handle))
                handles.Add(handle);
            return true;
        }, IntPtr.Zero);
        return handles;
    }

    private static Rect GetWindowBounds(IntPtr handle)
    {
        return GetWindowRect(handle, out var rect)
            ? new Rect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top)
            : Rect.Empty;
    }

    private static void SendEnterKey()
    {
        keybd_event(0x0D, 0, 0, UIntPtr.Zero);
        keybd_event(0x0D, 0, 2, UIntPtr.Zero);
    }

    private const uint MouseLeftDown = 0x0002;
    private const uint MouseLeftUp = 0x0004;

    private delegate bool EnumWindowsCallback(IntPtr handle, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsCallback callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr handle);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr handle, out NativeRect rect);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr handle);

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extraInfo);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte virtualKey, byte scanCode, uint flags, UIntPtr extraInfo);
}

public sealed record LoginAutomationResult(
    bool LoginFlowStarted,
    bool OtpSubmitted,
    bool RequiresManualAction,
    string Message);
