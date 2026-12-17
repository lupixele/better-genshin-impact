using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;

namespace BetterGenshinImpact.ViewModel.Controls;

/// <summary>Inventory row collection; notified only once when loading the entire table to avoid triggering sorting, layout and separator calculations row by row. </summary>
public sealed class AccountRecordsInventoryRows : ObservableCollection<AccountRecordsInventoryRow>
{
    /// <summary>Batch replace content on the UI thread, preserving the identity of the collection and its sorted and filtered views. </summary>
    public void ReplaceAll(IEnumerable<AccountRecordsInventoryRow> rows)
    {
        // Complete the enumeration first, the compatible source is the current collection, and avoid leaving half a table if the enumeration fails.
        var snapshot = rows.ToArray();
        CheckReentrancy();
        Items.Clear();
        foreach (var row in snapshot) Items.Add(row);
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
