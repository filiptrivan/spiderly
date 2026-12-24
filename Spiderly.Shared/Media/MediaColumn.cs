using Spiderly.Shared.Interfaces;

namespace Spiderly.Shared.Media
{
    /// <summary>
    /// A blob column, as the media store needs it: where its files go and what it accepts.
    /// </summary>
    /// <param name="KeyPrefix">The leading path of each key, <c>{Entity}/{Property}</c> unless the column's
    /// <c>[…Storage(KeyPrefix = "…")]</c> sets another.</param>
    /// <param name="Storage">The column's <see cref="IFileManager"/> type, such as <c>S3PublicStorageService</c>,
    /// resolved from the container.</param>
    /// <param name="AcceptedFileTypes">The column's <c>[AcceptedFileTypes]</c>, which the Upload rule names in a refusal.</param>
    /// <param name="Check">The column's own check of the stored bytes, after the Upload rule, such as a banner's aspect
    /// ratio; null for none.</param>
    public sealed record MediaColumn(string KeyPrefix, Type Storage, IReadOnlyList<string> AcceptedFileTypes, MediaColumnCheck? Check = null)
    {
        /// <summary>The bucket's name in an <see cref="IUploadRecord"/>: the storage type's name without <c>Service</c>.</summary>
        public string Bucket => MediaBuckets.NameOf(Storage);
    }

    /// <summary>
    /// A column's own check of the bytes the media store stores, after the Upload rule. A refusal throws: a
    /// <see cref="Exceptions.BusinessException"/> or an <see cref="Exceptions.ImageRefusedException"/> becomes a 422 at
    /// <c>/file</c>, and a <see cref="Exceptions.SpiderlyValidationException"/> passes as it is.
    /// </summary>
    /// <param name="bytes">The bytes to store.</param>
    /// <param name="mediaType">Their media type, such as <c>image/jpeg</c>.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <example>
    /// <code>
    /// MediaColumnCheck wide = (bytes, mediaType, _) =&gt;
    ///     ImageReader.Identify(bytes).Size.Width &lt; 1200 ? throw new BusinessException("Too narrow.") : Task.CompletedTask;
    /// </code>
    /// </example>
    public delegate Task MediaColumnCheck(byte[] bytes, string mediaType, CancellationToken cancellationToken);

    /// <summary>A file the media store put.</summary>
    /// <param name="Address">The address a row stores: a URL for a public bucket, the key for a private one.</param>
    /// <param name="Width">The picture's width in pixels, or null for a file that is no image.</param>
    /// <param name="Height">The picture's height in pixels, or null for a file that is no image.</param>
    public sealed record StoredMedia(string Address, int? Width, int? Height);

    /// <summary>The bucket names of the media store.</summary>
    public static class MediaBuckets
    {
        /// <summary>
        /// The bucket name of a storage type: its name without a <c>Service</c> suffix, so
        /// <c>S3PublicStorageService</c> is <c>S3PublicStorage</c>, the attribute a column carries.
        /// </summary>
        public static string NameOf(Type storage)
        {
            ArgumentNullException.ThrowIfNull(storage);
            if (!typeof(IFileManager).IsAssignableFrom(storage))
                throw new ArgumentException($"{storage.Name} is no {nameof(IFileManager)}.", nameof(storage));

            return storage.Name.EndsWith("Service", StringComparison.Ordinal) ? storage.Name[..^"Service".Length] : storage.Name;
        }
    }
}
