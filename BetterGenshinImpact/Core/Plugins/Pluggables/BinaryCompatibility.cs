using System;
using System.IO;

namespace BetterGenshinImpact.Core.Plugins.Pluggables;

/// <summary>
/// Determine whether the exception indicates that the plug-in is binary incompatible with the current main program: the main program type, method or field used by the plug-in has been deleted or modified.
/// The JIT resolves members only when the method is first called, so this type of exception may not occur until the method is called.
/// </summary>
internal static class BinaryCompatibility
{
    /// <summary>
    /// Look for binary incompatible exceptions along the inner exception chain.
    /// </summary>
    /// <param name="exception">Exception thrown when calling or creating an instance. </param>
    public static bool IsIncompatible(Exception exception)
    {
        for (var current = exception; current != null; current = current.InnerException)
        {
            switch (current)
            {
                // DllNotFoundException and EntryPointNotFoundException are also derived from TypeLoadException. They are native library problems and have nothing to do with the plug-in interface.
                case DllNotFoundException or EntryPointNotFoundException:
                    return false;
                case TypeLoadException or MissingMemberException or FileLoadException:
                    return true;
                // Only failure to load the assembly is regarded as incompatibility: the business code will also throw FileNotFoundException when it cannot find ordinary files such as models.
                case FileNotFoundException notFound when notFound.FileName?.Contains("Version=", StringComparison.Ordinal) == true:
                    return true;
            }
        }

        return false;
    }
}
