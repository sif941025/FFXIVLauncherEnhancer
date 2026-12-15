using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using FFXIVLauncherEnhancer.Models;
using FFXIVLauncherEnhancer.Services;

namespace FFXIVLauncherEnhancer;

public partial class LauncherSettingsWindow : Window
{
    private readonly LauncherLocator _launcherLocator = new();
    private readonly Func<Window, Task<LauncherCandidate?>>? _installLauncherAsync;

    public string? SelectedLauncherPath { get; private set; }
    public bool CloseLauncherAfterGameExit { get; private set; }

    public LauncherSettingsWindow(
        string? currentPath,
        bool closeLauncherAfterGameExit,
        Func<Window, Task<LauncherCandidate?>>? installLauncherAsync)
    {
        InitializeComponent();
        LauncherPathTextBox.Text = currentPath ?? string.Empty;
        CloseLauncherAfterGameExitCheckBox.IsChecked = closeLauncherAfterGameExit;
        _installLauncherAsync = installLauncherAsync;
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
                    {
                        LauncherPathTextBox.Text = installed.ExecutablePath;
                        return;
                    }
                }
                else
                {
                    MessageBox.Show(this, "沒有找到 XIVLauncher.exe。你可以使用「瀏覽」手動指定。",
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
            MessageBox.Show(this, "請選擇有效的 XIVLauncher.exe。", "無法儲存",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        SelectedLauncherPath = path;
        CloseLauncherAfterGameExit = CloseLauncherAfterGameExitCheckBox.IsChecked == true;
        DialogResult = true;
    }
}
