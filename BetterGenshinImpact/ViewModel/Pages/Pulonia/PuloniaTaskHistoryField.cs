namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>
/// An optional, copyable text content of the execution details.
/// </summary>
public sealed record PuloniaTaskHistoryField
{
    /// <summary>
    /// Chinese title of the field.
    /// </summary>
    public string Label { get; }

    /// <summary>
    /// The complete contents of the field; logs and JSON can contain multiple lines.
    /// </summary>
    public string Value { get; }

    /// <summary>
    /// Create a read-only detail field.
    /// </summary>
    public PuloniaTaskHistoryField(string label, string value)
    {
        Label = label;
        Value = value;
    }
}
