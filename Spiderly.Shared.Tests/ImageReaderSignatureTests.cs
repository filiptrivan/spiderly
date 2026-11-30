using Spiderly.Shared.Exceptions;
using Spiderly.Shared.Images;

namespace Spiderly.Shared.Tests
{
    /// <summary>
    /// The signatures and the BMP header that <see cref="ImageReader"/> reads by hand, from hand-built
    /// bytes, beside the fixture files of <see cref="ImageReaderTests"/>.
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
            { [] },
        };

        [Theory]
        [MemberData(nameof(NoSignatures))]
        public void DetectFormat_OfNearMissBytes_IsRefusedWithNoFormat(byte[] bytes)
        {
            Assert.Null(Assert.Throws<ImageRefusedException>(() => ImageReader.DetectFormat(bytes)).Format);
        }

        /// <summary>A Windows BMP header: file header, then a 40-byte info header.</summary>
        private static byte[] WindowsBmp(int width, int height)
        {
            byte[] bytes = new byte[54];
            "BM"u8.CopyTo(bytes);
            BitConverter.TryWriteBytes(bytes.AsSpan(14), 40u);
            BitConverter.TryWriteBytes(bytes.AsSpan(18), width);
            BitConverter.TryWriteBytes(bytes.AsSpan(22), height);
            return bytes;
        }

        [Fact]
        public void Identify_OfATopDownBmp_GivesItsHeightAsPositive()
        {
            Assert.Equal(new ImageSize(7, 5), ImageReader.Identify(WindowsBmp(7, -5)).Size);
        }

        [Fact]
        public void Identify_OfAnOs2Bmp_ReadsItsTwelveByteHeader()
        {
            byte[] bytes = new byte[26];
            "BM"u8.CopyTo(bytes);
            BitConverter.TryWriteBytes(bytes.AsSpan(14), 12u);
            BitConverter.TryWriteBytes(bytes.AsSpan(18), (ushort)9);
            BitConverter.TryWriteBytes(bytes.AsSpan(20), (ushort)3);

            Assert.Equal(new ImageHeader(new ImageSize(9, 3), new ImageFormat("image/bmp")), ImageReader.Identify(bytes));
        }

        public static TheoryData<byte[]> UnreadableBmps => new()
        {
            { WindowsBmp(6, 4)[..25] },
            { WindowsBmp(6, 4)[..17] },
            { WindowsBmp(0, 4) },
            { WindowsBmp(-6, 4) },
            { WindowsBmp(6, 0) },
            { "BM"u8.ToArray().Concat(new byte[12]).Concat(BitConverter.GetBytes(13u)).Concat(new byte[8]).ToArray() },
            { "BM"u8.ToArray().Concat(new byte[12]).Concat(BitConverter.GetBytes(12u)).Concat(new byte[3]).ToArray() },
        };

        [Theory]
        [MemberData(nameof(UnreadableBmps))]
        public void Identify_OfABmpWithNoSize_IsRefusedNamingBmp(byte[] bytes)
        {
            ImageRefusedException refusal = Assert.Throws<ImageRefusedException>(() => ImageReader.Identify(bytes));

            Assert.Equal(new ImageFormat("image/bmp"), refusal.Format);
            Assert.Equal("The image reader cannot read this image/bmp image.", refusal.Message);
        }
    }
}
