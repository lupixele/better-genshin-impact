using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using BetterGenshinImpact.GameTask.Common.Reward;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Pages.View;

/// <summary>
/// "Material Target" list editor on the independent task page: directly read and write the target collection in the configuration. An empty collection is equivalent to closing.
/// </summary>
public partial class TargetItemListEditorViewModel : ObservableObject
{
    /// <summary>
    /// A collection of material targets in the current mission configuration.
    /// </summary>
    public ObservableCollection<TargetItem> Items { get; }

    /// <summary>
    /// An optional bonus item for the current boss, Rift, or Leyline Flower type.
    /// </summary>
    public ObservableCollection<TargetItemOption> Choices { get; } = [];

    /// <summary>
    /// Material target rows currently subscribed to property changes.
    /// </summary>
    private readonly HashSet<TargetItem> _trackedItems = [];

    /// <summary>
    /// The last valid item name of each material target, used to intercept repeated selections.
    /// </summary>
    private readonly Dictionary<TargetItem, string> _lastValidNames = [];

    /// <summary>
    /// Reverting to repeated selections to prevent attribute changes from entering again.
    /// </summary>
    private bool _revertingDuplicate;

    /// <summary>
    /// Whether to enable material targets; clear the target collection when turned off, and retain at least one row when turned on.
    /// </summary>
    [ObservableProperty]
    private bool _isTargetModeEnabled;

    /// <summary>
    /// If you have just tried to select duplicate materials, the interface will display a prompt.
    /// </summary>
    [ObservableProperty]
    private bool _hasDuplicateAttempt;

    /// <summary>
    /// Are there optional bonus items?
    /// </summary>
    public bool HasChoices => Choices.Count > 0;

    /// <summary>
    /// If there are no optional reward items, the page will display an unavailable prompt.
    /// </summary>
    public bool IsUnavailable => !HasChoices;

    /// <summary>
    /// The target collection in the binding configuration; when the collection is not empty, it is considered to be enabled.
    /// </summary>
    /// <param name="items">A collection of material targets in the task configuration. </param>
    public TargetItemListEditorViewModel(ObservableCollection<TargetItem> items)
    {
        Items = items;
        Items.CollectionChanged += OnItemsCollectionChanged;
        SyncTrackedItems();
        RemoveDuplicateItems();
        _isTargetModeEnabled = items.Count > 0;
    }

    /// <summary>
    /// Update candidate items based on current boss, Rift, or Leyline Flower type, and remove targets that are no longer candidates.
    /// </summary>
    /// <param name="choices">New candidate items. </param>
    public void ApplyChoices(IReadOnlyList<TargetItemOption> choices)
    {
        ArgumentNullException.ThrowIfNull(choices);
        HasDuplicateAttempt = false;
        var allowed = choices.Select(x => x.Name).ToHashSet(StringComparer.Ordinal);

        // Remove targets that are not among the candidates first to avoid writing invalid targets back to empty names when replacing drop-down options.
        for (var i = Items.Count - 1; i >= 0; i--)
        {
            if (!allowed.Contains(Items[i].ItemName))
            {
                Items.RemoveAt(i);
            }
        }

        // Delta updates options and retains option instances that are still valid to prevent the ComboBox from clearing the selected value when resetting the options.
        for (var i = Choices.Count - 1; i >= 0; i--)
        {
            if (!allowed.Contains(Choices[i].Name))
            {
                Choices.RemoveAt(i);
            }
        }

        var existing = Choices.Select(x => x.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var choice in choices)
        {
            if (existing.Add(choice.Name))
            {
                Choices.Add(choice);
            }
        }

        OnPropertyChanged(nameof(HasChoices));
        OnPropertyChanged(nameof(IsUnavailable));
        AddCommand.NotifyCanExecuteChanged();

        // When the target is completely clipped by the candidate, the switch is turned off synchronously, maintaining the semantics of "turning off when the empty set is empty"
        if (Items.Count == 0 && IsTargetModeEnabled)
        {
            IsTargetModeEnabled = false;
        }
    }

