using System.Globalization;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Spiderly.Shared.Authorization;
using Spiderly.Shared.Exceptions;
using Spiderly.Shared.Helpers;
using Spiderly.Shared.Images;
using Spiderly.Shared.Interfaces;
using Spiderly.Shared.Localization;

namespace Spiderly.Shared.Media
{
    /// <summary>
    /// The media store over the app's Upload record entity <typeparamref name="TUploadRecord"/>. Registered as
    /// <see cref="IMediaStore"/> by <c>spiderly.AddMediaStore&lt;TUploadRecord, TAddressHolders&gt;()</c>.
    /// </summary>
    /// <typeparam name="TUploadRecord">The app's <c>[SpiderlyEntity]</c> implementing <see cref="IUploadRecord"/>.</typeparam>
    public sealed class MediaStore<TUploadRecord> : IMediaStore
        where TUploadRecord : class, IUploadRecord, new()
    {
        private readonly IServiceProvider _services;
        private readonly IServiceScopeFactory _scopes;
        private readonly MediaStoreOptions _options;
        private readonly BlobKeyOptions _blobKeyOptions;
        private readonly ISpiderlyPrincipalAccessor _principal;
        private readonly TimeProvider _clock;
        private readonly IStringLocalizer _localizer;
        private readonly ILogger<MediaStore<TUploadRecord>> _logger;

        /// <summary>Creates the media store over the request's container and the app's values.</summary>
        public MediaStore(
            IServiceProvider services,
            IServiceScopeFactory scopes,
            IOptions<MediaStoreOptions> options,
            ISpiderlyPrincipalAccessor principal,
            TimeProvider clock,
            IStringLocalizer localizer,
            ILogger<MediaStore<TUploadRecord>> logger,
            IOptions<BlobKeyOptions>? blobKeyOptions = null)
        {
            _services = services;
            _scopes = scopes;
            _options = options.Value;
            _blobKeyOptions = blobKeyOptions?.Value ?? BlobKeyOptions.Default;
            _principal = principal;
            _clock = clock;
            _localizer = localizer;
            _logger = logger;
        }

        /// <inheritdoc/>
        public async Task<StoredMedia> PutAsync(
            byte[] bytes,
            MediaColumn column,
            string? name = null,
            string? targetFormat = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(bytes);
            ArgumentNullException.ThrowIfNull(column);

            // Before the rule, so a picture over a limit never reaches a decoder.
            RefuseOverLimits(bytes);

            (byte[] stored, string mediaType) = await PassUploadRuleAsync(bytes, column, targetFormat, cancellationToken);

            // Again after the rule, since a conversion can make a file larger.
            RefuseOverLimits(stored);

            string extension = MediaFormats.ExtensionOf(mediaType) ?? throw UnknownFormat();

            string hash = Convert.ToHexStringLower(SHA256.HashData(stored));
            string key = BlobKeyConventions.BuildContentKey(column.KeyPrefix, name, hash, extension, _blobKeyOptions);

            IFileManager storage = (IFileManager)_services.GetRequiredService(column.Storage);
            string address = storage.AddressOf(key);

            await PutOnceAsync(storage, key, address, stored, hash, column.Bucket, cancellationToken);

            ImageSize? size = SizeOf(stored);
            return new StoredMedia(address, size?.Width, size?.Height);
        }

        /// <inheritdoc/>
        public async Task SweepAsync(CancellationToken cancellationToken = default)
        {
            IApplicationDbContext context = _services.GetRequiredService<IApplicationDbContext>();
            IMediaAddressHolders holders = _services.GetRequiredService<IMediaAddressHolders>();
            DateTime now = _clock.GetUtcNow().UtcDateTime;

            foreach ((Type storageType, TimeSpan wait) in _options.Waits)
            {
                string bucket = MediaBuckets.NameOf(storageType);
                DateTime cutoff = now - wait;
                IFileManager storage = (IFileManager)_services.GetRequiredService(storageType);

                List<TUploadRecord> due = await context.DbSet<TUploadRecord>()
                    .AsNoTracking()
                    .Where(record => record.Bucket == bucket && record.Status == UploadStatusCodes.Pending && record.UploadedAt < cutoff)
                    .ToListAsync(cancellationToken);

                int deleted = 0, held = 0, failed = 0;
                foreach (TUploadRecord record in due)
                {
                    try
                    {
                        if (await holders.IsHeldAsync(record.Address, cancellationToken))
                        {
                            await MarkUsedAsync(context, record.Address, cancellationToken);
                            held++;
                        }
                        else if (await DeletePendingAsync(context, storage, record, cancellationToken))
                        {
                            deleted++;
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        // One record's failure stops neither the night's other records nor the other buckets.
                        _logger.LogError(ex, "Media sweep of {Bucket}: the pending upload {Address} failed; the next sweep tries it again.", bucket, record.Address);
                        failed++;
                    }
                }

                if (deleted + held + failed > 0)
                    _logger.LogInformation(
                        "Media sweep of {Bucket}: deleted {Deleted} pending upload(s) older than {Wait}, marked {Held} held one(s) used, {Failed} failed.",
                        bucket, deleted, wait, held, failed);
            }
        }

        private static Task MarkUsedAsync(IApplicationDbContext context, string address, CancellationToken cancellationToken) =>
            context.DbSet<TUploadRecord>()
                .Where(record => record.Address == address)
                .ExecuteUpdateAsync(set => set.SetProperty(record => record.Status, UploadStatusCodes.Used), cancellationToken);

        /// <summary>
        /// Deletes the record, and only while it is still pending, then the file: a save that marked the address used
        /// since the sweep read it keeps its file. When the file's delete fails, the record is written back, so no
        /// file is left without a record, which only a listing could find.
        /// </summary>
        /// <returns>Whether the record was still pending, and so the file was deleted.</returns>
        private static async Task<bool> DeletePendingAsync(
            IApplicationDbContext context, IFileManager storage, TUploadRecord record, CancellationToken cancellationToken)
        {
            string address = record.Address;
            int claimed = await context.DbSet<TUploadRecord>()
                .Where(pending => pending.Address == address && pending.Status == UploadStatusCodes.Pending)
                .ExecuteDeleteAsync(cancellationToken);
            if (claimed == 0)
                return false;

            try
            {
                await storage.DeleteAsync(address);
            }
            catch
            {
                context.DbSet<TUploadRecord>().Add(record);
                await context.SaveChangesAsync(CancellationToken.None);
                context.ChangeTracker.Clear();
                throw;
            }

            return true;
        }

        private void RefuseOverLimits(byte[] bytes)
        {
            if (ImageSignatures.FormatOf(bytes) == null)
                return; // The limits are a raster picture's: a video, a PDF or an SVG passes.

            if (_options.MaxImageBytes is long maxBytes && bytes.LongLength > maxBytes)
                throw Refusal(_localizer.TranslateOrFallback("FileSizeExceeded",
                    "File size must not exceed {0} MB.", FormatMillions(maxBytes)));

            if (_options.MaxImagePixels is long maxPixels)
            {
                ImageSize size;
                try
                {
                    size = ImageReader.Identify(bytes).Size;
                }
                catch (ImageRefusedException ex)
                {
                    // A header the reader cannot read gives no pixel count, so the picture cannot pass the limit.
                    throw Refusal(ex.Message);
                }

                if ((long)size.Width * size.Height > maxPixels)
                    throw Refusal(_localizer.TranslateOrFallback("UploadImagePixelsExceeded",
                        "The picture has more than {0} MP (megapixels).", FormatMillions(maxPixels)));
            }
        }

        private async Task<(byte[] Bytes, string MediaType)> PassUploadRuleAsync(
            byte[] bytes, MediaColumn column, string? targetFormat, CancellationToken cancellationToken)
        {
            if (_options.UploadRule == null)
            {
                string mediaType = MediaFormats.DetectMediaType(bytes) ?? throw UnknownFormat();
                return (bytes, mediaType);
            }

            UploadRuleResult result;
            try
            {
                result = await _options.UploadRule(new UploadRuleInput(bytes, column.AcceptedFileTypes, targetFormat), cancellationToken);
            }
            catch (ImageRefusedException ex)
            {
                // An image refusal anywhere in an upload is the caller's to fix: a 422, never a 500.
                throw Refusal(ex.Message);
            }

            if (result.Refusal != null)
                throw Refusal(result.Refusal);

            return (result.Bytes!, result.MediaType!);
        }

        /// <summary>
        /// Puts the file unless its record or its key says it is there, then writes its pending record. Both in a
        /// scope of their own: the record must outlive a save that fails after the put, or its file would leak.
        /// </summary>
        private async Task PutOnceAsync(
            IFileManager storage, string key, string address, byte[] bytes, string hash, string bucket, CancellationToken cancellationToken)
        {
            using IServiceScope scope = _scopes.CreateScope();
            IApplicationDbContext context = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();

            if (await context.DbSet<TUploadRecord>().AnyAsync(record => record.Address == address, cancellationToken))
                return; // Its file is there: the sweep and the save delete a record with its file.

            if (!await storage.ExistsAsync(key))
            {
                using MemoryStream content = new(bytes, writable: false);
                await storage.PutAsync(key, content);
            }

            context.DbSet<TUploadRecord>().Add(new TUploadRecord
            {
                Address = address,
                Hash = hash,
                Bucket = bucket,
                UploadedBy = _principal.Current.PrincipalId,
                UploadedAt = _clock.GetUtcNow().UtcDateTime,
                Status = UploadStatusCodes.Pending,
            });

            try
            {
                await context.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (UniqueViolation.Is(ex))
            {
                // A second Put of the same bytes and name raced this one, and its record stands.
            }
        }

        /// <summary>The picture's size from its header, or null for bytes that are no image the reader can read.</summary>
        private static ImageSize? SizeOf(byte[] bytes)
        {
            if (ImageSignatures.FormatOf(bytes) == null)
                return null;
            try
            {
                return ImageReader.Identify(bytes).Size;
            }
            catch (ImageRefusedException)
            {
                return null;
            }
        }

        private static string FormatMillions(long value) =>
            (value / 1_000_000m).ToString("0.##", CultureInfo.InvariantCulture);

        private SpiderlyValidationException UnknownFormat() =>
            Refusal(_localizer.TranslateOrFallback("UploadFormatUnknown", "The file's format is unknown."));

        private static SpiderlyValidationException Refusal(string message) =>
            new(new Dictionary<string, string[]> { [Helper.UploadedFileFieldPointer] = [message] });
    }
}
