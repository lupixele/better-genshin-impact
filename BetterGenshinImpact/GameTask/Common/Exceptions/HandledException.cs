namespace BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception; // TODO: change this namespace to BetterGenshinImpact.GameTask.Common.Exception

/// <summary>
/// An exception class that does not need to be thrown again is usually used to handle the exception after catching it in the task, and do not throw the exception upward again.
/// </summary>
/// <param name="message"></param>
public class HandledException(string message) : System.Exception(message)
{
}
