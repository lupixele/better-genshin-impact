namespace BetterGenshinImpact.ViewModel.Message;

/// <summary>Recording status changes are always broadcast on the UI thread. </summary>
/// <param name="IsRecording">Whether it is in the startup or recording stage. </param>
public sealed record KeyMouseRecordStateChangedMessage(bool IsRecording);

/// <summary>The recording is saved successfully, the initiator is notified of the selection result, and other interfaces refresh the list. </summary>
/// <param name="Path">The absolute path of the saved recording file. </param>
/// <param name="Requester">Initiators that are still alive. </param>
public sealed record KeyMouseRecordSavedMessage(string Path, object? Requester);
