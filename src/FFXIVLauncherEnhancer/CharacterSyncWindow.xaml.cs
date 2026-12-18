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
        FitToWorkingArea();

        _settings = settings;
        _saveSettings = saveSettings;
        _accounts = accounts;
        _settings.CharacterFolderLabels ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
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

        RefreshCharacters();

        if (_accountChoices.Count > 0)
            AccountSyncComboBox.SelectedIndex = 0;
        else
            AccountMappingStatusTextBlock.Text = L("No XIVLauncher accounts are currently available. Add or sync an account first.");
    }

    private string L(string text) => LocalizationService.Translate(text, _settings.Language);

    private void FitToWorkingArea()
    {
        var workArea = SystemParameters.WorkArea;
        if (workArea.Width <= 0 || workArea.Height <= 0)
            return;

        var maxWidth = Math.Max(480, workArea.Width * 0.96);
        var maxHeight = Math.Max(360, workArea.Height * 0.92);

        MinWidth = Math.Min(MinWidth, maxWidth);
        MinHeight = Math.Min(MinHeight, maxHeight);
        MaxWidth = maxWidth;
        MaxHeight = maxHeight;
        Width = Math.Min(Width, maxWidth);
        Height = Math.Min(Height, maxHeight);
    }

    private bool ConfirmContinueWhileGameRunning()
    {
        if (!CharacterSyncService.IsFfxivRunning())
            return true;

        return MessageBox.Show(
            this,
            L("An FFXIV game client is currently running. Character files may still be in use, and the game can write over copied data when it saves or exits. For the safest results, log out to the title screen first; closing the client is safest. You may continue without closing the game, but there is a risk of inconsistent or overwritten data. Continue anyway?"),
            L("FFXIV is running"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning) == MessageBoxResult.Yes;
    }

    private CharacterFolderChoice? SelectedSource => SourceCharacterComboBox.SelectedItem as CharacterFolderChoice;
    private CharacterFolderChoice? SelectedTarget => TargetCharacterComboBox.SelectedItem as CharacterFolderChoice;
    private AccountChoice? SelectedAccount => AccountSyncComboBox.SelectedItem as AccountChoice;

    private void SaveCurrentPreferences()
    {
        _settings.CharacterDataDirectoryPath = CharacterDataDirectoryTextBox.Text.Trim();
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

        if (!_service.IsFullFolderSnapshot(snapshot))
        {
            SourceSnapshotStatusTextBlock.Text = L("An older selective-file snapshot exists. Save a full-folder snapshot to use complete character sync.");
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
            var directories = _service.GetSnapshotDirectoryNames(snapshot);
            SourceSnapshotStatusTextBlock.Text = LocalizationService.Format(
                "Full folder snapshot: {0} files · {1} folders · {2}",
                _settings.Language, files.Count, directories.Count, captured);
        }
        catch
        {
            SourceSnapshotStatusTextBlock.Text = L("A snapshot exists, but its manifest could not be read. Save a new full-folder snapshot.");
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
        if (target is null)
        {
            AccountMappingStatusTextBlock.Text = L("The linked character folder is not currently available. Refresh the folder list.");
            return;
        }

        var identityStatus = CharacterSyncIdentityGuard.Compare(
            SelectedAccount.Account.CharacterName,
            SelectedAccount.Account.CharacterWorld,
            mapping.CharacterName,
            mapping.CharacterWorld);
        AccountMappingStatusTextBlock.Text = identityStatus switch
        {
            CharacterSyncIdentityStatus.Matches => LocalizationService.Format(
                "Linked to {0}. The remembered character is {1} @ {2}.",
                _settings.Language, target.DisplayName, mapping.CharacterName, mapping.CharacterWorld),
            CharacterSyncIdentityStatus.Mismatch => L("The remembered character differs from the identity saved with this mapping. Re-link only after confirming the intended target folder."),
            _ => LocalizationService.Format(
                "Linked to {0}. XIVLauncher does not provide a verifiable character name or world for this account. Enhancer will use this manually selected folder; make sure the account launches this character.",
                _settings.Language, target.DisplayName)
        };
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

        if (!ConfirmContinueWhileGameRunning())
            return;

        try
        {
            SaveCurrentPreferences();
            _settings.CharacterSyncSourceFolderId = source.Id;
            _saveSettings();

            var result = _service.CreateFullFolderSnapshot(
                CharacterDataDirectoryTextBox.Text.Trim(), source.Id);

            UpdateSnapshotStatus();
            StatusTextBlock.Text = LocalizationService.Format(
                "Full character folder snapshot saved: {0} files across {1} folders.",
                _settings.Language, result.FileCount,
                _service.GetSnapshotDirectoryNames(result.Location).Count);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = L("Unable to save source snapshot.") + " " + ex.Message;
            MessageBox.Show(this, L(ex.Message), L("Character snapshot failed"),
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

        if (!ConfirmContinueWhileGameRunning())
            return;

        try
        {
            var snapshot = _service.GetLatestSnapshotDirectory(source.Id);
            if (snapshot is null || !_service.IsFullFolderSnapshot(snapshot))
            {
                var prompt = snapshot is null
                    ? LocalizationService.Format(
                        "No full-folder snapshot exists for {0}. Save the entire source character folder now?",
                        _settings.Language, source.DisplayName)
                    : LocalizationService.Format(
                        "The latest snapshot for {0} is an older selective-file snapshot. Create a new full-folder snapshot before continuing?",
                        _settings.Language, source.DisplayName);

                var refreshAnswer = MessageBox.Show(
                    this,
                    prompt + Environment.NewLine + Environment.NewLine +
                    L("The snapshot includes every file and subfolder, including chat logs."),
                    L("Create full-folder snapshot"),
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (refreshAnswer != MessageBoxResult.Yes)
                    return;

                SaveCurrentPreferences();
                _settings.CharacterSyncSourceFolderId = source.Id;
                _saveSettings();

                var refreshed = _service.CreateFullFolderSnapshot(
                    CharacterDataDirectoryTextBox.Text.Trim(), source.Id);
                snapshot = refreshed.Location;
                UpdateSnapshotStatus();
                StatusTextBlock.Text = LocalizationService.Format(
                    "Full character folder snapshot saved: {0} files across {1} folders.",
                    _settings.Language, refreshed.FileCount,
                    _service.GetSnapshotDirectoryNames(refreshed.Location).Count);
            }

            var answer = MessageBox.Show(
                this,
                LocalizationService.Format(
                    "Copy the entire character folder from {0} to {1}? All matching files will be overwritten. Files that exist only in the target will be kept. A complete backup of the target folder will be created first. The copy includes subfolders and chat logs.",
                    _settings.Language, source.DisplayName, target.DisplayName),
                L("Confirm full character folder sync"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (answer != MessageBoxResult.Yes)
                return;

            SaveCurrentPreferences();
            _settings.CharacterSyncSourceFolderId = source.Id;
            _saveSettings();

            var result = _service.ApplyFullFolderSnapshot(
                snapshot!, CharacterDataDirectoryTextBox.Text.Trim(), target.Id);

            StatusTextBlock.Text = LocalizationService.Format(
                "Copied {0} files to {1}. Complete target backup: {2}",
                _settings.Language, result.FileCount, target.DisplayName,
                result.BackupPath ?? result.Location);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = L("Character sync failed.") + " " + ex.Message;
            MessageBox.Show(this, L(ex.Message), L("Character sync failed"),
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

        if (!ConfirmContinueWhileGameRunning())
            return;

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
            MessageBox.Show(this, L(ex.Message), L("Restore failed"),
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

        var latestSourceSnapshot = string.IsNullOrWhiteSpace(sourceId)
            ? null
            : _service.GetLatestSnapshotDirectory(sourceId);
        if (source is null || latestSourceSnapshot is null || !_service.IsFullFolderSnapshot(latestSourceSnapshot))
        {
            StatusTextBlock.Text = L("Save a full-folder source snapshot before creating an automatic login mapping.");
            return;
        }

        if (string.Equals(sourceId, target.Id, StringComparison.OrdinalIgnoreCase))
        {
            StatusTextBlock.Text = L("The automatic sync target must be different from the source character.");
            return;
        }

        var hasRememberedIdentity =
            !string.IsNullOrWhiteSpace(account.CharacterName) &&
            !string.IsNullOrWhiteSpace(account.CharacterWorld);
        if (!hasRememberedIdentity)
        {
            var manualLinkAnswer = MessageBox.Show(
                this,
                L("XIVLauncher has not provided a remembered character name and world for this account. Enhancer can still link it to the target character folder you selected. Automatic sync will use that folder, so make sure this account launches the intended character. Continue?"),
                L("Confirm manual character mapping"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (manualLinkAnswer != MessageBoxResult.Yes)
                return;
        }

        _settings.CharacterSyncSourceFolderId = sourceId;
        _settings.CharacterSyncAccountMappings.RemoveAll(mapping =>
            string.Equals(mapping.AccountId, account.Id, StringComparison.OrdinalIgnoreCase));
        _settings.CharacterSyncAccountMappings.Add(new CharacterSyncAccountMapping
        {
            AccountId = account.Id,
            TargetFolderId = target.Id,
            CharacterName = account.CharacterName?.Trim() ?? string.Empty,
            CharacterWorld = account.CharacterWorld?.Trim() ?? string.Empty
        });

        _saveSettings();
        UpdateAccountMappingStatus();
        StatusTextBlock.Text = hasRememberedIdentity
            ? LocalizationService.Format(
                "Automatic sync linked: {0} will receive the source snapshot before login.",
                _settings.Language, target.DisplayName)
            : LocalizationService.Format(
                "Manual automatic-sync link saved for {0}. XIVLauncher did not provide character identity; the selected target folder will be used.",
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
