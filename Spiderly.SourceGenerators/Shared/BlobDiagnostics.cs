using Microsoft.CodeAnalysis;

namespace Spiderly.SourceGenerators.Shared
{
    /// <summary>
    /// Diagnostics for a blob (file) property: its accepted file types, its maximum size and its key
    /// prefix. Its IDs come from the one sequence that <see cref="SpiderlyDiagnostics"/> describes.
    /// </summary>
    public static class BlobDiagnostics
    {
        public static readonly DiagnosticDescriptor BlobPropertyMissingAcceptedFileTypes = new(
            id: "SPIDERLY014",
            title: "Blob property missing [AcceptedFileTypes] attribute",
            messageFormat: "Blob property '{0}.{1}' must declare [AcceptedFileTypes(\"mime/type\", ...)] with at least one MIME-typed value. Every blob property requires an explicit upload whitelist — there is no default.",
            category: SpiderlyDiagnostics.Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        /// <summary>
        /// A blob key prefix names where a column's files live, so two properties sharing an
        /// effective prefix (or nesting one under another) would mix their files under one path. Also
        /// covers prefixes that break the mechanism outright (whitespace, non-ASCII, a reserved
        /// <c>_tmp</c> segment, whose addresses a save refuses, empty path segments).
        /// <para>
        /// Deliberately SEPARATE from <see cref="UnconventionalBlobKeyPrefix"/>: this one is about
        /// losing files, that one is about house style. Sharing an id would mean a consumer
        /// suppressing the style rule to use their own naming ALSO silently turned off the check
        /// that stops one property deleting another's blobs.
        /// </para>
        /// Raised model-wide by <see cref="BlobKeyPrefixValidator"/>, hosted by
        /// <see cref="EntityValidationGenerator"/>.
        /// </summary>
        public static readonly DiagnosticDescriptor InvalidBlobKeyPrefix = new(
            id: "SPIDERLY030",
            title: "Invalid or colliding blob KeyPrefix",
            messageFormat: "Blob key prefix '{0}' on '{1}.{2}': {3}",
            category: SpiderlyDiagnostics.Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        /// <summary>
        /// A blob key prefix that works but departs from the convention the rest of the key
        /// follows (the slugified file segment is lowercase kebab-case). Uppercase and underscores
        /// are legal in every storage provider Spiderly targets, so this is a WARNING and nothing
        /// more — a consumer with an existing bucket layout to match should suppress SPIDERLY031
        /// and keep the real guard, SPIDERLY030, armed.
        /// </summary>
        public static readonly DiagnosticDescriptor UnconventionalBlobKeyPrefix = new(
            id: "SPIDERLY031",
            title: "Blob KeyPrefix departs from the lowercase kebab-case convention",
            messageFormat: "Blob key prefix '{0}' on '{1}.{2}' is {3}. Keys are public URLs and the rest of the key is lowercase kebab-case, so a mixed convention reads as a mistake. Suppress SPIDERLY031 if this matches an existing bucket layout.",
            category: SpiderlyDiagnostics.Category,
            defaultSeverity: DiagnosticSeverity.Warning,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor InvalidMaxFileSize = new(
            id: "SPIDERLY032",
            title: "[MaxFileSize] requires a positive integer",
            messageFormat: "[MaxFileSize] on '{0}.{1}' must specify a positive Int32 constant in bytes.",
            category: SpiderlyDiagnostics.Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        /// <summary>
        /// A column whose <c>[AcceptedFileTypes]</c> names a raster image format that Spiderly's image
        /// reader cannot read, such as HEIC or BMP. Each upload of that format fails at run time. Raised
        /// by <see cref="UnreadableImageFormatValidator"/>, hosted by <see cref="EntityValidationGenerator"/>.
        /// </summary>
        public static readonly DiagnosticDescriptor UnreadableImageFormat = new(
            id: "SPIDERLY034",
            title: "[AcceptedFileTypes] names an image format the image reader cannot read",
            messageFormat: "[AcceptedFileTypes] on '{0}.{1}' names '{2}', an image format that Spiderly's image reader cannot read. Each upload of it fails. The reader reads JPEG, PNG, WebP, GIF, AVIF and TIFF. Remove '{2}'.",
            category: SpiderlyDiagnostics.Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);
    }
}
