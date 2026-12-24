using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Spiderly.Shared.Authorization;
using Spiderly.Shared.Interfaces;
using Spiderly.Shared.Localization;
using Spiderly.Shared.Media;
using Spiderly.Shared.Services;

namespace Spiderly.Shared.Tests
{
    /// <summary>
    /// The media store over a SQLite file and a disk storage in a temporary folder, with a clock the test moves.
    /// </summary>
    internal sealed class MediaStoreHarness : IAsyncDisposable
    {
        private readonly string _database = Path.Combine(Path.GetTempPath(), $"spiderly-media-{Guid.NewGuid():N}.db");
        private readonly string _root = Path.Combine(Path.GetTempPath(), $"spiderly-media-{Guid.NewGuid():N}");
        private readonly ServiceProvider _services;

        public MediaStoreHarness(Action<MediaStoreOptions>? configure = null)
        {
            string connectionString = new SqliteConnectionStringBuilder { DataSource = _database, Pooling = false }.ToString();
            MediaStoreOptions options = new();
            configure?.Invoke(options);

            Storage = new RecordingStorage(new DiskStorageService(_root, NullLogger<DiskStorageService>.Instance));

            ServiceCollection services = new();
            services.AddLogging();
            services.AddSingleton<TimeProvider>(Clock);
            services.AddSingleton(Options.Create(options));
            services.AddSingleton<IStringLocalizer, PassthroughStringLocalizer>();
            services.AddSingleton<IHttpContextAccessor, HttpContextAccessor>();
            services.AddSingleton<ISpiderlyPrincipalAccessor, SpiderlyPrincipalAccessor>();
            services.AddSingleton(Storage);
            services.AddSingleton(new DiskStorageService(_root, NullLogger<DiskStorageService>.Instance)); // a second bucket
            services.AddSingleton<IMediaAddressHolders>(Holders);
            services.AddScoped<IMediaStore, MediaStore<TestUploadRecord>>();
            services.AddDbContext<IApplicationDbContext, MediaDbContext>(o => o.UseSqlite(connectionString));
            _services = services.BuildServiceProvider();

            using IServiceScope scope = _services.CreateScope();
            ((DbContext)scope.ServiceProvider.GetRequiredService<IApplicationDbContext>()).Database.EnsureCreated();
        }

        public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 12, 22, 3, 0, 0, TimeSpan.Zero));

        public RecordingStorage Storage { get; }

        public HeldAddresses Holders { get; } = new();

        /// <summary>Puts for a column of <paramref name="storage"/>, <see cref="RecordingStorage"/> unless the test names another bucket.</summary>
        public async Task<StoredMedia> PutAsync(byte[] bytes, string? name = null, Type? storage = null)
        {
            using IServiceScope scope = _services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<IMediaStore>()
                .PutAsync(bytes, new MediaColumn("Tool/Picture", storage ?? typeof(RecordingStorage), ["image/*"]), name);
        }

        /// <summary>Deletes every Upload record and keeps the files, as a file put before the media store had none.</summary>
        public async Task DeleteRecordsAsync()
        {
            using IServiceScope scope = _services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<IApplicationDbContext>().DbSet<TestUploadRecord>().ExecuteDeleteAsync();
        }

        public async Task SweepAsync()
        {
            using IServiceScope scope = _services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<IMediaStore>().SweepAsync();
        }

        public async Task<List<TestUploadRecord>> RecordsAsync()
        {
            using IServiceScope scope = _services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<IApplicationDbContext>().DbSet<TestUploadRecord>().AsNoTracking().ToListAsync();
        }

        public string[] Files() =>
            Directory.Exists(_root) ? Directory.GetFiles(_root, "*", SearchOption.AllDirectories) : [];

        public byte[] Read(string address) => File.ReadAllBytes(Path.Combine(_root, address));

        public bool Exists(string address) => File.Exists(Path.Combine(_root, address));

        public async ValueTask DisposeAsync()
        {
            await _services.DisposeAsync();
            File.Delete(_database);
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }
    }

    internal sealed class TestUploadRecord : IUploadRecord
    {
        public long Id { get; set; }
        public string Address { get; set; } = "";
        public string Hash { get; set; } = "";
        public string Bucket { get; set; } = "";
        public long? UploadedBy { get; set; }
        public DateTime UploadedAt { get; set; }
        public UploadStatusCodes Status { get; set; }
    }

    internal sealed class MediaDbContext : DbContext, IApplicationDbContext
    {
        public MediaDbContext(DbContextOptions<MediaDbContext> options) : base(options) { }

        public DbSet<TEntity> DbSet<TEntity>() where TEntity : class => Set<TEntity>();

        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            modelBuilder.Entity<TestUploadRecord>().HasIndex(record => record.Address).IsUnique();
    }

    /// <summary>The holders function of a test: an address is held when the test adds it.</summary>
    internal sealed class HeldAddresses : IMediaAddressHolders
    {
        public HashSet<string> Held { get; } = new();

        public Task<bool> IsHeldAsync(string address, CancellationToken cancellationToken) => Task.FromResult(Held.Contains(address));
    }

    /// <summary>The storage test double: the disk storage, with each delete and each listing call counted.</summary>
    internal sealed class RecordingStorage(DiskStorageService disk) : IFileManager
    {
        public int ListCalls { get; private set; }

        public int Puts { get; private set; }

        /// <summary>When set, each <see cref="DeleteAsync"/> throws it, as a storage outage does.</summary>
        public Exception? DeleteFailure { get; set; }

        public List<string> Deleted { get; } = new();

        public Task<string> PutAsync(string key, Stream content)
        {
            Puts++;
            return disk.PutAsync(key, content);
        }

        public string AddressOf(string key) => disk.AddressOf(key);

        public string? KeyOf(string address) => disk.KeyOf(address);

        public Task<bool> ExistsAsync(string key) => disk.ExistsAsync(key);

        public Task DeleteAsync(string address)
        {
            if (DeleteFailure != null)
                throw DeleteFailure;
            Deleted.Add(address);
            return disk.DeleteAsync(address);
        }

        public Task<string> UploadFileAsync(string fileName, string keyPrefix, string objectId, Stream content, string? descriptiveName = null, string? newFileName = null) =>
            disk.UploadFileAsync(fileName, keyPrefix, objectId, content, descriptiveName, newFileName);

        public Task DeleteNonActiveBlobs(string? activeBlobName, string keyPrefix, string objectId)
        {
            ListCalls++;
            return disk.DeleteNonActiveBlobs(activeBlobName, keyPrefix, objectId);
        }

        public Task DeleteNonActiveEditorImages(List<string> activeImageUrls, string keyPrefix, string objectId)
        {
            ListCalls++;
            return Task.CompletedTask;
        }

        public Task<string?> GetFileDataAsync(string key) => disk.GetFileDataAsync(key);

        public Task<string> MoveBlobToEntityPathAsync(string currentKeyOrUrl, string keyPrefix, string objectId, Func<Task<string>>? resolveDescriptiveName = null) =>
            disk.MoveBlobToEntityPathAsync(currentKeyOrUrl, keyPrefix, objectId, resolveDescriptiveName);
    }
}
