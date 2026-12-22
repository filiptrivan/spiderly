using System.Text;
using Microsoft.AspNetCore.StaticFiles;
using MimeDetective;
using Spiderly.Shared.Helpers;
using Spiderly.Shared.Images;

namespace Spiderly.Shared.Media
{
    /// <summary>
    /// The media store's formats: the media type of bytes, read from their signature, and the key extension of a
    /// media type. The extension always follows the stored bytes, never a file name.
    /// </summary>
    internal static class MediaFormats
    {
        /// <summary>
        /// The extension a key gets for each common media type. Listed, since the reverse of the ASP.NET Core map
        /// gives several for one type (<c>image/jpeg</c> has <c>.jpe</c>, <c>.jpeg</c> and <c>.jpg</c>).
        /// </summary>
        private static readonly Dictionary<string, string> Extensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ["image/jpeg"] = "jpg",
            ["image/png"] = "png",
            ["image/webp"] = "webp",
            ["image/gif"] = "gif",
            ["image/avif"] = "avif",
            ["image/tiff"] = "tiff",
            ["image/bmp"] = "bmp",
            ["image/svg+xml"] = "svg",
            ["application/pdf"] = "pdf",
            ["video/mp4"] = "mp4",
            ["video/webm"] = "webm",
            ["video/quicktime"] = "mov",
        };

        private static readonly Lazy<Dictionary<string, string>> ReverseOfContentTypes = new(() =>
            new FileExtensionContentTypeProvider().Mappings
                .GroupBy(mapping => mapping.Value, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.Select(mapping => mapping.Key).Order(StringComparer.Ordinal).First().TrimStart('.'), StringComparer.OrdinalIgnoreCase));

        /// <summary>The extension of <paramref name="mediaType"/>, without its dot, or null when none is known.</summary>
        internal static string? ExtensionOf(string mediaType) =>
            Extensions.TryGetValue(mediaType, out string? extension) || ReverseOfContentTypes.Value.TryGetValue(mediaType, out extension)
                ? extension
                : null;

        /// <summary>
        /// The media type of <paramref name="bytes"/>: an image signature the image reader knows, then the content
        /// inspector of the upload check (<see cref="FileSignatures"/>), then an SVG root. Null when none matches.
        /// </summary>
        internal static string? DetectMediaType(byte[] bytes)
        {
            ImageFormat? image = ImageSignatures.FormatOf(bytes);
            if (image != null)
                return image.MimeType;

            string? inspected = FileSignatures.Inspector.Inspect(bytes, 0, Math.Min(bytes.Length, 65536))
                .Select(match => match.Definition.File.MimeType)
                .FirstOrDefault(mimeType => !string.IsNullOrEmpty(mimeType) && ExtensionOf(mimeType) != null);
            if (inspected != null)
                return inspected;

            return LooksLikeSvg(bytes) ? "image/svg+xml" : null;
        }

        /// <summary>
        /// An SVG has no signature. This reads the first 4 KB for an <c>&lt;svg</c> root only to name the
        /// extension; the upload's content check (<see cref="Helper.ValidateFileSignature"/>) is what judges an SVG safe.
        /// </summary>
        private static bool LooksLikeSvg(byte[] bytes)
        {
            string head = Encoding.UTF8.GetString(bytes, 0, Math.Min(bytes.Length, 4096));
            return head.Contains("<svg", StringComparison.OrdinalIgnoreCase);
        }
    }
}
