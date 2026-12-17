using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Script;
using BetterGenshinImpact.Core.Script.Repositories;
using BetterGenshinImpact.Pulonia.Executors;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.Windows.Pulonia;

/// <summary>
/// The task creates a pop-up view model, displays resource selection and parameter forms based on capability definitions, and generates node data in one go after confirmation.
/// </summary>
public partial class PuloniaTaskCreationDialogViewModel : ViewModel
{
    /// <summary>
    /// The specific task type of this creation entry request; independent tasks use PuloniaSoloTaskCreationDialog and do not go through this pop-up window.
    /// </summary>
    private readonly string _creationTaskType;

    /// <summary>
    /// Create a lightweight resource index used by the pop-up window according to the current task type.
    /// </summary>
    private readonly PuloniaTaskResourceCatalog _resourceCatalog;

    /// <summary>
    /// Services that verify parameters, fix resource versions, and build task trees; pop-up windows are only responsible for collecting input.
    /// </summary>
    private readonly PuloniaTaskCreationService _creationService;

    /// <summary>
    /// An index of local resources that has not yet been filtered.
    /// </summary>
    private IReadOnlyList<PuloniaTaskResourceDescriptor> _allResources = [];

    /// <summary>
    /// Prevents an earlier asynchronous preview from overwriting resources later selected by the user.
    /// </summary>
    private int _previewGeneration;

    /// <summary>
    /// Cancel the preview that has lost its selection and release the source read lock in time to avoid queuing during continuous switching.
    /// </summary>
    private CancellationTokenSource? _previewCancellationTokenSource;

    /// <summary>
    /// Cancel old resource searches that have not yet been performed to avoid repeated refreshes of large indexes on continuous input.
    /// </summary>
    private CancellationTokenSource? _filterCancellationTokenSource;

    /// <summary>
    /// Prevent recommended names from being misjudged as user-defined when setting them.
    /// </summary>
    private bool _isSettingSuggestedName;

    /// <summary>
    /// Whether the user has actively modified the task name.
    /// </summary>
    private bool _isTaskNameCustomized;

    /// <summary>
    /// Whether the settings file declared by the current JS project fails to parse; upon failure, tasks lacking settings cannot be silently created.
    /// </summary>
    private bool _javaScriptSettingsLoadFailed;

    /// <summary>
    /// There is usually only one capability definition that is consistent with the type of entry task created this time.
    /// </summary>
    public IReadOnlyList<PuloniaTaskDefinition> AvailableDefinitions { get; }

    /// <summary>
    /// Reference and expansion methods supported by directory resources.
    /// </summary>
    public IReadOnlyList<PuloniaDirectoryImportModeOption> DirectoryImportModes { get; } =
    [
        new(PuloniaTaskDirectoryImportMode.Reference, "Reference list (recommended)", "Fixed directory versions are saved and the resource list is expanded during run preparation; the plan tree is kept simple."),
        new(PuloniaTaskDirectoryImportMode.Structured, "Expand as task and keep directory", "Write the current file list into a task tree that can be edited item by item, and retain the subdirectory structure."),
        new(PuloniaTaskDirectoryImportMode.Flat, "Expand into flat tasks", "Writes the current file list into a group, without preserving subdirectory hierarchy.")
    ];

    /// <summary>
    /// Parameter editing field for the current capability.
    /// </summary>
    public ObservableCollection<PuloniaTaskParameterFieldViewModel> ParameterFields { get; } = [];

    /// <summary>
    /// Select the route of the map tracking resource CD recognition results: the file displays the refresh rules, the directory displays the number of recognized and unrecognized; other types are empty.
    /// If you do not fill in the route CD when adding, the rules will be inherited from the group you are in. Modify them in the sharing settings after adding.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCooldownHint))]
    private string? _cooldownHint;

    /// <summary>Whether to display the route CD recognition results. </summary>
    public bool HasCooldownHint => !string.IsNullOrEmpty(CooldownHint);

    /// <summary>
    /// Custom setting fields parsed from manifest.settings_ui by the current JS project.
    /// </summary>
    public ObservableCollection<PuloniaJsScriptSettingFieldViewModel> JavaScriptSettingFields { get; } = [];

    /// <summary>
    /// The creation result after user confirmation; empty when canceled or verification fails.
    /// </summary>
    public PuloniaTaskCreationResult? Result { get; private set; }

    /// <summary>
    /// Requests the host window to be closed by confirming or canceling the result.
    /// </summary>
    public event EventHandler<bool>? RequestClose;

    /// <summary>
    /// Pop-up window title.
    /// </summary>
    public string WindowTitle => _creationTaskType switch
    {
        "pathing" => "Add Map Tracking Task",
        "javascript" => "Add JS script task",
        "keymouse" => "Add recording and playback tasks",
        "shell" => "Add shell task",
        "csharp" => "Add an in-process C# task",
        _ => "Add task"
    };

