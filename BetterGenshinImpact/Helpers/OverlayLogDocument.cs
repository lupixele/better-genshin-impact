using System;
using System.Collections.Generic;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;

namespace BetterGenshinImpact.Helpers;

/// <summary>Merge floating log document maintenance, retain the latest content in batches, and do not cut it one by one in the TextChanged call stack. </summary>
public sealed class OverlayLogDocument : IDisposable
{
    /// <summary>The existing display upper limit is used; only the UI is restricted and the file log is not trimmed. </summary>
    public const int MaximumInlines = 200, MaximumTextCharacters = 10000;
    /// <summary>The actual WPF control owned by the current window. </summary>
    private readonly RichTextBox _box;
    /// <summary> At most one maintenance callback to be executed. </summary>
    private DispatcherOperation? _pending;
    /// <summary>Suppress its own text events during maintenance, and reject new tasks after closing. </summary>
    private bool _maintaining, _disposed;

    /// <summary>Must be created and have a subscription in the UI thread to which the control belongs. </summary>
    public OverlayLogDocument(RichTextBox box)
    {
        box.Dispatcher.VerifyAccess();
        _box = box;
        _box.TextChanged += OnTextChanged;
    }

    /// <summary> Only deliver background priority maintenance once; do not modify the document synchronously within the insertion event. </summary>
    private void OnTextChanged(object sender, TextChangedEventArgs args)
    {
        if (_disposed || _maintaining || _pending is not null || _box.Dispatcher.HasShutdownStarted) return;
        _pending = _box.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Maintain));
    }

    /// <summary>Retain the tail content in batches within a Change block, and finally scroll uniformly to avoid recursion and repeated layout. </summary>
    private void Maintain()
    {
        _pending = null;
        if (_disposed) return;
        _maintaining = true;
        try
        {
            _box.BeginChange();
            try
            {
                var document = _box.Document;
                if (document.Blocks.LastBlock is Paragraph last
                    && (document.Blocks.Count > 1 || last.Inlines.Count > MaximumInlines))
                {
                    // Take up to 200 items from the tail and do not scan/delete the entire historical document item by item.
                    var retained = new List<Inline>(MaximumInlines);
                    for (var item = last.Inlines.LastInline; item is not null && retained.Count < MaximumInlines; item = item.PreviousInline)
                        retained.Add(item);
                    retained.Reverse();
                    document.Blocks.Clear();
                    var paragraph = new Paragraph { Margin = last.Margin };
                    paragraph.Inlines.AddRange(retained);
                    document.Blocks.Add(paragraph);
                }

                var text = new TextRange(document.ContentStart, document.ContentEnd).Text;
                if (text.Length > MaximumTextCharacters)
                {
                    // Leave space for the end of the paragraph; only fall back to plain text when the limit is exceeded, retaining the latest text and complete Unicode characters.
                    var start = text.Length - (MaximumTextCharacters - 2);
                    if (char.IsLowSurrogate(text[start]) && start > 0 && char.IsHighSurrogate(text[start - 1])) start++;
                    document.Blocks.Clear();
                    document.Blocks.Add(new Paragraph(new Run(text[start..])));
                }
            }
            finally { _box.EndChange(); }
            _box.ScrollToEnd();
        }
        finally { _maintaining = false; }
    }

    /// <summary>Unsubscribe and cancel the only to-do when the window is closed, and the late callback will also check the released status. </summary>
    public void Dispose()
    {
        _box.Dispatcher.VerifyAccess();
        if (_disposed) return;
        _disposed = true;
        _box.TextChanged -= OnTextChanged;
        _pending?.Abort();
        _pending = null;
    }
}
