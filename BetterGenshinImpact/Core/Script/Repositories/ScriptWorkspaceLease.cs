using System;
using System.IO;

namespace BetterGenshinImpact.Core.Script.Repositories;

/// <summary> holds cross-process exclusive rights to the script-writable directory and is released after execution. </summary>
public sealed class ScriptWorkspaceLease(string path, FileStream gate) : IDisposable
{
    /// <summary>The verified execution directory of this script. </summary>
    public string Path { get; } = path;
    /// <summary>Cross-process working directory lock, cannot be released early. </summary>
    private readonly FileStream _gate = gate;
    /// <summary>Release directory exclusivity after exiting the script scope. </summary>
    public void Dispose() => _gate.Dispose();
}
