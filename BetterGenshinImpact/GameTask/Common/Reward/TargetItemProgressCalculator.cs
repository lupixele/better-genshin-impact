using System;
using System.Collections.Generic;
using System.Linq;

namespace BetterGenshinImpact.GameTask.Common.Reward;

/// <summary>
/// Material goal progress calculator. Pure function, does not depend on the game window.
/// </summary>
public static class TargetItemProgressCalculator
{
    /// <summary>
    /// Calculate the goal progress: first keep the low-level goals from low to high, and then convert the surplus step by step according to the formula.
    /// </summary>
    /// <param name="targets">Target item and quantity. </param>
    /// <param name="totals">The number of items counted this time. </param>
    /// <param name="recipes">Synthetic recipe. </param>
    /// <returns>Progress in order of input goals. </returns>
    public static TargetProgress Calculate(
        IReadOnlyList<TargetItemSpec> targets,
        IReadOnlyDictionary<string, int> totals,
        IReadOnlyList<RewardCraftRecipe> recipes)
    {
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(totals);
        ArgumentNullException.ThrowIfNull(recipes);

        var targetByName = new Dictionary<string, TargetItemSpec>(StringComparer.Ordinal);
        foreach (var target in targets)
        {
            if (string.IsNullOrWhiteSpace(target.ItemName))
            {
                throw new ArgumentException("Target item name cannot be empty", nameof(targets));
            }

            if (target.TargetCount <= 0)
            {
                throw new ArgumentException($"Target quantity must be greater than 0: {target.ItemName}", nameof(targets));
            }

            if (!targetByName.TryAdd(target.ItemName, target))
            {
                throw new ArgumentException($"Target item duplicates: {target.ItemName}", nameof(targets));
            }
        }

        if (targetByName.Count == 0)
        {
            return new TargetProgress([]);
        }

        var recipeByInput = new Dictionary<string, RewardCraftRecipe>(StringComparer.Ordinal);
        var recipeByOutput = new Dictionary<string, RewardCraftRecipe>(StringComparer.Ordinal);
        foreach (var recipe in recipes)
        {
            if (string.IsNullOrWhiteSpace(recipe.InputName) || string.IsNullOrWhiteSpace(recipe.OutputName))
            {
                throw new ArgumentException("Recipe item name cannot be empty", nameof(recipes));
            }

            if (recipe.InputCount <= 0 || recipe.OutputCount <= 0)
            {
                throw new ArgumentException($"Recipe quantity must be greater than 0: {recipe.InputName} → {recipe.OutputName}", nameof(recipes));
            }

            if (!recipeByInput.TryAdd(recipe.InputName, recipe))
            {
                throw new ArgumentException($"Duplicate recipe input: {recipe.InputName}", nameof(recipes));
            }

            if (!recipeByOutput.TryAdd(recipe.OutputName, recipe))
            {
                throw new ArgumentException($"Recipe output duplicate: {recipe.OutputName}", nameof(recipes));
            }
        }

        // Each target goes back up to the root without recipe input and is grouped by the root to ensure that the same material family is only calculated once.
        var targetsByRoot = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var targetName in targetByName.Keys)
        {
            var root = targetName;
            var visited = new HashSet<string>(StringComparer.Ordinal);
            while (recipeByOutput.TryGetValue(root, out var recipe))
            {
                if (!visited.Add(root))
                {
                    throw new ArgumentException($"Formula existence ring: {targetName}", nameof(recipes));
                }

                root = recipe.InputName;
            }

            if (!targetsByRoot.TryGetValue(root, out var familyTargets))
            {
                familyTargets = [];
                targetsByRoot[root] = familyTargets;
            }

            familyTargets.Add(targetName);
        }

        var progressByName = new Dictionary<string, TargetItemProgress>(StringComparer.Ordinal);

        foreach (var (root, familyTargets) in targetsByRoot)
        {
            // Unfold the complete material chain from the root up through the recipe.
            var chain = new List<string> { root };
            var current = root;
            var visited = new HashSet<string>(StringComparer.Ordinal) { root };
            while (recipeByInput.TryGetValue(current, out var recipe))
            {
                if (!visited.Add(recipe.OutputName))
                {
                    throw new ArgumentException($"Formula existence ring: {current}", nameof(recipes));
                }

                chain.Add(recipe.OutputName);
                current = recipe.OutputName;
            }

            foreach (var targetName in familyTargets)
            {
                if (!chain.Contains(targetName, StringComparer.Ordinal))
                {
                    throw new ArgumentException($"The target item is not in the same material chain: {targetName}", nameof(targets));
                }
            }

            // From low to high: Keep the target of this level first, and then convert the surplus to the next level according to the formula.
            var carry = 0;
            foreach (var itemName in chain)
            {
                var available = GetCount(totals, itemName) + carry;
                if (targetByName.TryGetValue(itemName, out var target))
                {
                    var counted = Math.Min(available, target.TargetCount);
                    progressByName[itemName] = new TargetItemProgress(
                        itemName,
                        target.TargetCount,
                        counted,
                        counted >= target.TargetCount);
                    available -= counted;
                }

                carry = recipeByInput.TryGetValue(itemName, out var recipe)
                    ? available / recipe.InputCount * recipe.OutputCount
                    : 0;
            }
        }

        var result = new List<TargetItemProgress>(targets.Count);
        foreach (var target in targets)
        {
            if (!progressByName.TryGetValue(target.ItemName, out var progress))
            {
                // Targets that do not participate in any recipe are directly compared to raw quantities.
                var counted = Math.Min(GetCount(totals, target.ItemName), target.TargetCount);
                progress = new TargetItemProgress(
                    target.ItemName,
                    target.TargetCount,
                    counted,
                    counted >= target.TargetCount);
            }

            result.Add(progress);
        }

        return new TargetProgress(result);
    }

    private static int GetCount(IReadOnlyDictionary<string, int> totals, string itemName)
    {
        return totals.TryGetValue(itemName, out var value) ? Math.Max(0, value) : 0;
    }
}
