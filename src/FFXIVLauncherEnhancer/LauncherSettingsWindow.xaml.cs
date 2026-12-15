using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using FFXIVLauncherEnhancer.Models;
using FFXIVLauncherEnhancer.Services;

namespace FFXIVLauncherEnhancer;

public partial class LauncherSettingsWindow : Window
{
    private readonly LauncherLocator _launcherLocator = new();
    private readonly Func<Window, Task<LauncherCandidate?>>? _installLauncherAsync;
    private readonly Func<Window, Task>? _checkForUpdatesAsync;
    private readonly ObservableCollection<QuickLinkSetting> _customLinks = [];

    public string? SelectedLauncherPath { get; private set; }
    public bool CloseLauncherAfterGameExit { get; private set; }
    public LaunchMode SelectedLaunchMode { get; private set; } = LaunchMode.Normal;
    public IReadOnlyList<QuickLinkSetting> CustomQuickLinks { get; private set; } = [];

    public LauncherSettingsWindow(
        string? currentPath,
        bool closeLauncherAfterGameExit,
        LaunchMode launchMode,
        IEnumerable<QuickLinkSetting>? customQuickLinks,
        Func<Window, Task<LauncherCandidate?>>? installLauncherAsync,
        Func<Window, Task>? checkForUpdatesAsync,
        bool focusQuickLinks = false)
    {
        InitializeComponent();

        LauncherPathTextBox.Text = currentPath ?? string.Empty;
        CloseLauncherAfterGameExitCheckBox.IsChecked = closeLauncherAfterGameExit;
        _installLauncherAsync = installLauncherAsync;
        _checkForUpdatesAsync = checkForUpdatesAsync;

        LaunchModeComboBox.SelectedValue = launchMode.ToString();

        if (customQuickLinks is not null)
        {
            foreach (var link in customQuickLinks)
                _customLinks.Add(link.Clone());
        }

        CustomLinksListBox.ItemsSource = _customLinks;

        Loaded += (_, _) =>
        {
            if (focusQuickLinks)
                SettingsScrollViewer.ScrollToEnd();
        };
    }

    private async void DetectButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var result = _launcherLocator.Detect(LauncherPathTextBox.Text);
            if (result.BestCandidate is null)
            {
                if (_installLauncherAsync is not null)
                {
                    var installed = await _installLauncherAsync(this);
                    if (installed is not null)
                        LauncherPathTextBox.Text = installed.ExecutablePath;
                    else
                        MessageBox.Show(this,
                            "沒有找到 XIVLauncher。你可以稍後再試，或手動指定執行檔。",
                            "自動偵測", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    MessageBox.Show(this, "沒有找到 XIVLauncher.exe。你可以使用「手動選擇」指定。",
                        "自動偵測", MessageBoxButton.OK, MessageBoxImage.Information);
                }

                return;
            }

            LauncherPathTextBox.Text = result.BestCandidate.ExecutablePath;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"偵測失敗：{ex.Message}",
                "自動偵測", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void BrowseButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "選擇 XIVLauncher.exe",
            Filter = "XIVLauncher (XIVLauncher.exe)|XIVLauncher.exe|執行檔 (*.exe)|*.exe",
            CheckFileExists = true,
            Multiselect = false,
            FileName = "XIVLauncher.exe"
        };

