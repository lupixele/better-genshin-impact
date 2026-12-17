using System.Collections.Generic;

namespace BetterGenshinImpact.Core.Plugins;

/// <summary>
/// Plugin manifest plugin.json. Read using Global.ManifestJsonOptions(snake_case), unknown fields ignored.
/// See Section 9.2 of Docs/design/plugin-system.md for field rules.
/// </summary>
public sealed class PluginManifest
{
    /// <summary>
    /// Manifest format version, currently 1.
    /// </summary>
    public int ManifestVersion { get; set; }

    /// <summary>
    /// Plug-in ID: Start with a lowercase letter, contain only lowercase letters, numbers, and underscores, up to 32 characters.
    /// </summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>
    /// display name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Plug-in version, Semver format.
    /// </summary>
    public string Version { get; set; } = string.Empty;

    /// <summary>
    /// List of authors.
    /// </summary>
    public List<string> Authors { get; set; } = [];

    /// <summary>
    /// Plugin description.
    /// </summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>
    /// Entry assembly, relative path within the plug-in directory.
    /// </summary>
    public string Entry { get; set; } = string.Empty;

    /// <summary>
    /// The BetterGI version used during compilation is also the minimum BetterGI version supported by the plug-in.
    /// </summary>
    public string SdkVersion { get; set; } = string.Empty;

    /// <summary>
    /// The highest supported BetterGI version, an empty string means no limit.
    /// </summary>
    public string MaxHostVersion { get; set; } = string.Empty;

    /// <summary>
    /// The corresponding NuGet package identifier, which can be empty. Used to check installation packages when installing from the store's NuGet sources, see Docs/design/plugin-store.md section 3.1.
    /// </summary>
    public string PackageId { get; set; } = string.Empty;

    /// <summary>
    /// Plug-in homepage, can be empty.
    /// </summary>
    public string Homepage { get; set; } = string.Empty;

    /// <summary>
    /// Icon (1:1 PNG), relative path within the plugin directory, can be empty. Ignore if the path is unsafe.
    /// </summary>
    public string Icon { get; set; } = string.Empty;

    /// <summary>
    /// Cover (16:9 PNG or JPEG), relative path within the plugin directory, can be empty. Ignore if the path is unsafe.
    /// </summary>
    public string Cover { get; set; } = string.Empty;
}
