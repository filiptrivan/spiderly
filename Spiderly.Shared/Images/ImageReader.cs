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
    /// picks a loader from the bytes. The reader reads the signature itself
    /// (<see cref="ImageSignatures.FormatOf"/>) and calls the one libvips loader of that format, or none:
    /// <list type="bullet">
    /// <item><see cref="Load"/> calls only the loaders of <see cref="DecodedFormats"/>, so no other decoder
    /// runs on the bytes, not even before a check.</item>
    /// <item><see cref="Identify"/> reads only a header: with the loader of a decoded format, and by hand
    /// for a BMP, QOI, PBM or TGA, which the bundled libvips does not read.</item>
    /// </list>
    /// libvips' untrusted loaders (ImageMagick, MATLAB, FITS and others) stay blocked for the process.
    /// The bundled libvips has no HEVC decoder: its libheif holds only the AOM AV1 codec (measured
    /// 2026-12-22 on NetVips.Native 8.18.6, linux-x64). So the reader does not know HEIC. It refuses a
    /// HEIC with no format, as it refuses any other unknown bytes.
    /// </remarks>
    public static class ImageReader
    {
        /// <summary>
        /// The formats <see cref="Load"/> decodes: JPEG, PNG, WebP, GIF, AVIF and TIFF. A decode of any
        /// other format is refused.
        /// </summary>
        public static IReadOnlyList<ImageFormat> DecodedFormats { get; } =
            [ImageFormat.Jpeg, ImageFormat.Png, ImageFormat.Webp, ImageFormat.Gif, ImageFormat.Avif, ImageFormat.Tiff];

        /// <summary>
        /// The one libvips loader of each format in <see cref="DecodedFormats"/>. Each fails on the first
        /// error it meets. <c>n: -1</c> loads every frame of an animation, one below the other. An AVIF
        /// (libvips's heif loader) and a TIFF load their first image or page only.
        /// </summary>
        private static readonly Dictionary<ImageFormat, Func<byte[], VipsEnums.Access, VipsImage>> Loaders = new()
        {
            [ImageFormat.Jpeg] = (buffer, access) => VipsImage.JpegloadBuffer(buffer, access: access, failOn: VipsEnums.FailOn.Error),
            [ImageFormat.Png] = (buffer, access) => VipsImage.PngloadBuffer(buffer, access: access, failOn: VipsEnums.FailOn.Error),
            [ImageFormat.Webp] = (buffer, access) => VipsImage.WebploadBuffer(buffer, n: -1, access: access, failOn: VipsEnums.FailOn.Error),
            [ImageFormat.Gif] = (buffer, access) => VipsImage.GifloadBuffer(buffer, n: -1, access: access, failOn: VipsEnums.FailOn.Error),
            [ImageFormat.Avif] = (buffer, access) => VipsImage.HeifloadBuffer(buffer, access: access, failOn: VipsEnums.FailOn.Error),
            [ImageFormat.Tiff] = (buffer, access) => VipsImage.TiffloadBuffer(buffer, access: access, failOn: VipsEnums.FailOn.Error),
        };

        // Process-wide, applied on the first call that reaches libvips. PublicationOnly caches no
        // exception, so a missing native library fails each such call and not the type.
        private static readonly Lazy<bool> VipsConfigured = new(() =>
        {
            NetVips.NetVips.BlockUntrusted = true;
            return true;
        }, LazyThreadSafetyMode.PublicationOnly);

        /// <summary>
        /// The format of <paramref name="bytes"/>, read from its signature with no decode.
        /// </summary>
        /// <exception cref="ImageRefusedException">The bytes match no image format the reader knows.</exception>
        public static ImageFormat DetectFormat(ReadOnlySpan<byte> bytes) =>
            ImageSignatures.FormatOf(bytes) ?? throw new ImageRefusedException(null);

        /// <summary>
        /// The size, format and page count of <paramref name="bytes"/>, read from its header with no
        /// decode. The size of an animation or a TIFF of more pages is the size of its first frame or page.
        /// </summary>
        /// <exception cref="ImageRefusedException">The bytes are no image the reader can read.</exception>
        public static ImageHeader Identify(ReadOnlySpan<byte> bytes)
        {
            ImageFormat format = DetectFormat(bytes);
            if (!Loaders.ContainsKey(format))
                return new ImageHeader(ImageSignatures.SizeOf(format, bytes) ?? throw new ImageRefusedException(format), format);

            // The loaders are lazy: until a pixel is asked for, they read only the header. A loader
            // sets n-pages only on a format that can hold more than one page or frame.
            using VipsImage header = Open(bytes, format, VipsEnums.Access.Sequential);
            int pages = header.GetTypeOf("n-pages") == GValue.GIntType ? (int)header.Get("n-pages") : 1;
            return new ImageHeader(new ImageSize(header.Width, header.PageHeight), format, pages);
        }

        /// <summary>
        /// Decodes <paramref name="bytes"/> into an image that a caller resizes and encodes. An animated
        /// GIF or WebP keeps every frame. The caller disposes it.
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

        private static VipsImage Open(ReadOnlySpan<byte> bytes, ImageFormat format, VipsEnums.Access access)
        {
            _ = VipsConfigured.Value;
            try
            {
                return Loaders[format](bytes.ToArray(), access);
            }
            catch (VipsException ex)
            {
                throw new ImageRefusedException(format, ex);
            }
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

        /// <summary>AVIF, <c>image/avif</c>.</summary>
        public static readonly ImageFormat Avif = new("image/avif");

        /// <summary>TIFF, <c>image/tiff</c>. The reader decodes its first page.</summary>
        public static readonly ImageFormat Tiff = new("image/tiff");

        /// <summary>BMP, <c>image/bmp</c>. The reader reads its size, and does not decode it.</summary>
        public static readonly ImageFormat Bmp = new("image/bmp");

        /// <summary>PBM, PGM or PPM, <c>image/x-portable-pixmap</c>. The reader reads its size, and does not decode it.</summary>
        public static readonly ImageFormat Pbm = new("image/x-portable-pixmap");

        /// <summary>TGA, <c>image/tga</c>. The reader reads its size, and does not decode it.</summary>
        public static readonly ImageFormat Tga = new("image/tga");

        /// <summary>QOI, <c>image/qoi</c>. The reader reads its size, and does not decode it.</summary>
        public static readonly ImageFormat Qoi = new("image/qoi");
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
    /// <param name="Pages">The image's pages or frames: 2 or more for an animated GIF or WebP, or a TIFF
    /// of more pages, else 1. For an AVIF, it counts the top-level images, not the frames of a sequence.</param>
    public sealed record ImageHeader(ImageSize Size, ImageFormat Format, int Pages = 1);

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

        /// <summary>
        /// The image's size in pixels now, after any <see cref="ResizeToFit"/>. The size of an
        /// animation is the size of one frame.
        /// </summary>
        public ImageSize Size => new(_image.Width, _image.PageHeight);

        /// <summary>
        /// Scales the image, aspect ratio kept, so it fits within <paramref name="bounds"/>; a smaller
        /// image is scaled up to touch them. Each frame of an animation is scaled.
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
        /// The image encoded as lossy WebP, animated when the image is an animation.
        /// </summary>
        /// <param name="quality">Compression quality, 1 to 100.</param>
        public Task<byte[]> EncodeWebpAsync(int quality) =>
            Task.FromResult(_image.WebpsaveBuffer(q: quality, lossless: false));

        /// <summary>Frees the decoded pixels.</summary>
        public void Dispose() => _image.Dispose();
    }
}