        if (dialog.ShowDialog(this) == true)
            LauncherPathTextBox.Text = dialog.FileName;
    }

    private void OpenFolderButton_Click(object sender, RoutedEventArgs e)
    {
        var path = LauncherPathTextBox.Text.Trim();
        var directory = File.Exists(path) ? Path.GetDirectoryName(path) : null;
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            MessageBox.Show(this, "目前指定的位置不存在。", "開啟資料夾",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = $"\"{directory}\"",
            UseShellExecute = true
        });
    }

    private async void CheckForUpdatesButton_Click(object sender, RoutedEventArgs e)
    {
        if (_checkForUpdatesAsync is null)
            return;

        CheckForUpdatesButton.IsEnabled = false;
        try
        {
            await _checkForUpdatesAsync(this);
        }
        finally
        {
            CheckForUpdatesButton.IsEnabled = true;
        }
    }

    private void AddQuickLinkButton_Click(object sender, RoutedEventArgs e)
    {
        var name = NewQuickLinkNameTextBox.Text.Trim();
        var urlText = NewQuickLinkUrlTextBox.Text.Trim();

        if (string.IsNullOrWhiteSpace(name))
        {
            MessageBox.Show(this, "請輸入按鈕名稱。", "無法新增網站",
                MessageBoxButton.OK, MessageBoxImage.Information);
            NewQuickLinkNameTextBox.Focus();
            return;
        }

        if (!TryNormalizeWebUrl(urlText, out var normalizedUrl))
        {
            MessageBox.Show(this, "請輸入有效的 http:// 或 https:// 網址。",
                "無法新增網站", MessageBoxButton.OK, MessageBoxImage.Warning);
            NewQuickLinkUrlTextBox.Focus();
            return;
        }

        _customLinks.Add(new QuickLinkSetting
        {
            Name = name,
            Url = normalizedUrl
        });

        NewQuickLinkNameTextBox.Clear();
        NewQuickLinkUrlTextBox.Clear();
        NewQuickLinkNameTextBox.Focus();
    }


    private void CustomLinksListBox_PreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        var innerScrollViewer = FindVisualChild<ScrollViewer>(CustomLinksListBox);
        if (innerScrollViewer is null)
            return;

        // Let the ListBox consume the wheel while it can still scroll.
        var canScrollInside = e.Delta > 0
            ? innerScrollViewer.VerticalOffset > 0
            : innerScrollViewer.VerticalOffset < innerScrollViewer.ScrollableHeight;

        if (canScrollInside)
            return;

        // At the inner ListBox boundary, pass the wheel movement to the settings page.
        SettingsScrollViewer.ScrollToVerticalOffset(
            SettingsScrollViewer.VerticalOffset - e.Delta);
        e.Handled = true;
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        var childCount = VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < childCount; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match)
                return match;

            var descendant = FindVisualChild<T>(child);
            if (descendant is not null)
                return descendant;
        }

        return null;
    }

    private void RemoveQuickLinkButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element &&
            element.Tag is QuickLinkSetting link)
        {
            _customLinks.Remove(link);
        }
    }

    private static bool TryNormalizeWebUrl(string value, out string normalized)
    {
        normalized = string.Empty;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
            return false;

        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            return false;

        if (string.IsNullOrWhiteSpace(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo))
            return false;

        normalized = uri.AbsoluteUri;
        return true;
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        var path = LauncherPathTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path) ||
            !string.Equals(Path.GetFileName(path), "XIVLauncher.exe", StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, "請先指定有效的 XIVLauncher.exe。若尚未安裝，請使用「自動偵測／安裝」。",
                "無法儲存", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!Enum.TryParse<LaunchMode>(LaunchModeComboBox.SelectedValue?.ToString(), out var mode))
        {
            MessageBox.Show(this, "請選擇有效的遊戲啟動模式。",
                "無法儲存", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        foreach (var link in _customLinks)
        {
            if (string.IsNullOrWhiteSpace(link.Name) || link.Name.Trim().Length > 36 ||
                !TryNormalizeWebUrl(link.Url, out var normalizedUrl))
            {
                MessageBox.Show(this,
                    "自訂網站的名稱不可空白或超過 36 個字，網址也必須是有效的 http:// 或 https:// 網址。",
                    "自訂網站資料無效", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            link.Name = link.Name.Trim();
            link.Url = normalizedUrl;
        }

        SelectedLauncherPath = path;
        CloseLauncherAfterGameExit = CloseLauncherAfterGameExitCheckBox.IsChecked == true;
        SelectedLaunchMode = mode;
        CustomQuickLinks = _customLinks.Select(x => x.Clone()).ToList();
        DialogResult = true;
    }
}
