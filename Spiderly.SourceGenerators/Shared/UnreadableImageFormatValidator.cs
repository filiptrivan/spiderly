using Microsoft.CodeAnalysis;
using System;
using System.Collections.Generic;
using Spiderly.SourceGenerators.Models;

namespace Spiderly.SourceGenerators.Shared
{
    /// <summary>
    /// Refuses a column whose <c>[AcceptedFileTypes]</c> names a raster image format that Spiderly's image
    /// reader cannot read (<see cref="SpiderlyDiagnostics.UnreadableImageFormat"/>, <c>SPIDERLY034</c>).
    /// Each upload of that format fails at run time, so the build fails at the column. SVG, video, PDF
    /// and other files that are not raster images pass. <c>image/*</c> passes too, since it names no
    /// one format.
    /// </summary>
    /// <remarks>
    /// The source generator is a dependency-free netstandard2.0 analyzer and cannot reference
    /// <c>Spiderly.Shared</c>. So it copies two rules from there. Keep each copy in step with its source:
    /// <list type="bullet">
    /// <item><see cref="ReadableMediaTypes"/> copies <c>ImageReader.DecodedFormats</c>.
    /// <c>UnreadableImageFormatDiagnosticTests</c> fails when a decoded format is missing here.</item>
    /// <item>The raster test (an <c>image/</c> type that is not <c>image/svg+xml</c>) copies
    /// <c>Helper.IsOptimizableImage</c>.</item>
    /// </list>
    /// </remarks>
    public static class UnreadableImageFormatValidator
    {
        /// <summary>The media types of the formats the image reader decodes, with the aliases of JPEG.</summary>
        private static readonly HashSet<string> ReadableMediaTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            "image/jpeg", "image/jpg", "image/pjpeg", "image/png", "image/webp", "image/gif", "image/avif", "image/tiff",
        };

        /// <summary>
        /// The extensions of raster image formats the image reader cannot read. An extension of a file
        /// that is not a raster image, such as <c>.pdf</c>, is not here and passes.
        /// </summary>
        private static readonly HashSet<string> UnreadableImageExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".heic", ".heics", ".heif", ".heifs", ".hif", ".bmp", ".dib", ".ico", ".cur", ".jxl", ".jxr", ".wdp",
            ".jp2", ".j2k", ".jpx", ".qoi", ".tga", ".pbm", ".pgm", ".ppm", ".pnm", ".psd", ".exr", ".hdr",
            ".dng", ".cr2", ".cr3", ".nef", ".arw", ".orf", ".raf", ".rw2",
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
                        if (IsUnreadableImage(fileType))
                        {
                            diagnostics.Add(Diagnostic.Create(
                                SpiderlyDiagnostics.UnreadableImageFormat,
                                property.Location ?? entity.Location,
                                entity.Name, property.Name, fileType));
                        }
                    }
                }
            }

            return diagnostics;
        }

        private static bool IsUnreadableImage(string fileType)
        {
            if (fileType.StartsWith(".", StringComparison.Ordinal))
                return UnreadableImageExtensions.Contains(fileType);

            return fileType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
                && !fileType.Equals("image/*", StringComparison.Ordinal)
                && !fileType.Equals("image/svg+xml", StringComparison.OrdinalIgnoreCase)
                && !ReadableMediaTypes.Contains(fileType);
        }
    }
}
