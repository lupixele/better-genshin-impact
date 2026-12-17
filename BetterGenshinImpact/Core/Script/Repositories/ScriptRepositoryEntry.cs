using System;

namespace BetterGenshinImpact.Core.Script.Repositories;

/// <summary>A lightweight description of an ordinary file in the warehouse version, without reading the file body. </summary>
public sealed class ScriptRepositoryEntry(string path, long length, DateTime lastWriteTime)
{
    /// <summary>A normal file path relative to the root directory of the repository. </summary>
    public string Path { get; } = path;
    /// <summary>The original number of bytes of the file. </summary>
    public long Length { get; } = length;
    /// <summary>Available modification times; Git content uses fixed commit times. </summary>
    public DateTime LastWriteTime { get; } = lastWriteTime;
}
