using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Spiderly.SourceGenerators.Net;
using System.Diagnostics.CodeAnalysis;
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
/// The wiring lives in the compiled source (<c>SaveProbe.RunAsync</c>), so the compiler checks it.
/// </para>
/// </summary>
internal static class GeneratedSaveRuntimeHarness
{
    internal sealed record Outcome(
        int? ActionStatusCode,
        Exception? Thrown,
        IReadOnlyList<string> Log,
        int ShelfRows,
        int ShelfItemRows);

    private const string BusinessProbeSource = $$"""
        using Microsoft.EntityFrameworkCore;
        using Spiderly.Shared.Attributes.Entity;
        using Spiderly.Shared.Attributes.Entity.UI;
        using Spiderly.Shared.BaseEntities;
        using Spiderly.Shared.Exceptions;
        using Spiderly.Shared.Interfaces;
        using System.ComponentModel.DataAnnotations;
        using {{GeneratedCodeCompilationHarness.AppName}}.Business.DTO;
        using {{GeneratedCodeCompilationHarness.AppName}}.Business.Entities;
        using {{GeneratedCodeCompilationHarness.AppName}}.Business.Services;

        namespace {{GeneratedCodeCompilationHarness.AppName}}.Business.Entities
        {
            [SpiderlyEntity]
            [DoNotAuthorize]
            public class Shelf : BusinessObject<long>
            {
                [DisplayName]
                [Required]
                [StringLength(5, MinimumLength = 1)]
                public string Name { get; set; } = null!;

                [UIOrderedOneToMany]
                public virtual List<ShelfItem> Items { get; } = new();
            }

            [SpiderlyEntity]
            [DoNotAuthorize]
            public class ShelfItem : BusinessObject<long>
            {
                [UIDoNotGenerate]
                [Required]
                public int OrderNumber { get; set; }

                [DisplayName]
                [Required]
                [StringLength(5, MinimumLength = 1)]
                public string Code { get; set; } = null!;

                public long ShelfId { get; set; }
                [Required]
                [CascadeDelete]
                [WithMany(nameof(Shelf.Items))]
                public virtual Shelf Shelf { get; set; } = null!;
            }
        }

        namespace {{GeneratedCodeCompilationHarness.AppName}}.Business.SaveProbe
        {
            public class ShelfProbeService : ShelfServiceGenerated
            {
                private readonly List<string> _log;

                public ShelfProbeService(EntityServiceDependencies deps, List<string> log) : base(deps) => _log = log;

                // Trims, so a padded name passes the generated [StringLength(5)] only when Normalize ran first.
                protected override void NormalizeShelf(ShelfSaveBodyDTO saveBodyDTO)
                {
                    _log.Add("NormalizeShelf");
                    if (saveBodyDTO.ShelfDTO?.Name != null)
                        saveBodyDTO.ShelfDTO.Name = saveBodyDTO.ShelfDTO.Name.Trim();
                }

                protected override Task<FieldErrors> ValidateShelfAsync(ShelfSaveBodyDTO saveBodyDTO)
                {
                    _log.Add("ValidateShelfAsync");
                    FieldErrors fieldErrors = new();
                    if (saveBodyDTO.ShelfDTO.Name == "Taken")
                        fieldErrors.Add(JsonPointer.Child(JsonPointer.Child("", nameof(ShelfSaveBodyDTO.ShelfDTO)), nameof(ShelfDTO.Name)), "Another shelf holds this name.");
                    return Task.FromResult(fieldErrors);
                }

                protected override Task OnBeforeSaveShelfAndReturnMainUIFormDTO(ShelfSaveBodyDTO saveBodyDTO)
                {
                    _log.Add("OnBeforeSaveShelfAndReturnMainUIFormDTO");
                    return Task.CompletedTask;
                }

                protected override Task OnBeforeShelfIsMapped(ShelfDTO shelfDTO)
                {
                    _log.Add("OnBeforeShelfIsMapped");
                    return Task.CompletedTask;
                }

                protected override Task OnBeforeShelfInsert(Shelf shelf, ShelfDTO shelfDTO)
                {
                    _log.Add("OnBeforeShelfInsert");
                    return Task.CompletedTask;
                }

                protected override Task OnAfterSaveShelfAndReturnMainUIFormDTO(ShelfSaveBodyDTO saveBodyDTO, ShelfMainUIFormDTO mainUIFormDTO)
                {
                    _log.Add("OnAfterSaveShelfAndReturnMainUIFormDTO");
                    return Task.CompletedTask;
                }
            }

            public class ShelfItemProbeService : ShelfItemServiceGenerated
            {
                private readonly List<string> _log;

                public ShelfItemProbeService(EntityServiceDependencies deps, List<string> log) : base(deps) => _log = log;

                protected override void NormalizeShelfItem(ShelfItemSaveBodyDTO saveBodyDTO)
                {
                    _log.Add("NormalizeShelfItem");
                    if (saveBodyDTO.ShelfItemDTO?.Code != null)
                        saveBodyDTO.ShelfItemDTO.Code = saveBodyDTO.ShelfItemDTO.Code.ToUpperInvariant();
                }

                protected override Task<FieldErrors> ValidateShelfItemAsync(ShelfItemSaveBodyDTO saveBodyDTO)
                {
                    _log.Add("ValidateShelfItemAsync");
                    FieldErrors fieldErrors = new();
                    // Upper case here proves the item was normalized before its Validate ran.
                    if (saveBodyDTO.ShelfItemDTO.Code == "TAKEN")
                        fieldErrors.Add(JsonPointer.Child(JsonPointer.Child("", nameof(ShelfItemSaveBodyDTO.ShelfItemDTO)), nameof(ShelfItemDTO.Code)), "Another item holds this code.");
                    return Task.FromResult(fieldErrors);
                }

                protected override Task OnBeforeSaveShelfItemAndReturnMainUIFormDTO(ShelfItemSaveBodyDTO saveBodyDTO)
                {
                    _log.Add("OnBeforeSaveShelfItemAndReturnMainUIFormDTO");
                    return Task.CompletedTask;
                }

                protected override Task OnAfterSaveShelfItemAndReturnMainUIFormDTO(ShelfItemSaveBodyDTO saveBodyDTO, ShelfItemMainUIFormDTO mainUIFormDTO)
                {
                    _log.Add("OnAfterSaveShelfItemAndReturnMainUIFormDTO");
                    return Task.CompletedTask;
                }
            }

            public sealed class ProbeDbContext : DbContext, IApplicationDbContext
            {
                public ProbeDbContext(DbContextOptions<ProbeDbContext> options) : base(options) { }

                public DbSet<TEntity> DbSet<TEntity>() where TEntity : class => Set<TEntity>();

                protected override void OnModelCreating(ModelBuilder modelBuilder)
                {
                    modelBuilder.Entity<Shelf>();
                    modelBuilder.Entity<ShelfItem>();
                }
            }
        }
        """;

