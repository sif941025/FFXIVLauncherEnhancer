using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using FFXIVLauncherEnhancer.Models;
using FFXIVLauncherEnhancer.Services;

namespace FFXIVLauncherEnhancer;

public partial class MainWindow : Window
{
    private readonly LauncherLocator _launcherLocator = new();
    private readonly LauncherStarter _launcherStarter = new();
    private readonly SettingsStore _settingsStore = new();

    private AppSettings _settings;
    private LauncherCandidate? _selectedCandidate;

    public MainWindow()
    {
        InitializeComponent();

        _settings = _settingsStore.Load();
        AutoStartCheckBox.IsChecked = _settings.AutoStartLauncher;

        Loaded += MainWindow_Loaded;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        await DetectLauncherAsync(allowAutoStart: true);
    }

    private async Task DetectLauncherAsync(bool allowAutoStart)
    {
        DetectButton.IsEnabled = false;
        StatusTextBlock.Text = "正在搜尋 XIVLauncher 安裝位置...";

        LauncherDetectionResult result;
        try
        {
            result = await Task.Run(() => _launcherLocator.Detect(_settings.LauncherExecutablePath));
        }
        catch (Exception ex)
        {
            DetectButton.IsEnabled = true;
            StatusTextBlock.Text = $"偵測時發生錯誤：{ex.Message}";
            return;
        }

        _selectedCandidate = result.BestCandidate;
        UpdateDetectionDisplay();

        if (allowAutoStart && _settings.AutoStartLauncher &&
            _selectedCandidate is { IsRunning: false } candidate)
        {
            try
            {
                var startResult = _launcherStarter.Start(candidate.ExecutablePath);
                StatusTextBlock.Text = startResult.ExistingProcessDetected
                    ? "已送出 XIVLauncher 啟動要求；偵測到既有程序，是否開啟新實例由 XIVLauncher 自身決定。"
                    : "已啟動 XIVLauncher。Enhancer 會保持開啟。";
            }
            catch (Exception ex)
            {
                StatusTextBlock.Text = $"找到 XIVLauncher，但啟動失敗：{ex.Message}";
            }
        }

        DetectButton.IsEnabled = true;
    }

    private void UpdateDetectionDisplay()
    {
        if (_selectedCandidate is null)
        {
            LauncherPathTextBox.Text = string.Empty;
            DetectionSourceTextBlock.Text =
                "尚未找到 XIVLauncher。請確認已安裝，或使用「手動選擇」指定 XIVLauncher.exe。";
            LaunchButton.IsEnabled = false;
            OpenFolderButton.IsEnabled = false;
            StatusTextBlock.Text = "找不到 XIVLauncher。";
            return;
        }

        LauncherPathTextBox.Text = _selectedCandidate.ExecutablePath;
        DetectionSourceTextBlock.Text = $"偵測方式：{_selectedCandidate.Source}";
        LaunchButton.IsEnabled = true;
        OpenFolderButton.IsEnabled = true;

        StatusTextBlock.Text = _selectedCandidate.IsRunning
            ? "已找到 XIVLauncher，目前正在執行。"
            : "已找到 XIVLauncher，可以啟動。";
    }

    private async void DetectButton_Click(object sender, RoutedEventArgs e)
    {
        await DetectLauncherAsync(allowAutoStart: false);
    }

    private async void BrowseButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "選擇 XIVLauncher.exe",
            Filter = "XIVLauncher (XIVLauncher.exe)|XIVLauncher.exe|執行檔 (*.exe)|*.exe",
            CheckFileExists = true,
            Multiselect = false,
            FileName = "XIVLauncher.exe"
        };

        if (dialog.ShowDialog(this) != true)
            return;

        _settings.LauncherExecutablePath = dialog.FileName;
        SaveSettings();
        await DetectLauncherAsync(allowAutoStart: false);
    }

    private void LaunchButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedCandidate is null)
        {
            StatusTextBlock.Text = "尚未找到 XIVLauncher，請先重新偵測或手動選擇。";
            return;
        }

        try
        {
            var result = _launcherStarter.Start(_selectedCandidate.ExecutablePath);
            StatusTextBlock.Text = result.ExistingProcessDetected
                ? "已再次送出 XIVLauncher 啟動要求。若啟動器本身採用單一執行個體，可能會切回既有視窗。"
                : "已送出 XIVLauncher 啟動要求。";
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = $"啟動失敗：{ex.Message}";
            MessageBox.Show(this, ex.Message, "無法啟動 XIVLauncher",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OpenFolderButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedCandidate is null)
            return;

        var directory = Path.GetDirectoryName(_selectedCandidate.ExecutablePath);
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            return;

        Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = $"\"{directory}\"",
            UseShellExecute = true
        });
    }

    private void OfficialDownloadButton_Click(object sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = "https://goatcorp.github.io/",
            UseShellExecute = true
        });
    }

    private void AutoStartCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_settings is null)
            return;

        _settings.AutoStartLauncher = AutoStartCheckBox.IsChecked == true;
        SaveSettings();
    }

    private void SaveSettings()
    {
        try
        {
            _settingsStore.Save(_settings);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = $"無法儲存設定：{ex.Message}";
        }
    }
}
