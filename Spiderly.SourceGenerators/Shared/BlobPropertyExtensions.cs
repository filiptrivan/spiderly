using Spiderly.SourceGenerators.Models;
using System.Collections.Generic;
using System.Linq;

namespace Spiderly.SourceGenerators.Shared
{
    /// <summary>
    /// Reads a blob property's storage, its file limits and its key prefix.
    /// </summary>
    public static class BlobPropertyExtensions
    {
        /// <summary>
        /// A property is a blob when it carries any attribute whose simple name ends with
        /// <c>"Storage"</c> — the convention shared by all subclasses of
        /// <see cref="Spiderly.Shared.Attributes.Entity.StorageAttribute"/> (built-in
        /// <c>[DiskStorage]</c>, <c>[S3PublicStorage]</c>, <c>[S3PrivateStorage]</c>, and any
        /// custom subclass a consumer ships).
        /// </summary>
        public static bool IsBlob(this SpiderlyProperty property)
        {
            return property.Attributes.Any(x => x.Name != null && x.Name.EndsWith("Storage"));
        }

        public static int GetImageWidth(this SpiderlyProperty property)
        {
            SpiderlyAttribute attribute = property.Attributes.FirstOrDefault(x => x.Name == "ImageWidth");

            if (attribute == null || string.IsNullOrEmpty(attribute.Value))
                return 0;

            int.TryParse(attribute.Value, out int width);
            return width;
        }

        public static int GetImageHeight(this SpiderlyProperty property)
        {
            SpiderlyAttribute attribute = property.Attributes.FirstOrDefault(x => x.Name == "ImageHeight");

            if (attribute == null || string.IsNullOrEmpty(attribute.Value))
                return 0;

            int.TryParse(attribute.Value, out int height);
            return height;
        }

        public static List<string>? GetAcceptedFileTypes(this SpiderlyProperty property)
        {
            SpiderlyAttribute attribute = property.Attributes.FirstOrDefault(x => x.Name == "AcceptedFileTypes");
            string? value = attribute?.Value;

            if (string.IsNullOrEmpty(value))
                return null;

            // netstandard2.0's BCL reference assembly carries no [NotNullWhen(false)] on IsNullOrEmpty,
            // so the guard above doesn't narrow 'value' for the compiler.
            return value!.Split(',').Select(x => x.Trim()).ToList();
        }

        /// <summary>
        /// True when the property opts out of save-time blob cleanup via
        /// <c>[RetainReplacedBlobs]</c> — copies of its URL outlive the entity's current value
        /// (order-line snapshots, emails), so replaced blobs must keep their bytes.
        /// </summary>
        public static bool HasRetainReplacedBlobsAttribute(this SpiderlyProperty property)
        {
            return property.Attributes.Any(x => x.Name == "RetainReplacedBlobs");
        }

        /// <summary>
        /// The custom <c>KeyPrefix</c> named argument of the property's storage attribute
        /// (<c>[S3PublicStorage(KeyPrefix = "products")]</c>), or null when the attribute doesn't
        /// declare one and the <c>{Entity}/{Property}</c> default applies. Quotes are already
        /// stripped from <see cref="SpiderlyAttribute.Value"/> by the analyzer.
        /// </summary>
        public static string? GetBlobKeyPrefix(this SpiderlyProperty property)
        {
            SpiderlyAttribute attribute = property.Attributes.FirstOrDefault(x => x.Name != null && x.Name.EndsWith("Storage"));
            string? value = attribute?.Value;

            if (string.IsNullOrEmpty(value))
                return null;

            foreach (string argument in value!.Split(','))
            {
                string[] parts = argument.Split('=');

                if (parts.Length == 2 && parts[0].Trim() == "KeyPrefix")
                    return parts[1].Trim();
            }

            return null;
        }

        public static int GetMaxFileSize(this SpiderlyProperty property)
            => property.FindMaxFileSizeAttribute()?.Int32Value ?? 0;

        internal static SpiderlyAttribute? FindMaxFileSizeAttribute(this SpiderlyProperty property)
            => property.Attributes.FirstOrDefault(x => x.Name == "MaxFileSize");

        public static bool HasS3PublicStorageAttribute(this SpiderlyProperty property)
        {
            return property.Attributes.Any(x => x.Name == "S3PublicStorage");
        }

        public static bool HasS3PrivateStorageAttribute(this SpiderlyProperty property)
        {
            return property.Attributes.Any(x => x.Name == "S3PrivateStorage");
        }

        public static bool HasDiskStorageAttribute(this SpiderlyProperty property)
        {
            return property.Attributes.Any(x => x.Name == "DiskStorage");
        }

        /// <summary>
        /// True when the column stores a directly URL-addressable value (a CDN URL) rather
        /// than an opaque key requiring a signed-URL or proxy round-trip. Today this is
        /// equivalent to <see cref="HasS3PublicStorageAttribute"/>; custom adapters that
        /// also store full URLs are not auto-detected here.
        /// </summary>
        public static bool IsPublicUrl(this SpiderlyProperty property)
        {
            return property.HasS3PublicStorageAttribute();
        }

        /// <summary>
        /// The property's effective key prefix as a VALUE — the custom <c>KeyPrefix</c> where it
        /// binds, the <c>{Entity}/{Property}</c> (editor images: <c>…Image</c>) default otherwise.
        /// Used by <see cref="BlobKeyPrefixValidator"/>, which needs to compare prefixes rather
        /// than emit them.
        /// <para>
        /// This duplicates <c>Spiderly.Shared.BlobKeyConventions.DefaultKeyPrefix</c> by necessity:
        /// the source generator is a dependency-free netstandard2.0 analyzer and cannot reference
        /// the runtime library. Its other twin is
        /// <see cref="BlobKeyPrefixExpression.ForBlob"/>, which composes the same
        /// default from <c>nameof</c> so renames track — an expression, not a value. Three
        /// spellings, one rule: change one, change all three.
        /// </para>
        /// </summary>
        public static string GetEffectiveKeyPrefix(this SpiderlyProperty property, string entityName, bool isEditorImagePath = false)
        {
            string? customPrefix = property.GetBlobKeyPrefix();

            if (customPrefix != null && isEditorImagePath == property.IsEditorImageProperty())
                return customPrefix;

            return isEditorImagePath
                ? $"{entityName}/{property.Name}Image"
                : $"{entityName}/{property.Name}";
        }

        /// <summary>
        /// The single home of "this property owns an inline editor-image bucket" — the condition
        /// behind <see cref="Helpers.GetEditorImageProperties"/>, the generated editor upload
        /// endpoint, and which of a property's two key paths a custom <c>KeyPrefix</c> binds to.
        /// It was spelled three different ways across the generator and the prefix validator, and
        /// they disagreed: only this one carries the storage check, without which a
        /// <c>[UIControlType(Editor)] [DiskStorage(KeyPrefix = …)]</c> property gets no editor
        /// path AND is denied the custom prefix on its blob path, silently using it nowhere.
        /// </summary>
        public static bool IsEditorImageProperty(this SpiderlyProperty property)
        {
            return (property.IsEditorControlType() || property.IsMarkdownControlType())
                && property.HasS3PublicStorageAttribute();
        }
    }
}
