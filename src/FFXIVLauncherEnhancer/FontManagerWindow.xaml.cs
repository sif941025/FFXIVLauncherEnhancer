using System.Collections.ObjectModel;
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
    private const string XivAlexanderReleasesUrl = "https://github.com/Soreepeong/XivAlexander/releases";

    private readonly string _language;
    private readonly StandaloneFontModService _fontModService = new();
    private readonly FontGeneratorInstallerService _fontGeneratorInstaller = new();
    private readonly XivAlexanderFontRuntimeInspector _runtimeInspector = new();
    private readonly XivAlexanderClientConfigStore _configStore = new();
    private readonly XivAlexanderInjectionDetector _injectionDetector = new();
    private readonly XivAlexanderFontResetService _fontResetService;
    private readonly ObservableCollection<FontProfileRow> _profiles = [];
    private bool _runtimeDetailsExpanded;

    public FontManagerWindow(string? language = null)
    {
        InitializeComponent();
        WindowIconHelper.TryApply(this);

        _language = LocalizationService.Normalize(language);
        _fontResetService = new XivAlexanderFontResetService(_fontModService);
        FontProfilesItemsControl.ItemsSource = _profiles;
        FontProfilesScrollViewer.AddHandler(
            UIElement.PreviewMouseWheelEvent,
            new MouseWheelEventHandler(FontProfilesScrollViewer_PreviewMouseWheel),
            handledEventsToo: true);

        Loaded += (_, _) =>
        {
            LocalizationService.Apply(this, _language);
            RuntimeDirectoryTextBlock.Text = LocalizationService.Format(
                "Mod folder: {0}", _language, _fontModService.TexToolsModsDirectory);
            RefreshProfiles();
            RefreshFontGeneratorStatus();
            RefreshRuntimeStatus();
        };
    }

    private void RefreshProfiles()
    {
        _profiles.Clear();
        var packs = _fontModService.GetAllModPacks();

        foreach (var pack in packs)
        {
            var enabledText = pack.IsEnabled
                ? LocalizationService.Translate("Enabled", _language)
                : LocalizationService.Translate("Disabled", _language);

            var statusText = pack.IsManagedByEnhancer
                ? LocalizationService.Format(
                    "{0} · Imported {1}",
                    _language,
                    enabledText,
                    pack.ImportedAtUtc.ToLocalTime().ToString("yyyy/MM/dd HH:mm"))
                : LocalizationService.Format(
                    "{0} · External TTMP pack · Folder: {1}",
                    _language,
                    enabledText,
                    pack.SourceFileName);

            _profiles.Add(new FontProfileRow(
                pack.Id,
                pack.Name,
                pack.SourceFileName,
                pack.IsEnabled,
                statusText,
                pack.IsManagedByEnhancer
                    ? LocalizationService.Translate(pack.IsEnabled ? "Disable" : "Enable", _language)
                    : LocalizationService.Translate("External", _language),
                pack.IsManagedByEnhancer
                    ? LocalizationService.Translate("Delete", _language)
                    : LocalizationService.Translate("Read-only", _language),
                pack.IsManagedByEnhancer));
        }

        EmptyProfilesTextBlock.Visibility = _profiles.Count == 0
            ? Visibility.Visible
            : Visibility.Collapsed;
        var managedCount = packs.Count(pack => pack.IsManagedByEnhancer);
        var externalCount = packs.Count - managedCount;
        ProfilesCountTextBlock.Text = LocalizationService.Format(
            "{0} TTMP pack(s) · {1} managed · {2} external",
            _language,
            packs.Count,
            managedCount,
            externalCount);
    }

    private void RefreshRuntimeStatus()
    {
        var diagnostics = _runtimeInspector.Inspect(_fontModService.TexToolsModsDirectory);
        var injection = _injectionDetector.Inspect();
        var profileCount = _fontModService.GetAllModPacks().Count;

        if (!injection.GameRunning)
        {
            InjectionStatusTextBlock.Text = LocalizationService.Translate(
                "FFXIV is not running; injection can only be verified while the game is open.",
                _language);
        }
        else if (injection.InjectionDetected)
        {
            InjectionStatusTextBlock.Text = LocalizationService.Format(
                "XivAlexander is injected into FFXIV (PID {0}, version {1}).",
                _language,
                injection.ProcessId ?? 0,
                injection.Version ?? LocalizationService.Translate("version unknown", _language));
        }
        else if (injection.ModuleInspectionSucceeded)
        {
            InjectionStatusTextBlock.Text = LocalizationService.Translate(
                "FFXIV is running, but no XivAlexander module was found in its loaded modules.",
                _language);
        }
        else
        {
            InjectionStatusTextBlock.Text = LocalizationService.Format(
                "FFXIV is running, but module inspection failed: {0}",
                _language,
                injection.ErrorMessage ?? "Unknown error");
        }

        if (!diagnostics.ConfigFound)
        {
            RuntimeSummaryTextBlock.Text = LocalizationService.Translate(
                "No XivAlexander per-client game configuration was found in the default config folder.",
                _language);
            RuntimeStatusTextBlock.Text = LocalizationService.Translate(
                "A custom XivAlexander configuration folder may be in use. The default folder is %APPDATA%\\XivAlexander.",
                _language);
        }
        else if (!diagnostics.ConfigReadable)
        {
            RuntimeSummaryTextBlock.Text = LocalizationService.Translate(
                "XivAlexander config could not be read. Check the details before enabling a font profile.",
                _language);
            RuntimeStatusTextBlock.Text = LocalizationService.Format(
                "XivAlexander configuration read error: {0}",
                _language,
                diagnostics.ErrorMessage ?? "Unknown error");
        }
        else if (diagnostics.ClientConfigurations.Count == 0)
        {
            RuntimeSummaryTextBlock.Text = LocalizationService.Translate(
                "XivAlexander config files exist, but no FFXIV client settings were found.",
                _language);
            RuntimeStatusTextBlock.Text = LocalizationService.Translate(
                "No per-client ffxiv_dx11.exe or ffxiv.exe configuration entries were found.",
                _language);
        }
        else
        {
            RuntimeSummaryTextBlock.Text = LocalizationService.Format(
                "Modding {0}/{3}  ·  TTMP path {1}/{3}  ·  Native fonts {2}/{3}  ·  Profiles {4}",
                _language,
                diagnostics.ModdingEnabledClientCount,
                diagnostics.TexToolsSearchPathEnabledClientCount,
                diagnostics.FontReplacementEnabledClientCount,
                diagnostics.ClientConfigurations.Count,
                profileCount);

            var lines = new List<string>();
            foreach (var client in diagnostics.ClientConfigurations)
            {
                lines.Add(LocalizationService.Format(
                    "{0}: Modding {1}, TTMP search {2}, native Font Replacement {3}",
                    _language,
                    Path.GetFileName(client.ConfigFilePath),
                    LocalizationService.Translate(client.ModdingEnabled ? "Enabled" : "Disabled", _language),
                    LocalizationService.Translate(client.TexToolsSearchPathEnabled ? "Enabled" : "Disabled", _language),
                    LocalizationService.Translate(client.FontReplacementEnabled ? "Enabled" : "Disabled", _language)));
            }

            if (diagnostics.ActiveExternalModPacks.Count > 0)
            {
                lines.Add(LocalizationService.Format(
                    "Found {0} active TTMP pack(s) outside Enhancer. These are left untouched and may still affect fonts.",
                    _language,
                    diagnostics.ActiveExternalModPacks.Count));
            }

            lines.Add(LocalizationService.Translate(
                "A profile's Enabled state means its disable marker is removed; it does not prove the game has loaded the font pack yet.",
                _language));
            lines.Add(LocalizationService.Translate(
                "Close the game before changing profiles. Relaunch FFXIV after enabling a pack so XivAlexander can scan TexToolsMods.",
                _language));
            RuntimeStatusTextBlock.Text = string.Join(Environment.NewLine, lines);
        }

        RuntimeStatusTextBlock.Visibility = _runtimeDetailsExpanded
            ? Visibility.Visible
            : Visibility.Collapsed;
        RuntimeDetailsButton.Content = LocalizationService.Translate(
            _runtimeDetailsExpanded ? "Hide details" : "Show details", _language);
    }

    private void RefreshFontGeneratorStatus()
    {
        var executable = _fontGeneratorInstaller.FindExecutable();
        if (executable is null)
        {
            FontGeneratorButton.Content = LocalizationService.Translate("Download Font Generator", _language);
            FontGeneratorStatusTextBlock.Text = LocalizationService.Translate(
                "Official FontChanger generator v0.0.0.13 is not installed. Enhancer can download and verify it for you.",
                _language);
        }
        else
        {
            FontGeneratorButton.Content = LocalizationService.Translate("Open Font Generator", _language);
            FontGeneratorStatusTextBlock.Text = LocalizationService.Translate(
                "Official FontChanger generator is installed and ready.",
                _language);
        }
    }

    private async void FontGeneratorButton_Click(object sender, RoutedEventArgs e)
    {
        FontGeneratorButton.IsEnabled = false;
        try
        {
            StatusTextBlock.Text = LocalizationService.Translate(
                "Preparing the official font generator and verifying its SHA-256...", _language);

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
                "Font Generator launched. Export your font as a .ttmp2 pack, then import it here.", _language);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = LocalizationService.Format(
                "Unable to install or open Font Generator: {0}", _language, ex.Message);
            MessageBox.Show(this,
                LocalizationService.Format("Unable to install or open Font Generator.\n\n{0}", _language, ex.Message),
                LocalizationService.Translate("Font Generator", _language),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            FontGeneratorButton.IsEnabled = true;
            RefreshFontGeneratorStatus();
        }
    }

    private void ImportFontPackButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = LocalizationService.Translate("Import Font Pack", _language),
            Filter = "TTMP/TTMP2 packs (*.ttmp;*.ttmp2)|*.ttmp;*.ttmp2|TTMPL manifest (*.mpl)|*.mpl|All supported font packs (*.ttmp;*.ttmp2;*.mpl)|*.ttmp;*.ttmp2;*.mpl",
            CheckFileExists = true,
            Multiselect = true
        };

        if (dialog.ShowDialog(this) == true)
            ImportFontFiles(dialog.FileNames);
    }

    private void FontProfilesScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ScrollViewer scrollViewer || scrollViewer.ScrollableHeight <= 0)
            return;

        var configuredLines = SystemParameters.WheelScrollLines;
        var scrollAmount = configuredLines == -1
            ? scrollViewer.ViewportHeight
            : Math.Max(1, configuredLines) * 42d;
        var direction = Math.Sign(e.Delta);
        scrollViewer.ScrollToVerticalOffset(Math.Clamp(
            scrollViewer.VerticalOffset - direction * scrollAmount,
            0,
            scrollViewer.ScrollableHeight));

        e.Handled = true;
    }

    private void FontManager_PreviewDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) &&
            e.Data.GetData(DataFormats.FileDrop) is string[] paths &&
            paths.Any(path =>
                StandaloneFontModService.IsSupportedImportFile(path) || Directory.Exists(path)))
        {
            e.Effects = DragDropEffects.Copy;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }

        e.Handled = true;
    }

    private void FontManager_PreviewDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) &&
            e.Data.GetData(DataFormats.FileDrop) is string[] paths)
        {
            var files = new List<string>();
            foreach (var droppedPath in paths)
            {
                if (File.Exists(droppedPath) &&
                    StandaloneFontModService.IsSupportedImportFile(droppedPath))
                {
                    files.Add(droppedPath);
                }
                else if (Directory.Exists(droppedPath))
                {
                    try
                    {
                        files.AddRange(Directory.EnumerateFiles(
                                droppedPath, "*", SearchOption.AllDirectories)
                            .Where(StandaloneFontModService.IsSupportedImportFile));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        StatusTextBlock.Text = LocalizationService.Format(
                            "Unable to read dropped folder: {0}", _language, ex.Message);
                    }
                }
            }

            if (files.Count > 0)
                ImportFontFiles(files);
            else
                StatusTextBlock.Text = LocalizationService.Translate(
                    "No supported .ttmp, .ttmp2 or .mpl files were found.", _language);
        }

        e.Handled = true;
    }

    private void ImportFontFiles(IEnumerable<string> paths)
    {
        var files = paths
            .Where(File.Exists)
            .Where(StandaloneFontModService.IsSupportedImportFile)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (files.Length == 0)
        {
            StatusTextBlock.Text = LocalizationService.Translate(
                "No supported .ttmp, .ttmp2 or .mpl files were found.", _language);
            return;
        }

        var successes = new List<StandaloneFontProfile>();
        var errors = new List<string>();
        var customName = ProfileNameTextBox.Text.Trim();

        foreach (var file in files)
        {
            var profileName = files.Length == 1 && !string.IsNullOrWhiteSpace(customName)
                ? customName
                : Path.GetFileNameWithoutExtension(file);

            try
            {
                successes.Add(_fontModService.ImportModPack(file, profileName));
            }
            catch (Exception ex)
            {
                errors.Add($"{Path.GetFileName(file)}: {ex.Message}");
            }
        }

        if (successes.Count > 0)
        {
            ProfileNameTextBox.Clear();
            RefreshProfiles();
            RefreshRuntimeStatus();

            FontProfilesScrollViewer.UpdateLayout();
            FontProfilesScrollViewer.ScrollToEnd();
        }

        if (errors.Count == 0)
        {
            StatusTextBlock.Text = LocalizationService.Format(
                "Imported {0} font profile(s). They are disabled by default; enable them and restart FFXIV to apply.",
                _language,
                successes.Count);
            return;
        }

        var errorText = string.Join(Environment.NewLine, errors);
        StatusTextBlock.Text = LocalizationService.Format(
            "Import finished: {0} succeeded, {1} failed.",
            _language,
            successes.Count,
            errors.Count);
        MessageBox.Show(this,
            LocalizationService.Format(
                "Import finished: {0} succeeded, {1} failed.\n\n{2}",
                _language,
                successes.Count,
                errors.Count,
                errorText),
            LocalizationService.Translate("Import Font Pack", _language),
            MessageBoxButton.OK,
            errors.Count == files.Length ? MessageBoxImage.Warning : MessageBoxImage.Information);
    }

    private void ToggleProfileButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: FontProfileRow row } || !row.IsManagedByEnhancer)
            return;

        if (IsGameRunning())
        {
            ShowGameRunningWarning();
            return;
        }

        try
        {
            var enabling = !row.IsEnabled;
            var configBackups = Array.Empty<string>();

            if (enabling)
            {
                var diagnostics = _runtimeInspector.Inspect(_fontModService.TexToolsModsDirectory);
                if (!diagnostics.ConfigFound || diagnostics.ClientConfigurations.Count == 0)
                {
                    throw new InvalidOperationException(LocalizationService.Translate(
                        "No XivAlexander per-client game configuration was found. Launch FFXIV once with XivAlexander, close the game, then try again.",
                        _language));
                }

                if (!diagnostics.ConfigReadable)
                {
                    throw new InvalidOperationException(LocalizationService.Translate(
                        "XivAlexander config could not be read. Check the details before enabling a font profile.",
                        _language));
                }

                if (diagnostics.ModdingEnabledClientCount < diagnostics.ClientConfigurations.Count ||
                    diagnostics.TexToolsSearchPathEnabledClientCount < diagnostics.ClientConfigurations.Count)
                {
                    var answer = MessageBox.Show(this,
                        LocalizationService.Translate(
                            "XivAlexander Modding is disabled in one or more saved game profiles. Enable it for those profiles now? Enhancer will back up each changed game configuration first. This does not inject XivAlexander; it prepares the next game launch.",
                            _language),
                        LocalizationService.Translate("Enable XivAlexander Modding", _language),
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Question);
                    if (answer != MessageBoxResult.Yes)
                        return;

                    var change = _configStore.EnsureModdingEnabled();
                    if (!change.ConfigFound)
                        throw new InvalidOperationException(LocalizationService.Translate(
                            "No XivAlexander game configuration could be updated.", _language));

                    configBackups = change.BackupPaths.ToArray();
                    var updatedDiagnostics = _runtimeInspector.Inspect(_fontModService.TexToolsModsDirectory);
                    if (!updatedDiagnostics.ConfigReadable ||
                        updatedDiagnostics.ModdingEnabledClientCount < updatedDiagnostics.ClientConfigurations.Count ||
                        updatedDiagnostics.TexToolsSearchPathEnabledClientCount < updatedDiagnostics.ClientConfigurations.Count)
                    {
                        throw new InvalidOperationException(LocalizationService.Translate(
                            "XivAlexander Modding or the TexToolsMods search path could not be verified after updating the configuration.",
                            _language));
                    }
                }
            }

            var updated = _fontModService.SetEnabled(row.Id, enabling);
            RefreshProfiles();
            RefreshRuntimeStatus();

            StatusTextBlock.Text = LocalizationService.Format(
                "Font profile '{0}' is now {1}. Close and relaunch FFXIV to apply the change.",
                _language,
                updated.Name,
                LocalizationService.Translate(updated.IsEnabled ? "Enabled" : "Disabled", _language));

            if (configBackups.Length > 0)
            {
                StatusTextBlock.Text += Environment.NewLine + LocalizationService.Format(
                    "XivAlexander settings were updated. Backup created: {0}",
                    _language,
                    configBackups[0]);
            }
        }
        catch (Exception ex)
        {
            ShowOperationError("Unable to change font profile", ex);
        }
    }

    private void DeleteProfileButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: FontProfileRow row } || !row.IsManagedByEnhancer)
            return;

        if (IsGameRunning())
        {
            ShowGameRunningWarning();
            return;
        }

        var answer = MessageBox.Show(this,
            LocalizationService.Format(
                "Delete the font profile '{0}' from the XivAlexander mod folder?",
                _language,
                row.Name),
            LocalizationService.Translate("Delete Font Profile", _language),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (answer != MessageBoxResult.Yes)
            return;

        try
        {
            _fontModService.DeleteProfile(row.Id);
            RefreshProfiles();
            RefreshRuntimeStatus();
            StatusTextBlock.Text = LocalizationService.Format(
                "Deleted font profile '{0}'.", _language, row.Name);
        }
        catch (Exception ex)
        {
            ShowOperationError("Unable to delete font profile", ex);
        }
    }

    private void RefreshRuntimeStatusButton_Click(object sender, RoutedEventArgs e)
    {
        RefreshRuntimeStatus();
        StatusTextBlock.Text = LocalizationService.Translate("XivAlexander font runtime status refreshed.", _language);
    }

    private void RuntimeDetailsButton_Click(object sender, RoutedEventArgs e)
    {
        _runtimeDetailsExpanded = !_runtimeDetailsExpanded;
        RefreshRuntimeStatus();
    }

    private void RestoreOriginalFontsButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsGameRunning())
        {
            ShowGameRunningWarning();
            return;
        }

        var confirmation = LocalizationService.Translate(
            "This will disable every font profile imported by Enhancer and turn off XivAlexander native Font Replacement. A backup of XivAlexander per-client game config files will be created before they are changed. Third-party TTMP packs and original game files will not be modified; other active font mods may still affect the result. Continue?",
            _language);
        var answer = MessageBox.Show(this, confirmation,
            LocalizationService.Translate("Restore Original Fonts", _language),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
            return;

        RestoreOriginalFontsButton.IsEnabled = false;
        try
        {
            var result = _fontResetService.RestoreOriginalFonts();
            RefreshProfiles();
            RefreshRuntimeStatus();

            var message = LocalizationService.Format(
                "Original font reset complete. Disabled {0} Enhancer profile(s) and {1} native Font Replacement setting(s).",
                _language,
                result.DisabledEnhancerProfileCount,
                result.DisabledNativeFontReplacementCount);

            if (result.BackupPaths.Count > 0)
            {
                message += Environment.NewLine + LocalizationService.Format(
                    "XivAlexander game config backup: {0}", _language, result.BackupPaths[0]);
            }

            if (!result.RuntimeConfigFound)
            {
                message += Environment.NewLine + LocalizationService.Translate(
                    "The default XivAlexander config was not found, so only Enhancer-managed profiles were reset. Check whether a custom config directory is in use.",
                    _language);
            }

            var remainingExternalPacks = _runtimeInspector
                .Inspect(_fontModService.TexToolsModsDirectory)
                .ActiveExternalModPacks.Count;
            if (remainingExternalPacks > 0)
            {
                message += Environment.NewLine + LocalizationService.Format(
                    "{0} active third-party TTMP pack(s) were left unchanged and may still replace fonts.",
                    _language,
                    remainingExternalPacks);
            }

            StatusTextBlock.Text = message;
            MessageBox.Show(this, message,
                LocalizationService.Translate("Restore Original Fonts", _language),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            ShowOperationError("Unable to restore original fonts", ex);
        }
        finally
        {
            RestoreOriginalFontsButton.IsEnabled = true;
        }
    }

    private void OpenModFolderButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_fontModService.TexToolsModsDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = _fontModService.TexToolsModsDirectory,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            ShowOperationError("Unable to open the XivAlexander mod folder", ex);
        }
    }

    private void OpenXivAlexanderButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = XivAlexanderReleasesUrl,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            ShowOperationError("Unable to open the official XivAlexander releases page", ex);
        }
    }

    private void ShowOperationError(string title, Exception exception)
    {
        StatusTextBlock.Text = LocalizationService.Format(
            "{0}: {1}", _language, LocalizationService.Translate(title, _language), exception.Message);
        MessageBox.Show(this, exception.Message,
            LocalizationService.Translate(title, _language),
            MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void ShowGameRunningWarning()
    {
        var message = LocalizationService.Translate(
            "Close all FFXIV game clients before changing font profiles. They share this folder, so profile changes are blocked while any game is running.",
            _language);
        StatusTextBlock.Text = message;
        MessageBox.Show(this, message,
            LocalizationService.Translate("Font Profiles In Use", _language),
            MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private static bool IsGameRunning()
    {
        try
        {
            foreach (var processName in new[] { "ffxiv_dx11", "ffxiv" })
            {
                var processes = Process.GetProcessesByName(processName);
                try
                {
                    if (processes.Length > 0)
                        return true;
                }
                finally
                {
                    foreach (var process in processes)
                        process.Dispose();
                }
            }

            return false;
        }
        catch
        {
            // When process state cannot be verified, do not modify live mod folders.
            return true;
        }
    }

    private sealed record FontProfileRow(
        string Id,
        string Name,
        string SourceFileName,
        bool IsEnabled,
        string StatusText,
        string ToggleText,
        string DeleteText,
        bool IsManagedByEnhancer);
}
