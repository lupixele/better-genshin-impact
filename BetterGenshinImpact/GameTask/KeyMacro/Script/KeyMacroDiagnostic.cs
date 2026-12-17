namespace BetterGenshinImpact.GameTask.KeyMacro.Script;

/// <summary>
/// diagnostic level
/// </summary>
public enum KeyMacroDiagnosticSeverity
{
    /// <summary>
    /// Error: The corresponding command will not be executed
    /// </summary>
    Error,

    /// <summary>
    /// Warning: Works but may not behave as expected
    /// </summary>
    Warning
}

/// <summary>
/// A problem discovered during parsing
/// </summary>
/// <param name="Severity">Level</param>
/// <param name="Line">Line number, starting from 1; 0 means for the entire script </param>
/// <param name="Column">Starting column in the row, starting from 0</param>
/// <param name="Length">Length within the line, 0 means the entire line </param>
/// <param name="Message">Prompt text</param>
public sealed record KeyMacroDiagnostic(KeyMacroDiagnosticSeverity Severity, int Line, int Column, int Length, string Message)
{
    /// <summary>
    /// Is it an error
    /// </summary>
    public bool IsError => Severity == KeyMacroDiagnosticSeverity.Error;

    /// <summary>
    /// Display text with line numbers
    /// </summary>
    public string DisplayText => Line > 0 ? $"Row {Line}: {Message}" : Message;
}
