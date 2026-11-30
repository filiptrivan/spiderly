using System.Buffers.Binary;
using Spiderly.Shared.Images;

namespace Spiderly.Shared.Tests
{
    /// <summary>
    /// The <see cref="ImageReader"/> tests bound to NetVips, the library inside it, kept apart from
    /// <see cref="ImageReaderTests"/> so that class passes unchanged when another library replaces
    /// NetVips. Rewrite this class with that library.
    /// </summary>
    public class ImageReaderNetVipsTests
    {
        private const string ReaderPath = "Spiderly.Shared/Images/ImageReader.cs";

        /// <summary>
        /// Keeps the image library behind the reader: no shipped Spiderly C# file but the reader's own
        /// names NetVips. Test projects may.
        /// </summary>
        [Fact]
        public void OnlyTheReaderNamesNetVips()
        {
            string root = RepoFiles.FullPath("");
            string[] skipped = ["bin", "obj", "node_modules"];

            Dictionary<string, string> shipped = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/'))
                .Where(path => !path.Split('/').Any(part => skipped.Contains(part) || part.EndsWith("Tests", StringComparison.Ordinal)))
                .ToDictionary(path => path, path => File.ReadAllText(Path.Combine(root, path)));

            Assert.Contains("NetVips", shipped[ReaderPath], StringComparison.Ordinal);
            Assert.Empty(NamingNetVipsOutsideTheReader(shipped));
        }

        [Fact]
        public void NegativeControl_a_file_naming_NetVips_is_reported()
        {
            Dictionary<string, string> files = new()
            {
                [ReaderPath] = "using NetVips;",
                ["Spiderly.Shared/Helpers/Helper.cs"] = "using VipsImage = NetVips.Image;",
                ["Spiderly.Shared/Helpers/Other.cs"] = "using System;",
            };

            Assert.Equal(["Spiderly.Shared/Helpers/Helper.cs"], NamingNetVipsOutsideTheReader(files));
        }

        /// <summary>
        /// The fax fixture is what its name says: CCITT Group 4 compression (TIFF tag 259, value 4), the
        /// decoder of ImageSharp's GHSA-v76p-62qx-wwq2, and tiled (tag 322). Read by hand from its first
        /// directory, so no decoder runs.
        /// </summary>
        [Fact]
        public void TheFaxFixture_IsATiledCcittGroup4Tiff()
        {
            Dictionary<ushort, uint> tags = FirstDirectoryTags(ImageReaderTests.Fixture("six-by-four-fax-tiled.tiff"));

            Assert.Equal(4u, tags[259]);
            Assert.True(tags.ContainsKey(322));
        }

        /// <summary>
        /// An animation stays one: the WebP of a resized two-frame GIF or WebP holds two frames, as
        /// ImageSharp's did (measured 2026-11-30).
        /// </summary>
        [Theory]
        [MemberData(nameof(ImageReaderAnimationTests.Animations), MemberType = typeof(ImageReaderAnimationTests))]
        public async Task TheWebpOfAResizedAnimation_KeepsEachFrame(string fixture, string mimeType)
        {
            using LoadedImage image = ImageReader.Load(ImageReaderTests.Fixture(fixture));
            Assert.Equal(new ImageFormat(mimeType), image.Format);
            image.ResizeToFit(new ImageSize(3, 3));

            using NetVips.Image webp = NetVips.Image.WebploadBuffer(await image.EncodeWebpAsync(quality: 85), n: -1);

            Assert.Equal(2, webp.Get("n-pages"));
            Assert.Equal((3, 2), (webp.Width, webp.PageHeight));
        }

        /// <summary>The paths in <paramref name="files"/> (path to text), the reader's left out, whose text names <c>NetVips</c>.</summary>
        private static List<string> NamingNetVipsOutsideTheReader(IReadOnlyDictionary<string, string> files) =>
            files.Where(file => file.Key != ReaderPath && file.Value.Contains("NetVips", StringComparison.Ordinal))
                .Select(file => file.Key)
                .ToList();

        /// <summary>Each tag of a classic TIFF's first directory, with its value when it is one SHORT or LONG.</summary>
        private static Dictionary<ushort, uint> FirstDirectoryTags(byte[] tiff)
        {
            bool little = tiff[0] == (byte)'I';
            ushort U16(int at) => little ? BinaryPrimitives.ReadUInt16LittleEndian(tiff.AsSpan(at)) : BinaryPrimitives.ReadUInt16BigEndian(tiff.AsSpan(at));
            uint U32(int at) => little ? BinaryPrimitives.ReadUInt32LittleEndian(tiff.AsSpan(at)) : BinaryPrimitives.ReadUInt32BigEndian(tiff.AsSpan(at));

            int directory = (int)U32(4);
            Dictionary<ushort, uint> tags = [];
            for (int entry = directory + 2; entry < directory + 2 + U16(directory) * 12; entry += 12)
                tags[U16(entry)] = U16(entry + 2) == 3 ? U16(entry + 8) : U32(entry + 8);
            return tags;
        }
    }
}
