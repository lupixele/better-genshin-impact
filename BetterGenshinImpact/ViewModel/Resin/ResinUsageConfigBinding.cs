using System;
using System.ComponentModel;
using BetterGenshinImpact.GameTask.Common.Resin;

namespace BetterGenshinImpact.ViewModel.Resin;

/// <summary>The synchronization between the singleton page entry and the configuration object only replaces the value as a whole and uses structural equality comparison to prevent notification loopback. </summary>
public static class ResinUsageConfigBinding
{
    /// <summary>Create an entry and subscribe to the configuration with the same life cycle; multiple entries can be bound to the same configuration, and any modification will refresh other entries. </summary>
    /// <param name="taskName">Task name. </param>
    /// <param name="capability">Mission capabilities. </param>
    /// <param name="config">Configuration to emit ResinUsage property notifications. </param>
    /// <param name="read">Read and secure the migrated settings. </param>
    /// <param name="write">Replace configuration attributes as a whole and do not modify nested values ​​in place. </param>
    /// <param name="dialogs">Pop-up service. </param>
    public static ResinUsageEntryViewModel Create(string taskName, ResinUsageCapability capability,
        INotifyPropertyChanged config, Func<ResinUsage> read, Action<ResinUsage> write, IResinSettingsDialogs? dialogs)
    {
        var entry = new ResinUsageEntryViewModel(taskName, capability, read(), dialogs);
        entry.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(entry.Value) && read() != entry.Value)
                write(entry.Value);
        };
        config.PropertyChanged += (_, e) =>
        {
            if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == "ResinUsage")
                entry.Reset(read());
        };
        return entry;
    }
}
