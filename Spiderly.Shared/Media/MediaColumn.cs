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
    public sealed record MediaColumn(string KeyPrefix, Type Storage, IReadOnlyList<string> AcceptedFileTypes)
    {
        /// <summary>The bucket's name in an <see cref="IUploadRecord"/>: the storage type's name without <c>Service</c>.</summary>
        public string Bucket => MediaBuckets.NameOf(Storage);
    }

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
