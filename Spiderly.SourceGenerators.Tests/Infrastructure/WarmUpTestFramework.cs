using Microsoft.CodeAnalysis;
using Spiderly.SourceGenerators.Tests.Generators;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Xunit.Abstractions;
using Xunit.Sdk;

[assembly: TestFramework("Spiderly.SourceGenerators.Tests.Infrastructure.WarmUpTestFramework", "Spiderly.SourceGenerators.Tests")]

namespace Spiderly.SourceGenerators.Tests.Infrastructure;

/// <summary>
/// Pays the test run's cold start once, before the first test: <see cref="TestMetadataReferences.All"/>, and the
/// JIT of Roslyn and of each generator. xUnit starts one class per core at once, and each first test waited on
/// that cold start. Measured 2026-12-23 in the Merge queue's Stored readings of spiderly: 14 to 22 tests took
/// 4 to 7 s each in every run, the first test of each class that started first, each of them under 1 s in a
/// warm run. xUnit charges the time of <see cref="WarmUpAssemblyRunner.AfterTestAssemblyStartingAsync"/> to no
/// test.
/// <para>
/// xUnit 2 has no assembly fixture, so the warm-up is the assembly runner's own step. A collection fixture
/// (<see cref="GeneratedSaveProbeCollection"/>) would run its classes one after the other. The save probe keeps
/// its own fixture: its compile took 14 s, which a filtered run of any other test would then pay.
/// </para>
/// <para>
/// A generator's fault stays in its run result, as in a test (<see cref="GeneratorTestHarness"/>), so the warm-up
/// fails only when the harness itself fails, and then every test would fail too.
/// </para>
/// </summary>
public sealed class WarmUpTestFramework : XunitTestFramework
{
    public WarmUpTestFramework(IMessageSink messageSink) : base(messageSink) { }

    protected override ITestFrameworkExecutor CreateExecutor(AssemblyName assemblyName)
        => new Executor(assemblyName, SourceInformationProvider, DiagnosticMessageSink);

    private sealed class Executor : XunitTestFrameworkExecutor
    {
        public Executor(AssemblyName assemblyName, ISourceInformationProvider sourceInformationProvider, IMessageSink diagnosticMessageSink)
            : base(assemblyName, sourceInformationProvider, diagnosticMessageSink) { }

        protected override async void RunTestCases(IEnumerable<IXunitTestCase> testCases, IMessageSink executionMessageSink, ITestFrameworkExecutionOptions executionOptions)
        {
            using var runner = new WarmUpAssemblyRunner(TestAssembly, testCases, DiagnosticMessageSink, executionMessageSink, executionOptions);
            await runner.RunAsync();
        }
    }

    private sealed class WarmUpAssemblyRunner : XunitTestAssemblyRunner
    {
        public WarmUpAssemblyRunner(ITestAssembly testAssembly, IEnumerable<IXunitTestCase> testCases, IMessageSink diagnosticMessageSink, IMessageSink executionMessageSink, ITestFrameworkExecutionOptions executionOptions)
            : base(testAssembly, testCases, diagnosticMessageSink, executionMessageSink, executionOptions) { }

        protected override async Task AfterTestAssemblyStartingAsync()
        {
            await base.AfterTestAssemblyStartingAsync();
            // Any small app with a many-to-one navigation: only the JIT of the code it reaches matters here.
            Parallel.ForEach(Generators, generatorType => GeneratorTestHarness.Run(generatorType, MapperGeneratorTests.M2OSource));
        }
    }

    /// <summary>Every generator of Spiderly.SourceGenerators, found by reflection, so a new one is warmed with no change here.</summary>
    private static IEnumerable<Type> Generators => typeof(Net.MapperGenerator).Assembly.GetTypes()
        .Where(type => !type.IsAbstract && typeof(IIncrementalGenerator).IsAssignableFrom(type) && type.GetConstructor(Type.EmptyTypes) != null);
}
