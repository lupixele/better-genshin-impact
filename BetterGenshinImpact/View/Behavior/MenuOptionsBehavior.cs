using System.Collections;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using BetterGenshinImpact.ViewModel.Windows;
using Microsoft.Xaml.Behaviors;

namespace BetterGenshinImpact.View.Behavior;

/// <summary>
/// Generates menu items by <see cref="GuideMenuOption"/> list, usable in submenus of ContextMenu or MenuItem.
/// Menu items are created directly as MenuItem elements, inheriting the theme's implicit styles and not requiring ItemContainerStyle
/// </summary>
public sealed class MenuOptionsBehavior : Behavior<ItemsControl>
{
    /// <summary>
    /// Menu option list (rebuilt when the list changes when implementing INotifyCollectionChanged)
    /// </summary>
    public static readonly DependencyProperty OptionsProperty =
        DependencyProperty.Register(nameof(Options), typeof(IEnumerable), typeof(MenuOptionsBehavior),
            new PropertyMetadata(null, OnOptionsChanged));

    /// <summary>
    /// List of menu options
    /// </summary>
    public IEnumerable? Options
    {
        get => (IEnumerable?)GetValue(OptionsProperty);
        set => SetValue(OptionsProperty, value);
    }

    /// <inheritdoc />
    protected override void OnAttached()
    {
        base.OnAttached();
        Rebuild();
    }

    /// <summary>
    /// List object changes: Subscribe to a new list instead
    /// </summary>
    private static void OnOptionsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var behavior = (MenuOptionsBehavior)d;
        if (e.OldValue is INotifyCollectionChanged oldCollection)
        {
            oldCollection.CollectionChanged -= behavior.OnCollectionChanged;
        }

        if (e.NewValue is INotifyCollectionChanged newCollection)
        {
            newCollection.CollectionChanged += behavior.OnCollectionChanged;
        }

        behavior.Rebuild();
    }

    /// <summary>
    /// List content changes: Rebuild submenu
    /// </summary>
    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        Rebuild();
    }

    /// <summary>
    /// Rebuild submenu items with current list
    /// </summary>
    private void Rebuild()
    {
        if (AssociatedObject is not { } menu)
        {
            return;
        }

        menu.Items.Clear();
        if (Options is null)
        {
            return;
        }

        foreach (var item in Options)
        {
            if (item is not GuideMenuOption option)
            {
                continue;
            }

            menu.Items.Add(new MenuItem
            {
                Header = option.DisplayText,
                Command = option.Command,
                CommandParameter = option,
                IsChecked = option.IsChecked,
                IsEnabled = option.IsEnabled,
                ToolTip = string.IsNullOrEmpty(option.Detail) ? null : option.Header,
            });
        }
    }
}
