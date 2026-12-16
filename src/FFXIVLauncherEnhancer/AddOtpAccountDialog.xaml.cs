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
        Loaded += (_, _) => LocalizationService.Apply(this, LocalizationService.CurrentLanguage);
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
            ValidationTextBlock.Text = "Enter an OTP secret key.";
            OtpSecretPasswordBox.Focus();
            return;
        }

        if (secret.Length < 16 || secret.Length > 128 ||
            secret.Length % 8 is 1 or 3 or 6 ||
            !secret.All(c => "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567".Contains(c)))
        {
            ValidationTextBlock.Text = "The secret key format is invalid. Enter a valid Base32 OTP secret key (at least 16 characters).";
            OtpSecretPasswordBox.Focus();
            return;
        }

        try
        {
            _ = TotpGenerator.Generate(secret);
        }
        catch (FormatException)
        {
            ValidationTextBlock.Text = "Unable to decode this Base32 secret. Check that the entire key was copied.";
            OtpSecretPasswordBox.Focus();
            return;
        }

        OtpSecret = secret;
        OtpSecretPasswordBox.Clear();
        DialogResult = true;
    }
}