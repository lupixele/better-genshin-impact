using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.Service.ExternalAccess;

/// <summary>
/// External access service life cycle status.
/// </summary>
public enum ExternalAccessServiceStatus
{
    /// <summary>All external access capabilities are not enabled. </summary>
    Disabled,

    /// <summary>Service is starting. </summary>
    Starting,

    /// The <summary> service is running. </summary>
    Running,

    /// <summary>The service failed to start or run. </summary>
    Failed,

    /// <summary>Service has stopped. </summary>
    Stopped
}

/// <summary>
/// Exposes the read-only running state of the externally accessible service to the settings page.
/// </summary>
public sealed class ExternalAccessState : ObservableObject
{
    /// <summary>
    /// Current life cycle status.
    /// </summary>
    private ExternalAccessServiceStatus _status = ExternalAccessServiceStatus.Disabled;

    /// <summary>
    /// Additional description of current status.
    /// </summary>
    private string _message = "External access service is not enabled";

    /// <summary>
    /// Current service listening address.
    /// </summary>
    private string _address = "Not started";

    /// <summary>
    /// Current life cycle status.
    /// </summary>
    public ExternalAccessServiceStatus Status
    {
        get => _status;
        private set
        {
            if (SetProperty(ref _status, value))
            {
                OnPropertyChanged(nameof(StatusText));
            }
        }
    }

    /// <summary>
    /// Localized display text for the current state.
    /// </summary>
    public string StatusText => Status switch
    {
        ExternalAccessServiceStatus.Disabled => "Not enabled",
        ExternalAccessServiceStatus.Starting => "Starting",
        ExternalAccessServiceStatus.Running => "Running",
        ExternalAccessServiceStatus.Failed => "Startup failed",
        ExternalAccessServiceStatus.Stopped => "Stopped",
        _ => "unknown"
    };

    /// <summary>
    /// Additional description of current status.
    /// </summary>
    public string Message
    {
        get => _message;
        private set => SetProperty(ref _message, value);
    }

    /// <summary>
    /// Current service listening address.
    /// </summary>
    public string Address
    {
        get => _address;
        private set => SetProperty(ref _address, value);
    }

    /// <summary>
    /// The service status displayed on the atomic update settings page.
    /// </summary>
    /// <param name="status">New lifecycle state. </param>
    /// <param name="message">Additional description of status. </param>
    /// <param name="address">Current listening address. </param>
    public void Update(ExternalAccessServiceStatus status, string message, string address)
    {
        Status = status;
        Message = message;
        Address = address;
    }
}
