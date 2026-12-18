using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FFXIVLauncherEnhancer.Services;
using Microsoft.Win32;
using xivModdingFramework.Mods;
using xivModdingFramework.Helpers;

namespace FFXIVLauncherEnhancer;

public partial class TexToolsModManagerWindow : Window
{
    private readonly string _language;
    private readonly TexToolsModImportService _importService = new();
    private readonly bool _initialFontsOnly;
    private IReadOnlyList<TexToolsInstalledModPack> _installedMods = [];
    private TexToolsModPackagePreview? _preview;
    private bool _isBusy;
    private bool _hasImportedCurrentPreview;

    private string L(string text) => LocalizationService.Translate(text, _language);
    private string F(string template, params object?[] args) =>
        LocalizationService.Format(template, _language, args);

    public TexToolsModManagerWindow(string? language = null, bool showOnlyFontMods = false)
    {
        InitializeComponent();
        WindowIconHelper.TryApply(this);
        _language = LocalizationService.Normalize(language);
        _initialFontsOnly = showOnlyFontMods;
        ValidateFontPackageButton.Visibility = _initialFontsOnly ? Visibility.Visible : Visibility.Collapsed;

        Loaded += async (_, _) =>
        {
            LocalizationService.Apply(this, _language);
            if (string.IsNullOrWhiteSpace(GameFolderTextBox.Text))
            {
                var executable = new XivLauncherGamePathReader().ReadGameExecutablePath();
                var gameDirectory = executable is null ? null : Path.GetDirectoryName(executable);
                if (!string.IsNullOrWhiteSpace(gameDirectory))
                    GameFolderTextBox.Text = gameDirectory;
            }

            var detectedPenumbraDirectory = PenumbraAPI.GetPenumbraDirectory();
            if (!string.IsNullOrWhiteSpace(detectedPenumbraDirectory))
                PenumbraDirectoryTextBox.Text = detectedPenumbraDirectory.Trim();

            ModFilterComboBox.SelectedIndex = _initialFontsOnly ? 1 : 0;
            UpdateImportTargetUi();
            UpdateImportButton();
            await RefreshInstalledModsAsync();
        };
    }

    private async void RefreshInstalledModsButton_Click(object sender, RoutedEventArgs e)
    {
        await RefreshInstalledModsAsync();
    }

    private void ValidateFontPackageButton_Click(object sender, RoutedEventArgs e)
    {
        var window = new ResourceManagerWindow(_language) { Owner = this };
        window.ShowDialog();
    }

