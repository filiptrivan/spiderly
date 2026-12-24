namespace Spiderly.Shared.Interfaces
{
    /// <summary>
    /// Storage adapter for per-property blobs. All methods take the property's <c>keyPrefix</c> —
    /// <c>{EntityName}/{PropertyName}</c> by default, overridable per property via
    /// <c>[…Storage(KeyPrefix = "…")]</c>. The prefix is the listing scope for cleanup and
    /// promotion, which is why it must be unique per blob property (enforced at generation time).
    /// </summary>
    public interface IFileManager
    {
        /// <summary>
        /// The plain put: writes <paramref name="content"/> at <paramref name="key"/>, the key the caller gives, and
        /// answers its address (<see cref="AddressOf"/>). It runs no Upload rule and writes no Upload record, so
        /// nothing ever deletes the file by itself: use it for a file that no row holds (an email's picture, a job's
        /// output). A file a row holds goes through <c>IMediaStore.PutAsync</c>, which puts through this. A file
        /// already at <paramref name="key"/> is replaced. The content type comes from the key's extension.
        /// </summary>
        Task<string> PutAsync(string key, Stream content);

        /// <summary>
        /// The address a row stores for <paramref name="key"/>: the public URL for a public bucket, the key itself
        /// for a private bucket or the disk.
        /// </summary>
        string AddressOf(string key);

        /// <summary>
        /// The key of <paramref name="address"/> when it is on this storage's host, as <see cref="AddressOf"/> makes
        /// it; null for an address on another host. It reads no storage.
        /// </summary>
        string? KeyOf(string address);

        /// <summary>Whether a file is at <paramref name="key"/>: one HEAD, never a listing.</summary>
        Task<bool> ExistsAsync(string key);

        /// <summary>
        /// Deletes the one file at <paramref name="address"/> (as <see cref="AddressOf"/> answers it). A missing file
        /// is no error. It never lists the bucket.
        /// </summary>
        Task DeleteAsync(string address);

        /// <summary>
        /// Uploads and returns the newly generated file name (key, or URL for public providers).
        /// <paramref name="descriptiveName"/> — when the owning entity can supply one — becomes
        /// the slugified, human/SEO-readable part of the key (see <c>BlobKeyConventions</c>).
        /// </summary>
        Task<string> UploadFileAsync(string fileName, string keyPrefix, string objectId, Stream content, string? descriptiveName = null, string? newFileName = null);

        /// <summary>
        /// Deletes every blob under <c>{keyPrefix}/{objectId}/</c> except the active one.
        /// Authorization happens in the generated save flow before this is called.
        /// </summary>
        Task DeleteNonActiveBlobs(string? activeBlobName, string keyPrefix, string objectId);

        /// <summary>
        /// Deletes every editor-image blob under <c>{keyPrefix}/{objectId}/</c> whose URL no
        /// longer appears in the saved HTML.
        /// </summary>
        Task DeleteNonActiveEditorImages(List<string> activeImageUrls, string keyPrefix, string objectId);

        /// <summary>
        /// Null when the blob no longer exists in storage (see <c>S3PublicStorageService</c>);
        /// disk/private implementations throw instead.
        /// </summary>
        Task<string?> GetFileDataAsync(string key);

        /// <summary>
        /// Moves a blob that was uploaded to the temporary staging prefix to its permanent
        /// entity-scoped path. Called by the generated save flow once the entity has a real id —
        /// the first moment a trusted <paramref name="descriptiveName"/> exists, which is why the
        /// promoted key (not the staged one) carries the slug. Returns the new key (or url for
        /// providers that return urls). If the supplied <paramref name="currentKeyOrUrl"/> is not
        /// under the staging prefix the value is returned unchanged.
        /// <para>
        /// Implementations must delegate the decision to
        /// <c>BlobKeyConventions.TryBuildPromotedKeyAsync</c> rather than re-deriving it. That is
        /// what guarantees <paramref name="resolveDescriptiveName"/> — a factory, not a value — is
        /// awaited ONLY when a promotion actually happens, so the common no-staged-upload save
        /// never pays the consumer's descriptive-name lookup (typically a DB query).
        /// </para>
        /// </summary>
        Task<string> MoveBlobToEntityPathAsync(string currentKeyOrUrl, string keyPrefix, string objectId, Func<Task<string>>? resolveDescriptiveName = null);
    }
}
