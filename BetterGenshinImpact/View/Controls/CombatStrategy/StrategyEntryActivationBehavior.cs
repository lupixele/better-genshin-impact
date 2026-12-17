using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BetterGenshinImpact.ViewModel.Controls.CombatStrategy;
using Microsoft.Xaml.Behaviors;

namespace BetterGenshinImpact.View.Controls.CombatStrategy;

/// <summary>When clicking a list row to select or enter, keyboard movement does not directly rewrite the policy; the selected row automatically scrolls to the visible area. </summary>
public sealed class StrategyEntryActivationBehavior : Behavior<ListBox>
{
    /// <summary>Hook click and selection changes. </summary>
    protected override void OnAttached()
    {
        AssociatedObject.PreviewMouseLeftButtonUp += OnMouseUp;
        AssociatedObject.SelectionChanged += OnSelectionChanged;
        AssociatedObject.Loaded += OnLoaded;
        AssociatedObject.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnScrollChanged));
    }
    /// <summary>Paired cleanup list events. </summary>
    protected override void OnDetaching()
    {
        AssociatedObject.PreviewMouseLeftButtonUp -= OnMouseUp;
        AssociatedObject.SelectionChanged -= OnSelectionChanged;
        AssociatedObject.Loaded -= OnLoaded;
        AssociatedObject.RemoveHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnScrollChanged));
    }
    /// <summary>Scroll to the current strategy when the list is first generated. </summary>
    private void OnLoaded(object sender, RoutedEventArgs e) => ScrollCurrent();
    /// <summary>Scroll to current line when entry is rebuilt or keyboard moved. </summary>
    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => ScrollCurrent();
    /// <summary>Supplement metadata for visible entries when the list is scrolled by row; files are not read at the UI layer. </summary>
    private void OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (AssociatedObject.DataContext is StrategyBrowserViewModel browser
            && (e.VerticalChange != 0 || e.ViewportHeightChange != 0) && e.ViewportHeight > 0)
            browser.RequestMetadata((int)Math.Floor(e.VerticalOffset), (int)Math.Ceiling(e.ViewportHeight) + 1);
    }
    /// <summary>Keeps the current row visible. </summary>
    private void ScrollCurrent()
    {
        if (AssociatedObject.SelectedItem is { } item) AssociatedObject.ScrollIntoView(item);
    }
    /// <summary>Only responds to row content. Clicks on scroll bars and blank areas will not be selected. </summary>
    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        var source = e.OriginalSource as DependencyObject;
        while (source != null && source is not ListBoxItem && source != AssociatedObject)
            source = source is Visual ? VisualTreeHelper.GetParent(source) : LogicalTreeHelper.GetParent(source);
        if (source is not ListBoxItem item) return;
        if (AssociatedObject.DataContext is StrategyBrowserViewModel browser) browser.EnterCommand.Execute(item.DataContext as StrategyEntryViewModel);
        else if (AssociatedObject.DataContext is AutoMatchCategoryViewModel auto) auto.SelectCommand.Execute(item.DataContext as AutoMatchScopeViewModel);
        e.Handled = true;
    }
}
