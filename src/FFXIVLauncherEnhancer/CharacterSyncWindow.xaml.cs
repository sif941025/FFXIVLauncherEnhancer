using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using Microsoft.Win32;
using FFXIVLauncherEnhancer.Models;
using FFXIVLauncherEnhancer.Services;

namespace FFXIVLauncherEnhancer;

public partial class CharacterSyncWindow : Window
{
    private readonly AppSettings _settings;
    private readonly CharacterSyncService _service = new();
    private readonly CharacterSyncBatchService _batch;
    private readonly Action _saveSettings;
    private readonly ObservableCollection<CharacterFolderChoice> _characters = [];
    private readonly ObservableCollection<SyncTargetChoice> _targetChoices = [];
    private bool _refreshing;

    public CharacterSyncWindow(
        AppSettings settings,
        string? gameExecutablePath,
        Action saveSettings)
    {
        InitializeComponent();
        WindowIconHelper.TryApply(this);
        FitToWorkingArea();

        _settings = settings;
        _saveSettings = saveSettings;
        _batch = new CharacterSyncBatchService(_service);
        _settings.CharacterFolderLabels ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        _settings.CharacterSyncTargets ??= [];
        _settings.CharacterSyncSelectedFiles ??= ["ADDON.DAT", "HOTBAR.DAT", "KEYBIND.DAT"];
        _settings.CharacterSyncAccountMappings ??= [];

        if (CharacterSyncSettingsMigration.MigrateLegacyAccountMappings(_settings))
            _saveSettings();

        LocalizationService.Apply(this, _settings.Language);

        CharacterDataDirectoryTextBox.Text = string.IsNullOrWhiteSpace(_settings.CharacterDataDirectoryPath)
            ? CharacterSyncService.GetDefaultCharacterDataDirectory(gameExecutablePath)
            : _settings.CharacterDataDirectoryPath;

        SourceCharacterComboBox.ItemsSource = _characters;
        TargetCharacterComboBox.ItemsSource = _characters;
        SyncTargetsListView.ItemsSource = _targetChoices;
        AutoSyncBeforeLaunchCheckBox.IsChecked = _settings.CharacterSyncAutoSyncBeforeLaunch;

        RefreshCharacters();
        UpdateSelectedFilesStatus();
    }

    private string L(string text) => LocalizationService.Translate(text, _settings.Language);
    private string F(string template, params object?[] args) =>
        LocalizationService.Format(template, _settings.Language, args);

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
    private CharacterFolderChoice? SelectedAddTarget => TargetCharacterComboBox.SelectedItem as CharacterFolderChoice;
    private SyncTargetChoice? SelectedSyncTarget => SyncTargetsListView.SelectedItem as SyncTargetChoice;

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
            var previousAddTargetId = SelectedAddTarget?.Id;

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

            // Never silently choose a master for the user. The source remains empty until
            // the player explicitly selects the character whose settings should be authoritative.
            SourceCharacterComboBox.SelectedItem = string.IsNullOrWhiteSpace(previousSourceId)
                ? null
                : _characters.FirstOrDefault(item =>
                    string.Equals(item.Id, previousSourceId, StringComparison.OrdinalIgnoreCase));

            TargetCharacterComboBox.SelectedItem = _characters.FirstOrDefault(item =>
                string.Equals(item.Id, previousAddTargetId, StringComparison.OrdinalIgnoreCase))
                ?? _characters.FirstOrDefault(item =>
                    !string.Equals(item.Id, SelectedSource?.Id, StringComparison.OrdinalIgnoreCase));

            _settings.CharacterDataDirectoryPath = path;
            if (SelectedSource is not null)
                _settings.CharacterSyncSourceFolderId = SelectedSource.Id;
            _saveSettings();

            UpdateTargetLabelText();
            UpdateSnapshotStatus();
            RefreshTargetChoices();
            UpdateSelectedFilesStatus();

            if (_characters.Count == 0)
                StatusTextBlock.Text = L("No FFXIV_CHR character folders were found. Check the directory or choose another folder.");
            else
                StatusTextBlock.Text = F("Detected {0} character folder(s).", _characters.Count);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = L("Unable to scan the selected character data directory.") + " " + ex.Message;
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void RefreshTargetChoices()
    {
        var selectedId = SelectedSyncTarget?.FolderId;
        _targetChoices.Clear();

        foreach (var target in _settings.CharacterSyncTargets)
        {
            var folder = _characters.FirstOrDefault(item =>
                string.Equals(item.Id, target.FolderId, StringComparison.OrdinalIgnoreCase));
            var displayName = folder?.DisplayName ?? F("{0} (not found)", target.FolderId);
            _targetChoices.Add(new SyncTargetChoice(target, displayName, SaveTargetSettings));
        }

        SyncTargetsListView.SelectedItem = _targetChoices.FirstOrDefault(item =>
            string.Equals(item.FolderId, selectedId, StringComparison.OrdinalIgnoreCase));
        UpdateTargetListStatus();
    }

