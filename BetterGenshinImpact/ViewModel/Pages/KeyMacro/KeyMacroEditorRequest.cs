namespace BetterGenshinImpact.ViewModel.Pages.KeyMacro;

/// <summary>
/// Request type for script editor
/// </summary>
public enum KeyMacroEditorRequestKind
{
    /// <summary>
    /// Insert text at cursor
    /// </summary>
    Insert,

    /// <summary>
    /// Jump to the specified location and select it
    /// </summary>
    Jump
}

/// <summary>
/// ViewModel A request to the script editor (insert text, jump to the error location). Executed once after the editor receives a new request object
/// </summary>
/// <param name="Id">Request sequence number, ensuring that consecutive requests with the same content will also be executed </param>
/// <param name="Kind">Request Type</param>
/// <param name="Text">Text to be inserted</param>
/// <param name="Line">The line number to jump to, starting from 1</param>
/// <param name="Column">Jumped column, starting from 0</param>
/// <param name="Length">Selected length</param>
public sealed record KeyMacroEditorRequest(int Id, KeyMacroEditorRequestKind Kind, string Text = "", int Line = 0, int Column = 0, int Length = 0);
