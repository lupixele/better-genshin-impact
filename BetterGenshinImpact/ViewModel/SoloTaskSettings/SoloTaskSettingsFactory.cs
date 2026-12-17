using System;
using BetterGenshinImpact.GameTask.SoloTask;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.SoloTaskSettings;

/// <summary>Create VMs with exclusive settings based on independent task descriptors; the host no longer hard-codes switches based on task types. </summary>
public static class SoloTaskSettingsFactory
{
    /// <summary>
    /// Create a dedicated provisioning VM for a specified task. The VM constructor receives the currently valid parameters and the rest of the dependencies are resolved from DI.
    /// </summary>
    /// <param name="registry">Independent task registry. </param>
    /// <param name="taskId">Independent task ID; returns null when empty or not registered. </param>
    /// <param name="effectiveParameters">Snapshot of current valid parameters. </param>
    /// <param name="services"> Optional service container; when omitted, the application container will be used, and off-screen verification can be injected into the isolation container. </param>
    /// <returns>Set VM; when the task does not declare a dedicated interface, null is returned, and the host returns the general parameter card. </returns>
    /// The VM type declared by <exception cref="InvalidOperationException"> does not inherit from <see cref="SoloTaskSettingsViewModel"/>. </exception>
    public static SoloTaskSettingsViewModel? Create(SoloTaskRegistry registry, string? taskId, JObject effectiveParameters,
        IServiceProvider? services = null)
    {
        if (!registry.TryGet(taskId, out var descriptor) || descriptor.SettingsViewModelType is not { } vmType)
        {
            return null;
        }

        return ActivatorUtilities.CreateInstance(services ?? App.ServiceProvider, vmType, effectiveParameters) as SoloTaskSettingsViewModel
               ?? throw new InvalidOperationException($"Setting VM {vmType.Name} must inherit {nameof(SoloTaskSettingsViewModel)}.");
    }
}