    private void UpdateTargetListStatus()
    {
        var enabled = _settings.CharacterSyncTargets.Count(target => target.AutoSyncEnabled);
        TargetListStatusTextBlock.Text = F(
            "{0} target(s) configured · {1} enabled for automatic sync.",
            _settings.CharacterSyncTargets.Count, enabled);
    }

    private void SaveTargetSettings()
    {
        _saveSettings();
        UpdateTargetListStatus();
    }

    private void UpdateSnapshotStatus()
    {
        var source = SelectedSource;
        if (source is null)
        {
            SourceSnapshotStatusTextBlock.Text = L("No master character is selected.");
            return;
        }

        var snapshot = _service.GetLatestSnapshotDirectory(source.Id);
        if (snapshot is null)
        {
            SourceSnapshotStatusTextBlock.Text = L("No saved snapshot for this master character yet. Launch-time sync creates a fresh snapshot automatically.");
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
            SourceSnapshotStatusTextBlock.Text = F(
                "Latest full-folder snapshot: {0} files · {1} folders · {2}",
                files.Count, directories.Count, captured);
        }
        catch
        {
            SourceSnapshotStatusTextBlock.Text = L("A snapshot exists, but its manifest could not be read. Save a new full-folder snapshot.");
        }
    }

    private void UpdateTargetLabelText()
    {
        if (SelectedAddTarget is null)
        {
            TargetCharacterLabelTextBox.Text = string.Empty;
            return;
        }

        _settings.CharacterFolderLabels.TryGetValue(SelectedAddTarget.Id, out var label);
        TargetCharacterLabelTextBox.Text = label ?? string.Empty;
    }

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

        if (SelectedSource is not null)
        {
            _settings.CharacterSyncSourceFolderId = SelectedSource.Id;
            _saveSettings();
        }

