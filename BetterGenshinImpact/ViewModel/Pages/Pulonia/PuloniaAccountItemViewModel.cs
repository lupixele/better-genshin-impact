using BetterGenshinImpact.Pulonia.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>
/// The edit draft of an account in the account page: name, UID, server and login information are all edited directly here. When you click "Save", the entire directory is saved by the page at once.
/// At the same time, the display text of the list row is provided (UID tail number, which instances are the current accounts, and whether there is login information).
/// </summary>
public sealed partial class PuloniaAccountItemViewModel : ObservableObject
{
    /// <summary>Account ID, draft and saved data are shared and cannot be modified. </summary>
    public string Id { get; }

    /// <summary>Latest read or saved data; new and unsaved accounts are null. Test switching only uses saved data. </summary>
    public PuloniaGenshinAccountProfile? Saved { get; private set; }

    /// <summary>Draft account name. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDirty))]
    private string _name;

    /// <summary> Complete UID draft; leave blank to indicate no UID (up to one account in the directory can be left blank). </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UidText))]
    [NotifyPropertyChangedFor(nameof(IsDirty))]
    private string _uid;

    /// <summary>Server time zone draft. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDirty))]
    private PuloniaTaskServerTimeZone _serverTimeZone;

    /// <summary>Draft login method. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDirty))]
    private PuloniaGenshinAccountLoginMode _loginMode;

    /// <summary>The draft text of the desensitized account displayed in the login list. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLoginProfile))]
    [NotifyPropertyChangedFor(nameof(LoginProfileText))]
    [NotifyPropertyChangedFor(nameof(IsDirty))]
    private string _listText;

    /// <summary>Draft path of account image relative to User/Pulonia. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLoginProfile))]
    [NotifyPropertyChangedFor(nameof(LoginProfileText))]
    [NotifyPropertyChangedFor(nameof(ImagePathText))]
    [NotifyPropertyChangedFor(nameof(IsDirty))]
    private string? _imagePath;

    /// <summary>The draft login username is only in memory and is handed over to the storage layer to write Windows credentials when saved. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLoginProfile))]
    [NotifyPropertyChangedFor(nameof(LoginProfileText))]
    [NotifyPropertyChangedFor(nameof(IsDirty))]
    private string _loginUsername = "";

    /// <summary>The login password draft is only in memory and is handed to the storage layer to write Windows credentials when saved. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLoginProfile))]
    [NotifyPropertyChangedFor(nameof(LoginProfileText))]
    [NotifyPropertyChangedFor(nameof(IsDirty))]
    private string _loginPassword = "";

    /// <summary> serves as the current account of which instances, such as "main instance, Yuanyuanshen·Small a"; it is empty when it is not the current account of any instance. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasInstances))]
    [NotifyPropertyChangedFor(nameof(InstancesDetailText))]
    private string _instancesText = "";

    /// <summary>
    /// Description when the account is being occupied by running, such as "Running·Yun Yuanshen·Small a" (Overall Design 9.3); when it is not occupied, it is empty.
    /// The files occupied by the account are read when the page is displayed and refreshed.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRunning))]
    private string _runningText = "";

    /// <summary>
    /// Create a draft from saved data.
    /// </summary>
    /// <param name="saved">Information in the account directory</param>
    public PuloniaAccountItemViewModel(PuloniaGenshinAccountProfile saved) : this(saved, isSaved: true)
    {
    }

    /// <summary>
    /// Create a draft; add a new account and import unsaved data.
    /// </summary>
    /// <param name="profile">Account Information</param>
    /// <param name="isSaved">Whether the information has been saved in the account directory</param>
    public PuloniaAccountItemViewModel(PuloniaGenshinAccountProfile profile, bool isSaved)
    {
        Id = profile.Id;
        Saved = isSaved ? profile : null;
        _name = profile.Name;
        _uid = profile.Uid ?? "";
        _serverTimeZone = profile.ServerTimeZone;
        _loginMode = profile.LoginMode;
        _listText = profile.ListText;
        _imagePath = profile.ImagePath;
    }

