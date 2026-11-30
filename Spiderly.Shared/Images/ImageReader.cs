using System.Buffers.Binary;
using NetVips;
using Spiderly.Shared.Exceptions;
using VipsEnums = NetVips.Enums;
using VipsImage = NetVips.Image;

namespace Spiderly.Shared.Images
{
    /// <summary>
    /// The one way Spiderly and its apps read an image: bytes in; an image, its size and its format
    /// out, or an <see cref="ImageRefusedException"/>. A loaded image is resized and encoded here
    /// too. No caller sees the image library inside it (NetVips 3.2.0 with its bundled libvips 8.18.6
    /// on 2026-11-30), so the decode rules live here once and the library can change.
    /// </summary>
    /// <remarks>
    /// The bytes are untrusted: agents fetch product images from supplier sites. So libvips never
    /// picks a loader from the bytes. The reader reads the signature itself (<see cref="SignatureOf"/>)
    /// and calls the one libvips loader of that format, or none:
    /// <list type="bullet">
    /// <item><see cref="Load"/> calls only the JPEG, PNG, WebP and GIF loaders, so no other decoder runs
    /// on the bytes, not even before a check.</item>
    /// <item><see cref="Identify"/> reads only a header: with the TIFF loader for a TIFF, and by hand for
    /// a BMP, which the bundled libvips does not read.</item>
    /// </list>
    /// libvips' untrusted loaders (ImageMagick, MATLAB, FITS and others) stay blocked for the process.
    /// </remarks>
    public static class ImageReader
    {
        private static readonly ImageFormat Tiff = new("image/tiff");
        private static readonly ImageFormat Bmp = new("image/bmp");

        /// <summary>
        /// The formats <see cref="Load"/> decodes: JPEG, PNG, WebP and GIF. A decode of any other
        /// format is refused.
        /// </summary>
        public static IReadOnlyList<ImageFormat> DecodedFormats { get; } =
            [ImageFormat.Jpeg, ImageFormat.Png, ImageFormat.Webp, ImageFormat.Gif];

        // Process-wide, applied on first use rather than in a static constructor, so a missing native
        // library fails one call and not the type.
        private static readonly Lazy<bool> VipsConfigured = new(() =>
        {
            NetVips.NetVips.BlockUntrusted = true;
            return true;
        });

        /// <summary>
        /// The format of <paramref name="bytes"/>, read from its signature with no decode.
        /// </summary>
        /// <exception cref="ImageRefusedException">The bytes match no image format the reader knows.</exception>
        public static ImageFormat DetectFormat(ReadOnlySpan<byte> bytes) =>
            SignatureOf(bytes) ?? throw new ImageRefusedException(null);

        /// <summary>
        /// The size and format of <paramref name="bytes"/>, read from its header with no full decode.
        /// </summary>
        /// <exception cref="ImageRefusedException">The bytes are no image the reader can read.</exception>
        public static ImageHeader Identify(ReadOnlySpan<byte> bytes)
        {
            ImageFormat format = DetectFormat(bytes);
            if (format == Bmp)
                return new ImageHeader(BmpSize(bytes) ?? throw new ImageRefusedException(format), format);

            // The loaders are lazy: until a pixel is asked for, they read only the header.
            using VipsImage header = Open(bytes, format, VipsEnums.Access.Sequential);
            return new ImageHeader(new ImageSize(header.Width, header.Height), format);
        }

        /// <summary>
        /// Decodes <paramref name="bytes"/> into an image that a caller resizes and encodes. The
        /// caller disposes it.
        /// </summary>
        /// <exception cref="ImageRefusedException">The bytes are no image the reader can decode, or
        /// an image of a format outside <see cref="DecodedFormats"/>.</exception>
        public static LoadedImage Load(ReadOnlySpan<byte> bytes)
        {
            ImageFormat format = DetectFormat(bytes);
            if (!DecodedFormats.Contains(format))
                throw new ImageRefusedException(format, $"The image reader does not decode {format.MimeType} images. "
                    + $"It decodes only {string.Join(", ", DecodedFormats.Select(decoded => decoded.MimeType))}.", null);

            using VipsImage lazy = Open(bytes, format, VipsEnums.Access.Random);
            try
            {
                // Decode every pixel now, so a corrupt or cut-off image is refused here and not in a
                // later resize or encode.
                return new LoadedImage(lazy.CopyMemory(), format);
            }
            catch (VipsException ex)
            {
                throw new ImageRefusedException(format, ex);
            }
        }

