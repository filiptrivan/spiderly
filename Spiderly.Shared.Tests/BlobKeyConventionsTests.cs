using Xunit;
using Spiderly.Shared.Helpers;

namespace Spiderly.Shared.Tests
{
    /// <summary>
    /// Pins the slugifier and the content key of the media store (<see cref="BlobKeyConventions"/>).
    /// Blob keys are public, indexed URLs, so whatever an upload's <c>name</c> holds — an
    /// already-clean slug, a raw product name, a name with diacritics — must come out as a
    /// key-safe ASCII slug or as <c>null</c> (meaning "no descriptive segment", never an
    /// empty/broken key part).
    /// </summary>
    public class BlobKeyConventionsTests
    {
        private const string Hash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

        [Theory]
        [InlineData("bosch-gsb-13-re", "bosch-gsb-13-re")] // already-clean slug passes through
        [InlineData("Bosch GSB 13 RE", "bosch-gsb-13-re")] // raw display name
        [InlineData("Akumulatorske bušilice — šrafilice", "akumulatorske-busilice-srafilice")] // sr diacritics + em dash
        [InlineData("đačka ĐŽŠĆČ žica", "djacka-djzscc-zica")] // đ/Đ transliterate to dj, not a dropped char
        [InlineData("Küche & Bar café", "kuche-bar-cafe")] // latin diacritics beyond sr fold to ASCII
        // Single-code-point letters FormD cannot decompose: without the table they'd vanish as
        // separators, so a Polish/Nordic/German consumer would silently lose letters.
        [InlineData("Łopata ogrodowa", "lopata-ogrodowa")]
        [InlineData("Køb saugust ø", "kob-saugust-o")]
        [InlineData("Straße Æther œuvre", "strasse-aether-oeuvre")]
        [InlineData("a  --  b", "a-b")] // separator runs collapse to one dash
        [InlineData("-leading and trailing-", "leading-and-trailing")]
        [InlineData("100% pamuk (bela)", "100-pamuk-bela")]
        public void SlugifyDescriptiveName_ProducesKeySafeAsciiSlug(string input, string expected)
        {
            Assert.Equal(expected, BlobKeyConventions.SlugifyDescriptiveName(input));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("!!! ??? ***")] // nothing usable left → null, never "" or "-"
        public void SlugifyDescriptiveName_ReturnsNullWhenNothingUsable(string? input)
        {
            Assert.Null(BlobKeyConventions.SlugifyDescriptiveName(input));
        }

        [Fact]
        public void SlugifyDescriptiveName_CapsLengthWithoutTrailingDash()
        {
            // 7 chars per "word-" block × 40 = 280 chars raw; cap must cut cleanly, not mid-dash.
            string longName = string.Join(" ", Enumerable.Repeat("abcdef", 40));

            string? slug = BlobKeyConventions.SlugifyDescriptiveName(longName);

            Assert.NotNull(slug);
            Assert.True(slug!.Length <= BlobKeyOptions.DefaultMaxSlugLength,
                $"slug length {slug.Length} exceeds cap: {slug}");
            Assert.False(slug.EndsWith('-'), "capped slug must not end with a dash");
        }

        [Fact]
        public void TheCapKeepsARunawayHookReturnStorable()
        {
            // What the cap is actually FOR. An upload's name can be anything — sending an HTML
            // description is an easy mistake — and without a bound the upload FAILS
            // rather than looking ugly: the file segment is one filesystem component (255 bytes)
            // and an S3 key is capped at 1024. Assert the produced segment stays storable.
            string runaway = string.Join(" ", Enumerable.Repeat("opis proizvoda", 5000)); // ~70k chars

            string key = BlobKeyConventions.BuildContentKey("proizvodi", runaway, Hash, "jpg");
            string fileSegment = key.Split('/').Last();

            Assert.True(fileSegment.Length <= 255, $"file segment is {fileSegment.Length} bytes — a filesystem will reject it");
            Assert.True(key.Length <= 1024, $"key is {key.Length} bytes — S3 will reject it");
        }

        [Fact]
        public void DefaultMaxSlugLength_LeavesRoomForATrailingArticleNumber()
        {
            // The default errs HIGH on purpose: truncation is silent and the key is immutable, so
            // a cap set low destroys information permanently while one set high only lengthens a
            // URL. Measured on a 71.472-product tool catalogue (2026-08-23), where the
            // manufacturer article number is usually the LAST token: 60 stripped it from 14,8% of
            // the catalogue, 100 from 0,68%, 200 truncates 3 products in total. Lowering this is a
            // consumer decision (BlobKeyOptions), not a tidy-up — hence pinned.
            Assert.Equal(200, BlobKeyOptions.DefaultMaxSlugLength);

            string? slug = BlobKeyConventions.SlugifyDescriptiveName(
                "Bosch Expert rolna brusnog papira za rucno brusenje 93mm duzina 50m granulacija 240 2608900974");

            Assert.EndsWith("2608900974", slug);
        }

