using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Spiderly.Shared;
using Spiderly.Shared.Extensions;
using Spiderly.Shared.Interfaces;
using Spiderly.Shared.Media;
using Spiderly.Shared.Services;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;

namespace Spiderly.SourceGenerators.Tests.Infrastructure;

/// <summary>
/// Runs the generated save, dry run and delete of one test entity, <c>Poster</c>, so a test reads what the save's file
/// step left: the files on a disk storage, the Upload records and the rows, all in Sqlite. Its blob columns are
/// <c>ImageUrl</c> and <c>CopiedImageUrl</c> (<c>[RetainReplacedBlobs]</c>), on the disk; its editor column <c>Body</c>
/// is on a public bucket at <see cref="MediaHost"/>, over a fake S3 client that throws on any call. The holders function asks
/// those two columns, as the generated <c>MediaAddressHoldersGenerated</c> asks every blob column; the generated one asks the
/// emitted app's other entities too, which this probe's database does not hold. The Upload records are registered as <c>AddMediaStore</c> registers them,
/// unless the probe is made without.
/// </summary>
internal sealed class GeneratedFileStepRuntimeHarness : IAsyncDisposable
{
    private const string EntityName = "Poster";

    /// <summary>The key prefix of <c>ImageUrl</c>, the default <c>{Entity}/{Property}</c>.</summary>
    internal const string ImagePrefix = "Poster/ImageUrl";

    /// <summary>The host of the editor column's public bucket.</summary>
    internal const string MediaHost = "https://media.example.test";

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
                [StringLength(1000)]
                public string? ImageUrl { get; set; }

                [DiskStorage]
                [RetainReplacedBlobs]
                [AcceptedFileTypes("image/png")]
                [StringLength(1000)]
                public string? CopiedImageUrl { get; set; }

