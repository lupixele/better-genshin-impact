using BetterGenshinImpact.GameTask.KeyMacro.Script;
using BetterGenshinImpact.ViewModel.Pages.KeyMacro;
using ICSharpCode.AvalonEdit.CodeCompletion;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Highlighting.Xshd;
using ICSharpCode.AvalonEdit.Rendering;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using System.Xml;

namespace BetterGenshinImpact.View.Controls.CodeEditor;

/// <summary>
/// Keystroke macro script editor: syntax highlighting, completion, diagnostic markup, and responding to ViewModel insert and jump requests.
/// Highlighting rules are defined in code and do not rely on resource files.
/// </summary>
public class KeyMacroCodeBox : CodeBox
{
    /// <summary>
    /// Highlighted definition, shared by all instances
    /// </summary>
    private static readonly Lazy<IHighlightingDefinition> Highlighting = new(CreateHighlighting);

    /// <summary>
    /// diagnosis to flag
    /// </summary>
    public static readonly DependencyProperty DiagnosticsProperty = DependencyProperty.Register(
        nameof(Diagnostics),
        typeof(IReadOnlyList<KeyMacroDiagnostic>),
        typeof(KeyMacroCodeBox),
        new PropertyMetadata(null, (d, e) => ((KeyMacroCodeBox)d).OnDiagnosticsChanged(e.NewValue as IReadOnlyList<KeyMacroDiagnostic>)));

