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
    private readonly ObservableCollection<FontProfileRow> _profiles = [];

    public FontManagerWindow(string? language = null)
    {
        InitializeComponent();
        WindowIconHelper.TryApply(this);

        _language = LocalizationService.Normalize(language);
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

        if (!diagnostics.ConfigFound)
        {
            lines.Add(LocalizationService.Translate(
                "XivAlexander default runtime config was not found. Status is unknown; a custom config folder may be in use.",
                _language));
        }
        else if (!diagnostics.ConfigReadable)
        {
            lines.Add(LocalizationService.Format(
                "XivAlexander runtime config could not be read: {0}",
                _language,
                diagnostics.ErrorMessage ?? "Unknown error"));
        }
        else if (diagnostics.ClientConfigurations.Count == 0)
        {
            lines.Add(LocalizationService.Translate(
                "No FFXIV client settings were found in config.runtime.json.",
                _language));
        }
        else
        {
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

            if (diagnostics.FontReplacementEnabledClientCount > 0)
            {
                lines.Add(LocalizationService.Translate(
                    "Native Font Replacement is separate from TTMP profiles and can keep an older font replacement active.",
                    _language));
            }
        }

        if (diagnostics.ActiveExternalModPacks.Count > 0)
        {
            lines.Add(LocalizationService.Format(
                "Found {0} active TTMP pack(s) not managed by Enhancer. They may override font files in this profile.",
                _language,
                diagnostics.ActiveExternalModPacks.Count));
        }

        lines.Add(LocalizationService.Translate(
            "An Enabled profile only removes its disable marker; it does not confirm that XivAlexander loaded the pack.",
            _language));
        lines.Add(LocalizationService.Translate(
            "Disabling Dalamud does not disable XivAlexander. Closing its control window does not unload its DLL from a running game; fully exit FFXIV after changing settings.",
            _language));

        RuntimeStatusTextBlock.Text = string.Join(Environment.NewLine, lines);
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
