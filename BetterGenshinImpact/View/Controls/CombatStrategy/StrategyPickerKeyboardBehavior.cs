using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using BetterGenshinImpact.ViewModel.Controls.CombatStrategy;
using Microsoft.Xaml.Behaviors;

namespace BetterGenshinImpact.View.Controls.CombatStrategy;

/// <summary>The direction keys, return and confirmation interactions of the two-column strategy menu, the focus logic does not enter the ViewModel. </summary>
public sealed class StrategyPickerKeyboardBehavior : Behavior<FrameworkElement>
{
    /// <summary>Listen to panel keyboard events. </summary>
    protected override void OnAttached() => AssociatedObject.PreviewKeyDown += OnKeyDown;
    /// <summary> Release event when uninstalling. </summary>
    protected override void OnDetaching() => AssociatedObject.PreviewKeyDown -= OnKeyDown;
    /// <summary> Navigate by the current position of the menu; the text input box retains its own direction keys and backspace. </summary>
    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (AssociatedObject.DataContext is not CombatStrategyPickerViewModel vm) return;
        var categories = PopupScrollIsolationBehavior.FindNamed<ListBox>(AssociatedObject, "CategoryList");
        var inCategories = categories?.IsKeyboardFocusWithin == true;
        // The sort drop-down box processes its own Esc/arrow keys/confirmation first to avoid mistaking Enter for the selection strategy.
        if (HasComboBoxAncestor(Keyboard.FocusedElement as DependencyObject)) return;
        if (e.Key == Key.Escape) { vm.EscapeCommand.Execute(null); e.Handled = true; return; }
        if (inCategories && e.Key == Key.Right)
        {
            FrameworkElement? target = PopupScrollIsolationBehavior.FindNamed<TextBox>(AssociatedObject, "SearchInput")
                ?? (FrameworkElement?)PopupScrollIsolationBehavior.FindNamed<ListBox>(AssociatedObject, "ScopeList");
            if (target != null) Keyboard.Focus(target);
            else PopupScrollIsolationBehavior.FindNamed<ContentControl>(AssociatedObject, "CategoryContent")?.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            e.Handled = true;
            return;
        }
        if (!inCategories && (e.Key is Key.Down or Key.Enter) && Keyboard.FocusedElement is TextBox)
        {
            var list = PopupScrollIsolationBehavior.FindNamed<ListBox>(AssociatedObject, "EntryList");
            if (list != null)
            {
                if (list.SelectedIndex < 0 && list.Items.Count > 0) list.SelectedIndex = 0;
                FocusSelectedItem(list);
                e.Handled = true;
                return;
            }
        }
        if (inCategories || Keyboard.FocusedElement is TextBoxBase or ButtonBase or ComboBox) return;
        if (e.Key is Key.Left or Key.Back)
        {
            if (vm.SelectedCategory is StrategyBrowserViewModel browser && browser.FolderRelativePath.Length > 0 && !browser.IsSearching)
            {
                browser.GoUp();
                FocusSelectedItem(PopupScrollIsolationBehavior.FindNamed<ListBox>(AssociatedObject, "EntryList"));
            }
            else categories?.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter || e.Key == Key.Right)
        {
            if (vm.SelectedCategory is StrategyBrowserViewModel browser && browser.SelectedEntry is { } entry
                && (e.Key == Key.Enter || entry.Node.IsFolder))
            {
                browser.Enter(entry);
                if (entry.Node.IsFolder) FocusSelectedItem(PopupScrollIsolationBehavior.FindNamed<ListBox>(AssociatedObject, "EntryList"));
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && vm.SelectedCategory is AutoMatchCategoryViewModel auto)
            {
                auto.SelectCommand.Execute(auto.SelectedScope);
                e.Handled = true;
            }
        }
    }
    /// <summary>Recognize the internal focus of the sort box and its drop-down items, retaining the control's native keyboard behavior. </summary>
    private static bool HasComboBoxAncestor(DependencyObject? element)
    {
        while (element != null)
        {
            if (element is ComboBox or ComboBoxItem) return true;
            element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
        }
        return false;
    }

    /// <summary>After the directory is rebuilt, the focus is given to the actual row container, and the arrow keys can continue navigation. </summary>
    private static void FocusSelectedItem(ListBox? list)
    {
        if (list == null) return;
        if (list.SelectedIndex < 0 && list.Items.Count > 0) list.SelectedIndex = 0;
        list.UpdateLayout();
        if (list.SelectedItem is { } selected && list.ItemContainerGenerator.ContainerFromItem(selected) is ListBoxItem item) item.Focus();
        else list.Focus();
    }
}
