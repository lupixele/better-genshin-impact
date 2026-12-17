using BetterGenshinImpact.GameTask.AutoPathing.Model;
using BetterGenshinImpact.Pulonia.Services;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.AutoPathingTests;

/// <summary>Route returns statistical isolation, unknown state, and persistence regression for objects without launching the game or screenshotter. </summary>
public sealed class PathingResultTests
{
    /// <summary>The return result is fixed picking details, and subsequent changes in the source statistics collection cannot pollute the completed route. </summary>
    [Fact]
    public void CollectedItems_AreCopiedAndReadOnly()
    {
        var items = new Dictionary<string, int> { ["薄荷"] = 2 };
        var first = new PathingResult(true, 3, reviveCount: 1, collectedItems: items);
        items["薄荷"] = 9;
        items["甜甜花"] = 1;
        var second = new PathingResult(false, 0, "识别失败", collectedItems: items);
        Assert.Equal(2, first.CollectedItems!["薄荷"]);
        Assert.Single(first.CollectedItems);
        Assert.Equal(9, second.CollectedItems!["薄荷"]);
        Assert.True(first.IsSuccess);
        Assert.Equal(3, first.SuccessFightCount);
        Assert.Throws<NotSupportedException>(() => ((IDictionary<string, int>)first.CollectedItems).Add("其他", 1));
    }

    /// <summary>Uncounted items cannot be serialized as actual zero income or zero resurrection, and the zero value will still be retained when the counted items are empty. </summary>
    [Fact]
    public void UnknownStatistics_DifferFromObservedZero()
    {
        var unknown = JObject.FromObject(new PathingResult(true));
        var observed = JObject.FromObject(new PathingResult(true, reviveCount: 0, collectedItems: new Dictionary<string, int>()));
        Assert.Equal(JTokenType.Null, unknown["revive_count"]!.Type);
        Assert.Equal(JTokenType.Null, unknown["collected_items"]!.Type);
        Assert.Equal(0, observed.Value<int>("revive_count"));
        Assert.Empty((JObject)observed["collected_items"]!);
    }

    /// <summary>After the result object is round-tripped through the project JSON tool, the status, failure reason, and statistics remain unchanged. </summary>
    [Fact]
    public void Result_RoundTripsWithStatisticsAndError()
    {
        var result = new PathingResult(false, 2, "重试耗尽", 1, new Dictionary<string, int> { ["落落莓"] = 4 });
        var restored = PuloniaTaskJson.Read<PathingResult>(PuloniaTaskJson.Write(result));
        Assert.False(restored.IsSuccess);
        Assert.Equal(2, restored.SuccessFightCount);
        Assert.Equal("重试耗尽", restored.ErrorMessage);
        Assert.Equal(1, restored.ReviveCount);
        Assert.Equal(4, restored.CollectedItems!["落落莓"]);
    }

    /// <summary>Objects with negative statistical values ​​and conflicting success and failure information cannot enter the execution history. </summary>
    [Fact]
    public void InvalidResult_IsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new PathingResult(true, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PathingResult(true, reviveCount: -1));
        Assert.Throws<ArgumentException>(() => new PathingResult(true, errorMessage: "失败"));
        Assert.Throws<ArgumentException>(() => new PathingResult(true, collectedItems: new Dictionary<string, int> { ["薄荷"] = -1 }));
    }
}
