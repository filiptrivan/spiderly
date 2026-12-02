using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Spiderly.Shared.Exceptions;
using Spiderly.Shared.Helpers;
using Spiderly.Shared.Images;
using Spiderly.Shared.Localization;
using Xunit;

namespace Spiderly.Shared.Tests
{
    /// <summary>
    /// Pins the upload-validation contract of <see cref="Helper.ValidateFileSignature"/>,
    /// <see cref="Helper.ValidateFileSize"/> and <see cref="Helper.ValidateImageDimensions"/>:
    /// <list type="bullet">
    /// <item>Failures throw <see cref="BusinessException"/> (HTTP 400, message shown to the user) — NOT
    /// <see cref="SecurityViolationException"/>, which the exception handler masks behind a generic 403
    /// that admin UIs render as "you are not authorized". These are user-correctable mistakes
    /// (wrong file picked, renamed extension), and the localized messages were authored to be shown.</item>
    /// <item><c>image/svg+xml</c> is validated by XML content sniffing (SVG has no magic bytes, so
    /// Mime-Detective can never identify it) and rejected when it carries active content.</item>
    /// <item>Wildcard entries like <c>image/*</c> — the canonical example in the attribute docs —
    /// match any declared type with that prefix instead of being dead entries that reject everything.</item>
    /// </list>
    /// </summary>
    public class FileUploadValidationTests
    {
        // 8-byte PNG signature + IHDR chunk header — enough for Mime-Detective's prefix match.
        private static readonly byte[] PngBytes =
        [
            0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
            0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        ];

        // JPEG SOI + JFIF APP0 marker.
        private static readonly byte[] JpegBytes =
        [
            0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00,
        ];

        private const string ValidSvg =
            """
            <?xml version="1.0" encoding="UTF-8"?>
            <!-- exported from a vector editor -->
            <svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24">
              <rect width="24" height="24" fill="#f00"/>
            </svg>
            """;

        // Illustrator/Inkscape exports commonly carry a DOCTYPE — must still validate.
        private const string ValidSvgWithDoctype =
            """
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE svg PUBLIC "-//W3C//DTD SVG 1.1//EN" "http://www.w3.org/Graphics/SVG/1.1/DTD/svg11.dtd">
            <svg xmlns="http://www.w3.org/2000/svg" width="24" height="24">
              <circle cx="12" cy="12" r="10"/>
            </svg>
            """;

        private static MemoryStream Stream(string text) => new(Encoding.UTF8.GetBytes(text));

        private static MemoryStream Stream(byte[] bytes) => new(bytes);

        //#region SVG signature validation

        [Fact]
        public async Task Valid_svg_passes_signature_validation()
        {
            using MemoryStream content = Stream(ValidSvg);

            await Helper.ValidateFileSignature(content, "image/svg+xml", ["image/svg+xml"]);
        }

        [Fact]
        public async Task Valid_svg_with_doctype_passes_signature_validation()
        {
            using MemoryStream content = Stream(ValidSvgWithDoctype);

            await Helper.ValidateFileSignature(content, "image/svg+xml", ["image/svg+xml"]);
        }

        [Fact]
        public async Task Svg_validation_resets_stream_position()
        {
            using MemoryStream content = Stream(ValidSvg);
            content.Position = 3; // simulate a prior read

            await Helper.ValidateFileSignature(content, "image/svg+xml", ["image/svg+xml"]);

            Assert.Equal(0, content.Position);
        }

        [Fact]
        public async Task Svg_with_script_element_is_rejected()
        {
            using MemoryStream content = Stream(
                """<svg xmlns="http://www.w3.org/2000/svg"><script>alert(1)</script></svg>""");

            await Assert.ThrowsAsync<BusinessException>(() =>
                Helper.ValidateFileSignature(content, "image/svg+xml", ["image/svg+xml"]));
        }

        [Fact]
        public async Task Svg_with_event_handler_attribute_is_rejected()
        {
            using MemoryStream content = Stream(
                """<svg xmlns="http://www.w3.org/2000/svg" onload="alert(1)"><rect width="1" height="1"/></svg>""");

            await Assert.ThrowsAsync<BusinessException>(() =>
                Helper.ValidateFileSignature(content, "image/svg+xml", ["image/svg+xml"]));
        }

        [Fact]
        public async Task Svg_with_javascript_href_is_rejected()
        {
            using MemoryStream content = Stream(
                """
                <svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink">
                  <a xlink:href="javascript:alert(1)"><text x="0" y="10">x</text></a>
                </svg>
                """);

            await Assert.ThrowsAsync<BusinessException>(() =>
                Helper.ValidateFileSignature(content, "image/svg+xml", ["image/svg+xml"]));
        }

