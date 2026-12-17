using BetterGenshinImpact.GameTask.Model.GameUI;
using BetterGenshinImpact.Service;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BetterGenshinImpact.GameTask.Common.Job;

/// <summary>
/// Backpack item counting task parameters.
/// <para><see cref="GridScreenName"/> Optional: Scan according to the specified page when passed in; when it is null, it will automatically group multiple pages for scanning according to the page of item.csv. </para>
/// <para><see cref="StopByItemSort"/> Defaults to false; when explicitly set to true, if all target items on the current page have a valid sort_order, the scan of this page will end early according to the target maximum sort_order. </para>
/// </summary>
public class CountInventoryItemParam
{
    public GridScreenName? GridScreenName { get; set; }

    public List<string> ItemNames { get; set; } = [];

    public ItemIconRecognitionMode IconRecognitionMode { get; set; }

    /// <summary>
    /// Whether to enable early stopping by item sorting; default false. See class notes for details.
    /// </summary>
    public bool StopByItemSort { get; set; }

    /// <summary>
    /// It is used to assign values ​​one by one after the script is created; parameter verification is performed when the task consumes parameters.
    /// </summary>
    public CountInventoryItemParam()
    {
        // The parameter class is directly new by the script. No creator can pass in the configuration and read the configuration root (see section 5 of task-context-removal.md)
        IconRecognitionMode = ConfigService.Config!.OtherConfig.ItemIconRecognitionMode;
    }

    public void Validate()
    {
        ItemNames ??= [];
        bool hasItemNames = ItemNames.Count > 0;

        if (!hasItemNames)
        {
            throw new ArgumentException($"Parameter {nameof(ItemNames)} cannot be empty");
        }

        if (ItemNames.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException($"Parameter {nameof(ItemNames)} cannot contain an empty name");
        }
    }
}