                [UIControlType(nameof(UIControlTypeCodes.Editor))]
                [S3PublicStorage]
                [AcceptedFileTypes("image/png")]
                [StringLength(10000)]
                public string? Body { get; set; }
            }
        }
        """;

    private static readonly Lazy<Assembly> Emitted = new(() => GeneratedCodeCompilationHarness.EmitAndLoad(EntitySource));

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"spiderly-file-step-{Guid.NewGuid():N}");
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly ServiceProvider _services;

    internal GeneratedFileStepRuntimeHarness(bool withUploadRecords = true)
    {
        _connection.Open();

        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton(new DiskStorageService(_root, NullLogger<DiskStorageService>.Instance));
        services.AddSingleton(new S3PublicStorageService(
            DispatchProxy.Create<Amazon.S3.IAmazonS3, GeneratedUploadRuntimeHarness.RecordingS3Client>(),
            NullLogger<S3PublicStorageService>.Instance,
            Options.Create(new S3Options { S3BucketName = "probe-bucket", S3PublicEndpoint = MediaHost })));
        services.AddScoped<IApplicationDbContext>(_ => new ProbeDbContext(new DbContextOptionsBuilder<ProbeDbContext>().UseSqlite(_connection).Options));
        services.AddScoped<SaveFileStep>();
        services.AddScoped<IMediaAddressHolders, PosterAddressHolders>();
        if (withUploadRecords)
            services.SpiderlyAddMediaStore(typeof(ProbeUploadRecord), typeof(PosterAddressHolders), null);
        _services = services.BuildServiceProvider();

        using IServiceScope scope = _services.CreateScope();
        ((DbContext)scope.ServiceProvider.GetRequiredService<IApplicationDbContext>()).Database.EnsureCreated();
    }

    /// <summary>Puts a file at <paramref name="key"/>, the key and address of a disk storage, and answers it.</summary>
    internal string PutFile(string key)
    {
        string path = Path.Combine(_root, key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, [1, 2, 3]);
        return key;
    }

    internal bool FileExists(string key) => File.Exists(Path.Combine(_root, key));

    /// <summary>Writes a pending Upload record of <paramref name="address"/>, as the media store's Put does.</summary>
    internal async Task AddPendingRecordAsync(string address)
    {
        await using AsyncServiceScope scope = _services.CreateAsyncScope();
        ProbeDbContext context = (ProbeDbContext)scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
        context.Add(new ProbeUploadRecord { Address = address, Hash = new string('0', 64), Bucket = "DiskStorage", UploadedAt = DateTime.UtcNow, Status = UploadStatusCodes.Pending });
        await context.SaveChangesAsync();
    }

    /// <summary>The status of the Upload record of <paramref name="address"/>, or null when it has none.</summary>
    internal async Task<UploadStatusCodes?> RecordStatusAsync(string address)
    {
        await using AsyncServiceScope scope = _services.CreateAsyncScope();
        ProbeDbContext context = (ProbeDbContext)scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
        return await context.Set<ProbeUploadRecord>().Where(x => x.Address == address).Select(x => (UploadStatusCodes?)x.Status).SingleOrDefaultAsync();
    }

    /// <summary>The <c>ImageUrl</c> the row stores.</summary>
    internal async Task<string?> StoredImageAsync(long id) => (string?)Property(await LoadAsync(id), "ImageUrl");

    /// <summary>Saves a new Poster through the generated <c>SavePoster</c>, and answers its id.</summary>
    internal async Task<long> InsertAsync(string? image, string? copiedImage = null, string? body = null)
    {
        object saved = await WithServiceAsync((service, _) => InvokeAsync(service, "SavePoster", NewDto(0, null, image, copiedImage, body), false, false));
        return (long)Property(saved, "Id")!;
    }

    /// <summary>Saves the row <paramref name="id"/> with new addresses through the generated <c>SavePoster</c>.</summary>
    internal async Task UpdateAsync(long id, string? image, string? copiedImage = null)
    {
        object stored = await LoadAsync(id);
        await WithServiceAsync((service, _) => InvokeAsync(service, "SavePoster", NewDto(id, Property(stored, "Version"), image, copiedImage), false, false));
    }

    /// <summary>The same save as <see cref="UpdateAsync"/>, inside a transaction that then fails and rolls back.</summary>
    internal async Task UpdateThenRollBackAsync(long id, string? image)
    {
        object stored = await LoadAsync(id);
        await WithServiceAsync(async (service, context) =>
        {
            await context.WithTransactionAsync(async () =>
            {
                await InvokeAsync(service, "SavePoster", NewDto(id, Property(stored, "Version"), image, null), false, false);
                throw new InvalidOperationException("The write after the save fails.");
            });
            return null!;
        });
    }

    /// <summary>A dry run of a save of the row <paramref name="id"/> (0 for a new row) with <paramref name="image"/>.</summary>
    internal async Task DryRunAsync(long id, string? image)
    {
        object? version = id > 0 ? Property(await LoadAsync(id), "Version") : null;
        object body = Activator.CreateInstance(EmittedType($"Business.DTO.{EntityName}SaveBodyDTO"))!;
        SetProperty(body, $"{EntityName}DTO", NewDto(id, version, image, null));
        await WithServiceAsync(async (service, _) =>
        {
            await InvokeAsync(service, $"DryRunSave{EntityName}Async", body, false, false);
            return null!;
        });
    }

    /// <summary>Deletes the row <paramref name="id"/> through the generated <c>DeletePoster</c>.</summary>
    internal Task DeleteAsync(long id) =>
        WithServiceAsync(async (service, _) =>
        {
            await InvokeAsync(service, $"Delete{EntityName}", id);
            return null!;
        });

    private object NewDto(long id, object? version, string? image, string? copiedImage, string? body = null)
    {
        object dto = Activator.CreateInstance(EmittedType($"Business.DTO.{EntityName}DTO"))!;
        SetProperty(dto, "Id", id);
        SetProperty(dto, "Version", version);
        SetProperty(dto, "Title", "A poster");
        SetProperty(dto, "ImageUrl", image);
        SetProperty(dto, "CopiedImageUrl", copiedImage);
        SetProperty(dto, "Body", body);
        return dto;
    }

    private async Task<object> LoadAsync(long id)
    {
        await using AsyncServiceScope scope = _services.CreateAsyncScope();
        ProbeDbContext context = (ProbeDbContext)scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
        return await context.FindAsync(EmittedType($"Business.Entities.{EntityName}"), id)
            ?? throw new InvalidOperationException($"No {EntityName} {id}.");
    }

    /// <summary>Runs <paramref name="work"/> on the generated service in a scope of its own, as a request does.</summary>
    private async Task<object> WithServiceAsync(Func<object, IApplicationDbContext, Task<object>> work)
    {
        await using AsyncServiceScope scope = _services.CreateAsyncScope();
        IApplicationDbContext context = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
        object deps = Activator.CreateInstance(
            EmittedType("Business.Services.EntityServiceDependencies"),
            context, null, null, null, scope.ServiceProvider, Options.Create(new ExcelOptions()))!;
        object service = Activator.CreateInstance(EmittedType($"Business.Services.{EntityName}ServiceGenerated"), deps)!;
        return await work(service, context);
    }

    private static async Task<object> InvokeAsync(object target, string method, params object?[] arguments)
    {
        Task task;
        try
        {
            task = (Task)target.GetType().GetMethod(method)!.Invoke(target, arguments)!;
        }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }

        await task;
        return task.GetType().GetProperty("Result")?.GetValue(task)!;
    }

    private static object? Property(object target, string name) => target.GetType().GetProperty(name)!.GetValue(target);

    private static void SetProperty(object target, string name, object? value) => target.GetType().GetProperty(name)!.SetValue(target, value);

    private static Type EmittedType(string fullName) =>
        Emitted.Value.GetType($"{GeneratedCodeCompilationHarness.AppName}.{fullName}")
            ?? throw new InvalidOperationException($"{fullName} not found in the emitted assembly.");

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        await _connection.DisposeAsync();
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    /// <summary>The holders function of the probe: whether a Poster holds the address in either blob column.</summary>
    private sealed class PosterAddressHolders(IApplicationDbContext context) : IMediaAddressHolders
    {
        public async Task<bool> IsHeldAsync(string address, CancellationToken cancellationToken)
        {
            int holders = await ((DbContext)context).Database
                .SqlQuery<int>($"SELECT COUNT(*) AS \"Value\" FROM \"Poster\" WHERE \"ImageUrl\" = {address} OR \"CopiedImageUrl\" = {address}")
                .SingleAsync(cancellationToken);
            return holders > 0;
        }
    }

    public sealed class ProbeUploadRecord : IUploadRecord
    {
        public long Id { get; set; }
        public string Address { get; set; } = "";
        public string Hash { get; set; } = "";
        public string Bucket { get; set; } = "";
        public long? UploadedBy { get; set; }
        public DateTime UploadedAt { get; set; }
        public UploadStatusCodes Status { get; set; }
    }

    private sealed class ProbeDbContext : DbContext, IApplicationDbContext
    {
        public ProbeDbContext(DbContextOptions<ProbeDbContext> options) : base(options) { }

        public DbSet<TEntity> DbSet<TEntity>() where TEntity : class => Set<TEntity>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity(EmittedType($"Business.Entities.{EntityName}"));
            modelBuilder.Entity<ProbeUploadRecord>().HasIndex(x => x.Address).IsUnique();
        }
    }
}
