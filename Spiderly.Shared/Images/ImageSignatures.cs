using System.Buffers.Binary;

namespace Spiderly.Shared.Images
{
    /// <summary>
    /// What <see cref="ImageReader"/> reads by hand, with no image library: the format a signature names,
    /// and the size in the header of each format whose header the library does not read.
    /// </summary>
    /// <remarks>
    /// The formats are the nine ImageSharp 3.1.12 knew, so a size or format read names each one as it did
    /// when ImageSharp was the reader's library, and AVIF. Each detection agrees with ImageSharp's on
    /// valid files. It also takes a short header, and BigTIFF, which ImageSharp refused.
    /// </remarks>
    internal static class ImageSignatures
    {
        /// <summary>
        /// The format whose signature starts <paramref name="bytes"/>, or null when it is none the reader
        /// knows. TGA has no signature, so its header test runs last, as in ImageSharp.
        /// </summary>
        internal static ImageFormat? FormatOf(ReadOnlySpan<byte> bytes)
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
                return ImageFormat.Tiff;
            if (IsAvif(bytes))
                return ImageFormat.Avif;
            if (bytes.StartsWith("BM"u8))
                return ImageFormat.Bmp;
            if (bytes.Length >= 14 && bytes.StartsWith("qoif"u8))
                return ImageFormat.Qoi;
            if (bytes.Length >= 2 && bytes[0] == (byte)'P' && bytes[1] is >= (byte)'1' and <= (byte)'6')
                return ImageFormat.Pbm;
            if (IsTgaHeader(bytes))
                return ImageFormat.Tga;
            return null;
        }

        /// <summary>
        /// An AVIF: an ISO-BMFF <c>ftyp</c> box whose major brand is <c>avif</c> (a still image) or
        /// <c>avis</c> (a sequence). Some encoders write the general HEIF brand <c>mif1</c>, <c>msf1</c>
        /// or <c>miaf</c> as the major brand, with <c>avif</c> or <c>avis</c> among the compatible
        /// brands. libheif reads both kinds. A HEIC major brand is never an AVIF.
        /// </summary>
        private static bool IsAvif(ReadOnlySpan<byte> bytes)
        {
            if (bytes.Length < 12 || !bytes[4..8].SequenceEqual("ftyp"u8))
                return false;

            ReadOnlySpan<byte> major = bytes[8..12];
            if (IsAvifBrand(major))
                return true;
            if (!(major.SequenceEqual("mif1"u8) || major.SequenceEqual("msf1"u8) || major.SequenceEqual("miaf"u8)))
                return false;

            // The ftyp box: its size, "ftyp", the major brand, a minor version, then the compatible brands.
            int boxEnd = (int)Math.Min(BinaryPrimitives.ReadUInt32BigEndian(bytes), (uint)bytes.Length);
            for (int at = 16; at + 4 <= boxEnd; at += 4)
            {
                if (IsAvifBrand(bytes[at..(at + 4)]))
                    return true;
            }
            return false;
        }

        private static bool IsAvifBrand(ReadOnlySpan<byte> brand) => brand.SequenceEqual("avif"u8) || brand.SequenceEqual("avis"u8);

        /// <summary>
        /// The size in the header of a BMP, QOI, PBM or TGA, or null when the header is cut off, is broken,
        /// or names no size.
        /// </summary>
        internal static ImageSize? SizeOf(ImageFormat format, ReadOnlySpan<byte> bytes)
        {
            if (format == ImageFormat.Bmp)
                return BmpSize(bytes);
            if (format == ImageFormat.Qoi)
                return QoiSize(bytes);
            if (format == ImageFormat.Pbm)
                return PbmSize(bytes);
            if (format == ImageFormat.Tga)
                return Positive(BinaryPrimitives.ReadUInt16LittleEndian(bytes[12..]), BinaryPrimitives.ReadUInt16LittleEndian(bytes[14..]));
            throw new ArgumentOutOfRangeException(nameof(format), format.MimeType, "The reader reads no header of this format by hand.");
        }

        /// <summary>
        /// A TGA header, as ImageSharp's detector reads one: a color map type of 0 or 1, an image type it
        /// knows, an empty color map specification when there is no color map, and no zero width or height.
        /// </summary>
        private static bool IsTgaHeader(ReadOnlySpan<byte> bytes) =>
            bytes.Length >= 16
            && bytes[1] is 0 or 1
            && bytes[2] is 0 or 1 or 2 or 3 or 9 or 10 or 11
            && (bytes[1] == 1 || bytes[3..8].IndexOfAnyExcept((byte)0) < 0)
            && BinaryPrimitives.ReadUInt16LittleEndian(bytes[12..]) != 0
            && BinaryPrimitives.ReadUInt16LittleEndian(bytes[14..]) != 0;

        /// <summary>
        /// A BMP's size from its info header (OS/2's 12-byte one or Windows' 40-byte and later ones). A
        /// negative height marks a top-down BMP.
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
        }

        /// <summary>A QOI's size, big-endian after <c>qoif</c>, with 3 or 4 channels and a color space of 0 or 1.</summary>
        private static ImageSize? QoiSize(ReadOnlySpan<byte> bytes) =>
            bytes[12] is 3 or 4 && bytes[13] is 0 or 1
                ? Positive(BinaryPrimitives.ReadUInt32BigEndian(bytes[4..]), BinaryPrimitives.ReadUInt32BigEndian(bytes[8..]))
                : null;

        /// <summary>
        /// A PBM, PGM or PPM's size: the first two decimal numbers after its magic number, each after white
        /// space, where a <c>#</c> starts a comment that runs to the end of its line.
        /// </summary>
        private static ImageSize? PbmSize(ReadOnlySpan<byte> bytes)
        {
            int at = 2;
            long? width = NextNumber(bytes, ref at);
            long? height = width is null ? null : NextNumber(bytes, ref at);
            return width is { } w && height is { } h ? Positive(w, h) : null;
        }

        /// <summary>The decimal number after the white space and comments at <paramref name="at"/>, or null.</summary>
        private static long? NextNumber(ReadOnlySpan<byte> bytes, ref int at)
        {
            int start = at;
            while (at < bytes.Length)
            {
                if (bytes[at] == (byte)'#')
                {
                    while (at < bytes.Length && bytes[at] is not ((byte)'\n' or (byte)'\r'))
                        at++;
                }
                else if (IsPbmSpace(bytes[at]))
                {
                    at++;
                }
                else
                {
                    break;
                }
            }

            if (at == start)
                return null;

            long number = 0;
            int digits = 0;
            for (; at < bytes.Length && bytes[at] is >= (byte)'0' and <= (byte)'9' && digits < 10; at++, digits++)
                number = number * 10 + (bytes[at] - '0');

            bool ended = at == bytes.Length || IsPbmSpace(bytes[at]) || bytes[at] == (byte)'#';
            return digits > 0 && ended ? number : null;
        }

        private static bool IsPbmSpace(byte b) => b is (byte)' ' or (byte)'\t' or (byte)'\n' or (byte)'\r' or (byte)'\v' or (byte)'\f';

        private static ImageSize? Positive(long width, long height) =>
            width is > 0 and <= int.MaxValue && height is > 0 and <= int.MaxValue ? new ImageSize((int)width, (int)height) : null;
    }
}