        [Fact]
        public async Task Svg_with_foreign_object_is_rejected()
        {
            using MemoryStream content = Stream(
                """<svg xmlns="http://www.w3.org/2000/svg"><foreignObject><div>x</div></foreignObject></svg>""");

            await Assert.ThrowsAsync<BusinessException>(() =>
                Helper.ValidateFileSignature(content, "image/svg+xml", ["image/svg+xml"]));
        }

        [Fact]
        public async Task Non_svg_xml_declared_as_svg_is_rejected()
        {
            using MemoryStream content = Stream(
                """<html xmlns="http://www.w3.org/1999/xhtml"><body>not an image</body></html>""");

            await Assert.ThrowsAsync<BusinessException>(() =>
                Helper.ValidateFileSignature(content, "image/svg+xml", ["image/svg+xml"]));
        }

        [Fact]
        public async Task Binary_content_declared_as_svg_is_rejected()
        {
            using MemoryStream content = Stream(PngBytes);

            await Assert.ThrowsAsync<BusinessException>(() =>
                Helper.ValidateFileSignature(content, "image/svg+xml", ["image/svg+xml"]));
        }

        [Fact]
        public async Task Svg_content_declared_as_png_is_rejected()
        {
            using MemoryStream content = Stream(ValidSvg);

            await Assert.ThrowsAsync<BusinessException>(() =>
                Helper.ValidateFileSignature(content, "image/png", ["image/png", "image/svg+xml"]));
        }

        //#endregion

        //#region Whitelist gate + wildcards

        [Fact]
        public async Task Declared_type_outside_whitelist_is_rejected_with_business_exception()
        {
            using MemoryStream content = Stream(PngBytes);

            BusinessException ex = await Assert.ThrowsAsync<BusinessException>(() =>
                Helper.ValidateFileSignature(content, "image/png", ["image/jpeg"]));

            Assert.Contains("image/png", ex.Message);
        }

        [Fact]
        public async Task Wildcard_image_entry_matches_declared_image_type()
        {
            using MemoryStream content = Stream(PngBytes);

            await Helper.ValidateFileSignature(content, "image/png", ["image/*"]);
        }

        [Fact]
        public async Task Wildcard_image_entry_does_not_match_non_image_type()
        {
            using MemoryStream content = Stream(JpegBytes);

            await Assert.ThrowsAsync<BusinessException>(() =>
                Helper.ValidateFileSignature(content, "application/pdf", ["image/*"]));
        }

        [Fact]
        public async Task Exact_match_still_passes_with_matching_magic_bytes()
        {
            using MemoryStream content = Stream(JpegBytes);

            await Helper.ValidateFileSignature(content, "image/jpeg", ["image/jpeg", "image/png"]);
        }

        [Fact]
        public async Task Spoofed_content_type_is_rejected_with_business_exception()
        {
            using MemoryStream content = Stream(JpegBytes); // real JPEG bytes...

            await Assert.ThrowsAsync<BusinessException>(() =>
                Helper.ValidateFileSignature(content, "image/png", ["image/png"])); // ...declared as PNG
        }

        [Fact]
        public async Task Empty_file_is_rejected_with_business_exception()
        {
            using MemoryStream content = new();

            await Assert.ThrowsAsync<BusinessException>(() =>
                Helper.ValidateFileSignature(content, "image/svg+xml", ["image/svg+xml"]));
        }

        //#endregion

        //#region Size + dimensions

        [Fact]
        public void Oversized_file_is_rejected_with_business_exception()
        {
            BusinessException ex = Assert.Throws<BusinessException>(() =>
                Helper.ValidateFileSize(fileSize: 3_000_000, maxFileSize: 2_000_000));

            Assert.Contains("2", ex.Message); // limit surfaced in MB
        }

        [Fact]
        public void File_within_size_limit_passes()
        {
            Helper.ValidateFileSize(fileSize: 1_000_000, maxFileSize: 2_000_000);
        }

        [Fact]
        public async Task Wrong_image_dimensions_are_rejected_with_business_exception()
        {
            using MemoryStream content = new(ImageReaderTests.Fixture("six-by-four.png"));

            await Assert.ThrowsAsync<BusinessException>(() =>
                Helper.ValidateImageDimensions(content, width: 5, height: 5));
        }

        private const string ImageCannotBeReadText = "The image cannot be read. The file may be damaged or cut off.";

        // Its magic bytes are good, so ValidateFileSignature passes it; the image reader refuses it.
        private static byte[] CutOffPng() => ImageReaderTests.Fixture("six-by-four.png")[..20];

