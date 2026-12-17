namespace BetterGenshinImpact.ViewModel.Resin;

/// <summary> Use the confirmation content to replenish the resin when brushing it out. </summary>
/// <param name="Title">Confirm title. </param>
/// <param name="Message">Confirm the text. </param>
public sealed record ResinConfirmation(string Title, string Message);
