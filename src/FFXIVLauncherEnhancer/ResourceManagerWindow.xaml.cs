using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;
using FFXIVLauncherEnhancer.Models;
using FFXIVLauncherEnhancer.Services;

namespace FFXIVLauncherEnhancer;

public partial class ResourceManagerWindow : Window
{
    private readonly Ttmp2Inspector _inspector = new();
    private readonly string _language;

    public ResourceManagerWindow(string? language = null)
    {
        InitializeComponent();
        WindowIconHelper.TryApply(this);
        _language = LocalizationService.Normalize(language ?? LocalizationService.CurrentLanguage);

        Loaded += (_, _) => LocalizationService.Apply(this, _language);
    }

    private void BrowseButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = LocalizationService.Translate("Select a TTMP2 font package", _language),
            Filter = "TTMP2 Mod Pack (*.ttmp2)|*.ttmp2|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog(this) == true)
        {
            PackagePathTextBox.Text = dialog.FileName;
            _ = InspectPackageAsync(dialog.FileName);
        }
    }

    private async void InspectButton_Click(object sender, RoutedEventArgs e)
    {
        await InspectPackageAsync(PackagePathTextBox.Text);
    }

    private async Task InspectPackageAsync(string packagePath)
    {
        if (string.IsNullOrWhiteSpace(packagePath))
        {
            StatusTextBlock.Text = LocalizationService.Translate("Select a TTMP2 package first.", _language);
            return;
        }

        BrowseButton.IsEnabled = false;
        InspectButton.IsEnabled = false;
        StatusTextBlock.Text = LocalizationService.Translate("Inspecting package...", _language);
        MessagesListBox.ItemsSource = null;

        try
        {
            var result = await Task.Run(() => _inspector.Inspect(packagePath));
            DisplayResult(result);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = LocalizationService.Format(
                "Inspection failed: {0}", _language, ex.Message);
            MessagesListBox.ItemsSource = new[] { ex.Message };
        }
        finally
        {
            BrowseButton.IsEnabled = true;
            InspectButton.IsEnabled = true;
        }
    }

    private void DisplayResult(Ttmp2InspectionResult result)
    {
        PackageNameValue.Text = string.IsNullOrWhiteSpace(result.PackageName) ? "—" : result.PackageName;
        FormatValue.Text = string.IsNullOrWhiteSpace(result.PackageType) ? "—" : $"{result.PackageType} ({result.TtmpVersion})";
        VersionValue.Text = string.IsNullOrWhiteSpace(result.PackageVersion) ? "—" : result.PackageVersion;
        ResourceCountValue.Text = result.Resources.Count.ToString("N0");
        FontCountValue.Text = result.FontResourceCount.ToString("N0");

        ResourcesDataGrid.ItemsSource = result.Resources;
        OptionsDataGrid.ItemsSource = result.Options;

        var messages = result.Errors
            .Select(x => LocalizationService.Translate("Error: ", _language) + x)
            .Concat(result.Warnings)
            .ToList();

        if (messages.Count == 0)
            messages.Add(LocalizationService.Translate("No validation warnings.", _language));

        MessagesListBox.ItemsSource = messages;

        StatusTextBlock.Text = result.IsValid
            ? LocalizationService.Format(
                "Inspection completed: {0} resources, {1} font resources. No game files were changed.",
                _language,
                result.Resources.Count,
                result.FontResourceCount)
            : LocalizationService.Format(
                "Inspection found {0} issue(s). No game files were changed.",
                _language,
                result.Errors.Count);
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
