using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Spiderly.Shared.Helpers
{
    /// <summary>
    /// Provider-neutral conventions for blob storage keys. The media store's key is
    /// <see cref="BuildContentKey"/>: <c>{KeyPrefix}/{slug}-{16 hex}.{ext}</c>, where <c>{KeyPrefix}</c> defaults to
    /// <c>{EntityName}/{PropertyName}</c> and is overridable per property via <c>[…Storage(KeyPrefix = "…")]</c>.
    /// Naming policy (slug folding, length cap) is <see cref="BlobKeyOptions"/>.
    /// </summary>
    public static class BlobKeyConventions
    {
        /// <summary>
        /// The folder Spiderly before 21 staged a new row's upload in, <c>{KeyPrefix}/_tmp/{guid}/</c>. Its files are
        /// no longer moved by a save, so a save refuses such an address (<see cref="IsRetiredStagingKey"/>).
        /// </summary>
        private const string RetiredStagingSegment = "_tmp";

        /// <summary>
        /// Folds an arbitrary descriptive name (an upload's <c>name</c>, such as a row's display name) into a key-safe ASCII slug:
        /// lowercase, digits and dashes only, diacritics transliterated (<c>š→s</c>, <c>ü→u</c>,
        /// plus <see cref="BlobKeyOptions.Transliterations"/>), separator runs collapsed, and
        /// capped at <see cref="BlobKeyOptions.MaxSlugLength"/> on a word boundary. Returns
        /// <c>null</c> when nothing usable remains — callers must treat that as "no descriptive
        /// segment", never emit an empty one.
        /// <para>
        /// A consumer that sets <see cref="BlobKeyOptions.Slugifier"/> replaces all of the above;
        /// see that property for what is still enforced on the result.
        /// </para>
        /// </summary>
        public static string? SlugifyDescriptiveName(string? descriptiveName, BlobKeyOptions? options = null)
        {
            options ??= BlobKeyOptions.Default;

            if (string.IsNullOrWhiteSpace(descriptiveName))
                return null;

            if (options.Slugifier != null)
                return SanitizeCustomSlug(options.Slugifier(descriptiveName!));

            // FormD splits accented letters into base char + combining mark; skipping the marks
            // folds š→s, č→c, ž→z, ü→u, é→e. Single-code-point letters need the table above.
            string normalized = descriptiveName!.Normalize(NormalizationForm.FormD);

            StringBuilder builder = new(normalized.Length);
            foreach (char c in normalized)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                    continue;

                if (char.IsAsciiLetterOrDigit(c))
                    builder.Append(char.ToLowerInvariant(c));
                else if (options.Transliterations.TryGetValue(c, out string? transliterated))
                    // Lowercased here, not trusted from the table: the slug contract is lowercase
                    // ASCII, and a consumer correcting one mapping should not have to know that.
                    builder.Append(transliterated!.ToLowerInvariant());
                else if (builder.Length > 0 && builder[^1] != '-')
                    builder.Append('-'); // any other char is a separator; leading/doubled runs never start
            }

            // TrimEnd before the cap too: a trailing non-alphanumeric already appended a separator.
            string slug = builder.ToString().TrimEnd('-');

            if (options.MaxSlugLength > 0 && slug.Length > options.MaxSlugLength)
                slug = CapOnWordBoundary(slug, options.MaxSlugLength);

            return slug.Length == 0 ? null : slug;
        }

        /// <summary>
        /// The key prefix a property gets when it declares no custom <c>KeyPrefix</c>. Single home
        /// of the default convention, so consumers that need the prefix as a runtime value never
        /// re-spell it (a second spelling drifts silently — it produces a valid but wrong key).
        /// </summary>
        public static string DefaultKeyPrefix(string entityName, string propertyName, bool isEditorImagePath = false) =>
            isEditorImagePath
                ? $"{entityName}/{propertyName}Image"
                : $"{entityName}/{propertyName}";

        /// <summary>
        /// The hex characters of the SHA-256 in a content key (<see cref="BuildContentKey"/>): 64 bits, so two
        /// different files of one prefix and name share a key about once in 2^32 files.
        /// </summary>
        public const int ContentHashLength = 16;

        /// <summary>
        /// The key of the media store (<c>IMediaStore.PutAsync</c>): <c>{keyPrefix}/{slug}-{16 hex}.{extension}</c>,
        /// or <c>{keyPrefix}/{16 hex}.{extension}</c> when <paramref name="name"/> gives no slug. The hex is the start of
        /// <paramref name="sha256Hex"/>, the hash of the stored bytes, so the same bytes and name give the same key, and
        /// new bytes a new key (the immutable cache stays right). It holds no row id and no <c>_tmp</c>. The slug is
        /// <see cref="SlugifyDescriptiveName"/>'s, under <paramref name="options"/>.
        /// </summary>
        /// <param name="keyPrefix">The column's prefix.</param>
        /// <param name="name">Text for a readable key, such as the row's display name, or null.</param>
        /// <param name="sha256Hex">The lower-case hex SHA-256 of the stored bytes.</param>
        /// <param name="extension">The stored format's extension, without its dot.</param>
        /// <param name="options">The slug options; <see cref="BlobKeyOptions.Default"/> when null.</param>
        public static string BuildContentKey(string keyPrefix, string? name, string sha256Hex, string extension, BlobKeyOptions? options = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(keyPrefix);
            ArgumentException.ThrowIfNullOrWhiteSpace(extension);
            if (sha256Hex == null || sha256Hex.Length < ContentHashLength)
                throw new ArgumentException($"The hash must hold at least {ContentHashLength} hex characters.", nameof(sha256Hex));

            string hash = sha256Hex[..ContentHashLength];
            string? slug = SlugifyDescriptiveName(name, options);
            string fileSegment = slug == null ? hash : $"{slug}-{hash}";

            return $"{keyPrefix.TrimEnd('/')}/{fileSegment}.{extension}";
        }

        /// <summary>
        /// Whether <paramref name="key"/> lies in a <c>_tmp</c> folder, where Spiderly before 21 staged a new row's
        /// upload. A save refuses it with "upload again".
        /// </summary>
        public static bool IsRetiredStagingKey(string key)
        {
            ArgumentNullException.ThrowIfNull(key);
            return key.Split('/').SkipLast(1).Contains(RetiredStagingSegment, StringComparer.Ordinal);
        }

        /// <summary>
        /// The key of an address of a storage whose address is its key (a private bucket, the disk): the address
        /// itself, or null for a URL, a rooted path or a path that leaves the storage (<c>..</c>).
        /// </summary>
        public static string? KeyOfKeyAddress(string address)
        {
            ArgumentNullException.ThrowIfNull(address);
            if (address.Length == 0 || address.Contains("://", StringComparison.Ordinal) || address.StartsWith('/') || address.StartsWith('\\'))
                return null;

            return address.Split('/', '\\').Contains("..") ? null : address;
        }

        /// <summary>
        /// Truncates to <see cref="MaxSlugLength"/> at the last word boundary rather than
        /// mid-word: a cut like <c>…-odvijac-sa-dve-baterij</c> reads as a typo in a public URL.
        /// Falls back to a hard cut when the first word alone exceeds the cap.
        /// </summary>
        private static string CapOnWordBoundary(string slug, int maxSlugLength)
        {
            string capped = slug[..maxSlugLength];

            // The cap landing exactly on a separator means the last kept word is already whole —
            // trimming back to the previous dash would drop a word that fit.
            if (slug[maxSlugLength] == '-')
                return capped;

            int lastSeparator = capped.LastIndexOf('-');

            return lastSeparator > 0 ? capped[..lastSeparator] : capped;
        }

        /// <summary>
        /// The only thing enforced on a custom <see cref="BlobKeyOptions.Slugifier"/>'s output:
        /// it must stay a single path segment. Either separator would move the blob outside its
        /// column's prefix, and on disk-backed storage a <c>..</c> segment escapes the root
        /// entirely. Everything else is the consumer's business.
        /// </summary>
        private static string? SanitizeCustomSlug(string? slug)
        {
            if (string.IsNullOrWhiteSpace(slug))
                return null;

            string sanitized = slug!.Replace('/', '-').Replace('\\', '-');

            // A dot-only result would name a relative directory rather than a file.
            return sanitized.All(c => c == '.') ? null : sanitized;
        }
    }
}
