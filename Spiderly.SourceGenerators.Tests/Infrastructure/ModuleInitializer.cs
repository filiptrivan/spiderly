using Spiderly.SourceGenerators.Net;
using System.Runtime.CompilerServices;
using VerifyTests;

namespace Spiderly.SourceGenerators.Tests.Infrastructure;

public static class ModuleInitializer
{
    /// <summary>
    /// The smallest entity that the warm-up runs <see cref="ServicesGenerator"/> over.
    /// </summary>
    private const string WarmUpSource = """
        namespace WarmUp.Business.Entities
        {
            [SpiderlyEntity]
            public class WarmUpEntity : BusinessObject<long>
            {
                [DisplayName]
                public string Name { get; set; }
            }
        }
        """;

    [ModuleInitializer]
    public static void Initialize()
    {
        VerifySourceGenerators.Initialize();
        WarmUpGeneratorRun();
    }

    /// <summary>
    /// Pays the one-time cost of the first generator run before any test starts.
    /// <para>
    /// Measured 2026-12-23, 3 runs, run alone: the first run of a generator took 1.9 to
    /// 2.0 s (Roslyn and the generator are JIT-compiled), and the second 0.17 s. xUnit charged that cost to the
    /// first test of each class that started with the run. In the full suite those classes wait for it in parallel,
    /// so about 20 of them showed a first test of 4 to 7 s, and their other tests under 1 s.
    /// </para>
    /// <para>
    /// xUnit charges a module initializer's time to no test. The full suite pays the cost once, as before. A filtered
    /// run that uses no generator now pays it too. <see cref="GeneratedSaveProbeCollection"/> warms the save probe in
    /// a collection fixture in its place: the probe is async, and only two classes use it.
    /// </para>
    /// </summary>
    private static void WarmUpGeneratorRun() => GeneratorTestHarness.Run<ServicesGenerator>(WarmUpSource);
}