        /// <summary>
        /// The image of <paramref name="bytes"/> from the one libvips loader of <paramref name="format"/>,
        /// which fails on the first error it meets. A GIF gives its first frame.
        /// </summary>
        private static VipsImage Open(ReadOnlySpan<byte> bytes, ImageFormat format, VipsEnums.Access access)
        {
            _ = VipsConfigured.Value;
            byte[] buffer = bytes.ToArray();
            VipsEnums.FailOn failOn = VipsEnums.FailOn.Error;
            try
            {
                return format.MimeType switch
                {
                    "image/jpeg" => VipsImage.JpegloadBuffer(buffer, access: access, failOn: failOn),
                    "image/png" => VipsImage.PngloadBuffer(buffer, access: access, failOn: failOn),
                    "image/webp" => VipsImage.WebploadBuffer(buffer, access: access, failOn: failOn),
                    "image/gif" => VipsImage.GifloadBuffer(buffer, access: access, failOn: failOn),
                    "image/tiff" => VipsImage.TiffloadBuffer(buffer, access: access, failOn: failOn),
                    _ => throw new ArgumentOutOfRangeException(nameof(format), format.MimeType, "No libvips loader is allowed for this format."),
                };
            }
            catch (VipsException ex)
            {
                throw new ImageRefusedException(format, ex);
            }
        }

        /// <summary>
        /// The format whose signature starts <paramref name="bytes"/>, or null when it is none the reader
        /// knows: JPEG, PNG, WebP, GIF, TIFF (classic and BigTIFF, either byte order) or BMP.
        /// </summary>
        private static ImageFormat? SignatureOf(ReadOnlySpan<byte> bytes)
        {
            if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]))
                return ImageFormat.Jpeg;
            if (bytes.StartsWith((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]))
                return ImageFormat.Png;
            if (bytes.StartsWith("GIF87a"u8) || bytes.StartsWith("GIF89a"u8))
                return ImageFormat.Gif;
            if (bytes.Length >= 12 && bytes.StartsWith("RIFF"u8) && bytes[8..12].SequenceEqual("WEBP"u8))
                return ImageFormat.Webp;
            if (bytes.StartsWith("II*\0"u8) || bytes.StartsWith("MM\0*"u8) || bytes.StartsWith("II+\0"u8) || bytes.StartsWith("MM\0+"u8))
                return Tiff;
            if (bytes.StartsWith("BM"u8))
                return Bmp;
            return null;
        }

        /// <summary>
        /// A BMP's size from its info header (OS/2's 12-byte one or Windows' 40-byte and later ones),
        /// or null when the header is cut off or names no size. A negative height marks a top-down BMP.
        /// </summary>
        private static ImageSize? BmpSize(ReadOnlySpan<byte> bytes)
        {
            if (bytes.Length < 18)
                return null;

            uint infoHeaderSize = BinaryPrimitives.ReadUInt32LittleEndian(bytes[14..]);
            if (infoHeaderSize == 12 && bytes.Length >= 22)
                return Positive(BinaryPrimitives.ReadUInt16LittleEndian(bytes[18..]), BinaryPrimitives.ReadUInt16LittleEndian(bytes[20..]));
            if (infoHeaderSize >= 40 && bytes.Length >= 26)
                return Positive(BinaryPrimitives.ReadInt32LittleEndian(bytes[18..]), Math.Abs((long)BinaryPrimitives.ReadInt32LittleEndian(bytes[22..])));
            return null;

            static ImageSize? Positive(long width, long height) =>
                width is > 0 and <= int.MaxValue && height is > 0 and <= int.MaxValue ? new ImageSize((int)width, (int)height) : null;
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
        private VipsImage _image;

        internal LoadedImage(VipsImage image, ImageFormat format)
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
            // noRotate: the pixels keep their stored orientation and the EXIF orientation stays for
            // the browser, as before the resize.
            VipsImage resized = _image.ThumbnailImage(bounds.Width, height: bounds.Height, size: VipsEnums.Size.Both, noRotate: true);
            _image.Dispose();
            _image = resized;
        }

        /// <summary>
        /// The image encoded as lossy WebP.
        /// </summary>
        /// <param name="quality">Compression quality, 1 to 100.</param>
        public Task<byte[]> EncodeWebpAsync(int quality) =>
            Task.FromResult(_image.WebpsaveBuffer(q: quality, lossless: false));

        /// <summary>Frees the decoded pixels.</summary>
        public void Dispose() => _image.Dispose();
    }
}
