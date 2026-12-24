using Spiderly.Shared.Exceptions;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Xunit;
using static Spiderly.SourceGenerators.Tests.Infrastructure.GeneratedUploadRuntimeHarness;

namespace Spiderly.SourceGenerators.Tests.Generators;

/// <summary>
/// The generated uploads, run through the media store: a blob column's <c>Upload{Property}For{Entity}</c> and an
/// editor column's <c>Upload{Property}ImageFor{Entity}</c>. Each answers <c>{ url, width, height }</c>, reads no id
/// and no extension from the file's name, needs the Insert or the Update permission, and answers a refusal as a 422
/// at <c>/file</c>, in a dry run and a real upload alike.
/// </summary>
public class GeneratedUploadRuntimeTests : IClassFixture<GeneratedUploadRuntimeTests.WarmedUploadProbe>
{
    /// <summary>
    /// The upload probe compiles once, and its first upload JITs EF Core, Sqlite and the storage services.
    /// xUnit counted both in the time of the first test: 7 s in the Stored readings, against a 5 s target.
    /// The fixture runs them before the first test, so each test's time is its own upload, as
    /// <see cref="Infrastructure.GeneratedSaveProbeCollection"/> does for the save probe.
    /// Measured 2026-12-24 on the Factory box, the class run alone: the first test took 3 s before, 109 ms after.
    /// </summary>
    public sealed class WarmedUploadProbe : IAsyncLifetime
    {
        // The blob dry run. The real upload and the editor image upload then each took under 0.1 s (same run).
        public Task InitializeAsync() => UploadAsync(PngBytes, "image/png", dryRun: true);

        public Task DisposeAsync() => Task.CompletedTask;
    }

