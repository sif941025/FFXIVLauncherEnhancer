using System.Windows;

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
        Loaded += (_, _) => ErrorDetailsTextBox.Focus();
    }

    private void CopyButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(ErrorDetailsTextBox.Text);
            CopyStatusTextBlock.Text = "完整錯誤內容已複製到剪貼簿。";
        }
        catch (Exception ex)
        {
            CopyStatusTextBlock.Text = "複製失敗：" + ex.Message;
        }
    }
}
