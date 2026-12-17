using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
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
    private readonly XivAlexanderFontResetService _fontResetService;
    private readonly ObservableCollection<FontProfileRow> _profiles = [];
    private bool _runtimeDetailsExpanded;

    public FontManagerWindow(string? language = null)
    {
        InitializeComponent();
        WindowIconHelper.TryApply(this);

        _language = LocalizationService.Normalize(language);
        _fontResetService = new XivAlexanderFontResetService(_fontModService);
        FontProfilesListBox.ItemsSource = _profiles;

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
        foreach (var profile in _fontModService.GetProfiles())
        {
            var enabledText = profile.IsEnabled
                ? LocalizationService.Translate("Enabled", _language)
                : LocalizationService.Translate("Disabled", _language);
            var statusText = LocalizationService.Format(
                "{0} · Imported {1}",
                _language,
                enabledText,
                profile.ImportedAtUtc.ToLocalTime().ToString("yyyy/MM/dd HH:mm"));

            _profiles.Add(new FontProfileRow(
                profile.Id,
                profile.Name,
                profile.SourceFileName,
                profile.IsEnabled,
                statusText,
                LocalizationService.Translate(profile.IsEnabled ? "Disable" : "Enable", _language)));
        }

        EmptyProfilesTextBlock.Visibility = _profiles.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshRuntimeStatus()
    {
        var diagnostics = _runtimeInspector.Inspect(_fontModService.TexToolsModsDirectory);
        var lines = new List<string>();
        var profileCount = _fontModService.GetProfiles().Count;

        if (!diagnostics.ConfigFound)
        {
            RuntimeSummaryTextBlock.Text = LocalizationService.Translate(
                "Runtime status unavailable. Default XivAlexander config was not found.",
                _language);
            lines.Add(LocalizationService.Translate(
                "A custom config directory may be in use. This reset button will only change Enhancer-managed profiles unless the default config is present.",
                _language));
        }
        else if (!diagnostics.ConfigReadable)
        {
            RuntimeSummaryTextBlock.Text = LocalizationService.Translate(
                "XivAlexander config could not be read. Check the details before resetting fonts.",
                _language);
            lines.Add(LocalizationService.Format(
                "XivAlexander runtime config could not be read: {0}",
                _language,
                diagnostics.ErrorMessage ?? "Unknown error"));
        }
        else if (diagnostics.ClientConfigurations.Count == 0)
        {
            RuntimeSummaryTextBlock.Text = LocalizationService.Translate(
                "No FFXIV client settings were found in the XivAlexander config.",
                _language);
            lines.Add(LocalizationService.Translate(
                "No FFXIV client settings were found in config.runtime.json.",
                _language));
        }
        else
        {
            RuntimeSummaryTextBlock.Text = LocalizationService.Format(
                "Modding {0}/{3}  ·  TTMP paths {1}/{3}  ·  Native fonts {2}/{3}  ·  Enhancer profiles {4}",
                _language,
                diagnostics.ModdingEnabledClientCount,
                diagnostics.TexToolsSearchPathEnabledClientCount,
                diagnostics.FontReplacementEnabledClientCount,
                diagnostics.ClientConfigurations.Count,
                profileCount);

            lines.Add(LocalizationService.Format(
                "XivAlexander Modding is enabled in {0}/{1} saved client configurations.",
                _language,
                diagnostics.ModdingEnabledClientCount,
                diagnostics.ClientConfigurations.Count));
            lines.Add(LocalizationService.Format(
                "This TexToolsMods folder is enabled in {0}/{1} saved client configurations.",
                _language,
                diagnostics.TexToolsSearchPathEnabledClientCount,
                diagnostics.ClientConfigurations.Count));
            lines.Add(LocalizationService.Format(
                "XivAlexander native Font Replacement is enabled in {0}/{1} saved client configurations.",
                _language,
                diagnostics.FontReplacementEnabledClientCount,
                diagnostics.ClientConfigurations.Count));
        }

        if (diagnostics.ActiveExternalModPacks.Count > 0)
        {
            lines.Add(LocalizationService.Format(
                "Found {0} active TTMP pack(s) outside Enhancer. These are left untouched by Restore Original Fonts and may still change fonts.",
                _language,
                diagnostics.ActiveExternalModPacks.Count));
        }

        lines.Add(LocalizationService.Translate(
            "Restore Original Fonts disables Enhancer-managed profiles and XivAlexander native Font Replacement only. Other TTMP packs and game files are not changed.",
            _language));
        lines.Add(LocalizationService.Translate(
            "Disabling Dalamud does not unload XivAlexander. Fully exit FFXIV after changing settings, then relaunch the game.",
            _language));

        RuntimeStatusTextBlock.Text = string.Join(Environment.NewLine, lines);
        RuntimeStatusTextBlock.Visibility = _runtimeDetailsExpanded ? Visibility.Visible : Visibility.Collapsed;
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
            Filter = "TexTools Mod Packs (*.ttmp2)|*.ttmp2|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog(this) != true)
            return;

        var profileName = string.IsNullOrWhiteSpace(ProfileNameTextBox.Text)
            ? Path.GetFileNameWithoutExtension(dialog.FileName)
            : ProfileNameTextBox.Text.Trim();

        try
        {
            var profile = _fontModService.ImportModPack(dialog.FileName, profileName);
            ProfileNameTextBox.Clear();
            RefreshProfiles();
            RefreshRuntimeStatus();

            StatusTextBlock.Text = LocalizationService.Format(
                "Imported font profile '{0}'. It is disabled by default; enable it when ready.",
                _language,
                profile.Name);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = LocalizationService.Format(
                "Unable to import font pack: {0}", _language, ex.Message);
            MessageBox.Show(this,
                LocalizationService.Format("Unable to import this font pack.\n\n{0}", _language, ex.Message),
                LocalizationService.Translate("Import Font Pack", _language),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ToggleProfileButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: FontProfileRow row })
            return;

        if (IsGameRunning())
        {
            ShowGameRunningWarning();
            return;
        }

        try
        {
            var updated = _fontModService.SetEnabled(row.Id, !row.IsEnabled);
            RefreshProfiles();
            RefreshRuntimeStatus();

            StatusTextBlock.Text = LocalizationService.Format(
                "Font profile '{0}' is now {1}. Restart the game to apply the change.",
                _language,
                updated.Name,
                LocalizationService.Translate(updated.IsEnabled ? "Enabled" : "Disabled", _language));

            if (IsGameRunning())
                StatusTextBlock.Text += " " + LocalizationService.Translate(
                    "A game process is running; the change will apply after you restart it.", _language);
        }
        catch (Exception ex)
        {
            ShowOperationError("Unable to change font profile", ex);
        }
    }

    private void DeleteProfileButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: FontProfileRow row })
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
            "This will disable every font profile imported by Enhancer and turn off XivAlexander native Font Replacement. A backup of config.runtime.json will be created before it is changed. Third-party TTMP packs and original game files will not be modified; other active font mods may still affect the result. Continue?",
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

            if (!string.IsNullOrWhiteSpace(result.BackupPath))
            {
                message += Environment.NewLine + LocalizationService.Format(
                    "XivAlexander config backup: {0}", _language, result.BackupPath);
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
            return false;
        }
    }

    private sealed record FontProfileRow(
        string Id,
        string Name,
        string SourceFileName,
        bool IsEnabled,
        string StatusText,
        string ToggleText);
}