    // A whole 1x1 PNG. Its bytes are written out, since the test projects reference no image library to build one.
    private static readonly byte[] PngBytes =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01, 0x08, 0x06, 0x00, 0x00, 0x00, 0x1F, 0x15, 0xC4,
        0x89, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x44, 0x41, 0x54, 0x78, 0xDA, 0x63, 0x64, 0xF8, 0xCF, 0x50,
        0x0F, 0x00, 0x03, 0x86, 0x01, 0x80, 0x5A, 0x34, 0x7D, 0x6B, 0x00, 0x00, 0x00, 0x00, 0x49, 0x45,
        0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82,
    ];

    // A PNG signature over bytes that are no picture: the content check passes it, the image reader cannot read it.
    private static readonly byte[] UnreadablePngBytes = PngBytes.Take(8).Concat(new byte[64]).ToArray();

    // A PDF header, posted as image/png: the declared type is accepted, the content is not.
    private static readonly byte[] PdfBytes = "%PDF-1.7\n%âãÏÓ\n"u8.ToArray();

    [Theory]
    [InlineData("blue-widget-large.png", "image/png", 1, 1)] // a slug in the old id's place
    [InlineData("scan.png", "image/png", 1, 1)] // a bare name with no dash
    [InlineData("photo.avif", "image/avif", 6, 4)]
    public async Task Upload_OfAnyFileName_AnswersItsAddressAndSize(string fileName, string contentType, int width, int height)
    {
        byte[] content = contentType == "image/avif" ? FixtureImage("six-by-four.avif") : PngBytes;

        UploadOutcome outcome = await UploadAsync(content, contentType, fileName);

        Assert.Equal([outcome.Answer.Url], outcome.StoredKeys);
        Assert.Equal((width, height), (outcome.Answer.Width, outcome.Answer.Height));
    }

    [Fact]
    public async Task Upload_AddressIsThePrefixTheNameAndTheHash_WithNoTmpAndNoRowId()
    {
        UploadOutcome outcome = await UploadAsync(PngBytes, "image/png", fileName: "0-IMG_0001.jpg", name: "Red drill 18 V");

        Assert.Matches(new Regex("^UploadProbe/DocumentUrl/red-drill-18-v-[0-9a-f]{16}\\.png$"), outcome.Answer.Url);
        Assert.DoesNotContain("_tmp", outcome.Answer.Url);
        Assert.DoesNotContain("/0/", outcome.Answer.Url);
    }

    [Fact]
    public async Task Upload_WithoutName_KeysTheFileByItsHashAlone()
    {
        UploadOutcome outcome = await UploadAsync(PngBytes, "image/png");

        Assert.Matches(new Regex("^UploadProbe/DocumentUrl/[0-9a-f]{16}\\.png$"), outcome.Answer.Url);
    }

    [Theory]
    [InlineData("InsertUploadProbe")]
    [InlineData("UpdateUploadProbe")]
    public async Task Upload_NeedsOnlyTheInsertOrTheUpdatePermission(string permission)
    {
        UploadOutcome outcome = await UploadAsync(PngBytes, "image/png", permissions: [permission]);

        Assert.Single(outcome.StoredKeys);
    }

    [Fact]
    public async Task Upload_WithNeitherPermission_IsRefused()
    {
        await Assert.ThrowsAsync<UnauthorizedException>(
            () => UploadAsync(PngBytes, "image/png", permissions: ["ReadUploadProbe", "DeleteUploadProbe"]));
    }

    [Fact]
    public async Task Upload_AColumnHooksRefusal_IsAFieldErrorAtTheFile()
    {
        // BannerUrl takes a picture exactly 2 px wide.
        SpiderlyValidationException ex = await Assert.ThrowsAsync<SpiderlyValidationException>(
            () => UploadAsync(PngBytes, "image/png", uploadMethod: BannerUpload));

        Assert.Equal(["/file"], ex.Errors.Keys);
    }

    [Fact]
    public async Task Upload_OfAPictureTheReaderCannotRead_IsAFieldErrorAtTheFile()
    {
        SpiderlyValidationException ex = await Assert.ThrowsAsync<SpiderlyValidationException>(
            () => UploadAsync(UnreadablePngBytes, "image/png"));

        Assert.Equal(["/file"], ex.Errors.Keys);
    }

    [Fact]
    public async Task DryRun_AnswersTheAddressARealUploadGets_AndStoresNoFileAndNoRow()
    {
        UploadOutcome dryRun = await UploadAsync(PngBytes, "image/png", name: "Red drill", dryRun: true);
        UploadOutcome real = await UploadAsync(PngBytes, "image/png", name: "Red drill");

        Assert.Equal(real.Answer.Url, dryRun.Answer.Url);
        Assert.Equal((1, 1), (dryRun.Answer.Width, dryRun.Answer.Height));
        Assert.Empty(dryRun.StoredKeys);
        Assert.Equal(0, dryRun.Rows);
    }

    [Fact]
    public async Task DryRun_OfContentThatIsNotAnAcceptedType_AnswersAFieldErrorAtTheFile()
    {
        SpiderlyValidationException ex = await Assert.ThrowsAsync<SpiderlyValidationException>(
            () => UploadAsync(PdfBytes, "image/png", dryRun: true));

        Assert.Equal(["/file"], ex.Errors.Keys);
        Assert.Contains("image/png", Assert.Single(ex.Errors["/file"]));
    }

    [Fact]
    public async Task DryRun_OfAFileOverTheSizeLimit_AnswersAFieldErrorAtTheFile()
    {
        byte[] tooLarge = PngBytes.Concat(new byte[MaxFileSize]).ToArray();

        SpiderlyValidationException ex = await Assert.ThrowsAsync<SpiderlyValidationException>(
            () => UploadAsync(tooLarge, "image/png", dryRun: true));

        Assert.Equal(["/file"], ex.Errors.Keys);
    }

    [Fact]
    public async Task EditorImageUpload_PutsOnTheMediaHost_AndAnswersItsUrlAndSize()
    {
        UploadOutcome outcome = await UploadAsync(PngBytes, "image/png", name: "Red drill", uploadMethod: EditorImageUpload);

        Assert.Matches(new Regex($"^{Regex.Escape(MediaHost)}/UploadProbe/BodyImage/red-drill-[0-9a-f]{{16}}\\.png$"), outcome.Answer.Url);
        Assert.Equal((1, 1), (outcome.Answer.Width, outcome.Answer.Height));
        Assert.Contains("PutObjectAsync", outcome.S3Calls);
    }

    [Fact]
    public async Task EditorImageDryRun_CallsNoStorage()
    {
        UploadOutcome outcome = await UploadAsync(PngBytes, "image/png", dryRun: true, uploadMethod: EditorImageUpload);

        Assert.StartsWith(MediaHost, outcome.Answer.Url);
        Assert.Empty(outcome.S3Calls);
    }
}