        [Fact]
        public void SlugifyDescriptiveName_CapsOnAWordBoundaryNotMidWord()
        {
            // Explicit small cap so this pins the boundary LOGIC rather than the default value:
            // a mid-word cut ("…-baterij") would be the normal look of a public image URL.
            BlobKeyOptions tight = new() { MaxSlugLength = 60 };

            string? slug = BlobKeyConventions.SlugifyDescriptiveName(
                "Akumulatorska udarna busilica odvijac sa dve baterije i koferom", tight);

            Assert.Equal("akumulatorska-udarna-busilica-odvijac-sa-dve-baterije-i", slug);
        }

        [Fact]
        public void SlugifyDescriptiveName_HardCutsWhenTheFirstWordExceedsTheCap()
        {
            BlobKeyOptions tight = new() { MaxSlugLength = 60 };

            string? slug = BlobKeyConventions.SlugifyDescriptiveName(new string('a', 80), tight);

            Assert.Equal(new string('a', 60), slug);
        }

        [Fact]
        public void Transliterations_AreCorrectableByAConsumer()
        {
            // The defaults are one region's conventions and they conflict with others: đ is the
            // digraph "dj" in Serbo-Croatian but the plain letter "d" in Vietnamese. A consumer
            // must be able to correct a mapping rather than live with wrong keys forever.
            BlobKeyOptions vietnamese = new();
            vietnamese.Transliterations['đ'] = "d";
            vietnamese.Transliterations['Đ'] = "D";

            Assert.Equal("dong-nai", BlobKeyConventions.SlugifyDescriptiveName("Đồng Nai", vietnamese));
            Assert.Equal("djong-nai", BlobKeyConventions.SlugifyDescriptiveName("Đồng Nai"));
        }

        [Fact]
        public void Slugifier_ReplacesTheBuiltInEntirely()
        {
            // The built-in folds CJK to nothing (no ASCII alphanumerics survive), so every key
            // would silently degrade to a bare GUID. This hatch is what lets that consumer plug
            // in a real romanization library.
            Assert.Null(BlobKeyConventions.SlugifyDescriptiveName("電動ドリル"));

            BlobKeyOptions romanized = new() { Slugifier = _ => "dendo-doriru" };

            Assert.Equal("dendo-doriru", BlobKeyConventions.SlugifyDescriptiveName("電動ドリル", romanized));
        }

        [Fact]
        public void Slugifier_CannotBreakTheKeyStructureWithASlash()
        {
            // A slash would add a path segment, putting the blob outside its column's prefix.
            BlobKeyOptions nested = new() { Slugifier = _ => "brand/model" };

            string key = BlobKeyConventions.BuildContentKey("products", "anything", Hash, "jpg", nested);

            Assert.Equal("products/brand-model-0123456789abcdef.jpg", key);
        }

        [Theory]
        [InlineData("brand/model", "brand-model")]
        [InlineData(@"brand\model", "brand-model")] // Windows separator: DiskStorageService maps / onto it
        [InlineData("../escape", "..-escape")] // folds to one literal segment — no longer traversal
        public void Slugifier_OutputCannotIntroduceAPathSegment(string custom, string expectedSlug)
        {
            BlobKeyOptions options = new() { Slugifier = _ => custom };

            Assert.Equal($"products/{expectedSlug}-0123456789abcdef.jpg",
                BlobKeyConventions.BuildContentKey("products", "anything", Hash, "jpg", options));
        }

        [Fact]
        public void Slugifier_ReturningOnlyDots_FallsBackToTheHashAlone()
        {
            // ".." names a relative directory rather than a file, so it cannot be the segment.
            BlobKeyOptions options = new() { Slugifier = _ => ".." };

            Assert.Equal("products/0123456789abcdef.jpg",
                BlobKeyConventions.BuildContentKey("products", "anything", Hash, "jpg", options));
        }

        [Fact]
        public void MaxSlugLength_IsConfigurable()
        {
            BlobKeyOptions tight = new() { MaxSlugLength = 20 };

            string key = BlobKeyConventions.BuildContentKey("products", "Akumulatorska udarna busilica odvijac", Hash, "jpg", tight);

            Assert.Equal("products/akumulatorska-udarna-0123456789abcdef.jpg", key);
        }

        [Theory]
        [InlineData("products/_tmp/0b1c/9f2e.jpg", true)] // the staging folder of Spiderly before 21
        [InlineData("_tmp/9f2e.jpg", true)]
        [InlineData("products/_tmp.jpg", false)] // a file named so, not a folder
        [InlineData("products/red-drill-0123456789abcdef.jpg", false)]
        public void IsRetiredStagingKey_FindsAKeyInATmpFolder(string key, bool expected)
        {
            Assert.Equal(expected, BlobKeyConventions.IsRetiredStagingKey(key));
        }

        [Theory]
        [InlineData("Brand", "Image", false, "Brand/Image")]
        [InlineData("Product", "HtmlDescription", true, "Product/HtmlDescriptionImage")]
        public void DefaultKeyPrefix_IsTheSingleHomeOfTheConvention(string entity, string property, bool editorImage, string expected)
        {
            Assert.Equal(expected, BlobKeyConventions.DefaultKeyPrefix(entity, property, editorImage));
        }
    }
}
