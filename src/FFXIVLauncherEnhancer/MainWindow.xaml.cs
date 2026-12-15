using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using FFXIVLauncherEnhancer.Models;
using FFXIVLauncherEnhancer.Services;

namespace FFXIVLauncherEnhancer;

public partial class MainWindow : Window
{
    private readonly LauncherLocator _launcherLocator = new();
    private readonly LauncherStarter _launcherStarter = new();
    private readonly LauncherLoginService _loginService = new();
    private readonly XivLauncherSettingsReader _launcherSettingsReader = new();
    private readonly SettingsStore _settingsStore = new();
    private readonly UpdateService _updateService = new();
    private readonly XivLauncherAccountService _accountService = new();
    private readonly OtpSecretStore _otpSecretStore = new();
    private readonly ObservableCollection<XivLauncherAccount> _accounts = [];
    private readonly DispatcherTimer _otpTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    private AppSettings _settings;
    private LauncherCandidate? _selectedCandidate;
    private XivLauncherAccount? _selectedAccount;
    private bool _isSyncingAccounts;

    public MainWindow()
    {
        InitializeComponent();

        _settings = _settingsStore.Load();
        AccountsListBox.ItemsSource = _accounts;

        Loaded += MainWindow_Loaded;
        Closing += (_, _) => _accountService.Dispose();
        _accountService.AccountsChanged += (_, _) =>
            Dispatcher.BeginInvoke(new Action(SyncAccountsFromDisk));
        _otpTimer.Tick += (_, _) => RefreshOtpPreview();
        _otpTimer.Start();
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        await DetectLauncherAsync(allowAutoStart: true);
        SyncAccountsFromDisk();
        _accountService.StartWatching();
        _ = CheckForUpdatesInBackgroundAsync();
    }

    private async Task DetectLauncherAsync(bool allowAutoStart)
    {
        DetectButton.IsEnabled = false;
        StatusTextBlock.Text = "正在搜尋 XIVLauncher 安裝位置...";

        LauncherDetectionResult result;
        try
        {
            result = await Task.Run(() => _launcherLocator.Detect(_settings.LauncherExecutablePath));
        }
        catch (Exception ex)
        {
            DetectButton.IsEnabled = true;
            StatusTextBlock.Text = $"偵測時發生錯誤：{ex.Message}";
            return;
        }

        _selectedCandidate = result.BestCandidate;
        UpdateDetectionDisplay();

        if (allowAutoStart && _settings.AutoStartLauncher &&
            _selectedCandidate is { IsRunning: false } candidate)
        {
            try
            {
                var startResult = _launcherStarter.Start(candidate.ExecutablePath);
                StatusTextBlock.Text = startResult.ExistingProcessDetected
                    ? "已送出 XIVLauncher 啟動要求；偵測到既有程序，是否開啟新實例由 XIVLauncher 自身決定。"
                    : "已啟動 XIVLauncher。Enhancer 會保持開啟。";
            }
            catch (Exception ex)
            {
                StatusTextBlock.Text = $"找到 XIVLauncher，但啟動失敗：{ex.Message}";
            }
        }

        DetectButton.IsEnabled = true;
    }

    private void UpdateDetectionDisplay()
    {
        if (_selectedCandidate is null)
        {
            LauncherPathTextBox.Text = string.Empty;
            DetectionSourceTextBlock.Text =
                "尚未找到 XIVLauncher。請確認已安裝，或使用「手動選擇」指定 XIVLauncher.exe。";
            LaunchButton.IsEnabled = false;
            LoginSelectedAccountButton.IsEnabled = false;
            OpenFolderButton.IsEnabled = false;
            StatusTextBlock.Text = "找不到 XIVLauncher。";
            return;
        }

        LauncherPathTextBox.Text = _selectedCandidate.ExecutablePath;
        DetectionSourceTextBlock.Text = $"偵測方式：{_selectedCandidate.Source}";
        LaunchButton.IsEnabled = true;
        LoginSelectedAccountButton.IsEnabled = _selectedAccount is not null;
        OpenFolderButton.IsEnabled = true;

        StatusTextBlock.Text = _selectedCandidate.IsRunning
            ? "已找到 XIVLauncher，目前正在執行。"
            : "已找到 XIVLauncher，可以啟動。";
    }

