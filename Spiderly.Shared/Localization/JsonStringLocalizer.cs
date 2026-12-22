using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;

namespace Spiderly.Shared.Localization
{
    /// <summary>
    /// JSON file-based <see cref="IStringLocalizer"/> implementation.
    /// Loads flat key-value JSON files named <c>{culture}.json</c> from the
    /// <c>Translations</c> directory under <see cref="AppContext.BaseDirectory"/>.
    /// A translation whose braces <see cref="string.Format(IFormatProvider, string, object[])"/> cannot read
    /// answers as it is written, with its arguments not filled, and logs a warning that names its key.
    /// <example>
    /// <code>
    /// spiderly.UseTranslations();
    /// </code>
    /// </example>
    /// </summary>
    public class JsonStringLocalizer : IStringLocalizer
    {
        private readonly Dictionary<string, Dictionary<string, string>> _translations = new();
        private readonly ILogger<JsonStringLocalizer> _logger;

        public JsonStringLocalizer(ILogger<JsonStringLocalizer> logger)
            : this(Path.Combine(AppContext.BaseDirectory, "Translations"), logger)
        {
        }

        /// <summary>
        /// Loads the <c>{culture}.json</c> files of <paramref name="translationsPath"/>. Tests use it to read
        /// a folder of their own.
        /// </summary>
        internal JsonStringLocalizer(string translationsPath, ILogger<JsonStringLocalizer> logger)
        {
            _logger = logger;

            if (!Directory.Exists(translationsPath))
                return;

            string[] jsonFiles = Directory.GetFiles(translationsPath, "*.json");

            foreach (string jsonFile in jsonFiles)
            {
                string langCode = Path.GetFileNameWithoutExtension(jsonFile);
                string json = File.ReadAllText(jsonFile);

                if (string.IsNullOrWhiteSpace(json))
                    continue;

                Dictionary<string, string>? translations = JsonSerializer.Deserialize<Dictionary<string, string>>(json);

                if (translations != null)
                    _translations[langCode] = translations;
            }
        }

        public LocalizedString this[string name]
        {
            get
            {
                string? value = GetTranslation(name);
                return value != null
                    ? new LocalizedString(name, value)
                    : new LocalizedString(name, name, resourceNotFound: true);
            }
        }

        public LocalizedString this[string name, params object[] arguments]
        {
            get
            {
                string? value = GetTranslation(name);
                return value != null
                    ? new LocalizedString(name, FormatOrAsWritten(name, value, arguments))
                    : new LocalizedString(name, FormatOrAsWritten(name, name, arguments), resourceNotFound: true);
            }
        }

        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures)
        {
            string langCode = CultureInfo.CurrentCulture.Name;

            if (_translations.TryGetValue(langCode, out Dictionary<string, string>? translations))
            {
                foreach (KeyValuePair<string, string> kvp in translations)
                {
                    yield return new LocalizedString(kvp.Key, kvp.Value);
                }
            }
        }

        /// <summary>
        /// Fills <paramref name="arguments"/> into <paramref name="text"/>. A stray brace in a translation file
        /// must never turn a message into a 500, so such a text answers as it is written.
        /// </summary>
        private string FormatOrAsWritten(string key, string text, object[] arguments)
        {
            try
            {
                return string.Format(text, arguments);
            }
            catch (FormatException ex)
            {
                _logger.LogWarning(ex, "The translation of {Key} in culture {Culture} has braces string.Format cannot read. It answers with its arguments not filled.",
                    key, CultureInfo.CurrentCulture.Name);
                return text;
            }
        }

        private string? GetTranslation(string key)
        {
            string langCode = CultureInfo.CurrentCulture.Name;

            if (_translations.TryGetValue(langCode, out Dictionary<string, string>? langDict)
                && langDict.TryGetValue(key, out string? value)
                && !string.IsNullOrEmpty(value))
            {
                return value;
            }

            return null;
        }
    }
}
