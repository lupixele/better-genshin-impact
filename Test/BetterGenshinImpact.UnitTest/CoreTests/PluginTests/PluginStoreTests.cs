using System.Net;
using System.Security.Cryptography;
using System.Text;
using BetterGenshinImpact.Core.Plugins.Hosting;
using BetterGenshinImpact.Core.Plugins.Store;
using BetterGenshinImpact.Infrastructure.Network.Download;
using Microsoft.Extensions.Logging.Abstractions;

namespace BetterGenshinImpact.UnitTest.CoreTests.PluginTests;

/// <summary>
/// Plug-in store (Docs/design/plugin-store.md): index parsing and filtering, NuGet download address, multi-source download fallback, offline caching, version comparison.
/// All network requests are answered by the processor within the test and do not access the real network.
/// </summary>
public sealed class PluginStoreTests : IDisposable
{
    /// <summary>
    /// The index address used for testing, relative addresses are based on it.
    /// </summary>
    private static readonly Uri IndexUrl = new("https://store.example.com/bgi/store.json");

    /// <summary>
    /// A temporary directory exclusive to this test.
    /// </summary>
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bettergi-plugin-store-test-" + Guid.NewGuid().ToString("N"));

    /// <summary>
    /// Create a temporary directory.
    /// </summary>
    public PluginStoreTests() => Directory.CreateDirectory(_root);

    /// <summary>
    /// Relative addresses are replaced with absolute addresses based on the index address; the homepage only accepts absolute addresses; unknown categories are removed.
    /// </summary>
    [Fact]
    public void Parse_ResolvesRelativeUrls()
    {
        var index = PluginStoreIndexParser.Parse("""
            {
              "schema_version": 1,
              "name": "测试商店",
              "categories": [ { "id": "ocr", "name": "OCR" } ],
              "plugins": [ {
                "id": "paddle_ocr",
                "name": " Paddle OCR ",
                "categories": [ "ocr", "unknown" ],
                "homepage": "docs/readme.html",
                "icon": "images/icon.png",
                "cover": "/covers/paddle.png",
                "screenshots": [ "images/1.png", "javascript:alert(1)" ],
                "readme": "https://cdn.example.com/readme.md",
                "versions": [ {
                  "version": "1.0.0",
                  "sdk_version": "0.9.0",
                  "packages": [ { "url": "packages/paddle_ocr-1.0.0.zip", "mirrors": [ "https://mirror.example.com/p.zip" ], "size": 10, "sha256": "abc" } ]
                } ]
              } ]
            }
            """, IndexUrl);

        Assert.Equal("测试商店", index.Name);
        Assert.Equal(PluginStoreIndexParser.DefaultNuGetSource, index.NugetSource);
        var plugin = Assert.Single(index.Plugins);
        Assert.Equal("Paddle OCR", plugin.Name);
        Assert.Equal(["ocr"], plugin.Categories);
        Assert.Equal(string.Empty, plugin.Homepage);
        Assert.Equal("https://store.example.com/bgi/images/icon.png", plugin.Icon);
        Assert.Equal("https://store.example.com/covers/paddle.png", plugin.Cover);
        Assert.Equal(["https://store.example.com/bgi/images/1.png"], plugin.Screenshots);
        var package = Assert.Single(Assert.Single(plugin.Versions).Packages);
        Assert.Equal("https://store.example.com/bgi/packages/paddle_ocr-1.0.0.zip", package.Url);
        Assert.Equal(["https://mirror.example.com/p.zip"], package.Mirrors);
    }

