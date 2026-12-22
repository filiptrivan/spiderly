using Microsoft.CodeAnalysis;
using System;
using System.Collections.Generic;
using System.Linq;
using Spiderly.SourceGenerators.Models;

namespace Spiderly.SourceGenerators.Shared
{
    /// <summary>
    /// Refuses a column whose <c>[AcceptedFileTypes]</c> names a raster picture format that Spiderly's
    /// image reader cannot read (<see cref="SpiderlyDiagnostics.UnreadablePictureFormat"/>,
    /// <c>SPIDERLY034</c>). Each upload of such a format would be refused at run time, so the build fails
    /// at the column. SVG, video, PDF and any other file that is no raster picture pass, and so does
    /// <c>image/*</c>, which names no one format.
    /// </summary>
    public static class UnreadablePictureFormatValidator
    {
        /// <summary>
        /// The source generator is a dependency-free netstandard2.0 analyzer and cannot reference
        /// <c>Spiderly.Shared</c>, so the formats of <c>ImageReader.DecodedFormats</c> (JPEG, PNG, WebP,
        /// GIF, AVIF and TIFF) are mirrored here, as media types and extensions. Keep the two in step.
        /// </summary>
        private static readonly HashSet<string> ReadableMediaTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            "image/jpeg", "image/jpg", "image/pjpeg", "image/png", "image/webp", "image/gif", "image/avif", "image/tiff",
        };

        private static readonly HashSet<string> ReadableExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".webp", ".gif", ".avif", ".tif", ".tiff",
        };

        /// <summary>
        /// The extensions of raster picture formats the image reader cannot read. An extension of no
        /// raster picture, such as <c>.pdf</c>, is not here and passes.
        /// </summary>
        private static readonly HashSet<string> UnreadablePictureExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".heic", ".heics", ".heif", ".heifs", ".hif", ".bmp", ".dib", ".ico", ".cur", ".jxl", ".jp2", ".j2k", ".jpx",
            ".qoi", ".tga", ".pbm", ".pgm", ".ppm", ".pnm", ".psd", ".exr", ".hdr", ".dng", ".cr2", ".nef", ".arw",
        };

        public static List<Diagnostic> Validate(List<SpiderlyClass> entities)
        {
            List<Diagnostic> diagnostics = new();

            foreach (SpiderlyClass entity in entities)
            {
                foreach (SpiderlyProperty property in entity.Properties)
                {
                    foreach (string fileType in property.GetAcceptedFileTypes() ?? new List<string>())
                    {
                        if (IsUnreadablePicture(fileType))
                        {
                            diagnostics.Add(Diagnostic.Create(
                                SpiderlyDiagnostics.UnreadablePictureFormat,
                                property.Location ?? entity.Location,
                                entity.Name, property.Name, fileType));
                        }
                    }
                }
            }

            return diagnostics;
        }

        private static bool IsUnreadablePicture(string fileType)
        {
            if (fileType.StartsWith(".", StringComparison.Ordinal))
                return UnreadablePictureExtensions.Contains(fileType);

            return fileType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
                && !fileType.Equals("image/*", StringComparison.Ordinal)
                && !fileType.Equals("image/svg+xml", StringComparison.OrdinalIgnoreCase)
                && !ReadableMediaTypes.Contains(fileType);
        }
    }
}
