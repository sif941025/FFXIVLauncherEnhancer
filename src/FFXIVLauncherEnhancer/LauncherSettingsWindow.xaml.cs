using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Input;
using Microsoft.Win32;
using FFXIVLauncherEnhancer.Models;
using FFXIVLauncherEnhancer.Services;

namespace FFXIVLauncherEnhancer;

public partial class LauncherSettingsWindow : Window
{
    private sealed record ThemeOption(string Value, string DisplayName);
    public static readonly DependencyProperty ShortcutDeleteUnlockedProperty =
        DependencyProperty.Register(nameof(ShortcutDeleteUnlocked), typeof(bool), typeof(LauncherSettingsWindow), new PropertyMetadata(false));

    public bool ShortcutDeleteUnlocked
    {
        get => (bool)GetValue(ShortcutDeleteUnlockedProperty);
        private set => SetValue(ShortcutDeleteUnlockedProperty, value);
    }

    private readonly LauncherLocator _launcherLocator = new();
    private readonly Func<Window, Task<LauncherCandidate?>>? _installLauncherAsync;
    private readonly Func<Window, Task>? _checkForUpdatesAsync;
    private readonly Action? _syncAccounts;
    private readonly Func<Window, Task>? _installBetaAsync;
    private readonly Func<Window, Task>? _rollbackStableAsync;
    private readonly Func<Window, Task>? _runFakeLaunchAsync;
    private readonly ObservableCollection<QuickLinkSetting> _builtInLinks = [];
    private readonly ObservableCollection<QuickLinkSetting> _customLinks = [];

    public string? SelectedLauncherPath { get; private set; }
    public bool CloseLauncherAfterGameExit { get; private set; }
    public bool AutoCheckForUpdates { get; private set; } = true;
    public bool EnableBetaChannel { get; private set; }
    public string SelectedLanguage { get; private set; } = LocalizationService.English;
    public string SelectedTheme { get; private set; } = ThemeService.Dark;
    private readonly string _initialTheme;
    private bool _themeCommitted;
    public IReadOnlyList<QuickLinkSetting> BuiltInQuickLinks { get; private set; } = [];
    public IReadOnlyList<QuickLinkSetting> CustomQuickLinks { get; private set; } = [];

    public LauncherSettingsWindow(
        string? currentPath,
        bool closeLauncherAfterGameExit,
        IEnumerable<QuickLinkSetting>? builtInQuickLinks,
        IEnumerable<QuickLinkSetting>? customQuickLinks,
        Func<Window, Task<LauncherCandidate?>>? installLauncherAsync,
        Func<Window, Task>? checkForUpdatesAsync,
        Action? syncAccounts = null,
        bool autoCheckForUpdates = true,
        bool focusQuickLinks = false,
        Func<Window, Task>? installBetaAsync = null,
        Func<Window, Task>? rollbackStableAsync = null,
        bool isBetaBuild = false,
        bool enableBetaChannel = false,
        bool hasRollbackBackup = false,
        string? rollbackBackupStatus = null,
        string? language = null,
        string? theme = null,
        Func<Window, Task>? runFakeLaunchAsync = null)
    {
        InitializeComponent();
        WindowIconHelper.TryApply(this);
        SelectedLanguage = LocalizationService.Normalize(language);
        LanguageComboBox.SelectedValue = SelectedLanguage;
        SelectedTheme = ThemeService.Normalize(theme);
        _initialTheme = SelectedTheme;
        ThemeComboBox.SelectedValuePath = nameof(ThemeOption.Value);
        RefreshThemeOptions();
        Closed += (_, _) =>
        {
            if (!_themeCommitted)
                ThemeService.Apply(_initialTheme);
        };
        UpdateQuickLinkEntryMode();

        LauncherPathTextBox.Text = currentPath ?? string.Empty;
        CloseLauncherAfterGameExitCheckBox.IsChecked = closeLauncherAfterGameExit;
        AutoCheckForUpdatesCheckBox.IsChecked = autoCheckForUpdates;
        AutoCheckForUpdates = autoCheckForUpdates;
        EnableBetaChannelCheckBox.IsChecked = enableBetaChannel;
        EnableBetaChannel = enableBetaChannel;
        StableBetaChannelPanel.Visibility = isBetaBuild ? Visibility.Collapsed : Visibility.Visible;
        BetaRollbackPanel.Visibility = isBetaBuild ? Visibility.Visible : Visibility.Collapsed;
        InstallBetaButton.IsEnabled = enableBetaChannel;
        RollbackBackupStatusTextBlock.Text = rollbackBackupStatus ??
            LocalizationService.Translate(
                "No valid Stable backup was found. Enable Beta from Stable Settings and complete the backup first.",
                SelectedLanguage);
        RollbackToStableButton.IsEnabled = hasRollbackBackup;
        _installLauncherAsync = installLauncherAsync;
        _checkForUpdatesAsync = checkForUpdatesAsync;
        _syncAccounts = syncAccounts;
        _installBetaAsync = installBetaAsync;
        _rollbackStableAsync = rollbackStableAsync;
        _runFakeLaunchAsync = runFakeLaunchAsync;

        // Built-in shortcuts are retired from the UI. Keep their settings disabled
        // so only shortcuts explicitly added in the unified list appear on the main screen.
        foreach (var defaultItem in QuickLinkSetting.CreateBuiltInDefaults())
        {
            var retired = defaultItem.Clone();
            retired.UrlMode = "Disabled";
            _builtInLinks.Add(retired);
        }

        if (customQuickLinks is not null)
        {
            foreach (var link in customQuickLinks)
            {
                var visible = link.Clone();
                visible.Name = LocalizeShortcutName(visible.Name);
                _customLinks.Add(visible);
            }
        }

        CustomLinksListBox.ItemsSource = _customLinks;

        Loaded += (_, _) =>
        {
            LocalizationService.Apply(this, SelectedLanguage);
            if (focusQuickLinks)
            {
                SettingsCategoryTabs.SelectedItem = ShortcutsSettingsTab;
                SettingsScrollViewer.ScrollToEnd();
            }
        };
    }

