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
            $"目前版本 v{update.CurrentVersion}    →    最新版本 v{update.LatestVersion}";

        var notes = update.ReleaseNotes?.Trim();
        ReleaseNotesTextBox.Text = string.IsNullOrWhiteSpace(notes)
            ? "這個版本尚未提供更新內容。"
            : FormatReleaseNotes(notes);
    }

    private static string FormatReleaseNotes(string notes)
    {
        var formatted = Regex.Replace(notes, @"(?m)^#{1,6}\\s*", string.Empty);
        formatted = Regex.Replace(formatted, @"(?m)^\\s*[-*]\\s+", "• ");
        formatted = Regex.Replace(formatted, @"\\*\\*(.*?)\\*\\*", "$1");
        formatted = Regex.Replace(formatted, @"`([^`]+)`", "$1");
        formatted = Regex.Replace(formatted, @"\\[([^\\]]+)\\]\\([^)]+\\)", "$1");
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
