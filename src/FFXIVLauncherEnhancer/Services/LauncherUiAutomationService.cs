using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// Controls only the exact XIVLauncher process started by this login request.
/// This safely handles multiple launcher windows without using XL's shared localhost OTP port.
/// </summary>
public sealed class LauncherUiAutomationService
{
    private const int LoginWindowTimeoutSeconds = 45;
    private const int OtpDialogTimeoutSeconds = 25;

    public async Task<LoginAutomationResult> ClickLoginAndHandleOtpAsync(
        Process launchedProcess,
        string? otpSecret,
        IProgress<string>? status = null,
        CancellationToken cancellationToken = default)
    {
        var processId = launchedProcess.Id;
        var mainWindow = await WaitForMainWindowAsync(
            launchedProcess, TimeSpan.FromSeconds(LoginWindowTimeoutSeconds), cancellationToken);

        if (mainWindow == IntPtr.Zero)
        {
            return new LoginAutomationResult(
                false, false, true,
                "新啟動的 XIVLauncher 沒有建立獨立視窗。可能是啟動器把第二次啟動要求轉交給既有視窗；為避免操作錯誤帳號，Enhancer 沒有代替你按登入。");
        }

        // --autologin may already have opened the OTP dialog before we inspect
        // the main window. Check this process first to avoid clicking twice.
        if (!string.IsNullOrWhiteSpace(otpSecret))
        {
            var existingOtpWindow = FindOtpWindow(processId);
            if (existingOtpWindow != IntPtr.Zero)
            {
                status?.Report("偵測到這個 XIVLauncher 視窗已進入 OTP 驗證，正在填入驗證碼...");
                return await FillOtpAsync(existingOtpWindow, otpSecret, cancellationToken);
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
                $"無法檢查新啟動器視窗：{ex.Message}");
        }

        var loginButton = FindLoginButton(root);
        var loginButtonClicked = false;

        if (loginButton is not null && loginButton.Current.IsEnabled)
        {
            status?.Report("已確認指定帳號與登入視窗，正在自動按下登入...");
            try
            {
                ((InvokePattern)loginButton.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                loginButtonClicked = true;
            }
            catch (Exception ex)
            {
                return new LoginAutomationResult(false, false, true,
                    $"已找到登入按鈕，但 Windows 無法觸發它：{ex.Message}");
            }
        }
        else
        {
            // With --autologin, XL can already be processing the login while
            // the main window is disabled or its login button is unavailable.
            status?.Report("登入按鈕目前不可用，正在確認 XIVLauncher 是否已自行開始登入...");
        }

        if (string.IsNullOrWhiteSpace(otpSecret))
        {
            return loginButtonClicked
                ? new LoginAutomationResult(true, false, false, "已自動按下 XIVLauncher 登入。")
                : new LoginAutomationResult(true, false, false,
                    "XIVLauncher 沒有顯示可按的登入按鈕；可能已由原生自動登入參數開始處理。請確認啟動器是否正在登入。");
        }

        status?.Report("正在等待這個啟動器自己的 OTP 對話框...");
        var otpWindow = await WaitForOtpWindowAsync(
            processId, TimeSpan.FromSeconds(OtpDialogTimeoutSeconds), cancellationToken);

        if (otpWindow != IntPtr.Zero)
            return await FillOtpAsync(otpWindow, otpSecret, cancellationToken);

        if (!loginButtonClicked)
        {
            return new LoginAutomationResult(true, false, false,
                "XIVLauncher 沒有顯示可按的登入按鈕，也沒有出現 OTP 視窗。它可能已自行開始登入或 UID Cache 已略過 OTP；請查看啟動器目前狀態。");
        }

        return new LoginAutomationResult(true, false, true,
            "已自動按下登入，但在等待時間內沒有出現 OTP 視窗。可能是 UID Cache 略過驗證，也可能登入流程尚未到達 OTP 步驟。請確認 XIVLauncher 畫面。");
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
                    "已找到 OTP 視窗，但無法辨識輸入欄位；請使用 Enhancer 顯示的驗證碼手動輸入。");

            var valuePattern = (ValuePattern)otpTextBox.GetCurrentPattern(ValuePattern.Pattern);
            var code = TotpGenerator.Generate(secret);

            // Avoid submitting a code that is about to expire.
            var remaining = 30 - (DateTimeOffset.UtcNow.ToUnixTimeSeconds() % 30);
            if (remaining <= 3)
            {
                await Task.Delay(TimeSpan.FromSeconds(remaining + 1), cancellationToken);
                code = TotpGenerator.Generate(secret);
            }

            valuePattern.SetValue(code);

            var okButton = FindOtpConfirmButton(otpRoot);
            if (okButton is not null)
            {
                ((InvokePattern)okButton.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            }
            else
            {
                // Fallback is restricted to the OTP dialog owned by the launched process.
                SetForegroundWindow(otpWindow);
                otpTextBox.SetFocus();
                SendEnterKey();
            }

            return new LoginAutomationResult(true, true, false,
                "已將此帳號的 OTP 填入並提交至對應的 XIVLauncher 視窗。");
        }
        catch (Exception ex)
        {
            return new LoginAutomationResult(true, false, true,
                $"登入流程已開始，但自動填入 OTP 失敗：{ex.Message}");
        }
    }

    private static async Task<IntPtr> WaitForMainWindowAsync(
        Process process, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                process.Refresh();
                if (process.HasExited)
                    return IntPtr.Zero;

                var handle = process.MainWindowHandle;
                if (handle != IntPtr.Zero && IsWindowVisible(handle))
                    return handle;
            }
            catch
            {
                return IntPtr.Zero;
            }

            await Task.Delay(250, cancellationToken);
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

    private static AutomationElement? FindLoginButton(AutomationElement root)
    {
        var buttons = root.FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));

        for (var i = 0; i < buttons.Count; i++)
        {
            var button = buttons[i];
            var name = button.Current.Name ?? string.Empty;
            if (name.Contains("登入", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("登錄", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Login", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Log in", StringComparison.OrdinalIgnoreCase))
                return button;
        }

        return null;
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
            var name = buttons[i].Current.Name ?? string.Empty;
            if (name.Equals("OK", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("確定", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("確認", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("确定", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("提交", StringComparison.OrdinalIgnoreCase))
                return buttons[i];
        }

        return null;
    }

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

    private static void SendEnterKey()
    {
        keybd_event(0x0D, 0, 0, UIntPtr.Zero);
        keybd_event(0x0D, 0, 2, UIntPtr.Zero);
    }

    private delegate bool EnumWindowsCallback(IntPtr handle, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsCallback callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr handle);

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
