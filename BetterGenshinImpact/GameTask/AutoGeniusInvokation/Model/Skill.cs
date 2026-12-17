namespace BetterGenshinImpact.GameTask.AutoGeniusInvokation.Model;

public class Skill
{
    /// <summary>
    /// 1-4 is consistent with the array subscript. In the game, counting starts from right to left!
    /// </summary>
    public short Index { get; set; }

    /// <summary>
    /// Chinese name
    /// </summary>
    public string Name { get; set; } = string.Empty;

    public ElementalType Type { get; set; }

    /// <summary>
    /// Consume the specified number of elemental dice
    /// </summary>
    public int SpecificElementCost { get; set; }

    /// <summary>
    /// The number of colored dice consumed
    /// </summary>
    public int AnyElementCost { get; set; } = 0;

    /// <summary>
    /// The number of specified element dice consumed + the number of mixed-color dice consumed = the total number of dice consumed
    /// </summary>
    public int AllCost { get; set; }
}