    /// <summary>
    /// Whether the current capability must select local resources.
    /// </summary>
    public bool RequiresResource => SelectedDefinition?.TaskType is "pathing" or "javascript" or "keymouse";

    /// <summary>
    /// Whether the current capability declares editable parameters.
    /// </summary>
    public bool HasParameters => ParameterFields.Count > 0 || JavaScriptSettingFields.Count > 0;

    /// <summary>
    /// Whether the current ability uses the map tracking tree resource selector.
    /// </summary>
    public bool IsPathingResourceSelector => SelectedDefinition?.TaskType == "pathing";

    /// <summary>
    /// Whether the current capability is a JS script.
    /// </summary>
    public bool IsJavaScriptTask => SelectedDefinition?.TaskType == "javascript";

    /// <summary>
    /// Whether the current JS project declares displayable custom settings.
    /// </summary>
    public bool HasJavaScriptSettings => JavaScriptSettingFields.Count > 0;

    /// <summary>
    /// Whether the new pop-up window of the mission plan displays the capability parameters: after the map tracking and JS running settings are added, they can be modified in "Edit Configuration";
    /// There is currently no other visual entrance to the "Press Recording Delay Playback" for recording and playback, and it is still being set when it is added. The new one-stop pop-up window does not use this attribute and displays all fields as usual.
    /// </summary>
    public bool ShowCreationParameters => SelectedDefinition?.TaskType == "keymouse";

    /// <summary>
    /// The run setting prompt of the new pop-up window of the task plan: explains where the run settings of map tracking and JS go, and the JS custom settings will be filled in the pop-up window after adding.
    /// There are no settings that need to be explained for recording and playback, and an empty string is returned.
    /// </summary>
    public string RunSettingsHint => SelectedDefinition?.TaskType switch
    {
        "pathing" => "Shared settings such as team, pickup, battle and route CD inherit the settings of the group or plan, and can be modified individually in 'Edit Configuration → Shared Settings' after being added.",
        "javascript" => (HasJavaScriptSettings
                            ? "This script provides customized settings. After clicking 'Add Task', the settings window will pop up."
                            : JavaScriptSettingsMessage)
                        + "\nShared settings such as team, pickup and battle inherit the settings of the group or plan. After adding, they can be modified individually in 'Edit Configuration → Shared Settings'.",
        _ => string.Empty
    };

    /// <summary>
    /// The title of the current resource details area; JS details only display README.md.
    /// </summary>
    public string ResourcePreviewTitle => IsJavaScriptTask ? "README.md" : "Resource details";

    /// <summary>
    /// Whether the current resource can display README.md using native Markdown controls.
    /// </summary>
    public bool ShowMarkdownPreview => IsJavaScriptTask && !string.IsNullOrWhiteSpace(ReadmeFilePath);

    /// <summary>
    /// Whether the current resource uses plain text details or an empty README state.
    /// </summary>
    public bool ShowTextResourcePreview => !ShowMarkdownPreview;

    /// <summary>
    /// Whether the resource index or currently selected resource details are still loading.
    /// </summary>
    public bool IsLoading => !IsRepositoryManagerOpen && (IsBusy || IsResourceDetailsLoading);

    /// <summary>
    /// Description of current capabilities.
    /// </summary>
    public string DefinitionDescription => SelectedDefinition?.Description ?? string.Empty;

    /// <summary>
    /// Resource search box prompt text.
    /// </summary>
    public string ResourceSearchPlaceholder => SelectedDefinition?.TaskType switch
    {
        "pathing" => "Search route name or relative path",
        "javascript" => "Search script name or directory",
        "keymouse" => "Search for recording name or relative path",
        _ => "Search resources"
    };

    /// <summary>
    /// Whether the current selection is a route or recording directory that supports batch import.
    /// </summary>
    public bool IsDirectoryImport => PuloniaTaskCreationService.IsDirectoryImport(SelectedDefinition?.TaskType, SelectedResource);

    /// <summary>
    /// Description of how to add the current directory.
    /// </summary>
    public string DirectoryImportModeDescription => SelectedDirectoryImportMode?.Description ?? string.Empty;

    /// <summary>
    /// The currently selected capability definition.
    /// </summary>
    [ObservableProperty]
    private PuloniaTaskDefinition? _selectedDefinition;

    /// <summary>
    /// The task name confirmed by the user.
    /// </summary>
    [ObservableProperty]
    private string _taskName = string.Empty;

    /// <summary>
    /// Resource search keywords.
    /// </summary>
    [ObservableProperty]
    private string _searchText = string.Empty;

    /// <summary>
    /// List of resources displayed after filtering.
    /// </summary>
    [ObservableProperty]
    private ObservableCollection<PuloniaTaskResourceDescriptor> _filteredResources = [];

    /// <summary>
    /// Filtered display of the map trace directory tree.
    /// </summary>
    [ObservableProperty]
    private ObservableCollection<PuloniaTaskResourceTreeNodeViewModel> _filteredResourceTree = [];

