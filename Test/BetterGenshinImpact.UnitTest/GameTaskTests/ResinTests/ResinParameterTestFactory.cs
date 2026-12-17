using System.Runtime.CompilerServices;
using BetterGenshinImpact.GameTask.AutoBoss;
using BetterGenshinImpact.GameTask.AutoDomain;
using BetterGenshinImpact.GameTask.AutoLeyLineOutcrop;
using BetterGenshinImpact.GameTask.AutoStygianOnslaught;
using BetterGenshinImpact.GameTask.Common.Resin;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.ResinTests;

/// <summary>Bypass the language service structure that depends on the running application, and only initialize the independent resin state required for parameter testing. </summary>
internal static class ResinParameterTestFactory
{
    /// <summary>Establish secret realm test parameters, do not read global configuration, and do not start applications. </summary>
    internal static AutoDomainParam Domain()
    {
        var param = (AutoDomainParam)RuntimeHelpers.GetUninitializedObject(typeof(AutoDomainParam));
        param.ResinUsage = ResinCapabilities.Domain.Defaults;
        param.ResinPriorityList = ["浓缩树脂", "原粹树脂"];
        return param;
    }

    /// <summary>Establish Netherworld test parameters. </summary>
    internal static AutoStygianOnslaughtParam Stygian()
    {
        var param = (AutoStygianOnslaughtParam)RuntimeHelpers.GetUninitializedObject(typeof(AutoStygianOnslaughtParam));
        param.ResinUsage = ResinCapabilities.StygianOnslaught.Defaults;
        param.ResinPriorityList = ["浓缩树脂", "原粹树脂"];
        return param;
    }

    /// <summary>Establish leader test parameters. </summary>
    internal static AutoBossParam Boss()
    {
        var param = (AutoBossParam)RuntimeHelpers.GetUninitializedObject(typeof(AutoBossParam));
        param.ResinUsage = ResinCapabilities.Boss.Defaults;
        return param;
    }

    /// <summary>Establish Leyline Flower test parameters. </summary>
    internal static AutoLeyLineOutcropParam LeyLine()
    {
        var param = (AutoLeyLineOutcropParam)RuntimeHelpers.GetUninitializedObject(typeof(AutoLeyLineOutcropParam));
        param.ResinUsage = ResinCapabilities.LeyLineOutcrop.Defaults;
        return param;
    }
}
