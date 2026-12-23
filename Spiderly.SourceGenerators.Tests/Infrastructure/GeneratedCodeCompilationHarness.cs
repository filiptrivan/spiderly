using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Spiderly.Shared.Classes;
using Spiderly.Shared.Helpers;
using Spiderly.SourceGenerators.Net;
using Spiderly.SourceGenerators.Shared;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Spiderly.SourceGenerators.Tests.Infrastructure;

/// <summary>
/// Runs every .NET generator over one entity graph and COMPILES the combined output against the real
/// Spiderly assemblies (<see cref="CompileAllGenerators"/>), or runs a few generators over a runtime test's own
/// probe entity (<see cref="EmitAndLoadWith"/>). Separate from <see cref="GeneratorTestHarness"/> because that one only ever calls
/// <c>RunGenerators</c> — it inspects the generator's DIAGNOSTICS and its emitted TEXT, and never compiles the
/// result, so a type error in generated code is invisible to it. It also runs a single generator over an inline
/// source, where the cross-generator references generated code makes (a DTO type, a base service) cannot resolve.
/// <para>
/// That gap is why two CI failures — a <c>CS1061</c> and a <c>CS1503</c> — could only be found by the e2e job
/// building a real scaffolded app, minutes per cycle. This finds the same class of bug in seconds.
/// </para>
/// <para>
/// Entity sources come from two SSOTs and are never copied: the e2e fixture entities (embedded from
/// <c>tests/e2e-fixtures/backend/entities/</c>, so every entity added for the Playwright suite gains compile
/// coverage automatically) and the <c>spiderly init</c> template entities
/// (<see cref="NetAndAngularFilesGenerator.GetEntityFiles"/>, which carry the only <c>[Required]</c>
/// navigation and explicit non-nullable FK scalar anywhere). Fixture files win on a name collision, mirroring
/// what <c>setup.sh</c> does when it overlays them onto a generated app.
/// </para>
/// </summary>
internal static class GeneratedCodeCompilationHarness
{
    internal const string AppName = "TestApp";

    private const string AppNamePlaceholder = "__APP_NAME__";

    private const string FixtureResourcePrefix = "E2eFixtureEntities.";

    /// <summary>
    /// A consumer compiles with the .NET 10 SDK's compiler (C# 14). This project pins
    /// <c>Microsoft.CodeAnalysis.CSharp</c> to the oldest Roslyn the generators must support, whose DEFAULT
    /// language version is older than the code the generators emit — generated services use
    /// <c>nameof(instanceMember)</c>, a C# 12 feature. Parsing at the newest version this Roslyn understands
    /// keeps the harness measuring the generators instead of its own package pin.
    /// </summary>
    private static readonly CSharpParseOptions ParseOptions =
        CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

    /// <summary>
    /// Every generator that emits C#. The Angular generators emit TypeScript and cannot join a C#
    /// compilation, so they are out of scope here (and are covered by their own snapshot tests).
    /// Deliberately no exclusions: an excluded generator is an allowlist with extra steps. The rule is for the
    /// compile coverage; a runtime probe picks its generators (<see cref="EmitAndLoadWith"/>).
    /// </summary>
    private static readonly IReadOnlyList<IIncrementalGenerator> DotNetGenerators =
    [
        new EntitiesToDTOGenerator(),
        new MapperGenerator(),
        new ServicesGenerator(),
        new ControllerGenerator(),
        new FluentValidationGenerator(),
        new PermissionCodesGenerator(),
        new PaginatedResultGenerator(),
        new ExcelPropertiesGenerator(),
        new AuthorizationServicesGenerator(),
        new EntityValidationGenerator(),
    ];

    /// <summary>
    /// A scaffolded Business project sets <c>&lt;ImplicitUsings&gt;enable&lt;/ImplicitUsings&gt;</c> (see
    /// <c>GetBusinessCsProjData</c>), and generated code relies on it — no generated file emits
    /// <c>using System.Collections.Generic;</c> yet they all use <c>List&lt;T&gt;</c>. A synthetic compilation
    /// gets none of that for free, so without this the harness reports a wall of CS0246 on framework types
    /// and tells you nothing about the generators. This is the Microsoft.NET.Sdk set verbatim.
    /// </summary>
    internal const string ImplicitUsings = """
        global using global::System;
        global using global::System.Collections.Generic;
        global using global::System.IO;
        global using global::System.Linq;
        global using global::System.Net.Http;
        global using global::System.Threading;
        global using global::System.Threading.Tasks;
        """;

