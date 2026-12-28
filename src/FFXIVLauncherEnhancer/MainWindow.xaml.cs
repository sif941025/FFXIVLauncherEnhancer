using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using FFXIVLauncherEnhancer.Models;
using FFXIVLauncherEnhancer.Services;

namespace FFXIVLauncherEnhancer;

public partial class MainWindow : Window
{
    private readonly LauncherLocator _launcherLocator = new();
    private readonly LauncherStarter _launcherStarter = new();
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
    private readonly XivLauncherGamePathReader _gamePathReader = new();
    private bool _isFakeLaunchRunning;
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
    private bool _pendingRestartShouldRelaunch;
    private int _accountDetailsTransitionVersion;
    private bool _isAddingLauncherAccount;

    private string L(string text) => LocalizationService.Translate(text, _settings.Language);
    private string F(string template, params object?[] args) =>
        LocalizationService.Format(template, _settings.Language, args);

    public MainWindow()
    {
        InitializeComponent();
        WindowIconHelper.TryApply(this);

        Title = AppBuildChannel.DisplayName;
        BetaUpdateButton.Visibility = AppBuildChannel.IsBeta ? Visibility.Visible : Visibility.Collapsed;

        _settings = _settingsStore.Load();
        _settings.CharacterFolderLabels ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        _settings.CharacterSyncSelectedFiles ??= ["ADDON.DAT", "HOTBAR.DAT", "KEYBIND.DAT"];
        _settings.CharacterSyncTargets ??= [];
        _settings.CharacterSyncAccountMappings ??= [];
        if (CharacterSyncSettingsMigration.MigrateLegacyAccountMappings(_settings))
            SaveSettings();
        _settings.Language = LocalizationService.Normalize(_settings.Language);
        _settings.Theme = ThemeService.Normalize(_settings.Theme);
        ThemeService.Apply(_settings.Theme);
        LocalizationService.CurrentLanguage = _settings.Language;
        ApplyMainWindowLocalization();
        LaunchModeComboBox.SelectedValue = _settings.LaunchMode.ToString();
        _isInitializingLaunchMode = false;
        AccountsListBox.ItemsSource = _accounts;

        _settings.CustomQuickLinks ??= [];
        _settings.BuiltInQuickLinks ??= QuickLinkSetting.CreateBuiltInDefaults();
        var quickLinksChanged = EnsureBuiltInQuickLinks();
        if (NormalizeLegacyShortcutNames())
            quickLinksChanged = true;
        if (quickLinksChanged)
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
        ApplyMainWindowLocalization();

        // Start the network request immediately while local launcher detection runs.
        // The prompt itself is shown after startup detection has finished to avoid
        // competing modal dialogs if XIVLauncher needs user attention.
        var startupUpdateCheck = CheckForUpdatesInBackgroundAsync();

        await DetectLauncherAsync();
        SyncAccountsFromDisk();
        _accountService.StartWatching();
        WarmUpAccountDetailsPanel();
        RefreshAccountSessionStatuses();

        var startupUpdate = await startupUpdateCheck;
        if (startupUpdate is not null)
            await ShowUpdatePromptAsync(this, startupUpdate);
    }

