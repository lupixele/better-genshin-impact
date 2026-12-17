using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Xaml.Behaviors;
using System.ComponentModel;
using System.Windows.Data;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Linq;
using BetterGenshinImpact.ViewModel.Controls;

namespace BetterGenshinImpact.View.Behavior;

/// <summary>Processes right-click row selection, double-click details and top priority column sorting, while retaining other menu and keyboard operations. </summary>
public sealed class AccountRecordsRowSelectionBehavior : Behavior<DataGrid>
{
    /// <summary>Open read-only details when double-clicking on an item row. </summary>
    public static readonly DependencyProperty OpenDetailsCommandProperty = DependencyProperty.Register(
        nameof(OpenDetailsCommand), typeof(ICommand), typeof(AccountRecordsRowSelectionBehavior));

    /// <summary>Receive the item corresponding to the double-clicked row. </summary>
    public ICommand? OpenDetailsCommand
    {
        get => (ICommand?)GetValue(OpenDetailsCommandProperty);
        set => SetValue(OpenDetailsCommandProperty, value);
    }

    /// <summary>Listen to preview events and do not prevent the menu from continuing to open. </summary>
    protected override void OnAttached()
    {
        base.OnAttached();
        AssociatedObject.PreviewMouseRightButtonDown += SelectRow;
        AssociatedObject.Sorting += SortRows;
        AssociatedObject.MouseDoubleClick += OpenDetails;
    }

    /// <summary>Only handles double-clicking the data row with the left button, and the button retains its own interaction. </summary>
    private void OpenDetails(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.OriginalSource is not DependencyObject source) return;
        if (ItemsControl.ContainerFromElement(AssociatedObject, source) is not DataGridRow row) return;
        for (var current = source; current != null && current != row;)
        {
            if (current is ButtonBase) return;
            current = current is Visual ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current);
        }
        if (OpenDetailsCommand?.CanExecute(row.Item) != true) return;
        AssociatedObject.SelectedItem = row.Item;
        e.Handled = true;
        OpenDetailsCommand.Execute(row.Item);
    }

    /// <summary>Only process the data rows of this table and do not change the selection of blank areas. </summary>
    private void SelectRow(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(AssociatedObject, source) is DataGridRow row)
        {
            AssociatedObject.SelectedItem = row.Item;
            row.Focus();
        }
    }

    /// <summary>Top always takes priority; column sorting and Shift multi-column sorting are used within the group, and status sorting retains the light priority rule. </summary>
    private void SortRows(object sender, DataGridSortingEventArgs e)
    {
        // Keep the table header and sorting arrow when loading to avoid repeated sorting of row sets that have not been completely established.
        if (AssociatedObject.DataContext is AccountRecordsInventoryViewModel { IsLoading: true })
        {
            e.Handled = true;
            return;
        }
        var member = e.Column.SortMemberPath;
        if (string.IsNullOrEmpty(member)) return;
        e.Handled = true;
        var direction = e.Column.SortDirection == ListSortDirection.Ascending
            ? ListSortDirection.Descending : ListSortDirection.Ascending;
        var view = CollectionViewSource.GetDefaultView(AssociatedObject.ItemsSource);
        foreach (var row in view.SourceCollection.OfType<AccountRecordsInventoryRow>()) row.CaptureSortValues();
        var path = "SortValues." + member;
        var append = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        var sorts = append ? view.SortDescriptions.Where(sort => sort.PropertyName != "SortValues.Prior").ToList() : [];
        var index = sorts.FindIndex(sort => sort.PropertyName == path);
        if (index >= 0) sorts[index] = new SortDescription(path, direction);
        else
        {
            if (member == nameof(AccountRecordsInventoryRow.StateRank))
                sorts.Add(new SortDescription("SortValues.HasStatusLight", ListSortDirection.Descending));
            if (member == nameof(AccountRecordsInventoryRow.EarliestExpiration))
                sorts.Add(new SortDescription("SortValues.HasExpiration", ListSortDirection.Descending));
            sorts.Add(new SortDescription(path, direction));
        }
        if (member == nameof(AccountRecordsInventoryRow.StateRank) && !sorts.Any(sort => sort.PropertyName == "SortValues.RecordedAt"))
            sorts.Add(new SortDescription("SortValues.RecordedAt", ListSortDirection.Descending));
        using (view.DeferRefresh())
        {
            view.SortDescriptions.Clear();
            view.SortDescriptions.Add(new SortDescription("SortValues.Prior", ListSortDirection.Descending));
            foreach (var sort in sorts) view.SortDescriptions.Add(sort);
        }
        if (!append) foreach (var column in AssociatedObject.Columns) column.SortDirection = null;
        e.Column.SortDirection = direction;
    }

    /// <summary>Unreference the event. </summary>
    protected override void OnDetaching()
    {
        AssociatedObject.PreviewMouseRightButtonDown -= SelectRow;
        AssociatedObject.Sorting -= SortRows;
        AssociatedObject.MouseDoubleClick -= OpenDetails;
        base.OnDetaching();
    }
}
