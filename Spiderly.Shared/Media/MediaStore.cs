using System.Globalization;
using System.Security.Cryptography;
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
    /// The media store. The generated <c>AddEntityServices</c> of an app with a blob column registers it as
    /// <see cref="IMediaStore"/>, and <c>spiderly.AddMediaStore&lt;TUploadRecord, TAddressHolders&gt;()</c> gives it the
    /// app's Upload records (<see cref="IUploadRecords"/>). Without them it writes no record, and the sweep has nothing
    /// to read.
    /// </summary>
    public sealed class MediaStore : IMediaStore
    {
        private readonly IServiceProvider _services;
        private readonly IServiceScopeFactory _scopes;
        private readonly MediaStoreOptions _options;
        private readonly BlobKeyOptions _blobKeyOptions;
        private readonly ISpiderlyPrincipalAccessor _principal;
        private readonly TimeProvider _clock;
        private readonly IStringLocalizer _localizer;
        private readonly ILogger<MediaStore> _logger;

        /// <summary>Creates the media store over the request's container and the app's values.</summary>
        public MediaStore(
            IServiceProvider services,
            IServiceScopeFactory scopes,
            ISpiderlyPrincipalAccessor principal,
            TimeProvider clock,
            IStringLocalizer localizer,
            ILogger<MediaStore> logger,
            IOptions<MediaStoreOptions>? options = null,
            IOptions<BlobKeyOptions>? blobKeyOptions = null)
        {
            _services = services;
            _scopes = scopes;
            _options = options?.Value ?? new MediaStoreOptions();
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
            Prepared prepared = await PrepareAsync(bytes, column, name, targetFormat, cancellationToken);

            await PutOnceAsync(prepared, column.Bucket, cancellationToken);

            return prepared.Media;
        }

        /// <inheritdoc/>
        public async Task<StoredMedia> DryRunPutAsync(
            byte[] bytes,
            MediaColumn column,
            string? name = null,
            string? targetFormat = null,
            CancellationToken cancellationToken = default)
        {
            Prepared prepared = await PrepareAsync(bytes, column, name, targetFormat, cancellationToken);
            return prepared.Media;
        }

        /// <inheritdoc/>
        public async Task SweepAsync(CancellationToken cancellationToken = default)
        {
            IUploadRecords? records = _services.GetService<IUploadRecords>();
            if (records == null)
                return; // No Upload record, so nothing is pending.

            IMediaAddressHolders holders = _services.GetRequiredService<IMediaAddressHolders>();
            DateTime now = _clock.GetUtcNow().UtcDateTime;

            foreach ((Type storageType, TimeSpan wait) in _options.Waits)
            {
                string bucket = MediaBuckets.NameOf(storageType);
                IFileManager storage = (IFileManager)_services.GetRequiredService(storageType);

                List<string> due = await records.PendingBeforeAsync(bucket, now - wait, cancellationToken);

                int deleted = 0, held = 0, failed = 0;
                foreach (string address in due)
                {
                    try
                    {
                        if (await holders.IsHeldAsync(address, cancellationToken))
                        {
                            await records.MarkUsedAsync([address], cancellationToken);
                            held++;
                        }
                        else if (await records.DeleteWithFileAsync(storage, address, onlyPending: true, cancellationToken))
                        {
                            deleted++;
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        // One record's failure stops neither the night's other records nor the other buckets.
                        _logger.LogError(ex, "Media sweep of {Bucket}: the pending upload {Address} failed; the next sweep tries it again.", bucket, address);
                        failed++;
                    }
                }

                if (deleted + held + failed > 0)
                    _logger.LogInformation(
                        "Media sweep of {Bucket}: deleted {Deleted} pending upload(s) older than {Wait}, marked {Held} held one(s) used, {Failed} failed.",
                        bucket, deleted, wait, held, failed);
            }
        }

        /// <summary>The bytes to store, their key and address, and the answer: every step of a Put before it writes.</summary>
        private async Task<Prepared> PrepareAsync(
            byte[] bytes, MediaColumn column, string? name, string? targetFormat, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(bytes);
            ArgumentNullException.ThrowIfNull(column);

            // Before the rule, so a picture over a limit never reaches a decoder.
            RefuseOverLimits(bytes);

            (byte[] stored, string mediaType) = await PassUploadRuleAsync(bytes, column, targetFormat, cancellationToken);

            // Again after the rule, since a conversion can make a file larger.
            RefuseOverLimits(stored);

            string extension = MediaFormats.ExtensionOf(mediaType) ?? throw UnknownFormat();
            ImageSize? size = SizeOf(stored, mediaType);

            if (column.Check != null)
                await RefuseAtFileAsync(() => column.Check(stored, mediaType, cancellationToken));

            string hash = Convert.ToHexStringLower(SHA256.HashData(stored));
            string key = BlobKeyConventions.BuildContentKey(column.KeyPrefix, name, hash, extension, _blobKeyOptions);

            IFileManager storage = (IFileManager)_services.GetRequiredService(column.Storage);
            string address = storage.AddressOf(key);

            return new Prepared(storage, key, stored, hash, new StoredMedia(address, size?.Width, size?.Height));
        }

        private sealed record Prepared(IFileManager Storage, string Key, byte[] Bytes, string Hash, StoredMedia Media);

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
        private async Task PutOnceAsync(Prepared prepared, string bucket, CancellationToken cancellationToken)
        {
            using IServiceScope scope = _scopes.CreateScope();
            IUploadRecords? records = scope.ServiceProvider.GetService<IUploadRecords>();
            string address = prepared.Media.Address;

            if (records != null && await records.ExistsAsync(address, cancellationToken))
                return; // Its file is there: the sweep and the save delete a record with its file.

            if (!await prepared.Storage.ExistsAsync(prepared.Key))
            {
                using MemoryStream content = new(prepared.Bytes, writable: false);
                await prepared.Storage.PutAsync(prepared.Key, content);
            }

            if (records != null)
                await records.AddPendingAsync(
                    address, prepared.Hash, bucket, _principal.Current.PrincipalId, _clock.GetUtcNow().UtcDateTime, cancellationToken);
        }

        /// <summary>
        /// The picture's size from its header, or null for bytes that are no picture. A raster picture whose header
        /// the reader cannot read is refused: a stored raster picture always has a size. An SVG's size comes from its
        /// root's width and height or viewBox, null when it has neither.
        /// </summary>
        private ImageSize? SizeOf(byte[] bytes, string mediaType)
        {
            if (string.Equals(mediaType, "image/svg+xml", StringComparison.OrdinalIgnoreCase))
            {
                using MemoryStream svg = new(bytes, writable: false);
                (int width, int height) = Helper.GetSvgDimensions(svg);
                return width > 0 && height > 0 ? new ImageSize(width, height) : null;
            }

            if (ImageSignatures.FormatOf(bytes) == null)
                return null;
            try
            {
                return ImageReader.Identify(bytes).Size;
            }
            catch (ImageRefusedException ex)
            {
                throw Refusal(ex.Message);
            }
        }

        /// <summary>Runs a column's own check. Its image or business refusal is a 422 at <c>/file</c>, never a 500.</summary>
        private static async Task RefuseAtFileAsync(Func<Task> check)
        {
            try
            {
                await check();
            }
            catch (ImageRefusedException ex)
            {
                throw Refusal(ex.Message);
            }
            catch (BusinessException ex)
            {
                throw Refusal(ex.Message);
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