    private async void AddXivLauncherAccountButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isAddingLauncherAccount)
            return;

        if (_selectedCandidate is null || !File.Exists(_selectedCandidate.ExecutablePath))
        {
            await DetectLauncherAsync();
            if (_selectedCandidate is null)
                return;
        }

        _isAddingLauncherAccount = true;
        AddXivLauncherAccountButton.IsEnabled = false;
        try
        {
            var knownIds = new HashSet<string>(
                _accountService.LoadAccounts().Select(account => account.Id),
                StringComparer.OrdinalIgnoreCase);
            StatusTextBlock.Text = LocalizationService.Translate("Opening XIVLauncher. Sign in there and save the new account; Enhancer will detect it automatically.", _settings.Language);

            // Also handle the case where XIVLauncher was already open before this
            // button was pressed. Once its process exits, stop waiting immediately.
            var launcherWasRunning = _launcherStarter.IsRunning();
            _launcherStarter.Start(_selectedCandidate!.ExecutablePath);
            var launchRequestedUtc = DateTime.UtcNow;
            var launcherStartupGracePeriod = TimeSpan.FromSeconds(30);

            // XIVLauncher remains the authority for authentication, passwords and
            // account persistence. Enhancer only waits for its account list to change
            // while the launcher remains open.
            var deadline = DateTime.UtcNow.AddMinutes(5);
            var launcherClosed = false;
            while (DateTime.UtcNow < deadline)
            {
                await Task.Delay(500);

                var launcherIsRunning = _launcherStarter.IsRunning();
                if (launcherIsRunning)
                {
                    launcherWasRunning = true;
                }
                else if (launcherWasRunning ||
                         DateTime.UtcNow - launchRequestedUtc >= launcherStartupGracePeriod)
                {
                    launcherClosed = true;
                }

                IReadOnlyList<XivLauncherAccount> current;
                try
                {
                    current = await Task.Run(() => _accountService.LoadAccounts());
                }
                catch (IOException)
                {
                    if (launcherClosed)
                        break;
                    continue;
                }
                catch (InvalidDataException)
                {
                    if (launcherClosed)
                        break;
                    continue;
                }

                var added = current.FirstOrDefault(account => !knownIds.Contains(account.Id));
                if (added is not null)
                {
                    SyncAccountsFromDisk();
                    AccountsListBox.SelectedItem = _accounts.FirstOrDefault(account =>
                        string.Equals(account.Id, added.Id, StringComparison.OrdinalIgnoreCase));
                    StatusTextBlock.Text = LocalizationService.Format(
                        "Account {0} was added to XIVLauncher and synced with Enhancer.",
                        _settings.Language,
                        added.UserName);
                    return;
                }

                if (launcherClosed)
                    break;
            }

            SyncAccountsFromDisk();
            if (launcherClosed)
            {
                StatusTextBlock.Text = LocalizationService.Translate(
                    "XIVLauncher was closed before a new account was added. The Add Account button is ready again.",
                    _settings.Language);
                return;
            }

            StatusTextBlock.Text = LocalizationService.Translate("No new account was detected. Complete the sign-in and save the account in XIVLauncher, then try syncing again.", _settings.Language);
            MessageBox.Show(this,
                LocalizationService.Translate("Enhancer did not detect a new account within five minutes. Your existing accounts were not modified.\n\nFinish signing in and save the account in XIVLauncher, then try syncing again.", _settings.Language),
                LocalizationService.Translate("No New Account Detected", _settings.Language), MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = F("Unable to open XIVLauncher: {0}", ex.Message);
            MessageBox.Show(this, F("Unable to add XIVLauncher account: {0}", ex.Message),
                L("Unable to Add XIVLauncher Account"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _isAddingLauncherAccount = false;
            AddXivLauncherAccountButton.IsEnabled = true;
            UpdateOtpDeleteArmedState();
        }
    }

    private async Task DetectLauncherAsync()
    {
        StatusTextBlock.Text = L("Searching for the XIVLauncher installation...");

        try
        {
            var result = await Task.Run(() =>
                _launcherLocator.Detect(_settings.LauncherExecutablePath));

            _selectedCandidate = result.BestCandidate;
            if (_selectedCandidate is null)
            {
                LoginSelectedAccountButton.IsEnabled = false;
                StatusTextBlock.Text = L("XIVLauncher was not found. Asking whether to install the official version...");
                _selectedCandidate = await OfferAndInstallXivLauncherAsync(this);

                if (_selectedCandidate is null)
                {
                    StatusTextBlock.Text = L("XIVLauncher is not installed or could not be found. You can detect it again in Settings later.");
                    return;
                }
            }

            _settings.LauncherExecutablePath = _selectedCandidate.ExecutablePath;
            SaveSettings();
            LoginSelectedAccountButton.IsEnabled = _selectedAccount is not null;
            StatusTextBlock.Text = F("XIVLauncher found: {0}", _selectedCandidate.ExecutablePath);
        }
        catch (Exception ex)
        {
            _selectedCandidate = null;
            LoginSelectedAccountButton.IsEnabled = false;
            StatusTextBlock.Text = F("Failed to detect XIVLauncher: {0}", ex.Message);
        }
    }

    private async Task<LauncherCandidate?> OfferAndInstallXivLauncherAsync(Window owner)
    {
        if (_isXivLauncherInstallFlowRunning)
            return null;

        var answer = MessageBox.Show(
            owner,
            L("XIVLauncher was not found on this computer, or the previously selected executable no longer exists.\n\nFFXIV Launcher Enhancer requires the official XIVLauncher.\nWould you like to download and install the latest stable release from the official goatcorp GitHub releases?"),
            L("XIVLauncher Required"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (answer != MessageBoxResult.Yes)
            return null;

        _isXivLauncherInstallFlowRunning = true;
        LoginSelectedAccountButton.IsEnabled = false;

        string? releasePageUrl = null;
        try
        {
            StatusTextBlock.Text = L("Connecting to the official goatcorp GitHub to find the latest stable release...");
            var release = await _xivLauncherInstallerService.GetLatestStableInstallerAsync();
            releasePageUrl = release.ReleasePageUrl;

            var installAnswer = MessageBox.Show(
                owner,
                F("Official XIVLauncher found {0}.\n\nInstaller: XIVLauncher-win-Setup.exe\nSize: {1}\nSource: goatcorp/FFXIVQuickLauncher GitHub Releases\n\nSelecting Yes downloads the installer and verifies its SHA-256 against the value published by GitHub. The official setup wizard will then open; installation is not silent.",
                    release.Version, XivLauncherInstallerService.FormatSize(release.InstallerSize)),
                F("Install XIVLauncher {0}", release.Version),
                MessageBoxButton.YesNo,
                MessageBoxImage.Information);

            if (installAnswer != MessageBoxResult.Yes)
            {
                StatusTextBlock.Text = L("XIVLauncher installation cancelled.");
                return null;
            }

            var progress = new Progress<double>(value =>
                StatusTextBlock.Text = F("Downloading XIVLauncher {0}... {1:P0}", release.Version, value));

            var installerPath = await _xivLauncherInstallerService.DownloadAndVerifyAsync(release, progress);
            StatusTextBlock.Text = L("The XIVLauncher installer passed SHA-256 verification. Opening the official setup wizard...");

            using (var setupProcess = _xivLauncherInstallerService.StartVisibleInstaller(installerPath))
            {
                await setupProcess.WaitForExitAsync();
            }

            StatusTextBlock.Text = L("The setup wizard has closed. Detecting XIVLauncher again...");
            for (var attempt = 0; attempt < 20; attempt++)
            {
                await Task.Delay(750);
                var detected = await Task.Run(() =>
                    _launcherLocator.Detect(_settings.LauncherExecutablePath));

                if (detected.BestCandidate is not null)
                {
                    _settings.LauncherExecutablePath = detected.BestCandidate.ExecutablePath;
                    SaveSettings();
                    StatusTextBlock.Text = F("XIVLauncher detected successfully: {0}", detected.BestCandidate.ExecutablePath);
                    return detected.BestCandidate;
                }
            }

            MessageBox.Show(
                owner,
                L("The official installer has closed, but Enhancer still cannot find XIVLauncher.exe.\n\nMake sure setup completed, or select XIVLauncher.exe manually in Settings."),
                L("XIVLauncher Not Detected"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);

            return null;
        }
        catch (Exception ex)
        {
            var openRelease = MessageBox.Show(
                owner,
                F("Unable to download or install XIVLauncher automatically.\n\n{0}\n\nWould you like to open the official GitHub releases page and download it manually?", ex.Message),
                L("XIVLauncher Installation Failed"),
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

            StatusTextBlock.Text = L("XIVLauncher installation was not completed.");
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

    private void ModsButton_Click(object sender, RoutedEventArgs e)
    {
        var window = new TexToolsModManagerWindow(_settings.Language)
        {
            Owner = this
        };
        window.ShowDialog();
    }

    private async void BetaUpdateButton_Click(object sender, RoutedEventArgs e)
    {
        if (!AppBuildChannel.IsBeta)
            return;

        BetaUpdateButton.IsEnabled = false;
        try
        {
            StatusTextBlock.Text = LocalizationService.Translate("Checking for the latest Beta...", _settings.Language);
            var update = await _updateService.CheckForUpdateAsync();
            if (!update.HasUpdate)
            {
                StatusTextBlock.Text = LocalizationService.Format("Beta is up to date ({0}).", _settings.Language, update.CurrentVersion);
                MessageBox.Show(this,
                    LocalizationService.Format("Current Beta {0} is up to date.", _settings.Language, update.CurrentVersion),
                    LocalizationService.Translate("Beta Update", _settings.Language), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            await ShowUpdatePromptAsync(this, update);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = LocalizationService.Format("Beta update failed: {0}", _settings.Language, ex.Message);
            MessageBox.Show(this,
                LocalizationService.Format("Beta update failed. Your current version has not been changed.\n\n{0}", _settings.Language, ex.Message),
                LocalizationService.Translate("Beta Update Failed", _settings.Language), MessageBoxButton.OK, MessageBoxImage.Warning);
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
            rollbackBackup?.ToDisplayString(_settings.Language == LocalizationService.TraditionalChinese),
            _settings.Language,
            _settings.Theme,
            RunFakeLaunchTestAsync)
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
        _settings.Theme = window.SelectedTheme;
        ThemeService.Apply(_settings.Theme);
        LocalizationService.CurrentLanguage = _settings.Language;
        ApplyMainWindowLocalization();
        SaveSettings();
        RefreshCustomQuickLinks();
        ResetRestartConfirmation();

        StatusTextBlock.Text = L("Settings saved.");

        await DetectLauncherAsync();
        ApplyMainWindowLocalization();
    }

    private async Task InstallBetaAsync(Window owner)
    {
        if (AppBuildChannel.IsBeta)
            return;

        if (!_settings.EnableBetaChannel)
        {
            MessageBox.Show(owner, L("Enable the Beta channel before installing Beta."),
                L("Beta channel is not enabled"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (HasRunningGameProcess())
        {
            MessageBox.Show(owner,
                L("Close FFXIV completely before creating a backup and installing Beta. Dalamud may be writing plugin data while the game is running."),
                L("Unable to Switch to Beta"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var answer = MessageBox.Show(owner,
            L("Enhancer will back up the current Stable settings, isolated plugin profiles, and game session records before downloading and installing the latest Beta.\n\nBeta installs in a separate folder and will not overwrite Stable.\n\nContinue?"),
            L("Enable Beta Channel"), MessageBoxButton.YesNo, MessageBoxImage.Information);
        if (answer != MessageBoxResult.Yes)
            return;

        try
        {
            _settings.EnableBetaChannel = true;
            _settingsStore.Save(_settings);

            StatusTextBlock.Text = L("Backing up Stable settings and Enhancer-managed data...");
            var backup = _channelBackupService.CreateBackup(_updateService.CurrentVersion.ToString());
            StatusTextBlock.Text = F("Backup complete: {0}", backup.ToDisplayString(_settings.Language == LocalizationService.TraditionalChinese));

            var update = await _updateService.CheckForLatestBetaReleaseAsync();
            if (!update.HasUpdate)
            {
                MessageBox.Show(owner,
                    F("Current Stable version is v{0}. GitHub has not published a newer Beta version yet.\n\nYour Stable data has been backed up. You can try again later.", update.CurrentVersion),
                    L("No Newer Beta Available"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var progress = new Progress<double>(value =>
                StatusTextBlock.Text = F("Downloading Beta v{0}... {1:P0}", update.LatestVersion, value));
            var installerPath = await _updateService.DownloadAndVerifyBetaInstallerAsync(update, progress);

            var installAnswer = MessageBox.Show(owner,
                F("Beta v{0} has been downloaded and its SHA-256 checksum was verified.\n\nYour Stable backup is saved. Beta will be installed in a separate folder and will not replace Stable.\n\nStart the installer now?", update.LatestVersion),
                L("Beta Ready to Install"), MessageBoxButton.YesNo, MessageBoxImage.Information);
            if (installAnswer == MessageBoxResult.Yes)
            {
                StatusTextBlock.Text = L("Starting the Beta installer...");
                _updateService.StartBetaInstallerAndExit(installerPath);
            }
            else
            {
                StatusTextBlock.Text = F("Beta v{0} downloaded. Your Stable backup has been preserved.", update.LatestVersion);
            }
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = F("Beta installation failed: {0}", ex.Message);
            MessageBox.Show(owner,
                F("Beta Installation Failed. Stable has not been affected.\n\nIf the backup completed, you can try again later.\n\n{0}", ex.Message),
                L("Beta Installation Failed"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async Task RollbackToStableAsync(Window owner)
    {
        if (!AppBuildChannel.IsBeta)
            return;

        if (HasRunningGameProcess())
        {
            MessageBox.Show(owner,
                L("Close FFXIV completely before rolling back. Plugin profiles may continue changing while the game is running."),
                L("Unable to Return to Stable"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var backup = _channelBackupService.GetBackupInfo();
        if (backup is null)
        {
            MessageBox.Show(owner,
                L("No valid Stable backup was found or backup verification failed. Rollback was cancelled to prevent data loss."),
                L("Unable to Return to Stable"), MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        var stableExecutable = StableInstallationLocator.FindExecutable();
        if (stableExecutable is null)
        {
            MessageBox.Show(owner,
                L("The installed Stable version could not be found. Reinstall Stable before using rollback.\n\nStable download page: https://github.com/sif941025/FFXIVLauncherEnhancer/releases/latest"),
                L("Stable installation not found"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (StableInstallationLocator.IsRunning(stableExecutable))
        {
            MessageBox.Show(owner,
                L("A Stable instance of Enhancer is still running. Close it before rolling back to avoid overwriting files in use."),
                L("Stable is still running"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var answer = MessageBox.Show(owner,
            F("The following backup will be restored to Stable:\n{0}\n\nSettings added while using Beta will not be merged into Stable. Beta-specific data will remain in its separate folder.\n\nRestore the backup and launch Stable?",
                backup.ToDisplayString(_settings.Language == LocalizationService.TraditionalChinese)),
            L("Confirm Return to Stable"), MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
            return;

        try
        {
            StatusTextBlock.Text = L("Verifying and restoring the Stable backup...");
            _channelBackupService.RestoreStableData();

            Process.Start(new ProcessStartInfo
            {
                FileName = stableExecutable,
                UseShellExecute = true
            });

            StatusTextBlock.Text = L("Stable data restored. Launching Stable...");
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = F("Failed to Return to Stable: {0}", ex.Message);
            MessageBox.Show(owner,
                F("Restore failed. You can continue using Beta. The backup has been preserved so you can try again.\n\n{0}", ex.Message),
                L("Failed to Return to Stable"), MessageBoxButton.OK, MessageBoxImage.Error);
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
        StatusTextBlock.Text = F("Game launch mode updated: {0}.", L(mode.ToDisplayName()));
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
        OtpVisibilityButton.Content = LocalizationService.Translate(
            visible ? "Hide OTP" : "Show OTP",
            _settings.Language);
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

    private bool NormalizeLegacyShortcutNames()
    {
        var defaults = QuickLinkSetting.CreateBuiltInDefaults();
        var legacyNames = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Mog Station（莫古站）"] = "Mog Station",
            ["水晶商城"] = "FFXIV Online Store",
            ["開啟 XIVLauncher（不登入）"] = "Open XIVLauncher (No Login)",
            ["灰機 Wiki"] = "Huiji Wiki"
        };

        var changed = false;
        foreach (var link in _settings.BuiltInQuickLinks.Concat(_settings.CustomQuickLinks))
        {
            if (!legacyNames.TryGetValue(link.Name, out var englishName))
                continue;

            var defaultLink = defaults.FirstOrDefault(item =>
                string.Equals(item.Name, englishName, StringComparison.Ordinal));
            if (defaultLink is null)
                continue;

            var isBuiltIn = string.Equals(link.Id, defaultLink.Id, StringComparison.Ordinal);
            var isRecommendedLink = !string.IsNullOrWhiteSpace(defaultLink.DefaultUrl) &&
                string.Equals(link.Url, defaultLink.DefaultUrl, StringComparison.OrdinalIgnoreCase);
            if (!isBuiltIn && !isRecommendedLink)
                continue;

            link.Name = englishName;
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
            // XIVLauncher has a permanent home-screen button, so it is not part
            // of the retired/configurable website shortcut collection.
            if (string.Equals(defaultItem.Id, "xivlauncher", StringComparison.Ordinal))
                continue;

            var configured = _settings.BuiltInQuickLinks.FirstOrDefault(x => x.Id == defaultItem.Id)
                ?? defaultItem;
            if (configured.UrlMode == "Disabled")
                continue;

            var visible = configured.Clone();
            visible.Url = configured.UrlMode == "Custom"
                ? configured.Url
                : configured.DefaultUrl;
            visible.Name = LocalizationService.Translate(visible.Name, _settings.Language);
            links.Add(visible);
        }

        foreach (var configured in _settings.CustomQuickLinks)
        {
            var visible = configured.Clone();
            visible.Name = LocalizationService.Translate(visible.Name, _settings.Language);
            links.Add(visible);
        }
        CustomQuickLinksItemsControl.ItemsSource = links;
    }

    private List<string> LaunchProgramsWithGameStart(XivLauncherAccount account)
    {
        var failures = new List<string>();
        foreach (var shortcut in _settings.CustomQuickLinks.Where(link =>
                     string.Equals(link.TargetType, "Program", StringComparison.OrdinalIgnoreCase) &&
                     link.LaunchOnGameStart))
        {
            try
            {
                if (!File.Exists(shortcut.Url))
                {
                    failures.Add(shortcut.Name);
                    continue;
                }

                Process.Start(new ProcessStartInfo
                {
                    FileName = shortcut.Url,
                    UseShellExecute = true
                });
            }
            catch
            {
                failures.Add(shortcut.Name);
            }
        }

        return failures;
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
            throw new InvalidOperationException("Invalid website URL. Only http:// and https:// URLs are allowed.");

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

        if (string.Equals(link.TargetType, "Program", StringComparison.OrdinalIgnoreCase))
        {
            if (!File.Exists(link.Url))
            {
                MessageBox.Show(this, LocalizationService.Translate("This local program could not be found. Check its path in Settings.", _settings.Language),
                    LocalizationService.Translate("Unable to open program", _settings.Language), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo { FileName = link.Url, UseShellExecute = true });
            }
            catch (Exception ex)
            {
                StatusTextBlock.Text = F("Unable to open program: {0}", ex.Message);
            }
            return;
        }

        if (link.Id == "xivlauncher" && link.UrlMode == "Default")
        {
            await OpenXivLauncherAsync();
            return;
        }

        if (!TryGetSafeWebUrl(link.Url, out var uri))
        {
            MessageBox.Show(this, LocalizationService.Translate("This shortcut has an invalid URL. Check the URL in Settings.", _settings.Language),
                LocalizationService.Translate("Unable to open website", _settings.Language), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            OpenExternalUrl(uri.AbsoluteUri);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = F("Unable to open website: {0}", ex.Message);
        }
    }

    private void CharacterSyncButton_Click(object sender, RoutedEventArgs e)
    {
        var window = new CharacterSyncWindow(
            _settings,
            _gamePathReader.ReadGameExecutablePath(),
            SaveSettings)
        {
            Owner = this
        };
        window.ShowDialog();
    }

    private async void OpenXivLauncherQuickLinkButton_Click(object sender, RoutedEventArgs e)
    {
        await OpenXivLauncherAsync();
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
            StatusTextBlock.Text = LocalizationService.Translate("Opened XIVLauncher without logging in.", _settings.Language);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = LocalizationService.Format("Unable to open XIVLauncher: {0}", _settings.Language, ex.Message);
            MessageBox.Show(this, L(ex.Message), L("Unable to open XIVLauncher"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async Task RunFakeLaunchTestAsync(Window owner)
    {
        if (_isFakeLaunchRunning)
            return;

        if (DalamudProfileService.IsAnyGameRunning())
        {
            MessageBox.Show(owner,
                LocalizationService.Translate(
                    "Close every FFXIV game process before starting a separate Fake Launch test session.",
                    _settings.Language),
                LocalizationService.Translate("Fake Launch", _settings.Language),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var gameExecutablePath = File.Exists(_settings.TestGameExecutablePath)
            ? Path.GetFullPath(_settings.TestGameExecutablePath!)
            : _gamePathReader.ReadGameExecutablePath();

        if (string.IsNullOrWhiteSpace(gameExecutablePath) || !File.Exists(gameExecutablePath))
        {
            var dialog = new OpenFileDialog
            {
                Title = LocalizationService.Translate("Select FFXIV DirectX 11 executable", _settings.Language),
                Filter = "FFXIV DirectX 11 executable (ffxiv_dx11.exe)|ffxiv_dx11.exe|Executable files (*.exe)|*.exe",
                CheckFileExists = true,
                Multiselect = false
            };

            if (dialog.ShowDialog(owner) != true)
                return;

            gameExecutablePath = Path.GetFullPath(dialog.FileName);
        }

        if (!Path.GetFileName(gameExecutablePath).Equals("ffxiv_dx11.exe", StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(owner,
                LocalizationService.Translate(
                    "Select the installed FFXIV DirectX 11 executable (game\\ffxiv_dx11.exe).",
                    _settings.Language),
                LocalizationService.Translate("Invalid FFXIV path", _settings.Language),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        _settings.TestGameExecutablePath = gameExecutablePath;
        SaveSettings();

        var pluginChoice = MessageBox.Show(owner,
            LocalizationService.Translate(
                "This uses the official Dalamud Injector Fake Launch mode with local development arguments. It does not read or submit XIVLauncher account credentials, does not create an authenticated online session, and cannot enter online characters or servers.\n\nChoose Yes to load plugins from the shared Dalamud profile, No to load Dalamud only, or Cancel to abort.",
                _settings.Language),
            LocalizationService.Translate("Fake Launch (Test)", _settings.Language),
            MessageBoxButton.YesNoCancel,
            MessageBoxImage.Warning,
            MessageBoxResult.No);

        if (pluginChoice == MessageBoxResult.Cancel)
            return;

        var loadPlugins = pluginChoice == MessageBoxResult.Yes;
        _isFakeLaunchRunning = true;

        try
        {
            StatusTextBlock.Text = LocalizationService.Translate(
                "Preparing the official Dalamud Fake Launch test session...",
                _settings.Language);

            var sharedProfilePaths = _dalamudProfileService.ResolvePaths(profileId: null);
            _dalamudProfileService.EnsureProfileDirectories(sharedProfilePaths);

            var progress = new Progress<string>(message =>
                StatusTextBlock.Text = LocalizationService.Translate(message, _settings.Language));

            var result = await _dalamudInjectionService.LaunchFakeTestSessionAsync(
                gameExecutablePath,
                sharedProfilePaths,
                loadPlugins,
                progress);

            StatusTextBlock.Text = result.GameProcessId.HasValue
                ? LocalizationService.Format(
                    "Fake Launch started (FFXIV PID {0}). No online account was signed in. Log folder: {1}",
                    _settings.Language,
                    result.GameProcessId.Value,
                    result.LogDirectory)
                : LocalizationService.Format(
                    "The Fake Launch injector completed. Check the game window. Log folder: {0}",
                    _settings.Language,
                    result.LogDirectory);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = LocalizationService.Format(
                "Fake Launch failed: {0}", _settings.Language, ex.Message);
            MessageBox.Show(owner,
                LocalizationService.Format(
                    "Unable to start the Fake Launch test session.\n\n{0}",
                    _settings.Language,
                    ex.Message),
                LocalizationService.Translate("Fake Launch failed", _settings.Language),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        finally
        {
            _isFakeLaunchRunning = false;
        }
    }

    private async void LoginSelectedAccountButton_Click(object sender, RoutedEventArgs e)
    {
        var account = _selectedAccount;
        var candidate = _selectedCandidate;
        var launchMode = GetSelectedLaunchMode();
        var resumePendingLogin = false;
        int? preferredLauncherProcessId = null;
        DateTime? preferredLauncherProcessStartUtc = null;

        if (account is null || candidate is null)
        {
            MessageBox.Show(this, L("Select an account first and make sure a valid XIVLauncher.exe is configured in Settings."),
                L("Unable to Launch"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // Existing sessions are owned by this Enhancer and tied to this account ID.
        var existingSessions = _sessionTracker.GetActiveSessions(account.Id);
        if (existingSessions.Count > 0)
        {
            var confirmationArmed =
                string.Equals(_pendingRestartAccountId, account.Id, StringComparison.OrdinalIgnoreCase) &&
                _pendingRestartMode == launchMode &&
                DateTime.UtcNow <= _restartConfirmExpiresUtc;

            if (!confirmationArmed)
            {
                var shouldRelaunchAfterClose = GameSessionTracker.ShouldRelaunchAfterClose(
                    existingSessions, launchMode);
                ArmRestartConfirmation(account, launchMode, existingSessions, shouldRelaunchAfterClose);
                return;
            }

            var shouldRelaunch = _pendingRestartShouldRelaunch;
            ResetRestartConfirmation();

            StatusTextBlock.Text = F("Closing {0}'s previously launched FFXIV processes...", account.UserName);
            var closed = _sessionTracker.ForceCloseAccountSessions(account.Id);
            var remaining = _sessionTracker.GetActiveSessions(account.Id);
            var translatedMode = LocalizationService.Translate(launchMode.ToDisplayName(), _settings.Language);

            if (remaining.Count > 0)
            {
                var remainingPids = string.Join(", ", remaining.Select(x => x.GameProcessId));
                StatusTextBlock.Text = LocalizationService.FormatForceCloseAttemptStatus(
                    remainingPids, translatedMode, shouldRelaunch, _settings.Language);
            }
            else
            {
                var closedPids = closed.Count == 0
                    ? "-"
                    : string.Join(", ", closed.Select(x => x.GameProcessId));
                StatusTextBlock.Text = shouldRelaunch
                    ? LocalizationService.FormatRelaunchStatus(closedPids, translatedMode, _settings.Language)
                    : LocalizationService.FormatClosedSessionStatus(closedPids, _settings.Language);
            }

            // Force-close is best-effort. Different-mode requests continue into
            // the new launch even if Windows cannot confirm every previous exit.
            RefreshAccountSessionStatuses();

            // Same-mode requests stop after the force-close attempt. A different
            // mode proceeds to launch even if Windows could not confirm every exit.
            if (!shouldRelaunch)
                return;
        }
        else
        {
            ResetRestartConfirmation();
        }

        if (_pendingTrackingAccounts.Contains(account.Id))
        {
            if (_pendingLaunchProcesses.TryGetValue(account.Id, out var pending) &&
                GameSessionTracker.IsExpectedLauncherProcessRunning(
                    pending.ProcessId, pending.StartUtc, pending.ExecutablePath))
            {
                // Keep using the exact launcher process already associated with
                // this account. A second click must retry the login action instead
                // of returning while a rejected password/OTP dialog is still open.
                resumePendingLogin = true;
                preferredLauncherProcessId = pending.ProcessId;
                preferredLauncherProcessStartUtc = pending.StartUtc;
                StatusTextBlock.Text = F(
                    "XIVLauncher is still open for {0}. Retrying the login action in the existing window...",
                    account.UserName);
            }
            else
            {
                // The user may close XIVLauncher while OTP is pending. Do not
                // leave this account locked in a phantom "login in progress" state.
                _pendingTrackingAccounts.Remove(account.Id);
                _pendingLaunchProcesses.Remove(account.Id);
                StatusTextBlock.Text = L("The previous XIVLauncher instance has closed. The wait state has been cleared; preparing to relaunch...");
                RefreshAccountSessionStatuses();
            }
        }

        await LaunchAccountAsync(account, candidate, launchMode,
            resumePendingLogin, preferredLauncherProcessId, preferredLauncherProcessStartUtc);
    }

    private bool TryApplyAutomaticCharacterSync()
    {
        if (!_settings.CharacterSyncAutoSyncBeforeLaunch)
            return true;

        var enabledTargets = _settings.CharacterSyncTargets
            .Where(target => target.AutoSyncEnabled)
            .ToList();
        if (enabledTargets.Count == 0)
            return true;

        if (CharacterSyncService.IsFfxivRunning())
        {
            var continueSync = MessageBox.Show(
                this,
                L("An FFXIV game client is currently running. Character files may still be in use, and the game can write over copied data when it saves or exits. For the safest results, log out to the title screen first; closing the client is safest. You may continue without closing the game, but there is a risk of inconsistent or overwritten data. Continue anyway?"),
                L("FFXIV is running"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (continueSync != MessageBoxResult.Yes)
            {
                StatusTextBlock.Text = L("Automatic character sync was skipped because an FFXIV client is running.");
                return true;
            }
        }

        try
        {
            var dataDirectory = string.IsNullOrWhiteSpace(_settings.CharacterDataDirectoryPath)
                ? CharacterSyncService.GetDefaultCharacterDataDirectory(_gamePathReader.ReadGameExecutablePath())
                : _settings.CharacterDataDirectoryPath;
            if (!Directory.Exists(dataDirectory))
                throw new DirectoryNotFoundException(L("The configured FFXIV character data directory does not exist. Open Character Sync and select the correct folder."));

            var sourceId = _settings.CharacterSyncSourceFolderId;
            if (string.IsNullOrWhiteSpace(sourceId))
                throw new InvalidOperationException(L("No master character is configured. Open Character Sync and select a master character first."));

            var batch = new CharacterSyncBatchService().SyncEnabledTargets(
                dataDirectory, sourceId, _settings.CharacterSyncTargets);

            _settings.CharacterDataDirectoryPath = dataDirectory;
            SaveSettings();

            var summary = F(
                "Automatic character sync finished: {0} target(s) updated, {1} failed, {2} file(s) copied.",
                batch.SuccessCount, batch.FailureCount, batch.TotalFilesCopied);
            if (!batch.Success)
            {
                var details = batch.Targets
                    .Where(target => !target.Success)
                    .Select(target =>
                    {
                        var label = _settings.CharacterFolderLabels.TryGetValue(target.FolderId, out var name) &&
                                    !string.IsNullOrWhiteSpace(name)
                            ? name
                            : target.FolderId;
                        return F("{0}: {1}", label, L(target.Error ?? "Unknown sync error"));
                    });
                var message = summary + Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, details);
                StatusTextBlock.Text = summary;
                MessageBox.Show(this, message, L("Automatic character sync incomplete"),
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            StatusTextBlock.Text = summary;
            return true;
        }
        catch (Exception ex)
        {
            var message = F(
                "Automatic character sync failed. Launch was cancelled to avoid starting with outdated or partially synchronized character data.\n\n{0}",
                ex.Message);
            StatusTextBlock.Text = L("Automatic character sync failed; launch was cancelled.") + " " + ex.Message;
            MessageBox.Show(this, message, L("Automatic character sync failed"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }

    private async Task LaunchAccountAsync(
        XivLauncherAccount account,
        LauncherCandidate candidate,
        LaunchMode launchMode,
        bool resumePendingLogin,
        int? preferredLauncherProcessId,
        DateTime? preferredLauncherProcessStartUtc)
    {
        if (!TryApplyAutomaticCharacterSync())
            return;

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
            MessageBox.Show(this, L("The selected Dalamud profile was not found. Select a profile again."),
                L("Profile Not Found"), MessageBoxButton.OK, MessageBoxImage.Warning);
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
                    F("A complete official Dalamud installation could not be found. An isolated profile cannot be enabled.\n\nLaunch the game successfully once in Normal mode through XIVLauncher so it can finish updating Dalamud, the runtime, and assets.\n\n{0}", ex.Message),
                    L("Dalamud is not ready"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var sameProfileSessions = _sessionTracker.GetActiveSessions()
                .Where(x => string.Equals(x.DalamudProfileId, profileId, StringComparison.Ordinal) &&
                            !string.Equals(x.AccountId, account.Id, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (sameProfileSessions.Count > 0)
            {
                var details = string.Join("、", sameProfileSessions.Select(x =>
                    x.AccountName + " (PID " + x.GameProcessId + ")"));
                var answer = MessageBox.Show(this,
                    F("Another game process is currently using \"{0}\".\n\n{1}\n\nMultiple game processes will share this profile's plugin settings and VFS. Concurrent writes or conflicting settings may occur.\n\nContinue using this profile? To fully isolate the environments, clone the profile first.",
                        profile!.Name, details),
                    L("Profile In Use"), MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (answer != MessageBoxResult.Yes)
                    return;
            }
        }

        var manualPasswordRequired = !account.SavePassword;
        if (manualPasswordRequired)
        {
            var manualMessage = L("XIVLauncher has not saved a password for this account.\n\nEnhancer does not store or read your password. Open this account anyway so you can enter your password manually?");

            if (usesIsolatedProfile && launchMode != LaunchMode.WithoutDalamud)
            {
                manualMessage += "\n\n" + F("This account uses the isolated profile \"{0}\". In XIVLauncher, select \"Disable Dalamud\" from the menu next to the Login button before logging in; Enhancer will load this isolated profile after the game process starts, preventing the shared profile from loading first.", profile!.Name);
            }

            var answer = MessageBox.Show(this, manualMessage,
                L("No Saved Password"), MessageBoxButton.YesNo, MessageBoxImage.Question);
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
            using var launcherProcess = _loginService.StartSelectedAccount(
                candidate.ExecutablePath, account, out var reusedExistingLauncher,
                preferredLauncherProcessId, preferredLauncherProcessStartUtc);

            // If the preferred pending process disappeared between the status
            // check and attachment, the login service starts a dedicated process.
            // Reset the old wait state and track the newly started process normally.
            if (resumePendingLogin && !reusedExistingLauncher)
            {
                resumePendingLogin = false;
                _pendingTrackingAccounts.Remove(account.Id);
                _pendingLaunchProcesses.Remove(account.Id);
            }

            var launcherProcessId = launcherProcess.Id;
            var launcherStartUtc = launcherProcess.StartTime.ToUniversalTime();
            var loginRequestedUtc = DateTime.UtcNow;
            var expectedGameExecutablePath = _gamePathReader.ReadGameExecutablePath();

            if (reusedExistingLauncher && !resumePendingLogin)
                StatusTextBlock.Text = F("Using the existing XIVLauncher window for {0}.", account.UserName);

            _pendingTrackingAccounts.Add(account.Id);
            _pendingLaunchProcesses[account.Id] = (launcherProcessId, launcherStartUtc, candidate.ExecutablePath);

            if (manualPasswordRequired)
            {
                if (launcherUiMode != LaunchMode.Normal)
                {
                    var prepareProgress = new Progress<string>(message =>
                    {
                        if (_selectedAccount?.Id == account.Id)
                            StatusTextBlock.Text = L(message);
                    });

                    var prepared = await _launcherUiAutomationService.SelectLaunchModeAsync(
                        launcherProcess, launcherUiMode, prepareProgress,
                        expectedUserName: account.UserName);

                    if (!prepared)
                    {
                        _pendingTrackingAccounts.Remove(account.Id);
                        _pendingLaunchProcesses.Remove(account.Id);
                        RefreshAccountSessionStatuses();
                        MessageBox.Show(this,
                            F("Enhancer could not safely select the \"{0}\" mode in XIVLauncher.\n\nTo avoid loading the shared Dalamud profile before injecting the isolated profile, tracking and injection will not start.\n\nBefore clicking Login in XIVLauncher, manually select the correct mode from the menu next to the Login button.", L(launcherUiMode.ToDisplayName())),
                            L("Unable to Prepare Launch Mode"), MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                }

                StatusTextBlock.Text = usesIsolatedProfile
                    ? F("Opened {0} with \"Disable Dalamud\" preselected. Enter your password and log in; Enhancer will load the isolated profile \"{1}\" after the game starts.", account.UserName, profile!.Name)
                    : F("Opened {0} and prepared \"{1}\". Enter your password and log in through XIVLauncher.", account.UserName, L(launcherUiMode.ToDisplayName())); 

                if (!resumePendingLogin)
                {
                    StartGameSessionTracking(
                        account, launchMode, launcherProcessId, launcherStartUtc,
                        candidate.ExecutablePath, profileId, loginRequestedUtc,
                        expectedGameExecutablePath);
                }
                return;
            }

            StatusTextBlock.Text = usesIsolatedProfile
                ? F("Launching {0}, preparing to apply isolated plugin profile \"{1}\"...", account.UserName, profile!.Name)
                : F("Launching {0}, launch mode: {1}...", account.UserName, L(launchMode.ToDisplayName()));

            var progress = new Progress<string>(message =>
            {
                if (_selectedAccount?.Id == account.Id)
                    StatusTextBlock.Text = L(message);
            });

            var result = await _launcherUiAutomationService.ClickLoginAndHandleOtpAsync(
                launcherProcess, otpSecret, launcherUiMode, progress,
                expectedUserName: account.UserName);

            if (_selectedAccount?.Id == account.Id)
                StatusTextBlock.Text = L(result.Message);

            if (result.LoginFlowStarted)
            {
                // A previous login attempt may already have a tracker waiting on
                // this same launcher. Re-triggering Login must not create a second
                // background tracker for the same account/process pair.
                if (!resumePendingLogin)
                {
                    StartGameSessionTracking(
                        account, launchMode, launcherProcessId, launcherStartUtc,
                        candidate.ExecutablePath, profileId, loginRequestedUtc,
                        expectedGameExecutablePath);
                }
            }
            else if (!resumePendingLogin)
            {
                _pendingTrackingAccounts.Remove(account.Id);
                _pendingLaunchProcesses.Remove(account.Id);
                RefreshAccountSessionStatuses();
            }

            if (!result.LoginFlowStarted || result.RequiresManualAction)
            {
                MessageBox.Show(this, L(result.Message), L("Login confirmation required"),
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            if (!resumePendingLogin)
            {
                _pendingTrackingAccounts.Remove(account.Id);
                _pendingLaunchProcesses.Remove(account.Id);
            }
            StatusTextBlock.Text = F("Launch failed: {0}", ex.Message);
            MessageBox.Show(this, F("Launch failed: {0}", ex.Message), L("Unable to launch game"),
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
        string? dalamudProfileId,
        DateTime gameStartNotBeforeUtc,
        string? expectedGameExecutablePath)
    {
        _ = TrackGameSessionAsync(
            account, launchMode, launcherProcessId, launcherStartUtc,
            launcherExecutablePath, dalamudProfileId, gameStartNotBeforeUtc,
            expectedGameExecutablePath);
    }

    private async Task TrackGameSessionAsync(
        XivLauncherAccount account,
        LaunchMode launchMode,
        int launcherProcessId,
        DateTime launcherStartUtc,
        string launcherExecutablePath,
        string? dalamudProfileId,
        DateTime gameStartNotBeforeUtc,
        string? expectedGameExecutablePath)
    {
        try
        {
            var progress = new Progress<string>(message =>
            {
                if (_selectedAccount?.Id == account.Id)
                    StatusTextBlock.Text = L(message);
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
                progress,
                gameStartNotBeforeUtc: gameStartNotBeforeUtc,
                expectedGameExecutablePath: expectedGameExecutablePath);

            if (tracked.Count > 0)
            {
                // Persisted session identity is already available at this point.
                // Refresh immediately so the force-close/restart controls become
                // available even while an isolated Dalamud profile is injecting.
                await Dispatcher.InvokeAsync(RefreshAccountSessionStatuses);

                var autoStartFailures = LaunchProgramsWithGameStart(account);
                var injectionFailures = new List<int>();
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
                            injectionFailures.Add(session.GameProcessId);
                            var profileName = profile?.Name ?? dalamudProfileId;
                            var message = F(
                                "The game started, but the isolated Dalamud profile \"{0}\" failed to load.\n\n{1}\n\nThe game will not be closed automatically. Make sure the shared Dalamud profile is not loaded in-game, then check this profile's logs folder.",
                                profileName, injectionError.Message);

                            await Dispatcher.InvokeAsync(() =>
                            {
                                if (_selectedAccount?.Id == account.Id)
                                    StatusTextBlock.Text = F("Failed to load isolated Dalamud profile: {0}", injectionError.Message);

                                var errorDialog = new SelectableErrorDialog(
                                    L("Failed to load isolated plugin profile"),
                                    F("Account: {0}  Profile: {1}  Game PID: {2}", account.UserName, profileName, session.GameProcessId),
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
                        ? L("Shared settings")
                        : (_dalamudProfileService.FindProfile(_settings, dalamudProfileId)?.Name ?? L("Isolated profile"));
                    StatusTextBlock.Text = F(
                        "Tracked {0}'s FFXIV game process (PIDs: {1}; Plugin profile: {2}; Mode: {3}).",
                        account.UserName, pids, profileLabel, L(launchMode.ToDisplayName()));

                    if (injectionFailures.Count > 0)
                    {
                        StatusTextBlock.Text += Environment.NewLine + F(
                            "Dalamud injection failed for PID(s): {0}. The game remains open; see the error details and profile logs folder.",
                            string.Join(", ", injectionFailures));
                    }

                    if (autoStartFailures.Count > 0)
                    {
                        StatusTextBlock.Text += Environment.NewLine + string.Join(
                            Environment.NewLine,
                            autoStartFailures.Select(name =>
                                LocalizationService.FormatProgramLaunchFailure(name, _settings.Language)));
                    }
                }
            }
            else if (_selectedAccount?.Id == account.Id)
            {
                StatusTextBlock.Text = F(
                    "Started {0}'s XIVLauncher, but could not identify FFXIV.exe in its process tree within 15 minutes. No process record was created to avoid associating the game with the wrong account.",
                    account.UserName);
            }
        }
        catch (Exception ex)
        {
            if (_selectedAccount?.Id == account.Id)
                StatusTextBlock.Text = F("Failed to track FFXIV process: {0}", ex.Message);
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
        IReadOnlyList<TrackedGameSession> sessions,
        bool shouldRelaunch)
    {
        _pendingRestartAccountId = account.Id;
        _pendingRestartMode = launchMode;
        _pendingRestartShouldRelaunch = shouldRelaunch;
        _restartConfirmExpiresUtc = DateTime.UtcNow.AddSeconds(8);
        _restartConfirmTimer.Start();

        LoginSelectedAccountButton.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x8B, 0x45, 0x55));
        LoginSelectedAccountButton.BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xC0, 0x6A, 0x7A));
        RestartPromptTextBlock.Visibility = Visibility.Visible;
        StatusTextBlock.Text = LocalizationService.Translate(
            "Press the launch button again to close this account's existing game processes.", _settings.Language);
        UpdateRestartConfirmationCountdown(this, EventArgs.Empty);
    }

    private void UpdateRestartConfirmationCountdown(object? sender, EventArgs e)
    {
        var remaining = (int)Math.Ceiling((_restartConfirmExpiresUtc - DateTime.UtcNow).TotalSeconds);
        if (remaining <= 0)
        {
            ResetRestartConfirmation();
            return;
        }

        IReadOnlyList<TrackedGameSession> sessions = _pendingRestartAccountId is null
            ? Array.Empty<TrackedGameSession>()
            : _sessionTracker.GetActiveSessions(_pendingRestartAccountId);
        if (sessions.Count == 0)
        {
            ResetRestartConfirmation();
            return;
        }

        var language = _settings.Language;
        var details = string.Join(
            language is LocalizationService.Japanese or LocalizationService.TraditionalChinese ? "、" : ", ",
            sessions.Select(session =>
                $"PID {session.GameProcessId} / {LocalizationService.Translate(session.LaunchMode.ToDisplayName(), language)}"));
        var mode = LocalizationService.Translate(_pendingRestartMode.ToDisplayName(), language);
        LoginSelectedAccountButton.Content = LocalizationService.FormatRestartButton(
            remaining, _pendingRestartShouldRelaunch, language);
        RestartPromptTextBlock.Text = LocalizationService.FormatRestartPrompt(
            details, mode, _pendingRestartShouldRelaunch, language);
        RestartPromptTextBlock.Visibility = Visibility.Visible;
    }

    private void ResetRestartConfirmation()
    {
        _restartConfirmTimer.Stop();
        _pendingRestartAccountId = null;
        _pendingRestartShouldRelaunch = false;
        _restartConfirmExpiresUtc = DateTime.MinValue;
        LoginSelectedAccountButton.Content = L("Launch Game");
        LoginSelectedAccountButton.ClearValue(System.Windows.Controls.Control.BackgroundProperty);
        LoginSelectedAccountButton.ClearValue(System.Windows.Controls.Control.BorderBrushProperty);
        RestartPromptTextBlock.Text = string.Empty;
        RestartPromptTextBlock.Visibility = Visibility.Collapsed;
        if (IsLoaded)
            LoginSelectedAccountButton.Content = LocalizationService.Translate("Launch Game", _settings.Language);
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

        foreach (var account in _accounts)
            account.SessionStatus = GetLocalizedSessionStatus(account);

        AccountsListBox.Items.Refresh();
        if (_selectedAccount is not null)
            UpdateGameSessionDisplay(_selectedAccount);
    }

    private void UpdateGameSessionDisplay(XivLauncherAccount account)
    {
        var sessions = _sessionTracker.GetActiveSessions(account.Id);
        if (sessions.Count == 0)
        {
            GameSessionTextBlock.Text = LocalizationService.Translate(
                _pendingTrackingAccounts.Contains(account.Id)
                    ? "Waiting for this account's FFXIV game process to start..."
                    : "No game process tracked by Enhancer.",
                _settings.Language);
            return;
        }

        GameSessionTextBlock.Text = string.Join(Environment.NewLine, sessions.Select(x =>
            LocalizationService.Format(
                "FFXIV Running · PID {0} · {1} · {2}",
                _settings.Language,
                x.GameProcessId,
                LocalizationService.Translate(x.LaunchMode.ToDisplayName(), _settings.Language),
                x.StartedUtc.ToLocalTime().ToString("yyyy/MM/dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture))));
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
                    account.OtpStatus = GetLocalizedOtpStatus(account);
                    account.SessionStatus = GetLocalizedSessionStatus(account);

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

            AccountCountTextBlock.Text = LocalizationService.Format("Synced {0} account(s)", _settings.Language, _accounts.Count);
            AccountEmptyTextBlock.Visibility = _accounts.Count == 0
                ? Visibility.Visible : Visibility.Collapsed;

            if (_selectedAccount is not null)
                UpdateSelectedAccountPanel();

            StatusTextBlock.Text = LocalizationService.Format(
                "Synced {0} account(s). Account passwords remain managed by XIVLauncher.",
                _settings.Language,
                _accounts.Count);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = F("Failed to read the XIVLauncher account list: {0}", ex.Message);
        }
    }

    private void AccountsListBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_isSyncingAccounts)
            return;

        ResetRestartConfirmation();
        var selected = AccountsListBox.SelectedItem as XivLauncherAccount;
        if (selected is null)
        {
            ClearSelectedAccount();
            return;
        }

        if (_selectedAccount is null)
        {
            _selectedAccount = selected;
            UpdateSelectedAccountPanel();
            ShowAccountDetailsPanel();
            return;
        }

        if (string.Equals(_selectedAccount.Id, selected.Id, StringComparison.OrdinalIgnoreCase))
        {
            _accountDetailsTransitionVersion++;
            AccountDetailsPanel.BeginAnimation(UIElement.OpacityProperty, null);
            AccountDetailsPanel.Opacity = 1;
            AccountDetailsTranslation.BeginAnimation(TranslateTransform.XProperty, null);
            AccountDetailsTranslation.X = 0;
            _selectedAccount = selected;
            UpdateSelectedAccountPanel();
            return;
        }

        SwitchAccountDetailsPanel(selected);
    }

    private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        UpdateOtpDeleteArmedState(e, isKeyDown: true);

        // On Windows, the PrtScn key can fall back to legacy full-screen capture
        // while an elevated application owns focus. Forward the bare key press to
        // Windows' native screen-clipping URI through Explorer, which opens the
        // standard Snipping Tool overlay. Win+Shift+S remains entirely native.
        var isPrintScreen = e.Key == Key.PrintScreen || e.SystemKey == Key.PrintScreen;
        var hasModifiers = (Keyboard.Modifiers &
            (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift | ModifierKeys.Windows)) != ModifierKeys.None;
        if (!isPrintScreen || hasModifiers || e.IsRepeat)
            return;

        e.Handled = true;
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = "ms-screenclip:",
                UseShellExecute = true
            };

            Process.Start(startInfo)?.Dispose();
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = LocalizationService.Format(
                "Windows screen clipping could not be opened: {0}",
                _settings.Language,
                ex.Message);
        }
    }

    private void MainWindow_PreviewKeyUp(object sender, KeyEventArgs e) =>
        UpdateOtpDeleteArmedState(e, isKeyDown: false);

    private void MainWindow_Deactivated(object? sender, EventArgs e) =>
        SetOtpDeleteArmedVisual(armed: false);

    private void UpdateOtpDeleteArmedState() =>
        SetOtpDeleteArmedVisual(
            (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) ==
            (ModifierKeys.Control | ModifierKeys.Shift));

    private void UpdateOtpDeleteArmedState(KeyEventArgs e, bool isKeyDown)
    {
        var modifiers = Keyboard.Modifiers;
        if (e.Key is Key.LeftCtrl or Key.RightCtrl)
            modifiers = isKeyDown ? modifiers | ModifierKeys.Control : modifiers & ~ModifierKeys.Control;
        if (e.Key is Key.LeftShift or Key.RightShift)
            modifiers = isKeyDown ? modifiers | ModifierKeys.Shift : modifiers & ~ModifierKeys.Shift;

        SetOtpDeleteArmedVisual(
            (modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) ==
            (ModifierKeys.Control | ModifierKeys.Shift));
    }

    private void SetOtpDeleteArmedVisual(bool armed)
    {
        if (DeleteOtpButton is null)
            return;

        var isLight = ThemeService.CurrentTheme == ThemeService.Light;
        Color background;
        Color border;
        Color foreground;

        if (!DeleteOtpButton.IsEnabled)
        {
            background = isLight
                ? Color.FromRgb(0xF1, 0xF5, 0xF9)
                : Color.FromRgb(0x25, 0x2D, 0x3C);
            border = isLight
                ? Color.FromRgb(0xCB, 0xD5, 0xE1)
                : Color.FromRgb(0x4B, 0x55, 0x63);
            foreground = isLight
                ? Color.FromRgb(0x64, 0x74, 0x8B)
                : Color.FromRgb(0x9C, 0xA3, 0xAF);
        }
        else if (armed)
        {
            background = Color.FromRgb(0x8B, 0x3F, 0x55);
            border = Color.FromRgb(0xF0, 0x8A, 0xA0);
            foreground = Colors.White;
        }
        else if (isLight)
        {
            // Pale rose surface with dark burgundy text for Light theme.
            background = Color.FromRgb(0xFF, 0xF1, 0xF2);
            border = Color.FromRgb(0xFC, 0xA5, 0xA5);
            foreground = Color.FromRgb(0x9F, 0x12, 0x39);
        }
        else
        {
            background = Color.FromRgb(0x3A, 0x25, 0x2E);
            border = Color.FromRgb(0x88, 0x50, 0x5E);
            foreground = Color.FromRgb(0xF0, 0xC2, 0xCC);
        }

        DeleteOtpButton.Background = new SolidColorBrush(background);
        DeleteOtpButton.BorderBrush = new SolidColorBrush(border);
        DeleteOtpButton.Foreground = new SolidColorBrush(foreground);
    }

    private TranslateTransform AccountDetailsTranslation =>
        (TranslateTransform)AccountDetailsPanel.RenderTransform;

    private double GetAccountDetailsPanelWidth() =>
        Math.Clamp(AccountsLayoutGrid.ActualWidth * 0.48, 400, 540);

    private void AccountsLayoutGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (AccountDetailsPanel.Visibility != Visibility.Visible)
            return;

        var panelWidth = GetAccountDetailsPanelWidth();
        AccountDetailsPanel.Width = panelWidth;
        AccountDetailsPanel.MaxWidth = panelWidth;
    }

    private void WarmUpAccountDetailsPanel()
    {
        // Realize the right-hand panel once after the main window has completed
        // its first layout. This prevents the first account selection from
        // paying the entire ScrollViewer/template measurement cost during the
        // visible transition.
        var panel = AccountDetailsPanel;
        panel.BeginAnimation(FrameworkElement.WidthProperty, null);
        panel.BeginAnimation(UIElement.OpacityProperty, null);
        AccountDetailsTranslation.BeginAnimation(TranslateTransform.XProperty, null);

        panel.Visibility = Visibility.Visible;
        panel.Width = double.NaN;
        panel.Width = GetAccountDetailsPanelWidth();
        panel.MaxWidth = panel.Width;
        panel.Opacity = 0;
        AccountDetailsTranslation.X = 0;
        AccountsLayoutGrid.UpdateLayout();
        panel.UpdateLayout();

        panel.Visibility = Visibility.Collapsed;
        panel.Width = 0;
        panel.MaxWidth = 0;
        panel.Opacity = 0;
        AccountDetailsTranslation.X = 26;
        AccountsLayoutGrid.UpdateLayout();
    }

    private void ShowAccountDetailsPanel()
    {
        ++_accountDetailsTransitionVersion;
        var panel = AccountDetailsPanel;
        var translation = AccountDetailsTranslation;

        panel.BeginAnimation(FrameworkElement.WidthProperty, null);
        panel.BeginAnimation(UIElement.OpacityProperty, null);
        translation.BeginAnimation(TranslateTransform.XProperty, null);
        panel.Visibility = Visibility.Visible;
        panel.Width = double.NaN;
        panel.Width = GetAccountDetailsPanelWidth();
        panel.MaxWidth = panel.Width;
        panel.Opacity = 0;
        translation.X = 26;

        // Force the panel's final layout before animating only its visual
        // transform and opacity; no per-frame width re-measure is performed.
        AccountsLayoutGrid.UpdateLayout();
        panel.UpdateLayout();
        var duration = new Duration(TimeSpan.FromMilliseconds(170));
        panel.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, duration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
        translation.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(26, 0, duration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
    }

    private void HideAccountDetailsPanel()
    {
        var transition = ++_accountDetailsTransitionVersion;
        var panel = AccountDetailsPanel;
        if (panel.Visibility == Visibility.Collapsed)
            return;

        var translation = AccountDetailsTranslation;
        panel.BeginAnimation(UIElement.OpacityProperty, null);
        translation.BeginAnimation(TranslateTransform.XProperty, null);

        var duration = new Duration(TimeSpan.FromMilliseconds(140));
        var fadeOut = new DoubleAnimation(panel.Opacity, 0, duration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        fadeOut.Completed += (_, _) =>
        {
            if (transition != _accountDetailsTransitionVersion)
                return;

            panel.BeginAnimation(UIElement.OpacityProperty, null);
            translation.BeginAnimation(TranslateTransform.XProperty, null);
            panel.Width = 0;
            panel.MaxWidth = 0;
            panel.Opacity = 0;
            translation.X = 26;
            panel.Visibility = Visibility.Collapsed;
        };
        panel.BeginAnimation(UIElement.OpacityProperty, fadeOut);
        translation.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(translation.X, 26, duration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        });
    }

    private void SwitchAccountDetailsPanel(XivLauncherAccount account)
    {
        var transition = ++_accountDetailsTransitionVersion;
        var panel = AccountDetailsPanel;
        if (panel.Visibility != Visibility.Visible)
        {
            _selectedAccount = account;
            UpdateSelectedAccountPanel();
            ShowAccountDetailsPanel();
            return;
        }

        var translation = AccountDetailsTranslation;
        var startOpacity = panel.Opacity;
        var startX = translation.X;
        panel.BeginAnimation(UIElement.OpacityProperty, null);
        translation.BeginAnimation(TranslateTransform.XProperty, null);
        var duration = new Duration(TimeSpan.FromMilliseconds(130));
        var fadeOut = new DoubleAnimation(startOpacity, 0, duration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        fadeOut.Completed += (_, _) =>
        {
            if (transition != _accountDetailsTransitionVersion)
                return;

            panel.BeginAnimation(UIElement.OpacityProperty, null);
            translation.BeginAnimation(TranslateTransform.XProperty, null);
            panel.Opacity = 0;
            translation.X = 24;
            _selectedAccount = account;
            UpdateSelectedAccountPanel();

            var slideDuration = new Duration(TimeSpan.FromMilliseconds(170));
            var fadeIn = new DoubleAnimation(0, 1, slideDuration)
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            fadeIn.Completed += (_, _) =>
            {
                if (transition != _accountDetailsTransitionVersion)
                    return;
                panel.BeginAnimation(UIElement.OpacityProperty, null);
                translation.BeginAnimation(TranslateTransform.XProperty, null);
                panel.Opacity = 1;
                translation.X = 0;
            };
            panel.BeginAnimation(UIElement.OpacityProperty, fadeIn);
            translation.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(24, 0, slideDuration)
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
        };
        panel.BeginAnimation(UIElement.OpacityProperty, fadeOut);
        translation.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(startX, -18, duration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        });
    }

    private string GetLocalizedOtpStatus(XivLauncherAccount account)
    {
        var source = _otpSecretStore.HasSecret(account.Id)
            ? "OTP secret configured"
            : account.UseOtp ? "OTP enabled (manual entry available)" : "OTP is not enabled in XIVLauncher";
        return LocalizationService.Translate(source, _settings.Language);
    }

    private string GetLocalizedSessionStatus(XivLauncherAccount account)
    {
        var sessions = _sessionTracker.GetActiveSessions(account.Id);
        if (sessions.Count == 0)
        {
            var source = _pendingTrackingAccounts.Contains(account.Id)
                ? "Logging in; waiting for the game process..."
                : "No game process is running";
            return LocalizationService.Translate(source, _settings.Language);
        }

        var pids = string.Join(", ", sessions.Select(x =>
            LocalizationService.Format("PID {0}", _settings.Language, x.GameProcessId)));
        return LocalizationService.Format("FFXIV Running · {0}", _settings.Language, pids);
    }

    private void ApplyMainWindowLocalization()
    {
        LocalizationService.Apply(this, _settings.Language);
        RefreshLocalizedAccountPanelTexts();
    }

    private void RefreshLocalizedAccountPanelTexts()
    {
        // Rebuild programmatically generated strings after the XAML translation
        // pass. They are not static XAML labels and must not be translated by
        // replacing the selected account's values with stale source text.
        SetOtpPanelVisibility(OtpSettingsPanel.Visibility == Visibility.Visible);
        UpdateOtpDeleteArmedState();
        AccountCountTextBlock.Text = LocalizationService.Format("Synced {0} account(s)", _settings.Language, _accounts.Count);

        foreach (var account in _accounts)
        {
            account.OtpStatus = GetLocalizedOtpStatus(account);
            account.SessionStatus = GetLocalizedSessionStatus(account);
        }
        AccountsListBox.Items.Refresh();

        if (_selectedAccount is not null)
        {
            UpdateSelectedAccountSummary();
            UpdateGameSessionDisplay(_selectedAccount);
            UpdateDalamudProfileHint();
            RefreshOtpPreview();
        }
    }

    private void UpdateSelectedAccountPanel()
    {
        if (_selectedAccount is null)
            return;

        LoginSelectedAccountButton.IsEnabled = _selectedCandidate is not null;
        RefreshDalamudProfileSelector();
        SetOtpPanelVisibility(false);
        AddOtpAccountButton.IsEnabled = true;
        DeleteOtpButton.IsEnabled = _otpSecretStore.HasSecret(_selectedAccount.Id);
        UpdateOtpDeleteArmedState();
        RefreshOtpPreview();
        UpdateGameSessionDisplay(_selectedAccount);
        RefreshLocalizedAccountPanelTexts();
    }

    private void UpdateSelectedAccountSummary()
    {
        if (_selectedAccount is null)
            return;

        var language = _settings.Language;
        SelectedAccountTextBlock.Text =
            _selectedAccount.DisplayName + "\n" +
            LocalizationService.Format(
                "Account: {0}\nXIVLauncher password saved: {1}\nXIVLauncher OTP: {2}\nSteam service account: {3}",
                language,
                _selectedAccount.UserName,
                LocalizationService.Translate(_selectedAccount.SavePassword ? "Yes" : "No", language),
                LocalizationService.Translate(_selectedAccount.UseOtp ? "Enabled" : "Disabled", language),
                LocalizationService.Translate(_selectedAccount.UseSteamServiceAccount ? "Yes" : "No", language));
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
        var language = _settings.Language;
        if (_selectedAccount is null)
        {
            DalamudProfileHintTextBlock.Text = LocalizationService.Translate(
                "Select an account first, then choose the Dalamud plugin profile for that account.",
                language);
            return;
        }

        var profileId = _dalamudProfileService.GetAssignedProfileId(_settings, _selectedAccount.Id);
        if (string.IsNullOrWhiteSpace(profileId))
        {
            DalamudProfileHintTextBlock.Text = LocalizationService.Translate(
                "Shared settings: use XIVLauncher's current plugins, settings, and shared folders.",
                language);
            return;
        }

        var profile = _dalamudProfileService.FindProfile(_settings, profileId);
        DalamudProfileHintTextBlock.Text = profile is null
            ? LocalizationService.Translate("This profile could not be found. Reverted to shared settings.", language)
            : LocalizationService.Format(
                "Isolated environment: {0}. During login, XIVLauncher will be instructed not to load shared Dalamud. Enhancer will then load this profile into the account's game process. Installed plugins, standard devPlugins, plugin settings, UI, and VFS will all use this isolated data.",
                language,
                profile.Name);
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
            StatusTextBlock.Text = F("Assigned {0} to the Dalamud plugin profile.", _selectedAccount.UserName);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, L(ex.Message), L("Unable to change plugin profile"),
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
        StatusTextBlock.Text = L("Dalamud profile updated. Account profile assignments have been preserved.");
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
            StatusTextBlock.Text = F("Copied {0}'s OTP code.", _selectedAccount.UserName);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = F("Unable to copy OTP: {0}", ex.Message);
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
            account.OtpStatus = L("OTP secret saved");
            AccountsListBox.Items.Refresh();
            DeleteOtpButton.IsEnabled = true;
            RefreshOtpPreview();
            StatusTextBlock.Text = F("Account info saved for {0}. OTP codes will be generated automatically.", account.UserName);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, L(ex.Message), L("Unable to Save Account Info"),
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
            StatusTextBlock.Text = LocalizationService.Translate("To prevent accidental deletion, hold Ctrl + Shift while clicking Delete.", _settings.Language);
            return;
        }

        // Snapshot the target so the destructive action stays attached to the
        // account shown when the user initiated deletion.
        var account = _selectedAccount;
        var accountId = account.Id;
        var accountName = account.UserName;

        var answer = MessageBox.Show(this,
            LocalizationService.FormatOtpDeleteConfirmation(accountName, _settings.Language),
            LocalizationService.Translate("Confirm OTP Secret Deletion", _settings.Language), MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
        {
            UpdateOtpDeleteArmedState();
            return;
        }

        // Re-check after confirmation: Ctrl+Shift must still be held when
        // the deletion is actually executed.
        if ((Keyboard.Modifiers & requiredModifiers) != requiredModifiers)
        {
            StatusTextBlock.Text = LocalizationService.Translate("Deletion cancelled. Hold Ctrl + Shift until the deletion is executed.", _settings.Language);
            return;
        }

        try
        {
            _otpSecretStore.DeleteSecret(accountId);
            account.OtpStatus = account.UseOtp
                ? L("OTP enabled (manual entry available)") : L("OTP is not enabled in XIVLauncher");
            AccountsListBox.Items.Refresh();
            if (_selectedAccount?.Id == accountId)
                DeleteOtpButton.IsEnabled = false;
            RefreshOtpPreview();
            StatusTextBlock.Text = F("Deleted the OTP secret for account {0}.", accountName);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, L(ex.Message), L("Unable to delete OTP secret"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ClearSelectedAccount()
    {
        _selectedAccount = null;
        HideAccountDetailsPanel();
        SelectedAccountTextBlock.Text = LocalizationService.Translate("Select an account on the left", _settings.Language);
        GameSessionTextBlock.Text = LocalizationService.Translate("No account selected.", _settings.Language);
        OtpCodeTextBlock.Text = "------";
        OtpCountdownTextBlock.Text = LocalizationService.Translate("OTP is not configured", _settings.Language);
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
                OtpCountdownTextBlock.Text = LocalizationService.Translate(
                    _selectedAccount.UseOtp
                        ? "Secret not saved; enter the code manually during login"
                        : "OTP is not configured",
                    _settings.Language);
                OtpCountdownProgressBar.Value = 0;
                CopyOtpButton.IsEnabled = false;
                DeleteOtpButton.IsEnabled = false;
                return;
            }

            OtpCodeTextBlock.Text = TotpGenerator.Generate(secret);
            var remaining = 30 - (DateTimeOffset.UtcNow.ToUnixTimeSeconds() % 30);
            OtpCountdownTextBlock.Text = LocalizationService.Format(
                "{0} seconds until refresh", _settings.Language, remaining);
            OtpCountdownProgressBar.Value = remaining;
            CopyOtpButton.IsEnabled = true;
            DeleteOtpButton.IsEnabled = true;
        }
        catch (Exception ex)
        {
            OtpCodeTextBlock.Text = L("Error");
            OtpCountdownTextBlock.Text = L(ex.Message);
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
            StatusTextBlock.Text = L("Checking for Enhancer updates...");
            var update = await _updateService.CheckForUpdateAsync();

            if (!update.HasUpdate)
            {
                StatusTextBlock.Text = F("You are up to date (v{0}).", update.CurrentVersion);
                MessageBox.Show(owner, F("Version v{0} is up to date.", update.CurrentVersion),
                    L("Check for updates"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            await ShowUpdatePromptAsync(owner, update);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = F("Update failed: {0}", ex.Message);
            MessageBox.Show(owner, F("Update failed. Your current installation has not been changed.\n\n{0}", ex.Message),
                L("Update Failed"), MessageBoxButton.OK, MessageBoxImage.Warning);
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
                StatusTextBlock.Text = F("Skipped v{0}; you will be notified again when a newer version is available.", update.LatestVersion);
                break;

            case UpdatePromptChoice.NeverRemind:
                _settings.AutoCheckForUpdates = false;
                SaveSettings();
                if (owner is LauncherSettingsWindow neverSettingsWindow)
                    neverSettingsWindow.SetAutoCheckForUpdates(false);
                StatusTextBlock.Text = L("Automatic update notifications at startup have been disabled. You can still check for updates manually in Settings."); 
                break;

            default:
                StatusTextBlock.Text = F("Keeping the current version v{0}.", update.CurrentVersion);
                break;
        }
    }

    private async Task DownloadAndInstallUpdateAsync(Window owner, UpdateCheckResult update)
    {
        try
        {
            StatusTextBlock.Text = L("Downloading update...");
            var progress = new Progress<double>(value =>
                StatusTextBlock.Text = F("Downloading update... {0:P0}", value));

#if BETA_BUILD
            var updatePath = await _updateService.DownloadAndVerifyUpdateAsync(update, progress);
            StatusTextBlock.Text = L("Download complete and SHA-256 verified. Applying the update and restarting...");
            _updateService.StartSelfUpdateAndExit(updatePath);
#else
            var installerPath = await _updateService.DownloadAndVerifyInstallerAsync(update, progress);
            StatusTextBlock.Text = L("Download complete and SHA-256 verified. Starting the installer...");
            _updateService.StartInstallerAndExit(installerPath);
#endif
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = F("Update failed: {0}", ex.Message);
            MessageBox.Show(owner, F("Update failed. Your current installation has not been changed.\n\n{0}", ex.Message),
                L("Update Failed"), MessageBoxButton.OK, MessageBoxImage.Warning);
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
            StatusTextBlock.Text = F("Unable to save settings: {0}", ex.Message);
        }
    }
}
