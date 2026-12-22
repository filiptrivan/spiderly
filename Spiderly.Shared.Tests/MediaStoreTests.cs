using System.Buffers.Binary;
using System.Text.RegularExpressions;
using Hangfire;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Spiderly.Shared.Exceptions;
using Spiderly.Shared.Extensions;
using Spiderly.Shared.Helpers;
using Spiderly.Shared.Interfaces;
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
            Assert.Equal(1, harness.Storage.Puts);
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
        public async Task With_a_pixel_limit_a_picture_whose_header_cannot_be_read_is_refused_before_the_rule_runs()
        {
            int ruleRuns = 0;
            await using MediaStoreHarness harness = new(options =>
            {
                options.MaxImagePixels = 64_000_000;
                options.UploadRule = (input, _) =>
                {
                    ruleRuns++;
                    return Task.FromResult(UploadRuleResult.Store(input.Bytes, "image/bmp"));
                };
            });

            await Assert.ThrowsAsync<SpiderlyValidationException>(() => harness.PutAsync("BM"u8.ToArray()));

            Assert.Equal(0, ruleRuns);
            Assert.Empty(harness.Files());
        }

        [Fact]
        public async Task A_key_that_exists_without_a_record_is_not_put_again()
        {
            await using MediaStoreHarness harness = new();
            StoredMedia first = await harness.PutAsync(Png);
            await harness.DeleteRecordsAsync();

            StoredMedia second = await harness.PutAsync(Png);

            Assert.Equal(first.Address, second.Address);
            Assert.Equal(1, harness.Storage.Puts);
            Assert.Single(await harness.RecordsAsync());
        }

        [Fact]
        public async Task A_failed_file_delete_keeps_its_record_and_the_sweep_goes_on_to_the_next_bucket()
        {
            await using MediaStoreHarness harness = new(options => options
                .SetWait<RecordingStorage>(TimeSpan.FromDays(30))
                .SetWait<DiskStorageService>(TimeSpan.FromDays(30)));
            StoredMedia failing = await harness.PutAsync(Png);
            StoredMedia other = await harness.PutAsync(Png, "other", typeof(DiskStorageService));
            harness.Storage.DeleteFailure = new IOException("storage is down");
            harness.Clock.Advance(TimeSpan.FromDays(31));

            await harness.SweepAsync();

            Assert.True(harness.Exists(failing.Address));
            Assert.Equal(UploadStatusCodes.Pending, Assert.Single(await harness.RecordsAsync()).Status);
            Assert.False(harness.Exists(other.Address));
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
        public void An_app_that_registers_an_upload_record_gets_the_sweep_job_and_the_container_knows_it()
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
}
