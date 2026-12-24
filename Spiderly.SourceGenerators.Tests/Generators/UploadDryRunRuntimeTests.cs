using Spiderly.Shared.DTO;
using Spiderly.Shared.Exceptions;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using static Spiderly.SourceGenerators.Tests.Infrastructure.GeneratedUploadRuntimeHarness;

namespace Spiderly.SourceGenerators.Tests.Generators;

/// <summary>
/// Each generated upload takes <c>dryRun</c>. A dry run reads the posted bytes and runs the property's
/// file attributes, the content type sniffed from the bytes and the size limit, and stores no file and
/// writes no row. A refusal is a 422 field error under
/// the multipart field's JSON Pointer, <c>/file</c>, in a dry run and in a real upload alike, so a
/// preview shows what the upload will answer.
/// </summary>
public class UploadDryRunRuntimeTests : IClassFixture<UploadDryRunRuntimeTests.WarmedUploadProbe>
{
    /// <summary>
    /// The upload probe compiles once, and its first upload JITs EF Core, Sqlite and the storage services.
    /// xUnit counted both in the time of the first test: 7 s in the Stored readings, against a 5 s target.
    /// The fixture runs them before the first test, so each test's time is its own upload.
    /// Measured 2026-12-24 on the Factory box, the class run alone: 3 s before, 82 ms after.
    /// </summary>
    public sealed class WarmedUploadProbe : IAsyncLifetime
    {
        // The blob dry run. The real upload and the editor image upload then each took about 0.1 s (same run).
        public Task InitializeAsync() => UploadAsync(PngBytes, "image/png", dryRun: true);

        public Task DisposeAsync() => Task.CompletedTask;
    }

    // A whole 1x1 PNG: a real upload decodes and optimizes it, and a dry run does the same. Its bytes
    // are written out, since the test projects no longer reference an image library to build one.
    private static readonly byte[] PngBytes =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01, 0x08, 0x06, 0x00, 0x00, 0x00, 0x1F, 0x15, 0xC4,
        0x89, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x44, 0x41, 0x54, 0x78, 0xDA, 0x63, 0x64, 0xF8, 0xCF, 0x50,
        0x0F, 0x00, 0x03, 0x86, 0x01, 0x80, 0x5A, 0x34, 0x7D, 0x6B, 0x00, 0x00, 0x00, 0x00, 0x49, 0x45,
        0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82,
    ];

    // A PDF header, posted as image/png: the declared type is accepted, the content is not.
    private static readonly byte[] PdfBytes = "%PDF-1.7\n%âãÏÓ\n"u8.ToArray();

    [Fact]
    public async Task DryRun_OfAnAcceptedFile_AnswersAndStoresNoFileAndNoRow()
    {
        UploadOutcome<string> outcome = await UploadAsync(PngBytes, "image/png", dryRun: true);

        Assert.Equal(string.Empty, outcome.Answer);
        Assert.Empty(outcome.StoredFiles);
        Assert.Equal(0, outcome.Rows);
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
        Assert.Single(ex.Errors["/file"]);
    }

    [Fact]
    public async Task Upload_WithoutDryRun_StoresTheFileAndAnswersItsKey()
    {
        UploadOutcome<string> outcome = await UploadAsync(PngBytes, "image/png", dryRun: null);

        string stored = Assert.Single(outcome.StoredFiles);
        Assert.EndsWith(outcome.Answer.Replace('/', System.IO.Path.DirectorySeparatorChar), stored);
        Assert.StartsWith("UploadProbe/DocumentUrl/", outcome.Answer);
        Assert.Equal(0, outcome.Rows);
    }

    [Fact]
    public async Task Upload_WithoutDryRun_RefusesContentThatIsNotAnAcceptedTypeAsTheDryRunDoes()
    {
        SpiderlyValidationException ex = await Assert.ThrowsAsync<SpiderlyValidationException>(
            () => UploadAsync(PdfBytes, "image/png", dryRun: null));

        Assert.Equal(["/file"], ex.Errors.Keys);
    }

    [Fact]
    public async Task EditorImageDryRun_OfAnAcceptedImage_AnswersItsSizeAndCallsNoStorage()
    {
        UploadOutcome<EditorImageUploadResultDTO> outcome = await UploadEditorImageAsync(PngBytes, "image/png", dryRun: true);

        Assert.Equal(string.Empty, outcome.Answer.Url);
        Assert.Equal((1, 1), (outcome.Answer.Width, outcome.Answer.Height));
        Assert.Empty(outcome.S3Calls);
        Assert.Equal(0, outcome.Rows);
    }

    [Fact]
    public async Task EditorImageDryRun_OfContentThatIsNotAnAcceptedType_AnswersAFieldErrorAtTheFile()
    {
        SpiderlyValidationException ex = await Assert.ThrowsAsync<SpiderlyValidationException>(
            () => UploadEditorImageAsync(PdfBytes, "image/png", dryRun: true));

        Assert.Equal(["/file"], ex.Errors.Keys);
    }
}