        [Fact]
        public async Task Cut_off_image_is_rejected_by_the_dimension_check_with_business_exception()
        {
            using MemoryStream content = new(CutOffPng());

            BusinessException ex = await Assert.ThrowsAsync<BusinessException>(() =>
                Helper.ValidateImageDimensions(content, width: 6));

            Assert.Equal(ImageCannotBeReadText, ex.Message);
            Assert.IsType<ImageRefusedException>(ex.InnerException);
        }

        [Fact]
        public async Task Cut_off_image_is_rejected_by_the_optimization_with_business_exception()
        {
            using MemoryStream content = new(CutOffPng());

            BusinessException ex = await Assert.ThrowsAsync<BusinessException>(() =>
                Helper.OptimizeImageWithDimensions(content));

            Assert.Equal(ImageCannotBeReadText, ex.Message);
            Assert.IsType<ImageRefusedException>(ex.InnerException);
        }

        //#endregion

        //#region A generated upload's refusal is a field error at /file

        private static FormFile Upload(byte[] bytes, string contentType) =>
            new(new MemoryStream(bytes), 0, bytes.Length, "file", "0-scan.png")
            {
                Headers = new HeaderDictionary(),
                ContentType = contentType,
            };

        [Fact]
        public async Task Uploaded_file_of_an_accepted_type_within_the_limit_passes()
        {
            await Helper.ValidateUploadedFile(Upload(PngBytes, "image/png"), maxFileSize: 1_000, ["image/png"]);
        }

        [Fact]
        public async Task Uploaded_file_over_the_limit_is_a_field_error_at_the_file()
        {
            SpiderlyValidationException ex = await Assert.ThrowsAsync<SpiderlyValidationException>(() =>
                Helper.ValidateUploadedFile(Upload(PngBytes, "image/png"), maxFileSize: 10, ["image/png"]));

            Assert.Equal(["/file"], ex.Errors.Keys);
        }

        [Fact]
        public async Task Uploaded_file_whose_content_is_not_its_type_is_a_field_error_at_the_file()
        {
            SpiderlyValidationException ex = await Assert.ThrowsAsync<SpiderlyValidationException>(() =>
                Helper.ValidateUploadedFile(Upload(JpegBytes, "image/png"), maxFileSize: 1_000, ["image/png"]));

            Assert.Equal(["/file"], ex.Errors.Keys);
        }

        [Fact]
        public async Task Uploaded_image_of_wrong_dimensions_is_a_field_error_at_the_file()
        {
            using MemoryStream content = new(ImageReaderTests.Fixture("six-by-four.png"));

            SpiderlyValidationException ex = await Assert.ThrowsAsync<SpiderlyValidationException>(() =>
                Helper.ValidateUploadedImageDimensions(content, width: 5, height: 5));

            Assert.Equal(["/file"], ex.Errors.Keys);
        }

        [Fact]
        public async Task Cut_off_uploaded_image_is_a_field_error_at_the_file_in_the_dimension_check()
        {
            using MemoryStream content = new(CutOffPng());

            SpiderlyValidationException ex = await Assert.ThrowsAsync<SpiderlyValidationException>(() =>
                Helper.ValidateUploadedImageDimensions(content, width: 6));

            Assert.Equal([ImageCannotBeReadText], ex.Errors["/file"]);
        }

        [Fact]
        public async Task Cut_off_uploaded_image_is_a_field_error_at_the_file_in_the_optimization()
        {
            using MemoryStream content = new(CutOffPng());

            SpiderlyValidationException ex = await Assert.ThrowsAsync<SpiderlyValidationException>(() =>
                Helper.OptimizeUploadedImage(content));

            Assert.Equal([ImageCannotBeReadText], ex.Errors["/file"]);
        }

        [Fact]
        public async Task Cut_off_editor_uploaded_image_is_a_field_error_at_the_file()
        {
            using MemoryStream content = new(CutOffPng());

            SpiderlyValidationException ex = await Assert.ThrowsAsync<SpiderlyValidationException>(() =>
                Helper.OptimizeUploadedImageWithDimensions(content));

            Assert.Equal([ImageCannotBeReadText], ex.Errors["/file"]);
        }

        [Fact]
        public async Task Uploaded_image_is_optimized_with_its_dimensions()
        {
            using MemoryStream content = new(ImageReaderTests.Fixture("six-by-four.png"));

            (byte[] bytes, int width, int height) = await Helper.OptimizeUploadedImageWithDimensions(content);

            Assert.Equal((6, 4), (width, height));
            Assert.Equal(new ImageFormat("image/webp"), ImageReader.DetectFormat(bytes));
        }

        //#endregion

        //#region A refusal's text: the app's translation, or the English fallback

