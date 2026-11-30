using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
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
public class UploadDryRunRuntimeTests
{
    // A whole 1x1 PNG: a real upload decodes and optimizes it, and a dry run does the same.
    private static readonly byte[] PngBytes = OnePixelPng();

    // A PDF header, posted as image/png: the declared type is accepted, the content is not.
    private static readonly byte[] PdfBytes = "%PDF-1.7\n%âãÏÓ\n"u8.ToArray();

    private static byte[] OnePixelPng()
    {
        using Image<Rgba32> image = new(1, 1);
        using MemoryStream png = new();
        image.SaveAsPng(png);
        return png.ToArray();
    }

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
