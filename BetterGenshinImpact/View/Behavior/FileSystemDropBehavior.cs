using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using Microsoft.Xaml.Behaviors;

namespace BetterGenshinImpact.View.Behavior;

/// <summary>Convert Windows file drag-and-drop to a single-path command and provide drag-in highlighting and rejection reasons. </summary>
public sealed class FileSystemDropBehavior : Behavior<FrameworkElement>
{
    /// <summary>Receives a command for a file or directory path. </summary>
    public static readonly DependencyProperty CommandProperty = DependencyProperty.Register(
        nameof(Command), typeof(ICommand), typeof(FileSystemDropBehavior), new PropertyMetadata(null));
    /// <summary>Commands that report multiple drag-in and other errors to the view model. </summary>
    public static readonly DependencyProperty RejectedCommandProperty = DependencyProperty.Register(
        nameof(RejectedCommand), typeof(ICommand), typeof(FileSystemDropBehavior), new PropertyMetadata(null));
    /// <summary>Return the dependent properties dragged into the highlighted state to the view model. </summary>
    public static readonly DependencyProperty IsDraggingOverProperty = DependencyProperty.Register(
        nameof(IsDraggingOver), typeof(bool), typeof(FileSystemDropBehavior), new PropertyMetadata(false));

    /// <summary>Executed when a single path is successfully dragged; source type verification is left to the caller. </summary>
    public ICommand? Command
    {
        get => (ICommand?)GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }
    /// <summary>Executed when the drag and drop data is invalid, the parameter is user-oriented. </summary>
    public ICommand? RejectedCommand
    {
        get => (ICommand?)GetValue(RejectedCommandProperty);
        set => SetValue(RejectedCommandProperty, value);
    }
    /// <summary>A valid single file drag and drop currently stays within the target. </summary>
    public bool IsDraggingOver
    {
        get => (bool)GetValue(IsDraggingOverProperty);
        set => SetValue(IsDraggingOverProperty, value);
    }

    /// <summary>Read the only source path, multiple drag-ins must be re-selected by the user. </summary>
    public static string GetSinglePath(IReadOnlyList<string> paths)
    {
        if (paths.Count != 1) throw new ArgumentException("Only one repository directory or ZIP archive can be added at a time.");
        if (string.IsNullOrWhiteSpace(paths[0])) throw new ArgumentException("No valid file or directory path obtained.");
        return paths[0];
    }

    /// <summary>Listen to preview events so that buttons and text in the target can receive file drag and drop. </summary>
    protected override void OnAttached()
    {
        base.OnAttached();
        AssociatedObject.PreviewDragEnter += OnDragOver;
        AssociatedObject.PreviewDragOver += OnDragOver;
        AssociatedObject.PreviewDragLeave += OnDragLeave;
        AssociatedObject.PreviewDrop += OnDrop;
        AssociatedObject.IsEnabledChanged += OnIsEnabledChanged;
    }

    /// <summary>Release event subscriptions and hover state to avoid retaining closed windows. </summary>
    protected override void OnDetaching()
    {
        AssociatedObject.PreviewDragEnter -= OnDragOver;
        AssociatedObject.PreviewDragOver -= OnDragOver;
        AssociatedObject.PreviewDragLeave -= OnDragLeave;
        AssociatedObject.PreviewDrop -= OnDrop;
        AssociatedObject.IsEnabledChanged -= OnIsEnabledChanged;
        IsDraggingOver = false;
        base.OnDetaching();
    }

    /// <summary>Only idle targets, single paths and executable commands are displayed to allow dragging. </summary>
    private void OnDragOver(object sender, DragEventArgs args)
    {
        var paths = args.Data.GetData(DataFormats.FileDrop) as string[];
        var accepted = AssociatedObject.IsEnabled && paths is { Length: 1 }
            && Command?.CanExecute(paths[0]) == true;
        // Multiple drag-ins do not generate a Drop when the forbidden cursor is displayed, so the reason for rejection is directly stated during the hover phase.
        if (AssociatedObject.IsEnabled && paths is { Length: > 1 })
        {
            const string message = "Only one repository directory or ZIP archive can be added at a time.";
            if (RejectedCommand?.CanExecute(message) == true) RejectedCommand.Execute(message);
        }
        IsDraggingOver = accepted;
        args.Effects = accepted ? args.AllowedEffects & DragDropEffects.Copy : DragDropEffects.None;
        args.Handled = true;
    }

    /// <summary>The highlight is cleared after the mouse leaves the outer edge of the target and does not flicker when entering the sub-controls within the target. </summary>
    private void OnDragLeave(object sender, DragEventArgs args)
    {
        var position = args.GetPosition(AssociatedObject);
        if (position.X < 0 || position.Y < 0 || position.X >= AssociatedObject.ActualWidth
            || position.Y >= AssociatedObject.ActualHeight) IsDraggingOver = false;
        args.Handled = true;
    }

    /// <summary>Resolve a single path to the command; invalid drag and drop is reported in the window through independent commands. </summary>
    private void OnDrop(object sender, DragEventArgs args)
    {
        IsDraggingOver = false;
        args.Effects = DragDropEffects.None;
        args.Handled = true;
        if (!AssociatedObject.IsEnabled) return;
        string path;
        try
        {
            var paths = args.Data.GetData(DataFormats.FileDrop) as string[]
                ?? throw new ArgumentException("Please drag the warehouse directory or ZIP archive into the file explorer.");
            path = GetSinglePath(paths);
        }
        catch (ArgumentException ex)
        {
            if (RejectedCommand?.CanExecute(ex.Message) == true) RejectedCommand.Execute(ex.Message);
            return;
        }
        if (Command?.CanExecute(path) != true) return;
        args.Effects = args.AllowedEffects & DragDropEffects.Copy;
        Command.Execute(path);
    }

    /// <summary>Clear the drag-in highlight immediately when processing begins. </summary>
    private void OnIsEnabledChanged(object sender, DependencyPropertyChangedEventArgs args)
    {
        if (!AssociatedObject.IsEnabled) IsDraggingOver = false;
    }
}
