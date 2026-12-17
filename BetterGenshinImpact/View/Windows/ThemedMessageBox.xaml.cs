using System;
using System.Threading.Tasks;
using System.Windows;
using BetterGenshinImpact.Helpers.Ui;
using Wpf.Ui.Controls;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxResult = System.Windows.MessageBoxResult;

namespace BetterGenshinImpact.View.Windows;

/// <summary>
/// Message dialog box with background following theme, compatible with old MessageBox API
/// </summary>
public partial class ThemedMessageBox : FluentWindow
{
    private MessageBoxResult _result;
    private MessageBoxButton _buttonType;

    /// <summary>
    /// Message box icon type
    /// </summary>
    public enum MessageBoxIcon
    {
        None,
        Information,
        Warning,
        Error,
        Question,
        Success
    }

    /// <summary>
    /// Initialize theme color message dialog box
    /// </summary>
    private ThemedMessageBox()
    {
        InitializeComponent();

        // Register event
        SourceInitialized += OnSourceInitialized;
        Closed += OnClosed;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        WindowHelper.TryApplySystemBackdrop(this);
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        // If no result is explicitly set, returns the default close result based on the button type.
        if (_result == MessageBoxResult.None)
        {
            _result = _buttonType switch
            {
                MessageBoxButton.OK => MessageBoxResult.OK,
                MessageBoxButton.OKCancel => MessageBoxResult.Cancel,
                MessageBoxButton.YesNo => MessageBoxResult.No,
                MessageBoxButton.YesNoCancel => MessageBoxResult.Cancel,
                _ => MessageBoxResult.None
            };
        }
    }

    /// <summary>
    /// Show dialog box and return results
    /// </summary>
    private MessageBoxResult ShowDialogWithResult()
    {
        _result = MessageBoxResult.None;
        ShowDialog();
        return _result;
    }

    private void PrimaryButton_Click(object sender, RoutedEventArgs e)
    {
        // Returns the correct primary button result based on the button type
        _result = _buttonType switch
        {
            MessageBoxButton.OK => MessageBoxResult.OK,
            MessageBoxButton.OKCancel => MessageBoxResult.OK,
            MessageBoxButton.YesNo => MessageBoxResult.Yes,
            MessageBoxButton.YesNoCancel => MessageBoxResult.Yes,
            _ => MessageBoxResult.OK
        };
        Close();
    }

    private void SecondaryButton_Click(object sender, RoutedEventArgs e)
    {
        // Returns the correct secondary button result based on the button type
        _result = _buttonType switch
        {
            MessageBoxButton.OKCancel => MessageBoxResult.Cancel,
            MessageBoxButton.YesNo => MessageBoxResult.No,
            MessageBoxButton.YesNoCancel => MessageBoxResult.No,
            _ => MessageBoxResult.Cancel
        };
        Close();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        // Close button only shows when YesNoCancel, always returns Cancel
        _result = MessageBoxResult.Cancel;
        Close();
    }

    /// <summary>
    /// Show custom message box
    /// </summary>
    /// <param name="content">Message content</param>
    /// <param name="title">Title</param>
    /// <param name="button">Button Type</param>
    /// <param name="icon">Icon Type</param>
    /// <param name="defaultResult">Default result</param>
    /// <param name="owner">Parent window</param>
    /// <returns>Results selected by user</returns>
    /// <remarks>
    /// This method must be called on the UI thread. It blocks the calling thread until the user closes the dialog box.
    /// Dialogs are displayed using ShowDialog(), which internally creates a nested message loop to handle user interaction.
    /// If you need to call from a non-UI thread, use the ShowAsync method.
    /// </remarks>
    public static MessageBoxResult Show(
        string content,
        string title = "hint",
        MessageBoxButton button = MessageBoxButton.OK,
        MessageBoxIcon icon = MessageBoxIcon.Information,
        MessageBoxResult defaultResult = MessageBoxResult.None,
        Window? owner = null)
    {
        var messageBox = new ThemedMessageBox
        {
            Title = title
        };

        // To set the parent window, you need to prevent yourself from being set as the parent window and handle the situation when MainWindow is not initialized.
        if (owner != null && owner != messageBox)
        {
            messageBox.Owner = owner;
        }
        else if (Application.Current?.MainWindow != null && Application.Current.MainWindow != messageBox)
        {
            messageBox.Owner = Application.Current.MainWindow;
        }

        // Set message content
        messageBox.MessageTextBlock.Text = content;

        // settings icon
        SetIcon(messageBox, icon);

        // Set button and save button type
        messageBox._buttonType = button;
        SetButtons(messageBox, button);
        SetDefaultButton(messageBox, defaultResult);

        var result = messageBox.ShowDialogWithResult();
        return result == MessageBoxResult.None ? defaultResult : result;
    }

