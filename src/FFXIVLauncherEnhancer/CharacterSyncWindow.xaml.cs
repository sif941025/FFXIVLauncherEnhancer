using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using FFXIVLauncherEnhancer.Models;
using FFXIVLauncherEnhancer.Services;

namespace FFXIVLauncherEnhancer;

public partial class CharacterSyncWindow : Window
{
    private readonly AppSettings _settings;
    private readonly CharacterSyncService _service = new();
    private readonly Action _saveSettings;
    private readonly IReadOnlyList<XivLauncherAccount> _accounts;
    private readonly ObservableCollection<CharacterFolderChoice> _characters = [];
    private readonly ObservableCollection<AccountChoice> _accountChoices = [];
    private bool _refreshing;

    public CharacterSyncWindow(
        AppSettings settings,
        IReadOnlyList<XivLauncherAccount> accounts,
        string? gameExecutablePath,
        Action saveSettings)
    {
        InitializeComponent();
        WindowIconHelper.TryApply(this);

        _settings = settings;
        _saveSettings = saveSettings;
        _accounts = accounts;
        _settings.CharacterFolderLabels ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        _settings.CharacterSyncSelectedFiles ??= ["ADDON.DAT", "HOTBAR.DAT", "KEYBIND.DAT"];
        _settings.CharacterSyncAccountMappings ??= [];

        LocalizationService.Apply(this, _settings.Language);

        CharacterDataDirectoryTextBox.Text = string.IsNullOrWhiteSpace(_settings.CharacterDataDirectoryPath)
            ? CharacterSyncService.GetDefaultCharacterDataDirectory(gameExecutablePath)
            : _settings.CharacterDataDirectoryPath;

        SourceCharacterComboBox.ItemsSource = _characters;
        TargetCharacterComboBox.ItemsSource = _characters;
        AccountTargetFolderComboBox.ItemsSource = _characters;

        _accountChoices.Clear();
        foreach (var account in _accounts.OrderBy(account => account.UserName, StringComparer.OrdinalIgnoreCase))
        {
            _accountChoices.Add(new AccountChoice(
                account,
                account.UserName + " — " + account.DisplayName));
        }
        AccountSyncComboBox.ItemsSource = _accountChoices;

        ApplySavedCategorySelection();
        RefreshCharacters();

        if (_accountChoices.Count > 0)
            AccountSyncComboBox.SelectedIndex = 0;
        else
            AccountMappingStatusTextBlock.Text = L("No XIVLauncher accounts are currently available. Add or sync an account first.");
    }

    private string L(string text) => LocalizationService.Translate(text, _settings.Language);

    private CharacterFolderChoice? SelectedSource => SourceCharacterComboBox.SelectedItem as CharacterFolderChoice;
    private CharacterFolderChoice? SelectedTarget => TargetCharacterComboBox.SelectedItem as CharacterFolderChoice;
    private AccountChoice? SelectedAccount => AccountSyncComboBox.SelectedItem as AccountChoice;

    private void ApplySavedCategorySelection()
    {
        var saved = new HashSet<string>(_settings.CharacterSyncSelectedFiles ?? [], StringComparer.OrdinalIgnoreCase);
        AddonCheckBox.IsChecked = saved.Contains("ADDON.DAT");
        HotbarCheckBox.IsChecked = saved.Contains("HOTBAR.DAT");
        KeybindCheckBox.IsChecked = saved.Contains("KEYBIND.DAT");
        CommonCheckBox.IsChecked = saved.Contains("COMMON.DAT");
        Control0CheckBox.IsChecked = saved.Contains("CONTROL0.DAT");
        Control1CheckBox.IsChecked = saved.Contains("CONTROL1.DAT");
        LogFilterCheckBox.IsChecked = saved.Contains("LOGFLTR.DAT");
        MacroCheckBox.IsChecked = saved.Contains("MACRO.DAT");
    }

