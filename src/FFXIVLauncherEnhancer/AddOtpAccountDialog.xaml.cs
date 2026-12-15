using System.Windows;
using FFXIVLauncherEnhancer.Services;

namespace FFXIVLauncherEnhancer;

public partial class AddOtpAccountDialog : Window
{
    public string OtpSecret { get; private set; } = string.Empty;

    public AddOtpAccountDialog(XivLauncherAccount account, bool replacingExistingSecret = false)
    {
        InitializeComponent();
        WindowIconHelper.TryApply(this);

        AccountNameTextBlock.Text =
            $"{account.DisplayName}  ·  {account.UserName}";
        ReplaceWarningTextBlock.Visibility = replacingExistingSecret
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        var secret = OtpSecretPasswordBox.Password.Trim()
            .Replace(" ", string.Empty)
            .ToUpperInvariant();

        if (string.IsNullOrWhiteSpace(secret))
        {
            ValidationTextBlock.Text = "請輸入 OTP Secret Key。";
            OtpSecretPasswordBox.Focus();
            return;
        }

        if (!secret.All(c => "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567".Contains(c)))
        {
            ValidationTextBlock.Text = "密鑰格式不正確。請確認輸入的是 Base32 格式的 OTP Secret Key。";
            OtpSecretPasswordBox.Focus();
            return;
        }

        OtpSecret = secret;
        OtpSecretPasswordBox.Clear();
        DialogResult = true;
    }
}