    private async void DetectButton_Click(object sender, RoutedEventArgs e) =>
        await DetectLauncherAsync(allowAutoStart: false);

    private async void BrowseButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "選擇 XIVLauncher.exe",
            Filter = "XIVLauncher (XIVLauncher.exe)|XIVLauncher.exe|執行檔 (*.exe)|*.exe",
            CheckFileExists = true,
            Multiselect = false,
            FileName = "XIVLauncher.exe"
        };

        if (dialog.ShowDialog(this) != true)
            return;

        _settings.LauncherExecutablePath = dialog.FileName;
        SaveSettings();
        await DetectLauncherAsync(allowAutoStart: false);
    }

    private async void LoginSelectedAccountButton_Click(object sender, RoutedEventArgs e)
    {
        // Capture this launch's account. The user can select another account immediately.
        var account = _selectedAccount;
        var candidate = _selectedCandidate;
        if (account is null || candidate is null)
        {
            MessageBox.Show(this, "請先選擇一個 XIVLauncher 帳號，並確認已找到啟動器。",
                "無法登入", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        string? otpSecret = null;
        if (account.UseOtp)
        {
            otpSecret = _otpSecretStore.ReadSecret(account.Id);
            if (string.IsNullOrWhiteSpace(otpSecret))
            {
                MessageBox.Show(this, "這個帳號已啟用 OTP，但 Enhancer 尚未保存它的 OTP Secret。請先在右側設定密鑰。",
                    "尚未設定 OTP", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }

        var manualPasswordRequired = !account.SavePassword;
        if (manualPasswordRequired)
        {
            var answer = MessageBox.Show(this,
                "XIVLauncher 沒有為這個帳號保存密碼。\n\nEnhancer 不會另外保存或讀取你的密碼。是否仍要開啟指定帳號，讓你手動輸入密碼？",
                "帳號沒有保存密碼", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes)
                return;
        }

        try
        {
            var existingLauncherInstances = _loginService.GetRunningLauncherCount();
            using var process = _loginService.StartSelectedAccount(candidate.ExecutablePath, account);
            StatusTextBlock.Text = manualPasswordRequired
                ? $"已開啟帳號 {account.UserName}。此帳號未保存密碼，請在 XIVLauncher 輸入密碼後登入。"
                : $"已開啟帳號 {account.UserName}，並要求 XIVLauncher 使用已保存的密碼自動登入。";

            if (account.UseOtp && otpSecret is not null)
            {
                // XL uses a fixed localhost OTP port. In multi-instance mode,
                // never risk routing one account's code into another account's window.
                var runningInstances = _loginService.GetRunningLauncherCount();
                if (existingLauncherInstances > 0 || runningInstances > 1)
                {
                    if (_selectedAccount?.Id == account.Id)
                        StatusTextBlock.Text = $"已開啟 {account.UserName}。多開模式：請使用右側 OTP 驗證碼並複製。";
                    return;
                }

                _ = SendOtpInBackgroundAsync(account, otpSecret);
            }
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = $"登入啟動失敗：{ex.Message}";
            MessageBox.Show(this, ex.Message, "無法啟動登入流程",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task SendOtpInBackgroundAsync(XivLauncherAccount account, string secret)
    {
        try
        {
            var progress = new Progress<string>(message =>
            {
                if (_selectedAccount?.Id == account.Id)
                    StatusTextBlock.Text = message;
            });
            var delivered = await _loginService.SendOtpWhenPromptIsReadyAsync(
                secret, TimeSpan.FromMinutes(5), progress);

            if (_selectedAccount?.Id == account.Id)
                StatusTextBlock.Text = delivered
                    ? $"已將 {account.UserName} 的 OTP 傳送至 XIVLauncher。"
                    : $"未能自動傳送 {account.UserName} 的 OTP；請使用右側驗證碼手動輸入。";
        }
        catch (Exception ex)
        {
            if (_selectedAccount?.Id == account.Id)
                StatusTextBlock.Text = $"OTP 傳送失敗：{ex.Message}";
        }
    }

    private void LaunchButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedCandidate is null)
        {
            StatusTextBlock.Text = "尚未找到 XIVLauncher，請先重新偵測或手動選擇。";
            return;
        }

        try
        {
            var result = _launcherStarter.Start(_selectedCandidate.ExecutablePath);
            StatusTextBlock.Text = result.ExistingProcessDetected
                ? "已再次送出 XIVLauncher 啟動要求。若啟動器本身採用單一執行個體，可能會切回既有視窗。"
                : "已送出 XIVLauncher 啟動要求。";
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = $"啟動失敗：{ex.Message}";
            MessageBox.Show(this, ex.Message, "無法啟動 XIVLauncher",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OpenFolderButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedCandidate is null)
            return;

        var directory = Path.GetDirectoryName(_selectedCandidate.ExecutablePath);
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            return;

        Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = $"\"{directory}\"",
            UseShellExecute = true
        });
    }

    private void SyncAccountsButton_Click(object sender, RoutedEventArgs e) =>
        SyncAccountsFromDisk();

    private void SyncAccountsFromDisk()
    {
        try
        {
            var selectedId = _selectedAccount?.Id ?? (AccountsListBox.SelectedItem as XivLauncherAccount)?.Id;
            var loaded = _accountService.LoadAccounts();

            _isSyncingAccounts = true;
            try
            {
                // Reconcile items in place instead of clearing the entire collection.
                // This prevents FileSystemWatcher refreshes from leaving the detail panel
                // bound to a stale account while the list shows a different selection.
                for (var i = _accounts.Count - 1; i >= 0; i--)
                {
                    if (!loaded.Any(x => x.Id == _accounts[i].Id))
                        _accounts.RemoveAt(i);
                }

                foreach (var account in loaded)
                {
                    account.OtpStatus = _otpSecretStore.HasSecret(account.Id)
                        ? "已設定 OTP 密鑰"
                        : account.UseOtp ? "需要設定 OTP 密鑰" : "XIVLauncher 未啟用 OTP";

                    var existingIndex = -1;
                    for (var i = 0; i < _accounts.Count; i++)
                    {
                        if (_accounts[i].Id == account.Id)
                        {
                            existingIndex = i;
                            break;
                        }
                    }

                    if (existingIndex >= 0)
                        _accounts[existingIndex] = account;
                    else
                        _accounts.Add(account);
                }

                if (!string.IsNullOrWhiteSpace(selectedId))
                    AccountsListBox.SelectedItem = _accounts.FirstOrDefault(x => x.Id == selectedId);

                if (AccountsListBox.SelectedItem is XivLauncherAccount selected)
                    _selectedAccount = selected;
                else if (_accounts.Count == 0)
                    ClearSelectedAccount();
                else
                    ClearSelectedAccount();
            }
            finally
            {
                _isSyncingAccounts = false;
            }

            AccountCountTextBlock.Text = $"已同步 {_accounts.Count} 個帳號";
            AccountEmptyTextBlock.Visibility = _accounts.Count == 0
                ? Visibility.Visible : Visibility.Collapsed;

            if (_selectedAccount is not null)
                UpdateSelectedAccountPanel();

            StatusTextBlock.Text = $"已從 XIVLauncher 同步 {_accounts.Count} 個帳號。Enhancer 不會修改 XIVLauncher 的帳號或密碼資料。";
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = $"讀取 XIVLauncher 帳號清單失敗：{ex.Message}";
        }
    }

    private void AccountsListBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_isSyncingAccounts)
            return;

        _selectedAccount = AccountsListBox.SelectedItem as XivLauncherAccount;
        if (_selectedAccount is null)
        {
            ClearSelectedAccount();
            return;
        }

        UpdateSelectedAccountPanel();
    }

    private void UpdateSelectedAccountPanel()
    {
        if (_selectedAccount is null)
            return;

        SelectedAccountTextBlock.Text =
            $"{_selectedAccount.DisplayName}\n帳號：{_selectedAccount.UserName}\n" +
            $"XIVLauncher 密碼保存：{(_selectedAccount.SavePassword ? "是" : "否")}\n" +
            $"XIVLauncher OTP：{(_selectedAccount.UseOtp ? "已啟用" : "未啟用")}\n" +
            $"Steam 服務帳號：{(_selectedAccount.UseSteamServiceAccount ? "是" : "否")}";

        LoginSelectedAccountButton.IsEnabled = _selectedCandidate is not null;
        OtpSecretPasswordBox.Clear();
        SaveOtpButton.IsEnabled = true;
        DeleteOtpButton.IsEnabled = _otpSecretStore.HasSecret(_selectedAccount.Id);
        RefreshOtpPreview();
    }

    private void CopyOtpButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedAccount is null)
            return;

        try
        {
            var secret = _otpSecretStore.ReadSecret(_selectedAccount.Id);
            if (string.IsNullOrWhiteSpace(secret))
                return;

            Clipboard.SetText(TotpGenerator.Generate(secret));
            StatusTextBlock.Text = $"已複製 {_selectedAccount.UserName} 的 OTP 驗證碼。";
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = $"無法複製 OTP：{ex.Message}";
        }
    }

    private void SaveOtpButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedAccount is null)
            return;

        try
        {
            _otpSecretStore.SaveSecret(_selectedAccount.Id, OtpSecretPasswordBox.Password);
            OtpSecretPasswordBox.Clear();
            _selectedAccount.OtpStatus = "已設定 OTP 密鑰";
            AccountsListBox.Items.Refresh();
            DeleteOtpButton.IsEnabled = true;
            RefreshOtpPreview();
            StatusTextBlock.Text = $"已為 {_selectedAccount.UserName} 安全保存 OTP 密鑰。";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "無法保存 OTP 密鑰",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void DeleteOtpButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedAccount is null)
            return;

        var answer = MessageBox.Show(this,
            $"確定要刪除帳號 {_selectedAccount.UserName} 的 OTP 密鑰嗎？",
            "刪除 OTP 密鑰", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
            return;

        try
        {
            _otpSecretStore.DeleteSecret(_selectedAccount.Id);
            _selectedAccount.OtpStatus = _selectedAccount.UseOtp
                ? "需要設定 OTP 密鑰" : "XIVLauncher 未啟用 OTP";
            AccountsListBox.Items.Refresh();
            DeleteOtpButton.IsEnabled = false;
            RefreshOtpPreview();
            StatusTextBlock.Text = "已刪除該帳號的 OTP 密鑰。";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "無法刪除 OTP 密鑰",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ClearSelectedAccount()
    {
        _selectedAccount = null;
        SelectedAccountTextBlock.Text = "請先選擇左側帳號";
        OtpSecretPasswordBox.Clear();
        OtpCodeTextBlock.Text = "------";
        OtpCountdownTextBlock.Text = "尚未設定 OTP";
        OtpCountdownProgressBar.Value = 0;
        CopyOtpButton.IsEnabled = false;
        SaveOtpButton.IsEnabled = false;
        DeleteOtpButton.IsEnabled = false;
        LoginSelectedAccountButton.IsEnabled = false;
    }

    private void RefreshOtpPreview()
    {
        if (_selectedAccount is null)
            return;

        try
        {
            var secret = _otpSecretStore.ReadSecret(_selectedAccount.Id);
            if (string.IsNullOrWhiteSpace(secret))
            {
                OtpCodeTextBlock.Text = "------";
                OtpCountdownTextBlock.Text = "尚未設定 OTP 密鑰";
                OtpCountdownProgressBar.Value = 0;
                CopyOtpButton.IsEnabled = false;
                DeleteOtpButton.IsEnabled = false;
                return;
            }

            OtpCodeTextBlock.Text = TotpGenerator.Generate(secret);
            var remaining = 30 - (DateTimeOffset.UtcNow.ToUnixTimeSeconds() % 30);
            OtpCountdownTextBlock.Text = $"{remaining} 秒後更新";
            OtpCountdownProgressBar.Value = remaining;
            CopyOtpButton.IsEnabled = true;
            DeleteOtpButton.IsEnabled = true;
        }
        catch (Exception ex)
        {
            OtpCodeTextBlock.Text = "錯誤";
            OtpCountdownTextBlock.Text = ex.Message;
            OtpCountdownProgressBar.Value = 0;
            CopyOtpButton.IsEnabled = false;
        }
    }

    private async Task CheckForUpdatesInBackgroundAsync()
    {
        try
        {
            var update = await _updateService.CheckForUpdateAsync();
            if (update.HasUpdate)
            {
                UpdateButton.Content = $"更新至 v{update.LatestVersion}";
                StatusTextBlock.Text = $"發現 Enhancer 新版本 v{update.LatestVersion}，可按「更新至 v{update.LatestVersion}」進行更新。";
            }
        }
        catch
        {
            // Background update checks must never prevent the launcher companion from working.
        }
    }

    private async void UpdateButton_Click(object sender, RoutedEventArgs e)
    {
        UpdateButton.IsEnabled = false;
        var originalContent = UpdateButton.Content?.ToString() ?? "檢查更新";

        try
        {
            StatusTextBlock.Text = "正在檢查 Enhancer 更新...";
            var update = await _updateService.CheckForUpdateAsync();

            if (!update.HasUpdate)
            {
                StatusTextBlock.Text = $"目前已是最新版本（v{update.CurrentVersion}）。";
                MessageBox.Show(this, $"目前版本 v{update.CurrentVersion} 已是最新版本。",
                    "檢查更新", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var answer = MessageBox.Show(
                this,
                $"發現新版本 v{update.LatestVersion}。\n\n目前版本：v{update.CurrentVersion}\n最新版本：v{update.LatestVersion}\n\n要立即下載並安裝更新嗎？",
                "發現新版本",
                MessageBoxButton.YesNo,
                MessageBoxImage.Information);

            if (answer != MessageBoxResult.Yes)
                return;

            StatusTextBlock.Text = "正在下載更新...";
            var progress = new Progress<double>(value =>
                StatusTextBlock.Text = $"正在下載更新... {value:P0}");

            var installerPath = await _updateService.DownloadAndVerifyInstallerAsync(update, progress);
            StatusTextBlock.Text = "下載完成，SHA-256 驗證成功，正在啟動安裝程式...";
            _updateService.StartInstallerAndExit(installerPath);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = $"更新失敗：{ex.Message}";
            MessageBox.Show(this, $"更新失敗，原有版本不受影響。\n\n{ex.Message}",
                "更新失敗", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            UpdateButton.IsEnabled = true;
            UpdateButton.Content = originalContent;
        }
    }

    private void OfficialDownloadButton_Click(object sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = "https://goatcorp.github.io/",
            UseShellExecute = true
        });
    }

    private void AutoStartCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        // Kept for compatibility with older settings files; auto-start is now controlled by saved settings.
    }

    private void SaveSettings()
    {
        try
        {
            _settingsStore.Save(_settings);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = $"無法儲存設定：{ex.Message}";
        }
    }
}
