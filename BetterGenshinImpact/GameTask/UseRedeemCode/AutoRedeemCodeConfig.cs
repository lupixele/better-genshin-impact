using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.GameTask.UseRedeemCode;

[Serializable]
public partial class AutoRedeemCodeConfig: ObservableObject
{
    /// <summary>
    /// Whether to enable clipboard monitoring
    /// </summary>
    [ObservableProperty]
    private bool _clipboardListenerEnabled = true;
}