    /// <summary>
    /// The map tracks the currently selected node in the directory tree.
    /// </summary>
    [ObservableProperty]
    private PuloniaTaskResourceTreeNodeViewModel? _selectedResourceTreeNode;

    /// <summary>
    /// The currently selected resource.
    /// </summary>
    [ObservableProperty]
    private PuloniaTaskResourceDescriptor? _selectedResource;

    /// <summary>
    /// On-demand preview of current resources.
    /// </summary>
    [ObservableProperty]
    private string _resourcePreview = "Please select a resource to view details.";

    /// <summary>
    /// The full path to README.md of the current JS project.
    /// </summary>
    [ObservableProperty]
    private string? _readmeFilePath;

    /// <summary>
    /// The currently displayed resource preview; the warehouse JS preview holds a one-time preview directory, which is released when switching or closing.
    /// </summary>
    private PuloniaTaskResourcePreview? _currentPreview;

    /// <summary>
    /// Loading or empty status description of the current JS project customization settings.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RunSettingsHint))]
    private string _javaScriptSettingsMessage = "Please select a JS project.";

    /// <summary>
    /// The loading or verification status at the bottom of the pop-up window.
    /// </summary>
    [ObservableProperty]
    private string _statusMessage = string.Empty;

    /// <summary>
    /// Whether lightweight resource indexing is being established in the background.
    /// </summary>
    [ObservableProperty]
    private bool _isBusy;

    /// <summary>
    /// Whether the current resource's README, manifest, and script settings definitions are being read.
    /// </summary>
    [ObservableProperty]
    private bool _isResourceDetailsLoading;

    /// <summary>
    /// The currently selected directory addition method.
    /// </summary>
    [ObservableProperty]
    private PuloniaDirectoryImportModeOption? _selectedDirectoryImportMode;

    /// <summary>
    /// Whether to include all subdirectories when adding directories in batches.
    /// </summary>
    [ObservableProperty]
    private bool _includeSubdirectories = true;

    /// <summary>
    /// Create a view model using the currently registered capabilities to create a task.
    /// </summary>
    public PuloniaTaskCreationDialogViewModel(IReadOnlyList<PuloniaTaskDefinition> definitions,
        PuloniaTaskResourceCatalog resourceCatalog, string creationTaskType)
    {
        _creationTaskType = creationTaskType;
        _resourceCatalog = resourceCatalog;
        _creationService = new PuloniaTaskCreationService(resourceCatalog);
        // The menu directly passes in the specific task type, and here we only match it exactly by type.
        AvailableDefinitions = definitions
            .Where(definition => definition.TaskType == creationTaskType)
            .ToList();
        if (AvailableDefinitions.Count == 0)
            throw new InvalidOperationException($"Pulonia task type {creationTaskType} is not registered.");

        SelectedDirectoryImportMode = DirectoryImportModes[0];
        SelectedDefinition = AvailableDefinitions[0];
    }

    /// <summary>
    /// After the pop-up window is displayed, a lightweight resource index of the current type is established in the background.
    /// </summary>
    public async Task InitializeAsync(bool forceRefresh = false)
    {
        if (!RequiresResource || SelectedDefinition is null || IsBusy || _isClosed)
            return;
        var definition = SelectedDefinition;
        var cancellationTokenSource = new CancellationTokenSource();
        _resourceLoadCancellationTokenSource = cancellationTokenSource;
        var ct = cancellationTokenSource.Token;
        IsBusy = true;
        StatusMessage = "Reading the pulled resource list...";
        try
        {
            if (SupportsRepositories)
            {
                await ReloadRepositoriesAsync(ct);
                if (SelectedRepository is null)
                {
                    ClearResourceSelection();
                    StatusMessage = "No warehouse has been added yet. Please add a remote warehouse or a pulled local warehouse.";
                    return;
                }
                await _resourceCatalog.Repositories.SelectRepositoryAsync(definition.TaskType, SelectedRepository.Id, ct);
                if (SelectedRepository.IsRemote && !Directory.Exists(SelectedRepository.Directory))
                {
                    ClearResourceSelection();
                    StatusMessage = "The selected warehouse has not been downloaded yet, please open warehouse management to download.";
                    return;
                }
            }
            var repositoryId = SupportsRepositories ? SelectedRepository?.Id : null;
            var index = await _resourceCatalog.GetIndexAsync(definition, forceRefresh, ct, repositoryId);
            ct.ThrowIfCancellationRequested();
            _allResources = index.Resources;
            ApplyResourceFilter();
            StatusMessage = index.IsTruncated
                ? $"Resource exceeds security scan limit, only indexed {_allResources.Count} items are shown."
                : $"Found {_allResources.Count} available resources.";
            if (index.SkippedDirectoryCount > 0)
                StatusMessage += $"{index.SkippedDirectoryCount} inaccessible directories skipped.";
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Cancel the index request after closing the pop-up window, and do not write back the resource status of the closed page.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException
                                   or Newtonsoft.Json.JsonException or LibGit2Sharp.LibGit2SharpException)
        {
            _allResources = [];
            ApplyResourceFilter();
            StatusMessage = "Failed to read resource:" + ex.Message;
        }
        finally
        {
            if (ReferenceEquals(_resourceLoadCancellationTokenSource, cancellationTokenSource))
                _resourceLoadCancellationTokenSource = null;
            cancellationTokenSource.Dispose();
            IsBusy = false;
        }
    }