    private async void ModFilterComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded)
            return;
        ApplyInstalledModFilter();
    }

    private void InstalledModsListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateInstalledModActions();
    }

    private async Task RefreshInstalledModsAsync(
        string? selectModPackName = null,
        bool manageBusy = true)
    {
        if (string.IsNullOrWhiteSpace(GameFolderTextBox.Text))
        {
            InstalledModsStatusTextBlock.Text = L("Select the FFXIV game folder first.");
            _installedMods = [];
            ApplyInstalledModFilter();
            return;
        }

        if (manageBusy)
            SetBusy(true);

        InstalledModsStatusTextBlock.Text = L("Reading TexTools Mod List...");
        try
        {
            _installedMods = await _importService.GetInstalledModPacksAsync(GameFolderTextBox.Text);
            ApplyInstalledModFilter();

            if (!string.IsNullOrWhiteSpace(selectModPackName))
            {
                var selected = _installedMods.FirstOrDefault(x =>
                    string.Equals(x.Name, selectModPackName, StringComparison.OrdinalIgnoreCase));
                if (selected is not null)
                    InstalledModsListView.SelectedItem = selected;
            }

            var fontOnlyCount = _installedMods.Count(x => x.IsFontOnly);
            var fontMixedCount = _installedMods.Count(x => x.ContainsFontResources && !x.IsFontOnly);
            InstalledModsStatusTextBlock.Text = F(
                "Loaded {0} package(s) directly from TexTools' Mod List. {1} font-only package(s), {2} mixed package(s).",
                _installedMods.Count, fontOnlyCount, fontMixedCount);
        }
        catch (Exception ex)
        {
            _installedMods = [];
            ApplyInstalledModFilter();
            InstalledModsStatusTextBlock.Text = F("Unable to read the TexTools Mod List: {0}", ex.Message);
        }
        finally
        {
            if (manageBusy)
                SetBusy(false);
            UpdateInstalledModActions();
        }
    }

    private void ApplyInstalledModFilter()
    {
        var filter = ModFilterComboBox.SelectedIndex;
        var visible = filter switch
        {
            1 => _installedMods.Where(x => x.ContainsFontResources).ToList(),
            2 => _installedMods.Where(x => !x.ContainsFontResources).ToList(),
            _ => _installedMods.ToList()
        };

        InstalledModsListView.ItemsSource = visible;
        InstalledModsCountTextBlock.Text = F(
            "{0} shown · {1} total in TexTools Mod List", visible.Count, _installedMods.Count);
        UpdateInstalledModActions();
    }

    private void UpdateInstalledModActions()
    {
        var selected = InstalledModsListView.SelectedItem as TexToolsInstalledModPack;
        var hasGamePath = !string.IsNullOrWhiteSpace(GameFolderTextBox.Text);
        EnableSelectedModButton.IsEnabled = !_isBusy && hasGamePath &&
                                            selected is not null && selected.State != "Enabled";
        DisableSelectedModButton.IsEnabled = !_isBusy && hasGamePath &&
                                             selected is not null && selected.State != "Disabled";
        UninstallSelectedModButton.IsEnabled = !_isBusy && hasGamePath && selected is not null;
        RestoreDefaultFontsButton.IsEnabled = !_isBusy && hasGamePath &&
                                             _installedMods.Any(x => x.IsFontOnly && x.IsEnhancerManaged);
        RefreshInstalledModsButton.IsEnabled = !_isBusy && hasGamePath;
    }

    private async void EnableSelectedModButton_Click(object sender, RoutedEventArgs e)
    {
        if (InstalledModsListView.SelectedItem is not TexToolsInstalledModPack selected)
            return;

        await ChangeSelectedModStateAsync(selected, enabled: true);
    }

    private async void DisableSelectedModButton_Click(object sender, RoutedEventArgs e)
    {
        if (InstalledModsListView.SelectedItem is not TexToolsInstalledModPack selected)
            return;

        await ChangeSelectedModStateAsync(selected, enabled: false);
    }

    private async Task ChangeSelectedModStateAsync(TexToolsInstalledModPack selected, bool enabled)
    {
        var action = enabled ? L("enable") : L("disable");
        var answer = MessageBox.Show(
            this,
            F("TexTools will {0} '{1}'. Close FFXIV before changing mod states. Continue?",
                action, selected.Name),
            enabled ? L("Enable Mod Pack") : L("Disable Mod Pack"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
            return;

        SetBusy(true);
        try
        {
            await _importService.SetModPackEnabledAsync(
                GameFolderTextBox.Text,
                selected.Name,
                enabled);
            await RefreshInstalledModsAsync(selected.Name, manageBusy: false);
            InstalledModsStatusTextBlock.Text = F(
                "'{0}' was {1} through TexTools. Restart FFXIV to load the change.",
                selected.Name, enabled ? L("enable") : L("disable"));
        }
        catch (Exception ex)
        {
            InstalledModsStatusTextBlock.Text = F("Mod operation failed: {0}", ex.Message);
            MessageBox.Show(this, L(ex.Message), L("TexTools Mod Operation Failed"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void UninstallSelectedModButton_Click(object sender, RoutedEventArgs e)
    {
        if (InstalledModsListView.SelectedItem is not TexToolsInstalledModPack selected)
            return;

        var answer = MessageBox.Show(
            this,
            F("Uninstall '{0}'? TexTools will restore the previous resource offsets for this mod pack. Other mod packs will be kept. Close FFXIV before continuing.",
                selected.Name),
            L("Uninstall Mod Pack"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
            return;

        SetBusy(true);
        try
        {
            await _importService.UninstallModPackAsync(GameFolderTextBox.Text, selected.Name);
            await RefreshInstalledModsAsync(manageBusy: false);
            InstalledModsStatusTextBlock.Text = F(
                "'{0}' was removed through TexTools. Restart FFXIV to load the restored resources.",
                selected.Name);
        }
        catch (Exception ex)
        {
            InstalledModsStatusTextBlock.Text = F("TexTools uninstall failed: {0}", ex.Message);
            MessageBox.Show(this, L(ex.Message), L("TexTools Uninstall Failed"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void RestoreDefaultFontsButton_Click(object sender, RoutedEventArgs e)
    {
        var count = _installedMods.Count(x => x.IsFontOnly && x.IsEnhancerManaged);
        if (count == 0)
            return;

        var answer = MessageBox.Show(
            this,
            F("Remove {0} font-only mod pack(s) and restore their previous resource offsets through TexTools? Mixed packages that also contain non-font resources will be left untouched. Close FFXIV before continuing.",
                count),
            L("Restore Default Fonts"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
            return;

        SetBusy(true);
        try
        {
            var removed = await _importService.RestoreDefaultFontModsAsync(GameFolderTextBox.Text);
            await RefreshInstalledModsAsync(manageBusy: false);
            InstalledModsStatusTextBlock.Text = F(
                "Restored the previous resources for {0} Enhancer-managed font-only mod pack(s). Other TexTools packages and mixed packages were left untouched. Restart FFXIV to load the restored fonts.",
                removed);
        }
        catch (Exception ex)
        {
            InstalledModsStatusTextBlock.Text = F("Restore default fonts failed: {0}", ex.Message);
            MessageBox.Show(this, L(ex.Message), L("Restore Default Fonts Failed"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void ChooseModButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = L("Choose a TexTools or Penumbra mod package"),
            Filter = "Supported mod packages (*.pmp;*.ttmp;*.ttmp2;*.json)|*.pmp;*.ttmp;*.ttmp2;*.json|Penumbra mod packs (*.pmp)|*.pmp|TexTools mod packs (*.ttmp;*.ttmp2)|*.ttmp;*.ttmp2|Penumbra meta.json|meta.json|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog(this) == true)
            await LoadPreviewAsync(dialog.FileName);
    }

    private async void ChooseFolderButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = L("Choose an unpacked Penumbra mod folder"),
            Multiselect = false,
            InitialDirectory = Directory.Exists(GameFolderTextBox.Text)
                ? GameFolderTextBox.Text
                : Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)
        };

        if (dialog.ShowDialog(this) == true)
            await LoadPreviewAsync(dialog.FolderName);
    }

    private async Task LoadPreviewAsync(string path)
    {
        SetBusy(true);
        StatusTextBlock.Text = L("Reading package with TexTools...");
        OptionsPanel.Children.Clear();
        ImportProgressBar.Visibility = Visibility.Collapsed;

        var previous = _preview;
        _preview = null;
        previous?.Dispose();

        try
        {
            var preview = await _importService.LoadPreviewAsync(path);
            _preview = preview;
            _hasImportedCurrentPreview = false;

            PackageNameTextBlock.Text = string.IsNullOrWhiteSpace(preview.PackageName)
                ? Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
                : preview.PackageName;
            PackageTypeTextBlock.Text = GetPackageTypeLabel(preview.PackageType);
            PackagePathTextBlock.Text = preview.SourcePath;

            PackageSummaryTextBlock.Text =
                $"{preview.Author}\n" +
                $"{preview.PageCount} page(s) · {preview.GroupCount} group(s) · " +
                $"{preview.OptionCount} option(s) · {preview.ResourceCount} unpacked resource(s)\n\n" +
                L("The package was read by the native TexTools framework. No game DAT or INDEX files have been changed.");

            RenderOptions();
            StatusTextBlock.Text = L("Package loaded. Review the selected options, then import.");
            UpdateSelectionSummary();
        }
        catch (Exception ex)
        {
            _preview?.Dispose();
            _preview = null;
            PackageNameTextBlock.Text = L("Unable to load package");
            PackageTypeTextBlock.Text = string.Empty;
            PackagePathTextBlock.Text = path;
            PackageSummaryTextBlock.Text = F("Unable to load package: {0}", ex.Message);
            StatusTextBlock.Text = F("Unable to load package: {0}", ex.Message);
            MessageBox.Show(this, L(ex.Message), L("TexTools Package Error"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            UpdateImportButton();
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void RenderOptions()
    {
        OptionsPanel.Children.Clear();
        if (_preview is null)
            return;

        var pageNumber = 0;
        foreach (var page in _preview.WizardData.DataPages)
        {
            pageNumber++;
            var pagePanel = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            var pageGroup = new GroupBox
            {
                Header = string.IsNullOrWhiteSpace(page.Name) ? F("Page {0}", pageNumber) : page.Name,
                Padding = new Thickness(8),
                Margin = new Thickness(0, 0, 0, 6),
                Foreground = (System.Windows.Media.Brush)FindResource("ThemeBrush_F3F4F6"),
                Background = (System.Windows.Media.Brush)FindResource("ThemeBrush_111722"),
                BorderBrush = (System.Windows.Media.Brush)FindResource("ThemeBrush_2C3545")
            };

            var groupsPanel = new StackPanel();
            foreach (var group in page.Groups)
            {
                if (group.Options.Count == 0)
                    continue;

                var groupPanel = new StackPanel();
                var groupBox = new GroupBox
                {
                    Header = $"{group.Name} · {(group.OptionType == EOptionType.Single ? L("Choose one") : L("Choose any"))}",
                    Padding = new Thickness(8),
                    Margin = new Thickness(0, 3, 0, 8),
                    Foreground = (System.Windows.Media.Brush)FindResource("ThemeBrush_F3F4F6"),
                    BorderBrush = (System.Windows.Media.Brush)FindResource("ThemeBrush_2C3545")
                };

                var radioGroupName = "mod_group_" + Guid.NewGuid().ToString("N");
                foreach (var option in group.Options)
                {
                    var label = string.IsNullOrWhiteSpace(option.Description)
                        ? option.Name
                        : $"{option.Name} — {option.Description}";

                    if (group.OptionType == EOptionType.Single)
                    {
                        var radio = new RadioButton
                        {
                            Content = label,
                            ToolTip = option.Description,
                            IsChecked = option.Selected,
                            GroupName = radioGroupName,
                            Margin = new Thickness(2, 4, 2, 4),
                            Foreground = (System.Windows.Media.Brush)FindResource("ThemeBrush_F3F4F6")
                        };
                        radio.Checked += (_, _) =>
                        {
                            foreach (var sibling in group.Options)
                                sibling.Selected = ReferenceEquals(sibling, option);
                            UpdateSelectionSummary();
                        };
                        groupPanel.Children.Add(radio);
                    }
                    else
                    {
                        var check = new CheckBox
                        {
                            Content = label,
                            ToolTip = option.Description,
                            IsChecked = option.Selected,
                            Margin = new Thickness(2, 4, 2, 4),
                            Foreground = (System.Windows.Media.Brush)FindResource("ThemeBrush_F3F4F6")
                        };
                        check.Checked += (_, _) =>
                        {
                            option.Selected = true;
                            RenderOptions();
                            UpdateSelectionSummary();
                        };
                        check.Unchecked += (_, _) =>
                        {
                            option.Selected = false;
                            RenderOptions();
                            UpdateSelectionSummary();
                        };
                        groupPanel.Children.Add(check);
                    }
                }

                groupBox.Content = groupPanel;
                groupsPanel.Children.Add(groupBox);
            }

            pageGroup.Content = groupsPanel;
            pagePanel.Children.Add(pageGroup);
            OptionsPanel.Children.Add(pagePanel);
        }

        if (OptionsPanel.Children.Count == 0)
        {
            OptionsPanel.Children.Add(new TextBlock
            {
                Text = L("This package contains no configurable groups. TexTools will import its default data."),
                TextWrapping = TextWrapping.Wrap,
                Foreground = (System.Windows.Media.Brush)FindResource("ThemeBrush_AAB4C4"),
                Margin = new Thickness(4, 8, 4, 8)
            });
        }
    }

    private string GetPackageTypeLabel(xivModdingFramework.Mods.FileTypes.TTMP.EModpackType type)
    {
        var key = type switch
        {
            xivModdingFramework.Mods.FileTypes.TTMP.EModpackType.Pmp => "Penumbra Mod Pack · PMP",
            xivModdingFramework.Mods.FileTypes.TTMP.EModpackType.TtmpWizard => "TexTools Wizard Mod Pack · TTMP2",
            xivModdingFramework.Mods.FileTypes.TTMP.EModpackType.TtmpSimple => "TexTools Simple Mod Pack · TTMP2",
            xivModdingFramework.Mods.FileTypes.TTMP.EModpackType.TtmpOriginal => "Legacy TexTools Mod Pack · TTMP",
            xivModdingFramework.Mods.FileTypes.TTMP.EModpackType.TtmpBackup => "TexTools Backup Mod Pack · TTMP2",
            _ => "Unknown mod package"
        };
        return L(key);
    }

    private bool IsPenumbraTargetSelected =>
        PenumbraTargetRadioButton.IsChecked == true;

    private void ImportTargetRadioButton_Checked(object sender, RoutedEventArgs e)
    {
        // IsChecked can be initialized while XAML is still constructing the
        // other named controls. The Loaded handler performs the first UI sync.
        if (!IsLoaded)
            return;

        UpdateImportTargetUi();
        UpdateImportButton();
    }

    private void UpdateImportTargetUi()
    {
        if (PenumbraDirectoryPanel is null)
            return;

        var usePenumbra = IsPenumbraTargetSelected;
        GameFilesTargetRadioButton.Content = L("TexTools native · FFXIV DAT/INDEX");
        PenumbraTargetRadioButton.Content = L("Penumbra mod folder");
        PenumbraDirectoryPanel.Visibility = usePenumbra ? Visibility.Visible : Visibility.Collapsed;
        ImportButton.Content = usePenumbra
            ? L("Import to Penumbra with TexTools")
            : L("Import with TexTools");

        if (string.IsNullOrWhiteSpace(PenumbraDirectoryTextBox.Text))
        {
            PenumbraDirectoryStatusTextBlock.Text =
                L("Could not detect the folder. Browse to the Mod Directory shown in Penumbra Settings.");
        }
        else
        {
            PenumbraDirectoryStatusTextBlock.Text = Directory.Exists(PenumbraDirectoryTextBox.Text)
                ? L("The selected folder is ready for Penumbra imports.")
                : L("The selected Penumbra Mod Directory does not exist. Choose the actual Mod Directory from Penumbra Settings.");
        }

        BrowsePenumbraDirectoryButton.IsEnabled = !_isBusy && usePenumbra;
    }

    private void BrowsePenumbraDirectoryButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = L("Select Penumbra Mod Directory"),
            Multiselect = false,
            InitialDirectory = Directory.Exists(PenumbraDirectoryTextBox.Text)
                ? PenumbraDirectoryTextBox.Text
                : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        };

        if (dialog.ShowDialog(this) == true)
        {
            PenumbraDirectoryTextBox.Text = dialog.FolderName;
            UpdateImportTargetUi();
            UpdateImportButton();
        }
    }

    private async void ImportButton_Click(object sender, RoutedEventArgs e)
    {
        if (_preview is null || _hasImportedCurrentPreview)
            return;

        if (string.IsNullOrWhiteSpace(GameFolderTextBox.Text))
        {
            StatusTextBlock.Text = L("Select the FFXIV game folder first.");
            return;
        }

        var usePenumbra = IsPenumbraTargetSelected;
        string? penumbraModDirectory = null;
        string confirmationText;

        if (usePenumbra)
        {
            penumbraModDirectory = PenumbraDirectoryTextBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(penumbraModDirectory) ||
                !Directory.Exists(penumbraModDirectory))
            {
                StatusTextBlock.Text = L("Select an existing Penumbra Mod Directory first.");
                MessageBox.Show(this,
                    L("Select an existing Penumbra Mod Directory first."),
                    L("Penumbra Mod Directory"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            confirmationText = F(
                "TexTools will create a complete Penumbra mod folder under this Mod Directory:\n{0}\n\nPMP option groups and their resources will be preserved where the source format supports conversion. FFXIV DAT/INDEX files will not be changed, and the game may remain open. Continue?",
                penumbraModDirectory);
        }
        else
        {
            confirmationText = L(
                "TexTools will import the selected options into the chosen FFXIV installation. Close every FFXIV game client first. Continue?");
        }

        var answer = MessageBox.Show(
            this,
            confirmationText,
            L("Import Mod with TexTools"),
            MessageBoxButton.YesNo,
            usePenumbra ? MessageBoxImage.Information : MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
            return;

        SetBusy(true);
        ImportProgressBar.Visibility = Visibility.Visible;
        ImportProgressBar.Value = 0;
        var progress = new Progress<TexToolsModImportProgress>(value =>
        {
            StatusTextBlock.Text = string.IsNullOrWhiteSpace(value.Message)
                ? L("TexTools is importing the selected resources...")
                : L(value.Message);

            if (value.Total > 0)
                ImportProgressBar.Value = Math.Clamp((double)value.Current / value.Total * 100.0, 0, 100);
            else if (value.Current == 0)
                ImportProgressBar.IsIndeterminate = true;
            else
                ImportProgressBar.IsIndeterminate = false;
        });

        try
        {
            var expectedModPackName = _preview.PackageName;
            var importTarget = usePenumbra
                ? TexToolsModImportTarget.PenumbraModFolder
                : TexToolsModImportTarget.GameFiles;

            var result = await _importService.ImportAsync(
                _preview,
                GameFolderTextBox.Text,
                progress,
                target: importTarget,
                penumbraModDirectory: penumbraModDirectory);

            _hasImportedCurrentPreview = true;
            ImportProgressBar.IsIndeterminate = false;
            ImportProgressBar.Value = 100;

            StatusTextBlock.Text = F(
                "Imported {0} resource(s) in {1:F1}s. {2} resource(s) were not imported.",
                result.ImportedCount, result.DurationSeconds, result.NotImportedCount);

            var extra = result.NotImportedCount > 0
                ? Environment.NewLine + Environment.NewLine +
                  L("Not imported:") + Environment.NewLine +
                  string.Join(Environment.NewLine, result.NotImportedPaths.Take(20))
                : string.Empty;

            if (usePenumbra)
            {
                MessageBox.Show(
                    this,
                    F(
                        "The complete Penumbra mod folder was created at:\n{0}\n\nNo FFXIV DAT/INDEX files were changed. A reload request was sent to Penumbra. If the mod does not appear, refresh or rescan the mod list.{1}",
                        result.DestinationPath ?? penumbraModDirectory ?? string.Empty,
                        extra),
                    L("Penumbra import complete"),
                    MessageBoxButton.OK,
                    result.NotImportedCount == 0 && result.PenumbraReloadSucceeded != false
                        ? MessageBoxImage.Information
                        : MessageBoxImage.Warning);
                return;
            }

            // Game-file imports are registered in TexTools' native XivMods.json.
            // Penumbra-folder exports intentionally do not appear in this list.
            await RefreshInstalledModsAsync(expectedModPackName, manageBusy: false);
            var registered = _installedMods.Any(x =>
                string.Equals(x.Name, expectedModPackName, StringComparison.OrdinalIgnoreCase));

            var registrationMessage = registered
                ? Environment.NewLine + Environment.NewLine +
                  L("The package is registered in TexTools and is now visible in Installed Mods.")
                : Environment.NewLine + Environment.NewLine +
                  L("The resource import returned successfully, but this package was not found in TexTools' Mod List after the transaction. Refresh Installed Mods and send the diagnostic log if it remains missing.");

            ManagerTabs.SelectedIndex = 0;
            MessageBox.Show(this,
                F("TexTools imported {0} resource(s).{1}{2}\n\nRestart FFXIV to load the changes.",
                    result.ImportedCount, registrationMessage, extra),
                registered ? L("Mod Import Complete") : L("Mod Imported — Registration Check Needed"),
                MessageBoxButton.OK,
                registered && result.NotImportedCount == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            ImportProgressBar.IsIndeterminate = false;
            StatusTextBlock.Text = F("TexTools mod import failed: {0}", ex.Message);
            MessageBox.Show(this, L(ex.Message), L("TexTools Mod Import Failed"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void UpdateSelectionSummary()
    {
        if (_preview is null)
        {
            SelectionSummaryTextBlock.Text = L("No package loaded");
            UpdateImportButton();
            return;
        }

        var selected = _preview.WizardData.DataPages
            .SelectMany(x => x.Groups)
            .Sum(x => x.Options.Count(y => y.Selected));
        SelectionSummaryTextBlock.Text =
            F("{0} selected option(s) · native TexTools importer", selected);
        UpdateImportButton();
    }

    private void UpdateImportButton()
    {
        var hasGamePath = !string.IsNullOrWhiteSpace(GameFolderTextBox.Text);
        var penumbraTargetReady = !IsPenumbraTargetSelected ||
            Directory.Exists(PenumbraDirectoryTextBox.Text);
        ImportButton.IsEnabled = !_isBusy && _preview is not null &&
            !_hasImportedCurrentPreview && hasGamePath && penumbraTargetReady;
        ChooseModButton.IsEnabled = !_isBusy;
        ChooseFolderButton.IsEnabled = !_isBusy;
        BrowseGameFolderButton.IsEnabled = !_isBusy;
        BrowsePenumbraDirectoryButton.IsEnabled = !_isBusy && IsPenumbraTargetSelected;
        UpdateInstalledModActions();
    }

    private void SetBusy(bool busy)
    {
        _isBusy = busy;
        UpdateImportButton();
    }

    private void GameFolderTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (IsLoaded)
            UpdateImportButton();
    }

    private void BrowseGameFolderButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = L("Select FFXIV game folder"),
            Multiselect = false,
            InitialDirectory = Directory.Exists(GameFolderTextBox.Text)
                ? GameFolderTextBox.Text
                : Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)
        };
        if (dialog.ShowDialog(this) == true)
        {
            GameFolderTextBox.Text = dialog.FolderName;
            UpdateImportButton();
        }
    }

    private void Window_PreviewDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void Window_PreviewDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) &&
            e.Data.GetData(DataFormats.FileDrop) is string[] paths &&
            paths.Length > 0)
        {
            await LoadPreviewAsync(paths[0]);
        }
        e.Handled = true;
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_isBusy)
        {
            e.Cancel = true;
            return;
        }

        _preview?.Dispose();
        _preview = null;
    }
}
