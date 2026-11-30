using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Tiff.Constants;
using Spiderly.Shared.Images;

namespace Spiderly.Shared.Tests
{
    /// <summary>
    /// The <see cref="ImageReader"/> tests bound to ImageSharp, kept apart from <see cref="ImageReaderTests"/>
    /// so that class passes unchanged when another library replaces ImageSharp. Delete this class with
    /// ImageSharp.
    /// </summary>
    public class ImageReaderImageSharpTests
    {
        /// <summary>
        /// The decoded formats sit in the decode configuration: it registers only the four decoders, so
        /// no other decoder can run, not even before a check.
        /// </summary>
        [Fact]
        public void TheDecodeConfiguration_RegistersOnlyTheFourDecoders()
        {
            ImageFormatManager formats = ImageReader.DecodeConfiguration.ImageFormatsManager;

            Assert.Equal(
                ["image/jpeg", "image/png", "image/webp", "image/gif"],
                formats.ImageFormats.Select(format => format.DefaultMimeType));
            Assert.All(formats.ImageFormats, format => Assert.NotNull(formats.GetDecoder(format)));
        }

        /// <summary>
        /// The fax fixture is what its name says: CCITT Group 4 compression, the decoder of
        /// GHSA-v76p-62qx-wwq2. Read from its header, with no decode.
        /// </summary>
        [Fact]
        public void TheFaxFixture_IsCcittGroup4Compressed()
        {
            ImageInfo info = Image.Identify(ImageReaderTests.Fixture("six-by-four-fax-tiled.tiff"));

            Assert.Equal(TiffCompression.CcittGroup4Fax, info.FrameMetadataCollection[0].GetTiffMetadata().Compression);
        }
    }
}