    private IReadOnlyList<string> GetSelectedFiles()
    {
        var files = new List<string>();
        if (AddonCheckBox.IsChecked == true) files.Add("ADDON.DAT");
        if (HotbarCheckBox.IsChecked == true) files.Add("HOTBAR.DAT");
        if (KeybindCheckBox.IsChecked == true) files.Add("KEYBIND.DAT");
        if (CommonCheckBox.IsChecked == true) files.Add("COMMON.DAT");
        if (Control0CheckBox.IsChecked == true) files.Add("CONTROL0.DAT");
        if (Control1CheckBox.IsChecked == true) files.Add("CONTROL1.DAT");
        if (LogFilterCheckBox.IsChecked == true) files.Add("LOGFLTR.DAT");
        if (MacroCheckBox.IsChecked == true) files.Add("MACRO.DAT");
        return files;
    }

    private void SaveCurrentPreferences()
    {
        _settings.CharacterDataDirectoryPath = CharacterDataDirectoryTextBox.Text.Trim();
        _settings.CharacterSyncSelectedFiles = GetSelectedFiles().ToList();
        _saveSettings();
    }

    private void RefreshCharacters()
    {
        _refreshing = true;
        try
        {
            var path = CharacterDataDirectoryTextBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(path))
                path = CharacterSyncService.GetDefaultCharacterDataDirectory();

            CharacterDataDirectoryTextBox.Text = path;
            var previousSourceId = SelectedSource?.Id ?? _settings.CharacterSyncSourceFolderId;
            var previousTargetId = SelectedTarget?.Id;
            var previousAccountTargetId = (AccountTargetFolderComboBox.SelectedItem as CharacterFolderChoice)?.Id;

            var folders = _service.GetCharacterFolders(path);
            _characters.Clear();

            foreach (var folder in folders)
            {
                _settings.CharacterFolderLabels.TryGetValue(folder.Id, out var label);
                var display = string.IsNullOrWhiteSpace(label)
                    ? folder.Id + "  ·  " + folder.LastUpdatedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm")
                    : label.Trim() + "  (" + folder.Id + ")";
                _characters.Add(new CharacterFolderChoice(folder, display));
            }

            SourceCharacterComboBox.SelectedItem = _characters.FirstOrDefault(item =>
                string.Equals(item.Id, previousSourceId, StringComparison.OrdinalIgnoreCase))
                ?? _characters.FirstOrDefault();

            TargetCharacterComboBox.SelectedItem = _characters.FirstOrDefault(item =>
                string.Equals(item.Id, previousTargetId, StringComparison.OrdinalIgnoreCase))
                ?? _characters.FirstOrDefault(item =>
                    !string.Equals(item.Id, SelectedSource?.Id, StringComparison.OrdinalIgnoreCase));

            AccountTargetFolderComboBox.SelectedItem = _characters.FirstOrDefault(item =>
                string.Equals(item.Id, previousAccountTargetId, StringComparison.OrdinalIgnoreCase));

            _settings.CharacterDataDirectoryPath = path;
            _saveSettings();

            UpdateTargetLabelText();
            UpdateSnapshotStatus();

            if (_characters.Count == 0)
                StatusTextBlock.Text = L("No FFXIV_CHR character folders were found. Check the directory or choose another folder.");
            else
                StatusTextBlock.Text = LocalizationService.Format(
                    "Detected {0} character folder(s).", _settings.Language, _characters.Count);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = L("Unable to scan the selected character data directory.") + " " + ex.Message;
        }
        finally
        {
            _refreshing = false;
        }

