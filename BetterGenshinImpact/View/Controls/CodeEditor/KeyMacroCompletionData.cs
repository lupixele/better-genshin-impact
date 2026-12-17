using ICSharpCode.AvalonEdit.CodeCompletion;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using System;
using System.Windows.Media;

namespace BetterGenshinImpact.View.Controls.CodeEditor;

/// <summary>
/// A completion for the key macro editor: command name, key name, or mouse button name
/// </summary>
public sealed class KeyMacroCompletionData : ICompletionData
{
    /// <summary>
    /// The offset of the cursor relative to the end of the inserted text after insertion. The cursor is placed in parentheses during command completion.
    /// </summary>
    private readonly int _caretOffsetFromEnd;

    /// <summary>
    /// Create completions
    /// </summary>
    /// <param name="text">Text for filtering</param>
    /// <param name="insertText">Text inserted after confirmation</param>
    /// <param name="description">Description</param>
    /// <param name="caretOffsetFromEnd">The number of characters from the cursor to the end of the inserted text after insertion </param>
    public KeyMacroCompletionData(string text, string insertText, string description, int caretOffsetFromEnd = 0)
    {
        Text = text;
        InsertText = insertText;
        Description = description;
        Content = string.IsNullOrEmpty(description) ? text : $"{text}    {description}";
        _caretOffsetFromEnd = caretOffsetFromEnd;
    }

    /// <summary>
    /// Text inserted after confirmation
    /// </summary>
    public string InsertText { get; }

    /// <inheritdoc />
    public ImageSource? Image => null;

    /// <inheritdoc />
    public string Text { get; }

    /// <inheritdoc />
    public object Content { get; }

    /// <inheritdoc />
    public object Description { get; }

    /// <inheritdoc />
    public double Priority => 0;

    /// <inheritdoc />
    public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs)
    {
        textArea.Document.Replace(completionSegment, InsertText);
        if (_caretOffsetFromEnd > 0)
        {
            textArea.Caret.Offset = Math.Max(0, textArea.Caret.Offset - _caretOffsetFromEnd);
        }
    }
}
