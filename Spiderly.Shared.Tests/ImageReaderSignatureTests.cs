using System.Buffers.Binary;
using System.Text;
using Spiderly.Shared.Exceptions;
using Spiderly.Shared.Images;

namespace Spiderly.Shared.Tests
{
    /// <summary>
    /// What <see cref="ImageReader"/> reads by hand: each signature, and the header of a BMP, QOI, PBM
    /// or TGA. The cases come from what ImageSharp 3.1.12 named, measured on the same bytes on 2026-11-30,
    /// since a size or format read names each format it knew.
    /// </summary>
    public class ImageReaderSignatureTests
    {
        public static TheoryData<byte[], string> Signatures => new()
        {
            { [0xFF, 0xD8, 0xFF, 0xE0], "image/jpeg" },
            { [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A], "image/png" },
            { "GIF87a"u8.ToArray(), "image/gif" },
            { "GIF89a"u8.ToArray(), "image/gif" },
            { "RIFF\0\0\0\0WEBP"u8.ToArray(), "image/webp" },
            { "II*\0"u8.ToArray(), "image/tiff" },
            { "MM\0*"u8.ToArray(), "image/tiff" },
            { "II+\0"u8.ToArray(), "image/tiff" },
            { "MM\0+"u8.ToArray(), "image/tiff" },
            { "BM"u8.ToArray(), "image/bmp" },
            { Qoi(6, 4), "image/qoi" },
            { "P1"u8.ToArray(), "image/x-portable-pixmap" },
            { "P6"u8.ToArray(), "image/x-portable-pixmap" },
            { Tga(), "image/tga" },
            { Tga(imageType: 0), "image/tga" },
            { Tga(imageType: 11), "image/tga" },
            { Tga(colorMapType: 1, colorMap: [0, 0, 2, 0, 24]), "image/tga" },
            { Tga()[..16], "image/tga" },
        };

        [Theory]
        [MemberData(nameof(Signatures))]
        public void DetectFormat_ReadsEachSignature(byte[] bytes, string mimeType)
        {
            Assert.Equal(new ImageFormat(mimeType), ImageReader.DetectFormat(bytes));
        }

        public static TheoryData<byte[]> NoSignatures => new()
        {
            { [0xFF, 0xD8] },
            { [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A] },
            { "GIF88a"u8.ToArray() },
            { "RIFF\0\0\0\0WAVE"u8.ToArray() },
            { "RIFF\0\0\0\0WEB"u8.ToArray() },
            { "II*X"u8.ToArray() },
            { "MM*\0"u8.ToArray() },
            { "B"u8.ToArray() },
            { Qoi(6, 4)[..13] },
            { "P0"u8.ToArray() },
            { "P7"u8.ToArray() },
            { "P"u8.ToArray() },
            { Tga(imageType: 4) },
            { Tga(imageType: 8) },
            { Tga(imageType: 12) },
            { Tga(colorMapType: 2) },
            { Tga(colorMap: [0, 0, 1, 0, 0]) },
            { Tga(colorMap: [1, 0, 0, 0, 0]) },
            { Tga(colorMap: [0, 0, 0, 0, 1]) },
            { Tga(width: 0) },
            { Tga(height: 0) },
            { Tga()[..15] },
            { [] },
        };

        [Theory]
        [MemberData(nameof(NoSignatures))]
        public void DetectFormat_OfNearMissBytes_IsRefusedWithNoFormat(byte[] bytes)
        {
            Assert.Null(Assert.Throws<ImageRefusedException>(() => ImageReader.DetectFormat(bytes)).Format);
        }

        public static TheoryData<string, string> HandReadFixtures => new()
        {
            { "six-by-four.bmp", "image/bmp" },
            { "six-by-four.qoi", "image/qoi" },
            { "six-by-four.ppm", "image/x-portable-pixmap" },
            { "six-by-four.tga", "image/tga" },
        };

        [Theory]
        [MemberData(nameof(HandReadFixtures))]
        public void Identify_OfAHandReadFixture_GivesItsSizeAndFormat_AndLoadRefusesIt(string fixture, string mimeType)
        {
            byte[] bytes = ImageReaderTests.Fixture(fixture);

            Assert.Equal(new ImageHeader(new ImageSize(6, 4), new ImageFormat(mimeType)), ImageReader.Identify(bytes));
            Assert.Equal(new ImageFormat(mimeType), Assert.Throws<ImageRefusedException>(() => ImageReader.Load(bytes)).Format);
        }

