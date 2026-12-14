using Microsoft.Extensions.Localization;
using MimeDetective;
using Spiderly.Shared.Exceptions;
using Spiderly.Shared.Localization;
using System.Collections.Immutable;
using System.Xml;

namespace Spiderly.Shared.Helpers
{
    /// <summary>
    /// Checks a file's size and its content against its declared type, and aligns its extension with its content.
    /// </summary>
    public static class FileContentChecks
    {
        public static void ValidateFileSize(long fileSize, int maxFileSize, IStringLocalizer? localizer = null)
        {
            if (maxFileSize > 0 && fileSize > maxFileSize)
                throw new BusinessException(localizer.TranslateOrFallback("FileSizeExceeded",
                    "File size must not exceed {0} MB.", maxFileSize / 1_000_000));
        }

        /// <summary>
        /// Returns <paramref name="fileName"/> with its extension corrected to match what the
        /// bytes actually are. Blob keys and Content-Type are derived from the file name, but the
        /// optimize hooks may transcode the content (rasters → WebP by default, anything a
        /// consumer override produces) — this keeps the stored key honest without trusting what
        /// the hook was expected to do. Detection is by magic bytes; when the content is
        /// undetectable, or the current extension is already valid for the detected type
        /// (<c>.jpg</c> for JPEG must not churn to <c>.jpeg</c>), the name is returned unchanged.
        /// </summary>
        public static string AlignExtensionWithContent(string fileName, byte[] content, string? declaredContentType = null)
        {
            // SVG is a text format with NO magic bytes, so detection can only see the generic XML
            // (or plain-text) shape underneath it — "aligning" renames logo.svg to logo.xml, which
            // is then served as text/xml and stops rendering in an <img>. ValidateFileSignature
            // carves SVG out for exactly this reason and validates it structurally instead.
            if (SvgImage.SvgMimeType.Equals(declaredContentType, StringComparison.OrdinalIgnoreCase))
                return fileName;

            // Inspect a bounded HEAD of the content, not the whole array: Mime-Detective's stream
            // reader buffers up to its 10 MB MaxFileSize regardless of input size, so inspecting a
            // 300 KB image cost a 10 MB LOH allocation (measured 2,3 ms; 50 ms for a video) to read
            // bytes that all sit in the first few hundred. 64 KB clears every signature offset in
            // the default pack (the largest, ISO, is at 32769). A format whose signature sits past
            // the window is simply not detected, and an undetected type keeps the original name.
            var results = FileSignatures.Inspector.Inspect(content, 0, Math.Min(content.Length, 65536));

            string currentExtension = FileNameParts.GetFileExtensionFromFileName(fileName);

            // ANY match that already agrees with the name wins. Container formats match several
            // definitions at once — an .avif is also a generic ISO ftyp, a .docx is also a .zip —
            // so trusting only the first would rename a specific format to its generic parent.
            if (results.Any(r => !r.Definition.File.Extensions.IsDefaultOrEmpty
                    && r.Definition.File.Extensions.Contains(currentExtension, StringComparer.OrdinalIgnoreCase)))
                return fileName;

            ImmutableArray<string> detectedExtensions = results
                .Select(r => r.Definition.File.Extensions)
                .FirstOrDefault(e => !e.IsDefaultOrEmpty);

            if (detectedExtensions.IsDefaultOrEmpty)
                return fileName;

            return Path.ChangeExtension(fileName, detectedExtensions[0]);
        }

        /// <summary>
        /// Validates that the content-type header declared by the client is in the allowed list
        /// AND that the stream content matches the declared type. Both checks are required —
        /// client-supplied Content-Type is trivially spoofable.
        /// <para>Allowed entries may be exact MIME types (<c>"image/png"</c>) or type wildcards
        /// (<c>"image/*"</c>), matching any declared type with that prefix.</para>
        /// <para>Binary types are matched by magic bytes via Mime-Detective. <c>image/svg+xml</c> is a
        /// text format with no magic bytes, so it is validated structurally instead: the document must
        /// parse as XML with an <c>&lt;svg&gt;</c> root and carry no active content (script elements,
        /// event-handler attributes, <c>javascript:</c> hrefs, <c>foreignObject</c>).</para>
        /// <para>Failures throw <see cref="BusinessException"/> — a user-correctable mistake (wrong file
        /// picked, renamed extension), not a security violation: the whitelist is already public in the
        /// UI's accept attribute, and the localized messages are written to be shown to the user.</para>
        /// Resets <paramref name="content"/> to position 0 before and after inspection.
        /// </summary>
        public static Task ValidateFileSignature(
            Stream content,
            string declaredContentType,
            IReadOnlyCollection<string> allowedMimeTypes,
            IStringLocalizer? localizer = null)
        {
            if (allowedMimeTypes == null || allowedMimeTypes.Count == 0)
                return Task.CompletedTask;

            if (string.IsNullOrEmpty(declaredContentType) ||
                !allowedMimeTypes.Any(t => MatchesMimeType(t, declaredContentType)))
            {
                throw new BusinessException(localizer.TranslateOrFallback("FileTypeNotAllowed",
                    "File type '{0}' is not allowed.", declaredContentType ?? ""));
            }

            if (content.Length == 0)
                throw new BusinessException(localizer.TranslateOrFallback("FileIsEmpty", "File is empty."));

            if (declaredContentType.Equals(SvgImage.SvgMimeType, StringComparison.OrdinalIgnoreCase))
            {
                ValidateSvgContent(content, localizer);
                return Task.CompletedTask;
            }

            content.Position = 0;
            var results = FileSignatures.Inspector.Inspect(content);
            content.Position = 0;

            bool matches = results.Any(r =>
                string.Equals(r.Definition.File.MimeType, declaredContentType, StringComparison.OrdinalIgnoreCase));

            if (!matches)
                throw ContentDoesNotMatchType(declaredContentType, localizer);

            return Task.CompletedTask;
        }

