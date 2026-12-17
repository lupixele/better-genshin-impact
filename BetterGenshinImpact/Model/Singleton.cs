using System;
using System.Threading;

namespace BetterGenshinImpact.Model;

/// <summary>
/// Because C#'s DI is too difficult to use, there are still objects using a large number of primitive singletons in the bgi code.
/// Implement a common singleton pattern for them
/// </summary>
/// <typeparam name="T"></typeparam>
public class Singleton<T> where T : class
{
    protected static T? _instance;
    protected static object? syncRoot;

    public static T Instance => LazyInitializer.EnsureInitialized(ref _instance, ref syncRoot, CreateInstance);

    protected static T CreateInstance()
    {
        return (T)Activator.CreateInstance(typeof(T), true)!;
    }

    public static void DestroyInstance()
    {
        _instance = null;
    }
}
