using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Script;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.Helpers.Win32;
using BetterGenshinImpact.Service;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Meziantou.Framework.Win32;
using Microsoft.Win32;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using System.Globalization;
using System.Windows.Navigation;
using Wpf.Ui.Violeta.Controls;

namespace BetterGenshinImpact.View.Windows;

[ObservableObject]
public partial class ScriptRepoWindow
{
    private bool _subscriptionsDisposed;

    // Update channel class
    public class RepoChannel
    {
        public string Name { get; set; }
        public string Url { get; set; }

        public RepoChannel(string name, string url)
        {
            Name = name;
            Url = url;
        }
    }

    // Channel list
    private ObservableCollection<RepoChannel> _repoChannels;
    public ObservableCollection<RepoChannel> RepoChannels => _repoChannels;

    // selected channel
    [ObservableProperty] private RepoChannel? _selectedRepoChannel;

    // Control whether the warehouse address is read-only
    [ObservableProperty] private bool _isRepoUrlReadOnly = true;

    // Add progress-related observable properties
    [ObservableProperty] private bool _isUpdating;
    [ObservableProperty] private bool _isProgressIndeterminate;
    [ObservableProperty] private int _updateProgressValue;
    [ObservableProperty] private string _updateProgressText = "Prepare to update, please wait patiently...";
    // The window is directly new by the caller, there is no injection entry, and the configuration root is temporarily read (see task-context-removal.md Section 5)
    [ObservableProperty] private ScriptConfig _config = ConfigService.Config!.ScriptConfig;

    // Git credential related properties
    private const string GitCredentialAppName = "BetterGenshinImpact.GitCredentials";

    [ObservableProperty] private string _gitUsername = "";
    [ObservableProperty] private string _gitToken = "";

    // Update related properties online
    [ObservableProperty] private string _onlineDownloadUrl = "";

    // Get the current warehouse URL (for interface display)
    public string CurrentRepoUrl
    {
        get
        {
            if (SelectedRepoChannel == null)
            {
                return "";
            }
            return SelectedRepoChannel.Name == "Custom" ? Config.CustomRepoUrl : SelectedRepoChannel.Url;
        }
    }

    public ScriptRepoWindow()
    {
        InitializeRepoChannels();
        LoadCredentialsFromManager();
        InitializeComponent();
        DataContext = this;
        Config.PropertyChanged += OnConfigPropertyChanged;
        PropertyChanged += OnPropertyChanged;
        ScriptRepoUpdater.Instance.AutoUpdateStateChanged += OnAutoUpdateStateChanged;

        // Set the initial value of PasswordBox
        Loaded += (s, e) =>
        {
            GitTokenPasswordBox.Password = GitToken;
            SyncAutoUpdateState();
        };

        SourceInitialized += (s, e) =>
        {
            // Application system background
            WindowHelper.TryApplySystemBackdrop(this);

            // Set the read-only status of the warehouse address
            IsRepoUrlReadOnly = SelectedRepoChannel == null || SelectedRepoChannel.Name != "Custom";
        };
    }

