using Spiderly.Shared.Exceptions;
using Spiderly.Shared.Images;

namespace Spiderly.Shared.Tests
{
    /// <summary>
    /// Drives <see cref="ImageReader"/> through its public methods only, from committed fixture files
    /// (<c>Fixtures/Images</c>, each 6 × 4 pixels), so the same tests pass unchanged when another
    /// library replaces ImageSharp inside it (NetVips is planned, 2026-11-30).
    /// </summary>
    public class ImageReaderTests
    {
        public static TheoryData<string, string> Fixtures => new()
        {
            { "six-by-four.jpg", "image/jpeg" },
            { "six-by-four.png", "image/png" },
            { "six-by-four.webp", "image/webp" },
            { "six-by-four.gif", "image/gif" },
        };

        private static byte[] Fixture(string name) =>
            File.ReadAllBytes(RepoFiles.FullPath($"Spiderly.Shared.Tests/Fixtures/Images/{name}"));

        [Theory]
        [MemberData(nameof(Fixtures))]
        public void Identify_GivesTheWidthHeightAndFormat(string fixture, string mimeType)
        {
            ImageHeader header = ImageReader.Identify(Fixture(fixture));

            Assert.Equal(new ImageSize(6, 4), header.Size);
            Assert.Equal(new ImageFormat(mimeType), header.Format);
        }

        [Theory]
        [MemberData(nameof(Fixtures))]
        public void DetectFormat_GivesTheFormat(string fixture, string mimeType)
        {
            Assert.Equal(new ImageFormat(mimeType), ImageReader.DetectFormat(Fixture(fixture)));
        }

        [Theory]
        [MemberData(nameof(Fixtures))]
        public async Task Load_ThenResizeToFit_GivesAnImageOfTheAskedSize(string fixture, string mimeType)
        {
            using LoadedImage image = ImageReader.Load(Fixture(fixture));
            Assert.Equal(new ImageFormat(mimeType), image.Format);
            Assert.Equal(new ImageSize(6, 4), image.Size);

            image.ResizeToFit(new ImageSize(3, 2));
            byte[] webp = await image.EncodeWebpAsync(quality: 85);

            Assert.Equal(new ImageSize(3, 2), image.Size);
            Assert.Equal(new ImageHeader(new ImageSize(3, 2), ImageFormat.Webp), ImageReader.Identify(webp));
        }

        [Fact]
        public void ResizeToFit_KeepsTheAspectRatioWithinTheBounds()
        {
            using LoadedImage image = ImageReader.Load(Fixture("six-by-four.png"));

            image.ResizeToFit(new ImageSize(3, 3));

            Assert.Equal(new ImageSize(3, 2), image.Size);
        }

        [Fact]
        public void BytesOfNoImageFormat_AreRefusedWithNoFormat()
        {
            byte[] text = "not an image"u8.ToArray();

            Assert.Null(Assert.Throws<ImageRefusedException>(() => ImageReader.Identify(text)).Format);
            Assert.Null(Assert.Throws<ImageRefusedException>(() => ImageReader.DetectFormat(text)).Format);
            Assert.Null(Assert.Throws<ImageRefusedException>(() => ImageReader.Load(text)).Format);
        }

        [Fact]
        public void ACutOffImage_IsRefusedNamingItsFormat()
        {
            byte[] cutOff = Fixture("six-by-four.png")[..20];

            ImageRefusedException refusal = Assert.Throws<ImageRefusedException>(() => ImageReader.Load(cutOff));

            Assert.Equal(ImageFormat.Png, refusal.Format);
        }

        /// <summary>
        /// Formats ImageSharp knows but the reader does not decode (GHSA-v76p-62qx-wwq2). The fax one is a
        /// hand-built tiled TIFF (tags 322 to 325) with CCITT Group 4 compression: the decoder the advisory names.
        /// </summary>
        public static TheoryData<string, string> RefusedFixtures => new()
        {
            { "six-by-four.tiff", "image/tiff" },
            { "six-by-four.bmp", "image/bmp" },
            { "six-by-four-fax-tiled.tiff", "image/tiff" },
        };

