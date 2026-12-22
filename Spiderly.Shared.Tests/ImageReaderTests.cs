using Spiderly.Shared.Exceptions;
using Spiderly.Shared.Images;

namespace Spiderly.Shared.Tests
{
    /// <summary>
    /// Drives <see cref="ImageReader"/> through its public methods only, from committed fixture files
    /// (<c>Fixtures/Images</c>, each 6 × 4 pixels), so the same tests pass unchanged when another
    /// library replaces the one inside it. They passed unchanged when NetVips replaced ImageSharp (2026-11-30).
    /// </summary>
    public class ImageReaderTests
    {
        public static TheoryData<string, string> Fixtures => new()
        {
            { "six-by-four.jpg", "image/jpeg" },
            { "six-by-four.png", "image/png" },
            { "six-by-four.webp", "image/webp" },
            { "six-by-four.gif", "image/gif" },
            { "six-by-four.avif", "image/avif" },
            { "six-by-four.tiff", "image/tiff" },
            // A tiled TIFF (tags 322 to 325) with CCITT Group 4 compression, the decoder of ImageSharp's
            // GHSA-v76p-62qx-wwq2; libvips's libtiff decodes it.
            { "six-by-four-fax-tiled.tiff", "image/tiff" },
        };

        internal static byte[] Fixture(string name) =>
            File.ReadAllBytes(RepoFiles.FullPath($"Spiderly.Shared.Tests/Fixtures/Images/{name}"));

        [Theory]
        [MemberData(nameof(Fixtures))]
        public void Identify_GivesTheWidthHeightAndFormat(string fixture, string mimeType)
        {
            ImageHeader header = ImageReader.Identify(Fixture(fixture));

            Assert.Equal(new ImageSize(6, 4), header.Size);
            Assert.Equal(new ImageFormat(mimeType), header.Format);
            Assert.Equal(1, header.Pages);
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
        /// A HEIC: an ISO-BMFF <c>ftyp</c> box whose major brand is <c>heic</c>. The bundled libvips has no
        /// HEVC codec (why: <c>ImageReader</c>'s remarks). So no real HEIC can be made here. The reader must
        /// refuse one before any loader runs.
        /// </summary>
        [Fact]
        public void AHeic_IsRefusedAsAFormatTheReaderCannotRead()
        {
            byte[] heic = [0, 0, 0, 24, .. "ftypheic"u8, 0, 0, 0, 0, .. "mif1heic"u8, 0, 0, 0, 8, .. "meta"u8];

            Assert.Null(Assert.Throws<ImageRefusedException>(() => ImageReader.Load(heic)).Format);
            Assert.Null(Assert.Throws<ImageRefusedException>(() => ImageReader.Identify(heic)).Format);
        }

        /// <summary>
        /// Some encoders write the major brand <c>mif1</c> and name <c>avif</c> only among the compatible
        /// brands. The fixture names <c>mif1</c> there already, so a new major brand makes it such a file.
        /// </summary>
        [Fact]
        public void AnAvifWithTheMajorBrandMif1_IsReadAsAnAvif()
        {
            byte[] mif1 = Fixture("six-by-four.avif");
            "mif1"u8.CopyTo(mif1.AsSpan(8));

            Assert.Equal(new ImageHeader(new ImageSize(6, 4), ImageFormat.Avif), ImageReader.Identify(mif1));
            using LoadedImage image = ImageReader.Load(mif1);
            Assert.Equal(new ImageSize(6, 4), image.Size);
        }

        /// <summary>
        /// Formats the reader knows but does not decode (why: <c>ImageReader</c>'s remarks). With the
        /// <c>DecodedFormats</c> check removed, these tests fail.
        /// </summary>
        public static TheoryData<string, string> RefusedFixtures => new()
        {
            { "six-by-four.bmp", "image/bmp" },
        };

        [Theory]
        [MemberData(nameof(RefusedFixtures))]
        public void Load_OfAFormatOutsideTheDecodedFormats_IsRefusedNamingItsFormat(string fixture, string mimeType)
        {
            ImageRefusedException refusal = Assert.Throws<ImageRefusedException>(() => ImageReader.Load(Fixture(fixture)));

            Assert.Equal(new ImageFormat(mimeType), refusal.Format);
            Assert.Equal(
                $"The image reader does not decode {mimeType} images. It decodes only image/jpeg, image/png, image/webp, image/gif, image/avif, image/tiff.",
                refusal.Message);
        }

        /// <summary>A size read reads only the header, so its refusal of a cut-off TIFF says nothing of decoding.</summary>
        [Fact]
        public void Identify_OfACutOffTiff_IsRefusedAsUnreadable()
        {
            byte[] cutOff = Fixture("six-by-four.tiff")[..10];

            ImageRefusedException refusal = Assert.Throws<ImageRefusedException>(() => ImageReader.Identify(cutOff));

            Assert.Equal(new ImageFormat("image/tiff"), refusal.Format);
            Assert.Equal("The image reader cannot read this image/tiff image.", refusal.Message);
        }

        [Theory]
        [MemberData(nameof(RefusedFixtures))]
        public void Identify_OfAFormatOutsideTheDecodedFormats_StillGivesTheWidthHeightAndFormat(string fixture, string mimeType)
        {
            ImageHeader header = ImageReader.Identify(Fixture(fixture));

            Assert.Equal(new ImageSize(6, 4), header.Size);
            Assert.Equal(new ImageFormat(mimeType), header.Format);
            Assert.Equal(new ImageFormat(mimeType), ImageReader.DetectFormat(Fixture(fixture)));
        }

        [Fact]
        public void DecodedFormats_AreJpegPngWebpGifAvifAndTiff()
        {
            Assert.Equal([ImageFormat.Jpeg, ImageFormat.Png, ImageFormat.Webp, ImageFormat.Gif, ImageFormat.Avif, ImageFormat.Tiff], ImageReader.DecodedFormats);
        }

        private const string ReaderPath = "Spiderly.Shared/Images/ImageReader.cs";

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
