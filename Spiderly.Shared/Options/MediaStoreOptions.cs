using Spiderly.Shared.Interfaces;
using Spiderly.Shared.Media;

namespace Spiderly.Shared
{
    /// <summary>
    /// The app's values for the media store (<see cref="IMediaStore"/>), set in
    /// <c>spiderly.AddMediaStore&lt;TUploadRecord, TAddressHolders&gt;(options =&gt; …)</c>. Spiderly holds no default for
    /// any of them, as Rails Active Storage holds none: without a limit Put refuses no size, without a rule the bytes
    /// stay as they are, and a bucket without a wait gets no sweep. A value the same for every app, such as the key's
    /// 16 hex, is Spiderly's and is not here.
    /// </summary>
    /// <example>
    /// <code>
    /// spiderly.AddMediaStore&lt;UploadRecord, AddressHolders&gt;(media =&gt;
    /// {
    ///     media.MaxImagePixels = 64_000_000;
    ///     media.MaxImageBytes = 16_000_000;
    ///     media.SetWait&lt;S3PublicStorageService&gt;(TimeSpan.FromDays(30));
    ///     media.UploadRule = MyUploadRule.RunAsync;
    /// });
    /// </code>
    /// </example>
    public sealed class MediaStoreOptions
    {
        private readonly Dictionary<Type, TimeSpan> _waits = new();

        /// <summary>The app's Upload rule, or null to keep the bytes as they are.</summary>
        public UploadRule? UploadRule { get; set; }

        /// <summary>The most pixels (width × height) of a raster picture, or null for no limit.</summary>
        public long? MaxImagePixels { get; set; }

        /// <summary>The most bytes of a raster picture, or null for no limit.</summary>
        public long? MaxImageBytes { get; set; }

        /// <summary>The wait of each bucket that gets a sweep, by its storage type.</summary>
        public IReadOnlyDictionary<Type, TimeSpan> Waits => _waits;

        /// <summary>
        /// Sets how long a pending Upload in the bucket of <typeparamref name="TStorage"/> waits for a save before the
        /// sweep deletes it.
        /// </summary>
        public MediaStoreOptions SetWait<TStorage>(TimeSpan wait) where TStorage : IFileManager
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(wait, TimeSpan.Zero);
            _waits[typeof(TStorage)] = wait;
            return this;
        }
    }
}
