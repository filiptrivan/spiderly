using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Spiderly.Shared.Exceptions;
using Spiderly.Shared.Helpers;
using Spiderly.Shared.Localization;
using Xunit;

namespace Spiderly.Shared.Tests
{
    /// <summary>
    /// Pins the text of an upload refusal from <see cref="FileContentChecks"/> or <see cref="ImageProcessing"/>: the app's translation of its key, with its
    /// arguments filled in, or the English fallback when the app has no translation or no localizer
    /// (<see cref="StringLocalizerExtensions.TranslateOrFallback"/>). Never the key name.
    /// </summary>
    public class UploadRefusalTextTests
    {
        /// <summary>
        /// A <see cref="JsonStringLocalizer"/> over one <c>sr-Latn-RS.json</c> file, read in that culture,
        /// as an app's localizer reaches <see cref="StringLocalizerExtensions.TranslateOrFallback"/>.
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
                    FileContentChecks.ValidateFileSize(fileSize: 3_000_000, maxFileSize: 2_000_000, localizer)));

            Assert.Equal("File size must not exceed 2 MB.", ex.Message);
        }

        [Fact]
        public async Task An_unreadable_image_the_app_has_not_translated_shows_the_English_fallback()
        {
            BusinessException ex = await WithTranslations("{}", localizer =>
                Assert.ThrowsAsync<BusinessException>(() =>
                    ImageProcessing.ValidateImageDimensions(new MemoryStream(FileUploadValidationTests.CutOffPng()), width: 6, height: 4, localizer)));

            Assert.Equal(FileUploadValidationTests.ImageCannotBeReadText, ex.Message);
        }

        [Fact]
        public void A_translated_key_shows_the_translation_with_its_arguments_filled_in()
        {
            BusinessException ex = WithTranslations("""{ "FileSizeExceeded": "Fajl ne sme biti veći od {0} MB." }""", localizer =>
                Assert.Throws<BusinessException>(() =>
                    FileContentChecks.ValidateFileSize(fileSize: 3_000_000, maxFileSize: 2_000_000, localizer)));

            Assert.Equal("Fajl ne sme biti veći od 2 MB.", ex.Message);
        }

        [Fact]
        public void With_no_localizer_the_refusal_shows_the_English_fallback_with_its_arguments_filled_in()
        {
            BusinessException ex = Assert.Throws<BusinessException>(() =>
                FileContentChecks.ValidateFileSize(fileSize: 3_000_000, maxFileSize: 2_000_000, localizer: null));

            Assert.Equal("File size must not exceed 2 MB.", ex.Message);
        }

        [Fact]
        public void A_translation_of_a_refusal_with_no_arguments_shows_as_written_even_with_a_brace()
        {
            BusinessException ex = WithTranslations("""{ "FileIsEmpty": "Fajl je prazan {0 bajtova}." }""", localizer =>
                Assert.Throws<BusinessException>(() =>
                    FileContentChecks.ValidateFileSignature(new MemoryStream(), "image/png", ["image/png"], localizer).GetAwaiter().GetResult()));

            Assert.Equal("Fajl je prazan {0 bajtova}.", ex.Message);
        }
    }
}
