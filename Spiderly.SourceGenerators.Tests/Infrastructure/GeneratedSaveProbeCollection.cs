using System.Threading.Tasks;
using Xunit;

namespace Spiderly.SourceGenerators.Tests.Infrastructure;

/// <summary>
/// The classes that run the save probe (<see cref="GeneratedSaveRuntimeHarness"/>). The probe is compiled once
/// for the test run, about 14 s, and its first save JITs EF Core and Sqlite, about 4 s. The collection's
/// fixture pays both before the first test, so that cost shows as the collection's setup, and each test's
/// time is its own save.
/// </summary>
[CollectionDefinition(Name)]
public sealed class GeneratedSaveProbeCollection : ICollectionFixture<GeneratedSaveProbeCollection.CompiledProbe>
{
    public const string Name = "Generated save probe";

    public sealed class CompiledProbe : IAsyncLifetime
    {
        public Task InitializeAsync() => GeneratedSaveRuntimeHarness.RunAsync("Oak", ["A1"], dryRun: false);

        public Task DisposeAsync() => Task.CompletedTask;
    }
}
