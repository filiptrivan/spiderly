using Spiderly.SourceGenerators.Shared;
using Spiderly.SourceGenerators.Tests.Infrastructure;

namespace Spiderly.SourceGenerators.Tests.Generators;

/// <summary>
/// A generated save never writes a server-owned link (<see cref="PropertyAttributeExtensions.IsServerOwned"/>).
/// It takes no id from the body, and it does not clear the link when the body has none
/// (<see cref="GeneratedLinkSaveRuntimeHarness"/>).
/// </summary>
public class ServerOwnedLinkSaveRuntimeTests : IClassFixture<ServerOwnedLinkSaveRuntimeTests.WarmedProbe>
{
    /// <summary>Pays the probe's compile and the first save's JIT, so no test is charged for them.</summary>
    public sealed class WarmedProbe : IAsyncLifetime
    {
        public Task InitializeAsync() => GeneratedLinkSaveRuntimeHarness.SaveAsync(update: false, bodyDeskId: null);

        public Task DisposeAsync() => Task.CompletedTask;
    }

    // The open link is the control: the same body does write it.
    [Theory]
    [InlineData(false, 2L, null)]
    [InlineData(true, 2L, 1L)]
    [InlineData(true, null, 1L)]
    public async Task A_save_writes_the_open_link_and_leaves_each_server_owned_link_as_stored(bool update, long? bodyDeskId, long? storedDeskId)
    {
        GeneratedLinkSaveRuntimeHarness.Links links = await GeneratedLinkSaveRuntimeHarness.SaveAsync(update, bodyDeskId);

        Assert.Equal(new(Open: bodyDeskId, Marked: storedDeskId, MarkedWithKey: storedDeskId, MarkedKey: storedDeskId), links);
    }
}
