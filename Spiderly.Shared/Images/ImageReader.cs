using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Gif;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.Processing;
using Spiderly.Shared.Exceptions;

namespace Spiderly.Shared.Images
{
    /// <summary>
    /// The one way Spiderly and its apps read an image: bytes in; an image, its size and its format
    /// out, or an <see cref="ImageRefusedException"/>. A loaded image is resized and encoded here
    /// too. No caller sees the image library inside it (SixLabors.ImageSharp 3.1.12 on 2026-11-30),
    /// so the decode rules live here once and the library can change.
    /// </summary>
    public static class ImageReader
    {
        /// <summary>
        /// The configuration <see cref="Load"/> decodes with. It registers the JPEG, PNG, WebP and GIF
        /// modules and no other, so no other decoder can run on the bytes we get. The bytes are
        /// untrusted: agents fetch product images from supplier sites. ImageSharp 3.1.12's tiled
        /// fax-compressed TIFF decoder has a heap out-of-bounds write (GHSA-v76p-62qx-wwq2); with no
        /// TIFF decoder registered, a TIFF never reaches it. <see cref="Identify"/> and
        /// <see cref="DetectFormat"/> read only headers, so they keep every format ImageSharp knows.
        /// </summary>
        internal static readonly Configuration DecodeConfiguration = new(
            new JpegConfigurationModule(),
            new PngConfigurationModule(),
            new WebpConfigurationModule(),
            new GifConfigurationModule());

        private static readonly DecoderOptions DecodeOptions = new() { Configuration = DecodeConfiguration };

        /// <summary>
        /// The formats <see cref="Load"/> decodes: JPEG, PNG, WebP and GIF. A decode of any other
        /// format is refused.
        /// </summary>
        public static IReadOnlyList<ImageFormat> DecodedFormats { get; } =
            DecodeConfiguration.ImageFormatsManager.ImageFormats.Select(FormatOf).ToList();

        /// <summary>
        /// The format of <paramref name="bytes"/>, read from its signature with no decode.
        /// </summary>
        /// <exception cref="ImageRefusedException">The bytes match no image format the reader knows.</exception>
        public static ImageFormat DetectFormat(ReadOnlySpan<byte> bytes)
        {
            try
            {
                return FormatOf(Image.DetectFormat(bytes));
            }
            catch (ImageFormatException ex)
            {
                throw Refusal(bytes, ex);
            }
        }

        /// <summary>
        /// The size and format of <paramref name="bytes"/>, read from its header with no full decode.
        /// </summary>
        /// <exception cref="ImageRefusedException">The bytes are no image the reader can read.</exception>
        public static ImageHeader Identify(ReadOnlySpan<byte> bytes)
        {
            try
            {
                ImageInfo info = Image.Identify(bytes);
                return new ImageHeader(new ImageSize(info.Width, info.Height), FormatOf(info.Metadata.DecodedImageFormat!));
            }
            catch (ImageFormatException ex)
            {
                throw Refusal(bytes, ex);
            }
        }

        /// <summary>
        /// Decodes <paramref name="bytes"/> into an image that a caller resizes and encodes. The
        /// caller disposes it.
        /// </summary>
        /// <exception cref="ImageRefusedException">The bytes are no image the reader can decode, or
        /// an image of a format outside <see cref="DecodedFormats"/>.</exception>
        public static LoadedImage Load(ReadOnlySpan<byte> bytes)
        {
            try
            {
                Image image = Image.Load(DecodeOptions, bytes);
                return new LoadedImage(image, FormatOf(image.Metadata.DecodedImageFormat!));
            }
            catch (ImageFormatException ex)
            {
                ImageRefusedException refusal = Refusal(bytes, ex);
                if (refusal.Format is { } format && !DecodedFormats.Contains(format))
                    throw new ImageRefusedException(format, $"The image reader does not decode {format.MimeType} images. "
                        + $"It decodes only {string.Join(", ", DecodedFormats.Select(decoded => decoded.MimeType))}.", ex);

                throw refusal;
            }
        }

        private static ImageFormat FormatOf(IImageFormat format) => new(format.DefaultMimeType);

        /// <summary>
        /// A refusal names the format when the signature is one the reader knows (a corrupt or cut-off
        /// file), and no format when the bytes match none.
        /// </summary>
        private static ImageRefusedException Refusal(ReadOnlySpan<byte> bytes, ImageFormatException cause)
        {
            ImageFormat? format = null;
            try
            {
                format = FormatOf(Image.DetectFormat(bytes));
            }
            catch (ImageFormatException)
            {
            }

            return new ImageRefusedException(format, cause);
        }
    }

    /// <summary>
    /// An image format, named by its IANA media type (<c>image/jpeg</c>, <c>image/png</c>, …).
    /// </summary>
    /// <param name="MimeType">The format's default media type, lower case.</param>
    public sealed record ImageFormat(string MimeType)
    {
        /// <summary>JPEG, <c>image/jpeg</c>.</summary>
        public static readonly ImageFormat Jpeg = new("image/jpeg");

        /// <summary>PNG, <c>image/png</c>.</summary>
        public static readonly ImageFormat Png = new("image/png");

        /// <summary>WebP, <c>image/webp</c>.</summary>
        public static readonly ImageFormat Webp = new("image/webp");

        /// <summary>GIF, <c>image/gif</c>.</summary>
        public static readonly ImageFormat Gif = new("image/gif");
    }

    /// <summary>
    /// A width and a height in pixels.
    /// </summary>
    /// <param name="Width">Width in pixels.</param>
    /// <param name="Height">Height in pixels.</param>
    public readonly record struct ImageSize(int Width, int Height);

    /// <summary>
    /// What <see cref="ImageReader.Identify"/> reads from an image's header.
    /// </summary>
    /// <param name="Size">The image's size in pixels.</param>
    /// <param name="Format">The image's format.</param>
    public sealed record ImageHeader(ImageSize Size, ImageFormat Format);

    /// <summary>
    /// A decoded image from <see cref="ImageReader.Load"/>. Resize it, then encode it; dispose it after.
    /// </summary>
    public sealed class LoadedImage : IDisposable
    {
        private readonly Image _image;

        internal LoadedImage(Image image, ImageFormat format)
        {
            _image = image;
            Format = format;
        }

        /// <summary>The format the image was decoded from.</summary>
        public ImageFormat Format { get; }

        /// <summary>The image's size in pixels now, after any <see cref="ResizeToFit"/>.</summary>
        public ImageSize Size => new(_image.Width, _image.Height);

        /// <summary>
        /// Scales the image, aspect ratio kept, so it fits within <paramref name="bounds"/>; a smaller
        /// image is scaled up to touch them.
        /// </summary>
        /// <param name="bounds">The largest width and height the result may have.</param>
        public void ResizeToFit(ImageSize bounds)
        {
            _image.Mutate(ctx => ctx.Resize(new ResizeOptions
            {
                Mode = ResizeMode.Max,
                Size = new Size(bounds.Width, bounds.Height),
            }));
        }

        /// <summary>
        /// The image encoded as lossy WebP.
        /// </summary>
        /// <param name="quality">Compression quality, 1 to 100.</param>
        public async Task<byte[]> EncodeWebpAsync(int quality)
        {
            using MemoryStream output = new();
            await _image.SaveAsWebpAsync(output, new WebpEncoder
            {
                Quality = quality,
                FileFormat = WebpFileFormatType.Lossy,
            });
            return output.ToArray();
        }

        /// <summary>Frees the decoded pixels.</summary>
        public void Dispose() => _image.Dispose();
    }
}
