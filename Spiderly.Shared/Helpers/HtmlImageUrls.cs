using System.Text.RegularExpressions;

namespace Spiderly.Shared.Helpers
{
    /// <summary>
    /// Reads the image URLs out of an editor property's HTML.
    /// </summary>
    public static class HtmlImageUrls
    {
        /// <summary>
        /// The <c>src</c> of each <c>img</c> tag in <paramref name="htmlContent"/>. Null or empty HTML gives an empty
        /// list, since an optional editor property can be null.
        /// </summary>
        public static List<string> ExtractImageUrlsFromHtml(string? htmlContent)
        {
            if (string.IsNullOrEmpty(htmlContent))
                return new List<string>();

            List<string> urls = new();
            Regex regex = new Regex(@"<img[^>]+src=""([^""]+)""", RegexOptions.IgnoreCase);

            foreach (Match match in regex.Matches(htmlContent))
            {
                if (match.Groups.Count > 1)
                    urls.Add(match.Groups[1].Value);
            }

            return urls;
        }
    }
}