    /// <summary>
    /// Pre-release versions, invalid version numbers, duplicate versions, and versions without available sources are ignored, and the rest are arranged from high to low by version;
    /// Plug-ins with no available version, illegal identifiers, or duplicate plug-ins are ignored.
    /// </summary>
    [Fact]
    public void Parse_FiltersVersionsAndPlugins()
    {
        var index = PluginStoreIndexParser.Parse("""
            {
              "schema_version": 1,
              "plugins": [
                { "id": "good", "name": "好", "versions": [
                  { "version": "1.2.0", "packages": [ { "url": "a.zip", "size": 1, "sha256": "x" } ] },
                  { "version": "2.0.0-beta.1", "packages": [ { "url": "b.zip", "size": 1, "sha256": "x" } ] },
                  { "version": "1.10.0", "packages": [ { "url": "c.zip", "size": 1, "sha512": "x" } ] },
                  { "version": "1.2", "packages": [ { "url": "d.zip", "size": 1, "sha256": "x" } ] },
                  { "version": "1.2.0", "packages": [ { "url": "e.zip", "size": 1, "sha256": "x" } ] },
                  { "version": "1.3.0", "packages": [
                    { "url": "f.zip", "size": 0, "sha256": "x" },
                    { "url": "g.zip", "size": 1 },
                    { "url": "h.zip", "nuget": { "id": "H" }, "size": 1, "sha256": "x" }
                  ] }
                ] },
                { "id": "good", "name": "重复", "versions": [ { "version": "1.0.0", "packages": [ { "url": "a.zip", "size": 1, "sha256": "x" } ] } ] },
                { "id": "Bad-Id", "name": "标识不合法", "versions": [ { "version": "1.0.0", "packages": [ { "url": "a.zip", "size": 1, "sha256": "x" } ] } ] },
                { "id": "beta_only", "name": "只有预发布", "versions": [ { "version": "1.0.0-rc.1", "packages": [ { "url": "a.zip", "size": 1, "sha256": "x" } ] } ] },
                { "id": "no_name", "versions": [ { "version": "1.0.0", "packages": [ { "url": "a.zip", "size": 1, "sha256": "x" } ] } ] }
              ]
            }
            """, IndexUrl);

        var plugin = Assert.Single(index.Plugins);
        Assert.Equal("好", plugin.Name);
        Assert.Equal(["1.10.0", "1.2.0"], plugin.Versions.Select(v => v.Version));
        Assert.Equal("https://store.example.com/bgi/a.zip", plugin.Versions[1].Packages.Single().Url);
    }

    /// <summary>
    /// NuGet source: If the service index is not specified, the nuget_source of the index is used, otherwise nuget.org is used.
    /// </summary>
    [Fact]
    public void Parse_UsesNuGetSourceDefaults()
    {
        var index = PluginStoreIndexParser.Parse("""
            {
              "schema_version": 1,
              "nuget_source": "nuget/index.json",
              "plugins": [ { "id": "ocr", "name": "OCR", "versions": [ { "version": "1.0.0", "packages": [
                { "nuget": { "id": " BetterGI.Plugin.Ocr " }, "size": 5, "sha512": "x" },
                { "nuget": { "id": "BetterGI.Plugin.Ocr", "source": "https://api.nuget.org/v3/index.json" }, "size": 5, "sha512": "x" }
              ] } ] } ]
            }
            """, IndexUrl);

        var packages = index.Plugins.Single().Versions.Single().Packages;
        Assert.Equal("https://store.example.com/bgi/nuget/index.json", index.NugetSource);
        Assert.Equal("BetterGI.Plugin.Ocr", packages[0].Nuget!.Id);
        Assert.Equal(index.NugetSource, packages[0].Nuget!.Source);
        Assert.Equal("https://api.nuget.org/v3/index.json", packages[1].Nuget!.Source);
    }

    /// <summary>
    /// Index tips with higher format versions will update BetterGI; if the format version is missing or the JSON is invalid, an error will occur.
    /// </summary>
    [Theory]
    [InlineData("""{ "schema_version": 2, "plugins": [] }""", "更新版本的 BetterGI")]
    [InlineData("""{ "plugins": [] }""", "schema_version")]
    [InlineData("""{ "schema_version": 1, """, "格式错误")]
    public void Parse_RejectsUnsupportedIndex(string json, string expected)
    {
        var e = Assert.Throws<PluginStoreException>(() => PluginStoreIndexParser.Parse(json, IndexUrl));
        Assert.Contains(expected, e.Message);
    }

    /// <summary>
    /// nupkg address: The package ID and version are in lowercase, the build metadata is removed from the version, and the base address is filled in if it lacks a trailing slash.
    /// </summary>
    [Theory]
    [InlineData("https://api.nuget.org/v3-flatcontainer/", "BetterGI.Plugin.Ocr", "1.2.0",
        "https://api.nuget.org/v3-flatcontainer/bettergi.plugin.ocr/1.2.0/bettergi.plugin.ocr.1.2.0.nupkg")]
    [InlineData("https://nuget.example.com/flat", "Foo", "2.0.0+abc",
        "https://nuget.example.com/flat/foo/2.0.0/foo.2.0.0.nupkg")]
    public void BuildPackageUrl_FollowsPackageBaseAddressRules(string baseAddress, string id, string version, string expected)
        => Assert.Equal(expected, NuGetPackageResolver.BuildPackageUrl(new Uri(baseAddress), id, version).AbsoluteUri);

