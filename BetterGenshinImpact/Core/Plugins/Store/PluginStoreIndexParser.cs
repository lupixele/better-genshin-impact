using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Plugins.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Semver;

namespace BetterGenshinImpact.Core.Plugins.Store;

/// <summary>
/// Parse and verify the store index: unqualified plug-ins, versions, and installation package sources are discarded and logged, without affecting other entries;
/// Relative addresses are resolved to absolute addresses according to the index address; versions are arranged from high to low, and pre-release versions are ignored. See Section 3 of Docs/design/plugin-store.md for rules.
/// </summary>
internal static class PluginStoreIndexParser
{
    /// <summary>
    /// Supported index format versions.
    /// </summary>
    public const int SchemaVersion = 1;

    /// <summary>
    /// Index NuGet service index used when writing nuget_source.
    /// </summary>
    public const string DefaultNuGetSource = "https://api.nuget.org/v3/index.json";

    /// <summary>
    /// Parse index.
    /// </summary>
    /// <param name="json">Index content. </param>
    /// <param name="indexUrl">The index address, the relative address is based on it. </param>
    /// <param name="logger">Record discarded entries, can be empty. </param>
    /// <exception cref="PluginStoreException"> is not a valid index, or the format version is not supported. </exception>
    public static PluginStoreIndex Parse(string json, Uri indexUrl, ILogger? logger = null)
    {
        logger ??= NullLogger.Instance;
        PluginStoreIndex? index;
        try
        {
            index = JsonSerializer.Deserialize<PluginStoreIndex>(json, Global.ManifestJsonOptions);
        }
        catch (JsonException e)
        {
            throw new PluginStoreException($"Store index format error: {e.Message}", e);
        }

        if (index is null)
        {
            throw new PluginStoreException("Store index is empty.");
        }

        if (index.SchemaVersion > SchemaVersion)
        {
            throw new PluginStoreException("This store source requires a newer version of BetterGI, please update before using it.");
        }

        if (index.SchemaVersion < 1)
        {
            throw new PluginStoreException("Not a valid plugin store index: schema_version is missing.");
        }

        // 1. Default NuGet sources and categories
        index.NugetSource = ResolveUrl(index.NugetSource, indexUrl) ?? DefaultNuGetSource;
        index.Categories = (index.Categories ?? [])
            .Where(c => !string.IsNullOrWhiteSpace(c?.Id) && !string.IsNullOrWhiteSpace(c.Name))
            .DistinctBy(c => c.Id, StringComparer.Ordinal)
            .ToList();
        var categoryIds = index.Categories.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);

