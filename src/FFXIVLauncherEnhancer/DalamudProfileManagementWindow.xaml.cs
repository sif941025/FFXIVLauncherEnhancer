using System.Collections.ObjectModel;
using System.Windows;
using FFXIVLauncherEnhancer.Models;
using FFXIVLauncherEnhancer.Services;

namespace FFXIVLauncherEnhancer;

public partial class DalamudProfileManagementWindow : Window
{
    private const string BlankSourceId = "__blank__";
    private const string SharedSourceId = "__shared__";

    private readonly DalamudProfileService _profileService = new();
    private readonly AppSettings _workingSettings;
    private readonly ObservableCollection<DalamudProfile> _profiles = [];
    private readonly HashSet<string> _createdProfileIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _pendingDeleteIds = new(StringComparer.Ordinal);

    public IReadOnlyList<DalamudProfile> UpdatedProfiles { get; private set; } = [];
    public IReadOnlyDictionary<string, string> UpdatedAccountMappings { get; private set; } =
        new Dictionary<string, string>();

    public DalamudProfileManagementWindow(AppSettings settings)
    {
        InitializeComponent();
        WindowIconHelper.TryApply(this);

        _workingSettings = new AppSettings
        {
            LauncherExecutablePath = settings.LauncherExecutablePath,
            AutoStartLauncher = settings.AutoStartLauncher,
            LaunchMode = settings.LaunchMode,
            CloseLauncherAfterGameExit = settings.CloseLauncherAfterGameExit,
            CustomQuickLinks = settings.CustomQuickLinks?.Select(x => x.Clone()).ToList() ?? [],
            DalamudProfiles = settings.DalamudProfiles?.Select(x => x.Clone()).ToList() ?? [],
            AccountDalamudProfileIds = settings.AccountDalamudProfileIds is null
                ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(settings.AccountDalamudProfileIds, StringComparer.OrdinalIgnoreCase)
        };

        _profileService.NormalizeSettings(_workingSettings);

        foreach (var profile in _workingSettings.DalamudProfiles)
            _profiles.Add(profile);

        ProfilesListBox.ItemsSource = _profiles;
        Loaded += (_, _) =>
        {
            LocalizationService.Apply(this, LocalizationService.CurrentLanguage);
            RefreshSourceOptions();
        };
        Closing += (_, e) =>
        {
            if (DialogResult != true)
                CleanupCreatedProfiles();
        };
    }

    private void ProfilesListBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (ProfilesListBox.SelectedItem is not DalamudProfile profile)
        {
            ShowNoSelection();
            return;
        }

        CreateProfilePanel.Visibility = Visibility.Collapsed;
        ProfileDetailsPanel.Visibility = Visibility.Visible;
        NoSelectionPanel.Visibility = Visibility.Collapsed;

