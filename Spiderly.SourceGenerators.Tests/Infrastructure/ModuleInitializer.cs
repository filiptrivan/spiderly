using System.Runtime.CompilerServices;
using Spiderly.SourceGenerators.Net;
using VerifyTests;

namespace Spiderly.SourceGenerators.Tests.Infrastructure;

public static class ModuleInitializer
{
    [ModuleInitializer]
    public static void Initialize()
    {
        VerifySourceGenerators.Initialize();
        WarmRoslyn();
    }

    /// <summary>
    /// The first generator run of a test process JITs Roslyn and reads every metadata reference
    /// (<see cref="TestMetadataReferences"/>). Measured 2026-12-23: it took 2 s of
    /// <c>PaginatedResultGeneratorTests</c>' 3.8 s run alone, and the same run after it took 13 ms.
    /// xUnit charged it to whichever test ran first, so one generator run here pays it before any test.
    /// Any generator and any entity do: only the JIT and the references matter.
    /// </summary>
    private static void WarmRoslyn()
    {
        const string source = """
            namespace TestApp.Business.Entities
            {
                [SpiderlyEntity]
                public class Warmup : BusinessObject<long>
                {
                    [DisplayName]
                    public string Name { get; set; }
                }
            }
            """;

        GeneratorTestHarness.Run<PaginatedResultGenerator>(source).GetRunResult();
    }
}