    /// <summary>
    /// Get PackageBaseAddress/3.0.0 from the service index; the same service index is only requested once.
    /// </summary>
    [Fact]
    public async Task Resolve_ReadsServiceIndexOnce()
    {
        var requests = 0;
        using var client = new HttpClient(new Handler(request =>
        {
            requests++;
            Assert.Equal("https://nuget.example.com/v3/index.json", request.RequestUri!.AbsoluteUri);
            return Json("""
                { "version": "3.0.0", "resources": [
                  { "@id": "https://nuget.example.com/search", "@type": "SearchQueryService" },
                  { "@id": "https://nuget.example.com/flat/", "@type": "PackageBaseAddress/3.0.0" }
                ] }
                """);
        }));
        var resolver = new NuGetPackageResolver(client);

        var first = await resolver.ResolveAsync("https://nuget.example.com/v3/index.json", "A", "1.0.0", CancellationToken.None);
        var second = await resolver.ResolveAsync("https://nuget.example.com/v3/index.json", "B", "2.0.0", CancellationToken.None);

        Assert.Equal("https://nuget.example.com/flat/a/1.0.0/a.1.0.0.nupkg", first.AbsoluteUri);
        Assert.Equal("https://nuget.example.com/flat/b/2.0.0/b.2.0.0.nupkg", second.AbsoluteUri);
        Assert.Equal(1, requests);
    }

