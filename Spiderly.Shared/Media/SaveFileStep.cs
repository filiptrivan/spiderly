using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Spiderly.Shared.Exceptions;
using Spiderly.Shared.Extensions;
using Spiderly.Shared.Helpers;
using Spiderly.Shared.Interfaces;
using Spiderly.Shared.Localization;

namespace Spiderly.Shared.Media
{
    /// <summary>
    /// The save's file step: what a generated save and delete do with the addresses of the row's blob columns.
    /// <list type="number">
    /// <item><see cref="CheckAsync"/>, before the write and in a dry run: a changed address must be on its storage's
    /// host, and an address with no Upload record must answer a HEAD.</item>
    /// <item><see cref="WrittenAsync"/> and <see cref="EditorWrittenAsync"/>, in the save's transaction: each written
    /// address becomes used. <see cref="Replaced"/> and <see cref="RowDeleted"/> queue the deletes below.</item>
    /// <item>After the commit, the replaced file and each file of a deleted row go, with their Upload records, unless
    /// the holders function (<see cref="IMediaAddressHolders"/>) says a row holds the address.</item>
    /// </list>
    /// An app that registers no Upload record (<c>spiderly.AddMediaStore&lt;TUploadRecord, TAddressHolders&gt;()</c>)
    /// marks nothing, and HEADs each changed address. An app with no holders function deletes nothing. Registered by the
    /// generated <c>AddEntityServices</c> of an app with a blob column.
    /// </summary>
    public sealed class SaveFileStep
    {
        private readonly IApplicationDbContext _context;
        private readonly IUploadRecords? _records;
        private readonly IMediaAddressHolders? _holders;
        private readonly IStringLocalizer? _localizer;
        private readonly ILogger<SaveFileStep> _logger;

        /// <summary>Creates the step over the request's context, and the app's Upload records and holders function when it registers them.</summary>
        public SaveFileStep(IApplicationDbContext context, IServiceProvider services, ILogger<SaveFileStep> logger)
        {
            _context = context;
            _records = services.GetService<IUploadRecords>();
            _holders = services.GetService<IMediaAddressHolders>();
            _localizer = services.GetService<IStringLocalizer>();
            _logger = logger;
        }

        /// <summary>
        /// Checks the address a save writes in a blob column, when it differs from <paramref name="current"/>. A
        /// refusal goes in <paramref name="fieldErrors"/> under <paramref name="pointer"/>.
        /// <list type="bullet">
        /// <item>An address under the column's <c>_tmp/</c> prefix passes: the save moves it to its row's path. This
        /// lasts while the generated upload stages a new row's file there; Spiderly 21 refuses it with "upload
        /// again".</item>
        /// <item>Any other address must be on <paramref name="storage"/>'s host (<see cref="IFileManager.KeyOf"/>).</item>
        /// <item>An address with an Upload record passes. One without, such as an old address or a copy of another
        /// row's, must answer a HEAD (<see cref="IFileManager.ExistsAsync"/>).</item>
        /// </list>
        /// It writes nothing, so a dry run calls it too.
        /// </summary>
        /// <param name="storage">The column's storage.</param>
        /// <param name="keyPrefix">The column's key prefix, which holds its <c>_tmp/</c> folder.</param>
        /// <param name="current">The address the row holds now, or null for a new row.</param>
        /// <param name="written">The address the save writes.</param>
        /// <param name="pointer">The JSON Pointer of the column in the request body.</param>
        /// <param name="fieldErrors">Where a refusal goes.</param>
        /// <param name="cancellationToken">Cancels the check.</param>
        public async Task CheckAsync(
            IFileManager storage,
            string keyPrefix,
            string? current,
            string? written,
            string pointer,
            FieldErrors fieldErrors,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(storage);
            ArgumentNullException.ThrowIfNull(fieldErrors);
            if (string.IsNullOrEmpty(written) || written == current)
                return;

            string? key = storage.KeyOf(written);
            if (key != null && BlobKeyConventions.IsStagingKey(key, keyPrefix))
                return;

            if (key == null)
            {
                fieldErrors.Add(pointer, _localizer.TranslateOrFallback("FileAddressNotOnMediaHost",
                    "The file is not on the media host. Upload it again."));
                return;
            }

            if (_records != null && await _records.ExistsAsync(written, cancellationToken))
                return;

            if (!await storage.ExistsAsync(key))
                fieldErrors.Add(pointer, _localizer.TranslateOrFallback("FileAddressHasNoFile",
                    "No file is at this address. Upload it again."));
        }

