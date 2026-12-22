using System.Globalization;
using Microsoft.Extensions.Logging;
using Spiderly.Shared.Localization;

namespace Spiderly.Shared.Tests
{
    /// <summary>
    /// Pins how <see cref="JsonStringLocalizer"/> fills a translation's arguments: a translation with a stray
    /// brace answers as it is written, never a format error the caller sees as a 500.
    /// </summary>
    public class JsonStringLocalizerTests
    {
        private readonly RecordingLoggerProvider _logs = new();

        private string Translate(string json, string key, params object[] arguments)
        {
            string folder = Directory.CreateTempSubdirectory("spiderly-translations-").FullName;
            CultureInfo culture = CultureInfo.CurrentCulture;
            try
            {
                File.WriteAllText(Path.Combine(folder, "sr-Latn-RS.json"), json);
                CultureInfo.CurrentCulture = new CultureInfo("sr-Latn-RS");
                using ILoggerFactory loggerFactory = LoggerFactory.Create(logging => logging.AddProvider(_logs));
                JsonStringLocalizer localizer = new(folder, loggerFactory.CreateLogger<JsonStringLocalizer>());
                return localizer[key, arguments].Value;
            }
            finally
            {
                CultureInfo.CurrentCulture = culture;
                Directory.Delete(folder, recursive: true);
            }
        }

        [Fact]
        public void A_translation_with_a_stray_brace_answers_its_text_with_the_arguments_not_filled()
        {
            string text = Translate("""{ "ValueNotValid": "Vrednost {0 nije dobra" }""", "ValueNotValid", 42);

            Assert.Equal("Vrednost {0 nije dobra", text);
        }

        [Fact]
        public void A_translation_with_a_stray_brace_logs_one_warning_that_names_its_key()
        {
            Translate("""{ "ValueNotValid": "Vrednost {0 nije dobra" }""", "ValueNotValid", 42);

            (LogLevel Level, string Category, string Message) entry = Assert.Single(_logs.Entries);
            Assert.Equal(LogLevel.Warning, entry.Level);
            Assert.Contains("ValueNotValid", entry.Message);
        }

        [Fact]
        public void A_correct_translation_answers_with_its_arguments_filled()
        {
            string text = Translate("""{ "ValueNotValid": "Vrednost {0} nije dobra" }""", "ValueNotValid", 42);

            Assert.Equal("Vrednost 42 nije dobra", text);
            Assert.Empty(_logs.Entries);
        }
    }
}
