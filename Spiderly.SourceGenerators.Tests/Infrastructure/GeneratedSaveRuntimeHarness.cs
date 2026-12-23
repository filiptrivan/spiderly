using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Spiderly.SourceGenerators.Net;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace Spiderly.SourceGenerators.Tests.Infrastructure;

/// <summary>
/// EXECUTES a generated save, through its generated controller action, against a real EF provider (Sqlite in
/// memory). The text pins cannot show the order the steps run in, or that a dry run writes nothing; this can.
/// <para>
/// The probe is one parent with an ordered list of children: a <c>Shelf</c> and its <c>ShelfItem</c>s. Each
/// probe service overrides every hook of the save and writes its name to a log, so a test reads the order.
/// <c>OnBeforeShelfInsert</c> is the write: it runs inside the transaction, just before the row is added.
/// The wiring lives in the compiled source (<c>SaveProbe.RunAsync</c>), so the compiler checks it. The probe's
/// two projects are <see cref="SaveProbeBusinessSource"/> and <see cref="SaveProbeWebApiSource"/>.
/// </para>
/// <para>
/// It is the fixture of the <see cref="GeneratedSaveProbeCollection"/>: xUnit builds it once, before the first
/// test of the collection. The build counts in the suite's time, and not in the time of the test that xUnit runs
/// first: the build took 40 s, and each test takes under 1 s (measured 2026-12-23). Use this form, not a static
/// <c>Lazy</c>, for a harness whose build alone is over a test's time target.
/// </para>
/// <para>
/// The Business project keeps the app's entities. On 2026-12-23 no other test ran <c>ControllerGenerator</c>
/// over them (a grep for <c>ControllerGenerator</c> in this project), so this WebAPI build is the one check that
/// their generated controllers compile.
/// </para>
/// </summary>
public sealed class GeneratedSaveRuntimeHarness
{
    internal sealed record Outcome(
        int? ActionStatusCode,
        Exception? Thrown,
        IReadOnlyList<string> Log,
        int ShelfRows,
        int ShelfItemRows,
        int ShelfItemTagRows,
        int CommandsAfterFailure);

    /// <summary>
    /// What Microsoft.NET.Sdk.Web adds to a WebAPI project beside the plain SDK's set; generated controllers rely on it
    /// (<c>IFormFile</c>).
    /// </summary>
    private const string WebSdkImplicitUsings = """
        global using global::Microsoft.AspNetCore.Builder;
        global using global::Microsoft.AspNetCore.Hosting;
        global using global::Microsoft.AspNetCore.Http;
        global using global::Microsoft.AspNetCore.Routing;
        global using global::Microsoft.Extensions.Configuration;
        global using global::Microsoft.Extensions.DependencyInjection;
        global using global::Microsoft.Extensions.Hosting;
        global using global::Microsoft.Extensions.Logging;
        """;

    private readonly MethodInfo _run;

    public GeneratedSaveRuntimeHarness() =>
        _run = EmitAndLoad()
            .GetType($"{GeneratedCodeCompilationHarness.AppName}.WebAPI.SaveProbe.SaveProbe")!
            .GetMethod("RunAsync")!;

    /// <summary>
    /// Two compilations, as an app builds: the Business project (every generator), then the WebAPI project that
    /// references it, where ControllerGenerator emits the base controllers.
    /// </summary>
    private static Assembly EmitAndLoad()
    {
        Compilation business = GeneratedCodeCompilationHarness.CompileAllGenerators(
            out ImmutableArray<Diagnostic> businessDiagnostics,
            extraSources: [SaveProbeBusinessSource.Text]);
        GeneratedCodeCompilationHarness.ThrowOnGeneratorDiagnostics(businessDiagnostics);
        byte[] businessImage = GeneratedCodeCompilationHarness.EmitOrThrow(business);

        CSharpParseOptions parseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        CSharpCompilation webApi = CSharpCompilation.Create(
            assemblyName: $"{GeneratedCodeCompilationHarness.AppName}.WebAPI",
            syntaxTrees:
            [
                CSharpSyntaxTree.ParseText(GeneratedCodeCompilationHarness.ImplicitUsings, parseOptions),
                CSharpSyntaxTree.ParseText(WebSdkImplicitUsings, parseOptions),
                CSharpSyntaxTree.ParseText(SaveProbeWebApiSource.Text, parseOptions),
            ],
            references: TestMetadataReferences.All.Append(MetadataReference.CreateFromImage(businessImage)),
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary).WithNullableContextOptions(NullableContextOptions.Enable));

        // ControllerGenerator runs only in a project whose folder names .WebAPI.
        CSharpGeneratorDriver
            .Create(
                [new ControllerGenerator().AsSourceGenerator()],
                parseOptions: parseOptions,
                optionsProvider: new GeneratorTestHarness.GlobalOptionsProvider("build_property.projectdir", $"/app/{GeneratedCodeCompilationHarness.AppName}.WebAPI"))
            .RunGeneratorsAndUpdateCompilation(webApi, out Compilation webApiWithGenerated, out ImmutableArray<Diagnostic> webApiDiagnostics);
        GeneratedCodeCompilationHarness.ThrowOnGeneratorDiagnostics(webApiDiagnostics);
        byte[] webApiImage = GeneratedCodeCompilationHarness.EmitOrThrow(webApiWithGenerated);

        // The WebAPI assembly binds to the Business assembly by name; a byte-loaded assembly is not probed for.
        Assembly businessAssembly = Assembly.Load(businessImage);
        AppDomain.CurrentDomain.AssemblyResolve += (_, args) =>
            new AssemblyName(args.Name).Name == businessAssembly.GetName().Name ? businessAssembly : null;

        return Assembly.Load(webApiImage);
    }

    /// <summary>
    /// Saves (or dry-runs) a new Shelf named <paramref name="name"/> with one ordered item for each of
    /// <paramref name="itemCodes"/>, through the generated <c>SaveShelf</c> action. The first item gets one
    /// ordered tag for each of <paramref name="firstItemTags"/>. Before the save, a shelf is stored for each of
    /// <paramref name="storedShelfNames"/> and an item for each of <paramref name="storedItemCodes"/>. An item
    /// coded <paramref name="raceItemCode"/> is committed between the first item's Validate and the write.
    /// </summary>
    internal async Task<Outcome> RunAsync(
        string name,
        string[] itemCodes,
        bool dryRun,
        string[]? firstItemTags = null,
        string[]? storedShelfNames = null,
        string[]? storedItemCodes = null,
        string? raceItemCode = null)
    {
        dynamic outcome = await (dynamic)_run.Invoke(
            null,
            [name, itemCodes, firstItemTags ?? [], dryRun, storedShelfNames ?? [], storedItemCodes ?? [], raceItemCode])!;

        return new Outcome(
            (int?)outcome.ActionStatusCode,
            (Exception?)outcome.Thrown,
            ((List<string>)outcome.Log).ToList(),
            (int)outcome.ShelfRows,
            (int)outcome.ShelfItemRows,
            (int)outcome.ShelfItemTagRows,
            (int)outcome.CommandsAfterFailure);
    }
}

/// <summary>
/// The test classes that run the save probe. They share one <see cref="GeneratedSaveRuntimeHarness"/>.
/// </summary>
[CollectionDefinition(Collection)]
public sealed class GeneratedSaveProbeCollection : ICollectionFixture<GeneratedSaveRuntimeHarness>
{
    public const string Collection = "Generated save probe";
}
