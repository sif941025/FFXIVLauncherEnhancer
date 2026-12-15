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
        AccountNameTextBlock.Text = $"{account.DisplayName}  ·  {account.UserName}";
        ReplaceWarningTextBlock.Visibility = replacingExistingSecret ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        var secret = OtpSecretPasswordBox.Password
            .Replace(" ", string.Empty)
            .Replace("-", string.Empty)
            .TrimEnd('=')
            .ToUpperInvariant();

        if (string.IsNullOrWhiteSpace(secret))
        {
            ValidationTextBlock.Text = "請輸入 OTP Secret Key。";
            OtpSecretPasswordBox.Focus();
            return;
        }

        if (secret.Length < 16 || secret.Length > 128 ||
            secret.Length % 8 is 1 or 3 or 6 ||
            !secret.All(c => "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567".Contains(c)))
        {
            ValidationTextBlock.Text = "密鑰格式不正確。請輸入有效的 Base32 OTP Secret Key（至少 16 個字元）。";
            OtpSecretPasswordBox.Focus();
            return;
        }

        try
        {
            _ = TotpGenerator.Generate(secret);
        }
        catch (FormatException)
        {
            ValidationTextBlock.Text = "無法解碼這組 Base32 密鑰，請檢查是否複製完整。";
            OtpSecretPasswordBox.Focus();
            return;
        }

        OtpSecret = secret;
        OtpSecretPasswordBox.Clear();
        DialogResult = true;
    }
}