    /// <summary>
    /// The WebAPI project: its controller, and the runner that wires the probe and calls the generated action.
    /// </summary>
    private const string WebApiProbeSource = $$"""
        using Microsoft.AspNetCore.Mvc;
        using Microsoft.AspNetCore.Mvc.Infrastructure;
        using Microsoft.Data.Sqlite;
        using Microsoft.EntityFrameworkCore;
        using Microsoft.Extensions.DependencyInjection;
        using Microsoft.Extensions.Localization;
        using Microsoft.Extensions.Options;
        using Spiderly.Shared;
        using Spiderly.Shared.Attributes;
        using Spiderly.Shared.Interfaces;
        using Spiderly.Shared.Localization;
        using {{GeneratedCodeCompilationHarness.AppName}}.Business.DTO;
        using {{GeneratedCodeCompilationHarness.AppName}}.Business.Entities;
        using {{GeneratedCodeCompilationHarness.AppName}}.Business.SaveProbe;
        using {{GeneratedCodeCompilationHarness.AppName}}.Business.Services;
        using {{GeneratedCodeCompilationHarness.AppName}}.WebAPI.Controllers;

        namespace {{GeneratedCodeCompilationHarness.AppName}}.WebAPI.Controllers
        {
            [SpiderlyController]
            public class ShelfController : ShelfBaseController
            {
                public ShelfController(IApplicationDbContext context, IServiceProvider serviceProvider, IStringLocalizer localizer)
                    : base(context, serviceProvider, localizer) { }
            }
        }

        namespace {{GeneratedCodeCompilationHarness.AppName}}.WebAPI.SaveProbe
        {
            public sealed record ProbeOutcome(int? ActionStatusCode, Exception? Thrown, List<string> Log, int ShelfRows, int ShelfItemRows);

            public static class SaveProbe
            {
                /// <summary>
                /// Sends a new Shelf named <paramref name="name"/>, with one ordered item for each code, to the
                /// generated SaveShelf action, then counts the rows in a fresh context.
                /// </summary>
                public static async Task<ProbeOutcome> RunAsync(string name, string[] itemCodes, bool dryRun)
                {
                    using SqliteConnection connection = new("DataSource=:memory:");
                    connection.Open();

                    DbContextOptions<ProbeDbContext> options = new DbContextOptionsBuilder<ProbeDbContext>().UseSqlite(connection).Options;
                    using ProbeDbContext context = new(options);
                    context.Database.EnsureCreated();

                    List<string> log = new();
                    ServiceCollection services = new();
                    services.AddSingleton(log);
                    services.AddSingleton<IStringLocalizer, PassthroughStringLocalizer>();
                    // Excel and authorization are not reached: both probe entities are [DoNotAuthorize].
                    services.AddSingleton(sp => new EntityServiceDependencies(
                        context, null!, null!, sp.GetRequiredService<IStringLocalizer>(), sp, Options.Create(new ExcelOptions())));
                    services.AddSingleton<ShelfServiceGenerated, ShelfProbeService>();
                    services.AddSingleton<ShelfItemServiceGenerated, ShelfItemProbeService>();
                    using ServiceProvider provider = services.BuildServiceProvider();

                    ShelfSaveBodyDTO body = new()
                    {
                        ShelfDTO = new ShelfDTO { Name = name },
                        OrderedItemsSaveBodyDTO = itemCodes
                            .Select(code => new ShelfItemSaveBodyDTO { ShelfItemDTO = new ShelfItemDTO { Code = code } })
                            .ToList(),
                    };

                    ShelfController controller = new(context, provider, new PassthroughStringLocalizer());

                    int? actionStatusCode = null;
                    Exception? thrown = null;
                    try
                    {
                        ActionResult<ShelfMainUIFormDTO> result = await controller.SaveShelf(body, dryRun);
                        actionStatusCode = result.Result is IStatusCodeActionResult statusResult ? statusResult.StatusCode : 200;
                    }
                    catch (Exception ex)
                    {
                        thrown = ex;
                    }

                    using ProbeDbContext freshContext = new(options);
                    return new ProbeOutcome(actionStatusCode, thrown, log, freshContext.Set<Shelf>().Count(), freshContext.Set<ShelfItem>().Count());
                }
            }
        }
        """;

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

