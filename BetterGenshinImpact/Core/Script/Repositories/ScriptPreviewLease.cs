using System;

namespace BetterGenshinImpact.Core.Script.Repositories;

/// <summary>
/// A one-time preview of the directory's lease; the directory will exist while the preview interface is still reading the README, and will be deleted after it is released.
/// The preview directory left after the process crashed will not be cleared yet.
/// </summary>
public sealed class ScriptPreviewLease : IDisposable
{
    /// <summary>Callback to delete the preview directory when released. </summary>
    private readonly Action _release;

    /// Whether <summary> has been released to avoid repeated deletion. </summary>
    private bool _disposed;

    /// <summary>Full path to the preview directory, including manifest.json, declared settings file, and optional README.md. </summary>
    public string Path { get; }

    /// <summary>Create a preview lease. </summary>
    /// <param name="path">Preview Directory</param>
    /// <param name="release">Callback for deleting the directory when releasing </param>
    internal ScriptPreviewLease(string path, Action release)
    {
        Path = path;
        _release = release;
    }

    /// <summary>Delete the preview directory; if deletion fails, only the residue will be retained and the interface will not be affected. </summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _release();
    }
}
