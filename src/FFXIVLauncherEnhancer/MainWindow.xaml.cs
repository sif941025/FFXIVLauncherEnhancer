using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using FFXIVLauncherEnhancer.Models;
using FFXIVLauncherEnhancer.Services;

namespace FFXIVLauncherEnhancer;

public partial class MainWindow : Window
{
    private readonly LauncherLocator _launcherLocator = new();
    private readonly XivLauncherInstallerService _xivLauncherInstallerService = new();
    private bool _isXivLauncherInstallFlowRunning;
    private readonly LauncherLoginService _loginService = new();
    private readonly LauncherUiAutomationService _launcherUiAutomationService = new();
    private readonly SettingsStore _settingsStore = new();
    private readonly UpdateService _updateService = new();
    private readonly AppDataBackupService _channelBackupService = new();
    private readonly XivLauncherAccountService _accountService = new();
    private readonly OtpSecretStore _otpSecretStore = new();
    private readonly GameSessionTracker _sessionTracker = new();
    private readonly LauncherWindowRetirementManager _launcherWindowRetirementManager = new();
    private readonly DalamudProfileService _dalamudProfileService = new();
    private readonly DalamudInjectionService _dalamudInjectionService = new();
    private readonly ObservableCollection<XivLauncherAccount> _accounts = [];

    private readonly DispatcherTimer _otpTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _sessionTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DispatcherTimer _restartConfirmTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    private readonly HashSet<string> _pendingTrackingAccounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (int ProcessId, DateTime StartUtc, string ExecutablePath)> _pendingLaunchProcesses = new(StringComparer.OrdinalIgnoreCase);
    private AppSettings _settings;
    private LauncherCandidate? _selectedCandidate;
    private XivLauncherAccount? _selectedAccount;
    private bool _isSyncingAccounts;
    private bool _isUpdatingProfileSelection;
    private bool _isInitializingLaunchMode = true;
    private string? _pendingRestartAccountId;
    private LaunchMode _pendingRestartMode;
    private DateTime _restartConfirmExpiresUtc;

    public MainWindow()
    {
        InitializeComponent();
        WindowIconHelper.TryApply(this);

        Title = AppBuildChannel.DisplayName;
        BetaUpdateButton.Visibility = AppBuildChannel.IsBeta ? Visibility.Visible : Visibility.Collapsed;

        _settings = _settingsStore.Load();
        _settings.Language = LocalizationService.Normalize(_settings.Language);
        LocalizationService.Apply(this, _settings.Language);
        LaunchModeComboBox.SelectedValue = _settings.LaunchMode.ToString();
        _isInitializingLaunchMode = false;
        AccountsListBox.ItemsSource = _accounts;

        _settings.CustomQuickLinks ??= [];
        _settings.BuiltInQuickLinks ??= QuickLinkSetting.CreateBuiltInDefaults();
        if (EnsureBuiltInQuickLinks())
            SaveSettings();
        _dalamudProfileService.NormalizeSettings(_settings);
        RefreshCustomQuickLinks();
        RefreshDalamudProfileSelector();

        Loaded += MainWindow_Loaded;
        Closing += (_, _) =>
        {
            _otpTimer.Stop();
            _sessionTimer.Stop();
            _restartConfirmTimer.Stop();
            _launcherWindowRetirementManager.Dispose();
            _accountService.Dispose();
        };

        _accountService.AccountsChanged += (_, _) =>
            Dispatcher.BeginInvoke(new Action(SyncAccountsFromDisk));

        _otpTimer.Tick += (_, _) => RefreshOtpPreview();
        _sessionTimer.Tick += (_, _) => RefreshAccountSessionStatuses();
        _restartConfirmTimer.Tick += UpdateRestartConfirmationCountdown;

        _otpTimer.Start();
        _sessionTimer.Start();
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        // Start the network request immediately while local launcher detection runs.
        // The prompt itself is shown after startup detection has finished to avoid
        // competing modal dialogs if XIVLauncher needs user attention.
        var startupUpdateCheck = CheckForUpdatesInBackgroundAsync();

        await DetectLauncherAsync();
        SyncAccountsFromDisk();
        _accountService.StartWatching();
        RefreshAccountSessionStatuses();

        var startupUpdate = await startupUpdateCheck;
        if (startupUpdate is not null)
            await ShowUpdatePromptAsync(this, startupUpdate);
    }

    private async Task DetectLauncherAsync()
    {
        StatusTextBlock.Text = "Searching for the XIVLauncher installation...";

        try
        {
            var result = await Task.Run(() =>
                _launcherLocator.Detect(_settings.LauncherExecutablePath));

            _selectedCandidate = result.BestCandidate;
            if (_selectedCandidate is null)
            {
                LoginSelectedAccountButton.IsEnabled = false;
                StatusTextBlock.Text = "XIVLauncher was not found. Asking whether to install the official version...";
                _selectedCandidate = await OfferAndInstallXivLauncherAsync(this);

                if (_selectedCandidate is null)
                {
                    StatusTextBlock.Text = "XIVLauncher is not installed or could not be found. You can detect it again in Settings later.";
                    return;
                }
            }

            _settings.LauncherExecutablePath = _selectedCandidate.ExecutablePath;
            SaveSettings();
            LoginSelectedAccountButton.IsEnabled = _selectedAccount is not null;
            StatusTextBlock.Text = $"XIVLauncher found: {_selectedCandidate.ExecutablePath}";
        }
        catch (Exception ex)
        {
            _selectedCandidate = null;
            LoginSelectedAccountButton.IsEnabled = false;
            StatusTextBlock.Text = $"Failed to detect XIVLauncher: {ex.Message}";
        }
    }