    private static readonly Lazy<Assembly> Emitted = new(EmitAndLoad);

    /// <summary>
    /// Two compilations, as an app builds: the Business project (every generator), then the WebAPI project that
    /// references it, where ControllerGenerator emits the base controllers.
    /// </summary>
    private static Assembly EmitAndLoad()
    {
        Compilation business = GeneratedCodeCompilationHarness.CompileAllGenerators(
            out ImmutableArray<Diagnostic> businessDiagnostics,
            extraSources: [BusinessProbeSource]);
        ThrowOnGeneratorDiagnostics(businessDiagnostics);
        byte[] businessImage = Emit(business);

        CSharpParseOptions parseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        CSharpCompilation webApi = CSharpCompilation.Create(
            assemblyName: $"{GeneratedCodeCompilationHarness.AppName}.WebAPI",
            syntaxTrees:
            [
                CSharpSyntaxTree.ParseText(GeneratedCodeCompilationHarness.ImplicitUsings, parseOptions),
                CSharpSyntaxTree.ParseText(WebSdkImplicitUsings, parseOptions),
                CSharpSyntaxTree.ParseText(WebApiProbeSource, parseOptions),
            ],
            references: TestMetadataReferences.All.Append(MetadataReference.CreateFromImage(businessImage)),
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary).WithNullableContextOptions(NullableContextOptions.Enable));

