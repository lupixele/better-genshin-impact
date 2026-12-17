using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.AutoFight.Strategy;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Controls.CombatStrategy;

/// <summary>Manual policy browser; search and directory navigation only operate on memory snapshots and do not rely on WPF. </summary>
public partial class StrategyBrowserViewModel : StrategyCategoryViewModel
{
    /// <summary> Hand the actual selection back to the root VM. </summary>
    private readonly Action<CombatStrategyRef> _select;
    /// <summary>Loaded metadata. </summary>
    private readonly Dictionary<string, CombatStrategyMetadata> _metadata = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The current directory node is retained during search so that it can be restored after exiting the search. </summary>
    private CombatStrategyNode? _folder;
    /// <summary>This batch of metadata cancels the source. </summary>
    private CancellationTokenSource? _metadataCts;
    /// <summary>The current shared search text. </summary>
    private string _searchText = "";
    /// <summary> Whether to display only failed parsing items. </summary>
    private bool _errorsOnly;
    /// <summary>The currently selected policy path. </summary>
    private string? _currentPath;
    /// <summary>Only load metadata for currently visible categories. </summary>
    private bool _isActive;
    /// <summary>The root node of the directory snapshot. </summary>
    public CombatStrategyNode? Root { get; private set; }
    /// <summary>List entries, rendered using virtualized containers. </summary>
    public ObservableCollection<StrategyEntryViewModel> Entries { get; } = [];
    /// <summary>Breadcrumb node path. </summary>
    public ObservableCollection<CombatStrategyNode> Breadcrumb { get; } = [];
    /// <summary>Optional sorting method. </summary>
    public string[] SortOptions { get; } = ["Name", "Recently modified", "Created"];
    /// <summary> Sorting index, keyboard and mouse default to reverse order of creation time. </summary>
    [ObservableProperty] private int _sortIndex;
    /// <summary>The row currently positioned by the list keyboard. </summary>
    [ObservableProperty] private StrategyEntryViewModel? _selectedEntry;
    /// <summary>Whether it is searching or filtering incorrectly. </summary>
    public bool IsSearching => _searchText.Length > 0 || _errorsOnly;
    /// <summary>Search results or current folder description. </summary>
    public string LocationText => IsSearching ? $"{(_errorsOnly ? "Parse failed" : "Search results")} · {Entries.Count}item" : Title;
    /// <summary> Whether to display empty status. </summary>
    public bool IsEmpty => Entries.Count == 0;
    /// <summary>Empty status description. </summary>
    public string EmptyText => IsSearching ? "If no matching strategy is found, you can switch to other categories on the left to view."
        : Kind == CombatStrategyKind.KeyMouse ? "If you haven't recorded it yet, you can click 'Record New' below." : "No strategy yet. Put the file into the directory, or subscribe from the script repository.";
    /// <summary>The relative path of the current directory, used to open the directory in the bottom bar. </summary>
    public string FolderRelativePath => _folder?.RelativePath ?? "";
    /// <summary>Metadata or background read failure prompt. </summary>
    [ObservableProperty] private string _loadError = "";

    /// <summary>Create a browser, and the selection behavior is handled uniformly by the root VM. </summary>
    public StrategyBrowserViewModel(CombatStrategyKind kind, string title, Action<CombatStrategyRef> select) : base(kind, title)
    {
        _select = select;
        _sortIndex = kind == CombatStrategyKind.KeyMouse ? 2 : 0;
    }

    /// <summary>Replace the snapshot and relocate the current directory. If the directory has been removed, return to the root directory. </summary>
    public void SetRoot(CombatStrategyNode root, string? locatePath = null)
    {
        var relative = FolderRelativePath;
        // Files with the same path cannot retain old parsing errors after modification; the effective cache is managed by the metadata service based on modification time.
        var currentFiles = CombatStrategyCatalog.Flatten(root).ToDictionary(n => n.Strategy!.Path, StringComparer.OrdinalIgnoreCase);
        var previousFiles = Root == null ? [] : CombatStrategyCatalog.Flatten(Root).ToDictionary(n => n.Strategy!.Path, StringComparer.OrdinalIgnoreCase);
        foreach (var path in _metadata.Keys.ToArray())
            if (!currentFiles.TryGetValue(path, out var current) || !previousFiles.TryGetValue(path, out var previous)
                || current.LastWriteTimeUtc != previous.LastWriteTimeUtc) _metadata.Remove(path);
        Root = root;
        Count = root.FileCount;
        // When locating files, search for parent nodes through the tree to avoid relying on a specific disk root directory.
        _folder = locatePath == null ? FindFolder(root, relative ?? "") ?? root : FindParent(root, locatePath) ?? root;
        Rebuild();
    }

