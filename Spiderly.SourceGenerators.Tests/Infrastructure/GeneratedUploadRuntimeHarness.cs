using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Spiderly.Security;
using Spiderly.Security.Services;
using Spiderly.Shared;
using Spiderly.Shared.Authorization;
using Spiderly.Shared.DTO;
using Spiderly.Shared.Interfaces;
using Spiderly.Shared.Localization;
using Spiderly.Shared.Media;
using Spiderly.Shared.Services;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading.Tasks;

namespace Spiderly.SourceGenerators.Tests.Infrastructure;

/// <summary>
/// Runs the generated uploads of one test entity, <c>UploadProbe</c>, so a test reads what an upload answered and
/// stored, not the generated text. The uploads go through the real media store (<see cref="MediaStore"/>), registered
/// as the generated <c>AddEntityServices</c> registers it, with no Upload record. A blob column stores on a
/// <see cref="DiskStorageService"/> in a temp folder; the editor column on <see cref="S3PublicStorageService"/> at
/// <see cref="MediaHost"/>, over a fake S3 client that records each call. With permissions, the generated
/// <c>AuthorizationServiceGenerated</c> authorizes the upload against them. The emitted assembly comes from
/// <see cref="GeneratedCodeCompilationHarness.EmitAndLoad"/>.
/// </summary>
internal static class GeneratedUploadRuntimeHarness
{
    private const string EntityName = "UploadProbe";

    /// <summary>The size limit of the <c>DocumentUrl</c> column, in bytes.</summary>
    internal const int MaxFileSize = 10_000;

    /// <summary>The host of the editor column's public bucket.</summary>
    internal const string MediaHost = "https://media.example.test";

    /// <summary>The <c>DocumentUrl</c> column's upload: a PNG or an AVIF, on the disk.</summary>
    internal const string DocumentUpload = $"UploadDocumentUrlFor{EntityName}";

    /// <summary>The <c>BannerUrl</c> column's upload: a PNG exactly 2 px wide (<c>[ImageWidth(2)]</c>), its column's own check.</summary>
    internal const string BannerUpload = $"UploadBannerUrlFor{EntityName}";

    /// <summary>The <c>Body</c> editor column's image upload, on the public bucket.</summary>
    internal const string EditorImageUpload = $"UploadBodyImageFor{EntityName}";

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
                [AcceptedFileTypes("image/png", "image/avif")]
                [MaxFileSize({{MaxFileSize}})]
                [StringLength(1000)]
                public string? DocumentUrl { get; set; }

                [DiskStorage]
                [AcceptedFileTypes("image/png")]
                [ImageWidth(2)]
                [StringLength(1000)]
                public string? BannerUrl { get; set; }

