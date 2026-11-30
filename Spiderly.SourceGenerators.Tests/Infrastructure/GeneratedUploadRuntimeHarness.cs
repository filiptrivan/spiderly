using Microsoft.AspNetCore.Http;
using Microsoft.CodeAnalysis;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Spiderly.Shared;
using Spiderly.Shared.Interfaces;
using Spiderly.Shared.Services;
using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace Spiderly.SourceGenerators.Tests.Infrastructure;

/// <summary>
/// Runs a generated upload (<c>Upload{Property}For{Entity}</c>) of one test entity, with a real
/// <see cref="DiskStorageService"/> in a temp folder and a Sqlite database, so a test reads what the
/// upload stored: the files under the storage root and the entity's rows. The compilation is the one
/// <see cref="GeneratedCodeCompilationHarness.CompileAllGenerators"/> builds, with the test entity
/// appended, as <see cref="GeneratedBuildRuntimeHarness"/> does.
/// </summary>
internal static class GeneratedUploadRuntimeHarness
{
    private const string EntityName = "UploadProbe";

    /// <summary>The test entity's file property accepts PNG only, up to this many bytes.</summary>
    internal const int MaxFileSize = 1_000;

    private static readonly string EntitySource = $$"""
        using Spiderly.Shared.Attributes.Entity;
        using Spiderly.Shared.BaseEntities;
        using System.ComponentModel.DataAnnotations;

        namespace {{GeneratedCodeCompilationHarness.AppName}}.Business.Entities
        {
            [SpiderlyEntity]
            public class {{EntityName}} : BusinessObject<long>
            {
                [DisplayName]
                [Required]
                [StringLength(100, MinimumLength = 1)]
                public string Title { get; set; } = null!;

                [DiskStorage]
                [AcceptedFileTypes("image/png")]
                [MaxFileSize({{MaxFileSize}})]
                [StringLength(1000)]
                public string? DocumentUrl { get; set; }
            }
        }
        """;

    /// <summary>What one upload left behind: its answer, the files in storage and the entity's rows.</summary>
    internal sealed record UploadOutcome(string Answer, string[] StoredFiles, int Rows);

    private static readonly Lazy<Assembly> Emitted = new(EmitAndLoad);

    private static Assembly EmitAndLoad()
    {
        Compilation compilation = GeneratedCodeCompilationHarness.CompileAllGenerators(
            out ImmutableArray<Diagnostic> generatorDiagnostics,
            extraSources: [EntitySource]);

        string[] generatorFailures = generatorDiagnostics
            .Where(d => d.Severity >= DiagnosticSeverity.Warning)
            .Select(GeneratedCodeCompilationHarness.Describe)
            .Distinct()
            .ToArray();

        if (generatorFailures.Length > 0)
            throw new InvalidOperationException($"Generators reported {generatorFailures.Length} diagnostic(s):\n{string.Join("\n", generatorFailures)}");

        using MemoryStream peStream = new();
        var emitResult = compilation.Emit(peStream);

        if (!emitResult.Success)
        {
            string errors = string.Join("\n", emitResult.Diagnostics
                .Where(d => d.Severity == DiagnosticSeverity.Error)
                .Select(GeneratedCodeCompilationHarness.Describe)
                .Distinct());

            throw new InvalidOperationException($"Emit failed:\n{errors}");
        }

        return Assembly.Load(peStream.ToArray());
    }

    private static Type EmittedType(string fullName) =>
        Emitted.Value.GetType($"{GeneratedCodeCompilationHarness.AppName}.{fullName}")
            ?? throw new InvalidOperationException($"{fullName} not found in the emitted assembly.");

    /// <summary>
    /// Posts <paramref name="content"/> as <paramref name="contentType"/> to the generated
    /// <c>UploadDocumentUrlForUploadProbe</c>, under id 0 (a new row's upload), with authorization off.
    /// <paramref name="dryRun"/> null calls the upload as a caller from before the dry run did, with no
    /// such argument. A refusal surfaces as the exception the upload throws.
    /// </summary>
    internal static async Task<UploadOutcome> UploadAsync(byte[] content, string contentType, bool? dryRun)
    {
        string storageRoot = Path.Combine(Path.GetTempPath(), $"spiderly-upload-{Guid.NewGuid():N}");

        using SqliteConnection connection = new("DataSource=:memory:");
        connection.Open();

        using ProbeDbContext context = new(new DbContextOptionsBuilder<ProbeDbContext>().UseSqlite(connection).Options);
        context.Database.EnsureCreated();

        ServiceCollection services = new();
        services.AddSingleton(new DiskStorageService(storageRoot, NullLogger<DiskStorageService>.Instance));
        using ServiceProvider serviceProvider = services.BuildServiceProvider();

        try
        {
            object deps = Activator.CreateInstance(
                EmittedType("Business.Services.EntityServiceDependencies"),
                context, null, null, null, serviceProvider, Options.Create(new ExcelOptions()))!;
            object service = Activator.CreateInstance(EmittedType($"Business.Services.{EntityName}ServiceGenerated"), deps)!;

            using MemoryStream body = new(content);
            IFormFile file = new FormFile(body, 0, content.Length, "file", "0-scan.png")
            {
                Headers = new HeaderDictionary(),
                ContentType = contentType,
            };

            MethodInfo upload = service.GetType().GetMethod($"UploadDocumentUrlFor{EntityName}")!;
            object?[] arguments = dryRun is bool value
                ? [file, false, false, value]
                : [file, false, false, Type.Missing];

            string answer;
            try
            {
                answer = await (Task<string>)upload.Invoke(service, BindingFlags.OptionalParamBinding, null, arguments, null)!;
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                throw ex.InnerException;
            }

            string[] storedFiles = Directory.GetFiles(storageRoot, "*", SearchOption.AllDirectories);
            int rows = await context.RowsOf(EmittedType($"Business.Entities.{EntityName}")).CountAsync();

            return new UploadOutcome(answer, storedFiles, rows);
        }
        finally
        {
            if (Directory.Exists(storageRoot))
                Directory.Delete(storageRoot, recursive: true);
        }
    }

    private sealed class ProbeDbContext : DbContext, IApplicationDbContext
    {
        public ProbeDbContext(DbContextOptions<ProbeDbContext> options) : base(options) { }

        public DbSet<TEntity> DbSet<TEntity>() where TEntity : class => Set<TEntity>();

        /// <summary>The rows of the emitted entity type, which the test knows only at run time.</summary>
        public IQueryable<object> RowsOf(Type entityType) =>
            (IQueryable<object>)typeof(DbContext).GetMethod(nameof(Set), Type.EmptyTypes)!
                .MakeGenericMethod(entityType)
                .Invoke(this, null)!;

        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            modelBuilder.Entity(EmittedType($"Business.Entities.{EntityName}"));
    }
}
