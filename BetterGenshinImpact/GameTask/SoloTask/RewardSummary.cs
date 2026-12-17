using System.Collections.Generic;
using System.Linq;

namespace BetterGenshinImpact.GameTask.SoloTask;

/// <summary>
/// The observed reward output of a task. It is not equal to the confirmed side effect, the period credit is still settled by the completion event of the task plan.
/// </summary>
public sealed class RewardSummary
{
    /// <summary>
    /// Bonus items summarized by name.
    /// </summary>
    public List<RewardSummaryItem> Items { get; set; } = [];

    /// <summary>
    /// Build a reward summary from a dictionary of names to quantities.
    /// </summary>
    /// <param name="rewards">Dictionary of names to quantities. </param>
    /// <returns>Reward summary. </returns>
    public static RewardSummary From(IEnumerable<KeyValuePair<string, int>> rewards) => new()
    {
        Items = rewards.Select(pair => new RewardSummaryItem { Name = pair.Key, Count = pair.Value }).ToList()
    };

    /// <summary>
    /// Convert to a dictionary of names to quantities for old interfaces such as JS to return in their original shape.
    /// </summary>
    /// <returns>Dictionary of names to quantities. </returns>
    public Dictionary<string, int> ToDictionary()
    {
        var result = new Dictionary<string, int>();
        foreach (var item in Items)
        {
            result[item.Name] = result.GetValueOrDefault(item.Name) + item.Count;
        }

        return result;
    }
}
