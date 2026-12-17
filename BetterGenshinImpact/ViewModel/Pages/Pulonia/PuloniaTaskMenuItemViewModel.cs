using System.Collections.Generic;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>
/// An item in the "Add Task" menu: the leaf item carries the task type to be created, the submenu item carries the next level menu, and the separator item is only used to display the separator line.
/// The menu is generated once when the page is created and does not change after that, so it is an immutable object.
/// </summary>
public sealed class PuloniaTaskMenuItemViewModel
{
    /// <summary>
    /// Empty submenu shared by divider and leaf items.
    /// </summary>
    private static readonly IReadOnlyList<PuloniaTaskMenuItemViewModel> NoChildren = [];

    /// <summary>
    /// The menu displays text; the delimited item is an empty string.
    /// </summary>
    public string Header { get; }

    /// <summary>
    /// The type of task to create when clicked; submenu items and separator items are null.
    /// </summary>
    public string? TaskType { get; }

    /// <summary>
    /// Next level menu; leaf items and separator items are empty lists.
    /// </summary>
    public IReadOnlyList<PuloniaTaskMenuItemViewModel> Children { get; }

    /// <summary>
    /// Whether it is a separator item.
    /// </summary>
    public bool IsSeparator { get; }

    /// <summary>
    /// Whether it is a clickable leaf item to create a task.
    /// </summary>
    public bool IsLeaf => TaskType is not null;

    /// <summary>
    /// Create menu items for use by static factories only.
    /// </summary>
    /// <param name="header">Display text. </param>
    /// <param name="taskType">Task type. </param>
    /// <param name="children">Next level menu. </param>
    /// <param name="isSeparator"> Whether it is a separator item. </param>
    private PuloniaTaskMenuItemViewModel(string header, string? taskType,
        IReadOnlyList<PuloniaTaskMenuItemViewModel> children, bool isSeparator)
    {
        Header = header;
        TaskType = taskType;
        Children = children;
        IsSeparator = isSeparator;
    }

    /// <summary>
    /// Create a leaf item that creates a task of the specified type when clicked.
    /// </summary>
    /// <param name="header">Display text. </param>
    /// <param name="taskType">The task type to create. </param>
    /// <returns>Leaf menu item. </returns>
    public static PuloniaTaskMenuItemViewModel Leaf(string header, string taskType)
        => new(header, taskType, NoChildren, false);

    /// <summary>
    /// Creates a submenu item that contains the next level menu.
    /// </summary>
    /// <param name="header">Display text. </param>
    /// <param name="children">The next level menu should not be modified after the caller passes it in. </param>
    /// <returns>Submenu item. </returns>
    public static PuloniaTaskMenuItemViewModel Submenu(string header, IReadOnlyList<PuloniaTaskMenuItemViewModel> children)
        => new(header, null, children, false);

    /// <summary>
    /// Create separators.
    /// </summary>
    /// <returns>separates items. </returns>
    public static PuloniaTaskMenuItemViewModel Separator()
        => new(string.Empty, null, NoChildren, true);

    /// <summary>
    /// Display menu text during debugging and accessible screen reading.
    /// </summary>
    /// <returns>Menu text; separator item returns "separator line". </returns>
    public override string ToString() => IsSeparator ? "divider" : Header;
}