        [Theory]
        [MemberData(nameof(RefusedFixtures))]
        public void Load_OfAFormatOutsideTheAllowlist_IsRefusedNamingItsFormat(string fixture, string mimeType)
        {
            ImageRefusedException refusal = Assert.Throws<ImageRefusedException>(() => ImageReader.Load(Fixture(fixture)));

            Assert.Equal(new ImageFormat(mimeType), refusal.Format);
            Assert.Contains(mimeType, refusal.Message);
        }

        [Theory]
        [MemberData(nameof(RefusedFixtures))]
        public void Identify_OfAFormatOutsideTheAllowlist_StillGivesTheWidthHeightAndFormat(string fixture, string mimeType)
        {
            ImageHeader header = ImageReader.Identify(Fixture(fixture));

            Assert.Equal(new ImageSize(6, 4), header.Size);
            Assert.Equal(new ImageFormat(mimeType), header.Format);
            Assert.Equal(new ImageFormat(mimeType), ImageReader.DetectFormat(Fixture(fixture)));
        }

        [Fact]
        public void DecodedFormats_AreJpegPngWebpAndGif()
        {
            Assert.Equal([ImageFormat.Jpeg, ImageFormat.Png, ImageFormat.Webp, ImageFormat.Gif], ImageReader.DecodedFormats);
        }

        /// <summary>
        /// The allowlist sits in the decode configuration: it registers only the four decoders, so no
        /// other decoder can run, not even before a check.
        /// </summary>
        [Fact]
        public void TheDecodeConfiguration_RegistersOnlyTheFourDecoders()
        {
            SixLabors.ImageSharp.Formats.ImageFormatManager formats = ImageReader.DecodeConfiguration.ImageFormatsManager;

            Assert.Equal(
                ["image/jpeg", "image/png", "image/webp", "image/gif"],
                formats.ImageFormats.Select(format => format.DefaultMimeType));
            Assert.All(formats.ImageFormats, format => Assert.NotNull(formats.GetDecoder(format)));
        }

        /// <summary>The fax fixture is what its name says, read from its header with no decode.</summary>
        [Fact]
        public void TheFaxFixture_IsCcittGroup4Compressed()
        {
            SixLabors.ImageSharp.ImageInfo info = SixLabors.ImageSharp.Image.Identify(Fixture("six-by-four-fax-tiled.tiff"));

            Assert.Equal(
                SixLabors.ImageSharp.Formats.Tiff.Constants.TiffCompression.CcittGroup4Fax,
                SixLabors.ImageSharp.MetadataExtensions.GetTiffMetadata(info.FrameMetadataCollection[0]).Compression);
        }

        private const string ReaderPath ="Spiderly.Shared/Images/ImageReader.cs";

        /// <summary>
        /// Keeps the image library behind the reader: no shipped Spiderly C# file but the reader's own
        /// names an ImageSharp namespace. Test projects may, to build fixtures.
        /// </summary>
        [Fact]
        public void OnlyTheReaderNamesImageSharp()
        {
            string root = RepoFiles.FullPath("");
            string[] skipped = ["bin", "obj", "node_modules"];

            Dictionary<string, string> shipped = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/'))
                .Where(path => !path.Split('/').Any(part => skipped.Contains(part) || part.EndsWith("Tests", StringComparison.Ordinal)))
                .ToDictionary(path => path, path => File.ReadAllText(Path.Combine(root, path)));

            Assert.Contains(ReaderPath, shipped.Keys);
            Assert.Empty(NamingImageSharpOutsideTheReader(shipped));
        }

        [Fact]
        public void NegativeControl_a_file_naming_SixLabors_is_reported()
        {
            Dictionary<string, string> files = new()
            {
                [ReaderPath] = "using SixLabors.ImageSharp;",
                ["Spiderly.Shared/Helpers/Helper.cs"] = "using SixLabors.ImageSharp.Processing;",
                ["Spiderly.Shared/Helpers/Other.cs"] = "using System;",
            };

            Assert.Equal(["Spiderly.Shared/Helpers/Helper.cs"], NamingImageSharpOutsideTheReader(files));
        }

        /// <summary>The paths in <paramref name="files"/> (path to text), the reader's left out, whose text names <c>SixLabors.</c>.</summary>
        private static List<string> NamingImageSharpOutsideTheReader(IReadOnlyDictionary<string, string> files) =>
            files.Where(file => file.Key != ReaderPath && file.Value.Contains("SixLabors.", StringComparison.Ordinal))
                .Select(file => file.Key)
                .ToList();
    }
}
