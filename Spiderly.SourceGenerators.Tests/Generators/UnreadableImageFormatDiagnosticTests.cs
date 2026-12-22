using Microsoft.CodeAnalysis;
using Spiderly.Shared.Images;
using Spiderly.SourceGenerators.Shared;
using Spiderly.SourceGenerators.Tests.Infrastructure;
using System.Collections.Immutable;

namespace Spiderly.SourceGenerators.Tests.Generators;

/// <summary>
/// SPIDERLY034: a column whose <c>[AcceptedFileTypes]</c> names a raster image format that Spiderly's
/// image reader cannot read fails the build. Each upload of that format would fail.
/// </summary>
public class UnreadableImageFormatDiagnosticTests
{
    private static string Entity(string acceptedFileTypes) => $$"""
        namespace TestApp.Business.Entities
        {
            [SpiderlyEntity]
            public class Gallery : BusinessObject<long>
            {
                [DisplayName]
                [Required]
                public string Name { get; set; }

                [S3PublicStorage]
                [AcceptedFileTypes({{acceptedFileTypes}})]
                [StringLength(1000, MinimumLength = 1)]
                public string Image { get; set; }
            }
        }
        """;

    [Theory]
    [InlineData("\"image/jpeg\", \".heic\"", ".heic")]
    [InlineData("\"image/heic\"", "image/heic")]
    [InlineData("\"image/png\", \".bmp\"", ".bmp")]
    public void AColumnAcceptingAnImageFormatTheReaderCannotRead_FailsTheBuildNamingTheColumnAndTheFormat(string acceptedFileTypes, string format)
    {
        ImmutableArray<Diagnostic> diagnostics = GeneratorTestHarness.Run<EntityValidationGenerator>(Entity(acceptedFileTypes))
            .GetRunResult().Diagnostics;

        Diagnostic diagnostic = Assert.Single(diagnostics);
        Assert.Equal("SPIDERLY034", diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Contains("Gallery.Image", diagnostic.GetMessage());
        Assert.Contains($"'{format}'", diagnostic.GetMessage());
        Assert.NotEqual(Location.None, diagnostic.Location);
    }

    /// <summary>Negative control: the reader reads AVIF and TIFF, and SVG, video and PDF are not raster images.</summary>
    [Fact]
    public void AColumnAcceptingOnlyFormatsTheReaderReadsOrNoRasterImage_Builds()
    {
        ImmutableArray<Diagnostic> diagnostics = GeneratorTestHarness.Run<EntityValidationGenerator>(Entity(
            "\"image/avif\", \".avif\", \"image/tiff\", \".tiff\", \".tif\", \"image/svg+xml\", \".svg\", \"video/mp4\", \".mp4\", \"application/pdf\", \".pdf\", \"image/*\""))
            .GetRunResult().Diagnostics;

        Assert.Empty(diagnostics);
    }

    /// <summary>
    /// The generator copies the reader's formats, since it cannot reference <c>Spiderly.Shared</c>. A
    /// format that joins <see cref="ImageReader.DecodedFormats"/> but not the copy fails here.
    /// </summary>
    [Fact]
    public void AColumnAcceptingEachFormatTheReaderDecodes_Builds()
    {
        string accepted = string.Join(", ", ImageReader.DecodedFormats.Select(format => $"\"{format.MimeType}\""));

        ImmutableArray<Diagnostic> diagnostics = GeneratorTestHarness.Run<EntityValidationGenerator>(Entity(accepted))
            .GetRunResult().Diagnostics;

        Assert.Empty(diagnostics);
    }
}