    /// <summary>The explicit default determines both Enter and initial focus; retains the original behavior when not specified. </summary>
    private static void SetDefaultButton(ThemedMessageBox messageBox, MessageBoxResult defaultResult)
    {
        var target = defaultResult switch
        {
            MessageBoxResult.OK or MessageBoxResult.Yes => messageBox.PrimaryButton,
            MessageBoxResult.No => messageBox.SecondaryButton,
            MessageBoxResult.Cancel when messageBox._buttonType == MessageBoxButton.YesNoCancel => messageBox.CloseButton,
            MessageBoxResult.Cancel => messageBox.SecondaryButton,
            _ => null
        };
        if (target is not { Visibility: Visibility.Visible }) return;
        target.IsDefault = true;
        messageBox.ContentRendered += (_, _) => target.Focus();
    }

    /// <summary>
    /// Display theme color message box asynchronously
    /// </summary>
    /// <param name="content">Message content</param>
    /// <param name="title">Title</param>
    /// <param name="button">Button Type</param>
    /// <param name="icon">Icon Type</param>
    /// <param name="defaultResult">Default result</param>
    /// <param name="owner">Parent window</param>
    /// <returns>Task</returns> of user selection result
    /// <remarks>
    /// This method can be called safely from any thread. It schedules the display of the dialog box to the UI thread,
    /// And returns a Task so that the caller can await a user response.
    /// It is recommended to use this method in an asynchronous context to avoid blocking the calling thread.
    /// </remarks>
    public static Task<MessageBoxResult> ShowAsync(
        string content,
        string title = "hint",
        MessageBoxButton button = MessageBoxButton.OK,
        MessageBoxIcon icon = MessageBoxIcon.Information,
        MessageBoxResult defaultResult = MessageBoxResult.None,
        Window? owner = null)
    {
        return Application.Current.Dispatcher.InvokeAsync(() =>
            Show(content, title, button, icon, defaultResult, owner)).Task;
    }

    /// <summary>
    /// settings icon
    /// </summary>
    private static void SetIcon(ThemedMessageBox messageBox, MessageBoxIcon icon)
    {
        if (icon == MessageBoxIcon.None)
        {
            messageBox.MessageIcon.Visibility = Visibility.Collapsed;
            messageBox.TitleBar.Icon = null;
            return;
        }

        var symbol = icon switch
        {
            MessageBoxIcon.Information => SymbolRegular.Info24,
            MessageBoxIcon.Warning => SymbolRegular.Warning24,
            MessageBoxIcon.Error => SymbolRegular.ErrorCircle24,
            MessageBoxIcon.Question => SymbolRegular.QuestionCircle24,
            MessageBoxIcon.Success => SymbolRegular.CheckmarkCircle24,
            _ => SymbolRegular.Info24
        };

        messageBox.MessageIcon.Symbol = symbol;
        messageBox.TitleBar.Icon = new SymbolIcon(symbol);

        var colorKey = icon switch
        {
            MessageBoxIcon.Information => "SystemFillColorAttentionBrush",
            MessageBoxIcon.Warning => "SystemFillColorCautionBrush",
            MessageBoxIcon.Error => "SystemFillColorCriticalBrush",
            MessageBoxIcon.Question => "SystemFillColorNeutralBrush",
            MessageBoxIcon.Success => "SystemFillColorSuccessBrush",
            _ => "SystemFillColorAttentionBrush"
        };

        if (Application.Current != null)
        {
            var brush = Application.Current.TryFindResource(colorKey) as System.Windows.Media.Brush;
            if (brush != null)
            {
                messageBox.MessageIcon.Foreground = brush;
                messageBox.TitleBar.Icon.Foreground = brush;
            }
        }
    }

    private static void SetButtons(ThemedMessageBox messageBox, MessageBoxButton button)
    {
        switch (button)
        {
            case MessageBoxButton.OK:
                messageBox.PrimaryButton.Content = "OK";
                messageBox.PrimaryButton.Visibility = Visibility.Visible;
                break;

            case MessageBoxButton.OKCancel:
                messageBox.PrimaryButton.Content = "OK";
                messageBox.PrimaryButton.Visibility = Visibility.Visible;
                messageBox.SecondaryButton.Content = "Cancel";
                messageBox.SecondaryButton.Visibility = Visibility.Visible;
                break;

            case MessageBoxButton.YesNo:
                messageBox.PrimaryButton.Content = "Yes";
                messageBox.PrimaryButton.Visibility = Visibility.Visible;
                messageBox.SecondaryButton.Content = "No";
                messageBox.SecondaryButton.Visibility = Visibility.Visible;
                break;

            case MessageBoxButton.YesNoCancel:
                messageBox.PrimaryButton.Content = "Yes";
                messageBox.PrimaryButton.Visibility = Visibility.Visible;
                messageBox.SecondaryButton.Content = "No";
                messageBox.SecondaryButton.Visibility = Visibility.Visible;
                messageBox.CloseButton.Content = "Cancel";
                messageBox.CloseButton.Visibility = Visibility.Visible;
                break;
        }
    }

