using BetterGenshinImpact.GameTask.AutoFight.Script;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.AutoFightTests;

public class CombatScriptParserTests
{
    /// <summary>
    /// Instructions without role prefixes containing space parameters (such as walk(s, 0.2)) should not misinterpret spaces as role separators.
    /// </summary>
    [Fact]
    public void ParseLine_NoPrefixWithSpacedArg_PreservesWholeLineAsCommands()
    {
        // No validate mode, execute ParseContext
        var script = CombatScriptParser.ParseContext("walk(s, 0.2)", validate: false);
        Assert.Single(script.CombatCommands);
        Assert.Contains("walk", script.CombatCommands[0].Method.Alias);
        Assert.NotNull(script.CombatCommands[0].Args);
        Assert.Equal(2, script.CombatCommands[0].Args.Count);
        Assert.Equal("s", script.CombatCommands[0].Args[0]);
        Assert.Equal("0.2", script.CombatCommands[0].Args[1]);
    }

    /// <summary>
    /// Instructions with role prefixes are parsed normally
    /// </summary>
    [Fact]
    public void ParseLine_WithCharPrefix_SplitsCorrectly()
    {
        var script = CombatScriptParser.ParseContext("娜维娅 e", validate: false);
        Assert.Single(script.CombatCommands);
        Assert.Contains("e", script.CombatCommands[0].Method.Alias);
    }

    /// <summary>
    /// There is a role prefix and the command contains space parameters (such as Navia walk(s, 0.2)), which should be split correctly
    /// </summary>
    [Fact]
    public void ParseLine_CharPrefixWithSpacedArg_SplitsCorrectly()
    {
        var script = CombatScriptParser.ParseContext("娜维娅 walk(s, 0.2)", validate: false);
        Assert.Single(script.CombatCommands);
        Assert.Contains("walk", script.CombatCommands[0].Method.Alias);
        Assert.NotNull(script.CombatCommands[0].Args);
        Assert.Equal(2, script.CombatCommands[0].Args.Count);
        Assert.Equal("s", script.CombatCommands[0].Args[0]);
        Assert.Equal("0.2", script.CombatCommands[0].Args[1]);
    }

    /// <summary>
    /// When there is no role prefix, defaultAvatarName is passed in. This name should be used as the role name and the command should be parsed normally.
    /// </summary>
    [Fact]
    public void ParseLine_NoPrefixWithDefaultAvatarName_UsesProvidedName()
    {
        var script = CombatScriptParser.ParseContext("walk(s, 0.2)", validate: true, defaultAvatarName: "娜维娅");
        Assert.Single(script.CombatCommands);
        Assert.Equal("娜维娅", script.CombatCommands[0].Name);
        Assert.Contains("walk", script.CombatCommands[0].Method.Alias);
        Assert.NotNull(script.CombatCommands[0].Args);
        Assert.Equal(2, script.CombatCommands[0].Args.Count);
        Assert.Equal("s", script.CombatCommands[0].Args[0]);
        Assert.Equal("0.2", script.CombatCommands[0].Args[1]);
    }
}
