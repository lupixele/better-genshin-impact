using System.Collections.Generic;

namespace BetterGenshinImpact.Core.Recognition.Ncnn;

/// <summary>ncnn Available Vulkan devices. </summary>
public sealed record NcnnDeviceInfo(int Index, string Name, int TypeCode)
{
    /// <summary>ncnn GpuInfo::type(): 0 independent graphics / 1 core graphics / 2 virtual graphics card / 3 CPU. </summary>
    public string TypeName => TypeText(TypeCode);

    public string DisplayName => $"#{Index} {Name}（{TypeName}）";

    /// <summary>Device type description (ncnn GpuInfo::type()): 0 independent graphics / 1 core graphics / 2 virtual graphics card / 3 CPU; the device list and device details are shared between the two records. </summary>
    public static string TypeText(int typeCode) => typeCode switch
    {
        0 => "unique",
        1 => "Nuclear display",
        2 => "virtual graphics card",
        3 => "CPU",
        _ => "unknown type"
    };
}

/// <summary>The result of a device query; the old version of shim returns an empty list when exporting is missing, and is downgraded from the interface to an index. </summary>
public sealed record NcnnDeviceQuery(IReadOnlyList<NcnnDeviceInfo> Devices, int DefaultIndex);
