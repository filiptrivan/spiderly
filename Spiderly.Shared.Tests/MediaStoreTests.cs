using System.Buffers.Binary;
using System.Text.RegularExpressions;
using Hangfire;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Spiderly.Shared.Authorization;
using Spiderly.Shared.Exceptions;
using Spiderly.Shared.Extensions;
using Spiderly.Shared.Helpers;
using Spiderly.Shared.Interfaces;
using Spiderly.Shared.Localization;
using Spiderly.Shared.Media;
using Spiderly.Shared.Services;

namespace Spiderly.Shared.Tests
{
    /// <summary>
    /// The media store as an app calls it: Put and the sweep over the disk storage and a SQLite database, each file
    /// read back from the disk and each record from the table.
    /// </summary>
    public class MediaStoreTests
    {
        private static readonly byte[] Png = Fixture("six-by-four.png");

        [Fact]
        public async Task A_put_of_the_same_bytes_and_name_twice_gives_one_file_one_record_and_one_address()
        {
            await using MediaStoreHarness harness = new();

            StoredMedia first = await harness.PutAsync(Png, "Cordless drill");
            StoredMedia second = await harness.PutAsync(Png, "Cordless drill");

            Assert.Equal(first.Address, second.Address);
            Assert.Single(harness.Files());
            Assert.Single(await harness.RecordsAsync());
            Assert.Equal((6, 4), (first.Width, first.Height));
        }

        [Fact]
        public async Task The_key_is_the_prefix_the_slug_of_the_name_and_16_hex_of_the_hash_or_the_hash_alone()
        {
            await using MediaStoreHarness harness = new();

            StoredMedia named = await harness.PutAsync(Png, "Ručna bušilica");
            StoredMedia nameless = await harness.PutAsync(Png);

            Assert.Matches(new Regex("^Tool/Picture/rucna-busilica-[0-9a-f]{16}\\.png$"), named.Address);
            Assert.Matches(new Regex("^Tool/Picture/[0-9a-f]{16}\\.png$"), nameless.Address);
            Assert.Equal(named.Address[^20..], nameless.Address[^20..]);
        }

        [Fact]
        public async Task The_extension_follows_the_format_the_rule_answers()
        {
            byte[] webp = Fixture("six-by-four.webp");
            await using MediaStoreHarness harness = new(options =>
                options.UploadRule = (_, _) => Task.FromResult(UploadRuleResult.Store(webp, "image/webp")));

            StoredMedia stored = await harness.PutAsync(Png, "tool.png");

            Assert.EndsWith(".webp", stored.Address);
            Assert.Equal(webp, harness.Read(stored.Address));
        }

        [Fact]
        public async Task Without_an_upload_rule_the_stored_bytes_are_the_bytes_put()
        {
            await using MediaStoreHarness harness = new();

            StoredMedia stored = await harness.PutAsync(Png);

            Assert.Equal(Png, harness.Read(stored.Address));
        }

        [Fact]
        public async Task A_rule_refusal_is_a_422_field_error_and_puts_no_file()
        {
            await using MediaStoreHarness harness = new(options =>
                options.UploadRule = (_, _) => Task.FromResult(UploadRuleResult.Refuse("Send a JPEG, PNG or WebP.")));

            SpiderlyValidationException refusal = await Assert.ThrowsAsync<SpiderlyValidationException>(() => harness.PutAsync(Png));

            Assert.Equal(["Send a JPEG, PNG or WebP."], refusal.Errors[Helper.UploadedFileFieldPointer]);
            Assert.Empty(harness.Files());
            Assert.Empty(await harness.RecordsAsync());
        }

        [Fact]
        public async Task Over_a_limit_of_64_MP_or_16_MB_a_picture_is_refused_naming_the_limit_before_the_rule_runs()
        {
            int ruleRuns = 0;
            await using MediaStoreHarness harness = new(options =>
            {
                options.MaxImagePixels = 64_000_000;
                options.MaxImageBytes = 16_000_000;
                options.UploadRule = (input, _) =>
                {
                    ruleRuns++;
                    return Task.FromResult(UploadRuleResult.Store(input.Bytes, "image/png"));
                };
            });
            byte[] overBytes = [.. Png, .. new byte[16_000_001 - Png.Length]];

            SpiderlyValidationException pixels = await Assert.ThrowsAsync<SpiderlyValidationException>(() => harness.PutAsync(BmpHeader(8001, 8000)));
            SpiderlyValidationException bytes = await Assert.ThrowsAsync<SpiderlyValidationException>(() => harness.PutAsync(overBytes));

            Assert.Contains("64 MP", Assert.Single(pixels.Errors[Helper.UploadedFileFieldPointer]));
            Assert.Contains("16 MB", Assert.Single(bytes.Errors[Helper.UploadedFileFieldPointer]));
            Assert.Equal(0, ruleRuns);
            Assert.Empty(harness.Files());
        }

        [Fact]
        public async Task With_no_limit_set_a_picture_over_64_MP_is_stored()
        {
            await using MediaStoreHarness harness = new();

            StoredMedia stored = await harness.PutAsync(BmpHeader(8001, 8000));

            Assert.Equal((8001, 8000), (stored.Width, stored.Height));
            Assert.Single(harness.Files());
        }

