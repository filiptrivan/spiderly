using Spiderly.Shared.Images;

namespace Spiderly.Shared.Tests
{
    /// <summary>
    /// An animated GIF or WebP through <see cref="ImageReader"/>'s public methods: its size is one frame's,
    /// before and after a resize. <see cref="ImageReaderNetVipsTests"/> proves the encoded WebP keeps
    /// every frame.
    /// </summary>
    public class ImageReaderAnimationTests
    {
        public static TheoryData<string, string> Animations => new()
        {
            { "six-by-four-two-frames.gif", "image/gif" },
            { "six-by-four-two-frames.webp", "image/webp" },
        };

        [Theory]
        [MemberData(nameof(Animations))]
        public void Identify_OfAnAnimation_GivesTheSizeOfOneFrame(string fixture, string mimeType)
        {
            Assert.Equal(
                new ImageHeader(new ImageSize(6, 4), new ImageFormat(mimeType)),
                ImageReader.Identify(ImageReaderTests.Fixture(fixture)));
        }

        [Theory]
        [MemberData(nameof(Animations))]
        public async Task Load_ThenResizeToFit_OfAnAnimation_GivesTheSizeOfOneFrame(string fixture, string mimeType)
        {
            using LoadedImage image = ImageReader.Load(ImageReaderTests.Fixture(fixture));
            Assert.Equal(new ImageFormat(mimeType), image.Format);
            Assert.Equal(new ImageSize(6, 4), image.Size);

            image.ResizeToFit(new ImageSize(3, 3));
            byte[] webp = await image.EncodeWebpAsync(quality: 85);

            Assert.Equal(new ImageSize(3, 2), image.Size);
            Assert.Equal(new ImageHeader(new ImageSize(3, 2), ImageFormat.Webp), ImageReader.Identify(webp));
        }
    }
}
