using Amazon.S3;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Spiderly.Shared;
using Spiderly.Shared.DTO;
using Spiderly.Shared.Interfaces;
using Spiderly.Shared.Services;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading.Tasks;

namespace Spiderly.SourceGenerators.Tests.Infrastructure;

/// <summary>
/// Runs the generated uploads of one test entity, so a test reads what an upload stored, not the generated
/// text. A blob upload (<c>Upload{Property}For{Entity}</c>) stores through a real <see cref="DiskStorageService"/>
/// in a temp folder. An editor image upload (<c>Upload{Property}ImageFor{Entity}</c>) stores through
/// <see cref="S3PublicStorageService"/> over a fake S3 client that records each call. The entity's rows live in
/// Sqlite. The emitted assembly comes from <see cref="GeneratedCodeCompilationHarness.EmitAndLoad(string[])"/>.
/// </summary>
internal static class GeneratedUploadRuntimeHarness
{
    private const string EntityName = "UploadProbe";

    /// <summary>The test entity's file properties accept PNG only, the blob property up to this many bytes.</summary>
    internal const int MaxFileSize = 1_000;

    private static readonly string EntitySource = $$"""
        using Spiderly.Shared.Attributes.Entity;
        using Spiderly.Shared.Attributes.Entity.UI;
        using Spiderly.Shared.BaseEntities;
        using Spiderly.Shared.Enums;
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

                [UIControlType(nameof(UIControlTypeCodes.Editor))]
                [S3PublicStorage]
                [AcceptedFileTypes("image/png")]
                [StringLength(10000)]
                public string? Body { get; set; }
            }
        }
        """;

    /// <summary>What an upload answered and left behind: the files on disk, the S3 calls and the entity's rows.</summary>
    internal sealed record UploadOutcome<T>(T Answer, string[] StoredFiles, IReadOnlyList<string> S3Calls, int Rows);

    private static readonly Lazy<Assembly> Emitted = new(() => GeneratedCodeCompilationHarness.EmitAndLoad(EntitySource));

    private static Type EmittedType(string fullName) =>
        Emitted.Value.GetType($"{GeneratedCodeCompilationHarness.AppName}.{fullName}")
            ?? throw new InvalidOperationException($"{fullName} not found in the emitted assembly.");

    /// <summary>
    /// Posts <paramref name="content"/> as <paramref name="contentType"/> to the generated
    /// <c>UploadDocumentUrlForUploadProbe</c>, under id 0 (a new row's upload), with authorization off.
    /// <paramref name="dryRun"/> null calls the upload without that argument, as a caller from before the dry
    /// run does. A refusal surfaces as the exception the upload throws.
    /// </summary>
    internal static Task<UploadOutcome<string>> UploadAsync(byte[] content, string contentType, bool? dryRun) =>
        RunAsync<string>($"UploadDocumentUrlFor{EntityName}", content, contentType, dryRun);

    /// <summary>
    /// Posts <paramref name="content"/> to the generated <c>UploadBodyImageForUploadProbe</c>, as
    /// <see cref="UploadAsync"/> does to the blob upload.
    /// </summary>
    internal static Task<UploadOutcome<EditorImageUploadResultDTO>> UploadEditorImageAsync(byte[] content, string contentType, bool? dryRun) =>
        RunAsync<EditorImageUploadResultDTO>($"UploadBodyImageFor{EntityName}", content, contentType, dryRun);

    private static async Task<UploadOutcome<T>> RunAsync<T>(string uploadMethod, byte[] content, string contentType, bool? dryRun)
    {
        string storageRoot = Path.Combine(Path.GetTempPath(), $"spiderly-upload-{Guid.NewGuid():N}");
        IAmazonS3 s3Client = DispatchProxy.Create<IAmazonS3, RecordingS3Client>();

        using SqliteConnection connection = new("DataSource=:memory:");
        connection.Open();

        using ProbeDbContext context = new(new DbContextOptionsBuilder<ProbeDbContext>().UseSqlite(connection).Options);
        context.Database.EnsureCreated();

        ServiceCollection services = new();
        services.AddSingleton(new DiskStorageService(storageRoot, NullLogger<DiskStorageService>.Instance));
        services.AddSingleton(new S3PublicStorageService(
            s3Client,
            NullLogger<S3PublicStorageService>.Instance,
            Options.Create(new S3Options { S3BucketName = "probe-bucket", S3PublicEndpoint = "https://media.example.test" })));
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

            MethodInfo upload = service.GetType().GetMethod(uploadMethod)!;
            object?[] arguments = dryRun is bool value
                ? [file, false, false, value]
                : [file, false, false, Type.Missing];

            T answer;
            try
            {
                answer = await (Task<T>)upload.Invoke(service, BindingFlags.OptionalParamBinding, null, arguments, null)!;
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }

            return new UploadOutcome<T>(
                answer,
                Directory.GetFiles(storageRoot, "*", SearchOption.AllDirectories),
                ((RecordingS3Client)(object)s3Client).Calls,
                await context.RowsOf(EmittedType($"Business.Entities.{EntityName}")).CountAsync());
        }
        finally
        {
            if (Directory.Exists(storageRoot))
                Directory.Delete(storageRoot, recursive: true);
        }
    }

    /// <summary>
    /// A fake <see cref="IAmazonS3"/>: it records the name of each call, then throws, since no test here
    /// needs an S3 answer. A dry run's test reads an empty list.
    /// </summary>
    public class RecordingS3Client : DispatchProxy
    {
        internal List<string> Calls { get; } = new();

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            Calls.Add(targetMethod?.Name ?? "<unknown>");
            throw new InvalidOperationException($"The fake S3 client got {targetMethod?.Name}.");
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