        UpdateAccountMappingStatus();
    }

    private void UpdateSnapshotStatus()
    {
        var source = SelectedSource;
        if (source is null)
        {
            SourceSnapshotStatusTextBlock.Text = L("No source character is selected.");
            return;
        }

        var snapshot = _service.GetLatestSnapshotDirectory(source.Id);
        if (snapshot is null)
        {
            SourceSnapshotStatusTextBlock.Text = L("No saved snapshot for this source character yet.");
            return;
        }

        try
        {
            var manifestPath = Path.Combine(snapshot, "manifest.json");
            using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(manifestPath));
            var captured = document.RootElement.TryGetProperty("CapturedAtUtc", out var timestamp)
                ? timestamp.GetDateTimeOffset().ToLocalTime().ToString("yyyy-MM-dd HH:mm")
                : L("Saved snapshot");
            var files = _service.GetSnapshotFileNames(snapshot);
            var fileList = files.Count == 0 ? L("No setting files") : string.Join(", ", files);

            SourceSnapshotStatusTextBlock.Text = LocalizationService.Format(
                "Latest snapshot: {0} · {1} file(s)\nIncluded: {2}",
                _settings.Language, captured, files.Count, fileList);
        }
        catch
        {
            SourceSnapshotStatusTextBlock.Text = L("A snapshot exists, but its manifest could not be read. Save a new snapshot.");
        }
    }

    private void UpdateTargetLabelText()
    {
        if (SelectedTarget is null)
        {
            TargetCharacterLabelTextBox.Text = string.Empty;
            return;
        }

        _settings.CharacterFolderLabels.TryGetValue(SelectedTarget.Id, out var label);
        TargetCharacterLabelTextBox.Text = label ?? string.Empty;
    }

    private void UpdateAccountMappingStatus()
    {
        if (SelectedAccount is null)
        {
            AccountMappingStatusTextBlock.Text = L("No XIVLauncher accounts are currently available. Add or sync an account first.");
            return;
        }

        var mapping = FindMapping(SelectedAccount.Account.Id);
        if (mapping is null)
        {
            AccountMappingStatusTextBlock.Text = L("This account has no automatic character sync mapping.");
            return;
        }

        var target = _characters.FirstOrDefault(item =>
            string.Equals(item.Id, mapping.TargetFolderId, StringComparison.OrdinalIgnoreCase));
        AccountMappingStatusTextBlock.Text = target is null
            ? L("The linked character folder is not currently available. Refresh the folder list.")
            : LocalizationService.Format(
                "Linked to {0}. The remembered character is {1} @ {2}.",
                _settings.Language, target.DisplayName, mapping.CharacterName, mapping.CharacterWorld);
    }

    private CharacterSyncAccountMapping? FindMapping(string accountId) =>
        _settings.CharacterSyncAccountMappings.FirstOrDefault(mapping =>
            string.Equals(mapping.AccountId, accountId, StringComparison.OrdinalIgnoreCase));

    private void RefreshCharactersButton_Click(object sender, RoutedEventArgs e) => RefreshCharacters();

    private void BrowseCharacterDataDirectoryButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = L("Select the FFXIV character data directory"),
            Multiselect = false
        };

        var current = CharacterDataDirectoryTextBox.Text.Trim();
        if (Directory.Exists(current))
            dialog.InitialDirectory = current;

        if (dialog.ShowDialog(this) == true)
        {
            CharacterDataDirectoryTextBox.Text = dialog.FolderName;
            RefreshCharacters();
        }
    }

    private void SourceCharacterComboBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_refreshing)
            return;

        UpdateSnapshotStatus();
        UpdateAccountMappingStatus();
    }

    private void TargetCharacterComboBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_refreshing)
            return;

        UpdateTargetLabelText();
    }

    private void SaveTargetCharacterLabelButton_Click(object sender, RoutedEventArgs e)
    {
        var target = SelectedTarget;
        if (target is null)
        {
            StatusTextBlock.Text = L("Select a target character before saving its name.");
            return;
        }

        var label = TargetCharacterLabelTextBox.Text.Trim();
        if (label.Length == 0)
            _settings.CharacterFolderLabels.Remove(target.Id);
        else
            _settings.CharacterFolderLabels[target.Id] = label;

        _saveSettings();
        RefreshCharacters();
        StatusTextBlock.Text = L("Character folder label saved.");
    }

    private void SaveSourceSnapshotButton_Click(object sender, RoutedEventArgs e)
    {
        var source = SelectedSource;
        if (source is null)
        {
            StatusTextBlock.Text = L("Select a source character first.");
            return;
        }

        var selectedFiles = GetSelectedFiles();
        if (selectedFiles.Count == 0)
        {
            StatusTextBlock.Text = L("Select at least one setting category.");
            return;
        }

        try
        {
            SaveCurrentPreferences();
            _settings.CharacterSyncSourceFolderId = source.Id;
            _saveSettings();

            var result = _service.CreateSnapshot(
                CharacterDataDirectoryTextBox.Text.Trim(), source.Id, selectedFiles);

            UpdateSnapshotStatus();
            StatusTextBlock.Text = LocalizationService.Format(
                "Source snapshot saved: {0} file(s).", _settings.Language, result.FileCount);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = L("Unable to save source snapshot.") + " " + ex.Message;
            MessageBox.Show(this, ex.Message, L("Character snapshot failed"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ApplySnapshotButton_Click(object sender, RoutedEventArgs e)
    {
        var source = SelectedSource;
        var target = SelectedTarget;
        if (source is null || target is null)
        {
            StatusTextBlock.Text = L("Select both a source and target character.");
            return;
        }

        if (string.Equals(source.Id, target.Id, StringComparison.OrdinalIgnoreCase))
        {
            StatusTextBlock.Text = L("The source and target must be different characters.");
            return;
        }

        var snapshot = _service.GetLatestSnapshotDirectory(source.Id);
        var selectedFiles = GetSelectedFiles();
        if (selectedFiles.Count == 0)
        {
            StatusTextBlock.Text = L("Select at least one setting category.");
            return;
        }

        try
        {
            var snapshotFiles = snapshot is null
                ? Array.Empty<string>()
                : _service.GetSnapshotFileNames(snapshot);
            var missingFromSnapshot = selectedFiles
                .Except(snapshotFiles, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (snapshot is null || missingFromSnapshot.Count > 0)
            {
                var refreshPrompt = snapshot is null
                    ? LocalizationService.Format(
                        "No source snapshot exists for {0}. Save one using the currently selected settings before applying?",
                        _settings.Language, source.DisplayName)
                    : LocalizationService.Format(
                        "The latest snapshot does not include: {0}. Save a refreshed snapshot from {1} using the current selection? The target character will not be changed yet.",
                        _settings.Language, string.Join(", ", missingFromSnapshot), source.DisplayName);

                var refreshAnswer = MessageBox.Show(
                    this,
                    refreshPrompt + Environment.NewLine + Environment.NewLine +
                    L("Close all FFXIV clients before saving a source snapshot."),
                    L("Refresh source snapshot"),
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (refreshAnswer != MessageBoxResult.Yes)
                    return;

                SaveCurrentPreferences();
                _settings.CharacterSyncSourceFolderId = source.Id;
                _saveSettings();

                var refreshed = _service.CreateSnapshot(
                    CharacterDataDirectoryTextBox.Text.Trim(), source.Id, selectedFiles);
                snapshot = refreshed.Location;
                UpdateSnapshotStatus();
                StatusTextBlock.Text = LocalizationService.Format(
                    "Source snapshot refreshed with {0} file(s).", _settings.Language, refreshed.FileCount);
            }

            var answer = MessageBox.Show(
                this,
                LocalizationService.Format(
                    "Apply the latest snapshot from {0} to {1}? Only the checked files will be replaced. A backup of the target files will be created first. Close all FFXIV clients before continuing.",
                    _settings.Language, source.DisplayName, target.DisplayName),
                L("Confirm character sync"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (answer != MessageBoxResult.Yes)
                return;

            SaveCurrentPreferences();
            _settings.CharacterSyncSourceFolderId = source.Id;
            _saveSettings();

            var result = _service.ApplySnapshot(
                snapshot!, CharacterDataDirectoryTextBox.Text.Trim(), target.Id, selectedFiles);

            StatusTextBlock.Text = LocalizationService.Format(
                "Applied {0} file(s) to {1}. Target backup: {2}",
                _settings.Language, result.FileCount, target.DisplayName, result.BackupPath ?? result.Location);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = L("Character sync failed.") + " " + ex.Message;
            MessageBox.Show(this, ex.Message, L("Character sync failed"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void RestoreBackupButton_Click(object sender, RoutedEventArgs e)
    {
        var target = SelectedTarget;
        if (target is null)
        {
            StatusTextBlock.Text = L("Select a target character first.");
            return;
        }

        var answer = MessageBox.Show(
            this,
            LocalizationService.Format(
                "Restore the latest pre-sync backup for {0}? This replaces the files included in that backup and removes files that did not exist before the sync.",
                _settings.Language, target.DisplayName),
            L("Confirm restore"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
            return;

        try
        {
            var result = _service.RestoreLatestBackup(
                CharacterDataDirectoryTextBox.Text.Trim(), target.Id);
            StatusTextBlock.Text = LocalizationService.Format(
                "Backup restored for {0}. Restored or removed {1} file(s).",
                _settings.Language, target.DisplayName, result.FileCount);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = L("Unable to restore the target backup.") + " " + ex.Message;
            MessageBox.Show(this, ex.Message, L("Restore failed"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void AccountSyncComboBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_refreshing)
            return;

        var account = SelectedAccount?.Account;
        var mapping = account is null ? null : FindMapping(account.Id);
        AccountTargetFolderComboBox.SelectedItem = mapping is null
            ? null
            : _characters.FirstOrDefault(item =>
                string.Equals(item.Id, mapping.TargetFolderId, StringComparison.OrdinalIgnoreCase));

        UpdateAccountMappingStatus();
    }

    private void SaveAccountMappingButton_Click(object sender, RoutedEventArgs e)
    {
        var account = SelectedAccount?.Account;
        var target = AccountTargetFolderComboBox.SelectedItem as CharacterFolderChoice;
        var source = SelectedSource;
        var sourceId = source?.Id;

        if (account is null || target is null)
        {
            StatusTextBlock.Text = L("Select an XIVLauncher account and a target character folder.");
            return;
        }

        if (string.IsNullOrWhiteSpace(account.CharacterName) || string.IsNullOrWhiteSpace(account.CharacterWorld))
        {
            StatusTextBlock.Text = L("XIVLauncher has no remembered character name and world for this account. Log in through XIVLauncher once, then refresh accounts.");
            return;
        }

        if (source is null || string.IsNullOrWhiteSpace(sourceId) || _service.GetLatestSnapshotDirectory(sourceId) is null)
        {
            StatusTextBlock.Text = L("Save the source character snapshot before creating an automatic login mapping.");
            return;
        }

        if (string.Equals(sourceId, target.Id, StringComparison.OrdinalIgnoreCase))
        {
            StatusTextBlock.Text = L("The automatic sync target must be different from the source character.");
            return;
        }

        _settings.CharacterSyncSourceFolderId = sourceId;
        _settings.CharacterSyncAccountMappings.RemoveAll(mapping =>
            string.Equals(mapping.AccountId, account.Id, StringComparison.OrdinalIgnoreCase));
        _settings.CharacterSyncAccountMappings.Add(new CharacterSyncAccountMapping
        {
            AccountId = account.Id,
            TargetFolderId = target.Id,
            CharacterName = account.CharacterName,
            CharacterWorld = account.CharacterWorld
        });

        _saveSettings();
        UpdateAccountMappingStatus();
        StatusTextBlock.Text = LocalizationService.Format(
            "Automatic sync linked: {0} will receive the source snapshot before login.",
            _settings.Language, target.DisplayName);
    }

    private void RemoveAccountMappingButton_Click(object sender, RoutedEventArgs e)
    {
        var account = SelectedAccount?.Account;
        if (account is null)
            return;

        var removed = _settings.CharacterSyncAccountMappings.RemoveAll(mapping =>
            string.Equals(mapping.AccountId, account.Id, StringComparison.OrdinalIgnoreCase));

        _saveSettings();
        UpdateAccountMappingStatus();
        StatusTextBlock.Text = removed > 0
            ? L("Automatic sync mapping removed.")
            : L("This account had no automatic sync mapping.");
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private sealed class CharacterFolderChoice(CharacterSyncFolder folder, string displayName)
    {
        public string Id => folder.Id;
        public string Path => folder.Path;
        public string DisplayName { get; } = displayName;
    }

    private sealed class AccountChoice(XivLauncherAccount account, string displayName)
    {
        public XivLauncherAccount Account { get; } = account;
        public string DisplayName { get; } = displayName;
    }
}
