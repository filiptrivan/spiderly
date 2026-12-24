using Spiderly.Shared.DTO;
using System.Threading.Tasks;
using Xunit;

namespace Spiderly.SourceGenerators.Tests.Infrastructure;

/// <summary>
/// Warms the Build probe (<see cref="GeneratedBuildRuntimeHarness"/>) before the first test of its class.
/// The probe compiles once for the test run, and its first Build JITs EF Core and Sqlite. Measured 2026-12-24,
/// PaginatedBuildRuntimeBehaviorTests run alone: its first test took 4 s and each other test under 0.11 s.
/// xUnit charged both costs to whichever test ran first, so this fixture pays them before that test: each
/// test's time is then its own Build. <see cref="GeneratedSaveProbeCollection"/> does the same for the save probe.
/// </summary>
public sealed class GeneratedBuildProbeFixture : IAsyncLifetime
{
    // Any valid filter and row: only the compile and the JIT matter here. A failure throws, so it fails the class.
    public Task InitializeAsync() => GeneratedBuildRuntimeHarness.RunBuildAsync(new FilterDTO { Rows = 10 }, ("A", 1));

    public Task DisposeAsync() => Task.CompletedTask;
}
