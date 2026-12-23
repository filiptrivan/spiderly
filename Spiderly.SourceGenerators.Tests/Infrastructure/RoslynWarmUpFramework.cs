using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Spiderly.SourceGenerators.Net;
using Xunit.Abstractions;
using Xunit.Sdk;

[assembly: TestFramework("Spiderly.SourceGenerators.Tests.Infrastructure.RoslynWarmUpFramework", "Spiderly.SourceGenerators.Tests")]

namespace Spiderly.SourceGenerators.Tests.Infrastructure;

/// <summary>
/// xUnit's own framework, but it warms Roslyn once before the first test of the run starts.
/// <para>
/// The first Roslyn work of a process pays its JIT. A probe of 2026-12-23 measured this, with
/// one test run alone. The first bind took 0.9 s and the first generator run 1.2 s. After them, a generator
/// run took 0.1 to 0.2 s, also for a different generator. xUnit gave this cost to the first test of each
/// class that ran at the start. In the full suite, under load, the first row of
/// ApiService_UnreadableControllerRoute_GivesTodaysUrlAndAWarning took up to 6.7 s, and its sibling rows 0.2 s.
/// The warm-up pays this cost once, before any test, so each test's time is then its own cost.
/// <see cref="GeneratedSaveProbeCollection"/> does the same for the save probe's compile.
/// </para>
/// <para>
/// xUnit v2 has no assembly fixture. A test framework that runs code before its test assembly runner is the
/// usual replacement. A filtered run pays the warm-up too, about 2 s.
/// </para>
/// </summary>
public sealed class RoslynWarmUpFramework : XunitTestFramework
{
    public RoslynWarmUpFramework(IMessageSink messageSink)
        : base(messageSink)
    {
    }

    protected override ITestFrameworkExecutor CreateExecutor(AssemblyName assemblyName)
        => new Executor(assemblyName, SourceInformationProvider, DiagnosticMessageSink);

    private sealed class Executor : XunitTestFrameworkExecutor
    {
        public Executor(AssemblyName assemblyName, ISourceInformationProvider sourceInformationProvider, IMessageSink diagnosticMessageSink)
            : base(assemblyName, sourceInformationProvider, diagnosticMessageSink)
        {
        }

        protected override void RunTestCases(IEnumerable<IXunitTestCase> testCases, IMessageSink executionMessageSink, ITestFrameworkExecutionOptions executionOptions)
        {
            WarmUp();
            base.RunTestCases(testCases, executionMessageSink, executionOptions);
        }

        // Binds, runs a generator and emits, so each of the three pays its JIT here. A warm-up that fails
        // costs only time, so it does not stop the run: the diagnostic message says why.
        private void WarmUp()
        {
            const string source = """
                using Spiderly.Shared.Attributes;
                using Spiderly.Shared.Attributes.Entity;
                using Spiderly.Shared.BaseEntities;

                namespace WarmUp.Business.Entities
                {
                    [SpiderlyEntity]
                    public class Brand : BusinessObject<long>
                    {
                        [DisplayName]
                        public string Name { get; set; }
                    }
                }
                """;

            try
            {
                CSharpCompilation compilation = CSharpCompilation.Create(
                    assemblyName: "Spiderly.SourceGenerators.Tests.WarmUp",
                    syntaxTrees: [CSharpSyntaxTree.ParseText(source)],
                    references: TestMetadataReferences.All,
                    options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
                CSharpGeneratorDriver.Create(new EntitiesToDTOGenerator().AsSourceGenerator())
                    .RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);
                output.Emit(Stream.Null);
            }
            catch (Exception exception)
            {
                DiagnosticMessageSink.OnMessage(new DiagnosticMessage($"The Roslyn warm-up failed, so the first tests pay Roslyn's JIT: {exception}"));
            }
        }
    }
}
