using System.Linq;
using System.Text.Json;
using Spiderly.Shared.Classes;
using Spiderly.Shared.Helpers.Scaffold;
using Xunit;

namespace Spiderly.Shared.Tests
{
    /// <summary>
    /// The English strings <c>spiderly init</c> writes to <c>{AppName}.Shared/Translations/en.json</c>.
    /// </summary>
    public class SharedProjectTemplateTests
    {
        private static JsonElement SeedTranslations()
        {
            SpiderlyFolder shared = SharedProjectTemplate.Folder("App", "1.0.0", isRunningFromNuget: true);
            SpiderlyFile enJson = shared.ChildFolders.Single(f => f.Name == "Translations").Files.Single(f => f.Name == "en.json");
            return JsonDocument.Parse(enJson.Data).RootElement;
        }

        [Fact]
        public void Seed_translations_hold_the_unreadable_image_text_the_fallback_holds()
        {
            Assert.True(SeedTranslations().TryGetProperty("ImageCannotBeRead", out JsonElement text));
            Assert.Equal(FileUploadValidationTests.ImageCannotBeReadText, text.GetString());
        }
    }
}