        ProfileNameTextBox.Text = profile.Name;
        ProfileDescriptionTextBox.Text = profile.Description;
        var assignedCount = _profileService.CountAssignedAccounts(_workingSettings, profile.Id);
        ProfileUsageTextBlock.Text = assignedCount == 0
            ? "No accounts are using this profile."
            : $"{assignedCount} account(s) are using this profile.";
    }

    private void ShowCreatePanelButton_Click(object sender, RoutedEventArgs e)
    {
        ProfilesListBox.SelectedItem = null;
        ProfileDetailsPanel.Visibility = Visibility.Collapsed;
        NoSelectionPanel.Visibility = Visibility.Collapsed;
        CreateProfilePanel.Visibility = Visibility.Visible;

        NewProfileNameTextBox.Clear();
        NewProfileDescriptionTextBox.Clear();
        RefreshSourceOptions();
        CopySourceComboBox.SelectedValue = SharedSourceId;
        NewProfileNameTextBox.Focus();
    }

    private void RefreshSourceOptions()
    {
        var sources = new List<ProfileSourceOption>
        {
            new(BlankSourceId, "Completely blank (do not copy any plugins or settings)"),
            new(SharedSourceId, DalamudProfileService.SharedProfileName)
        };

        sources.AddRange(_workingSettings.DalamudProfiles
            .Where(x => !_pendingDeleteIds.Contains(x.Id))
            .OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(x => new ProfileSourceOption(x.Id, x.Name)));

        CopySourceComboBox.ItemsSource = sources;
    }

    private void CreateProfileButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var sourceId = CopySourceComboBox.SelectedValue?.ToString();
            if (string.IsNullOrWhiteSpace(sourceId))
            {
                MessageBox.Show(this, "Select a blank profile or a source profile to copy.",
                    "Unable to Create Profile", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string? copyFromId = sourceId switch
            {
                BlankSourceId => null,
                SharedSourceId => DalamudProfileService.SharedProfileId,
                _ => sourceId
            };

            if (copyFromId is not null && DalamudProfileService.IsAnyGameRunning())
            {
                MessageBox.Show(this,
                    "Close all FFXIV game processes before copying a profile. This ensures the plugin list and profile files are complete.",
                    "A game is currently running", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var profile = _profileService.Create(
                _workingSettings,
                NewProfileNameTextBox.Text,
                NewProfileDescriptionTextBox.Text,
                copyFromId);

            _createdProfileIds.Add(profile.Id);
            _profiles.Add(profile);
            ProfilesListBox.SelectedItem = profile;
            RefreshSourceOptions();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Unable to Create Profile",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void CancelCreateButton_Click(object sender, RoutedEventArgs e)
    {
        CreateProfilePanel.Visibility = Visibility.Collapsed;
        if (ProfilesListBox.Items.Count > 0)
        {
            ProfilesListBox.SelectedIndex = 0;
        }
        else
        {
            ShowNoSelection();
        }
    }

    private void SaveProfileDetailsButton_Click(object sender, RoutedEventArgs e)
    {
        if (ProfilesListBox.SelectedItem is not DalamudProfile profile)
            return;

        try
        {
            _profileService.Update(
                _workingSettings,
                profile.Id,
                ProfileNameTextBox.Text,
                ProfileDescriptionTextBox.Text);

            ProfilesListBox.Items.Refresh();
            var assignedCount = _profileService.CountAssignedAccounts(_workingSettings, profile.Id);
            ProfileUsageTextBlock.Text = assignedCount == 0
                ? "No accounts are using this profile."
                : $"{assignedCount} account(s) are using this profile.";

            RefreshSourceOptions();
            MessageBox.Show(this, "The profile name and description have been updated.",
                "Saved", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Unable to Save Profile",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OpenProfileFolderButton_Click(object sender, RoutedEventArgs e)
    {
        if (ProfilesListBox.SelectedItem is not DalamudProfile profile)
            return;

        try
        {
            _profileService.OpenProfileDirectory(profile.Id);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Unable to Open Profile Folder",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void DeleteProfileButton_Click(object sender, RoutedEventArgs e)
    {
        if (ProfilesListBox.SelectedItem is not DalamudProfile profile)
            return;

        if (DalamudProfileService.IsAnyGameRunning())
        {
            MessageBox.Show(this,
                "To prevent changes while the game is reading or writing plugin data, close all FFXIV game processes before deleting the profile.",
                "A game is currently running", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var assignedCount = _profileService.CountAssignedAccounts(_workingSettings, profile.Id);
        var answer = MessageBox.Show(this,
            $"Are you sure you want to delete \"{profile.Name}\"?\n\n" +
            $"{assignedCount} account(s) are using this profile. They will automatically be switched back to \"{DalamudProfileService.SharedProfileName}\" after deletion.\n\n" +
            "The folder will be moved to Enhancer's .trash folder and will not be permanently deleted immediately.",
            "Delete Dalamud Profile", MessageBoxButton.YesNo, MessageBoxImage.Warning);

        if (answer != MessageBoxResult.Yes)
            return;

        _pendingDeleteIds.Add(profile.Id);
        _profiles.Remove(profile);
        ProfilesListBox.SelectedItem = null;
        RefreshSourceOptions();

        if (_profiles.Count > 0)
            ProfilesListBox.SelectedIndex = 0;
        else
            ShowNoSelection();
    }

    private void ShowNoSelection()
    {
        ProfileDetailsPanel.Visibility = Visibility.Collapsed;
        CreateProfilePanel.Visibility = Visibility.Collapsed;
        NoSelectionPanel.Visibility = Visibility.Visible;
    }

    private void SaveAndCloseButton_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingDeleteIds.Count > 0 && DalamudProfileService.IsAnyGameRunning())
        {
            MessageBox.Show(this,
                "FFXIV game processes are still running. Close all game processes before completing deletion.",
                "A game is currently running", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            foreach (var profileId in _pendingDeleteIds)
                _profileService.Delete(_workingSettings, profileId);

            UpdatedProfiles = _workingSettings.DalamudProfiles.Select(x => x.Clone()).ToList();
            UpdatedAccountMappings = new Dictionary<string, string>(
                _workingSettings.AccountDalamudProfileIds, StringComparer.OrdinalIgnoreCase);

            DialogResult = true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Unable to Complete Profile Management",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        CleanupCreatedProfiles();
        DialogResult = false;
    }

    private void CleanupCreatedProfiles()
    {
        foreach (var profileId in _createdProfileIds.ToList())
        {
            try
            {
                if (_workingSettings.DalamudProfiles.Any(x => x.Id == profileId))
                    _profileService.Delete(_workingSettings, profileId);
            }
            catch
            {
                // Avoid hiding the window if cleanup fails; orphan data remains isolated.
            }
        }

        _createdProfileIds.Clear();
    }

    private sealed record ProfileSourceOption(string Id, string Name)
    {
        // ComboBox selection presenters may fall back to ToString() when a
        // custom ControlTemplate displays SelectionBoxItem directly.
        public override string ToString() => Name;
    }
}
