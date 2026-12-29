using Spiderly.SourceGenerators.Tests.Infrastructure;
using static Spiderly.SourceGenerators.Tests.Infrastructure.GeneratedJunctionSaveRuntimeHarness;

namespace Spiderly.SourceGenerators.Tests.Generators;

/// <summary>
/// Runs the generated save of a <c>[ComplexManyToManyList]</c>. The save deletes the junction rows and inserts
/// them again, so only a run shows that a <c>[ReadOnly]</c> or <c>[SystemColumn]</c> column keeps its stored value.
/// </summary>
public class ComplexManyToManyListRuntimeTests : IClassFixture<ComplexManyToManyListRuntimeTests.WarmedProbe>
{
    /// <summary>
    /// Pays the probe's compile and its first save before the first test, as
    /// <see cref="GeneratedSaveProbeCollection"/> does, for its reason.
    /// </summary>
    public sealed class WarmedProbe : IAsyncLifetime
    {
        public Task InitializeAsync() => SaveAsync(null, null);

        public Task DisposeAsync() => Task.CompletedTask;
    }

    private static readonly Row Stored = new(5, 10, 11, 12);

    [Theory]
    [InlineData(90, 91, 92)]
    [InlineData(null, null, null)]
    public async Task Save_OfAStoredRow_WritesTheWritableColumnAndKeepsTheMarkedColumns(int? counter, int? reserved, int? syncTick)
    {
        Assert.Equal(new Row(6, 10, 11, 12), await SaveAsync(Stored, new Row(6, counter, reserved, syncTick)));
    }

    [Theory]
    [InlineData(90, 91, 92)]
    [InlineData(null, null, null)]
    public async Task Save_OfANewRow_GivesTheMarkedColumnsTheEntitysDefaults(int? counter, int? reserved, int? syncTick)
    {
        Assert.Equal(new Row(6, 7, null, null), await SaveAsync(null, new Row(6, counter, reserved, syncTick)));
    }

    [Fact]
    public async Task Save_OfAStoredRowWithNoWritableValue_DeletesTheRow()
    {
        Assert.Null(await SaveAsync(Stored, Stored with { Stock = null }));
    }

    [Fact]
    public async Task Save_OfAnEmptyList_DeletesTheRow()
    {
        Assert.Null(await SaveAsync(Stored, null));
    }
}
