using Spiderly.Shared.Media;

namespace Spiderly.Shared.Interfaces
{
    /// <summary>
    /// The media store: the one way to put a file that a row holds. The generated <c>AddEntityServices</c> of an app
    /// with a blob column registers it, and <c>spiderly.AddMediaStore&lt;TUploadRecord, TAddressHolders&gt;()</c> gives
    /// it the Upload records. A file that no row holds goes through the plain put, <see cref="IFileManager.PutAsync"/>,
    /// instead.
    /// </summary>
    public interface IMediaStore
    {
        /// <summary>
        /// Puts <paramref name="bytes"/> for <paramref name="column"/> at their final address, and answers the address,
        /// the width and the height.
        /// <list type="number">
        /// <item>A raster picture over <see cref="MediaStoreOptions.MaxImagePixels"/> or
        /// <see cref="MediaStoreOptions.MaxImageBytes"/>, read from its header with no decode, is refused.</item>
        /// <item>The app's <see cref="MediaStoreOptions.UploadRule"/> passes the bytes; without one they stay as they
        /// are. The size limits run again on its answer.</item>
        /// <item>The column's own check (<see cref="MediaColumn.Check"/>) reads the stored bytes, and may refuse them.
        /// A raster picture whose header the image reader cannot read is refused.</item>
        /// <item>The key is <c>{prefix}/{slug(name)}-{16 hex of SHA-256}.{ext}</c>, or <c>{prefix}/{16 hex}.{ext}</c>
        /// without a name. The extension comes from the stored format, never from a file name.</item>
        /// <item>The file is put once: a key that exists is not put again.</item>
        /// <item>A pending <see cref="IUploadRecord"/> is written, in its own scope, so it outlives a failed save
        /// and the sweep deletes the file. An address that has a record keeps its status. An app without Upload
        /// records gets no record.</item>
        /// </list>
        /// </summary>
        /// <param name="bytes">The file's bytes.</param>
        /// <param name="column">The blob column the file is for.</param>
        /// <param name="name">Text for a readable address, such as the row's display name; null for the hash alone.</param>
        /// <param name="targetFormat">A media type the rule makes the bytes, such as <c>image/jpeg</c>; null to let the rule choose.</param>
        /// <param name="cancellationToken">Cancels the put.</param>
        /// <exception cref="Exceptions.SpiderlyValidationException">A 422 at <c>/file</c>: a size limit, the rule's
        /// refusal, the column's check, an image the rule or the reader cannot read, or bytes of no format the store
        /// knows.</exception>
        Task<StoredMedia> PutAsync(
            byte[] bytes,
            MediaColumn column,
            string? name = null,
            string? targetFormat = null,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Every step of <see cref="PutAsync"/> that writes nothing: the limits, the rule, the column's check and the
        /// key. It answers the address a Put of the same bytes and name gets, and puts no file and writes no record.
        /// </summary>
        /// <exception cref="Exceptions.SpiderlyValidationException">The refusals of <see cref="PutAsync"/>.</exception>
        Task<StoredMedia> DryRunPutAsync(
            byte[] bytes,
            MediaColumn column,
            string? name = null,
            string? targetFormat = null,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// The nightly sweep. For each bucket with a wait (<see cref="MediaStoreOptions.SetWait{TStorage}"/>), each
        /// pending record older than the wait: a held address (<see cref="IMediaAddressHolders"/>) becomes used, any
        /// other is deleted with its file. A bucket with no wait gets no sweep. It never lists a bucket.
        /// </summary>
        Task SweepAsync(CancellationToken cancellationToken = default);
    }
}
