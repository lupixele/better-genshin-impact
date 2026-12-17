using CommunityToolkit.Mvvm.ComponentModel;
using System;

namespace BetterGenshinImpact.GameTask.AutoEat;

/// <summary>
/// Automatic medication configuration
/// </summary>
[Serializable]
public partial class AutoEatConfig : ObservableObject
{
    /// <summary>
    /// Whether to enable automatic medication taking
    /// </summary>
    [ObservableProperty]
    private bool _enabled = false;

    /// <summary>
    /// Whether to display medication notifications
    /// </summary>
    [ObservableProperty]
    private bool _showNotification = true;

    /// <summary>
    /// Detection interval (milliseconds)
    /// </summary>
    [ObservableProperty]
    private int _checkInterval = 150;

    /// <summary>
    /// Time between taking medicine (milliseconds)
    /// Prevent Frequent Consuming
    /// </summary>
    [ObservableProperty]
    private int _eatInterval = 1000;

    /// <summary>
    /// Test food name
    /// </summary>
    [ObservableProperty]
    private string? _testFoodName;

    /// <summary>
    /// Default ATK Dish Name
    /// </summary>
    [ObservableProperty]
    private string? _defaultAtkBoostingDishName = "Fried radish balls";

    /// <summary>
    /// Default Adventurer Dish Name
    /// </summary>
    [ObservableProperty]
    private string? _defaultAdventurersDishName;

    /// <summary>
    /// Default DEF Dish Name
    /// </summary>
    [ObservableProperty]
    private string? _defaultDefBoostingDishName;
}