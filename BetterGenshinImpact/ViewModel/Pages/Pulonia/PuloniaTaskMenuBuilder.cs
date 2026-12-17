using System;
using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.Pulonia.Models;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>
/// The "Add Task" menu is generated from the registered capability definition. The one-stop page uses the complete menu, and the task planning page only uses the "independent task" layer.
/// </summary>
public static class PuloniaTaskMenuBuilder
{
    /// <summary>
    /// The title of the independent task submenu.
    /// </summary>
    public const string SoloTaskMenuHeader = "Independent Tasks";

    /// <summary>
    /// Fixed order and menu text for resource classes and common task types; an ellipsis indicates that the creation dialog box will open after clicking.
    /// </summary>
    private static readonly (string TaskType, string Header)[] KnownTaskTypes =
    [
        ("pathing", "Map tracking mission…"),
        ("javascript", "JS script task…"),
        ("keymouse", "Record playback task…"),
        ("shell", "Shell tasks…"),
        ("csharp", "In-process C# tasks…")
    ];

    /// <summary>
    /// Generate a complete add task menu: put the "Independent Tasks" submenu first, then put resource classes and other non-independent tasks.
    /// </summary>
    /// <param name="definitions">All registered capability definitions. </param>
    /// <returns> Items on the first level of the menu. </returns>
    public static IReadOnlyList<PuloniaTaskMenuItemViewModel> Build(IEnumerable<PuloniaTaskDefinition> definitions)
    {
        var all = definitions.ToList();
        var menu = new List<PuloniaTaskMenuItemViewModel>();

        // 1. Collapse independent tasks into a submenu; do not display an empty submenu when there is no independent task.
        var soloMenu = BuildSoloTaskMenu(all);
        if (soloMenu.Count > 0)
        {
            menu.Add(PuloniaTaskMenuItemViewModel.Submenu(SoloTaskMenuHeader, soloMenu));
        }

        // 2. Deduplication of non-independent tasks by task type: known types are arranged in a fixed order and with fixed text, and unknown types are arranged later and use display names.
        var others = all
            .Where(definition => !definition.IsSoloTask && !string.IsNullOrWhiteSpace(definition.TaskType))
            .GroupBy(definition => definition.TaskType, StringComparer.Ordinal)
            .Select(group => group.First())
            .ToList();
        foreach (var (taskType, header) in KnownTaskTypes)
        {
            if (others.Any(definition => definition.TaskType == taskType))
            {
                menu.Add(PuloniaTaskMenuItemViewModel.Leaf(header, taskType));
            }
        }

        foreach (var definition in others.Where(definition => KnownTaskTypes.All(known => known.TaskType != definition.TaskType)))
        {
            menu.Add(PuloniaTaskMenuItemViewModel.Leaf(DisplayNameOf(definition), definition.TaskType));
        }

        return menu.AsReadOnly();
    }

    /// <summary>
    /// Only the content in the "Independent Tasks" submenu is generated: independent tasks are sorted by Order, and separators are inserted where Group changes.
    /// </summary>
    /// <param name="definitions">All registered capability definitions, dependent tasks will be ignored. </param>
    /// <returns>Submenu item; empty list when there is no independent task. </returns>
    public static IReadOnlyList<PuloniaTaskMenuItemViewModel> BuildSoloTaskMenu(IEnumerable<PuloniaTaskDefinition> definitions)
    {
        // The registry has been sorted by Order. Here it is sorted again to ensure that the result is stable when the caller passes in any order.
        var solo = definitions
            .Where(definition => definition.IsSoloTask && !string.IsNullOrWhiteSpace(definition.TaskType))
            .GroupBy(definition => definition.TaskType, StringComparer.Ordinal)
            .Select(group => group.First())
            .OrderBy(definition => definition.Order)
            .ThenBy(definition => definition.TaskType, StringComparer.Ordinal)
            .ToList();

        var menu = new List<PuloniaTaskMenuItemViewModel>();
        string? previousGroup = null;
        foreach (var definition in solo)
        {
            // Insert a dividing line at the grouping change; do not insert it before the first item
            if (menu.Count > 0 && !string.Equals(previousGroup, definition.Group, StringComparison.Ordinal))
            {
                menu.Add(PuloniaTaskMenuItemViewModel.Separator());
            }

            menu.Add(PuloniaTaskMenuItemViewModel.Leaf(DisplayNameOf(definition), definition.TaskType));
            previousGroup = definition.Group;
        }

        return menu.AsReadOnly();
    }

    /// <summary>
    /// Get the menu display name; return to the task type when the ability does not have a display name.
    /// </summary>
    /// <param name="definition">Capability definition. </param>
    /// <returns>Display name. </returns>
    private static string DisplayNameOf(PuloniaTaskDefinition definition)
        => string.IsNullOrWhiteSpace(definition.DisplayName) ? definition.TaskType : definition.DisplayName;
}
