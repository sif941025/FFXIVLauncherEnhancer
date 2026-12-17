using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FFXIVLauncherEnhancer.Services;
using Microsoft.Win32;

namespace FFXIVLauncherEnhancer;

public partial class FontManagerWindow : Window
{
    private readonly string _language;
    private readonly SqPackFontPackageService _packageService = new();
    private readonly SqPackFontApplyService _applyService = new();
    private readonly FontGeneratorInstallerService _fontGeneratorInstaller = new();
    private readonly ObservableCollection<SqPackFontProfile> _profiles = [];
    private readonly ObservableCollection<OptionSelection> _options = [];

    private SqPackFontApplyPlan? _currentPlan;
    private bool _isBusy;
    private bool _hasRestorableBackup;

    public FontManagerWindow(string? language = null)
    {
        InitializeComponent();
        WindowIconHelper.TryApply(this);
        _language = LocalizationService.Normalize(language);

        ProfilesListBox.ItemsSource = _profiles;
        FontOptionsItemsControl.ItemsSource = _options;

        Loaded += (_, _) =>
        {
            LocalizationService.Apply(this, _language);

            if (string.IsNullOrWhiteSpace(GameFolderTextBox.Text))
            {
                var executable = new XivLauncherGamePathReader().ReadGameExecutablePath();
                var gameDirectory = executable is null ? null : Path.GetDirectoryName(executable);
                if (!string.IsNullOrWhiteSpace(gameDirectory))
                    GameFolderTextBox.Text = gameDirectory;
            }

            RefreshProfiles();
            RefreshFontGeneratorStatus();
            RefreshRestoreButtonState();
            UpdateActionButtons();
        };
    }

    private void RefreshProfiles(string? selectProfileId = null)
    {
        var selectedId = selectProfileId ??
                         (ProfilesListBox.SelectedItem as SqPackFontProfile)?.Id;
        _profiles.Clear();

        foreach (var profile in _packageService.GetProfiles())
            _profiles.Add(profile);

        ProfilesCountTextBlock.Text = LocalizationService.Format(
            "{0} TTMP2 package(s)", _language, _profiles.Count);

        if (selectedId is not null)
            ProfilesListBox.SelectedItem = _profiles.FirstOrDefault(x => x.Id == selectedId);

        if (ProfilesListBox.SelectedItem is null && _profiles.Count > 0)
            ProfilesListBox.SelectedIndex = 0;

        if (_profiles.Count == 0)
            ClearSelectedPackage();

        UpdateActionButtons();
    }

    private void ClearSelectedPackage()
    {
        _currentPlan = null;
        SelectedPackageNameTextBlock.Text = LocalizationService.Translate("Select a font package", _language);
        SelectedPackageSummaryTextBlock.Text = LocalizationService.Translate(
            "Import a TTMP2 package to inspect its font resources.", _language);
        _options.Clear();
        PlannedResourcesDataGrid.ItemsSource = null;
        PlanSummaryTextBlock.Text = LocalizationService.Translate("No plan preview yet", _language);
        UpdateActionButtons();
    }

    private void ProfilesListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _currentPlan = null;
        PlannedResourcesDataGrid.ItemsSource = null;
        PlanSummaryTextBlock.Text = LocalizationService.Translate("No plan preview yet", _language);

        if (ProfilesListBox.SelectedItem is not SqPackFontProfile profile)
        {
            ClearSelectedPackage();
            return;
        }

