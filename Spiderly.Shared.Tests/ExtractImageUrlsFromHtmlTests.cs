using Spiderly.Shared.Helpers;
using Xunit;

namespace Spiderly.Shared.Tests
{
    /// <summary>
    /// Pins which image addresses the save of an editor column reads from its HTML. The media store's sweep can delete
    /// the file of an address it misses. <c>SaveFileStepRuntimeTests</c> runs the same read through a generated save.
    /// </summary>
    public class ExtractImageUrlsFromHtmlTests
    {
        private const string Address = "https://media.example.test/a-picture.png";

        [Theory]
        [InlineData($"<img src='{Address}'>", Address)]
        [InlineData($"<img src=\"{Address}\" data-src=\"https://media.example.test/another.png\">", Address)]
        [InlineData($"<img src=\"{Address}?a=1&amp;b=2\">", $"{Address}?a=1&b=2")]
        // AngleSharp's IHtmlImageElement.Source encodes this address again, so it would miss its Upload record.
        [InlineData("<img src=\"https://media.example.test/a bušilica.png\">", "https://media.example.test/a bušilica.png")]
        public void AnImage_GivesTheValueOfItsSrcAttribute(string html, string expected)
        {
            Assert.Equal([expected], Helper.ExtractImageUrlsFromHtml(html));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("<img alt=\"A picture\">")]
        [InlineData("<img src=\"\">")]
        public void HtmlWithNoImageAddress_GivesAnEmptyList(string? html)
        {
            Assert.Empty(Helper.ExtractImageUrlsFromHtml(html));
        }
    }
}