    /// <summary>
    /// Discard the current type of interface filter results and explicitly refresh the shared resource index.
    /// </summary>
    [RelayCommand]
    private async Task RefreshResourcesAsync()
    {
        await InitializeAsync(forceRefresh: true);
    }

    /// <summary>
    /// Open an existing script repository for more resources and refresh the current type list after the repository is closed.
    /// </summary>
    [RelayCommand]
    private async Task OpenResourceRepositoryAsync()
    {
        if (SupportsRepositories) await OpenRepositoryManagerAsync();
        else
        {
            ScriptRepoUpdater.Instance.OpenScriptRepoWindow();
            await InitializeAsync(forceRefresh: true);
        }
    }

    /// <summary>
    /// Rebuild Schema form and update recommended names after capability selection changes.
    /// </summary>
    partial void OnSelectedDefinitionChanged(PuloniaTaskDefinition? value)
    {
        ParameterFields.Clear();
        JavaScriptSettingFields.Clear();
        ReleasePreview();
        if (value is not null)
        {
            var properties = value.ParameterSchema["properties"] as JObject ?? new JObject();
            var required = new HashSet<string>(
                (value.ParameterSchema["required"] as JArray ?? new JArray()).Values<string>()
                .Where(name => name is not null).Cast<string>(), StringComparer.Ordinal);
            var sharedRoots = value.SettingBindings.Values.Select(path => path.Split('.')[0]).ToHashSet(StringComparer.Ordinal);
            foreach (var property in properties.Properties())
            {
                if (property.Value is not JObject fieldSchema)
                    continue;
                if (value.TaskType == "pathing" && property.Name == PuloniaRouteCooldown.ParameterName)
                    continue;
                // The settings object of JS is generated by the selected project's own settings_ui form, and does not display the general JSON edit box.
                if (value.TaskType == "javascript" && property.Name == "settings")
                    continue;
                // Parameters overwritten by shared settings default to the inherited value at the insertion position, and can be modified in shared settings after creation;
                // Only keep a few common items, fill them in and write them as the shared settings of the new task itself.
                if (sharedRoots.Contains(property.Name)
                    && property.Name is not ("party_name" or "skip_party_switch" or "auto_pick_enabled" or "auto_skip_enabled" or "with_delay"))
                    continue;
                var defaultProperty = value.DefaultParameters.Property(property.Name);
                ParameterFields.Add(new PuloniaTaskParameterFieldViewModel(property.Name,
                    property.Name is "strategy_name" or "combat_strategy_path" or "resin_usage"
                        ? BetterGenshinImpact.ViewModel.Pages.Pulonia.PuloniaOneDragonSettingChoices.Decorate(property.Name, fieldSchema, defaultProperty?.Value, value.TaskType)
                        : fieldSchema,
                    defaultProperty?.Value, defaultProperty is not null, required.Contains(property.Name)));
            }
            SetSuggestedName(value.DisplayName);
        }
        OnPropertyChanged(nameof(RequiresResource));
        OnPropertyChanged(nameof(SupportsRepositories));
        NotifyRepositoryCommands();
        OnPropertyChanged(nameof(HasParameters));
        OnPropertyChanged(nameof(IsPathingResourceSelector));
        OnPropertyChanged(nameof(IsJavaScriptTask));
        OnPropertyChanged(nameof(HasJavaScriptSettings));
        OnPropertyChanged(nameof(ShowCreationParameters));
        OnPropertyChanged(nameof(RunSettingsHint));
        OnPropertyChanged(nameof(ResourcePreviewTitle));
        OnPropertyChanged(nameof(ShowMarkdownPreview));
        OnPropertyChanged(nameof(ShowTextResourcePreview));
        OnPropertyChanged(nameof(DefinitionDescription));
        OnPropertyChanged(nameof(ResourceSearchPlaceholder));
    }

    /// <summary>
    /// Record the user's active modification of the recommended name.
    /// </summary>
    partial void OnTaskNameChanged(string value)
    {
        if (!_isSettingSuggestedName)
            _isTaskNameCustomized = true;
    }

    /// <summary>
    /// After the search text changes, only the cache index is filtered and the disk is not rescanned.
    /// </summary>
    partial void OnSearchTextChanged(string value)
    {
        _filterCancellationTokenSource?.Cancel();
        var cancellationTokenSource = new CancellationTokenSource();
        _filterCancellationTokenSource = cancellationTokenSource;
        _ = ApplyResourceFilterDebouncedAsync(cancellationTokenSource);
    }

