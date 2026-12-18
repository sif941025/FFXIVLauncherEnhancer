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
    private readonly TexToolsFontModService _texToolsService;
    private readonly FontGeneratorInstallerService _fontGeneratorInstaller = new();
    private readonly ObservableCollection<SqPackFontProfile> _profiles = [];
    private readonly ObservableCollection<OptionSelection> _options = [];

    private SqPackFontApplyPlan? _currentPlan;
    private TexToolsFontInstallState _installState = new(false, false, null, null);
    private bool _isBusy;

    public FontManagerWindow(string? language = null)
    {
        InitializeComponent();
        WindowIconHelper.TryApply(this);
        _language = LocalizationService.Normalize(language);
        _texToolsService = new TexToolsFontModService(_packageService);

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
            RefreshSelectedProfileState();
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
        _installState = new TexToolsFontInstallState(false, false, null, null);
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
                    PlanSummaryTextBlock.Text = LocalizationService.Translate(
                        "No plan preview yet", _language);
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

        RefreshSelectedProfileState();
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

    private async void PreviewApplyPlanButton_Click(object sender, RoutedEventArgs e)
    {
        if (ProfilesListBox.SelectedItem is not SqPackFontProfile profile)
        {
            StatusTextBlock.Text = LocalizationService.Translate(
                "Select a TTMP2 font package first.", _language);
            return;
        }

        SetBusy(true);
        _currentPlan = null;
        try
        {
            var plan = BuildCurrentPlan(profile);
            StatusTextBlock.Text = LocalizationService.Translate(
                "Checking FDT glyph references against FFXIV texture-page limits...", _language);

            var compatibilityIssues = await _texToolsService.ValidateFontPackageCompatibilityAsync(
                profile.Id,
                plan);
            if (compatibilityIssues.Count > 0)
            {
                throw new InvalidDataException(
                    FdtTextureCompatibilityValidator.FormatIssues(compatibilityIssues));
            }

            _currentPlan = plan;
            PlannedResourcesDataGrid.ItemsSource = plan.Resources;
            PlanSummaryTextBlock.Text = LocalizationService.Format(
                "{0} font resources · {1} selected options",
                _language,
                plan.Resources.Count,
                plan.SelectedOptionKeys.Count);

            StatusTextBlock.Text = LocalizationService.Translate(
                "Preview validated. TexTools will handle the game-file transaction when you install this profile.",
                _language);
        }
        catch (Exception ex)
        {
            _currentPlan = null;
            PlannedResourcesDataGrid.ItemsSource = null;
            PlanSummaryTextBlock.Text = LocalizationService.Translate("Plan preview failed.", _language);
            StatusTextBlock.Text = LocalizationService.Translate(ex.Message, _language);
            MessageBox.Show(this, LocalizationService.Translate(ex.Message, _language),
                LocalizationService.Translate("Unable to Preview Font Package", _language),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            SetBusy(false);
        }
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
            return;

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
            StatusTextBlock.Text = LocalizationService.Translate(ex.Message, _language);
            MessageBox.Show(this, LocalizationService.Translate(ex.Message, _language),
                LocalizationService.Translate("Unable to Build Font Preview", _language),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            UpdateActionButtons();
            return;
        }

        var action = _installState.IsInstalled ? "enable" : "install";
        var answer = MessageBox.Show(
            this,
            LocalizationService.Format(
                "TexTools will {0} {1} font resource(s) from '{2}' using its own mod transaction system. FFXIV must be fully closed. Only common/font FDT/TEX resources are passed to the framework. Continue?",
                _language,
                action,
                plan.Resources.Count,
                plan.ProfileName),
            LocalizationService.Translate("Install Font Mod with TexTools", _language),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (answer != MessageBoxResult.Yes)
            return;

        SetBusy(true);
        try
        {
            var progress = new Progress<TexToolsFontEngineProgress>(value =>
            {
                StatusTextBlock.Text = LocalizationService.Format(
                    "{0:P0} · {1}", _language, value.Percent, value.Message);
            });

            var result = await _texToolsService.InstallOrEnableAsync(
                GameFolderTextBox.Text,
                profile,
                plan,
                progress);

            RefreshSelectedProfileState();
            StatusTextBlock.Text = LocalizationService.Format(
                result.WasAlreadyInstalled
                    ? "Font profile '{0}' was enabled through TexTools. Restart FFXIV to load it."
                    : "Installed {1} font resource(s) from '{0}' through TexTools. Restart FFXIV to load them.",
                _language,
                profile.Name,
                result.ResourceCount);

            SafetyTextBlock.Text = LocalizationService.Translate(
                "The font mod is managed by TexTools' mod list and transaction engine. Disable or uninstall it here to restore the previous resource offsets.",
                _language);

            MessageBox.Show(this, StatusTextBlock.Text,
                LocalizationService.Translate("TexTools Font Operation Complete", _language),
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = LocalizationService.Format(
                "TexTools font operation failed: {0}", _language, ex.Message);
            MessageBox.Show(this, LocalizationService.Translate(ex.Message, _language),
                LocalizationService.Translate("TexTools Font Operation Failed", _language),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            SetBusy(false);
            RefreshSelectedProfileState();
            UpdateActionButtons();
        }
    }

    private async void RestoreOriginalFontsButton_Click(object sender, RoutedEventArgs e)
    {
        if (ProfilesListBox.SelectedItem is not SqPackFontProfile profile)
            return;
        if (string.IsNullOrWhiteSpace(GameFolderTextBox.Text))
        {
            StatusTextBlock.Text = LocalizationService.Translate(
                "Select the FFXIV game folder containing ffxiv_dx11.exe.", _language);
            return;
        }

        var answer = MessageBox.Show(
            this,
            LocalizationService.Translate(
                "TexTools will disable this font mod and return the affected resource references to their previously recorded state. Other installed mods are not intentionally removed. Continue?",
                _language),
            LocalizationService.Translate("Disable Font Mod", _language),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
            return;

        SetBusy(true);
        try
        {
            var progress = new Progress<TexToolsFontEngineProgress>(value =>
            {
                StatusTextBlock.Text = LocalizationService.Format(
                    "{0:P0} · {1}", _language, value.Percent, value.Message);
            });

            await _texToolsService.SetEnabledAsync(
                GameFolderTextBox.Text,
                profile,
                enabled: false,
                progress);

            RefreshSelectedProfileState();
            StatusTextBlock.Text = LocalizationService.Translate(
                "The font mod is disabled through TexTools. Restart FFXIV to load the previous font resources.",
                _language);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = LocalizationService.Format(
                "Unable to disable the font mod: {0}", _language, ex.Message);
            MessageBox.Show(this, LocalizationService.Translate(ex.Message, _language),
                LocalizationService.Translate("Disable Font Mod Failed", _language),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            SetBusy(false);
            RefreshSelectedProfileState();
            UpdateActionButtons();
        }
    }

    private async void RestoreDefaultFontsButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(GameFolderTextBox.Text))
        {
            StatusTextBlock.Text = LocalizationService.Translate(
                "Select the FFXIV game folder containing ffxiv_dx11.exe.", _language);
            return;
        }

        var managedCount = _texToolsService.GetManagedFontInstallCount(GameFolderTextBox.Text);
        if (managedCount == 0)
        {
            StatusTextBlock.Text = LocalizationService.Translate(
                "No Enhancer-managed font mods are installed in this FFXIV installation.", _language);
            UpdateActionButtons();
            return;
        }

        var answer = MessageBox.Show(
            this,
            LocalizationService.Format(
                "Remove all {0} Enhancer-managed font mod pack(s) from this FFXIV installation? TexTools will restore each resource to the offset recorded before Enhancer installed it. Other TexTools/Penumbra mods will not be removed, and imported TTMP2 packages will be kept. If a base font was already modified before installation, this cannot recreate the official original file; XIVLauncher Repair game files may still be required.",
                _language,
                managedCount),
            LocalizationService.Translate("Restore Default Fonts", _language),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (answer != MessageBoxResult.Yes)
            return;

        SetBusy(true);
        try
        {
            var progress = new Progress<TexToolsFontEngineProgress>(value =>
            {
                StatusTextBlock.Text = LocalizationService.Format(
                    "{0:P0} · {1}", _language, value.Percent, value.Message);
            });

            var result = await _texToolsService.RestoreDefaultFontsAsync(
                GameFolderTextBox.Text,
                progress);

            RefreshSelectedProfileState();
            StatusTextBlock.Text = LocalizationService.Format(
                "Restored {0} Enhancer-managed font mod(s) to their previously recorded resource offsets. Cleaned {1} stale install record(s). Restart FFXIV to load the restored font state.",
                _language,
                result.RemovedModPacks,
                result.StaleInstallRecordsCleaned);

            MessageBox.Show(
                this,
                StatusTextBlock.Text + Environment.NewLine + Environment.NewLine +
                LocalizationService.Translate(
                    "Imported TTMP2 packages were kept. This restores TexTools' recorded pre-install offsets, not a byte-for-byte copy of official game files.",
                    _language),
                LocalizationService.Translate("Restore Default Fonts Complete", _language),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = LocalizationService.Format(
                "Unable to restore default fonts: {0}", _language, ex.Message);
            MessageBox.Show(this, LocalizationService.Translate(ex.Message, _language),
                LocalizationService.Translate("Restore Default Fonts Failed", _language),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        finally
        {
            SetBusy(false);
            RefreshSelectedProfileState();
            UpdateActionButtons();
        }
    }

    private void GameFolderTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        RefreshSelectedProfileState();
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

    private void RefreshSelectedProfileState()
    {
        _installState = ProfilesListBox.SelectedItem is SqPackFontProfile profile
            ? _texToolsService.GetInstallState(profile)
            : new TexToolsFontInstallState(false, false, null, null);

        if (ProfilesListBox.SelectedItem is SqPackFontProfile selected)
        {
            var baseText = $"{selected.SourceFileName} · TTMP {selected.TtmpVersion} · {selected.FontResourceCount} font files";
            var stateText = !_installState.IsInstalled
                ? LocalizationService.Translate("Not installed in TexTools", _language)
                : LocalizationService.Translate(
                    _installState.IsEnabled ? "Installed · Enabled" : "Installed · Disabled",
                    _language);
            SelectedPackageSummaryTextBlock.Text = baseText + " · " + stateText;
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
        ApplyFontButton.IsEnabled = !_isBusy && hasProfile && hasGamePath && _currentPlan is not null &&
                                    (!_installState.IsInstalled || !_installState.IsEnabled);
        ApplyFontButton.Content = _installState.IsInstalled
            ? LocalizationService.Translate("Enable Font Mod", _language)
            : LocalizationService.Translate("Install Font Mod", _language);
        RestoreOriginalFontsButton.IsEnabled = !_isBusy && hasProfile && hasGamePath &&
                                               _installState.IsInstalled && _installState.IsEnabled;
        RestoreOriginalFontsButton.Content = LocalizationService.Translate("Disable Font Mod", _language);
        RestoreDefaultFontsButton.IsEnabled = !_isBusy && hasGamePath &&
            _texToolsService.GetManagedFontInstallCount(GameFolderTextBox.Text) > 0;
        DeleteProfileButton.Content = _installState.IsInstalled
            ? LocalizationService.Translate("Uninstall & Delete", _language)
            : LocalizationService.Translate("Delete Package", _language);
        FontGeneratorButton.IsEnabled = !_isBusy;
    }

    private void SetBusy(bool busy)
    {
        _isBusy = busy;
        UpdateActionButtons();
    }

    private async void DeleteProfileButton_Click(object sender, RoutedEventArgs e)
    {
        if (ProfilesListBox.SelectedItem is not SqPackFontProfile profile)
            return;

        var needsUninstall = _texToolsService.GetInstallState(profile).IsInstalled;
        var question = needsUninstall
            ? LocalizationService.Format(
                "Uninstall '{0}' from the selected FFXIV installation and delete its stored TTMP2 package?",
                _language, profile.Name)
            : LocalizationService.Format("Delete the stored TTMP2 package '{0}'?", _language, profile.Name);
        var answer = MessageBox.Show(this, question,
            LocalizationService.Translate("Delete Font Package", _language),
            MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
            return;

        SetBusy(true);
        try
        {
            if (needsUninstall)
            {
                if (string.IsNullOrWhiteSpace(GameFolderTextBox.Text))
                    throw new InvalidOperationException("Select the FFXIV installation where this font was installed.");

                await _texToolsService.UninstallAsync(GameFolderTextBox.Text, profile);
            }

            _packageService.DeleteProfile(profile.Id);
            RefreshProfiles();
            StatusTextBlock.Text = LocalizationService.Format(
                "Deleted font package '{0}'.", _language, profile.Name);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = LocalizationService.Translate(ex.Message, _language);
            MessageBox.Show(this, LocalizationService.Translate(ex.Message, _language),
                LocalizationService.Translate("Unable to Delete Font Package", _language),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            SetBusy(false);
            UpdateActionButtons();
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
            StatusTextBlock.Text = LocalizationService.Translate(ex.Message, _language);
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
            StatusTextBlock.Text = LocalizationService.Translate(ex.Message, _language);
            MessageBox.Show(this, LocalizationService.Translate(ex.Message, _language),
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
