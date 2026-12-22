using Microsoft.CodeAnalysis;
using Spiderly.SourceGenerators.Shared;
using Spiderly.SourceGenerators.Tests.Infrastructure;
using System.Collections.Immutable;

namespace Spiderly.SourceGenerators.Tests.Generators;

/// <summary>
/// SPIDERLY034: a column whose <c>[AcceptedFileTypes]</c> names a raster picture format that
/// Spiderly's image reader cannot read fails the build, since every upload of that format would fail.
/// </summary>
public class UnreadablePictureFormatDiagnosticTests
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
                public string Picture { get; set; }
            }
        }
        """;

    [Theory]
    [InlineData("\"image/jpeg\", \".heic\"", ".heic")]
    [InlineData("\"image/heic\"", "image/heic")]
    [InlineData("\"image/png\", \".bmp\"", ".bmp")]
    public void AColumnAcceptingAPictureFormatTheReaderCannotRead_FailsTheBuildNamingTheColumnAndTheFormat(string acceptedFileTypes, string format)
    {
        ImmutableArray<Diagnostic> diagnostics = GeneratorTestHarness.Run<EntityValidationGenerator>(Entity(acceptedFileTypes))
            .GetRunResult().Diagnostics;

        Diagnostic diagnostic = Assert.Single(diagnostics);
        Assert.Equal("SPIDERLY034", diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Contains("Gallery.Picture", diagnostic.GetMessage());
        Assert.Contains($"'{format}'", diagnostic.GetMessage());
        Assert.NotEqual(Location.None, diagnostic.Location);
    }

    /// <summary>Negative control: SVG, video and PDF are no raster picture, and AVIF and TIFF the reader reads.</summary>
    [Fact]
    public void AColumnAcceptingOnlyFormatsTheReaderReadsOrNoRasterPicture_Builds()
    {
        ImmutableArray<Diagnostic> diagnostics = GeneratorTestHarness.Run<EntityValidationGenerator>(Entity(
            "\"image/avif\", \".avif\", \"image/tiff\", \".tiff\", \".tif\", \"image/svg+xml\", \".svg\", \"video/mp4\", \".mp4\", \"application/pdf\", \".pdf\", \"image/*\""))
            .GetRunResult().Diagnostics;

        Assert.Empty(diagnostics);
    }
}