    /// <summary>
    /// The item details are loaded asynchronously after the resource selection changes, and the resource name is used when the name is not customized.
    /// </summary>
    partial void OnSelectedResourceChanged(PuloniaTaskResourceDescriptor? value)
    {
        CooldownHint = DescribeCooldownRule(value);
        OnPropertyChanged(nameof(IsDirectoryImport));
        var generation = ++_previewGeneration;
        _previewCancellationTokenSource?.Cancel();
        ReleasePreview();
        JavaScriptSettingFields.Clear();
        _javaScriptSettingsLoadFailed = false;
        JavaScriptSettingsMessage = IsJavaScriptTask ? "Reading script settings..." : string.Empty;
        OnPropertyChanged(nameof(HasParameters));
        OnPropertyChanged(nameof(HasJavaScriptSettings));
        OnPropertyChanged(nameof(RunSettingsHint));
        if (value is null)
        {
            IsResourceDetailsLoading = false;
            ResourcePreview = _allResources.Count == 0 ? "There are no assets to preview." : "Please select a resource to view details.";
            if (IsJavaScriptTask)
                JavaScriptSettingsMessage = "Please select a JS project.";
            return;
        }

        SetSuggestedName(value.DisplayName);
        var cancellationTokenSource = new CancellationTokenSource();
        _previewCancellationTokenSource = cancellationTokenSource;
        _ = LoadResourcePreviewAsync(value, generation, cancellationTokenSource);
    }

    /// <summary>
    /// Automatically identify the refresh rules of selected map tracking resources by directory, and only read the path in the index, not the route text.
    /// </summary>
    /// <param name="resource">The selected resource. </param>
    /// <returns>Identification description; empty when it is not a map tracking resource. </returns>
    private string? DescribeCooldownRule(PuloniaTaskResourceDescriptor? resource)
    {
        if (resource is null || SelectedDefinition?.TaskType != "pathing")
            return null;
        try
        {
            return DescribeCooldownRuleCore(resource);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            // When the path cannot be normalized, the recognition result will not be displayed and the addition will not be affected.
            return null;
        }
    }

    /// <summary>Generate identification instructions by file or directory. </summary>
    private string? DescribeCooldownRuleCore(PuloniaTaskResourceDescriptor resource)
    {
        if (!resource.IsDirectory)
        {
            var policy = PuloniaRouteCooldown.Resolve(resource.FullPath, resource.Resource, new JObject());
            return policy.Source == PuloniaRouteRefreshRuleSource.Unmatched
                ? "Route CD: The refresh rule is not recognized and will not be skipped after success; after adding, you can select a custom cycle in 'Sharing Settings → Route CD'."
                : $"Route CD: {policy.MaterialName} · {policy.Description}";
        }
        // Directory: The route files in the directory in the statistical index are automatically recognized according to the results
        var prefix = resource.RelativePath.TrimEnd('/', '\\') + "/";
        var files = _allResources.Where(item => !item.IsDirectory
            && item.RelativePath.Replace('\\', '/').StartsWith(prefix.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase)).ToArray();
        if (files.Length == 0)
            return null;
        var policies = files.Select(item => PuloniaRouteCooldown.Resolve(item.FullPath, item.Resource, new JObject())).ToArray();
        var unmatched = policies.Count(policy => policy.Source == PuloniaRouteRefreshRuleSource.Unmatched);
        var groups = policies.Where(policy => policy.MaterialName is not null).GroupBy(policy => policy.MaterialName!)
            .OrderByDescending(group => group.Count()).ToArray();
        var recognized = string.Join("、", groups.Take(4).Select(group => $"{group.Key} {group.Count()}")) + (groups.Length > 4 ? "wait" : "");
        return $"Route CD: {files.Length} route files, {files.Length - unmatched} identified"
               + (recognized.Length > 0 ? $"（{recognized}）" : string.Empty)
               + (unmatched > 0 ? $", {unmatched} unrecognized refresh rules (will not be skipped after success)" : string.Empty) + "。";
    }

    /// <summary>
    /// After selecting changes in the tree, the current resource is synchronized, and subsequent preview and creation logic still only processes the unified resource description.
    /// </summary>
    partial void OnSelectedResourceTreeNodeChanged(PuloniaTaskResourceTreeNodeViewModel? value)
    {
        if (IsPathingResourceSelector)
            SelectedResource = value?.Resource;
    }