    public void SetAutoCheckForUpdates(bool enabled)
    {
        AutoCheckForUpdates = enabled;
        AutoCheckForUpdatesCheckBox.IsChecked = enabled;
    }

    private void LanguageComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded)
            return;

        SelectedLanguage = LocalizationService.Normalize(LanguageComboBox.SelectedValue?.ToString());
        LocalizationService.Apply(this, SelectedLanguage);
        RefreshThemeOptions();
    }

    private void RefreshThemeOptions()
    {
        var selectedTheme = ThemeService.Normalize(
            ThemeComboBox.SelectedValue?.ToString() ?? SelectedTheme);

        ThemeComboBox.ItemsSource = ThemeService.AvailableThemes
            .Select(value => new ThemeOption(
                value,
                LocalizationService.Translate(value, SelectedLanguage)))
            .ToArray();

        ThemeComboBox.SelectedValue = selectedTheme;
    }

    private void ThemeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded)
            return;

        SelectedTheme = ThemeService.Normalize(ThemeComboBox.SelectedValue?.ToString());
        ThemeService.Apply(SelectedTheme);
    }

    private async void StartFakeLaunchTestButton_Click(object sender, RoutedEventArgs e)
    {
        if (_runFakeLaunchAsync is null)
            return;

        StartFakeLaunchTestButton.IsEnabled = false;
        try
        {
            await _runFakeLaunchAsync(this);
        }
        finally
        {
            StartFakeLaunchTestButton.IsEnabled = true;
        }
    }

    private void LauncherSettingsWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var modifiers = Keyboard.Modifiers;
        if (e.Key is Key.LeftCtrl or Key.RightCtrl)
            modifiers |= ModifierKeys.Control;
        if (e.Key is Key.LeftShift or Key.RightShift)
            modifiers |= ModifierKeys.Shift;
        ShortcutDeleteUnlocked = (modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) ==
                                 (ModifierKeys.Control | ModifierKeys.Shift);
    }

    private void LauncherSettingsWindow_PreviewKeyUp(object sender, KeyEventArgs e)
    {
        var modifiers = Keyboard.Modifiers;
        if (e.Key is Key.LeftCtrl or Key.RightCtrl)
            modifiers &= ~ModifierKeys.Control;
        if (e.Key is Key.LeftShift or Key.RightShift)
            modifiers &= ~ModifierKeys.Shift;
        ShortcutDeleteUnlocked = (modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) ==
                                 (ModifierKeys.Control | ModifierKeys.Shift);
    }

    private void LauncherSettingsWindow_Deactivated(object? sender, EventArgs e) =>
        ShortcutDeleteUnlocked = false;

    private void BetaChannelCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        InstallBetaButton.IsEnabled = EnableBetaChannelCheckBox.IsChecked == true;
    }

    private async void InstallBetaButton_Click(object sender, RoutedEventArgs e)
    {
        if (EnableBetaChannelCheckBox.IsChecked != true)
        {
            MessageBox.Show(this,
                LocalizationService.Translate("Enable the Beta channel first.", SelectedLanguage),
                LocalizationService.Translate("Beta Channel", SelectedLanguage),
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (_installBetaAsync is null)
            return;

        InstallBetaButton.IsEnabled = false;
        try
        {
            await _installBetaAsync(this);
        }
        finally
        {
            InstallBetaButton.IsEnabled = EnableBetaChannelCheckBox.IsChecked == true;
        }
    }

    private async void RollbackToStableButton_Click(object sender, RoutedEventArgs e)
    {
        if (_rollbackStableAsync is null)
            return;

        RollbackToStableButton.IsEnabled = false;
        try
        {
            await _rollbackStableAsync(this);
        }
        finally
        {
            RollbackToStableButton.IsEnabled = true;
        }
    }

    private async void DetectButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var result = _launcherLocator.Detect(LauncherPathTextBox.Text);
            if (result.BestCandidate is null)
            {
                if (_installLauncherAsync is not null)
                {
                    var installed = await _installLauncherAsync(this);
                    if (installed is not null)
                        LauncherPathTextBox.Text = installed.ExecutablePath;
                    else
                        MessageBox.Show(this,
                            LocalizationService.Translate(
                                "XIVLauncher was not found. Try again later or select the executable manually.",
                                SelectedLanguage),
                            LocalizationService.Translate("Auto Detect", SelectedLanguage),
                            MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    MessageBox.Show(this,
                        LocalizationService.Translate("XIVLauncher.exe was not found. Use Browse to select it.", SelectedLanguage),
                        LocalizationService.Translate("Auto Detect", SelectedLanguage),
                        MessageBoxButton.OK, MessageBoxImage.Information);
                }

                return;
            }

            LauncherPathTextBox.Text = result.BestCandidate.ExecutablePath;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this,
                LocalizationService.Format("Detection failed: {0}", SelectedLanguage, ex.Message),
                LocalizationService.Translate("Auto Detect", SelectedLanguage),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void BrowseButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = LocalizationService.Translate("Select XIVLauncher.exe", SelectedLanguage),
            Filter = "XIVLauncher (XIVLauncher.exe)|XIVLauncher.exe|Executable (*.exe)|*.exe",
            CheckFileExists = true,
            Multiselect = false,
            FileName = "XIVLauncher.exe"
        };

        if (dialog.ShowDialog(this) == true)
            LauncherPathTextBox.Text = dialog.FileName;
    }

    private void OpenFolderButton_Click(object sender, RoutedEventArgs e)
    {
        var path = LauncherPathTextBox.Text.Trim();
        var directory = File.Exists(path) ? Path.GetDirectoryName(path) : null;
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            MessageBox.Show(this,
                LocalizationService.Translate("The specified location does not exist.", SelectedLanguage),
                LocalizationService.Translate("Open Folder", SelectedLanguage),
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = $"\"{directory}\"",
            UseShellExecute = true
        });
    }

    private void SyncAccountsNowButton_Click(object sender, RoutedEventArgs e)
    {
        if (_syncAccounts is null)
            return;

        _syncAccounts.Invoke();
        SyncAccountsNowButton.Content = LocalizationService.Translate("Sync XIVLauncher Accounts", SelectedLanguage);
    }

    private async void CheckForUpdatesButton_Click(object sender, RoutedEventArgs e)
    {
        if (_checkForUpdatesAsync is null)
            return;

        CheckForUpdatesButton.IsEnabled = false;
        try
        {
            await _checkForUpdatesAsync(this);
        }
        finally
        {
            CheckForUpdatesButton.IsEnabled = true;
        }
    }

    private void CustomLinksListBox_PreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        var listScrollViewer = FindVisualChild<ScrollViewer>(CustomLinksListBox);
        if (listScrollViewer is null)
            return;

        // Keep the ListBox's own scrolling when its content actually overflows.
        var canScrollList = e.Delta > 0
            ? listScrollViewer.VerticalOffset > 0
            : listScrollViewer.VerticalOffset < listScrollViewer.ScrollableHeight;

        if (canScrollList)
            return;

        // The ListBox is empty or has reached its edge. Continue scrolling the page.
        SettingsScrollViewer.ScrollToVerticalOffset(
            SettingsScrollViewer.VerticalOffset - e.Delta);
        e.Handled = true;
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match)
                return match;

            var descendant = FindVisualChild<T>(child);
            if (descendant is not null)
                return descendant;
        }

        return null;
    }

    private string LocalizeShortcutName(string name) =>
        LocalizationService.Translate(name, SelectedLanguage);

    private void QuickLinkPresetComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (NewQuickLinkNameTextBox is null || NewQuickLinkUrlTextBox is null || BrowseProgramButton is null)
            return;

        UpdateQuickLinkEntryMode();
        var preset = (QuickLinkPresetComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Custom";
        if (preset is "Custom" or "Program")
        {
            NewQuickLinkNameTextBox.Clear();
            NewQuickLinkUrlTextBox.Clear();
            return;
        }

        var recommendation = preset switch
        {
            "MogStation" => ("Mog Station", "https://www.mogstation.com"),
            "CrystalStore" => ("FFXIV Online Store", "https://store.finalfantasyxiv.com/ffxivstore/en-gb/"),
            "Lodestone" => ("The Lodestone", "https://na.finalfantasyxiv.com/lodestone/"),
            "Universalis" => ("Universalis", "https://universalis.app/"),
            "GarlandTools" => ("Garland Tools", "https://garlandtools.org/"),
            "Teamcraft" => ("Teamcraft", "https://ffxivteamcraft.com/"),
            "HuijiWiki" => ("Huiji Wiki", "https://ff14.huijiwiki.com/wiki/首页"),
            "FFLogs" => ("FFLogs", "https://www.fflogs.com/"),
            _ => (string.Empty, string.Empty)
        };

        NewQuickLinkNameTextBox.Text = LocalizeShortcutName(recommendation.Item1);
        NewQuickLinkUrlTextBox.Text = recommendation.Item2;
    }

    private void UpdateQuickLinkEntryMode()
    {
        if (BrowseProgramButton is null || QuickLinkPresetComboBox is null)
            return;

        var isProgram = string.Equals(
            (QuickLinkPresetComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString(),
            "Program",
            StringComparison.Ordinal);
        BrowseProgramButton.Visibility = isProgram ? Visibility.Visible : Visibility.Collapsed;
        if (NewQuickLinkUrlTextBox is not null)
            NewQuickLinkUrlTextBox.ToolTip = LocalizationService.Translate(
                isProgram ? "Local program path" : "Custom Shortcut URL (https://...)",
                SelectedLanguage);
    }

    private void AddQuickLinkButton_Click(object sender, RoutedEventArgs e)
    {
        var preset = (QuickLinkPresetComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Custom";
        var name = NewQuickLinkNameTextBox.Text.Trim();
        var urlText = NewQuickLinkUrlTextBox.Text.Trim();

        if (preset == "Program")
        {
            if (string.IsNullOrWhiteSpace(name) || !File.Exists(urlText))
            {
                MessageBox.Show(this,
                    LocalizationService.Translate("Choose an existing local program and enter a shortcut name.", SelectedLanguage),
                    LocalizationService.Translate("Unable to Add Shortcut", SelectedLanguage), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (_customLinks.Any(x => string.Equals(x.Url, urlText, StringComparison.OrdinalIgnoreCase) &&
                                      string.Equals(x.TargetType, "Program", StringComparison.OrdinalIgnoreCase)))
            {
                MessageBox.Show(this,
                    LocalizationService.Translate("This local program has already been added.", SelectedLanguage),
                    LocalizationService.Translate("Unable to Add Shortcut", SelectedLanguage),
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            _customLinks.Add(new QuickLinkSetting
            {
                Name = name,
                Url = Path.GetFullPath(urlText),
                TargetType = "Program"
            });
        }
        else if (preset != "Custom")
        {
            var recommendation = preset switch
            {
                "MogStation" => ("Mog Station", "https://www.mogstation.com"),
                "CrystalStore" => ("FFXIV Online Store", "https://store.finalfantasyxiv.com/ffxivstore/en-gb/"),
                "Lodestone" => ("The Lodestone", "https://na.finalfantasyxiv.com/lodestone/"),
                "Universalis" => ("Universalis", "https://universalis.app/"),
                "GarlandTools" => ("Garland Tools", "https://garlandtools.org/"),
                "Teamcraft" => ("Teamcraft", "https://ffxivteamcraft.com/"),
            "HuijiWiki" => ("Huiji Wiki", "https://ff14.huijiwiki.com/wiki/首页"),
            "FFLogs" => ("FFLogs", "https://www.fflogs.com/"),
                _ => (string.Empty, string.Empty)
            };

            if (_customLinks.Any(x => string.Equals(x.Url, recommendation.Item2, StringComparison.OrdinalIgnoreCase)))
            {
                MessageBox.Show(this,
                    LocalizationService.Translate("This recommended shortcut has already been added.", SelectedLanguage),
                    LocalizationService.Translate("Unable to Add Shortcut", SelectedLanguage),
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            _customLinks.Add(new QuickLinkSetting
            {
                Name = LocalizeShortcutName(recommendation.Item1),
                Url = recommendation.Item2
            });
        }
        else
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                MessageBox.Show(this, LocalizationService.Translate("Enter a shortcut name.", SelectedLanguage),
                    LocalizationService.Translate("Unable to Add Shortcut", SelectedLanguage),
                    MessageBoxButton.OK, MessageBoxImage.Information);
                NewQuickLinkNameTextBox.Focus();
                return;
            }

            if (!TryNormalizeWebUrl(urlText, out var normalizedUrl))
            {
                MessageBox.Show(this, LocalizationService.Translate("Enter a valid http:// or https:// URL.", SelectedLanguage),
                    LocalizationService.Translate("Unable to Add Shortcut", SelectedLanguage), MessageBoxButton.OK, MessageBoxImage.Warning);
                NewQuickLinkUrlTextBox.Focus();
                return;
            }

            _customLinks.Add(new QuickLinkSetting { Name = name, Url = normalizedUrl });
        }

        QuickLinkPresetComboBox.SelectedIndex = 0;
        NewQuickLinkNameTextBox.Clear();
        NewQuickLinkUrlTextBox.Clear();
        NewQuickLinkNameTextBox.Focus();
    }

    private void BrowseProgramButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = LocalizationService.Translate("Browse Program...", SelectedLanguage),
            Filter = "Programs and scripts|*.exe;*.bat;*.cmd;*.lnk|All files|*.*",
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog(this) != true)
            return;

        NewQuickLinkUrlTextBox.Text = dialog.FileName;
        if (string.IsNullOrWhiteSpace(NewQuickLinkNameTextBox.Text))
            NewQuickLinkNameTextBox.Text = Path.GetFileNameWithoutExtension(dialog.FileName);
    }

    private void ShortcutColorSwatchButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button ||
            button.DataContext is not QuickLinkSetting link ||
            button.Tag is not string color)
            return;

        link.Color = color;

        // The popup is a separate visual tree. Its surface carries the toggle
        // button so a palette choice can close the menu immediately.
        DependencyObject? current = button;
        while (current is not null)
        {
            if (current is Border { Tag: ToggleButton toggle })
            {
                toggle.IsChecked = false;
                break;
            }

            current = VisualTreeHelper.GetParent(current);
        }
    }

    private void MoveQuickLinkUpButton_Click(object sender, RoutedEventArgs e) =>
        MoveQuickLink(sender, -1);

    private void MoveQuickLinkDownButton_Click(object sender, RoutedEventArgs e) =>
        MoveQuickLink(sender, 1);

    private void MoveQuickLink(object sender, int offset)
    {
        if (sender is not FrameworkElement element ||
            element.Tag is not QuickLinkSetting link)
            return;

        var currentIndex = _customLinks.IndexOf(link);
        var targetIndex = currentIndex + offset;
        if (currentIndex < 0 || targetIndex < 0 || targetIndex >= _customLinks.Count)
            return;

        // ObservableCollection.Move keeps the persisted collection order and updates
        // the settings list immediately without recreating the edited shortcut.
        _customLinks.Move(currentIndex, targetIndex);
        CustomLinksListBox.SelectedItem = link;
        CustomLinksListBox.ScrollIntoView(link);
    }

    private void RemoveQuickLinkButton_Click(object sender, RoutedEventArgs e)
    {
        if (!ShortcutDeleteUnlocked)
            return;

        if (sender is FrameworkElement element &&
            element.Tag is QuickLinkSetting link)
        {
            _customLinks.Remove(link);
        }
    }

    private static bool TryNormalizeShortcutColor(string? value, out string normalized)
    {
        normalized = string.Empty;
        var candidate = value?.Trim() ?? string.Empty;
        if (!candidate.StartsWith('#'))
            candidate = "#" + candidate;

        if (candidate.Length is not (7 or 9) || candidate.Skip(1).Any(c => !Uri.IsHexDigit(c)))
            return false;

        normalized = candidate.ToUpperInvariant();
        return true;
    }

    private static bool TryNormalizeWebUrl(string value, out string normalized)
    {
        normalized = string.Empty;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
            return false;

        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            return false;

        if (string.IsNullOrWhiteSpace(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo))
            return false;

        normalized = uri.AbsoluteUri;
        return true;
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        var path = LauncherPathTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path) ||
            !string.Equals(Path.GetFileName(path), "XIVLauncher.exe", StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this,
                LocalizationService.Translate(
                    "Select a valid XIVLauncher.exe. If it is not installed yet, use Auto Detect / Install.",
                    SelectedLanguage),
                LocalizationService.Translate("Unable to Save", SelectedLanguage),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        foreach (var link in _builtInLinks)
        {
            var recommended = QuickLinkSetting.CreateBuiltInDefaults()
                .First(x => x.Id == link.Id);

            if (!new[] { "Default", "Custom", "Disabled" }.Contains(link.UrlMode) ||
                (link.Id == "xivlauncher" && link.UrlMode == "Custom"))
            {
                MessageBox.Show(this,
                    LocalizationService.Translate(
                        "Choose a valid mode for the built-in shortcut. The XIVLauncher entry does not support a custom URL.",
                        SelectedLanguage),
                    LocalizationService.Translate("Invalid Built-in Shortcut Settings", SelectedLanguage),
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (link.UrlMode == "Custom")
            {
                if (string.IsNullOrWhiteSpace(link.Name) || link.Name.Trim().Length > 36 ||
                    !TryNormalizeWebUrl(link.Url, out var normalizedUrl))
                {
                    MessageBox.Show(this,
                        LocalizationService.Translate(
                            "Custom mode requires a valid shortcut name (up to 36 characters) and an http:// or https:// URL.",
                            SelectedLanguage),
                        LocalizationService.Translate("Invalid Built-in Shortcut Data", SelectedLanguage),
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                link.Name = link.Name.Trim();
                link.Url = normalizedUrl;
            }
            else
            {
                // Recommended entries keep their built-in name and URL.
                link.Name = recommended.Name;
                link.Url = recommended.DefaultUrl;
            }
        }

        foreach (var link in _customLinks)
        {
            if (string.IsNullOrWhiteSpace(link.Name) || link.Name.Trim().Length > 36)
            {
                MessageBox.Show(this,
                    LocalizationService.Translate("A shortcut name must be 1–36 characters.", SelectedLanguage),
                    LocalizationService.Translate("Invalid Shortcut", SelectedLanguage), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (string.Equals(link.TargetType, "Program", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(link.Url) || !File.Exists(link.Url))
                {
                    MessageBox.Show(this, LocalizationService.Translate("Select an existing local program path.", SelectedLanguage),
                        LocalizationService.Translate("Invalid Local Program", SelectedLanguage), MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                link.Url = Path.GetFullPath(link.Url.Trim());
            }
            else
            {
                if (!TryNormalizeWebUrl(link.Url, out var normalizedUrl))
                {
                    MessageBox.Show(this,
                        LocalizationService.Translate("Enter a valid http:// or https:// URL.", SelectedLanguage),
                        LocalizationService.Translate("Invalid Website Shortcut", SelectedLanguage), MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                link.Url = normalizedUrl;
                link.TargetType = "Web";
                link.LaunchOnGameStart = false;
            }

            if (!TryNormalizeShortcutColor(link.Color, out var normalizedColor))
            {
                MessageBox.Show(this,
                    LocalizationService.Translate("Enter a valid hex color, such as #7256D8.", SelectedLanguage),
                    LocalizationService.Translate("Invalid Shortcut Color", SelectedLanguage),
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            link.Color = normalizedColor;
            link.Name = link.Name.Trim();
        }

        SelectedLauncherPath = path;
        CloseLauncherAfterGameExit = CloseLauncherAfterGameExitCheckBox.IsChecked == true;
        AutoCheckForUpdates = AutoCheckForUpdatesCheckBox.IsChecked == true;
        EnableBetaChannel = EnableBetaChannelCheckBox.IsChecked == true;
        SelectedLanguage = LocalizationService.Normalize(LanguageComboBox.SelectedValue?.ToString());
        SelectedTheme = ThemeService.Normalize(ThemeComboBox.SelectedValue?.ToString());
        ThemeService.Apply(SelectedTheme);
        _themeCommitted = true;
        BuiltInQuickLinks = _builtInLinks.Select(x => x.Clone()).ToList();
        CustomQuickLinks = _customLinks.Select(x => x.Clone()).ToList();
        DialogResult = true;
    }
}
