using BetterGenshinImpact.GameTask.Model;
using System.Globalization;

namespace BetterGenshinImpact.GameTask.AutoEat;

/// <summary>
/// Automatic medication task parameters
/// </summary>
public class AutoEatParam : BaseTaskParam
{
    public AutoEatParam() : base(null)
    {
    }

    /// <summary>
    /// Whether to show notifications
    /// </summary>
    public bool ShowNotification { get; set; }

    /// <summary>
    /// Detection Interval (ms)
    /// </summary>
    public int CheckInterval { get; set; }

    /// <summary>
    /// Medication interval (milliseconds)
    /// </summary>
    public int EatInterval { get; set; }

    /// <summary>
    /// food name
    /// If it is empty, use the portable nutrition bag, otherwise enter the backpack to find the corresponding food and use it
    /// </summary>
    public string? FoodName { get; set; }
}