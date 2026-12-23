using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Xunit.Abstractions;
using Xunit.Sdk;

[assembly: TestFramework("Spiderly.SourceGenerators.Tests.Infrastructure.WarmStartTestFramework", "Spiderly.SourceGenerators.Tests")]

namespace Spiderly.SourceGenerators.Tests.Infrastructure;

/// <summary>
/// Pays the test run's cold start once, before the first test: <see cref="TestMetadataReferences.All"/>, and the
/// JIT of Roslyn and of each generator. xUnit starts one class per core at once, and each first test waited on
/// that cold start. Measured 2026-12-23 in the Merge queue's Stored readings of spiderly: 14 to 22 tests took
/// 4 to 7 s each in every run, the first test of each class that started first, each of them under 1 s in a
/// warm run. xUnit charges the time of <see cref="AfterTestAssemblyStartingAsync"/> to
/// no test.
/// <para>
/// xUnit 2 has no assembly fixture, so the warm-up is the assembly runner's own step. A collection fixture
/// (<see cref="GeneratedSaveProbeCollection"/>) would run its classes one after the other.
/// </para>
/// </summary>
public sealed class WarmStartTestFramework : XunitTestFramework
{
    public WarmStartTestFramework(IMessageSink messageSink) : base(messageSink) { }

    protected override ITestFrameworkExecutor CreateExecutor(AssemblyName assemblyName)
        => new Executor(assemblyName, SourceInformationProvider, DiagnosticMessageSink);

    private sealed class Executor : XunitTestFrameworkExecutor
    {
        public Executor(AssemblyName assemblyName, ISourceInformationProvider sourceInformationProvider, IMessageSink diagnosticMessageSink)
            : base(assemblyName, sourceInformationProvider, diagnosticMessageSink) { }

        protected override async void RunTestCases(IEnumerable<IXunitTestCase> testCases, IMessageSink executionMessageSink, ITestFrameworkExecutionOptions executionOptions)
        {
            using var runner = new WarmStartAssemblyRunner(TestAssembly, testCases, DiagnosticMessageSink, executionMessageSink, executionOptions);
            await runner.RunAsync();
        }
    }

    private sealed class WarmStartAssemblyRunner : XunitTestAssemblyRunner
    {
        public WarmStartAssemblyRunner(ITestAssembly testAssembly, IEnumerable<IXunitTestCase> testCases, IMessageSink diagnosticMessageSink, IMessageSink executionMessageSink, ITestFrameworkExecutionOptions executionOptions)
            : base(testAssembly, testCases, diagnosticMessageSink, executionMessageSink, executionOptions) { }

        protected override async Task AfterTestAssemblyStartingAsync()
        {
            await base.AfterTestAssemblyStartingAsync();
            // A fault here fails no test: the tests themselves meet it again and report it.
            try
            {
                Parallel.ForEach(Generators, generatorType => GeneratorTestHarness.Run(generatorType, WarmUpSource));
            }
            catch (System.Exception exception)
            {
                DiagnosticMessageSink.OnMessage(new DiagnosticMessage($"The warm-up of the generator tests failed: {exception}"));
            }
        }
    }

    /// <summary>Every generator of Spiderly.SourceGenerators, found by reflection, so a new one is warmed with no change here.</summary>
    private static IEnumerable<System.Type> Generators => typeof(Net.MapperGenerator).Assembly.GetTypes()
        .Where(type => !type.IsAbstract && typeof(IIncrementalGenerator).IsAssignableFrom(type) && type.GetConstructor(System.Type.EmptyTypes) != null);

    /// <summary>Any small app with a many-to-one navigation: only the JIT of the code it reaches matters here.</summary>
    private const string WarmUpSource = """
        using System.Collections.Generic;

        namespace TestApp.Business.Entities
        {
            [SpiderlyEntity]
            public class Category : BusinessObject<long>
            {
                [DisplayName]
                public string Name { get; set; }

                public virtual List<Product> Products { get; } = new();
            }

            [SpiderlyEntity]
            public class Product : BusinessObject<long>
            {
                [DisplayName]
                public string Title { get; set; }

                [WithMany(nameof(Category.Products))]
                public virtual Category Category { get; set; }
            }
        }

        namespace TestApp.Business.DataMappers
        {
            [SpiderlyDataMapper]
            public partial class Mapper { }
        }
        """;
}
