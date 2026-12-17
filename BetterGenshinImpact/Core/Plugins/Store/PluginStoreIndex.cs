using System.Collections.Generic;

namespace BetterGenshinImpact.Core.Plugins.Store;

// Model for plugin store index store.json. Read using Global.ManifestJsonOptions(snake_case), unknown fields ignored.
// See Section 3 of Docs/design/plugin-store.md for the format. After parsing, it is verified by PluginStoreIndexParser and the relative address is replaced with an absolute address.
// Host internal type, no compatibility is promised, plug-ins should not be used.

/// <summary>
/// Store index.
/// </summary>
public sealed class PluginStoreIndex
{
    /// <summary>
    /// Index format version, currently 1.
    /// </summary>
    public int SchemaVersion { get; set; }

    /// <summary>
    /// Store name, can be empty.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Index generation time (ISO 8601), can be empty.
    /// </summary>
    public string UpdatedAt { get; set; } = string.Empty;

    /// <summary>
    /// The default NuGet v3 service index address, used when the NuGet source does not write source. Not empty after parsing.
    /// </summary>
    public string NugetSource { get; set; } = string.Empty;

    /// <summary>
    /// Classification.
    /// </summary>
    public List<StoreCategory> Categories { get; set; } = [];

    /// <summary>
    /// plugin.
    /// </summary>
    public List<StorePlugin> Plugins { get; set; } = [];
}

/// <summary>
/// Store categories.
/// </summary>
public sealed class StoreCategory
{
    /// <summary>
    /// Classification identification.
    /// </summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>
    /// display name.
    /// </summary>
    public string Name { get; set; } = string.Empty;
}

/// <summary>
/// A plugin in the store.
/// </summary>
public sealed class StorePlugin
{
    /// <summary>
    /// Plug-in ID, the same as the id of the plug-in manifest.
    /// </summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>
    /// display name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// One sentence explanation.
    /// </summary>
    public string Summary { get; set; } = string.Empty;

    /// <summary>
    /// author.
    /// </summary>
    public List<string> Authors { get; set; } = [];

    /// <summary>
    /// The identifier of the category it belongs to. After parsing, only the categories declared in the index are retained.
    /// </summary>
    public List<string> Categories { get; set; } = [];

    /// <summary>
    /// Home page, only accepts http, https, can be empty.
    /// </summary>
    public string Homepage { get; set; } = string.Empty;

    /// <summary>
    /// Icon address, can be empty.
    /// </summary>
    public string Icon { get; set; } = string.Empty;

    /// <summary>
    /// Cover address, can be empty.
    /// </summary>
    public string Cover { get; set; } = string.Empty;

    /// <summary>
    /// Screenshot address.
    /// </summary>
    public List<string> Screenshots { get; set; } = [];

    /// <summary>
    /// Description document (Markdown) address, can be empty.
    /// </summary>
    public string Readme { get; set; } = string.Empty;

    /// <summary>
    /// Version, after parsing, it is arranged from high to low, including only the official version.
    /// </summary>
    public List<StorePluginVersion> Versions { get; set; } = [];
}

/// <summary>
/// A version of the store plugin.
/// </summary>
public sealed class StorePluginVersion
{
    /// <summary>
    /// Plug-in version, Semver.
    /// </summary>
    public string Version { get; set; } = string.Empty;

    /// <summary>
    /// The development package version used when compiling, that is, the minimum supported BetterGI version.
    /// </summary>
    public string SdkVersion { get; set; } = string.Empty;

    /// <summary>
    /// The highest supported BetterGI version, an empty string means no limit.
    /// </summary>
    public string MaxHostVersion { get; set; } = string.Empty;

    /// <summary>
    /// Release date, can be empty.
    /// </summary>
    public string ReleasedAt { get; set; } = string.Empty;

    /// <summary>
    /// Update log, can be empty.
    /// </summary>
    public string Changelog { get; set; } = string.Empty;

    /// <summary>
    /// Install the package sources and try them in order.
    /// </summary>
    public List<StorePackageSource> Packages { get; set; } = [];
}

/// <summary>
/// A source of installation packages: direct address (url) or NuGet package (nuget), choose one.
/// </summary>
public sealed class StorePackageSource
{
    /// <summary>
    /// Direct download address, .zip or .nupkg.
    /// </summary>
    public string? Url { get; set; }

    /// <summary>
    /// Alternate address with exactly the same content as <see cref="Url"/>.
    /// </summary>
    public List<string> Mirrors { get; set; } = [];

    /// <summary>
    /// NuGet packages.
    /// </summary>
    public StoreNuGetPackage? Nuget { get; set; }

    /// <summary>
    /// The actual file size downloaded from this source.
    /// </summary>
    public long Size { get; set; }

    /// <summary>
    /// The SHA256 of the file actually downloaded from this source.
    /// </summary>
    public string? Sha256 { get; set; }

    /// <summary>
    /// The SHA512 of the file actually downloaded from this source, used when SHA256 is not available.
    /// </summary>
    public string? Sha512 { get; set; }
}

/// <summary>
/// NuGet package source. Version uses the version of the version entry in which it is used.
/// </summary>
public sealed class StoreNuGetPackage
{
    /// <summary>
    /// NuGet package identifier.
    /// </summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>
    /// NuGet v3 service index address; when empty, the index's nuget_source is used. Not empty after parsing.
    /// </summary>
    public string? Source { get; set; }
}