    private async Task<LauncherCandidate?> OfferAndInstallXivLauncherAsync(Window owner)
    {
        if (_isXivLauncherInstallFlowRunning)
            return null;

        var answer = MessageBox.Show(
            owner,
            "XIVLauncher was not found on this computer, or the previously selected executable no longer exists.\n\n" +
            "FFXIV Launcher Enhancer requires the official XIVLauncher.\n" +
            "Would you like to download and install the latest stable release from the official goatcorp GitHub releases?",
            "XIVLauncher Required",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (answer != MessageBoxResult.Yes)
            return null;

        _isXivLauncherInstallFlowRunning = true;
        LoginSelectedAccountButton.IsEnabled = false;

        string? releasePageUrl = null;
        try
        {
            StatusTextBlock.Text = "Connecting to the official goatcorp GitHub to find the latest stable release...";
            var release = await _xivLauncherInstallerService.GetLatestStableInstallerAsync();
            releasePageUrl = release.ReleasePageUrl;

            var installAnswer = MessageBox.Show(
                owner,
                $"Official XIVLauncher found {release.Version}。\n\n" +
                $"Installer: XIVLauncher-win-Setup.exe\n" +
                $"大小：約 {XivLauncherInstallerService.FormatSize(release.InstallerSize)}\n" +
                "Source: goatcorp/FFXIVQuickLauncher GitHub Releases\n\n" +
                "Selecting Yes downloads the installer and verifies its SHA-256 against the value published by GitHub. The official setup wizard will then open; installation is not silent.",
                $"安裝 XIVLauncher {release.Version}",
                MessageBoxButton.YesNo,
                MessageBoxImage.Information);

            if (installAnswer != MessageBoxResult.Yes)
            {
                StatusTextBlock.Text = "XIVLauncher installation cancelled.";
                return null;
            }

            var progress = new Progress<double>(value =>
                StatusTextBlock.Text = $"Downloading XIVLauncher {release.Version}... {value:P0}");

            var installerPath = await _xivLauncherInstallerService.DownloadAndVerifyAsync(release, progress);
            StatusTextBlock.Text = "The XIVLauncher installer passed SHA-256 verification. Opening the official setup wizard...";

            using (var setupProcess = _xivLauncherInstallerService.StartVisibleInstaller(installerPath))
            {
                await setupProcess.WaitForExitAsync();
            }

            StatusTextBlock.Text = "The setup wizard has closed. Detecting XIVLauncher again...";
            for (var attempt = 0; attempt < 20; attempt++)
            {
                await Task.Delay(750);
                var detected = await Task.Run(() =>
                    _launcherLocator.Detect(_settings.LauncherExecutablePath));

                if (detected.BestCandidate is not null)
                {
                    _settings.LauncherExecutablePath = detected.BestCandidate.ExecutablePath;
                    SaveSettings();
                    StatusTextBlock.Text = $"XIVLauncher detected successfully: {detected.BestCandidate.ExecutablePath}";
                    return detected.BestCandidate;
                }
            }

            MessageBox.Show(
                owner,
                "The official installer has closed, but Enhancer still cannot find XIVLauncher.exe.\n\n" +
                "Make sure setup completed, or select XIVLauncher.exe manually in Settings.",
                "XIVLauncher Not Detected",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);

            return null;
        }
        catch (Exception ex)
        {
            var openRelease = MessageBox.Show(
                owner,
                $"Unable to download or install XIVLauncher automatically.\n\n{ex.Message}\n\n" +
                "Would you like to open the official GitHub releases page and download it manually?",
                "XIVLauncher Installation Failed",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (openRelease == MessageBoxResult.Yes)
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = releasePageUrl ?? "https://github.com/goatcorp/FFXIVQuickLauncher/releases",
                    UseShellExecute = true
                });
            }

            StatusTextBlock.Text = "XIVLauncher installation was not completed.";
            return null;
        }
        finally
        {
            _isXivLauncherInstallFlowRunning = false;
        }
    }

    private async void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        await OpenSettingsAsync(focusQuickLinks: false);
    }

    private async void BetaUpdateButton_Click(object sender, RoutedEventArgs e)
    {
        if (!AppBuildChannel.IsBeta)
            return;

        BetaUpdateButton.IsEnabled = false;
        try
        {
            StatusTextBlock.Text = "Checking for the latest Beta...";
            var update = await _updateService.CheckForUpdateAsync();
            if (!update.HasUpdate)
            {
                StatusTextBlock.Text = $"Beta is up to date ({update.CurrentVersion}）。";
                MessageBox.Show(this,
                    $"Current Beta {update.CurrentVersion} 已是最新版本。",
                    "Beta Update", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            await ShowUpdatePromptAsync(this, update);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = $"Beta Update失敗：{ex.Message}";
            MessageBox.Show(this, $"Beta Update失敗，現有版本不受影響。\n\n{ex.Message}",
                "Beta Update失敗", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            BetaUpdateButton.IsEnabled = true;
        }
    }

    private async void AddQuickLinkButton_Click(object sender, RoutedEventArgs e)
    {
        await OpenSettingsAsync(focusQuickLinks: true);
    }

    private async Task OpenSettingsAsync(bool focusQuickLinks)
    {
        var rollbackBackup = _channelBackupService.GetBackupInfo();
        var window = new LauncherSettingsWindow(
            _settings.LauncherExecutablePath,
            _settings.CloseLauncherAfterGameExit,
            _settings.BuiltInQuickLinks,
            _settings.CustomQuickLinks,
            OfferAndInstallXivLauncherAsync,
            CheckForUpdatesAsync,
            SyncAccountsFromDisk,
            _settings.AutoCheckForUpdates,
            focusQuickLinks,
            InstallBetaAsync,
            RollbackToStableAsync,
            AppBuildChannel.IsBeta,
            _settings.EnableBetaChannel,
            rollbackBackup is not null,
            rollbackBackup?.ToDisplayString(),
            _settings.Language)
        {
            Owner = this
        };

        if (window.ShowDialog() != true)
            return;

        _settings.LauncherExecutablePath = window.SelectedLauncherPath;
        _settings.CloseLauncherAfterGameExit = window.CloseLauncherAfterGameExit;
        _settings.BuiltInQuickLinks = window.BuiltInQuickLinks.Select(x => x.Clone()).ToList();
        _settings.CustomQuickLinks = window.CustomQuickLinks.Select(x => x.Clone()).ToList();
        _settings.AutoCheckForUpdates = window.AutoCheckForUpdates;
        _settings.EnableBetaChannel = window.EnableBetaChannel;
        _settings.Language = window.SelectedLanguage;
        LocalizationService.Apply(this, _settings.Language);
        SaveSettings();
        RefreshCustomQuickLinks();
        ResetRestartConfirmation();

        StatusTextBlock.Text = "Settings saved.";

        await DetectLauncherAsync();
    }

    private async Task InstallBetaAsync(Window owner)
    {
        if (AppBuildChannel.IsBeta)
            return;

        if (!_settings.EnableBetaChannel)
        {
            MessageBox.Show(owner, "Enable the Beta channel before installing Beta.",
                "測試版通道尚未啟用", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (HasRunningGameProcess())
        {
            MessageBox.Show(owner,
                "Close FFXIV completely before creating a backup and installing Beta. Dalamud may be writing plugin data while the game is running.",
                "Unable to Switch to Beta", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var answer = MessageBox.Show(owner,
            "Enhancer will back up the current Stable settings, isolated plugin profiles, and game session records before downloading and installing the latest Beta.\n\nBeta installs in a separate folder and will not overwrite Stable.\n\nContinue?",
            "Enable Beta Channel", MessageBoxButton.YesNo, MessageBoxImage.Information);
        if (answer != MessageBoxResult.Yes)
            return;

        try
        {
            _settings.EnableBetaChannel = true;
            _settingsStore.Save(_settings);

            StatusTextBlock.Text = "Backing up Stable settings and Enhancer-managed data...";
            var backup = _channelBackupService.CreateBackup(_updateService.CurrentVersion.ToString());
            StatusTextBlock.Text = $"Backup complete: {backup.ToDisplayString()}";

            var update = await _updateService.CheckForLatestBetaReleaseAsync();
            if (!update.HasUpdate)
            {
                MessageBox.Show(owner,
                    $"目前 Stable 版本為 v{update.CurrentVersion}，GitHub 尚未提供更新的 Beta 版本。\n\nStable 資料備份已完成，可以稍後再試。",
                    "No Newer Beta Available", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var progress = new Progress<double>(value =>
                StatusTextBlock.Text = $"Downloading Beta v{update.LatestVersion}... {value:P0}");
            var installerPath = await _updateService.DownloadAndVerifyBetaInstallerAsync(update, progress);

            var installAnswer = MessageBox.Show(owner,
                $"測試版 v{update.LatestVersion} 已下載，SHA-256 驗證成功。\n\nStable 備份已保存。安裝程式會將 Beta 安裝到獨立資料夾，原本的正式版會保留。\n\n現在啟動安裝嗎？",
                "Beta Ready to Install", MessageBoxButton.YesNo, MessageBoxImage.Information);
            if (installAnswer == MessageBoxResult.Yes)
            {
                StatusTextBlock.Text = "Starting the Beta installer...";
                _updateService.StartBetaInstallerAndExit(installerPath);
            }
            else
            {
                StatusTextBlock.Text = $"Beta v{update.LatestVersion} 已下載；Stable 備份已保留。";
            }
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = $"安裝測試版失敗：{ex.Message}";
            MessageBox.Show(owner,
                $"Beta Installation Failed，正式版不受影響。\n\n若備份已完成，仍可稍後重新嘗試。\n\n{ex.Message}",
                "Beta Installation Failed", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async Task RollbackToStableAsync(Window owner)
    {
        if (!AppBuildChannel.IsBeta)
            return;

        if (HasRunningGameProcess())
        {
            MessageBox.Show(owner,
                "Close FFXIV completely before rolling back. Plugin profiles may continue changing while the game is running.",
                "Unable to Return to Stable", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var backup = _channelBackupService.GetBackupInfo();
        if (backup is null)
        {
            MessageBox.Show(owner,
                "No valid Stable backup was found or backup verification failed. Rollback was cancelled to prevent data loss.",
                "Unable to Return to Stable", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        var stableExecutable = StableInstallationLocator.FindExecutable();
        if (stableExecutable is null)
        {
            MessageBox.Show(owner,
                "The installed Stable version could not be found. Reinstall Stable before using rollback.\n\n正式版下載頁：https://github.com/sif941025/FFXIVLauncherEnhancer/releases/latest",
                "找不到正式版", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (StableInstallationLocator.IsRunning(stableExecutable))
        {
            MessageBox.Show(owner,
                "偵測到正式版 Enhancer 仍在執行。請先關閉正式版，再執行回退，避免覆寫正在使用的資料。",
                "正式版仍在執行", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var answer = MessageBox.Show(owner,
            $"將使用以下備份還原正式版：\n{backup.ToDisplayString()}\n\nBeta 期間在測試版新增的設定不會合併到 Stable；Beta 專屬資料會保留在獨立資料夾。\n\n要還原備份並啟動正式版嗎？",
            "Confirm Return to Stable", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
            return;

        try
        {
            StatusTextBlock.Text = "Verifying and restoring the Stable backup...";
            _channelBackupService.RestoreStableData();

            Process.Start(new ProcessStartInfo
            {
                FileName = stableExecutable,
                UseShellExecute = true
            });

            StatusTextBlock.Text = "Stable data restored. Launching Stable...";
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = $"Failed to Return to Stable：{ex.Message}";
            MessageBox.Show(owner,
                $"還原失敗，Beta 程式仍可繼續使用。備份檔會保留，方便再次嘗試。\n\n{ex.Message}",
                "Failed to Return to Stable", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static bool HasRunningGameProcess()
    {
        Process[] dx11 = [];
        Process[] legacy = [];
        try
        {
            dx11 = Process.GetProcessesByName("ffxiv_dx11");
            legacy = Process.GetProcessesByName("ffxiv");

            return dx11.Concat(legacy).Any(process =>
            {
                try { return !process.HasExited; }
                catch { return true; }
            });
        }
        catch
        {
            // If process inspection fails, fail closed rather than snapshot files
            // while the game may still be writing into an active Dalamud profile.
            return true;
        }
        finally
        {
            foreach (var process in dx11.Concat(legacy))
                process.Dispose();
        }
    }

    private void LaunchModeComboBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_isInitializingLaunchMode ||
            !Enum.TryParse<LaunchMode>(LaunchModeComboBox.SelectedValue?.ToString(), out var mode))
            return;

        if (_settings.LaunchMode == mode)
            return;

        _settings.LaunchMode = mode;
        SaveSettings();
        ResetRestartConfirmation();
        StatusTextBlock.Text = "已更新遊戲Launch mode: " + mode.ToDisplayName() + "。";
    }

    private LaunchMode GetSelectedLaunchMode() => _settings.LaunchMode;
    private void OtpVisibilityButton_Click(object sender, RoutedEventArgs e)
    {
        var show = OtpSettingsPanel.Visibility != Visibility.Visible;
        SetOtpPanelVisibility(show);
    }

    private void SetOtpPanelVisibility(bool visible)
    {
        OtpSettingsPanel.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        OtpVisibilityButton.Content = visible ? "隱藏 OTP" : "顯示 OTP";
    }

    private bool EnsureBuiltInQuickLinks()
    {
        _settings.BuiltInQuickLinks ??= [];
        var changed = false;

        foreach (var defaultItem in QuickLinkSetting.CreateBuiltInDefaults())
        {
            if (_settings.BuiltInQuickLinks.Any(x => string.Equals(x.Id, defaultItem.Id, StringComparison.Ordinal)))
                continue;

            _settings.BuiltInQuickLinks.Add(defaultItem.Clone());
            changed = true;
        }

        return changed;
    }

    private void RefreshCustomQuickLinks()
    {
        _settings.BuiltInQuickLinks ??= QuickLinkSetting.CreateBuiltInDefaults();
        _settings.CustomQuickLinks ??= [];

        var links = new List<QuickLinkSetting>();
        foreach (var defaultItem in QuickLinkSetting.CreateBuiltInDefaults())
        {
            var configured = _settings.BuiltInQuickLinks.FirstOrDefault(x => x.Id == defaultItem.Id)
                ?? defaultItem;
            if (configured.UrlMode == "Disabled")
                continue;

            var visible = configured.Clone();
            visible.Url = configured.UrlMode == "Custom"
                ? configured.Url
                : configured.DefaultUrl;
            links.Add(visible);
        }

        links.AddRange(_settings.CustomQuickLinks.Select(x => x.Clone()));
        CustomQuickLinksItemsControl.ItemsSource = links;
    }

    private static bool TryGetSafeWebUrl(string? value, out Uri uri)
    {
        if (Uri.TryCreate(value, UriKind.Absolute, out var parsed) &&
            (parsed.Scheme == Uri.UriSchemeHttp || parsed.Scheme == Uri.UriSchemeHttps) &&
            !string.IsNullOrWhiteSpace(parsed.Host) &&
            string.IsNullOrEmpty(parsed.UserInfo))
        {
            uri = parsed;
            return true;
        }

        uri = null!;
        return false;
    }

    private static void OpenExternalUrl(string url)
    {
        if (!TryGetSafeWebUrl(url, out var uri))
            throw new InvalidOperationException("網站網址無效，只允許 http:// 或 https:// 網址。");

        Process.Start(new ProcessStartInfo
        {
            FileName = uri.AbsoluteUri,
            UseShellExecute = true
        });
    }

    private async void CustomQuickLinkButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button button ||
            button.Tag is not QuickLinkSetting link)
            return;

        if (link.Id == "xivlauncher" && link.UrlMode == "Default")
        {
            await OpenXivLauncherAsync();
            return;
        }

        if (!TryGetSafeWebUrl(link.Url, out var uri))
        {
            MessageBox.Show(this, "這個捷徑的網址無效。請到設定檢查網址。",
                "無法開啟網站", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            OpenExternalUrl(uri.AbsoluteUri);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = $"無法開啟網站：{ex.Message}";
        }
    }

    private async Task OpenXivLauncherAsync()
    {
        try
        {
            var candidate = _selectedCandidate;
            if (candidate is null || !File.Exists(candidate.ExecutablePath))
            {
                candidate = await OfferAndInstallXivLauncherAsync(this);
                if (candidate is null)
                    return;

                _selectedCandidate = candidate;
                _settings.LauncherExecutablePath = candidate.ExecutablePath;
                SaveSettings();
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = candidate.ExecutablePath,
                WorkingDirectory = Path.GetDirectoryName(candidate.ExecutablePath) ?? Environment.CurrentDirectory,
                UseShellExecute = false
            };
            startInfo.ArgumentList.Add("--noautologin");

            var launcher = Process.Start(startInfo);
            if (launcher is null)
                throw new InvalidOperationException("Windows Unable to Launch XIVLauncher。");

            launcher.Dispose();
            StatusTextBlock.Text = "Opened XIVLauncher（不登入）。";
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = $"無法開啟 XIVLauncher：{ex.Message}";
            MessageBox.Show(this, ex.Message, "無法開啟 XIVLauncher",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void LoginSelectedAccountButton_Click(object sender, RoutedEventArgs e)
    {
        var account = _selectedAccount;
        var candidate = _selectedCandidate;
        var launchMode = GetSelectedLaunchMode();

        if (account is null || candidate is null)
        {
            MessageBox.Show(this, "Select an account first，並確認已在「設定」指定有效的 XIVLauncher.exe。",
                "Unable to Launch", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // Existing game processes are only closed when they were previously
        // launched and recorded by this Enhancer under this exact account ID.
        var existingSessions = _sessionTracker.GetActiveSessions(account.Id);
        if (existingSessions.Count > 0)
        {
            var confirmationArmed =
                string.Equals(_pendingRestartAccountId, account.Id, StringComparison.OrdinalIgnoreCase) &&
                _pendingRestartMode == launchMode &&
                DateTime.UtcNow <= _restartConfirmExpiresUtc;

            if (!confirmationArmed)
            {
                ArmRestartConfirmation(account, launchMode, existingSessions);
                return;
            }

            ResetRestartConfirmation();

            StatusTextBlock.Text = $"正在關閉 {account.UserName} 先前啟動的 FFXIV 程序...";
            var closed = _sessionTracker.ForceCloseAccountSessions(account.Id);
            var remaining = _sessionTracker.GetActiveSessions(account.Id);

            if (remaining.Count > 0)
            {
                var pids = string.Join(", ", remaining.Select(x => x.GameProcessId));
                MessageBox.Show(this,
                    $"有些遊戲程序無法關閉（PID：{pids}）。為避免同一Account重複啟動，本次不會繼續登入。\n\n請先確認遊戲沒有以系統管理員權限執行，並確認 Enhancer 與遊戲使用相同權限。",
                    "無法關閉舊遊戲", MessageBoxButton.OK, MessageBoxImage.Warning);
                RefreshAccountSessionStatuses();
                return;
            }

            var closedPids = closed.Count == 0
                ? "已確認舊程序已結束"
                : string.Join(", ", closed.Select(x => x.GameProcessId));
            StatusTextBlock.Text = $"已關閉舊遊戲程序（{closedPids}），準備以「{launchMode.ToDisplayName()}」重新啟動...";
            RefreshAccountSessionStatuses();
        }
        else
        {
            ResetRestartConfirmation();
        }

        if (_pendingTrackingAccounts.Contains(account.Id))
        {
            if (_pendingLaunchProcesses.TryGetValue(account.Id, out var pending) &&
                !GameSessionTracker.IsExpectedLauncherProcessRunning(
                    pending.ProcessId, pending.StartUtc, pending.ExecutablePath))
            {
                // The user may close XIVLauncher while OTP is pending. Do not
                // leave this account locked in a phantom "login in progress" state.
                _pendingTrackingAccounts.Remove(account.Id);
                _pendingLaunchProcesses.Remove(account.Id);
                StatusTextBlock.Text = "偵測到先前的 XIVLauncher 已關閉，已解除等待狀態，準備重新啟動...";
                RefreshAccountSessionStatuses();
            }
            else
            {
                StatusTextBlock.Text = $"Account {account.UserName} 的The login process is still in progress，正在等待遊戲程序建立。";
                return;
            }
        }

        await LaunchAccountAsync(account, candidate, launchMode);
    }

    private async Task LaunchAccountAsync(
        XivLauncherAccount account,
        LauncherCandidate candidate,
        LaunchMode launchMode)
    {
        string? otpSecret = null;
        if (account.UseOtp)
        {
            // A saved secret enables automatic OTP entry. Without one, the user
            // can enter the current code directly in XIVLauncher's OTP dialog.
            otpSecret = _otpSecretStore.ReadSecret(account.Id);
        }

        var profileId = _dalamudProfileService.GetAssignedProfileId(_settings, account.Id);
        var usesIsolatedProfile = !string.IsNullOrWhiteSpace(profileId);
        var profile = usesIsolatedProfile
            ? _dalamudProfileService.FindProfile(_settings, profileId)
            : null;

        if (usesIsolatedProfile && profile is null)
        {
            MessageBox.Show(this, "指定的 Dalamud Profile Not Found。請重新選擇Profile。",
                "Profile Not Found", MessageBoxButton.OK, MessageBoxImage.Warning);
            RefreshDalamudProfileSelector();
            return;
        }

        if (usesIsolatedProfile && launchMode != LaunchMode.WithoutDalamud)
        {
            try
            {
                _dalamudInjectionService.ValidatePrerequisites();
                var profilePaths = _dalamudProfileService.ResolvePaths(profileId);
                _dalamudProfileService.EnsureProfileDirectories(profilePaths);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this,
                    "A complete official Dalamud installation could not be found，無法啟用獨立Profile。\n\n" +
                    "請先在 XIVLauncher 使用一般模式成功啟動一次，讓它完成 Dalamud、Runtime 與 Assets 更新。\n\n" +
                    ex.Message,
                    "尚未準備好 Dalamud", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var sameProfileSessions = _sessionTracker.GetActiveSessions()
                .Where(x => string.Equals(x.DalamudProfileId, profileId, StringComparison.Ordinal) &&
                            !string.Equals(x.AccountId, account.Id, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (sameProfileSessions.Count > 0)
            {
                var details = string.Join("、", sameProfileSessions.Select(x =>
                    x.AccountName + "（PID " + x.GameProcessId + "）"));
                var answer = MessageBox.Show(this,
                    "另一個遊戲程序目前也正在使用「" + profile!.Name + "」。\n\n" +
                    details + "\n\n" +
                    "同一Profile的插件設定與 VFS 會由多個遊戲程序共用，可能發生同時寫入或設定互相覆蓋。\n\n仍要繼續使用同一Profile嗎？若要完全隔離，請先複製一份Profile。",
                    "Profile In Use", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (answer != MessageBoxResult.Yes)
                    return;
            }
        }

        var manualPasswordRequired = !account.SavePassword;
        if (manualPasswordRequired)
        {
            var manualMessage =
                "XIVLauncher 沒有為這個Account保存密碼。\n\n" +
                "Enhancer 不會另外保存或讀取你的密碼。是否仍要開啟指定Account，讓你手動輸入密碼？";

            if (usesIsolatedProfile && launchMode != LaunchMode.WithoutDalamud)
            {
                manualMessage += "\n\n此Account使用獨立Profile「" + profile!.Name + "」。" +
                                 "請在 XIVLauncher 登入按鈕旁的選單手動選擇「停用 Dalamud」再登入；" +
                                 "遊戲程序建立後，Enhancer 才會載入這份獨立Profile，避免先載入共用設定。";
            }

            var answer = MessageBox.Show(this, manualMessage,
                "No Saved Password", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes)
                return;
        }

        // For an isolated profile, XIVLauncher starts the game without its
        // shared Dalamud first. Enhancer then injects the selected profile into
        // this exact tracked FFXIV PID using the official Injector already installed by XL.
        var launcherUiMode = usesIsolatedProfile && launchMode != LaunchMode.WithoutDalamud
            ? LaunchMode.WithoutDalamud
            : launchMode;

        LoginSelectedAccountButton.IsEnabled = false;
        try
        {
            using var launcherProcess = _loginService.StartSelectedAccount(candidate.ExecutablePath, account);
            var launcherProcessId = launcherProcess.Id;
            var launcherStartUtc = launcherProcess.StartTime.ToUniversalTime();

            _pendingTrackingAccounts.Add(account.Id);
            _pendingLaunchProcesses[account.Id] = (launcherProcessId, launcherStartUtc, candidate.ExecutablePath);

            if (manualPasswordRequired)
            {
                if (launcherUiMode != LaunchMode.Normal)
                {
                    var prepareProgress = new Progress<string>(message =>
                    {
                        if (_selectedAccount?.Id == account.Id)
                            StatusTextBlock.Text = message;
                    });

                    var prepared = await _launcherUiAutomationService.SelectLaunchModeAsync(
                        launcherProcess, launcherUiMode, prepareProgress);

                    if (!prepared)
                    {
                        _pendingTrackingAccounts.Remove(account.Id);
                        _pendingLaunchProcesses.Remove(account.Id);
                        RefreshAccountSessionStatuses();
                        MessageBox.Show(this,
                            "Enhancer 無法安全選擇 XIVLauncher 的「" + launcherUiMode.ToDisplayName() + "」模式。\n\n" +
                            "為避免先載入共用 Dalamud，再重複注入獨立Profile，這次不會開始追蹤或注入。\n\n" +
                            "請在 XIVLauncher 按下登入前，手動從登入按鈕旁的選單選擇正確模式。",
                            "Unable to Prepare Launch Mode", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                }

                StatusTextBlock.Text = usesIsolatedProfile
                    ? "Opened " + account.UserName + "，並預先選擇「停用 Dalamud」。請輸入密碼後登入；遊戲啟動後 Enhancer 會載入「" + profile!.Name + "」。"
                    : "Opened " + account.UserName + "，並已準備「" + launcherUiMode.ToDisplayName() + "」。請在 XIVLauncher 手動輸入密碼並登入。";

                StartGameSessionTracking(
                    account, launchMode, launcherProcessId, launcherStartUtc,
                    candidate.ExecutablePath, profileId);
                return;
            }

            StatusTextBlock.Text = usesIsolatedProfile
                ? "Launching " + account.UserName + "，準備套用獨立插件環境「" + profile!.Name + "」..."
                : "Launching " + account.UserName + "，Launch mode: " + launchMode.ToDisplayName() + "...";

            var progress = new Progress<string>(message =>
            {
                if (_selectedAccount?.Id == account.Id)
                    StatusTextBlock.Text = message;
            });

            var result = await _launcherUiAutomationService.ClickLoginAndHandleOtpAsync(
                launcherProcess, otpSecret, launcherUiMode, progress);

            if (_selectedAccount?.Id == account.Id)
                StatusTextBlock.Text = result.Message;

            if (result.LoginFlowStarted)
            {
                StartGameSessionTracking(
                    account, launchMode, launcherProcessId, launcherStartUtc,
                    candidate.ExecutablePath, profileId);
            }
            else
            {
                _pendingTrackingAccounts.Remove(account.Id);
                _pendingLaunchProcesses.Remove(account.Id);
                RefreshAccountSessionStatuses();
            }

            if (!result.LoginFlowStarted || result.RequiresManualAction)
            {
                MessageBox.Show(this, result.Message, "登入流程需要確認",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            _pendingTrackingAccounts.Remove(account.Id);
            _pendingLaunchProcesses.Remove(account.Id);
            StatusTextBlock.Text = "啟動失敗：" + ex.Message;
            MessageBox.Show(this, ex.Message, "無法Launch Game",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            LoginSelectedAccountButton.IsEnabled =
                _selectedAccount is not null && _selectedCandidate is not null;
        }
    }

    private void StartGameSessionTracking(
        XivLauncherAccount account,
        LaunchMode launchMode,
        int launcherProcessId,
        DateTime launcherStartUtc,
        string launcherExecutablePath,
        string? dalamudProfileId)
    {
        _ = TrackGameSessionAsync(
            account, launchMode, launcherProcessId, launcherStartUtc,
            launcherExecutablePath, dalamudProfileId);
    }

    private async Task TrackGameSessionAsync(
        XivLauncherAccount account,
        LaunchMode launchMode,
        int launcherProcessId,
        DateTime launcherStartUtc,
        string launcherExecutablePath,
        string? dalamudProfileId)
    {
        try
        {
            var progress = new Progress<string>(message =>
            {
                if (_selectedAccount?.Id == account.Id)
                    StatusTextBlock.Text = message;
            });

            var tracked = await _sessionTracker.WaitForAndTrackAsync(
                launcherProcessId,
                launcherStartUtc,
                launcherExecutablePath,
                account.Id,
                account.UserName,
                launchMode,
                dalamudProfileId,
                TimeSpan.FromMinutes(15),
                progress);

            if (tracked.Count > 0)
            {
                var pids = string.Join(", ", tracked.Select(x => x.GameProcessId));

                if (!string.IsNullOrWhiteSpace(dalamudProfileId) &&
                    launchMode != LaunchMode.WithoutDalamud)
                {
                    var profile = _dalamudProfileService.FindProfile(_settings, dalamudProfileId);
                    var profilePaths = _dalamudProfileService.ResolvePaths(dalamudProfileId);
                    _dalamudProfileService.EnsureProfileDirectories(profilePaths);

                    foreach (var session in tracked)
                    {
                        if (!GameSessionTracker.IsGameSessionRunning(session))
                            continue;

                        try
                        {
                            await _dalamudInjectionService.InjectIntoSessionAsync(
                                session,
                                profilePaths,
                                noPlugins: launchMode == LaunchMode.WithoutAllPlugins,
                                progress: progress);
                        }
                        catch (Exception injectionError)
                        {
                            var profileName = profile?.Name ?? dalamudProfileId;
                            var message =
                                "遊戲已啟動，但獨立 Dalamud Profile「" + profileName +
                                "」載入失敗。\n\n" + injectionError.Message +
                                "\n\n遊戲不會被自動關閉；請先確認遊戲內沒有載入共用 Dalamud，再檢查該Profile的 logs 資料夾。";

                            await Dispatcher.InvokeAsync(() =>
                            {
                                if (_selectedAccount?.Id == account.Id)
                                    StatusTextBlock.Text = "獨立 Dalamud 載入失敗：" + injectionError.Message;

                                var errorDialog = new SelectableErrorDialog(
                                    "獨立插件環境載入失敗",
                                    $"Account：{account.UserName}　Profile：{profileName}　遊戲 PID：{session.GameProcessId}",
                                    message)
                                {
                                    Owner = this
                                };
                                errorDialog.ShowDialog();
                            });
                        }
                    }
                }

                if (_selectedAccount?.Id == account.Id)
                {
                    var profileLabel = string.IsNullOrWhiteSpace(dalamudProfileId)
                        ? "共用設定"
                        : (_dalamudProfileService.FindProfile(_settings, dalamudProfileId)?.Name ?? "獨立Profile");
                    StatusTextBlock.Text =
                        "已記錄 " + account.UserName + " 的 FFXIV 遊戲程序（PID：" + pids +
                        "；插件環境：" + profileLabel + "；模式：" + launchMode.ToDisplayName() + "）。";
                }
            }
            else if (_selectedAccount?.Id == account.Id)
            {
                StatusTextBlock.Text =
                    "已啟動 " + account.UserName +
                    " 的 XIVLauncher，但 15 分鐘內未能從該啟動器程序樹辨識 FFXIV.exe；為避免綁錯Account，沒有建立程序紀錄。";
            }
        }
        catch (Exception ex)
        {
            if (_selectedAccount?.Id == account.Id)
                StatusTextBlock.Text = "記錄 FFXIV 程序失敗：" + ex.Message;
        }
        finally
        {
            await Dispatcher.InvokeAsync(() =>
            {
                _pendingTrackingAccounts.Remove(account.Id);
                _pendingLaunchProcesses.Remove(account.Id);
                RefreshAccountSessionStatuses();
            });
        }
    }

    private void ArmRestartConfirmation(
        XivLauncherAccount account,
        LaunchMode launchMode,
        IReadOnlyList<TrackedGameSession> sessions)
    {
        _pendingRestartAccountId = account.Id;
        _pendingRestartMode = launchMode;
        _restartConfirmExpiresUtc = DateTime.UtcNow.AddSeconds(8);
        _restartConfirmTimer.Start();

        LoginSelectedAccountButton.Content = "Force Close & Relaunch（8 秒）";
        LoginSelectedAccountButton.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x8B, 0x45, 0x55));
        LoginSelectedAccountButton.BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xC0, 0x6A, 0x7A));
        var details = string.Join("、", sessions.Select(x =>
            $"PID {x.GameProcessId}／{x.LaunchMode.ToDisplayName()}"));

        RestartPromptTextBlock.Text =
            $"⚠ 已偵測到此Account啟動的 FFXIV：{details}。若要強制關閉以上遊戲程序，並以「{launchMode.ToDisplayName()}」重新啟動，請在 8 秒內再次按下此按鈕。強制結束可能造成尚未儲存的遊戲進度遺失；其他Account的遊戲不會受到影響。";
        RestartPromptTextBlock.Visibility = Visibility.Visible;
        StatusTextBlock.Text = "需要再次按下啟動按鈕，才會關閉此Account原本的遊戲程序。";
    }

    private void UpdateRestartConfirmationCountdown(object? sender, EventArgs e)
    {
        var remaining = (int)Math.Ceiling((_restartConfirmExpiresUtc - DateTime.UtcNow).TotalSeconds);
        if (remaining <= 0)
        {
            ResetRestartConfirmation();
            return;
        }

        LoginSelectedAccountButton.Content = $"Force Close & Relaunch（{remaining} 秒）";
    }

    private void ResetRestartConfirmation()
    {
        _restartConfirmTimer.Stop();
        _pendingRestartAccountId = null;
        _restartConfirmExpiresUtc = DateTime.MinValue;
        LoginSelectedAccountButton.Content = "Launch Game";
        LoginSelectedAccountButton.ClearValue(System.Windows.Controls.Control.BackgroundProperty);
        LoginSelectedAccountButton.ClearValue(System.Windows.Controls.Control.BorderBrushProperty);
        RestartPromptTextBlock.Text = string.Empty;
        RestartPromptTextBlock.Visibility = Visibility.Collapsed;
    }

    private void RefreshAccountSessionStatuses()
    {
        if (_settings.CloseLauncherAfterGameExit)
        {
            _launcherWindowRetirementManager.RetireEndedLaunchers(
                _sessionTracker.GetKnownSessions(),
                _selectedCandidate?.ExecutablePath ?? _settings.LauncherExecutablePath);
        }
        else
        {
            _launcherWindowRetirementManager.Clear();
        }

        var active = _sessionTracker.GetActiveSessions();
        foreach (var account in _accounts)
        {
            var sessions = active.Where(x =>
                string.Equals(x.AccountId, account.Id, StringComparison.OrdinalIgnoreCase)).ToList();

            account.SessionStatus = sessions.Count == 0
                ? (_pendingTrackingAccounts.Contains(account.Id) ? "Logging in; waiting for the game process..." : "No game process is running")
                : $"FFXIV Running · {string.Join(", ", sessions.Select(x => $"PID {x.GameProcessId}"))}";
        }

        AccountsListBox.Items.Refresh();
        if (_selectedAccount is not null)
            UpdateGameSessionDisplay(_selectedAccount);
    }

    private void UpdateGameSessionDisplay(XivLauncherAccount account)
    {
        var sessions = _sessionTracker.GetActiveSessions(account.Id);
        if (sessions.Count == 0)
        {
            GameSessionTextBlock.Text = _pendingTrackingAccounts.Contains(account.Id)
                ? "正在等待此Account的 FFXIV 遊戲程序建立..."
                : "No game process tracked by Enhancer.";
            return;
        }

        GameSessionTextBlock.Text = string.Join(Environment.NewLine, sessions.Select(x =>
            $"FFXIV Running · PID {x.GameProcessId} · {x.LaunchMode.ToDisplayName()} · {x.StartedUtc.ToLocalTime():yyyy/MM/dd HH:mm:ss}"));
    }

    private void SyncAccountsFromDisk()
    {
        try
        {
            var selectedId = _selectedAccount?.Id ?? (AccountsListBox.SelectedItem as XivLauncherAccount)?.Id;
            var loaded = _accountService.LoadAccounts();

            _isSyncingAccounts = true;
            try
            {
                for (var i = _accounts.Count - 1; i >= 0; i--)
                {
                    if (!loaded.Any(x => x.Id == _accounts[i].Id))
                        _accounts.RemoveAt(i);
                }

                foreach (var account in loaded)
                {
                    account.OtpStatus = _otpSecretStore.HasSecret(account.Id)
                        ? "已設定 OTP Secret"
                        : account.UseOtp ? "OTP 已啟用（可手動輸入）" : "XIVLauncher 未啟用 OTP";

                    var sessions = _sessionTracker.GetActiveSessions(account.Id);
                    account.SessionStatus = sessions.Count == 0
                        ? (_pendingTrackingAccounts.Contains(account.Id) ? "Logging in; waiting for the game process..." : "No game process is running")
                        : $"FFXIV Running · {string.Join(", ", sessions.Select(x => $"PID {x.GameProcessId}"))}";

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
                else
                    ClearSelectedAccount();
            }
            finally
            {
                _isSyncingAccounts = false;
            }

            AccountCountTextBlock.Text = $"已同步 {_accounts.Count} 個Account";
            AccountEmptyTextBlock.Visibility = _accounts.Count == 0
                ? Visibility.Visible : Visibility.Collapsed;

            if (_selectedAccount is not null)
                UpdateSelectedAccountPanel();

            StatusTextBlock.Text = $"已從 XIVLauncher 同步 {_accounts.Count} 個Account。Account密碼仍由 XIVLauncher 管理。";
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = $"讀取 XIVLauncher Account清單失敗：{ex.Message}";
        }
    }

    private void AccountsListBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_isSyncingAccounts)
            return;

        ResetRestartConfirmation();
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
            _selectedAccount.DisplayName + "\nAccount：" + _selectedAccount.UserName + "\n" +
            "XIVLauncher 密碼保存：" + (_selectedAccount.SavePassword ? "是" : "否") + "\n" +
            "XIVLauncher OTP：" + (_selectedAccount.UseOtp ? "已啟用" : "未啟用") + "\n" +
            "Steam 服務Account：" + (_selectedAccount.UseSteamServiceAccount ? "是" : "否");

        LoginSelectedAccountButton.IsEnabled = _selectedCandidate is not null;
        RefreshDalamudProfileSelector();
        SetOtpPanelVisibility(false);
        AddOtpAccountButton.IsEnabled = true;
        DeleteOtpButton.IsEnabled = _otpSecretStore.HasSecret(_selectedAccount.Id);
        RefreshOtpPreview();
        UpdateGameSessionDisplay(_selectedAccount);
    }

    private void RefreshDalamudProfileSelector()
    {
        _isUpdatingProfileSelection = true;
        try
        {
            _dalamudProfileService.NormalizeSettings(_settings);
            DalamudProfileComboBox.ItemsSource = _dalamudProfileService.GetOptions(_settings);
            DalamudProfileComboBox.IsEnabled = _selectedAccount is not null;
            DalamudProfileComboBox.SelectedValue = _selectedAccount is null
                ? DalamudProfileService.SharedProfileId
                : _dalamudProfileService.GetAssignedProfileId(_settings, _selectedAccount.Id);
            UpdateDalamudProfileHint();
        }
        finally
        {
            _isUpdatingProfileSelection = false;
        }
    }

    private void UpdateDalamudProfileHint()
    {
        if (_selectedAccount is null)
        {
            DalamudProfileHintTextBlock.Text = "Select an account first，再指定這個Account要使用的 Dalamud 插件環境。";
            return;
        }

        var profileId = _dalamudProfileService.GetAssignedProfileId(_settings, _selectedAccount.Id);
        if (string.IsNullOrWhiteSpace(profileId))
        {
            DalamudProfileHintTextBlock.Text =
                "共用設定：沿用 XIVLauncher 目前的插件、設定與共用資料夾。";
            return;
        }

        var profile = _dalamudProfileService.FindProfile(_settings, profileId);
        DalamudProfileHintTextBlock.Text = profile is null
            ? "找不到這個Profile，已回退至共用設定。"
            : "獨立環境：" + profile.Name +
              "。登入時會先讓 XIVLauncher 不載入共用 Dalamud，再由 Enhancer 對這個Account的遊戲程序載入指定環境。已安裝插件、標準 devPlugins、插件設定、UI 與 VFS 都會使用這份獨立資料。";
    }

    private void DalamudProfileComboBox_SelectionChanged(
        object sender,
        System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_isUpdatingProfileSelection || _selectedAccount is null)
            return;

        try
        {
            var selectedId = DalamudProfileComboBox.SelectedValue?.ToString()
                ?? DalamudProfileService.SharedProfileId;

            _dalamudProfileService.SetAssignedProfileId(_settings, _selectedAccount.Id, selectedId);
            SaveSettings();
            UpdateDalamudProfileHint();
            StatusTextBlock.Text = "已為 " + _selectedAccount.UserName + " 指定 Dalamud 插件Profile。";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "無法變更插件Profile",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            RefreshDalamudProfileSelector();
        }
    }

    private void ManageDalamudProfilesButton_Click(object sender, RoutedEventArgs e)
    {
        var window = new DalamudProfileManagementWindow(_settings)
        {
            Owner = this
        };

        if (window.ShowDialog() != true)
            return;

        _settings.DalamudProfiles = window.UpdatedProfiles.Select(x => x.Clone()).ToList();
        _settings.AccountDalamudProfileIds = new Dictionary<string, string>(
            window.UpdatedAccountMappings, StringComparer.OrdinalIgnoreCase);
        _dalamudProfileService.NormalizeSettings(_settings);
        SaveSettings();
        RefreshDalamudProfileSelector();
        StatusTextBlock.Text = "Dalamud Profile已更新；各Account的Profile指派已保留。";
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

    private void AddOtpAccountButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedAccount is null)
            return;

        var account = _selectedAccount;
        var dialog = new AddOtpAccountDialog(account, _otpSecretStore.HasSecret(account.Id)) { Owner = this };
        if (dialog.ShowDialog() != true)
            return;

        try
        {
            _otpSecretStore.SaveSecret(account.Id, dialog.OtpSecret);
            account.OtpStatus = "OTP secret saved";
            AccountsListBox.Items.Refresh();
            DeleteOtpButton.IsEnabled = true;
            RefreshOtpPreview();
            StatusTextBlock.Text = $"Account info saved for {account.UserName}. OTP codes will be generated automatically.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Unable to Save Account Info",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void DeleteOtpButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedAccount is null)
            return;

        const ModifierKeys requiredModifiers = ModifierKeys.Control | ModifierKeys.Shift;
        if ((Keyboard.Modifiers & requiredModifiers) != requiredModifiers)
        {
            StatusTextBlock.Text = "To prevent accidental deletion, hold Ctrl + Shift while clicking Delete.";
            return;
        }

        // Snapshot the target so the destructive action stays attached to the
        // account shown when the user initiated deletion.
        var account = _selectedAccount;
        var accountId = account.Id;
        var accountName = account.UserName;

        var answer = MessageBox.Show(this,
            $"This will permanently delete the OTP secret for {accountName}.\n\nYour XIVLauncher account and password will not be affected.\n\nContinue?",
            "Confirm OTP Secret Deletion", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
            return;

        // Re-check after confirmation: Ctrl+Shift must still be held when
        // the deletion is actually executed.
        if ((Keyboard.Modifiers & requiredModifiers) != requiredModifiers)
        {
            StatusTextBlock.Text = "Deletion cancelled. Hold Ctrl + Shift until the deletion is executed.";
            return;
        }

        try
        {
            _otpSecretStore.DeleteSecret(accountId);
            account.OtpStatus = account.UseOtp
                ? "OTP 已啟用（可手動輸入）" : "XIVLauncher 未啟用 OTP";
            AccountsListBox.Items.Refresh();
            if (_selectedAccount?.Id == accountId)
                DeleteOtpButton.IsEnabled = false;
            RefreshOtpPreview();
            StatusTextBlock.Text = $"已刪除Account {accountName} 的 OTP Secret。";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "無法刪除 OTP Secret",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ClearSelectedAccount()
    {
        _selectedAccount = null;
        SelectedAccountTextBlock.Text = "請先選擇左側Account";
        GameSessionTextBlock.Text = "尚未選擇Account。";
        OtpCodeTextBlock.Text = "------";
        OtpCountdownTextBlock.Text = "尚未設定 OTP";
        OtpCountdownProgressBar.Value = 0;
        CopyOtpButton.IsEnabled = false;
        AddOtpAccountButton.IsEnabled = false;
        DeleteOtpButton.IsEnabled = false;
        LoginSelectedAccountButton.IsEnabled = false;
        RefreshDalamudProfileSelector();
        SetOtpPanelVisibility(false);
        ResetRestartConfirmation();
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
                OtpCountdownTextBlock.Text = _selectedAccount.UseOtp
                    ? "未保存密鑰；登入時可手動輸入驗證碼"
                    : "尚未設定 OTP Secret";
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
            DeleteOtpButton.IsEnabled = false;
        }
    }

    private async Task<UpdateCheckResult?> CheckForUpdatesInBackgroundAsync()
    {
        if (!_settings.AutoCheckForUpdates)
            return null;

        try
        {
            var update = await _updateService.CheckForUpdateAsync();
            if (!update.HasUpdate)
                return null;

            if (string.Equals(
                _settings.SkippedUpdateVersion,
                update.LatestVersion.ToString(),
                StringComparison.OrdinalIgnoreCase))
                return null;

            return update;
        }
        catch
        {
            // Network or GitHub failures must never prevent the launcher companion from working.
            return null;
        }
    }

    private async Task CheckForUpdatesAsync(Window owner)
    {
        try
        {
            StatusTextBlock.Text = "正在檢查 Enhancer 更新...";
            var update = await _updateService.CheckForUpdateAsync();

            if (!update.HasUpdate)
            {
                StatusTextBlock.Text = $"目前已是最新版本（v{update.CurrentVersion}）。";
                MessageBox.Show(owner, $"目前版本 v{update.CurrentVersion} 已是最新版本。",
                    "檢查更新", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            await ShowUpdatePromptAsync(owner, update);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = $"更新失敗：{ex.Message}";
            MessageBox.Show(owner, $"更新失敗，原有版本不受影響。\n\n{ex.Message}",
                "更新失敗", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async Task ShowUpdatePromptAsync(Window owner, UpdateCheckResult update)
    {
        var dialog = new UpdateAvailableDialog(update) { Owner = owner };
        dialog.ShowDialog();

        switch (dialog.Choice)
        {
            case UpdatePromptChoice.UpdateNow:
                await DownloadAndInstallUpdateAsync(owner, update);
                break;

            case UpdatePromptChoice.SkipThisVersion:
                _settings.SkippedUpdateVersion = update.LatestVersion.ToString();
                SaveSettings();
                if (owner is LauncherSettingsWindow skipSettingsWindow)
                    skipSettingsWindow.SetAutoCheckForUpdates(_settings.AutoCheckForUpdates);
                StatusTextBlock.Text = $"已略過 v{update.LatestVersion}；有更新版本時仍會再次提醒。";
                break;

            case UpdatePromptChoice.NeverRemind:
                _settings.AutoCheckForUpdates = false;
                SaveSettings();
                if (owner is LauncherSettingsWindow neverSettingsWindow)
                    neverSettingsWindow.SetAutoCheckForUpdates(false);
                StatusTextBlock.Text = "已關閉啟動時的自動更新提醒；仍可到設定手動檢查更新。";
                break;

            default:
                StatusTextBlock.Text = $"保留目前版本 v{update.CurrentVersion}。";
                break;
        }
    }

    private async Task DownloadAndInstallUpdateAsync(Window owner, UpdateCheckResult update)
    {
        try
        {
            StatusTextBlock.Text = "正在下載更新...";
            var progress = new Progress<double>(value =>
                StatusTextBlock.Text = $"正在下載更新... {value:P0}");

#if BETA_BUILD
            var updatePath = await _updateService.DownloadAndVerifyUpdateAsync(update, progress);
            StatusTextBlock.Text = "下載完成，SHA-256 驗證成功，正在套用更新並重新啟動...";
            _updateService.StartSelfUpdateAndExit(updatePath);
#else
            var installerPath = await _updateService.DownloadAndVerifyInstallerAsync(update, progress);
            StatusTextBlock.Text = "下載完成，SHA-256 驗證成功，正在啟動安裝程式...";
            _updateService.StartInstallerAndExit(installerPath);
#endif
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = $"更新失敗：{ex.Message}";
            MessageBox.Show(owner, $"更新失敗，原有版本不受影響。\n\n{ex.Message}",
                "更新失敗", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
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
