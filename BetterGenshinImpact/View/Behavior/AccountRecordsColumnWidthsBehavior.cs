using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Xaml.Behaviors;

namespace BetterGenshinImpact.View.Behavior;

/// <summary>Save the initial column width of the table and respond to the recovery signal of paging sharing for all account records. </summary>
public sealed class AccountRecordsColumnWidthsBehavior : Behavior<DataGrid>
{
    /// <summary>The declared column width when displayed for the first time to avoid repeated maintenance of width constants. </summary>
    private readonly Dictionary<DataGridColumn, DataGridLength> _defaults = [];
    /// <summary>The last recovery signal processed, hidden paging will be restored when reloading. </summary>
    private int _appliedVersion;
    /// <summary>Restore signal that is uniformly incremented by the page. </summary>
    public static readonly DependencyProperty ResetVersionProperty = DependencyProperty.Register(
        nameof(ResetVersion), typeof(int), typeof(AccountRecordsColumnWidthsBehavior),
        new PropertyMetadata(0, (sender, _) => ((AccountRecordsColumnWidthsBehavior)sender).Restore()));
    /// <summary>Bind the recovery signal of the page. </summary>
    public int ResetVersion
    {
        get => (int)GetValue(ResetVersionProperty);
        set => SetValue(ResetVersionProperty, value);
    }

    /// <summary>The default width is recorded after the column declaration is completed. </summary>
    protected override void OnAttached()
    {
        base.OnAttached();
        AssociatedObject.Loaded += OnLoaded;
        if (AssociatedObject.IsLoaded) OnLoaded(AssociatedObject, new RoutedEventArgs());
    }

    /// <summary>Recorded for the first time, subsequent loads only process recovery signals that have not yet been applied. </summary>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        foreach (var column in AssociatedObject.Columns)
            _defaults.TryAdd(column, column.Width);
        Restore();
    }

    /// <summary>Restore column widths without modifying display order, sorting, or selected rows. </summary>
    private void Restore()
    {
        if (_defaults.Count == 0 || _appliedVersion == ResetVersion) return;
        foreach (var pair in _defaults) pair.Key.SetCurrentValue(DataGridColumn.WidthProperty, pair.Value);
        _appliedVersion = ResetVersion;
    }

    /// <summary>Release view event reference. </summary>
    protected override void OnDetaching()
    {
        AssociatedObject.Loaded -= OnLoaded;
        _defaults.Clear();
        base.OnDetaching();
    }
}
