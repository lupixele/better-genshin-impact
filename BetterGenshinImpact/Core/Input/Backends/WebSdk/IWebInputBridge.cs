namespace BetterGenshinImpact.Core.Input.Backends.WebSdk;

/// <summary>
/// Universal calling interface of Yunyuanshen web version JS SDK (Resources/JavaScript/ys-input-inject.js, compiled into embedded resources)
/// </summary>
public interface IWebInputBridge
{
    /// <summary>
    /// Call page SDK <c>window.__ysInputInject[method](...args)</c>.
    /// Without waiting for the execution result, the page side is executed serially in the order of arrival; failure is logged by the implementation class.
    /// Please omit the optional parameters directly and do not pass null: JSON's null will not trigger the JS parameter default value.
    /// </summary>
    void Invoke(string method, params object[] args);
}
