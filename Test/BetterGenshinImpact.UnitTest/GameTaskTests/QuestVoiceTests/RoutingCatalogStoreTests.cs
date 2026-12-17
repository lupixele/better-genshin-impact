using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Routing;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Routing;
using Xunit;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.QuestVoiceTests;

/// <summary>Real disk verification upgrades, backups, conflicts and export paths, does not simulate file systems. </summary>
public sealed class RoutingCatalogStoreTests
{
    /// <summary>After the old directory is saved as version 2, the original files are backed up and the original character and asset resolution remain unchanged. </summary>
    [Fact]
    public async Task Legacy_roundtrip_and_export_preserve_assets_and_backup()
    {
        using var fixture = new RoutingFixture();
        await fixture.WriteAsync();
        var original = await File.ReadAllBytesAsync(fixture.CatalogPath);
        var store = new RoutingCatalogStore();
        var loaded = await store.LoadAsync(fixture.CatalogPath);
        var saved = await store.SaveAsync(fixture.CatalogPath, Upgrade(loaded.Catalog), loaded.CatalogSha256);
        Assert.Equal(original, await File.ReadAllBytesAsync(fixture.CatalogPath + ".bak"));
        Assert.Equal(2, saved.Catalog.Version);
        Assert.Equal(loaded.Catalog.Voices, saved.Catalog.Voices);
        var exported = await store.SaveAsync(Path.Combine(fixture.Root, "export", "voices.json"), saved.Catalog, null);
        Assert.Equal(saved.Catalog.Voices, exported.Catalog.Voices);
        Assert.Equal("genshin.aether", exported.Catalog.ProtagonistId);
    }

    /// <summary>External updates during editing cannot be overwritten by old drafts. </summary>
    [Fact]
    public async Task Concurrent_external_edit_and_cancel_do_not_corrupt_existing_data()
    {
        using var fixture = new RoutingFixture();
        await fixture.WriteAsync();
        var store = new RoutingCatalogStore();
        var loaded = await store.LoadAsync(fixture.CatalogPath);
        await File.AppendAllTextAsync(fixture.CatalogPath, " ");
        var changed = await File.ReadAllBytesAsync(fixture.CatalogPath);
        await Assert.ThrowsAsync<VoiceException>(() => store.SaveAsync(fixture.CatalogPath, Upgrade(loaded.Catalog), loaded.CatalogSha256));
        Assert.Equal(changed, await File.ReadAllBytesAsync(fixture.CatalogPath));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.SaveAsync(fixture.CatalogPath, Upgrade(loaded.Catalog), null, new(true)));
        Assert.Equal(changed, await File.ReadAllBytesAsync(fixture.CatalogPath));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(fixture.CatalogPath)!, "*.tmp-*"));
    }

    /// <summary>The existing target must be conditioned on the read version, and illegal references cannot damage the directory. </summary>
    [Fact]
    public async Task Existing_target_and_invalid_references_are_rejected_before_writing()
    {
        using var fixture = new RoutingFixture();
        await fixture.WriteAsync();
        var store = new RoutingCatalogStore();
        var loaded = await store.LoadAsync(fixture.CatalogPath);
        await Assert.ThrowsAsync<VoiceException>(() => store.SaveAsync(fixture.CatalogPath, Upgrade(loaded.Catalog), null));
        var bad = new RoutingCatalog(2, "genshin", null, [], null, "missing", MissingVoicePolicy.Fallback, [], []);
        await Assert.ThrowsAsync<VoiceException>(() => store.SaveAsync(fixture.CatalogPath, bad, loaded.CatalogSha256));
        Assert.Equal(loaded.CatalogSha256, (await store.LoadAsync(fixture.CatalogPath)).CatalogSha256);
    }

    /// <summary>Select the new version without changing the original data content. </summary>
    private static RoutingCatalog Upgrade(RoutingCatalog catalog) => new(2, catalog.Game, catalog.ProtagonistId,
        catalog.PlayerNames, catalog.NarratorVoiceId, catalog.FallbackVoiceId, catalog.MissingVoicePolicy, catalog.Speakers, catalog.Voices);
}
