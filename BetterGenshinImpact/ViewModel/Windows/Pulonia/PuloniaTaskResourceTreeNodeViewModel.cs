using System.Collections.ObjectModel;
using BetterGenshinImpact.Pulonia.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Windows.Pulonia;

/// <summary>
/// A directory or route file node in the map tracking resource selection tree.
/// </summary>
public partial class PuloniaTaskResourceTreeNodeViewModel : ObservableObject
{
    /// <summary>
    /// The lightweight resource description corresponding to the current node.
    /// </summary>
    public PuloniaTaskResourceDescriptor Resource { get; }

    /// <summary>
    /// The current node's subdirectories and route files.
    /// </summary>
    public ObservableCollection<PuloniaTaskResourceTreeNodeViewModel> Children { get; } = [];

    /// <summary>
    /// The name of the resource displayed in the tree.
    /// </summary>
    public string DisplayName => Resource.DisplayName;

    /// <summary>
    /// The relative path in the tree used for the hint.
    /// </summary>
    public string RelativePath => Resource.RelativePath;

    /// <summary>
    /// Whether the current node is a directory.
    /// </summary>
    public bool IsDirectory => Resource.IsDirectory;

    /// <summary>
    /// Whether the current node is expanded.
    /// </summary>
    [ObservableProperty]
    private bool _isExpanded;

    /// <summary>
    /// Create a resource tree node.
    /// </summary>
    public PuloniaTaskResourceTreeNodeViewModel(PuloniaTaskResourceDescriptor resource, bool isExpanded)
    {
        Resource = resource;
        _isExpanded = isExpanded;
    }
}