    /// <summary>When the current value changes, only the highlight is updated and the host binding is not written back. </summary>
    public void SetCurrent(string? path)
    {
        _currentPath = path;
        foreach (var entry in Entries) entry.IsCurrent = path != null && entry.Node.Strategy is { } strategy
            && string.Equals(strategy.Path, path, StringComparison.OrdinalIgnoreCase);
        SelectedEntry = Entries.FirstOrDefault(e => e.IsCurrent);
    }

    /// <summary>Enter a folder or select a policy, and this method will not be called for first-level category switching. </summary>
    [RelayCommand]
    public void Enter(StrategyEntryViewModel? entry)
    {
        if (entry == null) return;
        if (entry.Node.IsFolder) { _folder = entry.Node; Rebuild(); }
        else if (entry.Node.Strategy is { } strategy) _select(strategy);
    }

    /// <summary>Return to the previous directory; keep the previous directory during search. </summary>
    [RelayCommand]
    public void GoUp()
    {
        if (Root == null || _folder == null || IsSearching) return;
        _folder = FindFolder(Root, Path.GetDirectoryName(_folder.RelativePath) ?? "") ?? Root;
        Rebuild();
    }

    /// <summary>Jump to the folder corresponding to the breadcrumbs. </summary>
    [RelayCommand]
    public void Navigate(CombatStrategyNode? node)
    {
        if (node == null) return;
        _folder = node;
        Rebuild();
    }

    /// <summary>Apply search to the entire category tree and restore the previous directory when clearing. </summary>
    public void ApplySearch(string text)
    {
        _searchText = text;
        if (text.Length == 0) _errorsOnly = false;
        Rebuild();
    }

    /// <summary>Shows parsing failed items in the loaded scope. </summary>
    public void ShowErrorsOnly()
    {
        _errorsOnly = true;
        Rebuild();
    }

    /// <summary>Receive metadata for automatic match page preloading. </summary>
    public void ApplyMetadata(IReadOnlyDictionary<string, CombatStrategyMetadata> metadata)
    {
        foreach (var pair in metadata) _metadata[pair.Key] = pair.Value;
        foreach (var entry in Entries) FillMetadata(entry);
        // New metadata may add or remove error items, and error filters must be rebuilt, but the same batch cannot be requested again.
        if (_errorsOnly) Rebuild(requestMetadata: false);
    }

    /// <summary>End the current batch when closing and unmounting, without discarding directory snapshots. </summary>
    public override void CancelLoading()
    {
        _metadataCts?.Cancel();
        _metadataCts?.Dispose();
        _metadataCts = null;
    }

    /// <summary>Cancel the reading of the hidden list when switching categories, and only load the visible list. </summary>
    public void SetActive(bool active)
    {
        _isActive = active;
        if (active) Rebuild(); else CancelLoading();
    }

    /// <summary>Only request visible batches after the list is scrolled, to avoid that strategies after 200 rows have no subtitles. </summary>
    public void RequestMetadata(int start, int count)
    {
        if (!_isActive) return;
        var files = Entries.Skip(Math.Max(0, start)).Take(Math.Clamp(count, 1, 200))
            .Where(e => !e.Node.IsFolder).Select(e => e.Node).ToArray();
        CancelLoading();
        _metadataCts = new();
        _ = LoadMetadataAsync(files, _metadataCts.Token);
    }

    /// <summary>Only the current memory list is adjusted after the sorting changes. </summary>
    partial void OnSortIndexChanged(int value) => Rebuild();