    /// <summary>
    /// Turns the material target on or off; clears the target collection when closed.
    /// </summary>
    /// <param name="value"> Whether to enable material targets. </param>
    partial void OnIsTargetModeEnabledChanged(bool value)
    {
        if (!value)
        {
            if (Items.Count > 0)
            {
                Items.Clear();
            }

            HasDuplicateAttempt = false;
            AddCommand.NotifyCanExecuteChanged();
            return;
        }

        if (Items.Count == 0)
        {
            AddFirstAvailable();
        }
    }

    /// <summary>
    /// Adds an unused material target with quantity defaulting to 1.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanAdd))]
    private void Add()
    {
        AddFirstAvailable();
    }

    /// <summary>
    /// Deletes the specified material target; closes the material target after deleting the last row.
    /// </summary>
    /// <param name="item">The target to delete. </param>
    [RelayCommand]
    private void Remove(TargetItem? item)
    {
        if (item is null)
        {
            return;
        }

        Items.Remove(item);
        HasDuplicateAttempt = false;
        AddCommand.NotifyCanExecuteChanged();
        if (Items.Count == 0)
        {
            IsTargetModeEnabled = false;
        }
    }

    /// <summary>
    /// Are there any unused candidate items?
    /// </summary>
    private bool CanAdd()
    {
        return Choices.Any(choice => Items.All(item =>
            !string.Equals(item.ItemName, choice.Name, StringComparison.Ordinal)));
    }

    /// <summary>
    /// Add the first unused candidate item.
    /// </summary>
    private void AddFirstAvailable()
    {
        var choice = Choices.FirstOrDefault(candidate => Items.All(item =>
            !string.Equals(item.ItemName, candidate.Name, StringComparison.Ordinal)));
        if (choice is null)
        {
            return;
        }

        Items.Add(new TargetItem(choice.Name, 1));
        HasDuplicateAttempt = false;
        AddCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Synchronize row attribute subscription after the target collection changes, covering addition, deletion and reset of Items.Clear().
    /// </summary>
    private void OnItemsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        SyncTrackedItems();
    }

    /// <summary>
    /// Subscribes the current target row to item name changes and cleans up subscriptions and snapshots for removed rows.
    /// </summary>
    private void SyncTrackedItems()
    {
        foreach (var item in _trackedItems.Except(Items).ToList())
        {
            item.PropertyChanged -= OnItemPropertyChanged;
            _trackedItems.Remove(item);
            _lastValidNames.Remove(item);
        }

        foreach (var item in Items)
        {
            if (!_trackedItems.Add(item))
            {
                continue;
            }

            _lastValidNames[item] = item.ItemName;
            item.PropertyChanged += OnItemPropertyChanged;
        }
    }

    /// <summary>
    /// Keep the first line of each item name and remove duplicates from historical configurations.
    /// </summary>
    private void RemoveDuplicateItems()
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var duplicates = Items.Where(item => !names.Add(item.ItemName)).ToList();
        foreach (var item in duplicates)
        {
            Items.Remove(item);
        }
    }

    /// <summary>
    /// Intercept duplicate or empty item names: fall back to the last valid name and prompt the user.
    /// </summary>
    private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_revertingDuplicate || e.PropertyName != nameof(TargetItem.ItemName) || sender is not TargetItem item
            || !_trackedItems.Contains(item))
        {
            return;
        }

        var duplicate = string.IsNullOrEmpty(item.ItemName) || Items.Any(other =>
            !ReferenceEquals(other, item) && string.Equals(other.ItemName, item.ItemName, StringComparison.Ordinal));
        if (duplicate)
        {
            if (_lastValidNames.TryGetValue(item, out var previousName))
            {
                _revertingDuplicate = true;
                try
                {
                    item.ItemName = previousName;
                }
                finally
                {
                    _revertingDuplicate = false;
                }
            }

            HasDuplicateAttempt = true;
        }
        else
        {
            _lastValidNames[item] = item.ItemName;
            HasDuplicateAttempt = false;
        }

        // Changes in the item names in the row will affect the available candidates, and refresh the available status of "Add Materials"
        AddCommand.NotifyCanExecuteChanged();
    }
}
