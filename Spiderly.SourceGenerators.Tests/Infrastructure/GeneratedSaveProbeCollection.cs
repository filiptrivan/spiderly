using System.Threading.Tasks;
using Xunit;

namespace Spiderly.SourceGenerators.Tests.Infrastructure;

/// <summary>
/// The classes that run the save probe (<see cref="GeneratedSaveRuntimeHarness"/>). The probe compiles once for
/// the test run, and its first save JITs EF Core and Sqlite. Measured 2026-12-23, one run: the compile took
/// 14 s and the first save 4 s. xUnit charged both to whichever test ran first, so the fixture pays them before
/// the first test: each test's time is then its own save.
/// <para>
/// One collection runs its classes one after the other. That costs little: before, the second class waited on
/// the first one's compile anyway, and the saves after it took under 3 s in all (the same run).
/// </para>
/// </summary>
[CollectionDefinition(Collection)]
public sealed class GeneratedSaveProbeCollection : ICollectionFixture<GeneratedSaveProbeCollection.WarmedProbe>
{
    public const string Collection = "Generated save probe";

    public sealed class WarmedProbe : IAsyncLifetime
    {
        // Any valid body: only the compile and the JIT matter here.
        public Task InitializeAsync() => GeneratedSaveRuntimeHarness.RunAsync("Oak", ["A1"], dryRun: false);

        public Task DisposeAsync() => Task.CompletedTask;
    }
}
