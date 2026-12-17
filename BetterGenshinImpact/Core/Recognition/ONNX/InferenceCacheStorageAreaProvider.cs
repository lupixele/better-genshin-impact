using System.Collections.Generic;
using BetterGenshinImpact.Infrastructure.Storage;

namespace BetterGenshinImpact.Core.Recognition.ONNX;

/// <summary>
/// Register the inference compilation cache as a storage area. The cache file is occupied during the duration of the inference session, and cleaning is postponed until the next startup;
/// Recompiling takes a long time and does not participate in one-click cleanup.
/// </summary>
public sealed class InferenceCacheStorageAreaProvider : IStorageAreaProvider
{
    /// <inheritdoc />
    public IEnumerable<StorageArea> GetAreas()
    {
        yield return new StorageArea("cache:inference", "Identify model compilation cache", StorageGroup.Cache,
            [ResolvedInferenceRuntime.ModelCacheDirectory])
        {
            Description = "Model compilation results when TensorRT or OpenVINO acceleration is enabled",
            CleanupEffect = "Clean up the next time you start it, and then it will be slower when it is recognized that it needs to be recompiled for the first time.",
            Timing = StorageCleanupTiming.NextStartup,
            IncludedInQuickCleanup = false,
        };
    }
}
