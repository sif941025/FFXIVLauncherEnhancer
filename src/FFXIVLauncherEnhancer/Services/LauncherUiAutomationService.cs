using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// Controls only the exact XIVLauncher process started by this login request.
/// This avoids sending OTP to the wrong instance through XL's shared localhost port.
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
        var mainWindow = await WaitForMainWindowAsync(
            launchedProcess, TimeSpan.FromSeconds(LoginWindowTimeoutSeconds), cancellationToken);

        if (mainWindow == IntPtr.Zero)
        {
            return new LoginAutomationResult(
                false, false,
                "新啟動的 XIVLauncher 沒有建立獨立視窗。可能是啟動器把第二次啟動要求轉交給既有視窗；為避免操作錯誤帳號，Enhancer 沒有代替你按登入。");
        }

        AutomationElement root;
        try
        {
            root = AutomationElement.FromHandle(mainWindow);
        }
        catch (Exception ex)
        {
            return new LoginAutomationResult(false, false,
                $"無法檢查新啟動器視窗：{ex.Message}");
        }

        var loginButton = FindLoginButton(root);
        if (loginButton is null)
        {
            var names = GetButtonNames(root);
            return new LoginAutomationResult(false, false,
                $"已開啟 XIVLauncher，但找不到可確認的登入按鈕。畫面上的按鈕：{names}");
        }

        status?.Report("已確認指定帳號與登入視窗，正在自動按下登入...");
        try
        {
            if (!loginButton.Current.IsEnabled)
                return new LoginAutomationResult(false, false,
                    "XIVLauncher 的登入按鈕目前不可用，可能仍在載入或登入流程已開始。");

            loginButton.GetCurrentPattern(InvokePattern.Pattern);
            ((InvokePattern)loginButton.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        }
        catch (Exception ex)
        {
            return new LoginAutomationResult(false, false,
                $"已找到登入按鈕，但 Windows 無法觸發它：{ex.Message}");
        }

        if (string.IsNullOrWhiteSpace(otpSecret))
        {
            status?.Report("已自動按下 XIVLauncher 登入。");
            return new LoginAutomationResult(true, false,
                "已自動按下登入；此帳號不需要由 Enhancer 填入 OTP。");
        }

        status?.Report("已按下登入，正在等待這個啟動器自己的 OTP 視窗...");
        var otpWindow = await WaitForOtpWindowAsync(
            launchedProcess.Id, TimeSpan.FromSeconds(OtpDialogTimeoutSeconds), cancellationToken);

        if (otpWindow == IntPtr.Zero)
        {
            status?.Report("沒有出現 OTP 視窗；可能是 XIVLauncher UID Cache 已略過 OTP，或登入流程尚未到達驗證步驟。");
            return new LoginAutomationResult(true, false,
                "已按下登入，但沒有出現 OTP 輸入視窗。可能是 UID Cache 已略過 OTP，或登入仍在處理中。");
        }

        try
        {
            var otpRoot = AutomationElement.FromHandle(otpWindow);
            var otpTextBox = FindOtpTextBox(otpRoot);
            if (otpTextBox is null)
                return new LoginAutomationResult(true, false,
                    "已找到 OTP 視窗，但無法辨識輸入欄位；請使用 Enhancer 顯示的驗證碼手動輸入。");

            var valuePattern = (ValuePattern)otpTextBox.GetCurrentPattern(ValuePattern.Pattern);
            var code = TotpGenerator.Generate(otpSecret);

            // Avoid submitting a code that is about to expire.
            var remaining = 30 - (DateTimeOffset.UtcNow.ToUnixTimeSeconds() % 30);
            if (remaining <= 3)
            {
                await Task.Delay(TimeSpan.FromSeconds(remaining + 1), cancellationToken);
                code = TotpGenerator.Generate(otpSecret);
            }

            valuePattern.SetValue(code);
            status?.Report("已填入 OTP，正在提交驗證碼...");

            var okButton = FindOtpConfirmButton(otpRoot);
            if (okButton is not null)
            {
                ((InvokePattern)okButton.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            }
            else
            {
                // Fallback only inside this specific OTP dialog owned by the launched process.
                SetForegroundWindow(otpWindow);
                otpTextBox.SetFocus();
                SendEnterKey();
            }

            return new LoginAutomationResult(true, true,
                "已自動按下登入，並將此帳號的 OTP 填入同一個 XIVLauncher 視窗。");
        }
        catch (Exception ex)
        {
            return new LoginAutomationResult(true, false,
                $"登入按鈕已按下，但自動填入 OTP 失敗：{ex.Message}");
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

    private static async Task<IntPtr> WaitForOtpWindowAsync(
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
                    var element = AutomationElement.FromHandle(handle);
                    var title = element.Current.Name ?? string.Empty;
                    if (title.Contains("OTP", StringComparison.OrdinalIgnoreCase) ||
                        title.Contains("One-Time", StringComparison.OrdinalIgnoreCase) ||
                        title.Contains("一次性", StringComparison.OrdinalIgnoreCase) ||
                        title.Contains("驗證碼", StringComparison.OrdinalIgnoreCase))
                    {
                        return handle;
                    }
                }
                catch
                {
                    // Ignore windows that close while enumerating.
                }
            }

            await Task.Delay(250, cancellationToken);
        }

        return IntPtr.Zero;
    }

    private static AutomationElement? FindLoginButton(AutomationElement root)
    {
        var buttons = root.FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));

        AutomationElement? fallback = null;
        for (var i = 0; i < buttons.Count; i++)
        {
            var button = buttons[i];
            var name = button.Current.Name ?? string.Empty;
            if (name.Contains("登入", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("登錄", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Login", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Log in", StringComparison.OrdinalIgnoreCase))
                return button;

            // Some translated launcher builds expose an empty Automation Name.
            if (string.IsNullOrWhiteSpace(name) && fallback is null && button.Current.IsEnabled)
                fallback = button;
        }

        return fallback;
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

    private static string GetButtonNames(AutomationElement root)
    {
        try
        {
            var buttons = root.FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
            var names = new List<string>();
            for (var i = 0; i < buttons.Count; i++)
            {
                var name = buttons[i].Current.Name;
                if (!string.IsNullOrWhiteSpace(name))
                    names.Add(name);
            }

            return names.Count == 0 ? "無法讀取" : string.Join("、", names.Take(12));
        }
        catch
        {
            return "無法讀取";
        }
    }

    private static IReadOnlyList<IntPtr> GetTopLevelWindows(int processId)
    {
        var handles = new List<IntPtr>();
        EnumWindows((handle, _) =>
        {
            _ = GetWindowThreadProcessId(handle, out var ownerProcessId);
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
    bool LoginButtonClicked,
    bool OtpSubmitted,
    string Message);