    #region Error 方法

    /// <summary>
    /// Show error message box (synchronous, blocking call)
    /// </summary>
    public static void Error(string message, string title = "mistake") =>
        Show(message, title, MessageBoxButton.OK, MessageBoxIcon.Error);

    public static MessageBoxResult Error(string message, string title, MessageBoxButton button, MessageBoxResult defaultResult = MessageBoxResult.None) =>
        Show(message, title, button, MessageBoxIcon.Error, defaultResult);

    public static Task<MessageBoxResult> ErrorAsync(string message, string title = "mistake") =>
        ShowAsync(message, title, MessageBoxButton.OK, MessageBoxIcon.Error);

    public static Task<MessageBoxResult> ErrorAsync(string message, string title, MessageBoxButton button, MessageBoxResult defaultResult = MessageBoxResult.None) =>
        ShowAsync(message, title, button, MessageBoxIcon.Error, defaultResult);

    #endregion

    #region Warning 方法

    /// <summary>
    /// Show warning message box (synchronous, blocking calls)
    /// </summary>
    public static void Warning(string message, string title = "warn") =>
        Show(message, title, MessageBoxButton.OK, MessageBoxIcon.Warning);

    public static MessageBoxResult Warning(string message, string title, MessageBoxButton button, MessageBoxResult defaultResult = MessageBoxResult.None) =>
        Show(message, title, button, MessageBoxIcon.Warning, defaultResult);

    public static Task<MessageBoxResult> WarningAsync(string message, string title = "warn") =>
        ShowAsync(message, title, MessageBoxButton.OK, MessageBoxIcon.Warning);

    public static Task<MessageBoxResult> WarningAsync(string message, string title, MessageBoxButton button, MessageBoxResult defaultResult = MessageBoxResult.None) =>
        ShowAsync(message, title, button, MessageBoxIcon.Warning, defaultResult);

    #endregion

    #region Information 方法

    /// <summary>
    /// Show information message box (synchronous, blocking call)
    /// </summary>
    public static void Information(string message, string title = "information") =>
        Show(message, title, MessageBoxButton.OK, MessageBoxIcon.Information);

    public static MessageBoxResult Information(string message, string title, MessageBoxButton button, MessageBoxResult defaultResult = MessageBoxResult.None) =>
        Show(message, title, button, MessageBoxIcon.Information, defaultResult);

    public static Task<MessageBoxResult> InformationAsync(string message, string title = "information") =>
        ShowAsync(message, title, MessageBoxButton.OK, MessageBoxIcon.Information);

    public static Task<MessageBoxResult> InformationAsync(string message, string title, MessageBoxButton button, MessageBoxResult defaultResult = MessageBoxResult.None) =>
        ShowAsync(message, title, button, MessageBoxIcon.Information, defaultResult);

    #endregion

    #region Success 方法

    /// <summary>
    /// Show success message box (synchronous, blocking call)
    /// </summary>
    public static void Success(string message, string title = "success") =>
        Show(message, title, MessageBoxButton.OK, MessageBoxIcon.Success);

    public static MessageBoxResult Success(string message, string title, MessageBoxButton button, MessageBoxResult defaultResult = MessageBoxResult.None) =>
        Show(message, title, button, MessageBoxIcon.Success, defaultResult);

    public static Task<MessageBoxResult> SuccessAsync(string message, string title = "success") =>
        ShowAsync(message, title, MessageBoxButton.OK, MessageBoxIcon.Success);

    public static Task<MessageBoxResult> SuccessAsync(string message, string title, MessageBoxButton button, MessageBoxResult defaultResult = MessageBoxResult.None) =>
        ShowAsync(message, title, button, MessageBoxIcon.Success, defaultResult);

    #endregion

    #region Question 方法

    public static MessageBoxResult Question(string message, string title, MessageBoxButton button, MessageBoxResult defaultResult = MessageBoxResult.None) =>
        Show(message, title, button, MessageBoxIcon.Question, defaultResult);

    public static Task<MessageBoxResult> QuestionAsync(string message, string title = "Confirm") =>
        ShowAsync(message, title, MessageBoxButton.YesNo, MessageBoxIcon.Question);

    public static Task<MessageBoxResult> QuestionAsync(string message, string title, MessageBoxButton button, MessageBoxResult defaultResult = MessageBoxResult.None) =>
        ShowAsync(message, title, button, MessageBoxIcon.Question, defaultResult);

    #endregion
}
