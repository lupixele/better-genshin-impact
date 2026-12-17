using System;

namespace BetterGenshinImpact.Core.Script.Repositories;

/// <summary>Notification after the current warehouse version is successfully released does not mean that the update has been planned. </summary>
public sealed class ScriptRepositoryChangedEventArgs(string repositoryId, string revision) : EventArgs
{
    /// <summary>The warehouse ID that has changed. </summary>
    public string RepositoryId { get; } = repositoryId;
    /// <summary>Updated Git commits or file source versions do not mean content has been reserved for the program. </summary>
    public string Revision { get; } = revision;
}