        /// <summary>
        /// A <see cref="JsonStringLocalizer"/> over one <c>sr-Latn-RS.json</c> file, read in that culture.
        /// The indexer of an <see cref="Microsoft.Extensions.Localization.IStringLocalizer"/> never returns null:
        /// a missing key gives the key name, so the refusal must check <c>ResourceNotFound</c>.
        /// </summary>
        private static T WithTranslations<T>(string json, Func<JsonStringLocalizer, T> act)
        {
            string folder = Directory.CreateTempSubdirectory("spiderly-translations-").FullName;
            CultureInfo culture = CultureInfo.CurrentCulture;
            try
            {
                File.WriteAllText(Path.Combine(folder, "sr-Latn-RS.json"), json);
                CultureInfo.CurrentCulture = new CultureInfo("sr-Latn-RS");
                return act(new JsonStringLocalizer(folder));
            }
            finally
            {
                CultureInfo.CurrentCulture = culture;
                Directory.Delete(folder, recursive: true);
            }
        }

        [Fact]
        public void A_key_the_app_has_not_translated_shows_the_English_fallback_never_the_key_name()
        {
            BusinessException ex = WithTranslations("""{ "SomeOtherKey": "Nešto drugo" }""", localizer =>
                Assert.Throws<BusinessException>(() =>
                    Helper.ValidateFileSize(fileSize: 3_000_000, maxFileSize: 2_000_000, localizer)));

            Assert.Equal("File size must not exceed 2 MB.", ex.Message);
        }

        [Fact]
        public async Task An_unreadable_image_the_app_has_not_translated_shows_the_English_fallback()
        {
            BusinessException ex = await WithTranslations("{}", localizer =>
                Assert.ThrowsAsync<BusinessException>(() =>
                    Helper.ValidateImageDimensions(new MemoryStream(CutOffPng()), width: 6, height: 4, localizer)));

            Assert.Equal("The image cannot be read. The file may be damaged or cut off.", ex.Message);
        }

        [Fact]
        public void A_translated_key_shows_the_translation_with_its_arguments_filled_in()
        {
            BusinessException ex = WithTranslations("""{ "FileSizeExceeded": "Fajl ne sme biti veći od {0} MB." }""", localizer =>
                Assert.Throws<BusinessException>(() =>
                    Helper.ValidateFileSize(fileSize: 3_000_000, maxFileSize: 2_000_000, localizer)));

            Assert.Equal("Fajl ne sme biti veći od 2 MB.", ex.Message);
        }

        //#endregion

        //#region SVG dimensions (editor image uploads)

        [Theory]
        [InlineData("""<svg xmlns="http://www.w3.org/2000/svg" width="24" height="16"/>""", 24, 16)]
        [InlineData("""<svg xmlns="http://www.w3.org/2000/svg" width="24px" height="16px"/>""", 24, 16)]
        [InlineData("""<svg xmlns="http://www.w3.org/2000/svg" width="24.6" height="15.4"/>""", 25, 15)]
        [InlineData("""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 120 80"/>""", 120, 80)]
        [InlineData("""<svg xmlns="http://www.w3.org/2000/svg" width="100%" height="100%" viewBox="0 0 120 80"/>""", 120, 80)]
        [InlineData("""<svg xmlns="http://www.w3.org/2000/svg" width="100%" height="100%"/>""", 0, 0)]
        [InlineData("""<svg xmlns="http://www.w3.org/2000/svg"/>""", 0, 0)]
        [InlineData("""<html xmlns="http://www.w3.org/1999/xhtml"/>""", 0, 0)]
        [InlineData("not xml at all", 0, 0)]
        public void Svg_dimensions_are_best_effort(string content, int expectedWidth, int expectedHeight)
        {
            using MemoryStream stream = Stream(content);

            (int width, int height) = Helper.GetSvgDimensions(stream);

            Assert.Equal((expectedWidth, expectedHeight), (width, height));
            Assert.Equal(0, stream.Position); // reset for the subsequent upload read
        }

        //#endregion

        //#region Optimizable-image routing (generated OnBefore*IsUploaded hook)

        [Theory]
        [InlineData("image/jpeg", true)]
        [InlineData("image/png", true)]
        [InlineData("image/webp", true)]
        [InlineData("image/avif", true)]
        [InlineData("image/svg+xml", false)] // vector — the image reader can't decode it; must pass through raw
        [InlineData("IMAGE/SVG+XML", false)]
        [InlineData("video/mp4", false)]
        [InlineData("application/pdf", false)]
        [InlineData(null, false)]
        public void Only_raster_images_are_routed_through_optimization(string contentType, bool expected)
        {
            Assert.Equal(expected, Helper.IsOptimizableImage(contentType));
        }

        //#endregion
    }
}
