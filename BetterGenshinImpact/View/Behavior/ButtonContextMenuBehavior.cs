using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using Microsoft.Xaml.Behaviors;

namespace BetterGenshinImpact.View.Behavior;

/// <summary>
/// When left-clicking a button, open its ContextMenu below the button, and execute commands before opening and after closing (used to prepare menu content and keep the window bar displayed)
/// </summary>
public sealed class ButtonContextMenuBehavior : Behavior<ButtonBase>
{
    /// <summary>
    /// Command to execute before opening menu
    /// </summary>
    public static readonly DependencyProperty OpeningCommandProperty =
        DependencyProperty.Register(nameof(OpeningCommand), typeof(ICommand), typeof(ButtonContextMenuBehavior));

    /// <summary>
    /// Command executed after menu is closed
    /// </summary>
    public static readonly DependencyProperty ClosedCommandProperty =
        DependencyProperty.Register(nameof(ClosedCommand), typeof(ICommand), typeof(ButtonContextMenuBehavior));

    /// <summary>
    /// Command to execute before opening menu
    /// </summary>
    public ICommand? OpeningCommand
    {
        get => (ICommand?)GetValue(OpeningCommandProperty);
        set => SetValue(OpeningCommandProperty, value);
    }

    /// <summary>
    /// Command executed after menu is closed
    /// </summary>
    public ICommand? ClosedCommand
    {
        get => (ICommand?)GetValue(ClosedCommandProperty);
        set => SetValue(ClosedCommandProperty, value);
    }

    /// <summary>
    /// The menu currently subscribed to the close event
    /// </summary>
    private ContextMenu? _menu;

    /// <inheritdoc />
    protected override void OnAttached()
    {
        base.OnAttached();
        AssociatedObject.Click += OnClick;
        // The right click is processed the same as the left click to avoid the system's default opening method bypassing the preparation command.
        AssociatedObject.ContextMenuOpening += OnContextMenuOpening;
    }

    /// <inheritdoc />
    protected override void OnDetaching()
    {
        AssociatedObject.Click -= OnClick;
        AssociatedObject.ContextMenuOpening -= OnContextMenuOpening;
        DetachMenu();
        base.OnDetaching();
    }

    /// <summary>
    /// Left click: Open menu
    /// </summary>
    private void OnClick(object sender, RoutedEventArgs e)
    {
        Open();
    }

    /// <summary>
    /// Right click: Change to the same opening method as the left click
    /// </summary>
    private void OnContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        e.Handled = true;
        Open();
    }

    /// <summary>
    /// Open the menu below the button after executing the prepare command
    /// </summary>
    private void Open()
    {
        if (AssociatedObject.ContextMenu is not { } menu || menu.IsOpen)
        {
            return;
        }

        EnsureMenuDataContext(menu);
        if (OpeningCommand is { } opening && opening.CanExecute(null))
        {
            opening.Execute(null);
        }

        DetachMenu();
        _menu = menu;
        menu.Closed += OnMenuClosed;
        menu.PlacementTarget = AssociatedObject;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    /// <summary>
    /// Fixed binding the menu's DataContext to the button's DataContext.
    /// By default, ContextMenu only inherits DataContext during opening and becomes null when closing; the menu item list is then cleared.
    /// The menu items rebuilt during the pop-up process when opened next time will not inherit the text color of the menu and will be displayed in the default black.
    /// Fixed menu items only updated by prepare command before opening and not rebuilt during popup process
    /// </summary>
    private void EnsureMenuDataContext(ContextMenu menu)
    {
        if (BindingOperations.GetBindingExpression(menu, FrameworkElement.DataContextProperty) is not null)
        {
            return;
        }

        BindingOperations.SetBinding(menu, FrameworkElement.DataContextProperty,
            new Binding(nameof(FrameworkElement.DataContext)) { Source = AssociatedObject });
    }

    /// <summary>
    /// Menu close: execute the close command
    /// </summary>
    private void OnMenuClosed(object sender, RoutedEventArgs e)
    {
        DetachMenu();
        if (ClosedCommand is { } closed && closed.CanExecute(null))
        {
            closed.Execute(null);
        }
    }

    /// <summary>
    /// Unsubscribe from menu close event
    /// </summary>
    private void DetachMenu()
    {
        if (_menu is { } menu)
        {
            menu.Closed -= OnMenuClosed;
            _menu = null;
        }
    }
}