        /// <summary>
        /// The save wrote <paramref name="written"/> in a blob column that held <paramref name="current"/>. Call it
        /// inside the save's transaction, after the row's write. When the two differ, the written address becomes used.
        /// </summary>
        public async Task WrittenAsync(string? current, string? written, CancellationToken cancellationToken = default)
        {
            if (written == current || string.IsNullOrEmpty(written))
                return;

            await MarkUsedAsync([written], cancellationToken);
        }

        /// <summary>
        /// The save replaced <paramref name="current"/> with <paramref name="written"/> in a blob column without
        /// <c>[RetainReplacedBlobs]</c>. Call it inside the save's transaction. After the commit the replaced file goes
        /// with its Upload record, unless a row holds it.
        /// </summary>
        public void Replaced(IFileManager storage, string? current, string? written)
        {
            ArgumentNullException.ThrowIfNull(storage);
            if (written != current)
                DeleteAfterCommit(storage, current);
        }

        /// <summary>
        /// The save wrote <paramref name="written"/> in an editor column that held <paramref name="current"/>. Call it
        /// inside the save's transaction, after the app's write hooks. When the HTML changed, each image address in it
        /// that is on <paramref name="storage"/>'s host becomes used. It checks no host and sends no HEAD, and it
        /// never deletes a file: an image the HTML drops stays.
        /// </summary>
        public async Task EditorWrittenAsync(
            IFileManager storage, string? current, string? written, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(storage);
            if (written == current)
                return;

            List<string> addresses = Helper.ExtractImageUrlsFromHtml(written)
                .Where(address => storage.KeyOf(address) != null)
                .Distinct()
                .ToList();
            await MarkUsedAsync(addresses, cancellationToken);
        }

        /// <summary>
        /// A delete removes a row that held <paramref name="address"/> in a blob column without
        /// <c>[RetainReplacedBlobs]</c>. Call it inside the delete's transaction. After the commit the file goes with
        /// its Upload record, unless a row holds it.
        /// </summary>
        public void RowDeleted(IFileManager storage, string? address)
        {
            ArgumentNullException.ThrowIfNull(storage);
            DeleteAfterCommit(storage, address);
        }

        private async Task MarkUsedAsync(IReadOnlyCollection<string> addresses, CancellationToken cancellationToken)
        {
            if (_records == null || addresses.Count == 0)
                return;

            await _records.MarkUsedAsync(addresses, cancellationToken);
        }

        private void DeleteAfterCommit(IFileManager storage, string? address)
        {
            // An address on another host names no file of ours, even when its path matches a key.
            if (string.IsNullOrEmpty(address) || storage.KeyOf(address) == null)
                return;

            _context.AfterCommit(() => DeleteUnheldAsync(storage, address));
        }

        /// <summary>
        /// Deletes the file and its record, unless a row holds the address. A failure leaves the record, so no file is
        /// left without one, and stops nothing: the save is committed.
        /// </summary>
        private async Task DeleteUnheldAsync(IFileManager storage, string address)
        {
            try
            {
                if (_holders == null || await _holders.IsHeldAsync(address, CancellationToken.None))
                    return;

                if (_records != null)
                    await _records.DeleteWithFileAsync(storage, address, onlyPending: false, CancellationToken.None);
                else
                    await storage.DeleteAsync(address);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "The save's file step could not delete the replaced file {Address}; the file stays.", address);
            }
        }
    }
}