    /// <summary>
    /// Refresh the unified loading status after the resource index loading status changes.
    /// </summary>
    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(IsLoading));
        NotifyRepositoryCommands();
    }

    /// <summary>
    /// Refresh the unified loading status after the resource details loading status changes.
    /// </summary>
    partial void OnIsResourceDetailsLoadingChanged(bool value) => OnPropertyChanged(nameof(IsLoading));

    /// <summary>
    /// First clear the README path to stop the Markdown control from reading, then release the current preview and delete its one-time preview directory.
    /// </summary>
    private void ReleasePreview()
    {
        ReadmeFilePath = null;
        _currentPreview?.Dispose();
        _currentPreview = null;
    }

    /// <summary>
    /// Switch between native Markdown preview and normal text empty state after README file changes.
    /// </summary>
    partial void OnReadmeFilePathChanged(string? value)
    {
        OnPropertyChanged(nameof(ShowMarkdownPreview));
        OnPropertyChanged(nameof(ShowTextResourcePreview));
    }

    /// <summary>
    /// Update the description text after the directory adding method changes.
    /// </summary>
    partial void OnSelectedDirectoryImportModeChanged(PuloniaDirectoryImportModeOption? value)
        => OnPropertyChanged(nameof(DirectoryImportModeDescription));

    /// <summary>
    /// After confirming that the name, resources and parameters are all valid, a one-time result is generated and the pop-up window is closed.
    /// </summary>
    [RelayCommand]
    private async Task ConfirmAsync()
    {
        Result = null;
        if (IsRepositoryManagerOpen)
        {
            StatusMessage = "Please close the warehouse management window first.";
            return;
        }
        if (IsLoading)
        {
            StatusMessage = "Resources are still loading, please wait.";
            return;
        }
        if (SelectedDefinition is null)
        {
            StatusMessage = "Please select a task type.";
            return;
        }
        var name = TaskName.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            StatusMessage = "Task name cannot be empty.";
            return;
        }
        if (RequiresResource && SelectedResource is null)
        {
            StatusMessage = "Please select the resource to execute first.";
            return;
        }
        if (SelectedDefinition.TaskType == "javascript" && _javaScriptSettingsLoadFailed)
        {
            StatusMessage = "The script settings file parsing failed. Please repair the script configuration or choose another script.";
            return;
        }
        // The warehouse resources have not yet been extracted to the local directory, and the fixed version is read and extracted to verify the existence; traditional resources still check the disk.
        if (SelectedResource is { Resource: null } resource
            && resource.IsDirectory != Directory.Exists(resource.FullPath))
        {
            StatusMessage = "The selected resource no longer exists, please refresh and select again.";
            return;
        }
        if (SelectedResource is { Resource: null, IsDirectory: false } fileResource && !File.Exists(fileResource.FullPath))
        {
            StatusMessage = "The selected resource no longer exists, please refresh and select again.";
            return;
        }

        try
        {
            // Nodes only save fields that have changed relative to capability default values, and the source preview can still differentiate between default values ​​and explicit settings.
            var overrides = new JObject();
            foreach (var field in ParameterFields)
            {
                var value = field.BuildValue();
                if (field.ShouldPersist(value))
                    overrides[field.Name] = value;
            }
            if (SelectedDefinition.TaskType == "javascript")
            {
                var scriptSettings = BuildJavaScriptSettings();
                if (scriptSettings.Count > 0)
                    overrides["settings"] = scriptSettings;
            }

            // Parameter merging and verification, resource version fixing and task tree establishment are completed by the service; the service first verifies the parameters and will not read the resources if it fails.
            IsBusy = true;
            StatusMessage = RequiresResource ? "Fixing resource version..." : "Creating task...";
            var task = await _creationService.BuildAsync(new PuloniaTaskCreationRequest
                {
                    Name = name,
                    Definition = SelectedDefinition,
                    Resource = SelectedResource,
                    Overrides = overrides,
                    DirectoryImportMode = SelectedDirectoryImportMode?.Mode ?? PuloniaTaskDirectoryImportMode.Reference,
                    IncludeSubdirectories = IncludeSubdirectories
                },
                (current, total) => StatusMessage = $"Pinning resource version ({current}/{total}）…");
            if (_isClosed) return;
            // The setting definition is just a memory object and does not rely on the preview directory released with the pop-up window; the task plan pops up the script setting window after adding it accordingly.
            var isJavaScript = SelectedDefinition.TaskType == "javascript";
            Result = new PuloniaTaskCreationResult(task, isJavaScript ? _currentPreview?.JavaScriptSettingItems : null,
                isJavaScript && _currentPreview?.HasSettingsHtml == true);
            StatusMessage = string.Empty;
            IsBusy = false;
            RequestClose?.Invoke(this, true);
        }
        catch (Exception ex) when (ex is FormatException or PuloniaTaskValidationException or IOException
                                   or UnauthorizedAccessException or InvalidOperationException or ArgumentException
                                   or LibGit2Sharp.LibGit2SharpException or System.Text.Json.JsonException or Newtonsoft.Json.JsonException)
        {
            StatusMessage = ex.Message;
            IsBusy = false;
        }
    }

    /// <summary>
    /// Cancel the creation without any changes to the task tree.
    /// </summary>
    [RelayCommand]
    private void Cancel()
    {
        // After closing the pop-up window, it will no longer continue to read, refresh the preview, or perform unfinished searches.
        Close();
        RequestClose?.Invoke(this, false);
    }

    /// <summary>
    /// Use the recommended name, but do not overwrite a custom name the user has already entered.
    /// </summary>
    private void SetSuggestedName(string suggestedName)
    {
        if (_isTaskNameCustomized || string.IsNullOrWhiteSpace(suggestedName))
            return;
        _isSettingSuggestedName = true;
        try
        {
            TaskName = suggestedName;
        }
        finally
        {
            _isSettingSuggestedName = false;
        }
    }

    /// <summary>
    /// Case-insensitive name and path filtering is done using cached indexes.
    /// </summary>
    private void ApplyResourceFilter()
    {
        var keyword = SearchText.Trim();
        if (IsPathingResourceSelector)
        {
            var selectedRelativePath = SelectedResource?.RelativePath;
            FilteredResources = [];
            FilteredResourceTree = BuildPathingResourceTree(keyword);
            var selectedNode = FindTreeNode(FilteredResourceTree, selectedRelativePath);
            SelectedResourceTreeNode = selectedNode;
            if (selectedNode is null)
                SelectedResource = null;
            return;
        }

        SelectedResourceTreeNode = null;
        FilteredResourceTree = [];
        var matches = string.IsNullOrWhiteSpace(keyword)
            ? _allResources
            : _allResources.Where(resource => resource.SearchText.Contains(keyword,
                StringComparison.OrdinalIgnoreCase)).ToList();
        FilteredResources = new ObservableCollection<PuloniaTaskResourceDescriptor>(matches);
        SelectedResource = FilteredResources.FirstOrDefault();
    }

    /// <summary>
    /// Resource search input is briefly paused before filtering the cache, and stale queries are discarded.
    /// </summary>
    private async Task ApplyResourceFilterDebouncedAsync(CancellationTokenSource cancellationTokenSource)
    {
        try
        {
            await Task.Delay(180, cancellationTokenSource.Token);
            ApplyResourceFilter();
        }
        catch (OperationCanceledException)
        {
            // Continuous input actively replaces old queries, which is the expected control flow.
        }
        finally
        {
            if (ReferenceEquals(_filterCancellationTokenSource, cancellationTokenSource))
                _filterCancellationTokenSource = null;
            cancellationTokenSource.Dispose();
        }
    }

    /// <summary>
    /// Loads lightweight details of the current selection; JS only reads the manifest, settings definition, and README path.
    /// </summary>
    private async Task LoadResourcePreviewAsync(PuloniaTaskResourceDescriptor resource, int generation,
        CancellationTokenSource cancellationTokenSource)
    {
        IsResourceDetailsLoading = true;
        ResourcePreview = "Reading resource details...";
        var taskType = SelectedDefinition?.TaskType;
        try
        {
            var preview = await PuloniaTaskResourcePreviewLoader.LoadAsync(resource, taskType,
                cancellationTokenSource.Token, _resourceCatalog.Repositories);
            if (generation != _previewGeneration)
            {
                // The pop-up window has been switched or closed, this preview will not be displayed, and its preview directory will be deleted immediately.
                preview.Dispose();
                return;
            }
            ReleasePreview();
            _currentPreview = preview;
            ResourcePreview = preview.Text;
            ReadmeFilePath = preview.MarkdownFilePath;
            // When the HTML settings page is declared, the basic form is not displayed. Click "Add Task" to open the settings page.
            if (!preview.HasSettingsHtml)
            {
                foreach (var item in preview.JavaScriptSettingItems)
                    JavaScriptSettingFields.Add(new PuloniaJsScriptSettingFieldViewModel(item));
            }
            JavaScriptSettingsMessage = preview.JavaScriptSettingsError
                                        ?? (preview.HasSettingsHtml
                                            ? "This script provides a settings page that opens after clicking 'Add Task'."
                                            : JavaScriptSettingFields.Count == 0
                                                ? "This script provides no custom settings."
                                                : string.Empty);
            _javaScriptSettingsLoadFailed = !string.IsNullOrWhiteSpace(preview.JavaScriptSettingsError);
            OnPropertyChanged(nameof(HasParameters));
            OnPropertyChanged(nameof(HasJavaScriptSettings));
            OnPropertyChanged(nameof(RunSettingsHint));
            if (!string.IsNullOrWhiteSpace(preview.SuggestedName))
                SetSuggestedName(preview.SuggestedName);
        }
        catch (OperationCanceledException) when (cancellationTokenSource.IsCancellationRequested)
        {
            // Switching the selection or closing the pop-up window is an expected cancellation and does not display resource reading failure.
        }
        catch (Exception ex)
        {
            if (generation == _previewGeneration)
            {
                ResourcePreview = "Unable to read resource details:" + ex.Message;
                JavaScriptSettingsMessage = IsJavaScriptTask ? "Unable to read script settings." : string.Empty;
                _javaScriptSettingsLoadFailed = IsJavaScriptTask;
            }
        }
        finally
        {
            if (generation == _previewGeneration)
                IsResourceDetailsLoading = false;
            if (ReferenceEquals(_previewCancellationTokenSource, cancellationTokenSource))
                _previewCancellationTokenSource = null;
            cancellationTokenSource.Dispose();
        }
    }

    /// <summary>
    /// Summarize script-specific forms into settings JSON objects read by the executor.
    /// </summary>
    private JObject BuildJavaScriptSettings()
    {
        var settings = new JObject();
        foreach (var field in JavaScriptSettingFields)
        {
            if (!field.IsSupported)
                throw new FormatException($"Script setting '{field.Label}' uses an unsupported type: {field.Type}.");
            var value = field.BuildValue();
            if (value is not null)
                settings[field.Name] = value;
        }
        return settings;
    }

    /// <summary>
    /// Build a map tracking directory tree from a lightweight resource index and preserve the ancestor chain of hits when searching.
    /// </summary>
    private ObservableCollection<PuloniaTaskResourceTreeNodeViewModel> BuildPathingResourceTree(string keyword)
    {
        var childrenByParent = new Dictionary<string, List<PuloniaTaskResourceDescriptor>>(
            StringComparer.OrdinalIgnoreCase);
        var roots = new List<PuloniaTaskResourceDescriptor>();
        foreach (var resource in _allResources)
        {
            if (resource.IsRootDirectory)
            {
                roots.Add(resource);
                continue;
            }

            var normalizedPath = NormalizeRelativePath(resource.RelativePath);
            var separatorIndex = normalizedPath.LastIndexOf('/');
            var parentPath = separatorIndex < 0 ? "." : normalizedPath[..separatorIndex];
            if (!childrenByParent.TryGetValue(parentPath, out var children))
            {
                children = [];
                childrenByParent[parentPath] = children;
            }
            children.Add(resource);
        }

        var result = new ObservableCollection<PuloniaTaskResourceTreeNodeViewModel>();
        foreach (var root in roots)
        {
            var node = BuildFilteredTreeNode(root, childrenByParent, keyword, includeCompleteSubtree: false);
            if (node is not null)
                result.Add(node);
        }
        return result;
    }

    /// <summary>
    /// Recursively builds a filtered tree node; when the directory itself is hit, its complete subtree is displayed.
    /// </summary>
    private static PuloniaTaskResourceTreeNodeViewModel? BuildFilteredTreeNode(
        PuloniaTaskResourceDescriptor resource,
        IReadOnlyDictionary<string, List<PuloniaTaskResourceDescriptor>> childrenByParent,
        string keyword, bool includeCompleteSubtree)
    {
        var currentMatches = string.IsNullOrWhiteSpace(keyword)
                             || resource.SearchText.Contains(keyword, StringComparison.OrdinalIgnoreCase);
        var includeAllChildren = includeCompleteSubtree || currentMatches;
        var childNodes = new List<PuloniaTaskResourceTreeNodeViewModel>();
        var relativePath = NormalizeRelativePath(resource.RelativePath);
        if (childrenByParent.TryGetValue(relativePath, out var children))
        {
            foreach (var child in children.OrderByDescending(item => item.IsDirectory)
                         .ThenBy(item => item.DisplayName, StringComparer.OrdinalIgnoreCase))
            {
                var childNode = BuildFilteredTreeNode(child, childrenByParent, keyword, includeAllChildren);
                if (childNode is not null)
                    childNodes.Add(childNode);
            }
        }

        if (!includeCompleteSubtree && !currentMatches && childNodes.Count == 0)
            return null;
        var node = new PuloniaTaskResourceTreeNodeViewModel(resource,
            resource.IsRootDirectory || !string.IsNullOrWhiteSpace(keyword));
        foreach (var childNode in childNodes)
            node.Children.Add(childNode);
        return node;
    }

    /// <summary>
    /// Restore selection by relative path in the current filter tree.
    /// </summary>
    private static PuloniaTaskResourceTreeNodeViewModel? FindTreeNode(
        IEnumerable<PuloniaTaskResourceTreeNodeViewModel> nodes, string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
            return null;
        foreach (var node in nodes)
        {
            if (string.Equals(node.RelativePath, relativePath, StringComparison.OrdinalIgnoreCase))
                return node;
            var child = FindTreeNode(node.Children, relativePath);
            if (child is not null)
                return child;
        }
        return null;
    }

    /// <summary>
    /// Unify resource relative paths to the forward slash form used by tree indexes.
    /// </summary>
    private static string NormalizeRelativePath(string path)
    {
        if (path == ".")
            return path;
        return path.Replace('\\', '/').Trim('/');
    }
}
