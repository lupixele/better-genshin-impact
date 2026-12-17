using CommunityToolkit.Mvvm.ComponentModel;
using System.Collections.ObjectModel;

namespace BetterGenshinImpact.Model;

public partial class FileTreeNode<T> : ObservableObject
{
    // Uniformly displayed attributes
    [ObservableProperty]
    private string? _name;

    [ObservableProperty]
    private string? _version;

    [ObservableProperty]
    private string? _author;

    [ObservableProperty]
    private bool _isExpanded = false;

    /// <summary>
    /// The interface shows a folder
    /// </summary>
    [ObservableProperty]
    private bool _isDirectory;

    /// <summary>
    /// file name
    /// </summary>
    [ObservableProperty]
    private string? _fileName;

    /// <summary>
    /// full path
    /// </summary>
    [ObservableProperty]
    private string? _filePath;

    /// <summary>
    /// Display icon path
    /// </summary>
    [ObservableProperty]
    private string? _iconFilePath;

    // node value
    [ObservableProperty]
    private T? _value;

    // List of child nodes
    [ObservableProperty]
    private ObservableCollection<FileTreeNode<T>> _children = [];

    public T BuildValue()
    {
        Value = default!;
        return Value;
    }
}
