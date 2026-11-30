using Spiderly.Shared.Images;

namespace Spiderly.Shared.Exceptions
{
    /// <summary>
    /// The <see cref="ImageReader"/> cannot read these bytes as an image.
    /// </summary>
    public sealed class ImageRefusedException : Exception
    {
        /// <summary>
        /// Builds a refusal.
        /// </summary>
        /// <param name="format">The format the bytes' signature names, or null when it names none.</param>
        /// <param name="innerException">The image library's own error, for logs only: its type is the
        /// library's and no part of the reader's contract.</param>
        public ImageRefusedException(ImageFormat? format, Exception? innerException = null)
            : base(MessageFor(format), innerException)
        {
            Format = format;
        }

        /// <summary>The format the bytes' signature names, or null when it names none.</summary>
        public ImageFormat? Format { get; }

        private static string MessageFor(ImageFormat? format)
        {
            if (format is null)
                return "The bytes are no image format the image reader knows.";

            if (!ImageReader.DecodedFormats.Contains(format))
                return $"The image reader does not decode {format.MimeType} images. It decodes only "
                    + string.Join(", ", ImageReader.DecodedFormats.Select(decoded => decoded.MimeType)) + ".";

            return $"The image reader cannot read this {format.MimeType} image.";
        }
    }
}
