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

    private static string L(string text) =>
        LocalizationService.Translate(text, LocalizationService.CurrentLanguage);

    private static string F(string template, params object?[] args) =>
        LocalizationService.Format(template, LocalizationService.CurrentLanguage, args);

    private const int MaximumAutomaticOtpLoginAttempts = 3;
    private static readonly TimeSpan OtpAuthenticationResultTimeout = TimeSpan.FromSeconds(30);

    public async Task<LoginAutomationResult> ClickLoginAndHandleOtpAsync(
        Process launchedProcess,
        string? otpSecret,
        LaunchMode launchMode,
        IProgress<string>? status = null,
        CancellationToken cancellationToken = default,
        string? expectedUserName = null)
    {
        if (string.IsNullOrWhiteSpace(otpSecret))
        {
            return await ClickLoginAndHandleOtpOnceAsync(
                launchedProcess, otpSecret, launchMode, status, cancellationToken, expectedUserName);
        }

        var processId = launchedProcess.Id;

        for (var attempt = 1; attempt <= MaximumAutomaticOtpLoginAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // A previous Enhancer run may have left an OTP rejection dialog open.
            // Dismiss it before looking for the login form, otherwise the modal can
            // keep the main window disabled and a second launch request appears inert.
            var previousRejection = await WaitForOtpAuthenticationErrorWindowAsync(
                processId, TimeSpan.FromMilliseconds(350), cancellationToken);
            if (previousRejection != IntPtr.Zero)
            {
                status?.Report(L("A previous sign-in rejection after OTP submission was found. Closing the message and preparing a fresh login attempt..."));
                if (!await DismissOtpAuthenticationErrorWindowAsync(previousRejection, cancellationToken))
                {
                    return new LoginAutomationResult(false, false, true,
                        L("XIVLauncher could not close the previous sign-in error dialog. Close it manually before retrying."));
                }

                await WaitForOtpRetryWindowAsync(cancellationToken);
                status?.Report(L("Waiting for XIVLauncher to restore the Login button before the next OTP attempt..."));
                if (!await WaitForLoginButtonEnabledAsync(
                        processId, expectedUserName, TimeSpan.FromSeconds(45), status, cancellationToken))
                {
                    return new LoginAutomationResult(false, false, true,
                        L("The sign-in error dialog was closed, but XIVLauncher did not restore an enabled Login button. Automatic OTP retry was stopped; return to the launcher and try again."));
                }
            }

            status?.Report(F(
                "Automatic OTP login attempt {0} of {1}...",
                attempt, MaximumAutomaticOtpLoginAttempts));

            var result = await ClickLoginAndHandleOtpOnceAsync(
                launchedProcess, otpSecret, launchMode, status, cancellationToken, expectedUserName);

            // If the OTP dialog stayed open, XIVLauncher did not accept the
            // submitted value (for example, it may be the last successful code).
            // Keep the same dialog open and retry with the next time window.
            if (!result.OtpSubmitted)
            {
                if (result.LoginFlowStarted &&
                    FindOtpWindow(processId) != IntPtr.Zero &&
                    attempt < MaximumAutomaticOtpLoginAttempts)
                {
                    status?.Report(L("XIVLauncher kept the OTP dialog open. Waiting for a fresh code before retrying..."));
                    await WaitForNextOtpPeriodAsync(cancellationToken);
                    continue;
                }

                if (result.LoginFlowStarted &&
                    FindOtpWindow(processId) != IntPtr.Zero &&
                    attempt == MaximumAutomaticOtpLoginAttempts)
                {
                    return new LoginAutomationResult(false, false, true,
                        L("Automatic OTP entry failed after 3 attempts. The OTP dialog is still open; check the authenticator code and try again manually."));
                }

                return result;
            }

            // XIVLauncher closes the OTP dialog before it sends the credentials
            // to Square Enix. When the OAuth sign-in is rejected after OTP submission,
            // XIVLauncher appends OTP clock guidance even when the saved password is
            // wrong. The dialog cannot distinguish those causes, so retry this
            // specific credential-error + OTP-guidance combination with a fresh code.
            var errorWindow = await WaitForOtpAuthenticationErrorWindowAsync(
                processId, OtpAuthenticationResultTimeout, cancellationToken);

            if (errorWindow == IntPtr.Zero)
                return result;

            if (attempt == MaximumAutomaticOtpLoginAttempts)
            {
                return new LoginAutomationResult(false, false, true,
                    L("XIVLauncher rejected the sign-in after 3 OTP attempts. Automatic login was stopped. Check the saved password and authenticator clock, then try again."));
            }

            status?.Report(L("XIVLauncher rejected the sign-in after OTP submission. Retrying with a fresh code..."));
            if (!await DismissOtpAuthenticationErrorWindowAsync(errorWindow, cancellationToken))
            {
                return new LoginAutomationResult(false, false, true,
                    L("XIVLauncher could not close the previous sign-in error dialog. Close it manually before retrying."));
            }

            await WaitForOtpRetryWindowAsync(cancellationToken);
            status?.Report(L("Waiting for XIVLauncher to restore the Login button before the next OTP attempt..."));
            if (!await WaitForLoginButtonEnabledAsync(
                    processId, expectedUserName, TimeSpan.FromSeconds(45), status, cancellationToken))
            {
                return new LoginAutomationResult(false, false, true,
                    L("The sign-in error dialog was closed, but XIVLauncher did not restore an enabled Login button. Automatic OTP retry was stopped; return to the launcher and try again."));
            }
        }

        return new LoginAutomationResult(false, false, true,
            L("Automatic OTP login failed after 3 attempts. Please check your authenticator and try again."));
    }

    private async Task<LoginAutomationResult> ClickLoginAndHandleOtpOnceAsync(
        Process launchedProcess,
        string? otpSecret,
        LaunchMode launchMode,
        IProgress<string>? status = null,
        CancellationToken cancellationToken = default,
        string? expectedUserName = null)
    {
        var processId = launchedProcess.Id;

        // A previous OTP submission can leave the modal open when XIVLauncher
        // rejects the value locally (for example, a duplicate successful code).
        // Check for it before waiting for the main window, which is disabled
        // while the modal dialog is open.
        if (!string.IsNullOrWhiteSpace(otpSecret))
        {
            var alreadyOpenOtp = FindOtpWindow(processId);
            if (alreadyOpenOtp != IntPtr.Zero)
            {
                if (!IsExpectedAccountSelectedForProcess(processId, expectedUserName, out var actualUserName))
                {
                    return new LoginAutomationResult(false, false, true,
                        F("The open XIVLauncher window is set to account \"{0}\", not the selected account \"{1}\". No login action was taken.",
                            actualUserName ?? "(unknown)", expectedUserName ?? "(unknown)"));
                }

                status?.Report(L("XIVLauncher is requesting OTP verification. Filling in the code..."));
                return await FillOtpAsync(alreadyOpenOtp, otpSecret, cancellationToken);
            }
        }

        status?.Report(L("Waiting for the XIVLauncher window launched by this session..."));
        var mainWindow = await WaitForMainWindowAsync(
            launchedProcess, TimeSpan.FromSeconds(LoginWindowTimeoutSeconds), status, cancellationToken);

        if (mainWindow == IntPtr.Zero)
        {
            return new LoginAutomationResult(false, false, true,
                L("XIVLauncher did not finish its update check and display an interactive login form within 5 minutes. Check for update errors or confirmation dialogs. Enhancer did not click any unidentified buttons."));
        }

        // The OTP prompt may have appeared while the main window was loading.
        if (!string.IsNullOrWhiteSpace(otpSecret))
        {
            var preOpenedOtp = FindOtpWindow(processId);
            if (preOpenedOtp != IntPtr.Zero)
            {
                if (!IsExpectedAccountSelectedForProcess(processId, expectedUserName, out var actualUserName))
                {
                    return new LoginAutomationResult(false, false, true,
                        F("The open XIVLauncher window is set to account \"{0}\", not the selected account \"{1}\". No login action was taken.",
                            actualUserName ?? "(unknown)", expectedUserName ?? "(unknown)"));
                }

                status?.Report(L("XIVLauncher is requesting OTP verification. Filling in the code..."));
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
                F("Unable to read XIVLauncher window controls: {0}", ex.Message));
        }

        if (!IsExpectedAccountSelected(root, expectedUserName, out var displayedUserName))
        {
            return new LoginAutomationResult(false, false, true,
                F("The open XIVLauncher window is set to account \"{0}\", not the selected account \"{1}\". No login action was taken.",
                    displayedUserName ?? "(unknown)", expectedUserName ?? "(unknown)"));
        }

        status?.Report(L("Locating the XIVLauncher Login button..."));
        var loginButton = FindLoginButton(root);

        if (loginButton is null)
        {
            var diagnostic = GetButtonDiagnostics(root);
            return new LoginAutomationResult(false, false, true,
                F("No Login button could be safely identified, so Enhancer did not click anything. Buttons detected by UI Automation: {0}", diagnostic));
        }

        status?.Report(launchMode == LaunchMode.Normal
            ? L("Login button located. Submitting login in Normal mode...")
            : L("Opening the native XIVLauncher launch-mode menu..."));

        var clicked = false;
        if (launchMode == LaunchMode.Normal)
        {
            clicked = ActivateControl(loginButton, mainWindow, VirtualKeyEnter);
        }
        else
        {
            var optionsButton = FindLoginOptionsButton(root, loginButton);
            if (optionsButton is null || !ActivateControl(optionsButton, mainWindow, VirtualKeySpace))
            {
                return new LoginAutomationResult(false, false, true,
                    L("The Login button was found, but the native launch-mode menu could not be opened. Enhancer did not fall back to Normal mode, to avoid loading Dalamud unexpectedly."));
            }

            status?.Report(F("Selecting \"{0}\"...", L(launchMode.ToDisplayName())));
            var menuItem = await WaitForLaunchModeMenuItemAsync(
                processId, root, launchMode, TimeSpan.FromSeconds(12), cancellationToken);

            if (menuItem is null)
            {
                var menuDiagnostics = GetLaunchModeMenuDiagnostics(processId, root);
                return new LoginAutomationResult(false, false, true,
                    F("XIVLauncher opened the launch-mode menu, but the option \"{0}\" was not found. Login was stopped to avoid launching in the wrong mode. Accessible menu entries: {1}", L(launchMode.ToDisplayName()), menuDiagnostics));
            }

            clicked = ActivateControl(menuItem, mainWindow, VirtualKeyEnter);
        }

        if (!clicked)
        {
            return new LoginAutomationResult(false, false, true,
                L("The launch control was located, but Windows could not activate it. Make sure Enhancer and XIVLauncher are running at the same privilege level, then try again."));
        }

        if (string.IsNullOrWhiteSpace(otpSecret))
        {
            return new LoginAutomationResult(true, false, false,
                L("Login was submitted automatically. If OTP is enabled for this account, enter the current code manually when the verification prompt appears in XIVLauncher."));
        }

        status?.Report(L("Login submitted. Waiting for this account's OTP dialog..."));
        var otpWindow = await WaitForOtpWindowAsync(
            processId, TimeSpan.FromSeconds(OtpDialogTimeoutSeconds), cancellationToken);

        if (otpWindow == IntPtr.Zero)
        {
            return new LoginAutomationResult(true, false, true,
                L("Login was submitted automatically, but no OTP dialog appeared. UID Cache may have skipped verification, or XIVLauncher may still be processing the login. Check the launcher window."));
        }

        status?.Report(L("OTP dialog found. Entering the verification code..."));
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
        CancellationToken cancellationToken = default,
        string? expectedUserName = null)
    {
        if (launchMode == LaunchMode.Normal)
            return true;

        status?.Report(L("Preparing the manual login launch mode in XIVLauncher..."));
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

        if (!IsExpectedAccountSelected(root, expectedUserName, out _))
            return false;

        var loginButton = FindLoginButton(root);
        if (loginButton is null)
            return false;

        var optionsButton = FindLoginOptionsButton(root, loginButton);
        if (optionsButton is null || !ActivateControl(optionsButton, mainWindow, VirtualKeySpace))
            return false;

        status?.Report(F("Setting the launch mode to \"{0}\"...", L(launchMode.ToDisplayName())));
        var menuItem = await WaitForLaunchModeMenuItemAsync(
            launchedProcess.Id, root, launchMode, TimeSpan.FromSeconds(12), cancellationToken);

        if (menuItem is null || !ActivateControl(menuItem, mainWindow, VirtualKeyEnter))
            return false;

        status?.Report(F("Selected \"{0}\". Enter your password, then click Login.", L(launchMode.ToDisplayName())));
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
        // The upstream XIVLauncher XAML names this control LaunchOptionsPopupBox.
        // Prefer that stable automation ID over the old nearest-rectangle guess.
        var named = root.FindFirst(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.AutomationIdProperty, "LaunchOptionsPopupBox"));
        if (named is not null && IsUsable(named))
            return named;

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
                if (rect.IsEmpty || rect.Width < 14 || rect.Width > 70 ||
                    rect.Height < 16 || rect.Height > 70)
                    continue;

                var verticalDistance = Math.Abs(
                    (rect.Top + rect.Height / 2) - (loginRect.Top + loginRect.Height / 2));
                var horizontalGap = rect.Left - loginRect.Right;

                if (verticalDistance > 14 || horizontalGap < -2 || horizontalGap > 34)
                    continue;

                var score = verticalDistance + Math.Abs(horizontalGap - 6);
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

    private static string GetLaunchModeMenuDiagnostics(int processId, AutomationElement mainRoot)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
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
            try
            {
                var items = root.FindAll(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem));
                for (var i = 0; i < items.Count; i++)
                {
                    var name = items[i].Current.Name;
                    if (!string.IsNullOrWhiteSpace(name))
                        names.Add(name.Trim());
                }

                var texts = root.FindAll(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text));
                for (var i = 0; i < texts.Count; i++)
                {
                    var name = texts[i].Current.Name;
                    if (!string.IsNullOrWhiteSpace(name) && name.Length <= 100)
                        names.Add(name.Trim());
                }
            }
            catch
            {
                // Keep diagnostics from any other accessible popup roots.
            }
        }

        return names.Count == 0
            ? "No accessible menu labels were exposed"
            : string.Join(" | ", names.Take(20));
    }

    private static bool IsLaunchModeMenuLabel(string name, LaunchMode mode)
    {
        if (string.IsNullOrWhiteSpace(name))
            return false;

        var normalized = name.Trim().ToLowerInvariant();
        var compact = new string(normalized.Where(char.IsLetterOrDigit).ToArray());

        return mode switch
        {
            LaunchMode.WithoutDalamud =>
                normalized.Contains("停用 dalamud", StringComparison.OrdinalIgnoreCase) ||
                normalized.Contains("停用dalamud", StringComparison.OrdinalIgnoreCase) ||
                normalized.Contains("不載入 dalamud", StringComparison.OrdinalIgnoreCase) ||
                normalized.Contains("不載入dalamud", StringComparison.OrdinalIgnoreCase) ||
                normalized.Contains("不使用 dalamud", StringComparison.OrdinalIgnoreCase) ||
                normalized.Contains("不使用dalamud", StringComparison.OrdinalIgnoreCase) ||
                compact.Contains("disabledalamud", StringComparison.Ordinal) ||
                compact.Contains("withoutdalamud", StringComparison.Ordinal) ||
                compact.Contains("startwithoutdalamud", StringComparison.Ordinal) ||
                compact.Contains("startwodalamud", StringComparison.Ordinal) ||
                compact.Contains("wodalamud", StringComparison.Ordinal) ||
                compact.Contains("ohnedalamud", StringComparison.Ordinal) ||
                compact.Contains("sansdalamud", StringComparison.Ordinal) ||
                compact.Contains("dalamudnashi", StringComparison.Ordinal) ||
                compact.Contains("dalamudwounzai", StringComparison.Ordinal) ||
                compact.Contains("dalamudを無効", StringComparison.Ordinal) ||
                compact.Contains("dalamudを使わない", StringComparison.Ordinal) ||
                compact.Contains("dalamudなし", StringComparison.Ordinal),
            LaunchMode.WithoutAllPlugins =>
                normalized.Contains("停用所有外掛程式", StringComparison.OrdinalIgnoreCase) ||
                normalized.Contains("停用所有插件", StringComparison.OrdinalIgnoreCase) ||
                normalized.Contains("不載入任何插件", StringComparison.OrdinalIgnoreCase) ||
                normalized.Contains("不載入任何外掛", StringComparison.OrdinalIgnoreCase) ||
                compact.Contains("withoutallplugins", StringComparison.Ordinal) ||
                compact.Contains("withoutplugins", StringComparison.Ordinal) ||
                compact.Contains("startwithoutplugins", StringComparison.Ordinal) ||
                compact.Contains("startwoanyplugins", StringComparison.Ordinal) ||
                compact.Contains("startwithoutanyplugins", StringComparison.Ordinal) ||
                compact.Contains("startwoplugins", StringComparison.Ordinal) ||
                compact.Contains("launchwithoutplugins", StringComparison.Ordinal) ||
                compact.Contains("startwithoutthirdpartyplugins", StringComparison.Ordinal) ||
                compact.Contains("noplugins", StringComparison.Ordinal) ||
                compact.Contains("disableallplugins", StringComparison.Ordinal) ||
                compact.Contains("sansplugin", StringComparison.Ordinal) ||
                compact.Contains("ohneplugins", StringComparison.Ordinal),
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

    private const byte VirtualKeyEnter = 0x0D;
    private const byte VirtualKeySpace = 0x20;
    private const uint KeyUp = 0x0002;

    /// <summary>
    /// Activates a control without moving or clicking the physical mouse.
    /// Prefer UI Automation patterns; fall back to keyboard focus and a key press.
    /// </summary>
    private static bool ActivateControl(
        AutomationElement element,
        IntPtr ownerWindow,
        byte fallbackKey = VirtualKeyEnter)
    {
        try
        {
            SetForegroundWindow(ownerWindow);
            Thread.Sleep(60);
        }
        catch
        {
            // UI Automation can still succeed even if foreground activation is denied.
        }

        foreach (var target in EnumerateActivationTargets(element))
        {
            if (TryActivateWithAutomationPattern(target))
                return true;
        }

        // No Invoke/Expand/Toggle pattern was exposed. Focus the control (or one
        // of its keyboard-focusable descendants) and use its native keyboard action.
        foreach (var target in EnumerateActivationTargets(element))
        {
            try
            {
                if (!target.Current.IsEnabled || target.Current.IsOffscreen)
                    continue;

                target.SetFocus();
                Thread.Sleep(45);
                SendKeyPress(fallbackKey);
                return true;
            }
            catch
            {
                // Parent automation peers are not always focusable; try descendants.
            }
        }

        return false;
    }

    private static IEnumerable<AutomationElement> EnumerateActivationTargets(AutomationElement root)
    {
        yield return root;

        AutomationElementCollection descendants;
        try
        {
            descendants = root.FindAll(TreeScope.Descendants,
                System.Windows.Automation.Condition.TrueCondition);
        }
        catch
        {
            yield break;
        }

        for (var i = 0; i < descendants.Count; i++)
        {
            AutomationElement? child = null;
            try
            {
                child = descendants[i];
                if (!child.Current.IsEnabled || child.Current.IsOffscreen)
                    child = null;
            }
            catch
            {
                // Ignore stale automation nodes.
            }

            if (child is not null)
                yield return child;
        }
    }

    private static bool TryActivateWithAutomationPattern(AutomationElement element)
    {
        try
        {
            if (!element.Current.IsEnabled || element.Current.IsOffscreen)
                return false;

            if (element.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var expandObject))
            {
                var expand = (ExpandCollapsePattern)expandObject;
                if (expand.Current.ExpandCollapseState == ExpandCollapseState.Collapsed)
                    expand.Expand();

                if (expand.Current.ExpandCollapseState == ExpandCollapseState.Expanded)
                    return true;
            }

            if (element.TryGetCurrentPattern(InvokePattern.Pattern, out var invokeObject))
            {
                ((InvokePattern)invokeObject).Invoke();
                return true;
            }

            if (element.TryGetCurrentPattern(TogglePattern.Pattern, out var toggleObject))
            {
                var toggle = (TogglePattern)toggleObject;
                if (toggle.Current.ToggleState != ToggleState.On)
                    toggle.Toggle();

                return true;
            }

            if (element.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var selectionObject))
            {
                ((SelectionItemPattern)selectionObject).Select();
                SendKeyPress(VirtualKeyEnter);
                return true;
            }

        }
        catch
        {
            // Pattern providers can disappear during popup transitions; try keyboard.
        }

        return false;
    }

    private static void SendKeyPress(byte virtualKey)
    {
        keybd_event(virtualKey, 0, 0, UIntPtr.Zero);
        keybd_event(virtualKey, 0, KeyUp, UIntPtr.Zero);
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
                    L("The OTP window was found, but its input field could not be identified."));

            var remainingMilliseconds =
                30_000 - (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() % 30_000);
            if (remainingMilliseconds <= 3_500)
            {
                await Task.Delay(
                    TimeSpan.FromMilliseconds(remainingMilliseconds + 500),
                    cancellationToken);
            }

            // Generate as late as possible so the code has enough validity time
            // left for UI Automation and the launcher's confirmation animation.
            var code = TotpGenerator.Generate(secret);
            var valuePattern = (ValuePattern)otpTextBox.GetCurrentPattern(ValuePattern.Pattern);
            valuePattern.SetValue(code);

            var okButton = FindOtpConfirmButton(otpRoot);
            if (okButton is not null && ActivateControl(okButton, otpWindow, VirtualKeyEnter))
            {
                // The dialog should hide immediately when XIVLauncher accepts the
                // six-digit value. If it remains visible, do not report success:
                // its prompt may have rejected or ignored the current code.
            }
            else
            {
                SetForegroundWindow(otpWindow);
                otpTextBox.SetFocus();
                SendKeyPress(VirtualKeyEnter);
            }

            var dialogClosed = await WaitForWindowToCloseAsync(
                otpWindow, TimeSpan.FromSeconds(2), cancellationToken);

            if (!dialogClosed)
            {
                return new LoginAutomationResult(true, false, true,
                    L("XIVLauncher kept the OTP dialog open after submission. A fresh code will be tried."));
            }

            return new LoginAutomationResult(true, true, false,
                L("OTP was entered and submitted automatically. Waiting for XIVLauncher to verify the login."));
        }
        catch (Exception ex)
        {
            return new LoginAutomationResult(true, false, true,
                F("Automatic OTP entry failed: {0}", ex.Message));
        }
    }

    private static async Task<bool> WaitForWindowToCloseAsync(
        IntPtr window, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsWindowVisible(window))
                return true;

            await Task.Delay(100, cancellationToken);
        }

        return !IsWindowVisible(window);
    }

    private static async Task<IntPtr> WaitForOtpAuthenticationErrorWindowAsync(
        int processId, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            foreach (var handle in GetTopLevelWindows(processId))
            {
                try
                {
                    var bounds = GetWindowBounds(handle);
                    if (bounds.IsEmpty || (bounds.Width >= 750 && bounds.Height >= 300))
                        continue;

                    var root = AutomationElement.FromHandle(handle);
                    var title = root.Current.Name ?? string.Empty;
                    if (IsOtpWindowTitle(title))
                        continue;

                    if (IsOtpAuthenticationRejection(GetAccessibleTextSegments(root)))
                        return handle;
                }
                catch
                {
                    // Ignore transient windows that close while being inspected.
                }
            }

            await Task.Delay(250, cancellationToken);
        }

        return IntPtr.Zero;
    }

    private static IReadOnlyList<string> GetAccessibleTextSegments(AutomationElement root)
    {
        var segments = new List<string>();

        try
        {
            var title = root.Current.Name;
            if (!string.IsNullOrWhiteSpace(title))
            {
                segments.AddRange(title.Split(
                    new[] { '\r', '\n' },
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            }
        }
        catch
        {
            // The window may be closing.
        }

        try
        {
            var descendants = root.FindAll(
                TreeScope.Descendants,
                System.Windows.Automation.Condition.TrueCondition);

            for (var i = 0; i < descendants.Count && segments.Count < 100; i++)
            {
                try
                {
                    var name = descendants[i].Current.Name;
                    if (!string.IsNullOrWhiteSpace(name) && name.Length <= 2_000)
                    {
                        segments.AddRange(name.Split(
                            new[] { '\r', '\n' },
                            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
                    }
                }
                catch
                {
                    // Ignore inaccessible automation peers.
                }
            }
        }
        catch
        {
            // Keep any window title already collected.
        }

        return segments;
    }

    private static bool IsOtpAuthenticationRejection(IReadOnlyList<string> segments) =>
        OtpAuthenticationRejectionDetector.IsRetryableOAuthRejection(segments);

    private static async Task<bool> DismissOtpAuthenticationErrorWindowAsync(
        IntPtr errorWindow, CancellationToken cancellationToken)
    {
        if (!IsWindowVisible(errorWindow))
            return true;

        var activated = false;
        try
        {
            var root = AutomationElement.FromHandle(errorWindow);
            var okButton = FindOtpConfirmButton(root);
            if (okButton is not null)
                activated = ActivateControl(okButton, errorWindow, VirtualKeyEnter);
        }
        catch
        {
            // Fall back to the dialog's default action.
        }

        // An InvokePattern returning successfully only means the click was
        // dispatched. Verify that the modal really closed before attempting
        // another sign-in; otherwise the launcher remains disabled behind it.
        if (activated &&
            await WaitForWindowToCloseAsync(
                errorWindow, TimeSpan.FromSeconds(3), cancellationToken))
            return true;

        try
        {
            SetForegroundWindow(errorWindow);
            SendKeyPress(VirtualKeyEnter);
        }
        catch
        {
            // The window may have been destroyed between inspection and input.
        }

        return await WaitForWindowToCloseAsync(
            errorWindow, TimeSpan.FromSeconds(5), cancellationToken);
    }

    private static async Task<bool> WaitForLoginButtonEnabledAsync(
        int processId,
        string? expectedUserName,
        TimeSpan timeout,
        IProgress<string>? status,
        CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        var statusReported = false;

        while (DateTimeOffset.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            foreach (var handle in GetTopLevelWindows(processId))
            {
                try
                {
                    var bounds = GetWindowBounds(handle);
                    if (bounds.IsEmpty || bounds.Width < 500 || bounds.Height < 300)
                        continue;

                    var root = AutomationElement.FromHandle(handle);
                    if (!IsExpectedAccountSelected(root, expectedUserName, out _))
                        return false;

                    var loginButton = FindLoginButton(root);
                    if (loginButton is null || !loginButton.Current.IsEnabled)
                        continue;

                    SetForegroundWindow(handle);
                    return true;
                }
                catch
                {
                    // WPF controls may be temporarily unavailable during the
                    // transition back from XIVLauncher's modal error dialog.
                }
            }

            if (!statusReported)
            {
                status?.Report(L("Waiting for XIVLauncher to restore the Login button before the next OTP attempt..."));
                statusReported = true;
            }

            await Task.Delay(350, cancellationToken);
        }

        return false;
    }

    private static async Task WaitForNextOtpPeriodAsync(CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var nextBoundary = ((now / 30_000) + 1) * 30_000;
        var delayMilliseconds = nextBoundary - now + 500;
        await Task.Delay(TimeSpan.FromMilliseconds(delayMilliseconds), cancellationToken);
    }

    private static bool IsExpectedAccountSelectedForProcess(
        int processId, string? expectedUserName, out string? actualUserName)
    {
        actualUserName = null;
        if (string.IsNullOrWhiteSpace(expectedUserName))
            return true;

        foreach (var handle in GetTopLevelWindows(processId))
        {
            try
            {
                var bounds = GetWindowBounds(handle);
                if (bounds.IsEmpty || bounds.Width < 500 || bounds.Height < 300)
                    continue;

                var root = AutomationElement.FromHandle(handle);
                return IsExpectedAccountSelected(root, expectedUserName, out actualUserName);
            }
            catch
            {
                // A window may close or be replaced while it is inspected.
            }
        }

        // No main window has been exposed yet. The normal window wait will provide
        // another opportunity to validate the account before clicking Login.
        return true;
    }

    private static bool IsExpectedAccountSelected(
        AutomationElement root, string? expectedUserName, out string? actualUserName)
    {
        actualUserName = null;
        if (string.IsNullOrWhiteSpace(expectedUserName))
            return true;

        try
        {
            // This is the actual AutomationId used by XIVLauncher's LoginUsername
            // TextBox (x:Name in the upstream MainWindow.xaml).
            var usernameField = root.FindFirst(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.AutomationIdProperty, "LoginUsername"));
            if (usernameField is null)
                return true;

            if (usernameField.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern) &&
                pattern is ValuePattern valuePattern)
            {
                actualUserName = valuePattern.Current.Value?.Trim();
                if (string.IsNullOrWhiteSpace(actualUserName))
                    return true;

                return string.Equals(
                    actualUserName, expectedUserName.Trim(),
                    StringComparison.OrdinalIgnoreCase);
            }
        }
        catch
        {
            // Customized launcher builds may not expose ValuePattern.
        }

        return true;
    }

    private static async Task WaitForOtpRetryWindowAsync(CancellationToken cancellationToken)
    {
        // XIVLauncher asks users to wait 30 seconds after a rejected sign-in.
        // Also align the next submission just after a TOTP boundary so the retry
        // never reuses the code that was just rejected.
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var minimumRetryTime = now + 30_000;
        var nextBoundary = ((now / 30_000) + 1) * 30_000;
        while (nextBoundary < minimumRetryTime)
            nextBoundary += 30_000;

        await Task.Delay(
            TimeSpan.FromMilliseconds(nextBoundary - now + 500),
            cancellationToken);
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
                    ? L("XIVLauncher is checking for or installing updates. Login will continue automatically when it is done...")
                    : mainWindowSeen
                        ? L("The XIVLauncher main window is visible. Waiting for the account field and Login button to load...")
                        : L("Waiting for XIVLauncher to finish starting and checking for updates...");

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
    private static extern void keybd_event(byte virtualKey, byte scanCode, uint flags, UIntPtr extraInfo);
}

public sealed record LoginAutomationResult(
    bool LoginFlowStarted,
    bool OtpSubmitted,
    bool RequiresManualAction,
    string Message);
