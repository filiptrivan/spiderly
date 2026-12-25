using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Spiderly.Shared.Localization;

namespace Spiderly.Shared.Tests
{
    /// <summary>
    /// A <see cref="JsonStringLocalizer"/> over one <c>sr-Latn-RS.json</c> file in a temp folder, read in that
    /// culture, as an app's localizer reads its <c>Translations</c> folder.
    /// </summary>
    internal static class TranslationsFolder
    {
        public static T With<T>(string json, Func<JsonStringLocalizer, T> act)
            => With(json, NullLogger<JsonStringLocalizer>.Instance, act);

        public static T With<T>(string json, ILogger<JsonStringLocalizer> logger, Func<JsonStringLocalizer, T> act)
        {
            string folder = Directory.CreateTempSubdirectory("spiderly-translations-").FullName;
            CultureInfo culture = CultureInfo.CurrentCulture;
            try
            {
                File.WriteAllText(Path.Combine(folder, "sr-Latn-RS.json"), json);
                CultureInfo.CurrentCulture = new CultureInfo("sr-Latn-RS");
                return act(new JsonStringLocalizer(folder, logger));
            }
            finally
            {
                CultureInfo.CurrentCulture = culture;
                Directory.Delete(folder, recursive: true);
            }
        }
    }
}