        // ControllerGenerator runs only in a project whose folder names .WebAPI.
        CSharpGeneratorDriver
            .Create(
                [new ControllerGenerator().AsSourceGenerator()],
                parseOptions: parseOptions,
                optionsProvider: new ProjectDirOptionsProvider($"/app/{GeneratedCodeCompilationHarness.AppName}.WebAPI"))
            .RunGeneratorsAndUpdateCompilation(webApi, out Compilation webApiWithGenerated, out ImmutableArray<Diagnostic> webApiDiagnostics);
        ThrowOnGeneratorDiagnostics(webApiDiagnostics);
        byte[] webApiImage = Emit(webApiWithGenerated);

        // The WebAPI assembly binds to the Business assembly by name; a byte-loaded assembly is not probed for.
        Assembly businessAssembly = Assembly.Load(businessImage);
        AppDomain.CurrentDomain.AssemblyResolve += (_, args) =>
            new AssemblyName(args.Name).Name == businessAssembly.GetName().Name ? businessAssembly : null;

        return Assembly.Load(webApiImage);
    }

    private static void ThrowOnGeneratorDiagnostics(ImmutableArray<Diagnostic> generatorDiagnostics)
    {
        // Warning+ threshold and Describe formatting match AssertCompilesClean's no-allowlist rule.
        string[] generatorFailures = generatorDiagnostics
            .Where(d => d.Severity >= DiagnosticSeverity.Warning)
            .Select(GeneratedCodeCompilationHarness.Describe)
            .Distinct()
            .ToArray();

        if (generatorFailures.Length > 0)
            throw new InvalidOperationException($"Generators reported {generatorFailures.Length} diagnostic(s):\n{string.Join("\n", generatorFailures)}");
    }

    private static byte[] Emit(Compilation compilation)
    {
        using MemoryStream peStream = new();
        var emitResult = compilation.Emit(peStream);

        if (!emitResult.Success)
        {
            string errors = string.Join("\n", emitResult.Diagnostics
                .Where(d => d.Severity == DiagnosticSeverity.Error)
                .Select(GeneratedCodeCompilationHarness.Describe)
                .Distinct());

            throw new InvalidOperationException($"Emit of {compilation.AssemblyName} failed:\n{errors}");
        }

        return peStream.ToArray();
    }

    /// <summary>
    /// Saves (or dry-runs) a new Shelf named <paramref name="name"/> with one ordered item for each of
    /// <paramref name="itemCodes"/>, through the generated <c>SaveShelf</c> action.
    /// </summary>
    internal static async Task<Outcome> RunAsync(string name, string[] itemCodes, bool dryRun)
    {
        MethodInfo run = Emitted.Value
            .GetType($"{GeneratedCodeCompilationHarness.AppName}.WebAPI.SaveProbe.SaveProbe")!
            .GetMethod("RunAsync")!;

        dynamic outcome = await (dynamic)run.Invoke(null, [name, itemCodes, dryRun])!;

        return new Outcome(
            (int?)outcome.ActionStatusCode,
            (Exception?)outcome.Thrown,
            ((List<string>)outcome.Log).ToList(),
            (int)outcome.ShelfRows,
            (int)outcome.ShelfItemRows);
    }

    private sealed class ProjectDirOptionsProvider(string projectDir) : AnalyzerConfigOptionsProvider
    {
        private readonly AnalyzerConfigOptions _globalOptions = new ProjectDirOptions(projectDir);

        public override AnalyzerConfigOptions GlobalOptions => _globalOptions;

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => new ProjectDirOptions(null);

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => new ProjectDirOptions(null);
    }

    private sealed class ProjectDirOptions(string? projectDir) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value)
        {
            value = key == "build_property.projectdir" ? projectDir : null;
            return value != null;
        }
    }
}
