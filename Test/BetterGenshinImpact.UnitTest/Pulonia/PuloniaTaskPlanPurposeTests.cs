using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.UnitTest.Pulonia;

/// <summary>
/// Legacy compatibility of planned usage metadata, serialization round-trips and deep copy regressions, without launching apps or games.
/// </summary>
public sealed class PuloniaTaskPlanPurposeTests
{
    /// <summary>
    /// Legacy plan JSON missing purpose is read as a normal plan and the format version remains unchanged.
    /// </summary>
    [Fact]
    public void ReadPlan_MissingPurposeDefaultsToGeneralAndKeepsSchemaVersion()
    {
        // The old version of JSON is the current written result without the purpose field, and the rest of the content is exactly the same.
        var written = JObject.Parse(PuloniaTaskJson.WritePlan(new PuloniaTaskPlan { Name = "旧版计划" }));
        written.Remove("purpose");

        var loaded = PuloniaTaskJson.ReadPlan(written.ToString());

        Assert.Equal(PuloniaTaskPlanPurpose.General, loaded.Purpose);
        Assert.Equal(PuloniaTaskPlan.CurrentSchemaVersion, loaded.SchemaVersion);
        Assert.Equal("旧版计划", loaded.Name);
    }

    /// <summary>
    /// Purpose being explicitly null violates the "optional but not null" contract and the read must fail.
    /// </summary>
    [Fact]
    public void ReadPlan_NullPurposeIsRejected()
    {
        var written = JObject.Parse(PuloniaTaskJson.WritePlan(new PuloniaTaskPlan { Name = "空用途计划" }));
        written["purpose"]!.Replace(JValue.CreateNull());

        Assert.ThrowsAny<JsonException>(() => PuloniaTaskJson.ReadPlan(written.ToString()));
    }

    /// <summary>
    /// Both purposes are written out as integers and read back unchanged, the default normal plan must also write out the purpose field.
    /// </summary>
    [Fact]
    public void WriteAndReadPlan_RoundTripsBothPurposes()
    {
        var general = new PuloniaTaskPlan { Name = "普通计划往返" };
        var writtenGeneral = JObject.Parse(PuloniaTaskJson.WritePlan(general));
        Assert.Equal(0, writtenGeneral["purpose"]!.Value<int>());
        Assert.Equal(PuloniaTaskPlanPurpose.General, PuloniaTaskJson.ReadPlan(writtenGeneral.ToString()).Purpose);

        var oneDragon = new PuloniaTaskPlan { Name = "一条龙计划往返", Purpose = PuloniaTaskPlanPurpose.OneDragon };
        var writtenOneDragon = JObject.Parse(PuloniaTaskJson.WritePlan(oneDragon));
        Assert.Equal(1, writtenOneDragon["purpose"]!.Value<int>());
        Assert.Equal(PuloniaTaskPlanPurpose.OneDragon, PuloniaTaskJson.ReadPlan(writtenOneDragon.ToString()).Purpose);
    }

    /// <summary>
    /// Deep copies and full copies retain usage tags, and replica identity reconstruction does not affect this metadata.
    /// </summary>
    [Fact]
    public void CloneAndCopyPlan_PreservePurpose()
    {
        var oneDragon = PuloniaTaskJson.ClonePlan(
            new PuloniaTaskPlan { Name = "一条龙拷贝", Purpose = PuloniaTaskPlanPurpose.OneDragon });
        Assert.Equal(PuloniaTaskPlanPurpose.OneDragon, oneDragon.Purpose);

        var copy = PuloniaTaskJson.CopyPlan(oneDragon);
        Assert.Equal(PuloniaTaskPlanPurpose.OneDragon, copy.Purpose);
        Assert.NotEqual(oneDragon.Id, copy.Id);
        Assert.Equal(0, copy.Revision);

        var general = PuloniaTaskJson.ClonePlan(new PuloniaTaskPlan { Name = "普通拷贝" });
        Assert.Equal(PuloniaTaskPlanPurpose.General, general.Purpose);
    }
}
