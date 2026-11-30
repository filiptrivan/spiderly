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
            : this(format, format is null
                ? "The bytes are no image format the image reader knows."
                : $"The image reader cannot read this {format.MimeType} image.", innerException)
        {
        }

        /// <summary>
        /// Builds a refusal with the reader's own message, when the format alone does not tell the
        /// reason (a decode of a format outside <see cref="ImageReader.DecodedFormats"/>).
        /// </summary>
        internal ImageRefusedException(ImageFormat? format, string message, Exception? innerException)
            : base(message, innerException)
        {
            Format = format;
        }

        /// <summary>The format the bytes' signature names, or null when it names none.</summary>
        public ImageFormat? Format { get; }
    }
}
