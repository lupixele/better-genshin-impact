using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Infrastructure.Storage;
using Semver;

namespace BetterGenshinImpact.Core.Plugins.Hosting;

/// <summary>
/// For plug-in manifests and version compatibility checks, see Section 10.2 of Docs/design/plugin-system.md.
/// The checks only cover cases that can be expressed by the manifest, and runtime binary incompatibilities are handled by the pluggable mechanism.
/// </summary>
internal static partial class PluginCompatibility
{
    /// <summary>
    /// Supported manifest format versions.
    /// </summary>
    public const int ManifestVersion = 1;

    /// <summary>
    /// The minimum BetterGI version that the plugin can be compiled with. When the main program makes incompatible modifications to a public type, it upgrades it to the current version.
    /// Plug-ins compiled with older versions uniformly display "Plug-in update required".
    /// </summary>
    public const string MinSdkVersion = "0.66.3-alpha.1";

    /// <summary>
    /// Reserved plugin ID.
    /// </summary>
    private static readonly HashSet<string> ReservedIds = new(StringComparer.Ordinal) { "builtin", "bgi", "onnxruntime" };

    /// <summary>
    /// Check if the manifest can be used in the current version.
    /// </summary>
    /// <param name="manifest">Plug-in list. </param>
    /// <param name="fileExists"> Determine whether the relative path in the plug-in directory (or installation package) exists. </param>
    /// <returns>The reason for incompatibility; null if compatible. </returns>
    public static string? Check(PluginManifest manifest, Func<string, bool> fileExists)
    {
        if (manifest.ManifestVersion != ManifestVersion)
        {
            return $"Unsupported manifest version {manifest.ManifestVersion}";
        }

        if (!IsValidId(manifest.Id))
        {
            return $"The plug-in identifier '{manifest.Id}' is illegal";
        }

        if (string.IsNullOrWhiteSpace(manifest.Name))
        {
            return "Manifest is missing plugin name";
        }

        if (!TryParse(manifest.Version, out _))
        {
            return $"Plugin version '{manifest.Version}' is not a valid version number";
        }

        if (!SafePath.IsSafeRelativePath(manifest.Entry)
            || !manifest.Entry.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            return $"Entry assembly '{manifest.Entry}' is illegal";
        }

        if (!fileExists(manifest.Entry))
        {
            return $"Entry assembly not found {manifest.Entry}";
        }

        return CheckHostVersion(manifest.SdkVersion, manifest.MaxHostVersion, Global.Version);
    }

    /// <summary>
    /// Check whether the development package version and the highest supported version declared by the plug-in are allowed to run on the specified BetterGI version.
    /// Version entries in the plugin manifest and store index share this rule.
    /// </summary>
    /// <param name="sdkVersion">The development package version used when compiling, that is, the minimum supported BetterGI version. </param>
    /// <param name="maxHostVersion">The highest BetterGI version supported, an empty string means no limit. </param>
    /// <param name="hostVersion">BetterGI version; version numbers that cannot be parsed such as development version skip comparison with it. </param>
    /// <returns>The reason for incompatibility; null if compatible. </returns>
    public static string? CheckHostVersion(string? sdkVersion, string? maxHostVersion, string? hostVersion)
    {
        if (!TryParse(sdkVersion, out var sdk))
        {
            return $"Development package version '{sdkVersion}' is not a valid version number";
        }

        if (TryParse(MinSdkVersion, out var minimum) && sdk.ComparePrecedenceTo(minimum) < 0)
        {
            return $"The plug-in is compiled based on the old version BetterGI ({sdkVersion}), please update the plug-in";
        }

        // Main programs such as development versions that cannot parse version numbers skip the following comparison.
        if (!TryParse(hostVersion, out var host))
        {
            return null;
        }

        if (sdk.ComparePrecedenceTo(host) > 0)
        {
            return $"Requires BetterGI {sdkVersion} or higher";
        }

        if (!string.IsNullOrEmpty(maxHostVersion))
        {
            if (!TryParse(maxHostVersion, out var maximum))
            {
                return $"The highest supported version '{maxHostVersion}' is not a valid version number";
            }

            if (host.ComparePrecedenceTo(maximum) > 0)
            {
                return $"Only supports BetterGI {maxHostVersion}";
            }
        }

        return null;
    }

    /// <summary>
    /// Whether the plug-in ID complies with the rules and is not a reserved ID.
    /// </summary>
    public static bool IsValidId(string? id) => id is not null && IdRegex().IsMatch(id) && !ReservedIds.Contains(id);

    /// <summary>
    /// Parse version numbers in Semver strict format.
    /// </summary>
    private static bool TryParse(string? value, out SemVersion version)
    {
        var parsed = SemVersion.TryParse(value, SemVersionStyles.Strict, out var result);
        version = result!;
        return parsed;
    }

    /// <summary>
    /// Plug-in identification rules: start with a lowercase letter, contain only lowercase letters, numbers, and underscores, up to 32 characters.
    /// </summary>
    [GeneratedRegex("^[a-z][a-z0-9_]{0,31}$")]
    private static partial Regex IdRegex();
}