        // 2. Plug-in: When the identifier is repeated, only the first one is taken.
        var plugins = new List<StorePlugin>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var plugin in index.Plugins ?? [])
        {
            if (plugin is null)
            {
                continue;
            }

            var error = NormalizePlugin(plugin, indexUrl, index.NugetSource, categoryIds, logger);
            if (error is null && !ids.Add(plugin.Id))
            {
                error = "The logo is duplicated from the previous plugin";
            }

            if (error is not null)
            {
                logger.LogWarning("Plugin {Id} in store index {Url} Ignored: {Error}", indexUrl, plugin.Id, error);
                continue;
            }

            plugins.Add(plugin);
        }

        index.Plugins = plugins;
        return index;
    }

    /// <summary>
    /// Parse the address into an absolute http or https address; return null if it is empty or illegal.
    /// </summary>
    internal static string? ResolveUrl(string? value, Uri baseUrl)
    {
        if (string.IsNullOrWhiteSpace(value) || !Uri.TryCreate(baseUrl, value.Trim(), out var uri))
        {
            return null;
        }

        return uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp ? uri.AbsoluteUri : null;
    }

    /// <summary>
    /// Verify a plug-in and replace it with the absolute address and filtered version in place.
    /// </summary>
    /// <returns> Reason for disqualification; null when qualified. </returns>
    private static string? NormalizePlugin(StorePlugin plugin, Uri indexUrl, string nugetSource,
        HashSet<string> categoryIds, ILogger logger)
    {
        if (!PluginCompatibility.IsValidId(plugin.Id))
        {
            return "The plug-in ID is illegal";
        }

        if (string.IsNullOrWhiteSpace(plugin.Name))
        {
            return "Missing name";
        }

        plugin.Name = plugin.Name.Trim();
        plugin.Summary = plugin.Summary?.Trim() ?? string.Empty;
        plugin.Authors = (plugin.Authors ?? []).Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a.Trim()).ToList();
        plugin.Categories = (plugin.Categories ?? []).Where(categoryIds.Contains).Distinct(StringComparer.Ordinal).ToList();

        // The homepage is not parsed by index address, only absolute addresses are accepted.
        plugin.Homepage = Uri.TryCreate(plugin.Homepage, UriKind.Absolute, out var homepage)
                          && (homepage.Scheme == Uri.UriSchemeHttps || homepage.Scheme == Uri.UriSchemeHttp)
            ? homepage.AbsoluteUri
            : string.Empty;
        plugin.Icon = ResolveUrl(plugin.Icon, indexUrl) ?? string.Empty;
        plugin.Cover = ResolveUrl(plugin.Cover, indexUrl) ?? string.Empty;
        plugin.Readme = ResolveUrl(plugin.Readme, indexUrl) ?? string.Empty;
        plugin.Screenshots = (plugin.Screenshots ?? [])
            .Select(s => ResolveUrl(s, indexUrl))
            .OfType<string>()
            .ToList();

        // Version: Only official versions and versions with at least one available source are kept, sorted by version from high to low
        var versions = new List<(SemVersion Parsed, StorePluginVersion Version)>();
        foreach (var version in plugin.Versions ?? [])
        {
            if (version is null)
            {
                continue;
            }

            if (!SemVersion.TryParse(version.Version, SemVersionStyles.Strict, out var parsed))
            {
                logger.LogWarning("The version number {Version} of plugin {Id} is invalid and ignored.", plugin.Id, version.Version);
                continue;
            }

            if (parsed.IsPrerelease || versions.Any(v => v.Parsed.ComparePrecedenceTo(parsed) == 0))
            {
                continue;
            }

            version.SdkVersion ??= string.Empty;
            version.MaxHostVersion ??= string.Empty;
            version.ReleasedAt ??= string.Empty;
            version.Changelog ??= string.Empty;
            version.Packages = (version.Packages ?? [])
                .Where(p => p is not null && NormalizePackage(p, indexUrl, nugetSource))
                .ToList();
            if (version.Packages.Count == 0)
            {
                logger.LogWarning("Plug-in {Id} {Version} No installation package source available, ignored", plugin.Id, version.Version);
                continue;
            }

            versions.Add((parsed, version));
        }

        if (versions.Count == 0)
        {
            return "No official version available";
        }

        plugin.Versions = versions
            .OrderByDescending(v => v.Parsed, SemVersion.PrecedenceComparer)
            .Select(v => v.Version)
            .ToList();
        return null;
    }

    /// <summary>
    /// Verify the source of an installation package and replace it with an absolute address.
    /// </summary>
    /// <returns>is available. </returns>
    private static bool NormalizePackage(StorePackageSource package, Uri indexUrl, string nugetSource)
    {
        if (package.Size <= 0 || (string.IsNullOrWhiteSpace(package.Sha256) && string.IsNullOrWhiteSpace(package.Sha512)))
        {
            return false;
        }

        // Choose one between url and nuget
        if ((package.Url is not null) == (package.Nuget is not null))
        {
            return false;
        }

        if (package.Nuget is { } nuget)
        {
            if (string.IsNullOrWhiteSpace(nuget.Id))
            {
                return false;
            }

            nuget.Id = nuget.Id.Trim();
            nuget.Source = string.IsNullOrWhiteSpace(nuget.Source) ? nugetSource : ResolveUrl(nuget.Source, indexUrl);
            package.Mirrors = [];
            return nuget.Source is not null;
        }

        package.Url = ResolveUrl(package.Url, indexUrl);
        package.Mirrors = (package.Mirrors ?? [])
            .Select(m => ResolveUrl(m, indexUrl))
            .OfType<string>()
            .ToList();
        return package.Url is not null;
    }
}
