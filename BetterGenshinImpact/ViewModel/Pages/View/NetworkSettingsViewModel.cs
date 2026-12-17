using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Infrastructure.Network;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Pages.View;

/// <summary>
/// Settings page "Network and Proxy": proxy mode, custom proxy address and bypass list, connection test
/// </summary>
public partial class NetworkSettingsViewModel : ObservableObject
{
    /// <summary>
    /// Network settings
    /// </summary>
    private readonly NetworkConfig _config;

    /// <summary>
    /// Connection test
    /// </summary>
    private readonly NetworkDiagnostics _diagnostics;

    public NetworkSettingsViewModel(AllConfig config, NetworkDiagnostics diagnostics)
    {
        _config = config.NetworkConfig;
        _diagnostics = diagnostics;
        _proxyAddressText = _config.ProxyAddress;
        _bypassListText = _config.ProxyBypassList;
        if (IsCustomMode && !AppWebProxy.TryParseProxyAddress(_config.ProxyAddress, out _, out var error))
        {
            _proxyAddressError = error;
        }
    }

    /// <summary>
    /// Proxy mode options
    /// </summary>
    public IReadOnlyList<KeyValuePair<NetworkProxyMode, string>> ProxyModes { get; } =
    [
        new(NetworkProxyMode.System, "Follow system agent"),
        new(NetworkProxyMode.None, "Not using a proxy"),
        new(NetworkProxyMode.Custom, "Custom proxy"),
    ];

    /// <summary>
    /// Current proxy mode, write configuration immediately after modification
    /// </summary>
    public NetworkProxyMode ProxyMode
    {
        get => _config.ProxyMode;
        set
        {
            if (_config.ProxyMode == value)
            {
                return;
            }

            _config.ProxyMode = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsCustomMode));
            OnPropertyChanged(nameof(ModeText));
            OnPropertyChanged(nameof(ModeDescription));
            TestResults.Clear();
            if (value == NetworkProxyMode.Custom)
            {
                CommitProxyAddress();
            }
        }
    }

    /// <summary>
    /// Whether it is a custom proxy mode, determines whether to display the address and bypass list
    /// </summary>
    public bool IsCustomMode => ProxyMode == NetworkProxyMode.Custom;

    /// <summary>
    /// The name of the current mode, displayed to the right of the card title
    /// </summary>
    public string ModeText => ProxyModes.First(mode => mode.Key == ProxyMode).Value;

    /// <summary>
    /// Description of the current mode
    /// </summary>
    public string ModeDescription => ProxyMode switch
    {
        NetworkProxyMode.None => "All requests connect directly",
        NetworkProxyMode.Custom => "Use the proxy address entered below",
        _ => "Use a proxy in Windows settings",
    };

    /// <summary>
    /// The text of the proxy address input box; the configuration will be written only after passing the verification.
    /// </summary>
    [ObservableProperty]
    private string _proxyAddressText;

    /// <summary>
    /// Error message for proxy address; not displayed when null
    /// </summary>
    [ObservableProperty]
    private string? _proxyAddressError;

    /// <summary>
    /// Bypass text in list input box
    /// </summary>
    [ObservableProperty]
    private string _bypassListText;

    /// <summary>
    /// Is the connection being tested?
    /// </summary>
    [ObservableProperty]
    private bool _isTesting;

    /// <summary>
    /// Connection test results
    /// </summary>
    public ObservableCollection<NetworkTestResult> TestResults { get; } = [];

    /// <summary>
    /// Submit proxy address: Only write the configuration if it is legal; if it is illegal, the reason will be displayed, and the configuration will retain the last legal value to avoid inputting a wrong character and causing all requests to fail.
    /// </summary>
    [RelayCommand]
    private void CommitProxyAddress()
    {
        if (AppWebProxy.TryParseProxyAddress(ProxyAddressText, out var proxy, out var error))
        {
            _config.ProxyAddress = proxy!.ToString().TrimEnd('/');
            ProxyAddressText = _config.ProxyAddress;
            ProxyAddressError = null;
            return;
        }

        ProxyAddressError = string.IsNullOrWhiteSpace(ProxyAddressText) ? "Please fill in the proxy address. All requests before filling in will be connected directly." : error;
    }

    /// <summary>
    /// Submit bypass list
    /// </summary>
    [RelayCommand]
    private void CommitBypassList()
    {
        _config.ProxyBypassList = BypassListText.Trim();
    }

    /// <summary>
    /// Test the connection with the current settings; commit any uncommitted changes in the input box first
    /// </summary>
    [RelayCommand]
    private async Task TestConnectionAsync()
    {
        if (IsCustomMode)
        {
            CommitProxyAddress();
            CommitBypassList();
        }

        IsTesting = true;
        TestResults.Clear();
        try
        {
            foreach (var result in await _diagnostics.TestAsync(CancellationToken.None))
            {
                TestResults.Add(result);
            }
        }
        finally
        {
            IsTesting = false;
        }
    }
}