    private void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        //OnSelectedRepoChannelChanged
        if (e.PropertyName == nameof(SelectedRepoChannel))
        {
            OnSelectedRepoChannelChanged();
        }
        // Listen for IsUpdating changes to adjust window height
        else if (e.PropertyName == nameof(IsUpdating))
        {
            OnIsUpdatingChanged();
        }
        // Monitor GitUsername and GitToken changes and save them to the credential manager
        else if (e.PropertyName == nameof(GitUsername) || e.PropertyName == nameof(GitToken))
        {
            SaveCredentialsToManager();
        }
    }

    /// <summary>
    /// Load Git credentials from Windows Credential Manager
    /// </summary>
    private void LoadCredentialsFromManager()
    {
        var credential = CredentialManagerHelper.ReadCredential(GitCredentialAppName);
        GitUsername = credential?.UserName ?? "";
        GitToken = credential?.Password ?? "";
    }

    /// <summary>
    /// Save Git credentials to Windows Credential Manager
    /// </summary>
    private void SaveCredentialsToManager()
    {
        CredentialManagerHelper.SaveCredential(
            GitCredentialAppName,
            GitUsername,
            GitToken,
            "Git credentials for BetterGenshinImpact script repository",
            CredentialPersistence.LocalMachine);
    }

    protected override void OnClosed(EventArgs e)
    {
        if (!_subscriptionsDisposed)
        {
            _subscriptionsDisposed = true;
            Config.PropertyChanged -= OnConfigPropertyChanged;
            PropertyChanged -= OnPropertyChanged;
            ScriptRepoUpdater.Instance.AutoUpdateStateChanged -= OnAutoUpdateStateChanged;
        }

        DataContext = null;
        base.OnClosed(e);
    }

    /// <summary>
    /// Automatically update status change callback in the background (may be triggered in non-UI thread)
    /// </summary>
    private void OnAutoUpdateStateChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(SyncAutoUpdateState);
    }

    /// <summary>
    /// Synchronize background automatic update status to Dialog's progress bar and button
    /// </summary>
    private void SyncAutoUpdateState()
    {
        if (ScriptRepoUpdater.Instance.IsAutoUpdating)
        {
            IsUpdating = true;
            IsProgressIndeterminate = true;
            UpdateProgressText = "The subscription script is being automatically updated in the background...";
            Toast.Information("The subscription script is being automatically updated in the background, please wait for completion.");
        }
        else
        {
            IsUpdating = false;
            IsProgressIndeterminate = false;
        }
    }

    private void OnConfigPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Monitor CustomRepoUrl changes and notify the interface to update the display
        if (e.PropertyName == nameof(ScriptConfig.CustomRepoUrl))
        {
            OnPropertyChanged(nameof(CurrentRepoUrl));
        }
        if (e.PropertyName == nameof(ScriptConfig.SelectedChannelName))
        {
            // The Pulonia admin window uses the same configuration, and external channel changes are synchronized back to the old window's selector.
            Dispatcher.BeginInvoke(() =>
            {
                if (_subscriptionsDisposed) return;
                SelectedRepoChannel = _repoChannels.FirstOrDefault(c => c.Name == Config.SelectedChannelName) ?? _repoChannels[0];
            });
        }
    }

    private void OnIsUpdatingChanged()
    {
        // When the IsUpdating status changes, force the window size to be recalculated
        Dispatcher.BeginInvoke(() =>
        {
            InvalidateMeasure();
            UpdateLayout();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void InitializeRepoChannels()
    {
        _repoChannels = new ObservableCollection<RepoChannel>(
            ScriptRepoUpdater.RepoChannels.Select(kv => new RepoChannel(kv.Key, kv.Value))
        );
        _repoChannels.Add(new RepoChannel("Custom", "https://example.com/custom-repo"));

        // Restore selection based on channel name saved in configuration
        if (string.IsNullOrEmpty(Config.SelectedChannelName))
        {
            // The first channel is selected by default
            SelectedRepoChannel = _repoChannels[0];
            Config.SelectedChannelName = SelectedRepoChannel.Name;
        }
        else
        {
            // Find the corresponding channel according to the saved channel name
            var savedChannel = _repoChannels.FirstOrDefault(c => c.Name == Config.SelectedChannelName);
            SelectedRepoChannel = savedChannel ?? _repoChannels[0];

            // If the saved channel cannot be found, update the configuration to the default channel
            if (savedChannel == null)
            {
                Config.SelectedChannelName = _repoChannels[0].Name;
            }
        }
    }

    private void OnSelectedRepoChannelChanged()
    {
        if (SelectedRepoChannel is null)
        {
            return;
        }

        // Save selected channel name
        Config.SelectedChannelName = SelectedRepoChannel.Name;

        // Update warehouse address read-only status
        IsRepoUrlReadOnly = SelectedRepoChannel.Name != "Custom";

        // Notification interface updates CurrentRepoUrl
        OnPropertyChanged(nameof(CurrentRepoUrl));
    }

    [RelayCommand]
    private async Task UpdateRepo()
    {
        if (SelectedRepoChannel is null)
        {
            Toast.Warning("Please select a script repository update channel.");
            return;
        }

        // Get the current warehouse URL
        string repoUrl = CurrentRepoUrl;

        // Verification URL
        if (string.IsNullOrWhiteSpace(repoUrl))
        {
            Toast.Warning("Please enter a custom warehouse URL.");
            return;
        }

        if (repoUrl == "https://example.com/custom-repo")
        {
            Toast.Warning("Please modify the default custom URL to a valid warehouse address.");
            return;
        }

        if (!Uri.TryCreate(repoUrl, UriKind.Absolute, out _))
        {
            Toast.Warning("Please enter a valid URL address.");
            return;
        }

        try
        {
            // Show update prompt
            Toast.Information("The script repository is being updated, please wait patiently...");

            // Set progress display
            IsUpdating = true;
            IsProgressIndeterminate = true;
            UpdateProgressValue = 0;
            UpdateProgressText = "Prepare to update, please wait patiently...";

            // Perform updates (Task.Run avoids SynchronizationContext from scheduling subsequent IO back to the UI thread)
            var (_, updated) = await Task.Run(() => ScriptRepoUpdater.Instance.UpdateCenterRepoByGit(repoUrl,
                (path, steps, totalSteps) =>
                {
                    // Switch to OK mode after receiving actual progress
                    IsProgressIndeterminate = false;
                    // Update progress display (WPF binding engine automatically dispatches cross-thread PropertyChanged to the UI thread)
                    double progressPercentage = totalSteps > 0 ? Math.Min(100, (double)steps / totalSteps * 100) : 0;
                    UpdateProgressValue = (int)progressPercentage;
                    UpdateProgressText = $"{path}";
                }));

            // Update result prompt
            if (updated)
            {
                Toast.Success("The script repository has been updated successfully with new content.");
            }
            else
            {
                Toast.Success("The script repository is up to date");
            }
        }
        catch (Exception ex)
        {
            await ThemedMessageBox.ErrorAsync($"If the update fails, try resetting the warehouse and updating again. Reason for failure: {ex.Message}");
        }
        finally
        {
            // Hide progress bar
            IsUpdating = false;
            IsProgressIndeterminate = false;
        }
    }

    [RelayCommand]
    private async Task OpenLocalScriptRepo()
    {
        // Check if the user needs to be prompted to update the warehouse
        var shouldContinue = await CheckAndPromptRepoUpdate();
        if (shouldContinue)
        {
            Config.ScriptRepoHintDotVisible = false;
            ScriptRepoUpdater.Instance.OpenLocalRepoInWebView();
            Close();
        }
    }

    /// <summary>
    /// Check the warehouse update time and prompt the user
    /// </summary>
    /// <returns>Whether to continue opening the warehouse (true: continue to open, false: cancel the operation) </returns>
    private async Task<bool> CheckAndPromptRepoUpdate()
    {
        TimeSpan timeSinceUpdate;
        try
        {
            // Check if the warehouse folder exists
            if (!Directory.Exists(ScriptRepoUpdater.CenterRepoPath))
            {
                return true;
            }

            // Find the repo.json file
            var repoJsonPath = Directory.GetFiles(ScriptRepoUpdater.CenterRepoPath, "repo.json", SearchOption.AllDirectories).FirstOrDefault();
            if (repoJsonPath == null || !File.Exists(repoJsonPath))
            {
                return true;
            }

            // Get the last modification time of the repo.json file
            var repoJsonFile = new FileInfo(repoJsonPath);
            DateTime lastUpdateTime = repoJsonFile.LastWriteTime;

            // Check if it's older than 30 days
            timeSinceUpdate = DateTime.Now - lastUpdateTime;
            if (timeSinceUpdate.TotalDays <= 30)
            {
                return true;
            }
        }
        catch
        {
            // When an exception occurs, continue to open the warehouse
            return true;
        }

        // Prompt user to update
        var dialog = new RepoUpdateDialog((int)timeSinceUpdate.TotalDays);
        var result = await dialog.ShowDialogAsync();

        if (result == Wpf.Ui.Controls.MessageBoxResult.Primary)
        {
            // User selects "Update Now"
            await UpdateRepo();
            return false;
        }
        else if (result == Wpf.Ui.Controls.MessageBoxResult.Secondary)
        {
            // User selects "Open directly"
            return true;
        }
        else
        {
            // User closes dialog (clicks X or presses ESC)
            return false;
        }
    }

    [RelayCommand]
    private async Task ResetRepo()
    {
        if (IsUpdating)
        {
            Toast.Warning("Please wait until the current update is completed before performing the reset operation.");
            return;
        }

        // Add confirmation dialog
        var result = await ThemedMessageBox.ShowAsync(
            "Are you sure you want to reset the script repository? You can use this function when it cannot be updated normally. Please update the script repository again after resetting.",
            "Confirm reset",
            MessageBoxButton.YesNo,
            ThemedMessageBox.MessageBoxIcon.Warning);

        if (result == MessageBoxResult.Yes)
        {
            try
            {
                await ScriptRepoUpdater.Instance.ResetCurrentRepoAsync();
                Toast.Success("The script repository has been reset, please update the script repository again.");
            }
            catch (Exception ex)
            {
                Toast.Error($"Reset failed: {ex.Message}");
            }
        }
    }

    /*
    [RelayCommand]
    private async Task DownloadOnlineRepo()
    {
        if (string.IsNullOrWhiteSpace(OnlineDownloadUrl))
        {
            Toast.Warning("Please enter a valid download address.");
            return;
        }

        if (IsUpdating)
        {
            Toast.Warning("Please wait until the current operation is completed before downloading.");
            return;
        }

        try
        {
            IsUpdating = true;
            UpdateProgressValue = 0;
            UpdateProgressText = "Downloading script repository...";

            using var httpClient = new HttpClient();
            httpClient.Timeout = TimeSpan.FromMinutes(10);

            // Download file
            var response = await httpClient.GetAsync(OnlineDownloadUrl);
            response.EnsureSuccessStatusCode();

            var tempZipPath = Path.Combine(Path.GetTempPath(), $"script_repo_{DateTime.Now:yyyyMMddHHmmss}.zip");
            await using (var fileStream = File.Create(tempZipPath))
            {
                await response.Content.CopyToAsync(fileStream);
            }

            UpdateProgressText = "Decompressing and importing...";
            UpdateProgressValue = 50;

            //Import the downloaded zip file
            await ImportZipFile(tempZipPath);

            // Clean up temporary files
            if (File.Exists(tempZipPath))
            {
                File.Delete(tempZipPath);
            }

            Toast.Success("Online script warehouse download and import successful!");
        }
        catch (Exception ex)
        {
            Toast.Error($"Download failed: {ex.Message}");
        }
        finally
        {
            IsUpdating = false;
        }
    }*/

    [RelayCommand]
    private async Task ImportLocalScriptsRepoZip()
    {
        if (IsUpdating)
        {
            Toast.Warning("Please wait until the current operation is completed before importing.");
            return;
        }

        try
        {
            var openFileDialog = new OpenFileDialog
            {
                Title = "Select script warehouse compressed package",
                Filter = "Compressed package file (*.zip)|*.zip",
                Multiselect = false
            };

            if (openFileDialog.ShowDialog() == true)
            {
                IsUpdating = true;
                IsProgressIndeterminate = false; // Import has actual percentage progress
                UpdateProgressValue = 0;
                UpdateProgressText = "Importing script repository, please wait patiently...";

                await ScriptRepoUpdater.Instance.ImportLocalRepoZip(openFileDialog.FileName, (progress, text) =>
                {
                    Dispatcher.Invoke(() =>
                    {
                        UpdateProgressValue = progress;
                        UpdateProgressText = text;
                    });
                });

                Toast.Success("The script warehouse was imported successfully!");
            }
        }
        catch (Exception ex)
        {
            Toast.Error($"Import failed: {ex.Message}");
        }
        finally
        {
            IsUpdating = false;
        }
    }

    [RelayCommand]
    private async Task UpdateSubscribedScripts()
    {
        if (IsUpdating)
        {
            Toast.Warning("Please wait until the current operation is completed before updating.");
            return;
        }

        try
        {
            IsUpdating = true;
            IsProgressIndeterminate = true;
            UpdateProgressValue = 0;
            UpdateProgressText = "Updating subscription script...";

            // Task.Run avoids SynchronizationContext from scheduling checkout/IO back to the UI thread
            await Task.Run(() => ScriptRepoUpdater.Instance.ManualUpdateSubscribedScripts());
        }
        catch (Exception ex)
        {
            Toast.Error($"Update subscription script failed: {ex.Message}");
        }
        finally
        {
            IsUpdating = false;
            IsProgressIndeterminate = false;
        }
    }

    /// <summary>
    /// Handle hyperlink click events
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Hyperlink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = e.Uri.AbsoluteUri,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            ThemedMessageBox.Warning($"Unable to open link: {ex.Message}", "mistake");
        }
        e.Handled = true;
    }

    /// <summary>
    /// Handle the password change event of PasswordBox
    /// </summary>
    private void PasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.PasswordBox passwordBox)
        {
            // Update GitToken properties, triggering automatic saving to Credential Manager
            GitToken = passwordBox.Password;
        }
    }
}