                [UIControlType(nameof(UIControlTypeCodes.Editor))]
                [S3PublicStorage]
                [AcceptedFileTypes("image/png")]
                [StringLength(10000)]
                public string? Body { get; set; }
            }
        }
        """;

    /// <summary>What an upload answered and left behind: the files on disk (their keys), the S3 calls and the entity's rows.</summary>
    internal sealed record UploadOutcome(UploadedFileDTO Answer, string[] StoredKeys, IReadOnlyList<string> S3Calls, int Rows);

    private static readonly Lazy<Assembly> Emitted = new(() => GeneratedCodeCompilationHarness.EmitAndLoad(EntitySource));

    private static Type EmittedType(string fullName) =>
        Emitted.Value.GetType($"{GeneratedCodeCompilationHarness.AppName}.{fullName}")
            ?? throw new InvalidOperationException($"{fullName} not found in the emitted assembly.");

    /// <summary>The bytes of a picture of <c>Spiderly.Shared.Tests/Fixtures/Images</c>, such as <c>six-by-four.avif</c>.</summary>
    internal static byte[] FixtureImage(string name, [CallerFilePath] string thisFile = "") =>
        File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "..", "Spiderly.Shared.Tests", "Fixtures", "Images", name));

    /// <summary>
    /// Posts <paramref name="content"/> as <paramref name="contentType"/>, under <paramref name="fileName"/>, to the
    /// generated <paramref name="uploadMethod"/>, with <paramref name="name"/>. With <paramref name="permissions"/> null
    /// the upload runs with authorization off; otherwise the caller holds exactly those permission codes.
    /// <paramref name="dryRun"/> null calls the upload without that argument. A refusal surfaces as the exception the
    /// upload throws.
    /// </summary>
    internal static async Task<UploadOutcome> UploadAsync(
        byte[] content,
        string contentType,
        string fileName = "scan.png",
        string? name = null,
        bool? dryRun = null,
        IReadOnlyCollection<string>? permissions = null,
        string uploadMethod = DocumentUpload)
    {
        string storageRoot = Path.Combine(Path.GetTempPath(), $"spiderly-upload-{Guid.NewGuid():N}");
        IAmazonS3 s3Client = DispatchProxy.Create<IAmazonS3, RecordingS3Client>();

        using SqliteConnection connection = new("DataSource=:memory:");
        connection.Open();

        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IStringLocalizer, PassthroughStringLocalizer>();
        services.AddSingleton<ISpiderlyPrincipalAccessor>(new FixedPrincipal());
        services.AddSingleton(new DiskStorageService(storageRoot, NullLogger<DiskStorageService>.Instance));
        services.AddSingleton(new S3PublicStorageService(
            s3Client,
            NullLogger<S3PublicStorageService>.Instance,
            Options.Create(new S3Options { S3BucketName = "probe-bucket", S3PublicEndpoint = MediaHost })));
        services.AddScoped<IApplicationDbContext>(_ => new ProbeDbContext(new DbContextOptionsBuilder<ProbeDbContext>().UseSqlite(connection).Options));
        services.AddScoped<IMediaStore, MediaStore>();
        await using ServiceProvider serviceProvider = services.BuildServiceProvider();

        try
        {
            await using AsyncServiceScope scope = serviceProvider.CreateAsyncScope();
            ProbeDbContext context = (ProbeDbContext)scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
            context.Database.EnsureCreated();

            object? authorization = permissions == null ? null : NewAuthorizationService(scope.ServiceProvider, context, permissions);
            object deps = Activator.CreateInstance(
                EmittedType("Business.Services.EntityServiceDependencies"),
                context, null, authorization, scope.ServiceProvider.GetRequiredService<IStringLocalizer>(), scope.ServiceProvider, Options.Create(new ExcelOptions()))!;
            object service = Activator.CreateInstance(EmittedType($"Business.Services.{EntityName}ServiceGenerated"), deps)!;

            using MemoryStream body = new(content);
            IFormFile file = new FormFile(body, 0, content.Length, "file", fileName)
            {
                Headers = new HeaderDictionary(),
                ContentType = contentType,
            };

            MethodInfo upload = service.GetType().GetMethod(uploadMethod)!;
            object?[] arguments = [file, name, permissions != null, dryRun is bool value ? value : Type.Missing];

            UploadedFileDTO answer;
            try
            {
                answer = await (Task<UploadedFileDTO>)upload.Invoke(service, BindingFlags.OptionalParamBinding, null, arguments, null)!;
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }

            return new UploadOutcome(
                answer,
                Directory.GetFiles(storageRoot, "*", SearchOption.AllDirectories)
                    .Select(path => Path.GetRelativePath(storageRoot, path).Replace(Path.DirectorySeparatorChar, '/'))
                    .ToArray(),
                ((RecordingS3Client)(object)s3Client).Calls,
                await context.RowsOf(EmittedType($"Business.Entities.{EntityName}")).CountAsync());
        }
        finally
        {
            if (Directory.Exists(storageRoot))
                Directory.Delete(storageRoot, recursive: true);
        }
    }

    /// <summary>The generated <c>AuthorizationServiceGenerated</c>, over one principal kind whose caller holds <paramref name="permissions"/>.</summary>
    private static object NewAuthorizationService(IServiceProvider services, IApplicationDbContext context, IReadOnlyCollection<string> permissions)
    {
        IStringLocalizer localizer = services.GetRequiredService<IStringLocalizer>();
        AuthenticationService authentication = new(
            null!,
            services.GetRequiredService<ISpiderlyPrincipalAccessor>(),
            context,
            localizer,
            Options.Create(new AuthPolicyOptions()),
            Options.Create(new TokenKeyOptions()),
            null!,
            null!);

        return Activator.CreateInstance(
            EmittedType("Business.Services.AuthorizationServiceGenerated"),
            context, authentication, localizer, new PrincipalRegistry([new HeldPermissions(permissions)]))!;
    }

    /// <summary>The caller of every upload here: principal 1 of the one registered kind.</summary>
    private sealed class FixedPrincipal : ISpiderlyPrincipalAccessor
    {
        public SpiderlyPrincipal Current { get; } = SpiderlyPrincipal.ForPrincipal(1);

        public IDisposable Push(SpiderlyPrincipal principal) => throw new NotSupportedException();
    }

    /// <summary>A principal kind whose caller holds exactly the given permission codes.</summary>
    private sealed class HeldPermissions(IReadOnlyCollection<string> permissions) : IPrincipalPermissionResolver
    {
        public string Kind => "User";

        public PrincipalNature Nature => PrincipalNature.Human;

        public Task<bool> HasPermissionAsync(IApplicationDbContext context, long principalId, string permissionCode) =>
            Task.FromResult(permissions.Contains(permissionCode));

        public Task<List<string>> GetPermissionCodesAsync(IApplicationDbContext context, long principalId) =>
            Task.FromResult(permissions.ToList());
    }

    /// <summary>
    /// A fake <see cref="IAmazonS3"/>: it records the name of each call. A PUT succeeds and a HEAD answers 404, as an
    /// empty bucket does; any other call throws, since no test here needs it.
    /// </summary>
    public class RecordingS3Client : DispatchProxy
    {
        internal List<string> Calls { get; } = new();

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            string method = targetMethod?.Name ?? "<unknown>";
            Calls.Add(method);

            return method switch
            {
                nameof(IAmazonS3.PutObjectAsync) => Task.FromResult(new PutObjectResponse { HttpStatusCode = HttpStatusCode.OK }),
                nameof(IAmazonS3.GetObjectMetadataAsync) => Task.FromException<GetObjectMetadataResponse>(
                    new AmazonS3Exception("Not Found") { StatusCode = HttpStatusCode.NotFound }),
                _ => throw new InvalidOperationException($"The fake S3 client got {method}."),
            };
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
