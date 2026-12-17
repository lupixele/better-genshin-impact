using BetterGenshinImpact.GameTask.KeyMacro.Script;
using System.Windows;
using System.Windows.Input;
using Vanara.PInvoke;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using TextBox = Wpf.Ui.Controls.TextBox;

namespace BetterGenshinImpact.View.Controls.KeyMacro;

/// <summary>
/// Capture the input box of a single keyboard key: after gaining focus, press any key to complete the capture, display the human-readable name, and bind the value to the key name in the key macro script.
/// Mouse keys are selected by mouse class steps and are not captured here
/// </summary>
public class KeyCaptureBox : TextBox
{
    /// <summary>
    /// The captured key name (canonical name, such as e, lshift), empty string means not set
    /// </summary>
    public static readonly DependencyProperty KeyNameProperty = DependencyProperty.Register(
        nameof(KeyName),
        typeof(string),
        typeof(KeyCaptureBox),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, _) => ((KeyCaptureBox)d).UpdateText()));

    /// <summary>
    /// Captured key name
    /// </summary>
    public string KeyName
    {
        get => (string)GetValue(KeyNameProperty);
        set => SetValue(KeyNameProperty, value);
    }

    /// <summary>
    /// Create capture box
    /// </summary>
    public KeyCaptureBox()
    {
        IsReadOnly = true;
        IsReadOnlyCaretVisible = false;
        IsUndoEnabled = false;
        // The clear button will directly rewrite the display text, which conflicts with the capture logic.
        ClearButtonEnabled = false;
        if (ContextMenu is not null)
        {
            ContextMenu.Visibility = Visibility.Collapsed;
        }

        UpdateText();
    }

    /// <summary>
    /// Prompt key press when getting focus
    /// </summary>
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        Text = "Please press the button...";
    }

    /// <summary>
    /// Restore current keystroke when focus is lost
    /// </summary>
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        UpdateText();
    }

    /// <summary>
    /// Capture keystrokes. Tab, Esc, etc. are also captured as normal keys and do not move the focus
    /// </summary>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        e.Handled = true;
        var key = e.Key switch
        {
            Key.System => e.SystemKey,
            Key.ImeProcessed => e.ImeProcessedKey,
            Key.DeadCharProcessed => e.DeadCharProcessedKey,
            _ => e.Key
        };
        if (key == Key.None)
        {
            return;
        }

        var vk = (User32.VK)KeyInterop.VirtualKeyFromKey(key);
        if (vk == 0)
        {
            return;
        }

        KeyName = KeyMacroKeys.GetName(vk);
        UpdateText();
        // After capturing, return the focus to the outer layer to avoid overwriting it again the next time you press the key.
        MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
    }

    /// <summary>
    /// Displays the human-readable name of the current key
    /// </summary>
    private void UpdateText()
    {
        if (IsKeyboardFocused)
        {
            return;
        }

        Text = string.IsNullOrEmpty(KeyName)
            ? "click back button"
            : KeyMacroKeys.TryParseKey(KeyName, out var vk) ? KeyMacroKeys.GetDisplayName(vk) : KeyName;
    }
}
