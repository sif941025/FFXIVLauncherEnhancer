using System.Text.RegularExpressions;
using System.Windows;

namespace FFXIVLauncherEnhancer;

public enum UpdatePromptChoice
{
    Later,
    UpdateNow,
    SkipThisVersion,
    NeverRemind
}

public partial class UpdateAvailableDialog : Window
{
    public UpdatePromptChoice Choice { get; private set; } = UpdatePromptChoice.Later;

    public UpdateAvailableDialog(Services.UpdateCheckResult update)
    {
        InitializeComponent();
        WindowIconHelper.TryApply(this);

        VersionSummaryTextBlock.Text =
            $"Current version v{update.CurrentVersion}    →    Latest version v{update.LatestVersion}";

        var notes = update.ReleaseNotes?.Trim();
        ReleaseNotesTextBox.Text = string.IsNullOrWhiteSpace(notes)
            ? "No release notes are available for this version."
            : FormatReleaseNotes(notes);
        Loaded += (_, _) => Services.LocalizationService.Apply(this, Services.LocalizationService.CurrentLanguage);
    }

    private static string FormatReleaseNotes(string notes)
    {
        var formatted = Regex.Replace(notes, @"(?m)^#{1,6}\s*", string.Empty);
        formatted = Regex.Replace(formatted, @"\[([^\]]+)\]\([^)]+\)", "$1");
        formatted = Regex.Replace(formatted, @"\*\*(.*?)\*\*", "$1");
        formatted = Regex.Replace(formatted, @"`([^`]+)`", "$1");
        return formatted.Trim();
    }

    private void UpdateNowButton_Click(object sender, RoutedEventArgs e) =>
        Complete(UpdatePromptChoice.UpdateNow);

    private void SkipVersionButton_Click(object sender, RoutedEventArgs e) =>
        Complete(UpdatePromptChoice.SkipThisVersion);

    private void NeverRemindButton_Click(object sender, RoutedEventArgs e) =>
        Complete(UpdatePromptChoice.NeverRemind);

    private void Complete(UpdatePromptChoice choice)
    {
        Choice = choice;
        DialogResult = true;
    }
}
