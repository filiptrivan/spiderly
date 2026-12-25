namespace Spiderly.Shared.Interfaces
{
    /// <summary>
    /// Storage adapter for per-property blobs. It never lists a bucket: a file a row holds goes in through
    /// <c>IMediaStore.PutAsync</c> and out through the save's file step, one key at a time.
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
        /// Null when the blob no longer exists in storage (see <c>S3PublicStorageService</c>);
        /// disk/private implementations throw instead.
        /// </summary>
        Task<string?> GetFileDataAsync(string key);
    }
}
