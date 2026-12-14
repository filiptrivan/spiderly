using Microsoft.Extensions.Localization;
using Spiderly.Shared.Exceptions;
using Spiderly.Shared.Images;
using Spiderly.Shared.Localization;

namespace Spiderly.Shared.Helpers
{
    /// <summary>
    /// Optimizes a raster image to WebP and checks its dimensions. It reads images only through <see cref="ImageReader"/>.
    /// </summary>
    public static class ImageProcessing
    {
        /// <summary>
        /// Compresses an image, then exports it as WebP.
        /// </summary>
        /// <param name="originalImageStream">Original image stream</param>
        /// <param name="quality">Compression quality (1-100)</param>
        /// <param name="newImageSize">Bounds the image is resized to fit within, aspect ratio kept (optional)</param>
        /// <param name="localizer">Translates the refusal of an image that cannot be read (optional)</param>
        /// <returns>Optimized image byte[]</returns>
        /// <exception cref="BusinessException">The image cannot be read (<see cref="RefuseUnreadableImage"/>).</exception>
        public static async Task<byte[]> OptimizeImage(
            Stream originalImageStream,
            ImageSize? newImageSize = null,
            int quality = 85,
            IStringLocalizer? localizer = null
        )
        {
            (byte[] bytes, _, _) = await OptimizeImageWithDimensions(originalImageStream, newImageSize, quality, localizer);
            return bytes;
        }

        /// <summary>
        /// Compresses an image, exports it as WebP, and returns the dimensions of the encoded result.
        /// Use this overload when callers need the final width/height — for example, the Spiderly editor
        /// upload endpoints write the dimensions onto the inserted &lt;img&gt; tag to prevent storefront
        /// layout shift.
        /// </summary>
        /// <param name="originalImageStream">Original image stream</param>
        /// <param name="newImageSize">Bounds the image is resized to fit within, aspect ratio kept (optional)</param>
        /// <param name="quality">Compression quality (1-100)</param>
        /// <param name="localizer">Translates the refusal of an image that cannot be read (optional)</param>
        /// <returns>Optimized image bytes plus the post-resize width and height in pixels</returns>
        /// <exception cref="BusinessException">The image cannot be read (<see cref="RefuseUnreadableImage"/>).</exception>
        public static async Task<(byte[] Bytes, int Width, int Height)> OptimizeImageWithDimensions(
            Stream originalImageStream,
            ImageSize? newImageSize = null,
            int quality = 85,
            IStringLocalizer? localizer = null
        )
        {
            byte[] bytes = await ReadFromPositionAsync(originalImageStream);
            using LoadedImage image = RefuseUnreadableImage(() => ImageReader.Load(bytes), localizer);

            // Resize first, then encode: the encode compresses the final pixels.
            if (newImageSize != null)
                image.ResizeToFit(newImageSize.Value);

            ImageSize size = image.Size;
            return (await image.EncodeWebpAsync(quality), size.Width, size.Height);
        }

        /// <summary>
        /// Checks the image's width and height against <paramref name="width"/> and <paramref name="height"/>;
        /// a zero skips its side.
        /// </summary>
        /// <exception cref="BusinessException">A side differs, or the image cannot be read
        /// (<see cref="RefuseUnreadableImage"/>).</exception>
        public static async Task ValidateImageDimensions(
            Stream imageStream,
            int width = 0,
            int height = 0,
            IStringLocalizer? localizer = null
        )
        {
            byte[] bytes = await ReadFromPositionAsync(imageStream);
            ImageSize size = RefuseUnreadableImage(() => ImageReader.Identify(bytes), localizer).Size;
            int actualWidth = size.Width;
            int actualHeight = size.Height;

            if (width > 0 && actualWidth != width)
                throw new BusinessException(localizer.TranslateOrFallback("ImageWidthMustBeExact",
                    "Image width must be exactly {0}px (current: {1}px).", width, actualWidth));

            if (height > 0 && actualHeight != height)
                throw new BusinessException(localizer.TranslateOrFallback("ImageHeightMustBeExact",
                    "Image height must be exactly {0}px (current: {1}px).", height, actualHeight));
        }

        /// <summary>
        /// Runs an <see cref="ImageReader"/> read. The reader refuses an image that is damaged, cut off,
        /// or in a format it cannot read. Its <see cref="ImageRefusedException"/> then becomes a
        /// <see cref="BusinessException"/> with the key <c>ImageCannotBeRead</c>, which the person sees.
        /// The refusal stays as the inner exception, for logs.
        /// </summary>
        private static T RefuseUnreadableImage<T>(Func<T> read, IStringLocalizer? localizer)
        {
            try
            {
                return read();
            }
            catch (ImageRefusedException ex)
            {
                throw new BusinessException(localizer.TranslateOrFallback("ImageCannotBeRead",
                    "The image cannot be read. The file may be damaged, cut off, or in a format that is not supported (JPEG and PNG are supported)."), ex);
            }
        }

        /// <summary>
        /// The bytes from <paramref name="stream"/>'s position to its end. Unlike
        /// <see cref="StreamBytes.ReadAllBytesAsync"/> it never seeks, so a non-seekable stream reads as the image
        /// library read it before <see cref="ImageReader"/>.
        /// </summary>
        private static async Task<byte[]> ReadFromPositionAsync(Stream stream)
        {
            using MemoryStream memoryStream = new();
            await stream.CopyToAsync(memoryStream);
            return memoryStream.ToArray();
        }

        /// <summary>
        /// True for content types the generated <c>OnBefore*IsUploaded</c> hook may route through
        /// image validation/optimization — raster <c>image/*</c> types only. SVG is an image
        /// content type but a vector text format the image reader cannot decode; it must pass through raw
        /// (its safety is enforced by <see cref="FileContentChecks.ValidateFileSignature"/>'s XML content validation).
        /// </summary>
        public static bool IsOptimizableImage(string contentType)
        {
            return contentType != null
                && contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
                && !contentType.Equals(SvgImage.SvgMimeType, StringComparison.OrdinalIgnoreCase);
        }
    }
}
