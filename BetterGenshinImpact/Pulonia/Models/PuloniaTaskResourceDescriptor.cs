using System;
using BetterGenshinImpact.Core.Script.Repositories;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// The task creates a local capability resource in the resource index that does not contain a route body or script runtime object.
/// </summary>
public sealed class PuloniaTaskResourceDescriptor
{
    /// <summary>
    /// The short name displayed in the list.
    /// </summary>
    public string DisplayName { get; }

    /// <summary>
    /// The persistence path relative to the root directory of the capability resource.
    /// </summary>
    public string RelativePath { get; }

    /// <summary>
    /// Full local path used only for reading previews and establishing directory references.
    /// </summary>
    public string FullPath { get; }

    /// <summary>Fixed source of warehouse index resources; extracted on demand during preview and creation. </summary>
    public ScriptResourceReference? Resource { get; }

    /// <summary>
    /// The directory or relative position displayed in the list.
    /// </summary>
    public string Location { get; }

    /// <summary>
    /// Whether the resource is a directory or a single file.
    /// </summary>
    public bool IsDirectory { get; }

    /// <summary>
    /// Is the current directory the capability resource root directory?
    /// </summary>
    public bool IsRootDirectory { get; }

    /// <summary>
    /// File size; use zero for directories.
    /// </summary>
    public long Size { get; }

    /// <summary>
    /// The time the resource was last modified.
    /// </summary>
    public DateTime LastWriteTime { get; }

    /// <summary>
    /// The number of resource files that can be added to the directory; use zero for normal files and JS projects.
    /// </summary>
    public int ChildResourceCount { get; }

    /// <summary>
    /// Search using combined text.
    /// </summary>
    public string SearchText => DisplayName + "\n" + RelativePath + "\n" + Location;

    /// <summary>
    /// Create an immutable resource description.
    /// </summary>
    public PuloniaTaskResourceDescriptor(string displayName, string relativePath, string fullPath,
        string location, bool isDirectory, bool isRootDirectory, long size, DateTime lastWriteTime,
        int childResourceCount, ScriptResourceReference? resource = null)
    {
        DisplayName = displayName;
        RelativePath = relativePath;
        FullPath = fullPath;
        Resource = resource;
        Location = location;
        IsDirectory = isDirectory;
        IsRootDirectory = isRootDirectory;
        Size = size;
        LastWriteTime = lastWriteTime;
        ChildResourceCount = childResourceCount;
    }

    /// <summary>Preserve resource identity and provide local preview paths for extracted content. </summary>
    public PuloniaTaskResourceDescriptor WithFullPath(string path) => new(DisplayName, RelativePath, path,
        Location, IsDirectory, IsRootDirectory, Size, LastWriteTime, ChildResourceCount, Resource);
}
