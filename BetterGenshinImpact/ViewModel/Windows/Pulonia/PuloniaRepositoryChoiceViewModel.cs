using System;
using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.Core.Script.Repositories;
using CommunityToolkit.Mvvm.ComponentModel;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.ViewModel.Windows.Pulonia;

/// <summary>The shared display model of the warehouse selector, the original registration object and persistent identity remain unchanged. </summary>
public partial class PuloniaRepositoryChoiceViewModel : ObservableObject
{
    /// <summary>The original warehouse registration object returned by the selector does not create a new resource identity. </summary>
    public ScriptRepositoryRegistration Repository { get; }

    /// <summary>The warehouse name displayed in the main row is also the basis for keyboard text search. </summary>
    public string DisplayName => Repository.Name;

    /// <summary>The official icon uses the theme accent color, and the rest of the sources use neutral colors. </summary>
    public bool IsOfficial => Repository.IsOfficial;

    /// <summary>A compact type tag that distinguishes sources with the same name. </summary>
    public string TypeLabel => IsOfficial ? "official" : Repository.Kind == "remote" ? "third party" : "local";

    /// <summary>Source icons: official shield, remote branch, local folder. </summary>
    public SymbolRegular Icon => IsOfficial ? SymbolRegular.Shield24
        : Repository.Kind == "remote" ? SymbolRegular.BranchFork24 : SymbolRegular.Folder24;

    /// <summary>Channel, remote or directory summary shown only in expanded options. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Tooltip))]
    private string _sourceDescription;

    /// <summary>The complete position is viewed by hovering and does not participate in the calculation of the width of the drop-down option. </summary>
    public string Tooltip => $"{DisplayName} · {TypeLabel}\n{SourceDescription}\nLocal directory: {Repository.Directory}";

    /// <summary>Create a pure configuration display, without accessing Git, directories, or any resource bodies. </summary>
    private PuloniaRepositoryChoiceViewModel(ScriptRepositoryRegistration repository, string sourceDescription)
    {
        Repository = repository;
        _sourceDescription = sourceDescription;
    }

    /// <summary>Compress the source based on the complete candidate list and supplement the distinguishing information for the same name. </summary>
    public static IReadOnlyList<PuloniaRepositoryChoiceViewModel> CreateChoices(
        IReadOnlyList<ScriptRepositoryRegistration> repositories, string? officialChannel)
    {
        var choices = repositories.Select(repository => new PuloniaRepositoryChoiceViewModel(repository,
            repository.IsOfficial ? FormatOfficialChannel(officialChannel)
            : repository.Kind == "remote" ? FormatRemote(repository) : GetDirectorySuffix(repository.Directory, 2))).ToArray();

        // Local sources with the same name start from the last two levels and supplement the parent directory level by level; keeping the existing name and actual directory unchanged.
        foreach (var choice in choices.Where(c => !c.Repository.IsRemote))
        {
            var peers = choices.Where(c => !c.Repository.IsRemote && !ReferenceEquals(c, choice)
                && string.Equals(c.DisplayName, choice.DisplayName, StringComparison.OrdinalIgnoreCase)).ToArray();
            var depth = 2;
            var parts = SplitDirectory(choice.Repository.Directory);
            while (depth < parts.Length && peers.Any(peer => string.Equals(
                       GetDirectorySuffix(peer.Repository.Directory, depth), GetDirectorySuffix(choice.Repository.Directory, depth),
                       StringComparison.OrdinalIgnoreCase))) depth++;
            choice.SourceDescription = GetDirectorySuffix(choice.Repository.Directory, depth);
        }

        // When there are still multiple copies of the same name, type, remote, and branch, only these items show stable short IDs.
        foreach (var group in choices.Where(c => c.Repository.Kind == "remote" && !c.IsOfficial)
                     .GroupBy(c => c.DisplayName + "\0" + c.TypeLabel + "\0" + c.SourceDescription, StringComparer.OrdinalIgnoreCase)
                     .Where(group => group.Count() > 1))
            foreach (var choice in group)
            {
                var id = choice.Repository.Id;
                choice.SourceDescription += " · #" + id[Math.Max(0, id.Length - 6)..];
            }
        return choices;
    }

    /// <summary>Channel changes directly refresh existing display items without rebuilding the candidate list or disturbing the current selection. </summary>
    public void UpdateOfficialChannel(string? channel)
    {
        if (IsOfficial) SourceDescription = FormatOfficialChannel(channel);
    }

    /// <summary>The official only displays the current update channel, and the empty configuration uses the default CNB. </summary>
    private static string FormatOfficialChannel(string? channel)
        => (channel is "CNB" or "GitHub" or "Custom" ? channel : "CNB") + "update source";

    /// <summary>The third party displays the hosting host, warehouse location and branch, omitting the agreement, certification information and .git suffix. </summary>
    private static string FormatRemote(ScriptRepositoryRegistration repository)
    {
        var remote = repository.Remotes.FirstOrDefault(r => r.Id == repository.ActiveRemoteId)
                     ?? repository.Remotes.FirstOrDefault();
        var address = "No address configured yet";
        if (remote is not null && Uri.TryCreate(remote.Url, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host))
        {
            var host = uri.Host + (uri.IsDefaultPort || uri.Port < 0 ? string.Empty : ":" + uri.Port);
            var path = uri.GetComponents(UriComponents.Path, UriFormat.SafeUnescaped).Trim('/');
            if (path.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) path = path[..^4];
            address = host + (path.Length > 0 ? "/" + path : string.Empty);
        }
        return address + " · " + repository.Branch;
    }

    /// <summary>Segment by Windows directory without using disk scans or directory existence checks. </summary>
    private static string[] SplitDirectory(string directory)
        => directory.Replace('/', '\\').Split('\\', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Shows the desired last level, retaining the drive letter or UNC prefix when the level covers the entire path. </summary>
    private static string GetDirectorySuffix(string directory, int depth)
    {
        var normalized = directory.Replace('/', '\\');
        var parts = SplitDirectory(directory);
        return parts.Length <= depth ? normalized : string.Join("\\", parts.TakeLast(depth));
    }
}