        /// <summary>
        /// Matches a declared content type against a whitelist entry: exact match, or prefix match
        /// for type wildcards (<c>"image/*"</c> matches <c>"image/png"</c>). Extension entries
        /// (<c>".svg"</c> — no '/') never reach this method; the source generator strips them.
        /// </summary>
        private static bool MatchesMimeType(string allowed, string declared)
        {
            if (allowed.EndsWith("/*"))
                return declared.StartsWith(allowed[..^1], StringComparison.OrdinalIgnoreCase);

            return allowed.Equals(declared, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Structural validation for SVG uploads (no magic bytes to inspect): the stream must parse as
        /// XML with an <c>&lt;svg&gt;</c> root, and must not contain active content — script elements,
        /// event-handler (<c>on*</c>) attributes, <c>javascript:</c> hrefs, or <c>foreignObject</c>.
        /// SVG is an active format (a script inside executes when the file is opened directly), so a
        /// framework-level allowance has to be safe-by-default even when uploads are admin-gated.
        /// DTDs are ignored and external resolution is disabled (XXE-safe) while still accepting the
        /// DOCTYPE line vector editors commonly emit.
        /// </summary>
        private static void ValidateSvgContent(Stream content, IStringLocalizer? localizer)
        {
            content.Position = 0;

            bool rootSeen = false;

            try
            {
                using (XmlReader reader = XmlReader.Create(content, SvgImage.SvgReaderSettings))
                {
                    while (reader.Read())
                    {
                        if (reader.NodeType != XmlNodeType.Element)
                            continue;

                        if (!rootSeen)
                        {
                            if (!reader.LocalName.Equals("svg", StringComparison.OrdinalIgnoreCase))
                                throw ContentDoesNotMatchType(SvgImage.SvgMimeType, localizer);

                            rootSeen = true;
                        }

                        if (reader.LocalName.Equals("script", StringComparison.OrdinalIgnoreCase) ||
                            reader.LocalName.Equals("foreignObject", StringComparison.OrdinalIgnoreCase))
                        {
                            throw ActiveSvgContent(localizer);
                        }

                        if (reader.HasAttributes)
                        {
                            for (int i = 0; i < reader.AttributeCount; i++)
                            {
                                reader.MoveToAttribute(i);

                                if (reader.LocalName.StartsWith("on", StringComparison.OrdinalIgnoreCase))
                                    throw ActiveSvgContent(localizer);

                                if (reader.LocalName.Equals("href", StringComparison.OrdinalIgnoreCase) &&
                                    reader.Value.TrimStart().StartsWith("javascript:", StringComparison.OrdinalIgnoreCase))
                                {
                                    throw ActiveSvgContent(localizer);
                                }
                            }

                            reader.MoveToElement();
                        }
                    }
                }
            }
            catch (XmlException)
            {
                throw ContentDoesNotMatchType(SvgImage.SvgMimeType, localizer);
            }
            finally
            {
                content.Position = 0;
            }

            if (!rootSeen)
                throw ContentDoesNotMatchType(SvgImage.SvgMimeType, localizer);
        }

        private static BusinessException ContentDoesNotMatchType(string declaredContentType, IStringLocalizer? localizer) =>
            new(localizer.TranslateOrFallback("FileContentDoesNotMatchType",
                "File content does not match declared type '{0}'.", declaredContentType));

        private static BusinessException ActiveSvgContent(IStringLocalizer? localizer) =>
            new(localizer.TranslateOrFallback("FileContainsActiveContent",
                "The file contains disallowed active content (scripts or event handlers)."));
    }
}