    /// <summary> Generate the current list from the snapshot and initiate restricted metadata reading. </summary>
    private void Rebuild(bool requestMetadata = true)
    {
        Entries.Clear();
        Breadcrumb.Clear();
        if (Root == null)
        {
            MatchCount = IsSearching ? 0 : null;
            NotifyLocation();
            return;
        }
        var files = CombatStrategyCatalog.Flatten(Root);
        IEnumerable<CombatStrategyNode> nodes = IsSearching
            ? files.Where(n => (_searchText.Length == 0 || n.RelativePath.Contains(_searchText, StringComparison.OrdinalIgnoreCase))
                              && (!_errorsOnly || _metadata.TryGetValue(n.Strategy!.Path, out var m) && m.Error != null))
            : (_folder ?? Root).Children;
        var sorted = nodes.OrderByDescending(n => n.IsFolder);
        nodes = SortIndex switch
        {
            1 => sorted.ThenByDescending(n => n.LastWriteTimeUtc).ThenBy(n => n.Name),
            2 => sorted.ThenByDescending(n => n.CreationTimeUtc).ThenBy(n => n.Name),
            _ => sorted.ThenBy(n => n.Name, StringComparer.CurrentCultureIgnoreCase),
        };
        foreach (var node in nodes)
        {
            var entry = new StrategyEntryViewModel(node)
            {
                IsCurrent = _currentPath != null && node.Strategy is { } strategy
                    && string.Equals(strategy.Path, _currentPath, StringComparison.OrdinalIgnoreCase),
            };
            FillMetadata(entry);
            Entries.Add(entry);
        }
        MatchCount = IsSearching ? Entries.Count : null;
        SelectedEntry = Entries.FirstOrDefault(e => e.IsCurrent);
        if (!IsSearching)
        {
            Breadcrumb.Add(Root);
            var path = "";
            foreach (var segment in (_folder?.RelativePath ?? "").Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                path = Path.Combine(path, segment);
                if (FindFolder(Root, path) is { } node) Breadcrumb.Add(node);
            }
        }
        NotifyLocation();
        CancelLoading();
        if (requestMetadata) RequestMetadata(SelectedEntry == null ? 0 : Math.Max(0, Entries.IndexOf(SelectedEntry) - 10), 200);
    }

    /// <summary>Directory, search, and empty states are refreshed together to avoid leaving old states when there are no snapshots yet. </summary>
    private void NotifyLocation()
    {
        OnPropertyChanged(nameof(IsSearching));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(LocationText));
        OnPropertyChanged(nameof(FolderRelativePath));
    }

    /// <summary>The top 200 strategies in the current list are read in the background; cancellation and read errors are handled at this layer. </summary>
    private async Task LoadMetadataAsync(IReadOnlyList<CombatStrategyNode> files, CancellationToken ct)
    {
        try
        {
            LoadError = "";
            var result = await CombatStrategyMetadataProvider.GetAsync(files, ct);
            ct.ThrowIfCancellationRequested();
            ApplyMetadata(result);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!ct.IsCancellationRequested) LoadError = "Failed to read policy information:" + ex.Message; }
    }

    /// <summary> Fill in the row subtitle, and search results will show relative paths first. </summary>
    private void FillMetadata(StrategyEntryViewModel entry)
    {
        if (entry.Node.Strategy is not { } strategy) return;
        if (_metadata.TryGetValue(strategy.Path, out var metadata))
        {
            entry.HasError = metadata.Error != null;
            entry.Subtitle = IsSearching && !_errorsOnly ? entry.Node.RelativePath : metadata.Summary;
        }
        else entry.Subtitle = IsSearching ? entry.Node.RelativePath : "Reading policy information...";
    }

    /// <summary>Find folders by relative paths in the tree. </summary>
    private static CombatStrategyNode? FindFolder(CombatStrategyNode node, string relative)
        => node.RelativePath.Equals(relative, StringComparison.OrdinalIgnoreCase) ? node
            : node.Children.Where(n => n.IsFolder).Select(n => FindFolder(n, relative)).FirstOrDefault(n => n != null);

    /// <summary>Find the file’s parent folder by its absolute path. </summary>
    private static CombatStrategyNode? FindParent(CombatStrategyNode node, string path)
        => node.Children.Any(n => string.Equals(n.Strategy?.Path, path, StringComparison.OrdinalIgnoreCase)) ? node
            : node.Children.Where(n => n.IsFolder).Select(n => FindParent(n, path)).FirstOrDefault(n => n != null);
}
