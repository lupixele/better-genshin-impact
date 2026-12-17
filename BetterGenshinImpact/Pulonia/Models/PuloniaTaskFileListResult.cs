using System.Collections.Generic;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// Result of reading a set of files (schedule, run history) one by one: corrupted files are skipped and scored with <see cref="Failures"/>, remaining files are not blocked.
/// </summary>
/// <typeparam name="T">The object type successfully read. </typeparam>
public sealed class PuloniaTaskFileListResult<T>
{
    /// <summary>
    /// Empty result without any files.
    /// </summary>
    public static PuloniaTaskFileListResult<T> Empty { get; } = new([], []);

    /// <summary>
    /// Object successfully read.
    /// </summary>
    public IReadOnlyList<T> Items { get; }

    /// <summary>
    /// Files that were skipped and their reasons; an empty collection if there are no damaged files.
    /// </summary>
    public IReadOnlyList<PuloniaTaskFileLoadFailure> Failures { get; }

    /// <summary>
    /// Create read results.
    /// </summary>
    /// <param name="items">The object read successfully. </param>
    /// <param name="failures">Skipped files. </param>
    public PuloniaTaskFileListResult(IReadOnlyList<T> items, IReadOnlyList<PuloniaTaskFileLoadFailure> failures)
    {
        Items = items;
        Failures = failures;
    }
}

/// <summary>
/// A file that cannot be read and is skipped; the file itself remains on disk and is not deleted or overwritten.
/// </summary>
/// <param name="Path">Full path to the file. </param>
/// <param name="Id">A stable ID (plan ID or run ID) derived from the file name; empty if the file name itself is not a legal ID. </param>
/// <param name="Message">Read failure reason. </param>
public sealed record PuloniaTaskFileLoadFailure(string Path, string? Id, string Message)
{
    /// <summary>
    /// A one-line description that is convenient for the interface to display directly, in the form of "File name: Reason".
    /// </summary>
    public override string ToString() => System.IO.Path.GetFileName(Path) + "：" + Message;
}