    /// <summary>
    /// If the first source fails to download, change to the next source; the NuGet source first parses the service index, and the downloaded content is verified by hash.
    /// </summary>
    [Fact]
    public async Task Download_FallsBackToNextSource()
    {
        var data = Encoding.UTF8.GetBytes("plugin package");
        var sha512 = Convert.ToHexString(SHA512.HashData(data));
        var requested = new List<string>();
        using var client = new HttpClient(new Handler(request =>
        {
            var url = request.RequestUri!.AbsoluteUri;
            requested.Add(url);
            return url switch
            {
                "https://broken.example.com/p.zip" => new HttpResponseMessage(HttpStatusCode.NotFound),
                "https://nuget.example.com/v3/index.json" => Json("""
                    { "resources": [ { "@id": "https://nuget.example.com/flat/", "@type": "PackageBaseAddress/3.0.0" } ] }
                    """),
                "https://nuget.example.com/flat/bettergi.plugin.demo/1.0.0/bettergi.plugin.demo.1.0.0.nupkg"
                    => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) },
                _ => throw new InvalidOperationException($"意外的请求：{url}"),
            };
        }));
        var downloader = new PluginPackageDownloader(new DownloadService(client, Path.Combine(_root, "Downloads")),
            new NuGetPackageResolver(client), NullLogger.Instance);
        var plugin = new StorePlugin { Id = "demo", Name = "示例" };
        var version = new StorePluginVersion
        {
            Version = "1.0.0",
            Packages =
            [
                new StorePackageSource { Url = "https://broken.example.com/p.zip", Size = data.Length, Sha512 = sha512 },
                new StorePackageSource
                {
                    Nuget = new StoreNuGetPackage { Id = "BetterGI.Plugin.Demo", Source = "https://nuget.example.com/v3/index.json" },
                    Size = data.Length,
                    Sha512 = sha512,
                },
            ],
        };

        var result = await downloader.DownloadAsync(plugin, version, null, CancellationToken.None);

        Assert.Same(version.Packages[1], result.Source);
        Assert.Equal(data, await File.ReadAllBytesAsync(result.FilePath));
        Assert.EndsWith(".nupkg", result.FilePath);
        Assert.Equal("https://broken.example.com/p.zip", requested[0]);
    }

    /// <summary>
    /// When all sources fail, the error message lists the reason for each source.
    /// </summary>
    [Fact]
    public async Task Download_ReportsAllSourceErrors()
    {
        using var client = new HttpClient(new Handler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));
        var downloader = new PluginPackageDownloader(new DownloadService(client, Path.Combine(_root, "Downloads")),
            new NuGetPackageResolver(client), NullLogger.Instance);
        var version = new StorePluginVersion
        {
            Version = "1.0.0",
            Packages =
            [
                new StorePackageSource { Url = "https://a.example.com/p.zip", Size = 1, Sha256 = "00" },
                new StorePackageSource { Url = "https://b.example.com/p.zip", Size = 1, Sha256 = "00" },
            ],
        };

        var e = await Assert.ThrowsAsync<PluginStoreException>(() =>
            downloader.DownloadAsync(new StorePlugin { Id = "demo", Name = "示例" }, version, null, CancellationToken.None));

        Assert.Contains("a.example.com", e.Message);
        Assert.Contains("b.example.com", e.Message);
    }

    /// <summary>
    /// Save the offline cache when the pull is successful; later return to the cache and mark offline and error reasons when the pull fails.
    /// </summary>
    [Fact]
    public async Task Load_FallsBackToOfflineCache()
    {
        var online = true;
        using var client = new HttpClient(new Handler(_ => online
            ? Json("""{ "schema_version": 1, "plugins": [ { "id": "demo", "name": "示例", "versions": [ { "version": "1.0.0", "packages": [ { "url": "a.zip", "size": 1, "sha256": "x" } ] } ] } ] }""")
            : new HttpResponseMessage(HttpStatusCode.BadGateway)));
        var store = new PluginStoreClient(client, Path.Combine(_root, "Cache"), NullLogger.Instance);
        var source = new PluginStoreSource("custom_test", "测试", IndexUrl, false);

        var fresh = await store.LoadAsync(source, CancellationToken.None);
        Assert.False(fresh.IsOffline);
        Assert.Null(fresh.Error);

        online = false;
        var cached = await store.LoadAsync(source, CancellationToken.None);
        Assert.True(cached.IsOffline);
        Assert.NotNull(cached.Error);
        Assert.Equal("demo", Assert.Single(cached.Index.Plugins).Id);

        store.DeleteCache(source);
        await Assert.ThrowsAsync<PluginStoreException>(() => store.LoadAsync(source, CancellationToken.None));
    }

    /// <summary>
    /// Only https or native http addresses can be used as store origins.
    /// </summary>
    [Theory]
    [InlineData("https://example.com/store.json", true)]
    [InlineData("http://localhost:8080/store.json", true)]
    [InlineData("http://127.0.0.1/store.json", true)]
    [InlineData("http://example.com/store.json", false)]
    [InlineData("file:///C:/store.json", false)]
    public void IsAllowedUrl_RequiresHttps(string url, bool expected)
        => Assert.Equal(expected, PluginStoreSource.IsAllowedUrl(new Uri(url)));

    /// <summary>
    /// Version comparison is based on Semver priority, and invalid version numbers are not considered updates.
    /// </summary>
    [Theory]
    [InlineData("1.10.0", "1.9.0", true)]
    [InlineData("1.0.0", "1.0.0", false)]
    [InlineData("1.0.0", "1.0.0-beta", true)]
    [InlineData("1.0", "0.9.0", false)]
    public void IsNewer_ComparesSemver(string a, string b, bool expected)
        => Assert.Equal(expected, PluginStoreService.IsNewer(a, b));

    /// <summary>
    /// Host version check: gives the reason when it is lower than sdk_version or higher than max_host_version.
    /// </summary>
    [Theory]
    [InlineData("1.0.0", "", "1.2.0", false)]
    [InlineData("1.3.0", "", "1.2.0", true)]
    [InlineData("1.0.0", "1.1.0", "1.2.0", true)]
    [InlineData("1.0.0", "1.2.0", "1.2.0", false)]
    public void CheckHostVersion_UsesSdkAndMaxVersion(string sdk, string max, string host, bool incompatible)
        => Assert.Equal(incompatible, PluginCompatibility.CheckHostVersion(sdk, max, host) is not null);

    /// <summary>
    /// Delete the temporary directory.
    /// </summary>
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    /// <summary>
    /// Returns a response with JSON content.
    /// </summary>
    private static HttpResponseMessage Json(string json)
        => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    /// <summary>
    /// The handler that answers requests on a delegate basis.
    /// </summary>
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        /// <inheritdoc />
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(respond(request));
    }
}
