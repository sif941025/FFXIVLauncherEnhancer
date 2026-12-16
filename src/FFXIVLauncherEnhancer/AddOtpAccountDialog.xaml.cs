using System.Collections.ObjectModel;
using System.IO;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using FFXIVLauncherEnhancer.Services;

namespace FFXIVLauncherEnhancer;

public partial class AddOtpAccountDialog : Window
{
    private readonly ObservableCollection<OtpMigrationEntryViewModel> _migrationEntries = [];
    private readonly string _language;

    public string OtpSecret { get; private set; } = string.Empty;

    public AddOtpAccountDialog(XivLauncherAccount account, bool replacingExistingSecret = false)
    {
        InitializeComponent();
        WindowIconHelper.TryApply(this);
        _language = LocalizationService.CurrentLanguage;
        AccountNameTextBlock.Text = string.Concat(account.DisplayName, "  ·  ", account.UserName);
        ReplaceWarningTextBlock.Visibility = replacingExistingSecret ? Visibility.Visible : Visibility.Collapsed;
        MigrationEntriesListBox.ItemsSource = _migrationEntries;
        Loaded += (_, _) => LocalizationService.Apply(this, _language);
    }

    private async void PasteQrImageButton_Click(object sender, RoutedEventArgs e)
    {
        await PasteQrImageFromClipboardAsync();
    }

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.V || (Keyboard.Modifiers & ModifierKeys.Control) == 0)
            return;

        try
        {
            if (Clipboard.ContainsImage())
            {
                e.Handled = true;
                await PasteQrImageFromClipboardAsync();
                return;
            }

            if (Clipboard.ContainsText())
            {
                var clipboardText = Clipboard.GetText().Trim();
                if (clipboardText.StartsWith("otpauth-migration://", StringComparison.OrdinalIgnoreCase))
                {
                    e.Handled = true;
                    MigrationUriTextBox.Text = clipboardText;
                    ParseMigrationLink();
                }
            }
        }
        catch (Exception ex)
        {
            MigrationStatusTextBlock.Text = LocalizationService.Format(
                "Unable to paste QR image: {0}", _language, ex.Message);
        }
    }

    private async Task PasteQrImageFromClipboardAsync()
    {
        try
        {
            if (!Clipboard.ContainsImage())
            {
                MigrationStatusTextBlock.Text = LocalizationService.Translate(
                    "No QR image is available in the clipboard. Copy a QR Code image first.",
                    _language);
                return;
            }

            var image = Clipboard.GetImage();
            if (image is null)
            {
                MigrationStatusTextBlock.Text = LocalizationService.Translate(
                    "No QR image is available in the clipboard. Copy a QR Code image first.",
                    _language);
                return;
            }

            if (!image.IsFrozen && image.CanFreeze)
                image.Freeze();

            await DecodeQrBatchesAsync(() => OtpMigrationQrImageReader.DecodeBitmapSource(image));
        }
        catch (Exception ex)
        {
            MigrationStatusTextBlock.Text = LocalizationService.Format(
                "Unable to paste QR image: {0}", _language, ex.Message);
        }
    }

    private void Window_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (ImportScrollViewer is null || !ImportScrollViewer.IsVisible)
            return;

        // Always send wheel input to the dialog's outer scroll viewer, even
        // when the pointer is over the entries ListBox or another inner control.
        var nextOffset = Math.Max(0, ImportScrollViewer.VerticalOffset - e.Delta);
        ImportScrollViewer.ScrollToVerticalOffset(nextOffset);
        e.Handled = true;
    }

    private void PasteMigrationLinkButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var clipboardText = Clipboard.ContainsText() ? Clipboard.GetText().Trim() : string.Empty;
            if (string.IsNullOrWhiteSpace(clipboardText) ||
                !clipboardText.StartsWith("otpauth-migration://", StringComparison.OrdinalIgnoreCase))
            {
                MigrationStatusTextBlock.Text = LocalizationService.Translate(
                    "The clipboard does not contain an otpauth-migration link.",
                    _language);
                return;
            }

            MigrationUriTextBox.Text = clipboardText;
            ParseMigrationLink();
        }
        catch (Exception ex)
        {
            MigrationStatusTextBlock.Text = LocalizationService.Format(
                "Unable to import QR data: {0}", _language, ex.Message);
        }
    }

    private void ParseMigrationLinkButton_Click(object sender, RoutedEventArgs e) =>
        ParseMigrationLink();

    private void ParseMigrationLink()
    {
        try
        {
            var batch = OtpMigrationParser.ParseMigrationUri(MigrationUriTextBox.Text);
            ShowImportedEntries(OtpMigrationParser.CombineBatches([batch]));
        }
        catch (Exception ex) when (ex is InvalidDataException or FormatException or ArgumentException)
        {
            _migrationEntries.Clear();
            MigrationEntriesListBox.SelectedItem = null;
            OtpSecretPasswordBox.Clear();
            MigrationStatusTextBlock.Text = LocalizationService.Translate(ex.Message, _language);
        }
    }

    private async void ImportQrImagesButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = LocalizationService.Translate("Import QR Image(s)", _language),
            Filter = "QR images (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|All files (*.*)|*.*",
            Multiselect = true,
            CheckFileExists = true
        };

        if (dialog.ShowDialog(this) != true)
            return;

        if (dialog.FileNames.Length == 0)
            return;

        if (dialog.FileNames.Length > 64)
        {
            MigrationStatusTextBlock.Text = LocalizationService.Translate(
                "Too many QR images were selected. Select one Google Authenticator export at a time.",
                _language);
            return;
        }

        await DecodeQrBatchesAsync(() =>
            dialog.FileNames
                .SelectMany(OtpMigrationQrImageReader.DecodeFile)
                .ToList());
    }

    private void ShowImportedEntries(IReadOnlyList<OtpMigrationEntry> entries)
    {
        _migrationEntries.Clear();
        MigrationEntriesListBox.SelectedItem = null;
        OtpSecretPasswordBox.Clear();
        ValidationTextBlock.Text = string.Empty;

        foreach (var entry in entries)
        {
            var displayName = !string.IsNullOrWhiteSpace(entry.Issuer) && !string.IsNullOrWhiteSpace(entry.Name)
                ? string.Concat(entry.Issuer, " — ", entry.Name)
                : !string.IsNullOrWhiteSpace(entry.Name)
                    ? entry.Name
                    : !string.IsNullOrWhiteSpace(entry.Issuer)
                        ? entry.Issuer
                        : LocalizationService.Translate("Unnamed OTP entry", _language);

            var details = LocalizationService.Format(
                "Algorithm: {0} · {1} digits · {2} ({3}s)",
                _language,
                entry.AlgorithmName,
                entry.Digits > 0 ? entry.Digits : 0,
                entry.TypeName,
                entry.PeriodSeconds);

            var compatibility = GetCompatibilityText(entry);

            _migrationEntries.Add(new OtpMigrationEntryViewModel(
                entry,
                displayName,
                details,
                compatibility));
        }

        var supportedCount = entries.Count(entry => entry.IsSupported);
        MigrationStatusTextBlock.Text = LocalizationService.Format(
            "Found {0} OTP entries. {1} are compatible with Enhancer.",
            _language,
            entries.Count,
            supportedCount);

        if (supportedCount == 0)
        {
            MigrationStatusTextBlock.Text += " " + LocalizationService.Translate(
                "No compatible entries were found. Enhancer currently supports TOTP, SHA-1, 6 digits and a 30-second period.",
                _language);
        }
    }

    private string GetCompatibilityText(OtpMigrationEntry entry)
    {
        if (entry.IsSupported)
            return LocalizationService.Translate("Ready to import", _language);

        string issue;
        if (entry.Type == 1)
        {
            issue = LocalizationService.Translate(
                "This entry uses HOTP. Enhancer currently supports time-based TOTP only.",
                _language);
        }
        else if (entry.Type != 2)
        {
            issue = LocalizationService.Translate(
                "This entry has an unspecified OTP type. Enhancer currently supports TOTP only.",
                _language);
        }
        else if (entry.Algorithm != 1)
        {
            issue = LocalizationService.Format(
                "This entry uses {0}. Enhancer currently supports SHA-1 only.",
                _language,
                entry.AlgorithmName);
        }
        else if (entry.Digits == 2)
        {
            issue = LocalizationService.Translate(
                "This entry uses 8-digit codes. Enhancer currently supports 6-digit codes only.",
                _language);
        }
        else if (entry.Digits != 1)
        {
            issue = LocalizationService.Translate(
                "This entry does not specify a supported digit count. Enhancer currently supports 6-digit codes only.",
                _language);
        }
        else if (entry.PeriodSeconds != 30)
        {
            issue = LocalizationService.Format(
                "This entry uses a {0}-second period. Enhancer currently supports 30-second codes only.",
                _language,
                entry.PeriodSeconds);
        }
        else
        {
            issue = LocalizationService.Translate(entry.GetUnsupportedReason(), _language);
        }

        return LocalizationService.Format("Not compatible: {0}", _language, issue);
    }

    private void MigrationEntriesListBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (MigrationEntriesListBox.SelectedItem is not OtpMigrationEntryViewModel selected)
            return;

        if (!selected.IsSupported)
        {
            OtpSecretPasswordBox.Clear();
            ValidationTextBlock.Text = selected.CompatibilityText;
            return;
        }

        OtpSecretPasswordBox.Password = selected.SecretBase32;
        ValidationTextBlock.Text = string.Empty;
    }

    private async Task DecodeQrBatchesAsync(Func<IReadOnlyList<OtpMigrationBatch>> decodeBatches)
    {
        SetImportControlsEnabled(false);
        MigrationStatusTextBlock.Text = LocalizationService.Translate("Reading QR images locally...", _language);
        _migrationEntries.Clear();
        MigrationEntriesListBox.SelectedItem = null;
        OtpSecretPasswordBox.Clear();

        try
        {
            var batches = await Task.Run(decodeBatches);
            var entries = OtpMigrationParser.CombineBatches(batches);
            ShowImportedEntries(entries);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException or ArgumentException)
        {
            MigrationStatusTextBlock.Text = LocalizationService.Translate(ex.Message, _language);
        }
        catch (Exception ex)
        {
            MigrationStatusTextBlock.Text = LocalizationService.Format(
                "Unable to import QR data: {0}", _language, ex.Message);
        }
        finally
        {
            SetImportControlsEnabled(true);
        }
    }

    private void SetImportControlsEnabled(bool enabled)
    {
        PasteMigrationLinkButton.IsEnabled = enabled;
        PasteQrImageButton.IsEnabled = enabled;
        ParseMigrationLinkButton.IsEnabled = enabled;
        ImportQrImagesButton.IsEnabled = enabled;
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
            ValidationTextBlock.Text = LocalizationService.Translate("Enter an OTP secret key.", _language);
            OtpSecretPasswordBox.Focus();
            return;
        }

        if (secret.Length < 16 || secret.Length > 128 ||
            secret.Length % 8 is 1 or 3 or 6 ||
            !secret.All(character => "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567".Contains(character)))
        {
            ValidationTextBlock.Text = LocalizationService.Translate(
                "The secret key format is invalid. Enter a valid Base32 OTP secret key (at least 16 characters).",
                _language);
            OtpSecretPasswordBox.Focus();
            return;
        }

        try
        {
            _ = TotpGenerator.Generate(secret);
        }
        catch (FormatException)
        {
            ValidationTextBlock.Text = LocalizationService.Translate(
                "Unable to decode this Base32 secret. Check that the entire key was copied.",
                _language);
            OtpSecretPasswordBox.Focus();
            return;
        }

        OtpSecret = secret;
        OtpSecretPasswordBox.Clear();
        DialogResult = true;
    }
}

public sealed class OtpMigrationEntryViewModel
{
    public string DisplayName { get; }
    public string DetailsText { get; }
    public string CompatibilityText { get; }
    public bool IsSupported { get; }
    public string SecretBase32 { get; }

    public OtpMigrationEntryViewModel(
        OtpMigrationEntry entry,
        string displayName,
        string detailsText,
        string compatibilityText)
    {
        DisplayName = displayName;
        DetailsText = detailsText;
        CompatibilityText = compatibilityText;
        IsSupported = entry.IsSupported;
        SecretBase32 = entry.SecretBase32;
    }
}
