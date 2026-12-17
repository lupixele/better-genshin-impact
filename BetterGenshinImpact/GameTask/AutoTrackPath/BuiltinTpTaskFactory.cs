using System.Threading;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.Runtime;

namespace BetterGenshinImpact.GameTask.AutoTrackPath;

/// <summary>
/// Built-in teleportation is the default implementation of teleportation pluggability: Create <see cref="TpTask"/>.
/// </summary>
[PluggableImpl("standard", "Built-in teleportation", IsDefault = true, Description = "Transmission built into the main program.")]
public sealed class BuiltinTpTaskFactory : ITpTaskFactory
{
    /// <inheritdoc />
    public ITpTask Create(GameRuntime runtime, AllConfig config, CancellationToken ct) => new TpTask(runtime, config, ct);
}