    /// <summary>
    /// ViewModel’s latest request (insert text, jump)
    /// </summary>
    public static readonly DependencyProperty RequestProperty = DependencyProperty.Register(
        nameof(Request),
        typeof(KeyMacroEditorRequest),
        typeof(KeyMacroCodeBox),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, e) => ((KeyMacroCodeBox)d).OnRequest(e.NewValue as KeyMacroEditorRequest)));

    /// <summary>
    /// Diagnostic markup renderer
    /// </summary>
    private readonly KeyMacroDiagnosticRenderer _diagnosticRenderer = new();

    /// <summary>
    /// Currently open completion window
    /// </summary>
    private CompletionWindow? _completionWindow;

    /// <summary>
    /// The jump request received when the editor is invisible will be executed after it is displayed.
    /// </summary>
    private KeyMacroEditorRequest? _pendingJump;

    /// <summary>
    /// diagnosis to flag
    /// </summary>
    public IReadOnlyList<KeyMacroDiagnostic>? Diagnostics
    {
        get => (IReadOnlyList<KeyMacroDiagnostic>?)GetValue(DiagnosticsProperty);
        set => SetValue(DiagnosticsProperty, value);
    }

    /// <summary>
    /// ViewModel's latest request
    /// </summary>
    public KeyMacroEditorRequest? Request
    {
        get => (KeyMacroEditorRequest?)GetValue(RequestProperty);
        set => SetValue(RequestProperty, value);
    }

    /// <summary>
    /// Create editor
    /// </summary>
    public KeyMacroCodeBox()
    {
        SyntaxHighlighting = Highlighting.Value;
        TextArea.TextView.BackgroundRenderers.Add(_diagnosticRenderer);
        TextArea.TextEntered += OnTextEntered;
        TextArea.PreviewKeyDown += OnTextAreaPreviewKeyDown;
        IsVisibleChanged += (_, _) =>
        {
            // Execute the previously received jump after switching to script view
            if (IsVisible && _pendingJump is { } pending)
            {
                _pendingJump = null;
                JumpTo(pending.Line, pending.Column, pending.Length);
            }
        };
        Options.ConvertTabsToSpaces = true;
        Options.EnableHyperlinks = false;
        Options.EnableEmailHyperlinks = false;
        // Leave space between line numbers and code
        TextArea.TextView.Margin = new Thickness(8, 2, 0, 0);
    }

    /// <summary>
    /// Redraw markers after diagnostic changes
    /// </summary>
    private void OnDiagnosticsChanged(IReadOnlyList<KeyMacroDiagnostic>? diagnostics)
    {
        _diagnosticRenderer.Diagnostics = diagnostics ?? [];
        TextArea.TextView.InvalidateLayer(KnownLayer.Background);
    }

    /// <summary>
    /// Execute the request of ViewModel, and clear the request after execution (written back to ViewModel through two-way binding),
    /// Avoid re-executing old requests when switching to other macros and back again
    /// </summary>
    private void OnRequest(KeyMacroEditorRequest? request)
    {
        if (request == null)
        {
            return;
        }

        switch (request.Kind)
        {
            case KeyMacroEditorRequestKind.Insert:
                InsertLine(request.Text);
                break;
            case KeyMacroEditorRequestKind.Jump when !IsVisible:
                _pendingJump = request;
                break;
            case KeyMacroEditorRequestKind.Jump:
                JumpTo(request.Line, request.Column, request.Length);
                break;
        }

        SetCurrentValue(RequestProperty, null);
    }

    /// <summary>
    /// Insert an instruction: if the line where the cursor is located is empty, insert it at the cursor, otherwise insert it into a new line after this line.
    /// </summary>
    private void InsertLine(string text)
    {
        var line = Document.GetLineByOffset(CaretOffset);
        var lineText = Document.GetText(line.Offset, line.Length);
        if (string.IsNullOrWhiteSpace(lineText))
        {
            Document.Replace(line.Offset, line.Length, text);
            CaretOffset = line.Offset + text.Length;
        }
        else
        {
            var insert = KeyMacroScriptWriter.NewLine + text;
            Document.Insert(line.EndOffset, insert);
            CaretOffset = line.EndOffset;
        }

        Focus();
        TextArea.Caret.BringCaretToView();
    }

    /// <summary>
    /// Jump to the specified location and select it
    /// </summary>
    private void JumpTo(int lineNumber, int column, int length)
    {
        if (Document.LineCount == 0)
        {
            return;
        }

        // The control will not be displayed until the script view tab is selected, and then jump after the layout is completed.
        Dispatcher.InvokeAsync(() =>
        {
            var line = Document.GetLineByNumber(Math.Clamp(lineNumber, 1, Document.LineCount));
            var start = line.Offset + Math.Min(column, line.Length);
            var selectLength = length > 0 ? Math.Min(length, line.EndOffset - start) : line.EndOffset - start;
            Select(start, Math.Max(0, selectLength));
            ScrollTo(line.LineNumber, column);
            Focus();
        }, DispatcherPriority.Loaded);
    }

    /// <summary>
    /// Ctrl+Space to manually open completion
    /// </summary>
    private void OnTextAreaPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            ShowCompletion(true);
        }
    }

    /// <summary>
    /// Turn on completion contextually after entering characters
    /// </summary>
    private void OnTextEntered(object sender, TextCompositionEventArgs e)
    {
        if (_completionWindow != null || e.Text.Length != 1)
        {
            return;
        }

        var c = e.Text[0];
        if (char.IsAsciiLetter(c) || c == '(' || c == ',')
        {
            ShowCompletion(false);
        }
    }

    /// <summary>
    /// The completion list is determined by the content before the cursor: the key name or mouse button name is completed within the brackets, and the command name is completed outside the brackets.
    /// </summary>
    /// <param name="manual"> Whether to manually open </param> by Ctrl+Space
    private void ShowCompletion(bool manual)
    {
        var line = Document.GetLineByOffset(CaretOffset);
        var before = Document.GetText(line.Offset, CaretOffset - line.Offset);
        if (before.Contains("//", StringComparison.Ordinal) || before.TrimStart().StartsWith('#'))
        {
            return;
        }

        // The word being entered before the cursor
        var wordLength = 0;
        while (wordLength < before.Length && char.IsAsciiLetterOrDigit(before[before.Length - 1 - wordLength]))
        {
            wordLength++;
        }

        var lastOpen = Math.Max(before.LastIndexOf('('), before.LastIndexOf('（'));
        var lastClose = Math.Max(before.LastIndexOf(')'), before.LastIndexOf('）'));
        IEnumerable<KeyMacroCompletionData> items;
        if (lastOpen > lastClose)
        {
            // Within parentheses: take the command name before the parentheses
            var command = before[..lastOpen].TrimEnd();
            var nameStart = command.Length;
            while (nameStart > 0 && char.IsAsciiLetter(command[nameStart - 1]))
            {
                nameStart--;
            }

            if (!KeyMacroCommandCatalog.TryGet(command[nameStart..], out var info))
            {
                return;
            }

            // Only the first parameter is the key name or mouse button name; the coordinates after click(left, x, y) are not completed
            if (before.AsSpan(lastOpen + 1).IndexOfAny(',', '，') >= 0)
            {
                return;
            }

            items = info.Kind switch
            {
                KeyMacroCommandKind.KeyDown or KeyMacroCommandKind.KeyUp or KeyMacroCommandKind.KeyPress =>
                    KeyMacroKeys.CompletionKeyNames.Select(name => new KeyMacroCompletionData(name, name,
                        KeyMacroKeys.TryParseKey(name, out var vk) ? KeyMacroKeys.GetDisplayName(vk) : string.Empty)),
                KeyMacroCommandKind.MouseDown or KeyMacroCommandKind.MouseUp or KeyMacroCommandKind.Click =>
                    KeyMacroKeys.CompletionButtonNames.Select(name => new KeyMacroCompletionData(name, name,
                        KeyMacroKeys.TryParseButton(name, out var button) ? KeyMacroKeys.GetButtonDisplayName(button) : string.Empty)),
                _ => []
            };
        }
        else
        {
            // Outside brackets: Complete the command name only at the beginning of typing a word to avoid popping up every letter
            if (!manual && wordLength != 1)
            {
                return;
            }

            items = KeyMacroCommandCatalog.All.Select(info => new KeyMacroCompletionData(info.Name, info.Name + "()",
                $"{info.Signature}  {info.Description}", 1));
        }

        var list = items.ToList();
        if (list.Count == 0)
        {
            return;
        }

        _completionWindow = new CompletionWindow(TextArea)
        {
            StartOffset = CaretOffset - wordLength,
            CloseWhenCaretAtBeginning = true
        };
        foreach (var item in list)
        {
            _completionWindow.CompletionList.CompletionData.Add(item);
        }

        _completionWindow.Closed += (_, _) => _completionWindow = null;
        _completionWindow.Show();
        if (wordLength > 0)
        {
            _completionWindow.CompletionList.SelectItem(before[^wordLength..]);
        }
    }

    /// <summary>
    /// Generate highlight definitions: command names, key and mouse button names, numbers, comments
    /// </summary>
    private static IHighlightingDefinition CreateHighlighting()
    {
        var keywords = new StringBuilder();
        foreach (var info in KeyMacroCommandCatalog.All)
        {
            keywords.Append("<Word>").Append(info.Name).Append("</Word>");
        }

        var xshd = $"""
                    <SyntaxDefinition name="BgiKeyMacro" xmlns="http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008">
                      <Color name="Comment" foreground="#6A9955" />
                      <Color name="Command" foreground="#3B8FD9" fontWeight="bold" />
                      <Color name="Number" foreground="#2E9E77" />
                      <Color name="Argument" foreground="#D0803A" />
                      <RuleSet ignoreCase="true">
                        <Span color="Comment" begin="//" />
                        <Span color="Comment" begin="^\s*\#" />
                        <Span begin="[\(（]" end="[\)）]">
                          <RuleSet>
                            <Span color="Comment" begin="//" />
                            <Rule color="Number">-?\d+(\.\d+)?</Rule>
                            <Rule color="Argument">[A-Za-z_][A-Za-z0-9_]*</Rule>
                          </RuleSet>
                        </Span>
                        <Keywords color="Command">{keywords}</Keywords>
                      </RuleSet>
                    </SyntaxDefinition>
                    """;
        using var reader = XmlReader.Create(new StringReader(xshd));
        return HighlightingLoader.Load(reader, HighlightingManager.Instance);
    }
}