    /// <summary>The UID displayed in the list: the last four digits or "UID not filled in". </summary>
    public string UidText => Uid.Trim() is { Length: > 0 } uid
        ? "UID tail number" + (uid.Length <= 4 ? uid : uid[^4..])
        : "UID not filled in";

    /// <summary> Whether to serve as the current account of an instance. </summary>
    public bool HasInstances => InstancesText.Length > 0;

    /// <summary>Whether the account is being occupied by the operation. </summary>
    public bool IsRunning => RunningText.Length > 0;

    /// <summary>The overview page shows "which instances are the current account". </summary>
    public string InstancesDetailText => HasInstances ? InstancesText : "is not the current account of any instance";

    /// <summary>Whether there is login information (account picture, list text or password), BetterGI can automatically switch to this account only when the information is available. </summary>
    public bool HasLoginProfile => !string.IsNullOrWhiteSpace(ImagePath) || !string.IsNullOrWhiteSpace(ListText)
                                   || Saved?.CredentialReference is not null || HasCredentialDraft;

    /// <summary>The login profile status displayed in the list. </summary>
    public string LoginProfileText => HasLoginProfile ? "If you have login information, you can switch automatically." : "No login information";

    /// <summary>The display text of the account image path. </summary>
    public string ImagePathText => string.IsNullOrWhiteSpace(ImagePath) ? "not set" : ImagePath;

    /// <summary>Have you filled out the new draft login credentials? </summary>
    public bool HasCredentialDraft => LoginUsername.Length > 0 || LoginPassword.Length > 0;

    /// <summary>Whether the draft is different from the saved data; when adding an account and filling in the draft credentials, there are unsaved modifications. </summary>
    public bool IsDirty => Saved is not { } saved
                           || Name.Trim() != saved.Name.Trim()
                           || NormalizedUid != saved.Uid
                           || ServerTimeZone != saved.ServerTimeZone
                           || LoginMode != saved.LoginMode
                           || ListText.Trim() != saved.ListText.Trim()
                           || ImagePath != saved.ImagePath
                           || HasCredentialDraft;

    /// <summary>Normalized UID: remove leading and trailing blanks, leave blank as null. </summary>
    private string? NormalizedUid => string.IsNullOrWhiteSpace(Uid) ? null : Uid.Trim();

    /// <summary>
    /// Convert the draft into data to be saved; the credential reference inherits the saved value and is re-determined by the storage layer based on the current credential draft and login method.
    /// </summary>
    /// <returns>New data object, does not modify the saved data</returns>
    public PuloniaGenshinAccountProfile ToProfile() => new()
    {
        Id = Id,
        Name = Name.Trim(),
        Uid = NormalizedUid,
        ServerTimeZone = ServerTimeZone,
        LoginMode = LoginMode,
        ListText = ListText.Trim(),
        ImagePath = ImagePath,
        CredentialReference = Saved?.CredentialReference
    };

    /// <summary>
    /// After successful saving, update the draft baseline with the saved results.
    /// </summary>
    /// <param name="saved">Just saved data</param>
    /// <param name="keepCredentialDraft">The password draft is retained when the credentials cannot be written, and the user can directly save it again and try again</param>
    public void MarkSaved(PuloniaGenshinAccountProfile saved, bool keepCredentialDraft)
    {
        Saved = saved;
        Name = saved.Name;
        Uid = saved.Uid ?? "";
        ListText = saved.ListText;
        if (!keepCredentialDraft)
        {
            LoginUsername = "";
            LoginPassword = "";
        }
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(HasLoginProfile));
        OnPropertyChanged(nameof(LoginProfileText));
    }

    /// <summary>Clear the password draft in memory, called when leaving the page or re-reading. </summary>
    public void ClearCredentialDraft()
    {
        LoginUsername = "";
        LoginPassword = "";
    }
}
