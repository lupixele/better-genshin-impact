using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Controls;

/// <summary>A checkable item category. </summary>
public partial class AccountRecordsCategoryOption : ObservableObject
{
    /// <summary>Category display name. </summary>
    public string Name { get; }
    /// <summary>Notify the corresponding table to re-screen. </summary>
    private readonly Action _changed;
    /// <summary>Contains this category by default. </summary>
    [ObservableProperty] private bool _isSelected = true;
    /// <summary>Create classification items. </summary>
    public AccountRecordsCategoryOption(string name, Action changed) { Name = name; _changed = changed; }
    /// <summary> Check to update the results immediately after making changes. </summary>
    partial void OnIsSelectedChanged(bool value) => _changed();
}
