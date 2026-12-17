using System.Collections.Generic;
using System.Linq;

namespace BetterGenshinImpact.GameTask.KeyMacro.Script;

/// <summary>
/// Analysis results of a key macro script
/// </summary>
public sealed class KeyMacroDocument
{
    /// <summary>
    /// Parsing results of empty script
    /// </summary>
    public static KeyMacroDocument Empty { get; } = new([], []);

    /// <summary>
    /// Steps in order of appearance: Valid instructions and comments. The unrecognized command is not among them and only appears in <see cref="Diagnostics"/>
    /// </summary>
    public IReadOnlyList<KeyMacroStep> Steps { get; }

    /// <summary>
    /// All diagnostics, sorted by line number
    /// </summary>
    public IReadOnlyList<KeyMacroDiagnostic> Diagnostics { get; }

    /// <summary>
    /// Executable instructions (without comments)
    /// </summary>
    public IReadOnlyList<KeyMacroStep> Commands { get; }

    /// <summary>
    /// number of errors
    /// </summary>
    public int ErrorCount { get; }

    /// <summary>
    /// Is there an error
    /// </summary>
    public bool HasError => ErrorCount > 0;

    /// <summary>
    /// The total duration of all waits in a round (milliseconds)
    /// </summary>
    public int TotalWaitMs { get; }

    /// <summary>
    /// Create parsing results
    /// </summary>
    /// <param name="steps">Step</param>
    /// <param name="diagnostics">Diagnosis</param>
    public KeyMacroDocument(IReadOnlyList<KeyMacroStep> steps, IReadOnlyList<KeyMacroDiagnostic> diagnostics)
    {
        Steps = steps;
        Diagnostics = diagnostics.OrderBy(d => d.Line).ThenBy(d => d.Column).ToList();
        Commands = steps.Where(s => s.IsCommand).ToList();
        ErrorCount = diagnostics.Count(d => d.IsError);
        TotalWaitMs = Commands.Where(s => s.Kind == KeyMacroCommandKind.Wait).Sum(s => s.WaitMs);
    }
}
