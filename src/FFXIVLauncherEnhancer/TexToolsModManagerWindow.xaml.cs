using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FFXIVLauncherEnhancer.Services;
using Microsoft.Win32;
using xivModdingFramework.Mods;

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

            ModFilterComboBox.SelectedIndex = _initialFontsOnly ? 1 : 0;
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
            InstalledModsStatusTextBlock.Text = "Select the FFXIV game folder first.";
            _installedMods = [];
            ApplyInstalledModFilter();
            return;
        }

        if (manageBusy)
            SetBusy(true);

        InstalledModsStatusTextBlock.Text = "Reading TexTools Mod List...";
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
            InstalledModsStatusTextBlock.Text =
                $"Loaded {_installedMods.Count} package(s) directly from TexTools' Mod List. " +
                $"{fontOnlyCount} font-only package(s), {fontMixedCount} mixed package(s).";
        }
        catch (Exception ex)
        {
            _installedMods = [];
            ApplyInstalledModFilter();
            InstalledModsStatusTextBlock.Text = ex.Message;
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
        InstalledModsCountTextBlock.Text =
            $"{visible.Count} shown · {_installedMods.Count} total in TexTools Mod List";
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
        var action = enabled ? "enable" : "disable";
        var answer = MessageBox.Show(
            this,
            $"TexTools will {action} '{selected.Name}'. Close FFXIV before changing mod states. Continue?",
            enabled ? "Enable Mod Pack" : "Disable Mod Pack",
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
            InstalledModsStatusTextBlock.Text =
                $"'{selected.Name}' was {(enabled ? "enabled" : "disabled")} through TexTools. Restart FFXIV to load the change.";
        }
        catch (Exception ex)
        {
            InstalledModsStatusTextBlock.Text = ex.Message;
            MessageBox.Show(this, ex.Message, "TexTools Mod Operation Failed",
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
            $"Uninstall '{selected.Name}'? TexTools will restore the previous resource offsets for this mod pack. Other mod packs will be kept. Close FFXIV before continuing.",
            "Uninstall Mod Pack",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
            return;

        SetBusy(true);
        try
        {
            await _importService.UninstallModPackAsync(GameFolderTextBox.Text, selected.Name);
            await RefreshInstalledModsAsync(manageBusy: false);
            InstalledModsStatusTextBlock.Text =
                $"'{selected.Name}' was removed through TexTools. Restart FFXIV to load the restored resources.";
        }
        catch (Exception ex)
        {
            InstalledModsStatusTextBlock.Text = ex.Message;
            MessageBox.Show(this, ex.Message, "TexTools Uninstall Failed",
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
            $"Remove {count} font-only mod pack(s) and restore their previous resource offsets through TexTools? Mixed packages that also contain non-font resources will be left untouched. Close FFXIV before continuing.",
            "Restore Default Fonts",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
            return;

        SetBusy(true);
        try
        {
            var removed = await _importService.RestoreDefaultFontModsAsync(GameFolderTextBox.Text);
            await RefreshInstalledModsAsync(manageBusy: false);
            InstalledModsStatusTextBlock.Text =
                $"Restored the previous resources for {removed} Enhancer-managed font-only mod pack(s). Other TexTools packages and mixed packages were left untouched. Restart FFXIV to load the restored fonts.";
        }
        catch (Exception ex)
        {
            InstalledModsStatusTextBlock.Text = ex.Message;
            MessageBox.Show(this, ex.Message, "Restore Default Fonts Failed",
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
            Title = "Choose a TexTools or Penumbra mod package",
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
            Title = "Choose an unpacked Penumbra mod folder",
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
        StatusTextBlock.Text = "Reading package with TexTools...";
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
                "The package was read by the native TexTools framework. No game DAT or INDEX files have been changed.";

            RenderOptions();
            StatusTextBlock.Text = "Package loaded. Review the selected options, then import.";
            UpdateSelectionSummary();
        }
        catch (Exception ex)
        {
            _preview?.Dispose();
            _preview = null;
            PackageNameTextBlock.Text = "Unable to load package";
            PackageTypeTextBlock.Text = string.Empty;
            PackagePathTextBlock.Text = path;
            PackageSummaryTextBlock.Text = ex.Message;
            StatusTextBlock.Text = ex.Message;
            MessageBox.Show(this, ex.Message, "TexTools Package Error",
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
                Header = string.IsNullOrWhiteSpace(page.Name) ? $"Page {pageNumber}" : page.Name,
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
                    Header = $"{group.Name} · {(group.OptionType == EOptionType.Single ? "Choose one" : "Choose any")}",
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
                Text = "This package contains no configurable groups. TexTools will import its default data.",
                TextWrapping = TextWrapping.Wrap,
                Foreground = (System.Windows.Media.Brush)FindResource("ThemeBrush_AAB4C4"),
                Margin = new Thickness(4, 8, 4, 8)
            });
        }
    }

    private static string GetPackageTypeLabel(xivModdingFramework.Mods.FileTypes.TTMP.EModpackType type)
    {
        return type switch
        {
            xivModdingFramework.Mods.FileTypes.TTMP.EModpackType.Pmp => "Penumbra Mod Pack · PMP",
            xivModdingFramework.Mods.FileTypes.TTMP.EModpackType.TtmpWizard => "TexTools Wizard Mod Pack · TTMP2",
            xivModdingFramework.Mods.FileTypes.TTMP.EModpackType.TtmpSimple => "TexTools Simple Mod Pack · TTMP2",
            xivModdingFramework.Mods.FileTypes.TTMP.EModpackType.TtmpOriginal => "Legacy TexTools Mod Pack · TTMP",
            xivModdingFramework.Mods.FileTypes.TTMP.EModpackType.TtmpBackup => "TexTools Backup Mod Pack · TTMP2",
            _ => "Unknown mod package"
        };
    }

    private async void ImportButton_Click(object sender, RoutedEventArgs e)
    {
        if (_preview is null || _hasImportedCurrentPreview)
            return;

        if (string.IsNullOrWhiteSpace(GameFolderTextBox.Text))
        {
            StatusTextBlock.Text = "Select the FFXIV game folder first.";
            return;
        }

        var answer = MessageBox.Show(
            this,
            "TexTools will import the selected options into the chosen FFXIV installation. Close every FFXIV game client first. Continue?",
            "Import Mod with TexTools",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
            return;

        SetBusy(true);
        ImportProgressBar.Visibility = Visibility.Visible;
        ImportProgressBar.Value = 0;
        var progress = new Progress<TexToolsModImportProgress>(value =>
        {
            StatusTextBlock.Text = string.IsNullOrWhiteSpace(value.Message)
                ? "TexTools is importing the selected resources..."
                : value.Message;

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
            var result = await _importService.ImportAsync(_preview, GameFolderTextBox.Text, progress);
            _hasImportedCurrentPreview = true;
            ImportProgressBar.IsIndeterminate = false;
            ImportProgressBar.Value = 100;

            // Refresh from TexTools' native XivMods.json after the transaction commits.
            // This verifies the package is actually registered and manageable, not just written to DAT.
            await RefreshInstalledModsAsync(expectedModPackName, manageBusy: false);
            var registered = _installedMods.Any(x =>
                string.Equals(x.Name, expectedModPackName, StringComparison.OrdinalIgnoreCase));

            StatusTextBlock.Text =
                $"Imported {result.ImportedCount} resource(s) in {result.DurationSeconds:F1}s. " +
                $"{result.NotImportedCount} resource(s) were not imported.";

            var extra = result.NotImportedCount > 0
                ? Environment.NewLine + Environment.NewLine +
                  "Not imported:" + Environment.NewLine +
                  string.Join(Environment.NewLine, result.NotImportedPaths.Take(20))
                : string.Empty;
            var registrationMessage = registered
                ? Environment.NewLine + Environment.NewLine +
                  "The package is registered in TexTools and is now visible in Installed Mods."
                : Environment.NewLine + Environment.NewLine +
                  "The resource import returned successfully, but this package was not found in TexTools' Mod List after the transaction. Refresh Installed Mods and send the diagnostic log if it remains missing.";

            ManagerTabs.SelectedIndex = 0;
            MessageBox.Show(this,
                $"TexTools imported {result.ImportedCount} resource(s).{registrationMessage}{extra}" +
                Environment.NewLine + Environment.NewLine +
                "Restart FFXIV to load the changes.",
                registered ? "Mod Import Complete" : "Mod Imported — Registration Check Needed",
                MessageBoxButton.OK,
                registered && result.NotImportedCount == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            ImportProgressBar.IsIndeterminate = false;
            StatusTextBlock.Text = ex.Message;
            MessageBox.Show(this, ex.Message, "TexTools Mod Import Failed",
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
            SelectionSummaryTextBlock.Text = "No package loaded";
            UpdateImportButton();
            return;
        }

        var selected = _preview.WizardData.DataPages
            .SelectMany(x => x.Groups)
            .Sum(x => x.Options.Count(y => y.Selected));
        SelectionSummaryTextBlock.Text =
            $"{selected} selected option(s) · native TexTools importer";
        UpdateImportButton();
    }

    private void UpdateImportButton()
    {
        var hasGamePath = !string.IsNullOrWhiteSpace(GameFolderTextBox.Text);
        ImportButton.IsEnabled = !_isBusy && _preview is not null && !_hasImportedCurrentPreview && hasGamePath;
        ChooseModButton.IsEnabled = !_isBusy;
        ChooseFolderButton.IsEnabled = !_isBusy;
        BrowseGameFolderButton.IsEnabled = !_isBusy;
        UpdateInstalledModActions();
    }

    private void SetBusy(bool busy)
    {
        _isBusy = busy;
        UpdateImportButton();
    }

    private void BrowseGameFolderButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Select FFXIV game folder",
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
