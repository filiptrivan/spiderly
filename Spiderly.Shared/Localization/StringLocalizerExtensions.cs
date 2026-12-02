using Microsoft.Extensions.Localization;

namespace Spiderly.Shared.Localization
{
    public static class StringLocalizerExtensions
    {
        /// <summary>
        /// Returns the translated value for the key, or the key itself if not found.
        /// </summary>
        public static string Translate(this IStringLocalizer localizer, string key)
        {
            LocalizedString result = localizer[key];
            return result.ResourceNotFound ? key : result.Value;
        }

        /// <summary>
        /// Returns the app's translation of <paramref name="key"/>, or the English <paramref name="fallback"/>
        /// when <paramref name="localizer"/> is null or has no translation for the key.
        /// <paramref name="arguments"/> fill the placeholders of both, as the <c>localizer[key, arguments]</c> indexer does.
        /// With no arguments, neither text is formatted, so a brace in it shows as written.
        /// An indexer never returns null: a missing key gives the key name, so <c>localizer?[key] ?? fallback</c>
        /// would show the key name to the person.
        /// <example>
        /// <code>
        /// throw new BusinessException(localizer.TranslateOrFallback(
        ///     "FileSizeExceeded", "File size must not exceed {0} MB.", maxFileSize / 1_000_000));
        /// </code>
        /// </example>
        /// </summary>
        public static string TranslateOrFallback(
            this IStringLocalizer? localizer,
            string key,
            string fallback,
            params object[] arguments)
        {
            if (localizer != null)
            {
                LocalizedString result = arguments.Length == 0 ? localizer[key] : localizer[key, arguments];

                if (!result.ResourceNotFound)
                    return result.Value;
            }

            return arguments.Length == 0 ? fallback : string.Format(fallback, arguments);
        }

        /// <summary>
        /// Resolves a translated Excel export filename by trying the Excel-specific key first,
        /// then falling back to the plural/list key, then the raw key itself.
        /// <example>
        /// <code>
        /// string filename = _localizer.GetExcelTranslation("ProductExcelExportName", "ProductList");
        /// // Returns "Proizvodi" if that key has a translation, otherwise falls back to "ProductList"
        /// </code>
        /// </example>
        /// </summary>
        public static string GetExcelTranslation(this IStringLocalizer localizer, string excelKey, string pluralKey)
        {
            LocalizedString result = localizer[excelKey];

            if (!result.ResourceNotFound && !string.IsNullOrEmpty(result.Value))
                return result.Value;

            return localizer.Translate(pluralKey);
        }
    }
}