    /// <summary>
    /// The hand-written partials a scaffolded app supplies for the generators to extend. Only declarations,
    /// no logic — the shapes that carry semantics (entities) come from a real SSOT instead. If a generator
    /// ever needs more of the template than this, the harness goes red, which is the point.
    /// </summary>
    private static readonly string HandWrittenScaffolding = $$"""
        using Spiderly.Shared.Attributes;

        namespace {{AppName}}.Business.DataMappers
        {
            [SpiderlyDataMapper]
            public static partial class Mapper { }
        }

        namespace {{AppName}}.Business.Enums
        {
            [SpiderlyEnum]
            public static partial class PermissionCodes { }
        }
        """;

    /// <summary>
    /// Fixture entities keyed by file name, then template entities for any name the fixtures do not override.
    /// </summary>
    private static IReadOnlyList<string> EntitySources()
    {
        Dictionary<string, string> byFileName = new();

        foreach (SpiderlyFile file in NetAndAngularFilesGenerator.GetEntityFiles(AppName))
            byFileName[file.Name] = file.Data;

        Assembly assembly = typeof(GeneratedCodeCompilationHarness).Assembly;

        foreach (string resource in assembly.GetManifestResourceNames().Where(n => n.StartsWith(FixtureResourcePrefix)))
        {
            using Stream stream = assembly.GetManifestResourceStream(resource)!;
            using StreamReader reader = new(stream);

            // setup.sh's __APP_NAME__ step does this same substitution when it overlays the fixtures.
            byFileName[resource.Substring(FixtureResourcePrefix.Length)] = reader.ReadToEnd().Replace(AppNamePlaceholder, AppName);
        }

        return byFileName.OrderBy(x => x.Key).Select(x => x.Value).ToList();
    }

    /// <summary>
    /// The sources every compilation holds (implicit usings + scaffolding), parsed once per test run. Syntax
    /// trees are immutable and safely shared across compilations; the only per-call variation —
    /// <c>NullableContextOptions</c> — lives on the compilation, not the tree.
    /// </summary>
    private static readonly Lazy<ImmutableArray<SyntaxTree>> ScaffoldTrees = new(() =>
        Parse([ImplicitUsings, HandWrittenScaffolding]).ToImmutableArray());

    /// <summary>
    /// The fixture and template entities, parsed once per test run. Without this, every caller re-read the
    /// embedded resources and re-parsed ~18 sources (multiple callers per run).
    /// </summary>
    private static readonly Lazy<ImmutableArray<SyntaxTree>> EntityTrees = new(() =>
        Parse(EntitySources()).ToImmutableArray());

    private static IEnumerable<SyntaxTree> Parse(IEnumerable<string> sources) =>
        sources.Select(s => CSharpSyntaxTree.ParseText(s, ParseOptions));

    /// <summary>
    /// The scaffolding and the fixture/template entities, parsed once per test run. Without this, every
    /// caller re-read the embedded resources and re-parsed ~18 sources (multiple callers per run).
    /// </summary>
    private static readonly Lazy<ImmutableArray<SyntaxTree>> BaseTrees = new(() =>
        ScaffoldingTrees.Value
            .AddRange(EntitySources().Select(s => CSharpSyntaxTree.ParseText(s, ParseOptions))));

    /// <summary>
    /// Compiles all generator output plus the input sources in ONE compilation, the way a real build does
    /// (no generator sees another's output; the final compilation contains all of it).
    /// </summary>
    /// <param name="generatorDiagnostics">Diagnostics the GENERATORS reported — SPIDERLY### ids and any
    /// generator fault. These do NOT appear in the returned compilation's own diagnostics, so discarding them
    /// let a SPIDERLY028 on the type-zoo fixture pass this harness and fail CI's real build instead.</param>
    /// <param name="entities">False leaves out <see cref="EntitySources"/>, for a probe that brings its own
    /// entities. Measured 2026-12-23, two runs each of UniqueViolationRuntimeTests alone: leaving them out of
    /// the save probe took the run from 43 s and 30 s to 26 s and 20 s.</param>
    internal static Compilation CompileAllGenerators(
        out ImmutableArray<Diagnostic> generatorDiagnostics,
        IEnumerable<string>? extraSources = null,
        NullableContextOptions nullable = NullableContextOptions.Enable,
        bool entities = true)
    {
        IEnumerable<SyntaxTree> trees = ScaffoldTrees.Value
            .Concat(entities ? EntityTrees.Value : [])
            .Concat(Parse(extraSources ?? []));

        return RunGenerators(DotNetGenerators, trees, nullable, out generatorDiagnostics);
    }

    private static Compilation RunGenerators(
        IEnumerable<IIncrementalGenerator> generators,
        IEnumerable<SyntaxTree> trees,
        NullableContextOptions nullable,
        out ImmutableArray<Diagnostic> generatorDiagnostics)
    {
        CSharpCompilation compilation = CSharpCompilation.Create(
            assemblyName: $"{AppName}.Business",
            syntaxTrees: trees,
            references: TestMetadataReferences.All,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary).WithNullableContextOptions(nullable));