        try
        {
            var inspection = _packageService.InspectProfile(profile.Id);
            SelectedPackageNameTextBlock.Text = profile.Name;
            SelectedPackageSummaryTextBlock.Text = LocalizationService.Format(
                "{0} · TTMP {1} · {2} font files · {3} total resources",
                _language,
                profile.SourceFileName,
                profile.TtmpVersion,
                inspection.FontResourceCount,
                inspection.Resources.Count);

            _options.Clear();
            foreach (var option in inspection.Options)
            {
                var selection = new OptionSelection(
                    SqPackFontPackageService.CreateOptionKey(option),
                    $"Page {option.PageIndex + 1} · {option.GroupName} · {option.Name} " +
                    $"({option.FontResourceCount} font files)",
                    option.Description,
                    false);

                selection.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName != nameof(OptionSelection.IsSelected))
                        return;

                    _currentPlan = null;
                    PlannedResourcesDataGrid.ItemsSource = null;
                    PlanSummaryTextBlock.Text = LocalizationService.Translate("No plan preview yet", _language);
                    UpdateActionButtons();
                };
                _options.Add(selection);
            }

            StatusTextBlock.Text = inspection.Warnings.Count == 0
                ? LocalizationService.Translate("TTMP2 package integrity verified.", _language)
                : string.Join(Environment.NewLine, inspection.Warnings);
        }
        catch (Exception ex)
        {
            ClearSelectedPackage();
            StatusTextBlock.Text = LocalizationService.Format(
                "Unable to inspect font package: {0}", _language, ex.Message);
        }

        UpdateActionButtons();
    }

    private void ImportFontPackButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = LocalizationService.Translate("Import TTMP2 Font Package", _language),
            Filter = "TTMP2 font packages (*.ttmp2)|*.ttmp2",
            CheckFileExists = true,
            Multiselect = true
        };

        if (dialog.ShowDialog(this) == true)
            ImportFontPackages(dialog.FileNames);
    }

    private void ImportFontPackages(IEnumerable<string> paths)
    {
        var files = paths
            .Where(File.Exists)
            .Where(SqPackFontPackageService.IsSupportedPackage)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (files.Length == 0)
        {
            StatusTextBlock.Text = LocalizationService.Translate(
                "Choose one or more .ttmp2 font packages.", _language);
            return;
        }

        var importedIds = new List<string>();
        var errors = new List<string>();
        foreach (var file in files)
        {
            try
            {
                var profile = _packageService.ImportPackage(file);
                importedIds.Add(profile.Id);
            }
            catch (Exception ex)
            {
                errors.Add($"{Path.GetFileName(file)}: {ex.Message}");
            }
        }

        RefreshProfiles(importedIds.LastOrDefault());

        if (errors.Count == 0)
        {
            StatusTextBlock.Text = LocalizationService.Format(
                "Imported and validated {0} TTMP2 font package(s). No game files were changed.",
                _language,
                importedIds.Count);
            return;
        }

        var message = string.Join(Environment.NewLine, errors);
        StatusTextBlock.Text = LocalizationService.Format(
            "Import finished: {0} succeeded, {1} failed.", _language, importedIds.Count, errors.Count);
        MessageBox.Show(this, message,
            LocalizationService.Translate("TTMP2 Import Results", _language),
            MessageBoxButton.OK,
            errors.Count == files.Length ? MessageBoxImage.Warning : MessageBoxImage.Information);
    }

    private void PreviewApplyPlanButton_Click(object sender, RoutedEventArgs e)
    {
        if (ProfilesListBox.SelectedItem is not SqPackFontProfile profile)
        {
            StatusTextBlock.Text = LocalizationService.Translate(
                "Select a TTMP2 font package first.", _language);
            return;
        }

        try
        {
            var plan = BuildCurrentPlan(profile);
            _currentPlan = plan;
            PlannedResourcesDataGrid.ItemsSource = plan.Resources;
            PlanSummaryTextBlock.Text = LocalizationService.Format(
                "{0} font resources · {1} selected options",
                _language,
                plan.Resources.Count,
                plan.SelectedOptionKeys.Count);

            StatusTextBlock.Text = LocalizationService.Translate(
                "SqPack plan preview generated. Review the target paths before applying; all three target files will be backed up first.",
                _language);
        }
        catch (Exception ex)
        {
            _currentPlan = null;
            PlannedResourcesDataGrid.ItemsSource = null;
            PlanSummaryTextBlock.Text = LocalizationService.Translate(
                "Plan preview failed.", _language);
            StatusTextBlock.Text = ex.Message;
            MessageBox.Show(this, ex.Message,
                LocalizationService.Translate("Unable to Preview SqPack Plan", _language),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        UpdateActionButtons();
    }

    private SqPackFontApplyPlan BuildCurrentPlan(SqPackFontProfile profile)
    {
        var selectedOptions = _options
            .Where(x => x.IsSelected)
            .Select(x => x.Key)
            .ToArray();

        return _packageService.BuildApplyPlan(profile.Id, selectedOptions);
    }

    private async void ApplyFontButton_Click(object sender, RoutedEventArgs e)
    {
        if (ProfilesListBox.SelectedItem is not SqPackFontProfile profile)
        {
            StatusTextBlock.Text = LocalizationService.Translate(
                "Select a TTMP2 font package first.", _language);
            return;
        }

        if (string.IsNullOrWhiteSpace(GameFolderTextBox.Text))
        {
            StatusTextBlock.Text = LocalizationService.Translate(
                "Select the FFXIV game folder containing ffxiv_dx11.exe.", _language);
            return;
        }

        SqPackFontApplyPlan plan;
        try
        {
            plan = BuildCurrentPlan(profile);
            _currentPlan = plan;
            PlannedResourcesDataGrid.ItemsSource = plan.Resources;
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = ex.Message;
            MessageBox.Show(this, ex.Message,
                LocalizationService.Translate("Unable to Build SqPack Plan", _language),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            UpdateActionButtons();
            return;
        }

        var confirmation = LocalizationService.Format(
            "Apply {0} font resource(s) from '{1}' to this FFXIV installation? The game must be fully closed. Enhancer will first create SHA-256-verified backups of DAT0, INDEX and INDEX2, then stage and verify all changes before replacing the live files. This first writer supports only common/font resources in 000000.win32.dat0. Continue?",
            _language,
            plan.Resources.Count,
            plan.ProfileName);
        var answer = MessageBox.Show(
            this,
            confirmation,
            LocalizationService.Translate("Apply Font Resources", _language),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
            return;

        SetBusy(true);
        try
        {
            StatusTextBlock.Text = LocalizationService.Translate(
                "Reading and validating TTMP2 resource blocks...", _language);

            var payloads = await Task.Run(() =>
                _packageService.ReadResourcePayloads(profile.Id, plan));

            var progress = new Progress<SqPackFontWriteProgress>(value =>
            {
                StatusTextBlock.Text = LocalizationService.Format(
                    "{0:P0} · {1}: {2}",
                    _language,
                    value.Percent,
                    LocalizationService.Translate(value.Stage, _language),
                    value.Message);
            });

            var result = await _applyService.ApplyAsync(
                GameFolderTextBox.Text,
                plan,
                payloads,
                progress);

            _currentPlan = null;
            PlanSummaryTextBlock.Text = LocalizationService.Translate(
                "Applied. Restore Original before applying another package.", _language);

            StatusTextBlock.Text = LocalizationService.Format(
                "Applied {0} font resource(s). Backup: {1}. Fully restart FFXIV to load the new fonts.",
                _language,
                result.ResourceCount,
                result.BackupDirectory);

            SafetyTextBlock.Text = LocalizationService.Format(
                "Applied {0} font resource(s). Original DAT0, INDEX and INDEX2 are backed up at: {1}",
                _language,
                result.ResourceCount,
                result.BackupDirectory);

            MessageBox.Show(
                this,
                StatusTextBlock.Text,
                LocalizationService.Translate("SqPack Font Apply Complete", _language),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = LocalizationService.Format(
                "SqPack font apply failed: {0}", _language, ex.Message);
            MessageBox.Show(
                this,
                ex.Message,
                LocalizationService.Translate("SqPack Font Apply Failed", _language),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        finally
        {
            SetBusy(false);
            RefreshRestoreButtonState();
            UpdateActionButtons();
        }
    }

    private async void RestoreOriginalFontsButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(GameFolderTextBox.Text))
        {
            StatusTextBlock.Text = LocalizationService.Translate(
                "Select the FFXIV game folder containing ffxiv_dx11.exe.", _language);
            return;
        }

        RefreshRestoreButtonState();
        if (!_hasRestorableBackup)
        {
            StatusTextBlock.Text = LocalizationService.Translate(
                "No verified SqPack font backup was found for this installation.", _language);
            UpdateActionButtons();
            return;
        }

        var answer = MessageBox.Show(
            this,
            LocalizationService.Translate(
                "Restore Original will replace DAT0, INDEX and INDEX2 with the last SHA-256-verified backup. This removes the font changes from that transaction. Close every FFXIV client before continuing. Restore now?",
                _language),
            LocalizationService.Translate("Restore Original Fonts", _language),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
            return;

        SetBusy(true);
        try
        {
            var progress = new Progress<SqPackFontWriteProgress>(value =>
            {
                StatusTextBlock.Text = LocalizationService.Format(
                    "{0:P0} · {1}: {2}",
                    _language,
                    value.Percent,
                    LocalizationService.Translate(value.Stage, _language),
                    value.Message);
            });

            var result = await _applyService.RestoreLatestAsync(
                GameFolderTextBox.Text,
                progress);

            StatusTextBlock.Text = LocalizationService.Format(
                "Original font resources restored from backup {0}. Fully restart FFXIV.",
                _language,
                result.BackupDirectory);
            SafetyTextBlock.Text = LocalizationService.Translate(
                "Original DAT0, INDEX and INDEX2 were restored and their SHA-256 hashes verified.",
                _language);

            MessageBox.Show(
                this,
                StatusTextBlock.Text,
                LocalizationService.Translate("Restore Original Complete", _language),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = LocalizationService.Format(
                "SqPack restore failed: {0}", _language, ex.Message);
            MessageBox.Show(
                this,
                ex.Message,
                LocalizationService.Translate("SqPack Restore Failed", _language),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        finally
        {
            SetBusy(false);
            RefreshRestoreButtonState();
            UpdateActionButtons();
        }
    }

    private void GameFolderTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _currentPlan = null;
        PlannedResourcesDataGrid.ItemsSource = null;
        PlanSummaryTextBlock.Text = LocalizationService.Translate("No plan preview yet", _language);
        RefreshRestoreButtonState();
        UpdateActionButtons();
    }

    private void BrowseGameFolderButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = LocalizationService.Translate("Select FFXIV game folder", _language),
            Multiselect = false,
            InitialDirectory = Directory.Exists(GameFolderTextBox.Text)
                ? GameFolderTextBox.Text
                : Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)
        };

        if (dialog.ShowDialog(this) == true)
            GameFolderTextBox.Text = dialog.FolderName;
    }

    private void RefreshRestoreButtonState()
    {
        _hasRestorableBackup = false;
        if (string.IsNullOrWhiteSpace(GameFolderTextBox.Text))
            return;

        try
        {
            _hasRestorableBackup =
                _applyService.GetLatestBackupDirectory(GameFolderTextBox.Text) is not null;
        }
        catch
        {
            _hasRestorableBackup = false;
        }
    }

    private void UpdateActionButtons()
    {
        var hasProfile = ProfilesListBox.SelectedItem is SqPackFontProfile;
        var hasGamePath = !string.IsNullOrWhiteSpace(GameFolderTextBox.Text);

        ImportFontButton.IsEnabled = !_isBusy;
        BrowseGameFolderButton.IsEnabled = !_isBusy;
        ProfilesListBox.IsEnabled = !_isBusy;
        PreviewPlanButton.IsEnabled = !_isBusy && hasProfile;
        DeleteProfileButton.IsEnabled = !_isBusy && hasProfile;
        ApplyFontButton.IsEnabled = !_isBusy && hasProfile && hasGamePath && _currentPlan is not null;
        RestoreOriginalFontsButton.IsEnabled = !_isBusy && hasGamePath && _hasRestorableBackup;
        FontGeneratorButton.IsEnabled = !_isBusy;
    }

    private void SetBusy(bool busy)
    {
        _isBusy = busy;
        UpdateActionButtons();
    }

    private void DeleteProfileButton_Click(object sender, RoutedEventArgs e)
    {
        if (ProfilesListBox.SelectedItem is not SqPackFontProfile profile)
            return;

        var answer = MessageBox.Show(this,
            LocalizationService.Format(
                "Delete the stored TTMP2 font package '{0}'?", _language, profile.Name),
            LocalizationService.Translate("Delete Font Package", _language),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
            return;

        try
        {
            _packageService.DeleteProfile(profile.Id);
            RefreshProfiles();
            StatusTextBlock.Text = LocalizationService.Format(
                "Deleted font package '{0}'.", _language, profile.Name);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = ex.Message;
        }
    }

    private void OpenPackageFolderButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_packageService.ProfilesDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = _packageService.ProfilesDirectory,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = ex.Message;
        }
    }

    private void RefreshFontGeneratorStatus()
    {
        var executable = _fontGeneratorInstaller.FindExecutable();
        FontGeneratorButton.Content = executable is null
            ? LocalizationService.Translate("Download Font Generator", _language)
            : LocalizationService.Translate("Open Font Generator", _language);
        FontGeneratorStatusTextBlock.Text = executable is null
            ? LocalizationService.Translate(
                "The official font generator is not installed. Enhancer can download and verify it for you.",
                _language)
            : LocalizationService.Translate(
                "The official font generator is installed and ready.", _language);
    }

    private async void FontGeneratorButton_Click(object sender, RoutedEventArgs e)
    {
        FontGeneratorButton.IsEnabled = false;
        try
        {
            var progress = new Progress<double>(value =>
            {
                StatusTextBlock.Text = LocalizationService.Format(
                    "Downloading the official font generator... {0:P0}", _language, value);
            });

            var executable = await _fontGeneratorInstaller.EnsureInstalledAsync(progress);
            Process.Start(new ProcessStartInfo
            {
                FileName = executable,
                WorkingDirectory = Path.GetDirectoryName(executable)!,
                UseShellExecute = true
            });

            StatusTextBlock.Text = LocalizationService.Translate(
                "Font Generator launched. Export your font as a .ttmp2 package, then import it here.",
                _language);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = ex.Message;
            MessageBox.Show(this, ex.Message,
                LocalizationService.Translate("Font Generator Error", _language),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            FontGeneratorButton.IsEnabled = true;
            RefreshFontGeneratorStatus();
        }
    }

    private void FontManager_PreviewDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) &&
                    e.Data.GetData(DataFormats.FileDrop) is string[] paths &&
                    paths.Any(path => File.Exists(path) &&
                                      SqPackFontPackageService.IsSupportedPackage(path))
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void FontManager_PreviewDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) &&
            e.Data.GetData(DataFormats.FileDrop) is string[] paths)
        {
            ImportFontPackages(paths);
        }

        e.Handled = true;
    }

    private sealed class OptionSelection : INotifyPropertyChanged
    {
        private bool _isSelected;

        public OptionSelection(string key, string displayText, string description, bool isSelected)
        {
            Key = key;
            DisplayText = displayText;
            Description = description;
            _isSelected = isSelected;
        }

        public string Key { get; }
        public string DisplayText { get; }
        public string Description { get; }

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value)
                    return;
                _isSelected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