        UpdateSnapshotStatus();
        RefreshTargetChoices();
    }

    private void TargetCharacterComboBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_refreshing)
            return;

        UpdateTargetLabelText();
    }

    private void AutoSyncBeforeLaunchCheckBox_Click(object sender, RoutedEventArgs e)
    {
        _settings.CharacterSyncAutoSyncBeforeLaunch = AutoSyncBeforeLaunchCheckBox.IsChecked == true;
        _saveSettings();
        StatusTextBlock.Text = _settings.CharacterSyncAutoSyncBeforeLaunch
            ? L("Automatic sync before launch is enabled.")
            : L("Automatic sync before launch is disabled.");
    }

    private void AddTargetButton_Click(object sender, RoutedEventArgs e)
    {
        var target = SelectedAddTarget;
        var source = SelectedSource;
        if (target is null || source is null)
        {
            StatusTextBlock.Text = L("Select a master character and a target character folder first.");
            return;
        }

        if (string.Equals(source.Id, target.Id, StringComparison.OrdinalIgnoreCase))
        {
            StatusTextBlock.Text = L("The master character cannot also be a sync target.");
            return;
        }

        if (_settings.CharacterSyncTargets.Any(item =>
                string.Equals(item.FolderId, target.Id, StringComparison.OrdinalIgnoreCase)))
        {
            StatusTextBlock.Text = L("This character folder is already in the sync target list.");
            SyncTargetsListView.SelectedItem = _targetChoices.FirstOrDefault(item =>
                string.Equals(item.FolderId, target.Id, StringComparison.OrdinalIgnoreCase));
            return;
        }

        var label = TargetCharacterLabelTextBox.Text.Trim();
        if (label.Length > 0)
            _settings.CharacterFolderLabels[target.Id] = label;

        _settings.CharacterSyncTargets.Add(new CharacterSyncTarget
        {
            FolderId = target.Id,
            AutoSyncEnabled = true
        });

        _saveSettings();
        RefreshTargetChoices();
        SyncTargetsListView.SelectedItem = _targetChoices.FirstOrDefault(item =>
            string.Equals(item.FolderId, target.Id, StringComparison.OrdinalIgnoreCase));
        StatusTextBlock.Text = F("Added {0} to the sync target list.", target.DisplayName);
    }

    private void RemoveSelectedTargetButton_Click(object sender, RoutedEventArgs e)
    {
        var selected = SelectedSyncTarget;
        if (selected is null)
        {
            StatusTextBlock.Text = L("Select a sync target to remove.");
            return;
        }

        _settings.CharacterSyncTargets.RemoveAll(target =>
            string.Equals(target.FolderId, selected.FolderId, StringComparison.OrdinalIgnoreCase));
        _saveSettings();
        RefreshTargetChoices();
        StatusTextBlock.Text = F("Removed {0} from the sync target list.", selected.DisplayName);
    }

    private void SaveSourceSnapshotButton_Click(object sender, RoutedEventArgs e)
    {
        var source = SelectedSource;
        if (source is null)
        {
            StatusTextBlock.Text = L("Select a master character first.");
            return;
        }

        if (!ConfirmContinueWhileGameRunning())
            return;

        try
        {
            SaveCurrentPreferences();
            _settings.CharacterSyncSourceFolderId = source.Id;
            var result = _service.CreateFullFolderSnapshot(
                CharacterDataDirectoryTextBox.Text.Trim(), source.Id);

            UpdateSnapshotStatus();
            StatusTextBlock.Text = F(
                "Full master-character snapshot saved: {0} files across {1} folders.",
                result.FileCount, _service.GetSnapshotDirectoryNames(result.Location).Count);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = L("Unable to save the master character snapshot.") + " " + ex.Message;
            MessageBox.Show(this, L(ex.Message), L("Character snapshot failed"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void SyncSelectedTargetButton_Click(object sender, RoutedEventArgs e)
    {
        var target = SelectedSyncTarget;
        if (target is null)
        {
            StatusTextBlock.Text = L("Select a sync target first.");
            return;
        }

        RunManualSync([target.Model]);
    }

    private void SyncAllEnabledTargetsButton_Click(object sender, RoutedEventArgs e)
    {
        var enabled = _settings.CharacterSyncTargets.Where(target => target.AutoSyncEnabled).ToList();
        if (enabled.Count == 0)
        {
            StatusTextBlock.Text = L("There are no enabled sync targets.");
            return;
        }

        RunManualSync(enabled);
    }

    private void ChooseFilesButton_Click(object sender, RoutedEventArgs e)
    {
        var source = SelectedSource;
        if (source is null)
        {
            StatusTextBlock.Text = L("Select a master character first.");
            return;
        }

        try
        {
            SaveCurrentPreferences();
            _settings.CharacterSyncSourceFolderId = source.Id;
            var dataDirectory = CharacterDataDirectoryTextBox.Text.Trim();
            var snapshot = _service.CreateFullFolderSnapshot(dataDirectory, source.Id);
            var previewWindow = CreateFilePreviewWindow(
                snapshot,
                _settings.CharacterSyncTargets.ToList(),
                isSyncAction: false);

            if (previewWindow.ShowDialog() != true)
                return;

            _settings.CharacterSyncSelectedFiles = previewWindow.SelectedFiles.ToList();
            _saveSettings();
            UpdateSelectedFilesStatus();
            StatusTextBlock.Text = L("Character Sync file selection was saved.");
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = L("Unable to prepare the source file preview.") + " " + ex.Message;
            MessageBox.Show(this, L(ex.Message), L("Character Settings Sync"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private CharacterSyncFilePreviewWindow CreateFilePreviewWindow(
        CharacterSyncResult snapshot,
        IReadOnlyList<CharacterSyncTarget> targets,
        bool isSyncAction)
    {
        var targetIds = targets.Select(target => target.FolderId).ToList();
        var plan = _service.GetFullFolderSnapshotPreview(
            snapshot.Location,
            CharacterDataDirectoryTextBox.Text.Trim(),
            targetIds);

        var targetNames = targets.Select(target =>
            _settings.CharacterFolderLabels.TryGetValue(target.FolderId, out var label) &&
            !string.IsNullOrWhiteSpace(label)
                ? label
                : target.FolderId).ToList();

        return new CharacterSyncFilePreviewWindow(
            plan,
            _settings.CharacterSyncSelectedFiles,
            targetNames,
            isSyncAction,
            _settings.Language)
        {
            Owner = this
        };
    }

    private void RunManualSync(IReadOnlyList<CharacterSyncTarget> targets)
    {
        var source = SelectedSource;
        if (source is null)
        {
            StatusTextBlock.Text = L("Select a master character first.");
            return;
        }

        if (targets.Count == 0 || !ConfirmContinueWhileGameRunning())
            return;

        try
        {
            SaveCurrentPreferences();
            _settings.CharacterSyncSourceFolderId = source.Id;
            var dataDirectory = CharacterDataDirectoryTextBox.Text.Trim();

            // Create one immutable source snapshot before opening the preview. The
            // exact files and sizes shown to the player are the files later applied.
            var snapshot = _service.CreateFullFolderSnapshot(dataDirectory, source.Id);
            UpdateSnapshotStatus();

            var previewWindow = CreateFilePreviewWindow(snapshot, targets, isSyncAction: true);
            if (previewWindow.ShowDialog() != true)
                return;

            var selectedFiles = previewWindow.SelectedFiles;
            if (selectedFiles.Count == 0)
            {
                StatusTextBlock.Text = L("Select at least one file to continue.");
                return;
            }

            _settings.CharacterSyncSelectedFiles = selectedFiles.ToList();
            _saveSettings();
            UpdateSelectedFilesStatus();

            var result = _batch.SyncSnapshotTargets(
                snapshot.Location,
                dataDirectory,
                targets,
                selectedFiles);
            _saveSettings();
            UpdateSnapshotStatus();
            RefreshTargetChoices();
            ShowBatchResult(result);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = L("Character sync failed.") + " " + ex.Message;
            MessageBox.Show(this, L(ex.Message), L("Character sync failed"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void UpdateSelectedFilesStatus()
    {
        var count = _settings.CharacterSyncSelectedFiles?.Count ?? 0;
        SelectedFilesStatusTextBlock.Text = F(
            "Selected for sync: {0} file(s). Automatic sync before launch uses this saved selection.",
            count);
    }

    private void ShowBatchResult(CharacterSyncBatchResult result)
    {
        var summary = F(
            "Sync finished: {0} target(s) updated, {1} failed, {2} file(s) copied.",
            result.SuccessCount, result.FailureCount, result.TotalFilesCopied);
        var details = result.Targets.Select(target =>
        {
            var name = _settings.CharacterFolderLabels.TryGetValue(target.FolderId, out var label) &&
                       !string.IsNullOrWhiteSpace(label)
                ? label
                : target.FolderId;
            return target.Success
                ? F("✓ {0}: {1} file(s) copied.", name, target.FileCount)
                : F("✗ {0}: {1}", name, L(target.Error ?? "Unknown sync error"));
        });
        var message = summary + Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, details);
        StatusTextBlock.Text = summary;

        if (!result.Success)
            MessageBox.Show(this, message, L("Some character sync targets failed"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        else
            MessageBox.Show(this, message, L("Character sync completed"),
                MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void RestoreBackupButton_Click(object sender, RoutedEventArgs e)
    {
        var target = SelectedSyncTarget;
        if (target is null)
        {
            StatusTextBlock.Text = L("Select a sync target first.");
            return;
        }

        if (!ConfirmContinueWhileGameRunning())
            return;

        var answer = MessageBox.Show(
            this,
            F("Restore the latest pre-sync backup for {0}? This replaces the files included in that backup and removes files that did not exist before the sync.",
                target.DisplayName),
            L("Confirm restore"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
            return;

        try
        {
            var result = _service.RestoreLatestBackup(
                CharacterDataDirectoryTextBox.Text.Trim(), target.FolderId);
            StatusTextBlock.Text = F(
                "Backup restored for {0}. Restored or removed {1} file(s).",
                target.DisplayName, result.FileCount);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = L("Unable to restore the target backup.") + " " + ex.Message;
            MessageBox.Show(this, L(ex.Message), L("Restore failed"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private sealed class CharacterFolderChoice(CharacterSyncFolder folder, string displayName)
    {
        public string Id => folder.Id;
        public string Path => folder.Path;
        public string DisplayName { get; } = displayName;
    }

    private sealed class SyncTargetChoice : INotifyPropertyChanged
    {
        private readonly CharacterSyncTarget _model;
        private readonly Action _changed;

        public SyncTargetChoice(CharacterSyncTarget model, string displayName, Action changed)
        {
            _model = model;
            DisplayName = displayName;
            _changed = changed;
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public CharacterSyncTarget Model => _model;
        public string FolderId => _model.FolderId;
        public string DisplayName { get; }
        public string LastSyncedDisplay => _model.LastSyncedUtc?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? LocalizationService.Translate("Never", LocalizationService.CurrentLanguage);
        public bool AutoSyncEnabled
        {
            get => _model.AutoSyncEnabled;
            set
            {
                if (_model.AutoSyncEnabled == value)
                    return;
                _model.AutoSyncEnabled = value;
                OnPropertyChanged();
                _changed();
            }
        }

        private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
