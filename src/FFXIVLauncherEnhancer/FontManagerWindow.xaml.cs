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
    private readonly FontGeneratorInstallerService _fontGeneratorInstaller = new();
    private readonly ObservableCollection<SqPackFontProfile> _profiles = [];
    private readonly ObservableCollection<OptionSelection> _options = [];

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
            RefreshProfiles();
            RefreshFontGeneratorStatus();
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
    }

    private void ClearSelectedPackage()
    {
        SelectedPackageNameTextBlock.Text = LocalizationService.Translate("Select a font package", _language);
        SelectedPackageSummaryTextBlock.Text = LocalizationService.Translate(
            "Import a TTMP2 package to inspect its font resources.", _language);
        _options.Clear();
        PlannedResourcesDataGrid.ItemsSource = null;
        PlanSummaryTextBlock.Text = LocalizationService.Translate("No plan preview yet", _language);
    }

    private void ProfilesListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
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
                _options.Add(new OptionSelection(
                    SqPackFontPackageService.CreateOptionKey(option),
                    $"Page {option.PageIndex + 1} · {option.GroupName} · {option.Name} " +
                    $"({option.FontResourceCount} font files)",
                    option.Description,
                    false));
            }

            PlannedResourcesDataGrid.ItemsSource = null;
            PlanSummaryTextBlock.Text = LocalizationService.Translate("No plan preview yet", _language);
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
        var customName = ProfileNameTextBoxValue();

        foreach (var file in files)
        {
            try
            {
                var name = files.Length == 1 && !string.IsNullOrWhiteSpace(customName)
                    ? customName
                    : null;
                var profile = _packageService.ImportPackage(file, name);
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
            errors.Length == files.Length ? MessageBoxImage.Warning : MessageBoxImage.Information);
    }

    private string ProfileNameTextBoxValue() =>
        ProfilesListBox.SelectedItem is SqPackFontProfile profile &&
        string.IsNullOrWhiteSpace(profile.Name)
            ? string.Empty
            : string.Empty;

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
            var selectedOptions = _options
                .Where(x => x.IsSelected)
                .Select(x => x.Key)
                .ToArray();
            var plan = _packageService.BuildApplyPlan(profile.Id, selectedOptions);
            PlannedResourcesDataGrid.ItemsSource = plan.Resources;
            PlanSummaryTextBlock.Text = LocalizationService.Format(
                "{0} font resources · {1} selected options",
                _language,
                plan.Resources.Count,
                plan.SelectedOptionKeys.Count);

            StatusTextBlock.Text = LocalizationService.Translate(
                "SqPack plan preview generated. No game files were changed; live writes are not enabled in this build.",
                _language);
        }
        catch (Exception ex)
        {
            PlannedResourcesDataGrid.ItemsSource = null;
            PlanSummaryTextBlock.Text = LocalizationService.Translate(
                "Plan preview failed.", _language);
            StatusTextBlock.Text = ex.Message;
            MessageBox.Show(this, ex.Message,
                LocalizationService.Translate("Unable to Preview SqPack Plan", _language),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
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
