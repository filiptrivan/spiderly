using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;

namespace Spiderly.SourceGenerators.Tests.Infrastructure;

/// <summary>
/// The metadata references every generator test compiles against: this test assembly's full runtime closure.
/// <para>
/// Taking the whole closure rather than naming assemblies means the list cannot drift as generated code starts
/// referencing something new — and since the test project references <c>Spiderly.Shared</c> / <c>.Security</c> /
/// <c>.Infrastructure</c>, ASP.NET Core and Mapster, all of those are included.
/// </para>
/// <para>
/// Built once per test run (<c>static readonly</c>): <see cref="MetadataReference.CreateFromFile"/> over ~170
/// assemblies is expensive enough that doing it per test case would be the dominant cost of the suite.
/// </para>
/// </summary>
internal static class TestMetadataReferences
{
    internal static readonly IReadOnlyList<MetadataReference> All = Build();

    /// <summary>
    /// Only the core library. A generator that reads its entities from syntax and emits no code that must
    /// compile (<c>EntityValidationGenerator</c>) needs no more. With <see cref="All"/>, it walks every type of
    /// ~170 referenced assemblies on each run, looking for referenced entities. Measured on 2026-12-23, the
    /// OneToOneDiagnosticsTests class run alone: its cold first test took 2 s with All and 1 s with this, and
    /// each later test 137 to 204 ms with All and 20 to 31 ms with this. A test of a rule that reads
    /// referenced entities (a blob key prefix across projects) needs <see cref="All"/>.
    /// </summary>
    internal static readonly IReadOnlyList<MetadataReference> CoreLibOnly =
        [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)];

    private static IReadOnlyList<MetadataReference> Build()
    {
        // File.Exists("") is false, so no separate empty-string guard is needed.
        string trustedPlatform = (string)System.AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!;

        return trustedPlatform.Split(Path.PathSeparator)
            .Where(File.Exists)
            .Distinct()
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToImmutableArray();
    }
}
