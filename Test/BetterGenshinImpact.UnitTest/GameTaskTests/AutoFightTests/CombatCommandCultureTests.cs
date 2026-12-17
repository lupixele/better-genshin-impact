using System.Globalization;
using BetterGenshinImpact.GameTask.AutoFight.Script;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.AutoFightTests;

public class CombatCommandCultureTests
{
    /// <summary>
    /// In areas where the decimal point is ',' (pt-BR, de-DE, etc.), "0.85" must also be parsed in 0.85 seconds.
    /// Instead of reading '.' as thousandths as 85 seconds.
    /// </summary>
    [Theory]
    [InlineData("pt-BR")]
    [InlineData("de-DE")]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    public void ParseSeconds_IgnoresCurrentCulture(string cultureName)
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            Assert.Equal(0.85, CombatCommand.ParseSeconds("0.85"));
            Assert.Equal(0.5, CombatCommand.ParseSeconds("0.5"));
            Assert.Equal(0.2, CombatCommand.ParseSeconds("0.2"));
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    /// <summary>
    /// The constructor is a call point that is reachable without relying on the game: walk(s, 0.2) Under fr-FR / ru-RU,
    /// The old double.Parse(Args[1]) would throw a FormatException because '.' is not a decimal point or a thousandths place.
    /// </summary>
    [Theory]
    [InlineData("fr-FR")]
    [InlineData("ru-RU")]
    [InlineData("pt-BR")]
    [InlineData("en-US")]
    public void WalkConstructor_ParsesDecimalSecondsInAnyCulture(string cultureName)
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            var command = new CombatCommand("芙宁娜", "walk(s, 0.2)");
            Assert.Equal("0.2", command.Args![1]);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    /// <summary>
    /// End-to-end: Parse the entire row of policies in the issue, the parameter text remains the same, and the converted time is still 850 milliseconds under pt-BR.
    /// </summary>
    [Fact]
    public void AttackArg_FromScriptLine_IsMillisecondsInPtBr()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("pt-BR");
            var script = CombatScriptParser.ParseContext("芙宁娜 e, attack(0.85), check, attack(0.2)", validate: false);
            var attack = script.CombatCommands[1];
            Assert.Equal("0.85", attack.Args![0]);
            Assert.Equal(850, (int)System.TimeSpan.FromSeconds(CombatCommand.ParseSeconds(attack.Args[0])).TotalMilliseconds);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }
}