        [Fact]
        public async Task The_sweep_deletes_an_old_pending_upload_keeps_a_young_one_and_marks_a_held_one_used_and_lists_nothing()
        {
            await using MediaStoreHarness harness = new(options => options.SetWait<RecordingStorage>(TimeSpan.FromDays(30)));
            StoredMedia old = await harness.PutAsync(Png, "old");
            StoredMedia held = await harness.PutAsync(Png, "held");
            harness.Holders.Held.Add(held.Address);
            harness.Clock.Advance(TimeSpan.FromDays(31));
            StoredMedia young = await harness.PutAsync(Png, "young");

            await harness.SweepAsync();

            Assert.False(harness.Exists(old.Address));
            Assert.True(harness.Exists(held.Address));
            Assert.True(harness.Exists(young.Address));
            Dictionary<string, UploadStatusCodes> statuses = (await harness.RecordsAsync()).ToDictionary(r => r.Address, r => r.Status);
            Assert.Equal(
                new Dictionary<string, UploadStatusCodes> { [held.Address] = UploadStatusCodes.Used, [young.Address] = UploadStatusCodes.Pending },
                statuses);
            Assert.Equal(0, harness.Storage.ListCalls);
            Assert.Equal([old.Address], harness.Storage.Deleted);
        }

        [Fact]
        public async Task A_bucket_with_no_wait_set_gets_no_sweep()
        {
            await using MediaStoreHarness harness = new(options => options.SetWait<DiskStorageService>(TimeSpan.FromHours(24)));
            StoredMedia stored = await harness.PutAsync(Png);
            harness.Clock.Advance(TimeSpan.FromDays(365));

            await harness.SweepAsync();

            Assert.True(harness.Exists(stored.Address));
            Assert.Equal(UploadStatusCodes.Pending, Assert.Single(await harness.RecordsAsync()).Status);
        }

        [Fact]
        public async Task The_plain_put_writes_no_upload_record()
        {
            await using MediaStoreHarness harness = new();

            string address = await harness.Storage.PutAsync("Mail/thumbnail.png", new MemoryStream(Png));

            Assert.Equal(Png, harness.Read(address));
            Assert.Empty(await harness.RecordsAsync());
        }

        [Fact]
        public void An_app_that_registers_no_upload_record_starts_and_has_no_sweep_job()
        {
            RecordingRecurringJobManager recurring = new();
            ServiceCollection services = new();
            SpiderlyTestApp.AddSpiderly(services, _ => { });
            services.AddSingleton<IRecurringJobManager>(recurring);
            using ServiceProvider provider = services.BuildServiceProvider();

            new ApplicationBuilder(provider).SpiderlyUseMediaSweepRecurringJob();

            Assert.Empty(recurring.Added);
            Assert.False(provider.GetRequiredService<IServiceProviderIsService>().IsService(typeof(IMediaStore)));
        }

        [Fact]
        public void NegativeControl_an_app_that_registers_an_upload_record_gets_the_sweep_job_and_the_container_knows_it()
        {
            RecordingRecurringJobManager recurring = new();
            ServiceCollection services = new();
            SpiderlyTestApp.AddSpiderly(services, spiderly => spiderly.AddMediaStore<TestUploadRecord, HeldAddresses>());
            services.AddSingleton<IRecurringJobManager>(recurring);
            using ServiceProvider provider = services.BuildServiceProvider();

            new ApplicationBuilder(provider).SpiderlyUseMediaSweepRecurringJob();

            Assert.Equal(typeof(MediaSweepJob), Assert.Single(recurring.Added).Job.Type);
            IServiceProviderIsService container = provider.GetRequiredService<IServiceProviderIsService>();
            Assert.True(container.IsService(typeof(MediaSweepJob)));
            Assert.True(container.IsService(typeof(IMediaStore)));
            Assert.True(container.IsService(typeof(IMediaAddressHolders)));
        }

        private static byte[] Fixture(string name) =>
            File.ReadAllBytes(RepoFiles.FullPath($"Spiderly.Shared.Tests/Fixtures/Images/{name}"));

        /// <summary>
        /// A BMP's file and info headers with no pixels: the reader takes its size from the header, so a picture of
        /// any size costs 54 bytes.
        /// </summary>
        private static byte[] BmpHeader(int width, int height)
        {
            byte[] bmp = new byte[54];
            bmp[0] = (byte)'B';
            bmp[1] = (byte)'M';
            BinaryPrimitives.WriteUInt32LittleEndian(bmp.AsSpan(14), 40);
            BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(18), width);
            BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(22), height);
            return bmp;
        }
    }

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

        public async Task<StoredMedia> PutAsync(byte[] bytes, string? name = null)
        {
            using IServiceScope scope = _services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<IMediaStore>()
                .PutAsync(bytes, new MediaColumn("Tool/Picture", typeof(RecordingStorage), ["image/*"]), name);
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

        public List<string> Deleted { get; } = new();

        public Task<string> PutAsync(string key, Stream content) => disk.PutAsync(key, content);

        public string AddressOf(string key) => disk.AddressOf(key);

        public Task<bool> ExistsAsync(string key) => disk.ExistsAsync(key);

        public Task DeleteAsync(string address)
        {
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
