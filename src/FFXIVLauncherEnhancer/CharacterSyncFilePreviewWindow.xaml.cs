using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Data;
using FFXIVLauncherEnhancer.Services;

namespace FFXIVLauncherEnhancer;

public partial class CharacterSyncFilePreviewWindow : Window
{
    private readonly string _language;
    private readonly ObservableCollection<PreviewFileChoice> _files = [];
    private ICollectionView? _filesView;
    private bool _updatingSelection;

    public IReadOnlyList<string> SelectedFiles => _files
        .Where(file => file.IsSelected)
        .Select(file => file.RelativePath)
        .ToList();

    public CharacterSyncFilePreviewWindow(
        CharacterSyncFilePreviewPlan plan,
        IEnumerable<string>? preselectedFileNames,
        IEnumerable<string> targetNames,
        bool isSyncAction,
        string language)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(targetNames);

        InitializeComponent();
        WindowIconHelper.TryApply(this);
        FitToWorkingArea();

        _language = string.IsNullOrWhiteSpace(language)
            ? LocalizationService.English
            : language;
        LocalizationService.Apply(this, _language);

        var selected = new HashSet<string>(
            (preselectedFileNames ?? []).Where(name => !string.IsNullOrWhiteSpace(name)),
            StringComparer.OrdinalIgnoreCase);

        foreach (var file in plan.Files)
        {
            var purpose = L(CharacterSyncFileCatalog.GetPurpose(file.RelativePath));
            var effect = GetTargetEffect(file);
            _files.Add(new PreviewFileChoice(
                file.RelativePath,
                purpose,
                effect,
                FormatSize(file.Length),
                file.Length,
                selected.Contains(file.RelativePath),
                OnFileSelectionChanged));
        }

        _filesView = CollectionViewSource.GetDefaultView(_files);
        _filesView.Filter = MatchesFilter;
        FilesListView.ItemsSource = _filesView;

        PlanSummaryTextBlock.Text = F(
            "Available files: {0} · Targets available: {1} · Not found: {2}.",
            plan.Files.Count,
            plan.AvailableTargetCount,
            plan.MissingTargetCount);

        var names = targetNames.Where(name => !string.IsNullOrWhiteSpace(name)).ToList();
        TargetsSummaryTextBlock.Text = names.Count == 0
            ? L("No target folders have been added yet.")
            : F("Targets: {0}", string.Join(", ", names));

        ConfirmSelectionButton.Content = L(isSyncAction ? "Sync selected files" : "Use this selection");
        UpdateSelectionSummary();
    }

    private string L(string text) => LocalizationService.Translate(text, _language);

    private string F(string template, params object?[] args) =>
        LocalizationService.Format(template, _language, args);

    private void FitToWorkingArea()
    {
        var workArea = SystemParameters.WorkArea;
        if (workArea.Width <= 0 || workArea.Height <= 0)
            return;

        var maxWidth = Math.Max(480, workArea.Width * 0.96);
        var maxHeight = Math.Max(360, workArea.Height * 0.92);
        MinWidth = Math.Min(MinWidth, maxWidth);
        MinHeight = Math.Min(MinHeight, maxHeight);
        MaxWidth = maxWidth;
        MaxHeight = maxHeight;
        Width = Math.Min(Width, maxWidth);
        Height = Math.Min(Height, maxHeight);
    }

    private string GetTargetEffect(CharacterSyncFilePreview file)
    {
        if (file.AvailableTargetCount == 0)
            return L("No target folder is currently available.");

        if (file.AvailableTargetCount == 1)
            return file.ExistingTargetCount == 1
                ? L("Overwrite existing file")
                : L("Create new file");

        return F(
            "Overwrite in {0} target(s) · create in {1} target(s)",
            file.ExistingTargetCount,
            file.AvailableTargetCount - file.ExistingTargetCount);
    }

    private bool MatchesFilter(object item)
    {
        if (item is not PreviewFileChoice file)
            return false;

        var filter = FilterTextBox.Text.Trim();
        if (filter.Length == 0)
            return true;

        return file.RelativePath.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
               file.Purpose.Contains(filter, StringComparison.OrdinalIgnoreCase);
    }

    private void FilterTextBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        _filesView?.Refresh();
    }

    private void SelectAllButton_Click(object sender, RoutedEventArgs e)
    {
        SetAllSelections(true);
    }

    private void SelectNoneButton_Click(object sender, RoutedEventArgs e)
    {
        SetAllSelections(false);
    }

    private void SetAllSelections(bool isSelected)
    {
        _updatingSelection = true;
        try
        {
            foreach (var file in _files)
                file.IsSelected = isSelected;
        }
        finally
        {
            _updatingSelection = false;
        }

        UpdateSelectionSummary();
    }

    private void OnFileSelectionChanged()
    {
        if (!_updatingSelection)
            UpdateSelectionSummary();
    }

    private void UpdateSelectionSummary()
    {
        var selectedFiles = _files.Where(file => file.IsSelected).ToList();
        var selectedBytes = selectedFiles.Sum(file => file.Length);
        SelectionSummaryTextBlock.Text = F(
            "Selected {0} of {1} files · {2}",
            selectedFiles.Count,
            _files.Count,
            FormatSize(selectedBytes));
        ConfirmSelectionButton.IsEnabled = selectedFiles.Count > 0;
    }

    private void ConfirmSelectionButton_Click(object sender, RoutedEventArgs e)
    {
        if (_files.All(file => !file.IsSelected))
        {
            MessageBox.Show(this, L("Select at least one file to continue."),
                L("Character Settings Sync"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        DialogResult = true;
        Close();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024)
            return $"{bytes:N0} B";

        var value = (double)bytes / 1024;
        if (value < 1024)
            return $"{value:N1} KB";

        value /= 1024;
        if (value < 1024)
            return $"{value:N1} MB";

        value /= 1024;
        return $"{value:N2} GB";
    }

    private sealed class PreviewFileChoice : INotifyPropertyChanged
    {
        private readonly Action _changed;
        private bool _isSelected;

        public PreviewFileChoice(
            string relativePath,
            string purpose,
            string targetEffectDisplay,
            string sizeDisplay,
            long length,
            bool isSelected,
            Action changed)
        {
            RelativePath = relativePath;
            Purpose = purpose;
            TargetEffectDisplay = targetEffectDisplay;
            SizeDisplay = sizeDisplay;
            Length = length;
            _isSelected = isSelected;
            _changed = changed;
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public string RelativePath { get; }
        public string Purpose { get; }
        public string TargetEffectDisplay { get; }
        public string SizeDisplay { get; }
        public long Length { get; }

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value)
                    return;

                _isSelected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
                _changed();
            }
        }
    }
}