        // parseOptions must be passed explicitly: the driver parses GENERATED trees with its own options,
        // and mixing them with the inputs' language version throws "Inconsistent language versions".
        CSharpGeneratorDriver
            .Create(generators.Select(g => g.AsSourceGenerator()), parseOptions: ParseOptions)
            .RunGeneratorsAndUpdateCompilation(compilation, out Compilation withGenerated, out generatorDiagnostics);

        return withGenerated;
    }

    /// <summary>
    /// Compiles all generators with <paramref name="extraSources"/>, emits the result and loads it, for a test
    /// that RUNS generated code. A generator diagnostic of Warning or worse fails it, as
    /// <c>AssertCompilesClean</c> does, so a SPIDERLY### warning cannot pass a runtime test and fail the
    /// compilation one. The compilation references the same Spiderly.Shared, EF Core and FluentValidation files this test
    /// process has loaded, so the emitted assembly binds to them by identity, and their types are shared.
    /// A runtime probe brings its own entities, so the compilation leaves out <see cref="EntitySources"/>.
    /// </summary>
    internal static Assembly EmitAndLoad(params string[] extraSources)
    {
        Compilation compilation = CompileAllGenerators(out ImmutableArray<Diagnostic> generatorDiagnostics, extraSources, entities: false);
        ThrowOnGeneratorDiagnostics(generatorDiagnostics);
        return Assembly.Load(EmitOrThrow(compilation));
    }

    /// <summary>
    /// <see cref="EmitAndLoad"/> for a runtime test whose generated code needs only <paramref name="generators"/>.
    /// It skips the fixture graph, so it is cheaper: 7 s against 22 s for the email rule's test, run alone
    /// (measured 2026-12-23 on the Factory box, mostly Roslyn's cold start). The compile coverage of every
    /// generator over the full graph stays with <see cref="CompileAllGenerators"/>.
    /// </summary>
    internal static Assembly EmitAndLoadWith(IReadOnlyList<IIncrementalGenerator> generators, params string[] sources)
    {
        IEnumerable<SyntaxTree> trees = new[] { ImplicitUsings, HandWrittenScaffolding }.Concat(sources)
            .Select(s => CSharpSyntaxTree.ParseText(s, ParseOptions));

        Compilation compilation = RunGenerators(generators, trees, NullableContextOptions.Enable, out ImmutableArray<Diagnostic> generatorDiagnostics);
        ThrowOnGeneratorDiagnostics(generatorDiagnostics);
        return Assembly.Load(EmitOrThrow(compilation));
    }

    /// <summary>
    /// Throws when a generator reported a warning or worse. A harness that builds more than one project
    /// (a Business project, then a WebAPI one) calls it for each.
    /// </summary>
    internal static void ThrowOnGeneratorDiagnostics(ImmutableArray<Diagnostic> generatorDiagnostics)
    {
        string[] generatorFailures = generatorDiagnostics
            .Where(d => d.Severity >= DiagnosticSeverity.Warning)
            .Select(Describe)
            .Distinct()
            .ToArray();

        if (generatorFailures.Length > 0)
            throw new InvalidOperationException($"Generators reported {generatorFailures.Length} diagnostic(s):\n{string.Join("\n", generatorFailures)}");
    }

    /// <summary>
    /// Emits <paramref name="compilation"/> to an in-memory image, or throws with each compile error.
    /// </summary>
    internal static byte[] EmitOrThrow(Compilation compilation)
    {
        using MemoryStream peStream = new();
        var emitResult = compilation.Emit(peStream);

        if (!emitResult.Success)
        {
            string errors = string.Join("\n", emitResult.Diagnostics
                .Where(d => d.Severity == DiagnosticSeverity.Error)
                .Select(Describe)
                .Distinct());

            throw new InvalidOperationException($"Emit of {compilation.AssemblyName} failed:\n{errors}");
        }

        return peStream.ToArray();
    }

    /// <summary>
    /// Uniform diagnostic rendering for harness failures (<c>id file(line): message</c>) — one shape for
    /// every consumer of this harness, so failure output doesn't fork per test class.
    /// </summary>
    internal static string Describe(Diagnostic diagnostic)
    {
        FileLinePositionSpan span = diagnostic.Location.GetLineSpan();
        string file = string.IsNullOrEmpty(span.Path) ? "<generated>" : span.Path;

        return $"{diagnostic.Id} {file}{span.StartLinePosition}: {diagnostic.GetMessage()}";
    }

    /// <summary>
    /// Asserts that the generators reported nothing, that each generator this compilation can reach wrote its
    /// file, and that the generated code compiles with no error and no warning of its own.
    /// </summary>
    internal static void AssertCompilesClean(Compilation withGenerated, ImmutableArray<Diagnostic> generatorDiagnostics)
    {
        // The GENERATORS' own diagnostics (SPIDERLY### and generator faults) are reported by the driver and
        // never reach the compilation, so they must be asserted separately. Omitting them is how a
        // SPIDERLY028 against the type-zoo fixture passed here and failed CI's real build.
        string[] generatorErrors = generatorDiagnostics
            .Where(d => d.Severity >= DiagnosticSeverity.Warning)
            .Select(Describe)
            .Distinct()
            .ToArray();

        Assert.True(
            generatorErrors.Length == 0,
            $"Generators reported {generatorErrors.Length} diagnostic(s):\n{string.Join("\n", generatorErrors)}");

        // Generated trees carry a generator-derived FilePath; trees parsed from a string have none. Without
        // this check "zero errors" would also pass for a harness that silently generated NOTHING, which is
        // the placebo the negative control alone does not rule out (its error comes from an input tree).
        HashSet<SyntaxTree> generatedTrees = withGenerated.SyntaxTrees
            .Where(t => !string.IsNullOrEmpty(t.FilePath))
            .ToHashSet();

        Assert.NotEmpty(generatedTrees);

        foreach (string expected in ExpectedGeneratedFiles)
        {
            Assert.Contains(generatedTrees, t => t.FilePath.EndsWith(expected));
        }

        // ServicesGenerator writes one service per entity, so each input entity names a file it must write.
        foreach (string entity in InputEntityNames(withGenerated))
        {
            Assert.Contains(generatedTrees, t => Path.GetFileName(t.FilePath) == $"{entity}Service.generated.cs");
        }

        List<Diagnostic> diagnostics = withGenerated.GetDiagnostics()
            .Where(d => d.Severity >= DiagnosticSeverity.Warning)
            .ToList();

        string[] errors = diagnostics
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(Describe)
            .Distinct()
            .ToArray();

        Assert.True(errors.Length == 0, $"Generated code did not compile — {errors.Length} error(s):\n{string.Join("\n", errors)}");

        string[] generatedWarnings = diagnostics
            .Where(d => d.Severity == DiagnosticSeverity.Warning)
            .Where(d => d.Location.SourceTree is not null && generatedTrees.Contains(d.Location.SourceTree))
            .Select(Describe)
            .Distinct()
            .ToArray();

        Assert.True(
            generatedWarnings.Length == 0,
            $"Generated code raised {generatedWarnings.Length} warning(s):\n{string.Join("\n", generatedWarnings)}");
    }

    /// <summary>
    /// The class names that carry <c>[SpiderlyEntity]</c> in the input trees (those with no file path).
    /// </summary>
    private static IEnumerable<string> InputEntityNames(Compilation withGenerated) =>
        withGenerated.SyntaxTrees
            .Where(t => string.IsNullOrEmpty(t.FilePath))
            .SelectMany(t => t.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>())
            .Where(c => c.AttributeLists.SelectMany(l => l.Attributes).Any(a =>
                a.Name.ToString() is "SpiderlyEntity" || a.Name.ToString().EndsWith(".SpiderlyEntity")))
            .Select(c => c.Identifier.Text);

    /// <summary>
    /// One artifact per generator this compilation can reach, so a generator silently contributing nothing is
    /// a failure rather than just a smaller diagnostic count.
    /// <para>
    /// NOT here, and deliberately: <c>ControllerGenerator</c>. It returns early unless the calling project
    /// directory contains <c>.WebAPI</c>, and it reads entities/DTOs/services from REFERENCED assemblies
    /// rather than its own compilation. Controllers therefore belong to the multi-project axis —
    /// the axis a single compilation cannot reach, since it holds no referenced entities, and the one that
    /// produced a real CS1061 when two generators disagreed about a flag set only on current-project classes.
    /// <c>GeneratedSaveRuntimeHarness</c> builds that axis (a Business compilation, then a WebAPI one that
    /// references it), so a type error in a generated controller fails its tests.
    /// </para>
    /// </summary>
    private static readonly string[] ExpectedGeneratedFiles =
    [
        "DTOList.generated.cs",
        "Mapper.generated.cs",
        "EntityServiceDependencies.generated.cs",
        "EntityServiceRegistration.generated.cs",
        "ValidationRules.generated.cs",
        "PermissionCodes.generated.cs",
        "PaginatedResultGenerator.generated.cs",
        "ExcelPropertiesToExclude.generated.cs",
        "AuthorizationService.generated.cs",
    ];
}