        public static TheoryData<byte[], int, int> HandReadSizes => new()
        {
            { Bmp(infoHeaderSize: 40, width: 7, height: -5), 7, 5 },
            { Bmp(infoHeaderSize: 124, width: 7, height: 5), 7, 5 },
            { Os2Bmp(9, 3), 9, 3 },
            { Qoi(300, 70000), 300, 70000 },
            { Qoi(6, 4, channels: 3, colorSpace: 1), 6, 4 },
            { Pbm("P6\n6 4\n255\n"), 6, 4 },
            { Pbm("P1 6\t4 "), 6, 4 },
            { Pbm("P5\n# a 9 9 comment\n6 4\n255\n"), 6, 4 },
            { Pbm("P6 6#comment\n4\n255\n"), 6, 4 },
            { Pbm("P4\r\n6\r\n4"), 6, 4 },
            { Pbm("P2\v6\f4\n"), 6, 4 },
            { Tga(width: 256, height: 300), 256, 300 },
        };

        [Theory]
        [MemberData(nameof(HandReadSizes))]
        public void Identify_ReadsTheSizeInAHandReadHeader(byte[] bytes, int width, int height)
        {
            Assert.Equal(new ImageSize(width, height), ImageReader.Identify(bytes).Size);
        }

        public static TheoryData<byte[], string> UnreadableHeaders => new()
        {
            { Bmp(40, 6, 4)[..25], "image/bmp" },
            { Bmp(40, 6, 4)[..17], "image/bmp" },
            { Bmp(40, 0, 4), "image/bmp" },
            { Bmp(40, -6, 4), "image/bmp" },
            { Bmp(40, 6, 0), "image/bmp" },
            { Bmp(13, 6, 4), "image/bmp" },
            { Os2Bmp(6, 4)[..21], "image/bmp" },
            { Os2Bmp(0, 4), "image/bmp" },
            { Qoi(0, 4), "image/qoi" },
            { Qoi(6, 0), "image/qoi" },
            { Qoi(6, 4, channels: 2), "image/qoi" },
            { Qoi(6, 4, channels: 5), "image/qoi" },
            { Qoi(6, 4, colorSpace: 2), "image/qoi" },
            { Pbm("P6"), "image/x-portable-pixmap" },
            { Pbm("P6\n"), "image/x-portable-pixmap" },
            { Pbm("P6\n6"), "image/x-portable-pixmap" },
            { Pbm("P6x6 4 255\n"), "image/x-portable-pixmap" },
            { Pbm("P6\n6x 4\n"), "image/x-portable-pixmap" },
            { Pbm("P6\n6 4x\n"), "image/x-portable-pixmap" },
            { Pbm("P6\n0 4\n"), "image/x-portable-pixmap" },
            { Pbm("P6\n6 0\n"), "image/x-portable-pixmap" },
            { Pbm("P6\n12345678901 4\n"), "image/x-portable-pixmap" },
            { Pbm("P6\n6\n# comment to the end"), "image/x-portable-pixmap" },
        };

        [Theory]
        [MemberData(nameof(UnreadableHeaders))]
        public void Identify_OfAHandReadHeaderWithNoSize_IsRefusedNamingItsFormat(byte[] bytes, string mimeType)
        {
            ImageRefusedException refusal = Assert.Throws<ImageRefusedException>(() => ImageReader.Identify(bytes));

            Assert.Equal(new ImageFormat(mimeType), refusal.Format);
            Assert.Equal($"The image reader cannot read this {mimeType} image.", refusal.Message);
        }

        /// <summary>A Windows BMP: a 14-byte file header, then an info header of <paramref name="infoHeaderSize"/> bytes.</summary>
        private static byte[] Bmp(uint infoHeaderSize, int width, int height)
        {
            byte[] bytes = new byte[14 + Math.Max(infoHeaderSize, 12)];
            "BM"u8.CopyTo(bytes);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(14), infoHeaderSize);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(18), width);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(22), height);
            return bytes;
        }

        /// <summary>An OS/2 BMP: a 14-byte file header, then a 12-byte info header with 16-bit sizes.</summary>
        private static byte[] Os2Bmp(ushort width, ushort height)
        {
            byte[] bytes = new byte[26];
            "BM"u8.CopyTo(bytes);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(14), 12);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(18), width);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(20), height);
            return bytes;
        }

        /// <summary>A QOI header: <c>qoif</c>, big-endian width and height, channels and color space.</summary>
        private static byte[] Qoi(uint width, uint height, byte channels = 4, byte colorSpace = 0)
        {
            byte[] bytes = new byte[14];
            "qoif"u8.CopyTo(bytes);
            BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(4), width);
            BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(8), height);
            bytes[12] = channels;
            bytes[13] = colorSpace;
            return bytes;
        }

        private static byte[] Pbm(string header) => Encoding.ASCII.GetBytes(header);

        /// <summary>An 18-byte TGA header; <paramref name="colorMap"/> is its 5-byte color map specification.</summary>
        private static byte[] Tga(byte colorMapType = 0, byte imageType = 2, byte[]? colorMap = null, ushort width = 6, ushort height = 4)
        {
            byte[] bytes = new byte[18];
            bytes[1] = colorMapType;
            bytes[2] = imageType;
            (colorMap ?? new byte[5]).CopyTo(bytes, 3);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(12), width);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(14), height);
            bytes[16] = 24;
            return bytes;
        }
    }
}
