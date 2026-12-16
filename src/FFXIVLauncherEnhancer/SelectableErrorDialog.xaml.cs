using System.Windows;
using FFXIVLauncherEnhancer.Services;

namespace FFXIVLauncherEnhancer;

public partial class SelectableErrorDialog : Window
{
    public SelectableErrorDialog(string heading, string context, string details)
    {
        InitializeComponent();

        HeadingTextBlock.Text = heading;
        ContextTextBlock.Text = context;
        ErrorDetailsTextBox.Text = details;

        WindowIconHelper.TryApply(this);
        Loaded += (_, _) =>
        {
            LocalizationService.Apply(this, LocalizationService.CurrentLanguage);
            ErrorDetailsTextBox.Focus();
        };
    }

    private void CopyButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(ErrorDetailsTextBox.Text);
            CopyStatusTextBlock.Text = "Full error details copied to the clipboard.";
        }
        catch (Exception ex)
        {
            CopyStatusTextBlock.Text = "Copy failed: " + ex.Message;
        }
    }
}
